using System.Collections.Concurrent;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Plugin.CantvComments.Api;
using Jellyfin.Plugin.CantvComments.Data;
using Jellyfin.Plugin.CantvComments.Keys;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Session;
using MediaBrowser.Controller.SyncPlay;
using MediaBrowser.Model.SyncPlay;

namespace Jellyfin.Plugin.CantvComments.Services;

/// <summary>
/// Builds a user's profile as seen by a viewer. Every item list is filtered to what the VIEWER may see
/// (library access + parental rules), and the profile owner's privacy switches are applied server-side:
/// hidden sections are simply not in the response. The owner and admins see everything (with a note of what's hidden).
/// </summary>
public sealed class ProfileService
{
    private static readonly TimeSpan StatsTtl = TimeSpan.FromMinutes(15);

    private readonly ILibraryManager _library;
    private readonly IUserDataManager _userData;
    private readonly ISessionManager _sessions;
    private readonly ISyncPlayManager _syncPlay;
    private readonly Store _store;
    private readonly KeyIndex _index;
    private readonly ViewerFactory _viewers;
    private readonly CommentService _comments;
    private readonly ConcurrentDictionary<Guid, (DateTime At, StatsDto Stats, List<(BaseItem Item, DateTime? At)> Played)> _cache = new();
    private readonly ConcurrentDictionary<string, (DateTime At, Dictionary<string, object?> Body)> _profiles = new();
    private static readonly TimeSpan ProfileTtl = TimeSpan.FromSeconds(60);

    public ProfileService(ILibraryManager library, IUserDataManager userData, ISessionManager sessions, ISyncPlayManager syncPlay,
        Store store, KeyIndex index, ViewerFactory viewers, CommentService comments)
    {
        _library = library;
        _userData = userData;
        _sessions = sessions;
        _syncPlay = syncPlay;
        _store = store;
        _index = index;
        _viewers = viewers;
        _comments = comments;
        // A rating or "Not interested" change shows up on profiles at once (theirs, and taste matches they're part of).
        _store.TasteChanged += uid =>
        {
            foreach (var key in _profiles.Keys)
            {
                if (key.StartsWith(uid + "|", StringComparison.Ordinal) || key.Contains("|" + uid + "|", StringComparison.Ordinal))
                {
                    _profiles.TryRemove(key, out _);
                }
            }
        };
    }

    public sealed class CardDto
    {
        public string Id { get; set; } = string.Empty;

        public string Name { get; set; } = string.Empty;

        public string Type { get; set; } = string.Empty;

        public int? Year { get; set; }

        /// <summary>Item whose Primary image to show (the series poster for episodes).</summary>
        public string ImageItemId { get; set; } = string.Empty;

        public string? SeriesName { get; set; }

        public string? Label { get; set; }

        public int? Rating { get; set; }

        /// <summary>The title's key (only set where the page acts on it, e.g. undoing "Not interested").</summary>
        public string? Key { get; set; }

        public double? Progress { get; set; }

        public string? When { get; set; }
    }

    public sealed class StatsDto
    {
        public double HoursAllTime { get; set; }

        public double HoursThisMonth { get; set; }

        public string[] TopGenres { get; set; } = [];

        public int AnimePercent { get; set; }

        public object? LongestBinge { get; set; }

        public int TitlesWatched { get; set; }
    }

    private static CardDto Card(BaseItem item, string? label = null) => new()
    {
        Id = item.Id.ToString("N"),
        Name = item is Episode e ? e.Name ?? string.Empty : item.Name ?? string.Empty,
        Type = item switch { Movie => "movie", Series => "series", Season => "season", Episode => "episode", _ => "other" },
        Year = item.ProductionYear,
        ImageItemId = (item is Episode ep ? ep.SeriesId : item is Season s ? s.SeriesId : item.Id).ToString("N"),
        SeriesName = item is Episode ep2 ? ep2.SeriesName : item is Season s2 ? s2.SeriesName : null,
        Label = label,
    };

    private static bool IsAnime(BaseItem item) => (item.Path ?? string.Empty).Contains("/anime/", StringComparison.OrdinalIgnoreCase);

    private (StatsDto Stats, List<(BaseItem Item, DateTime? At)> Played) StatsOf(User user)
    {
        if (_cache.TryGetValue(user.Id, out var c) && DateTime.UtcNow - c.At < StatsTtl)
        {
            return (c.Stats, c.Played);
        }

        var items = _library.GetItemList(new InternalItemsQuery(user)
        {
            IncludeItemTypes = [BaseItemKind.Movie, BaseItemKind.Episode],
            IsPlayed = true,
            Recursive = true,
            IsVirtualItem = false,
            OrderBy = [(ItemSortBy.DatePlayed, SortOrder.Descending)],
            Limit = 6000,
        });
        var played = new List<(BaseItem, DateTime?)>(items.Count);
        long total = 0, anime = 0, month = 0;
        var monthStart = new DateTime(DateTime.Now.Year, DateTime.Now.Month, 1, 0, 0, 0, DateTimeKind.Local).ToUniversalTime();
        var byDay = new Dictionary<DateOnly, long>();
        var genres = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items)
        {
            var d = _userData.GetUserData(user, item);
            var at = d?.LastPlayedDate;
            played.Add((item, at));
            var rt = item.RunTimeTicks ?? 0;
            total += rt;
            if (IsAnime(item))
            {
                anime += rt;
            }

            if (at is not null)
            {
                if (at.Value >= monthStart)
                {
                    month += rt;
                }

                var day = DateOnly.FromDateTime(at.Value.ToLocalTime());
                byDay[day] = byDay.GetValueOrDefault(day) + rt;
            }

            var g = item is Episode ep ? ep.Series?.Genres ?? [] : item.Genres ?? [];
            foreach (var name in g)
            {
                genres[name] = genres.GetValueOrDefault(name) + rt;
            }
        }

        // A day over 20 h is someone marking a season watched at once, not a binge: those days don't count.
        var realDays = byDay.Where(kv => kv.Value <= TimeSpan.FromHours(20).Ticks).ToList();
        var best = realDays.Count == 0 ? default : realDays.MaxBy(kv => kv.Value);
        var stats = new StatsDto
        {
            HoursAllTime = Math.Round(total / (double)TimeSpan.TicksPerHour, 1),
            HoursThisMonth = Math.Round(month / (double)TimeSpan.TicksPerHour, 1),
            TopGenres = genres.OrderByDescending(kv => kv.Value).Take(5).Select(kv => kv.Key).ToArray(),
            AnimePercent = total == 0 ? 0 : (int)Math.Round(100.0 * anime / total),
            LongestBinge = realDays.Count == 0 ? null : new { date = best.Key.ToString("yyyy-MM-dd"), hours = Math.Round(best.Value / (double)TimeSpan.TicksPerHour, 1) },
            TitlesWatched = played.Select(p => p.Item1 is Episode e ? e.SeriesId : p.Item1.Id).Distinct().Count(),
        };
        _cache[user.Id] = (DateTime.UtcNow, stats, played);
        return (stats, played);
    }

    private CardDto? CardForKey(string key, User viewer)
    {
        if (!CantvKey.TryParse(key, out var k))
        {
            return null;
        }

        var thread = _index.ResolveThread(k).FirstOrDefault(i => i.IsVisible(viewer));
        if (thread is null)
        {
            return null;
        }

        var card = Card(thread);
        if (k.Kind == KeyKind.Season)
        {
            card.Label = "S" + k.Season!.Value.ToString("00");
        }
        else if (k.Kind == KeyKind.Episode)
        {
            card.Label = "S" + k.Season!.Value.ToString("00") + "E" + k.Episode!.Value.ToString("00");
        }

        return card;
    }

    /// <summary>
    /// Profile for a viewer. Everything but "watching now" and SyncPlay is cached for a minute per viewer+owner,
    /// so reopening a profile is instant; the live parts are recomputed on every call.
    /// </summary>
    public Dictionary<string, object?> Get(Viewer viewer, string userIdN)
    {
        var ownerId = userIdN.Replace("-", string.Empty, StringComparison.Ordinal).ToLowerInvariant();
        // The owner's privacy switches are part of the key: changing them takes effect immediately, not after the cache expires.
        var cacheKey = viewer.Id + "|" + ownerId + "|" + _store.GetPrefs(ownerId).GetHashCode().ToString(System.Globalization.CultureInfo.InvariantCulture);
        Dictionary<string, object?> body;
        if (_profiles.TryGetValue(cacheKey, out var hit) && DateTime.UtcNow - hit.At < ProfileTtl)
        {
            body = new Dictionary<string, object?>(hit.Body);
        }
        else
        {
            body = Build(viewer, userIdN, live: false);
            _profiles[cacheKey] = (DateTime.UtcNow, body);
            body = new Dictionary<string, object?>(body);
        }

        foreach (var kv in Build(viewer, userIdN, live: true))
        {
            body[kv.Key] = kv.Value;
        }

        return body;
    }

    private Dictionary<string, object?> Build(Viewer viewer, string userIdN, bool live)
    {
        var owner = _viewers.UserOf(userIdN) ?? throw new ApiException(404, "not_found", "no such user");
        var ownerV = _viewers.For(owner);
        var p = ownerV.Prefs;
        var self = ownerV.Id == viewer.Id;
        var full = self || viewer.IsAdmin;
        var hidden = new List<string>();
        bool Show(string section, bool hiddenByOwner)
        {
            if (p.ProfilePrivate || hiddenByOwner)
            {
                hidden.Add(section);
                return full;
            }

            return true;
        }

        var result = new Dictionary<string, object?>
        {
            ["userId"] = ownerV.Id,
            ["username"] = owner.Username,
            ["isMe"] = self,
            ["isAdmin"] = ownerV.IsAdmin,
            ["isPrivate"] = p.ProfilePrivate,
            ["lastActive"] = owner.LastActivityDate,
        };

        var vu = viewer.User;
        List<(BaseItem Item, DateTime? At)>? played = null;
        StatsDto? stats = null;
        void EnsureStats()
        {
            if (played is null)
            {
                (stats, played) = StatsOf(owner);
            }
        }

        if (live)
        {
            // Live parts only: who's watching what right now, and SyncPlay.
            result.Clear();
        }

        // Now watching
        if (live && Show("nowWatching", p.HideNowWatching))
        {
            result["nowWatching"] = _sessions.Sessions
                .Where(s => s.UserId == owner.Id && s.FullNowPlayingItem is not null && s.FullNowPlayingItem.IsVisible(vu))
                .OrderByDescending(s => s.LastActivityDate)
                .Take(2)
                .Select(s =>
                {
                    var card = Card(s.FullNowPlayingItem!, s.FullNowPlayingItem is Episode e ? $"S{e.ParentIndexNumber:00}E{e.IndexNumber:00}" : null);
                    var rt = s.FullNowPlayingItem!.RunTimeTicks ?? 0;
                    card.Progress = rt > 0 ? Math.Round((s.PlayState?.PositionTicks ?? 0) / (double)rt, 3) : null;
                    card.When = s.PlayState?.IsPaused == true ? "paused" : "playing";
                    return card;
                }).ToList();
        }

        // SyncPlay: the group they're in, if any (the viewer joins from their own client)
        if (live && Show("syncPlay", p.HideSyncPlay) && !self)
        {
            var mySession = _sessions.Sessions.Where(s => s.UserId == vu.Id).OrderByDescending(s => s.LastActivityDate).FirstOrDefault();
            if (mySession is not null)
            {
                try
                {
                    var group = _syncPlay.ListGroups(mySession, new MediaBrowser.Controller.SyncPlay.Requests.ListGroupsRequest())
                        .FirstOrDefault(g => g.Participants.Contains(owner.Username));
                    result["syncPlay"] = group is null ? null : new { groupId = group.GroupId.ToString("N"), groupName = group.GroupName, participants = group.Participants };
                }
                catch (Exception)
                {
                    result["syncPlay"] = null;
                }
            }
        }

        if (live)
        {
            if (hidden.Count > 0 && full)
            {
                result["hiddenLive"] = hidden.Distinct().ToList();
            }

            return result;
        }

        // Currently bingeing: shows with episodes played in the last 30 days that aren't finished
        if (Show("bingeing", p.HideBingeing))
        {
            EnsureStats();
            var recent = played!.Where(x => x.Item is Episode && x.At > DateTime.UtcNow.AddDays(-30)).Select(x => (Episode)x.Item);
            var bingeing = new List<CardDto>();
            foreach (var g in recent.GroupBy(e => e.SeriesId))
            {
                var latest = g.First();
                var season = latest.Season;
                var series = latest.Series;
                if (series is null || season is null || !series.IsVisible(vu))
                {
                    continue;
                }

                var eps = _library.GetItemList(new InternalItemsQuery(owner)
                {
                    AncestorIds = [season.Id],
                    IncludeItemTypes = [BaseItemKind.Episode],
                    IsVirtualItem = false,
                    Recursive = true,
                });
                var done = eps.Count(e => _userData.GetUserData(owner, e)?.Played == true);
                if (eps.Count == 0 || done >= eps.Count)
                {
                    continue;
                }

                var card = Card(series, $"S{season.IndexNumber:00} · {done}/{eps.Count}");
                card.Progress = Math.Round(done / (double)eps.Count, 3);
                bingeing.Add(card);
                if (bingeing.Count >= 6)
                {
                    break;
                }
            }

            result["bingeing"] = bingeing;
        }

        // Watch history (one card per show)
        if (Show("history", p.HideHistory))
        {
            EnsureStats();
            var seen = new HashSet<Guid>();
            var hist = new List<CardDto>();
            foreach (var (item, at) in played!)
            {
                if (!item.IsVisible(vu))
                {
                    continue;
                }

                var groupId = item is Episode e ? e.SeriesId : item.Id;
                if (!seen.Add(groupId))
                {
                    continue;
                }

                BaseItem shown = item is Episode ep && ep.Series is not null ? ep.Series : item;
                var card = Card(shown, item is Episode e2 ? $"S{e2.ParentIndexNumber:00}E{e2.IndexNumber:00}" : null);
                card.When = at?.ToString("O");
                hist.Add(card);
                if (hist.Count >= 20)
                {
                    break;
                }
            }

            result["history"] = hist;
        }

        // Stats card
        if (Show("stats", p.HideStats))
        {
            EnsureStats();
            result["stats"] = stats;
        }

        // Ratings + top rated
        var ownerRatings = _store.RatingsOfUser(ownerV.Id, 500);
        if (Show("ratings", p.HideRatings))
        {
            var recent = new List<CardDto>();
            foreach (var (key, value, _) in ownerRatings)
            {
                var card = CardForKey(key, vu);
                if (card is null)
                {
                    continue;
                }

                card.Rating = value;
                recent.Add(card);
                if (recent.Count >= 12)
                {
                    break;
                }
            }

            result["ratings"] = recent;
            result["topRated"] = ownerRatings.Where(r => r.Value == 4).Select(r =>
            {
                var card = CardForKey(r.Key, vu);
                if (card is not null)
                {
                    card.Rating = 4;
                }

                return card;
            }).Where(c => c is not null).Take(12).ToList();
            result["ratingCount"] = ownerRatings.Count;
        }

        // "Not interested": private, only on your own profile (never shown to anyone else, admins included).
        if (self)
        {
            result["notInterested"] = _store.DismissalsOf(ownerV.Id).Select(d =>
            {
                var card = CardForKey(d.Key, vu);
                if (card is not null)
                {
                    card.Key = d.Key;
                }

                return card;
            }).Where(c => c is not null).Take(60).ToList();
        }

        // Taste match with the viewer (only on shared ratings; needs at least 5)
        if (!self && Show("taste", p.HideTaste))
        {
            var mine = _store.RatingsOfUser(viewer.Id, 2000).ToDictionary(r => r.Key, r => r.Value, StringComparer.Ordinal);
            var shared = ownerRatings.Where(r => mine.ContainsKey(r.Key)).Select(r => Math.Abs(r.Value - mine[r.Key])).ToList();
            result["taste"] = shared.Count < 5 ? new { shared = shared.Count, percent = (int?)null }
                : new { shared = shared.Count, percent = (int?)(int)Math.Round(100 * (1 - (shared.Average() / 3.0))) };
        }

        // Comments: stats, most reacted, recent (each one still goes through the viewer's spoiler/NSFW gates)
        if (Show("comments", p.HideComments))
        {
            var (count, reactions, likes, topId) = _store.CommentStats(ownerV.Id);
            CommentDto? best = null;
            if (topId is not null)
            {
                try
                {
                    best = _comments.GetOne(viewer, topId.Value);
                }
                catch (ApiException)
                {
                    best = null;
                }
            }

            var recent = new List<object>();
            foreach (var row in _store.ListByUser(ownerV.Id, null, 15))
            {
                try
                {
                    var dto = _comments.GetOne(viewer, row.Id);
                    var card = CardForKey(row.EpisodeKey ?? row.MediaKey, vu);
                    if (card is null)
                    {
                        continue;
                    }

                    recent.Add(new { comment = dto, title = card });
                }
                catch (ApiException)
                {
                    // gated away for this viewer (e.g. hidden NSFW)
                }

                if (recent.Count >= 10)
                {
                    break;
                }
            }

            result["commentStats"] = new { comments = count, reactionsReceived = reactions, likesReceived = likes, mostReacted = best };
            result["recentComments"] = recent;
        }

        // Favorites
        if (Show("favorites", p.HideFavorites))
        {
            result["favorites"] = _library.GetItemList(new InternalItemsQuery(owner)
            {
                IncludeItemTypes = [BaseItemKind.Movie, BaseItemKind.Series],
                IsFavorite = true,
                Recursive = true,
                Limit = 40,
            }).Where(i => i.IsVisible(vu)).Take(24).Select(i => Card(i)).ToList();
        }

        result["hiddenSections"] = full ? hidden.Distinct().ToList() : null;
        // The cached half also tells which live sections the owner hid, so the note stays correct.
        if (full && (p.ProfilePrivate || p.HideNowWatching))
        {
            ((List<string>)result["hiddenSections"]!).Add("nowWatching");
        }

        return result;
    }
}
