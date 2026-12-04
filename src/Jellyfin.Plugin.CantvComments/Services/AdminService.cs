using System.Collections.Concurrent;
using System.Globalization;
using Jellyfin.Data;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Plugin.CantvComments.Data;
using Jellyfin.Plugin.CantvComments.Keys;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;

namespace Jellyfin.Plugin.CantvComments.Services;

/// <summary>
/// The admin page (0.5.0): promotions ("Recommended by admins" on Home), user groups, and the admin-only Taste view.
/// Privacy (policy Nov 23 2026): the taste summary is computed when asked and only cached in memory (≤30 min);
/// admin edits to someone's taste are not shown to them, only logged (moderation_log, pruned after a year).
/// </summary>
public sealed class AdminService
{
    private static readonly TimeSpan SummaryTtl = TimeSpan.FromMinutes(30);
    // Fresh for 10 minutes; after that (or after a play / rating change) the last list is still served at once while a
    // new one is built in the background. A cold build costs ~3 s, and the Home banner only waits ~1.2 s for it.
    private static readonly TimeSpan PromoTtl = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan PromoStaleMax = TimeSpan.FromHours(6);
    private static readonly TimeSpan PromoDebounce = TimeSpan.FromSeconds(30);

    private readonly Store _store;
    private readonly KeyIndex _index;
    private readonly ILibraryManager _library;
    private readonly IUserDataManager _userData;
    private readonly IUserManager _users;
    private readonly TasteService _taste;
    private readonly ScheduleService _schedule;

    private readonly ConcurrentDictionary<Guid, (DateTime At, TasteSummary S)> _summaries = new();
    private readonly ConcurrentDictionary<Guid, (DateTime At, List<PromoDto> List)> _promoCache = new();
    private readonly ConcurrentDictionary<Guid, bool> _anime = new();
    private readonly ConcurrentDictionary<Guid, DateTime> _promoDirty = new();
    private readonly ConcurrentDictionary<Guid, byte> _promoBuilding = new();
    private readonly ViewerFactory _viewers;

    public AdminService(Store store, KeyIndex index, ILibraryManager library, IUserDataManager userData, IUserManager users, TasteService taste, ScheduleService schedule, ViewerFactory viewers)
    {
        _viewers = viewers;
        _schedule = schedule;
        _store = store;
        _index = index;
        _library = library;
        _userData = userData;
        _users = users;
        _taste = taste;
        _userData.UserDataSaved += (_, e) =>
        {
            _summaries.TryRemove(e.UserId, out (DateTime, TasteSummary) _);
            PromosChanged(e.UserId);
        };
        _store.TasteChanged += uid =>
        {
            if (Guid.TryParse(uid, out var g))
            {
                _summaries.TryRemove(g, out _);
                PromosChanged(g);
            }
        };
    }

    public sealed record TasteSummary(
        int Movies,
        int Series,
        int Episodes,
        int Favorites,
        double AnimeShare,
        double SeriesShare,
        IReadOnlyList<(string Genre, double Weight)> TopGenres,
        IReadOnlyList<(string Genre, double Weight)> LowGenres,
        string ComputedAt);

    public sealed record PromoDto(
        long? Id,
        string ItemId,
        string MediaKey,
        string Name,
        string Type,
        int? Year,
        string Label,
        string Text,
        string? Note,
        string By,
        object? Schedule = null);

    private static int Window => Math.Clamp(Plugin.Instance?.Configuration.NewWindowDays ?? 14, 1, 120);

    // ------------------------------------------------------------------ helpers

    /// <summary>Anime = it sits in a library whose name says anime (same rule as discover.py), or carries the Anime genre.</summary>
    public bool IsAnime(BaseItem item)
    {
        if (_anime.TryGetValue(item.Id, out var a))
        {
            return a;
        }

        bool v;
        try
        {
            v = (item.Genres ?? []).Any(g => g.Equals("Anime", StringComparison.OrdinalIgnoreCase))
                || _library.GetCollectionFolders(item).Any(f => f.Name?.Contains("anime", StringComparison.OrdinalIgnoreCase) == true);
        }
        catch (Exception)
        {
            v = false;
        }

        _anime[item.Id] = v;
        return v;
    }

    private string? NameOfKey(string key, out string? itemId)
    {
        itemId = null;
        if (!CantvKey.TryParse(key, out var k))
        {
            return null;
        }

        var item = _index.ResolveThread(k).FirstOrDefault();
        itemId = item?.Id.ToString("N");
        if (item is null)
        {
            return null;
        }

        return k.Kind switch
        {
            KeyKind.Season => $"{item.Name} · season {k.Season}",
            KeyKind.Episode => $"{item.Name} · S{k.Season:00}E{k.Episode:00}",
            _ => item.Name,
        };
    }

    private BaseItem? VisibleTitle(string key, User user)
    {
        if (!CantvKey.TryParse(key, out var k))
        {
            return null;
        }

        return _index.ResolveThread(k).FirstOrDefault(i => i.IsVisible(user));
    }

    // ------------------------------------------------------------------ taste summary (admins only)

    /// <summary>Computed from the person's plays, favorites and ratings. Never stored; cached in memory for 30 minutes.</summary>
    public TasteSummary SummaryOf(User user)
    {
        if (_summaries.TryGetValue(user.Id, out var c) && DateTime.UtcNow - c.At < SummaryTtl)
        {
            return c.S;
        }

        var weight = new Dictionary<Guid, (BaseItem Item, double W)>();
        void Add(BaseItem? it, double w)
        {
            if (it is null)
            {
                return;
            }

            weight[it.Id] = (it, (weight.TryGetValue(it.Id, out var x) ? x.W : 0) + w);
        }

        var movies = _library.GetItemList(new InternalItemsQuery(user) { IncludeItemTypes = [BaseItemKind.Movie], IsPlayed = true, Recursive = true, Limit = 5000 });
        foreach (var m in movies)
        {
            Add(m, 1.0);
        }

        var eps = _library.GetItemList(new InternalItemsQuery(user) { IncludeItemTypes = [BaseItemKind.Episode], IsPlayed = true, Recursive = true, Limit = 20000 }).OfType<Episode>().ToList();
        var perSeries = eps.Where(e => e.SeriesId != Guid.Empty).GroupBy(e => e.SeriesId).ToList();
        foreach (var g in perSeries)
        {
            Add(g.First().Series, Math.Min(1.0, 0.3 + (0.1 * g.Count())));
        }

        var favs = _library.GetItemList(new InternalItemsQuery(user) { IncludeItemTypes = [BaseItemKind.Movie, BaseItemKind.Series], IsFavorite = true, Recursive = true, Limit = 5000 });
        foreach (var f in favs)
        {
            Add(f, 1.0);
        }

        var genres = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var (ids, value) in _taste.RatedTitles(user.Id.ToString("N")))
        {
            var it = ids.Select(i => Guid.TryParse(i, out var gg) ? _library.GetItemById(gg) : null).FirstOrDefault(i => i is not null);
            var w = value switch { 4 => 1.5, 3 => 1.0, 2 => -0.6, 1 => -1.2, _ => 0 };
            if (it is not null && w > 0)
            {
                Add(it, w);
            }
            else if (it is not null)
            {
                foreach (var gname in it.Genres ?? [])
                {
                    genres[gname] = genres.GetValueOrDefault(gname) + w;
                }
            }
        }

        var total = weight.Values.Sum(x => x.W);
        foreach (var (it, w) in weight.Values)
        {
            foreach (var gname in it.Genres ?? [])
            {
                genres[gname] = genres.GetValueOrDefault(gname) + w;
            }
        }

        var gmax = genres.Values.Select(Math.Abs).DefaultIfEmpty(1).Max();
        var norm = genres.ToDictionary(kv => kv.Key, kv => Math.Round(kv.Value / (gmax == 0 ? 1 : gmax), 2), StringComparer.OrdinalIgnoreCase);
        var s = new TasteSummary(
            movies.Count,
            perSeries.Count,
            eps.Count,
            favs.Count,
            total <= 0 ? 0 : Math.Round(weight.Values.Where(x => IsAnime(x.Item)).Sum(x => x.W) / total, 2),
            total <= 0 ? 0 : Math.Round(weight.Values.Where(x => x.Item is Series).Sum(x => x.W) / total, 2),
            norm.Where(kv => kv.Value > 0).OrderByDescending(kv => kv.Value).Take(8).Select(kv => (kv.Key, kv.Value)).ToList(),
            norm.Where(kv => kv.Value < 0).OrderBy(kv => kv.Value).Take(5).Select(kv => (kv.Key, kv.Value)).ToList(),
            Store.Now());
        _summaries[user.Id] = (DateTime.UtcNow, s);
        return s;
    }

    public object UsersList()
    {
        var counts = _store.TasteCounts();
        return _users.GetUsers().OrderBy(u => u.Username, StringComparer.OrdinalIgnoreCase).Select(u =>
        {
            var id = u.Id.ToString("N");
            var (r, d) = counts.GetValueOrDefault(id);
            return new
            {
                userId = id,
                name = u.Username,
                isAdmin = u.HasPermission(Jellyfin.Database.Implementations.Enums.PermissionKind.IsAdministrator),
                isDisabled = u.HasPermission(Jellyfin.Database.Implementations.Enums.PermissionKind.IsDisabled),
                ratings = r,
                notInterested = d,
                groups = _store.GroupsOf(id).ToArray(),
            };
        }).ToList();
    }

    public object TasteOf(User user)
    {
        var id = user.Id.ToString("N");
        var s = SummaryOf(user);
        var favs = _library.GetItemList(new InternalItemsQuery(user) { IncludeItemTypes = [BaseItemKind.Movie, BaseItemKind.Series], IsFavorite = true, Recursive = true, Limit = 2000 });
        return new
        {
            userId = id,
            name = user.Username,
            summary = new
            {
                played = new { movies = s.Movies, series = s.Series, episodes = s.Episodes },
                favorites = s.Favorites,
                animeShare = s.AnimeShare,
                seriesShare = s.SeriesShare,
                topGenres = s.TopGenres.Select(g => new { name = g.Genre, weight = g.Weight }),
                lowGenres = s.LowGenres.Select(g => new { name = g.Genre, weight = g.Weight }),
                computedAt = s.ComputedAt,
            },
            ratings = _store.RatingsOfUser(id, 5000).Select(r => new
            {
                key = r.Key,
                name = NameOfKey(r.Key, out var itemId) ?? r.Key,
                itemId,
                value = r.Value,
                tier = r.Value is >= 1 and <= 4 ? TasteService.TierNames[r.Value] : null,
                updatedAt = r.UpdatedAt,
            }),
            notInterested = _store.DismissalsOf(id).Select(d => new { key = d.Key, name = NameOfKey(d.Key, out var itemId) ?? d.Key, itemId, createdAt = d.CreatedAt }),
            favorites = favs.Select(f => new { itemId = f.Id.ToString("N"), key = _index.GetKey(f)?.ToString(), name = f.Name, type = f is Series ? "Series" : "Movie", year = f.ProductionYear }),
            log = _store.LogEntries("user:" + id, 50).Select(l => new { at = l.At, admin = Name(l.ActorId), action = l.Action, detail = l.Detail }),
        };
    }

    private string Name(string userIdN) => Guid.TryParse(userIdN, out var g) ? _users.GetUserById(g)?.Username ?? "[deleted user]" : userIdN;

    // ------------------------------------------------------------------ admin edits of someone's taste (logged, not shown to them)

    public void SetRating(Viewer admin, User target, string rawKey, int? value)
    {
        var k = CommentService.ParseKey(rawKey);
        if (!_index.ThreadExists(k))
        {
            throw new ApiException(404, "not_found", "no such title in this library");
        }

        if (value is not null and not (>= 1 and <= 4))
        {
            throw new ApiException(400, "validation", "rating must be 1–4");
        }

        var uid = target.Id.ToString("N");
        var key = k.ToString();
        var old = _store.GetRating(key, uid);
        if (value is null)
        {
            _store.DeleteRating(key, uid);
        }
        else
        {
            _store.SetRating(key, uid, value.Value);
        }

        _store.TouchTaste(uid);
        _store.Log(admin.Id, "taste.rating", $"user:{uid}:{key}", $"{NameOfKey(key, out _) ?? key}: {Tier(old)} → {Tier(value)}");
    }

    private static string Tier(int? v) => v is >= 1 and <= 4 ? TasteService.TierNames[v.Value] : "none";

    public void SetNotInterested(Viewer admin, User target, string rawKey, bool on)
    {
        var k = CommentService.ParseKey(rawKey);
        if (k.Kind is not (KeyKind.Movie or KeyKind.Series) || !_index.ThreadExists(k))
        {
            throw new ApiException(404, "not_found", "no such movie or show in this library");
        }

        var uid = target.Id.ToString("N");
        var key = k.ToString();
        var was = _store.IsDismissed(key, uid);
        _store.SetDismissed(key, uid, on);
        _store.TouchTaste(uid);
        _store.Log(admin.Id, "taste.notInterested", $"user:{uid}:{key}", $"{NameOfKey(key, out _) ?? key}: {(was ? "on" : "off")} → {(on ? "on" : "off")}");
    }

    public void SetFavorite(Viewer admin, User target, Guid itemId, bool on)
    {
        var item = _library.GetItemById(itemId);
        if (item is not (Movie or Series))
        {
            throw new ApiException(404, "not_found", "no such movie or show");
        }

        var data = _userData.GetUserData(target, item) ?? throw new ApiException(500, "user_data", "couldn't read that person's data");
        var was = data.IsFavorite;
        data.IsFavorite = on;
        _userData.SaveUserData(target, item, data, UserDataSaveReason.UpdateUserRating, CancellationToken.None);
        var uid = target.Id.ToString("N");
        _store.Log(admin.Id, "taste.favorite", $"user:{uid}:{_index.GetKey(item)?.ToString() ?? item.Id.ToString("N")}", $"{item.Name}: {(was ? "on" : "off")} → {(on ? "on" : "off")}");
        _summaries.TryRemove(target.Id, out _);
    }

    // ------------------------------------------------------------------ promotions

    /// <summary>An admin changed promotions or groups: everyone's list is rebuilt on their next visit (stale one served meanwhile).</summary>
    public void ForgetPromos()
    {
        foreach (var k in _promoCache.Keys)
        {
            _promoDirty[k] = DateTime.UtcNow;
        }
    }

    /// <summary>A play or taste change: rebuild this person's list once things settle (playback saves progress often).</summary>
    private void PromosChanged(Guid userId)
    {
        if (!_promoCache.ContainsKey(userId))
        {
            return;
        }

        var stamp = DateTime.UtcNow;
        _promoDirty[userId] = stamp;
        _ = Task.Run(async () =>
        {
            await Task.Delay(PromoDebounce).ConfigureAwait(false);
            if (_promoDirty.TryGetValue(userId, out var cur) && cur == stamp)
            {
                RebuildPromos(userId);
            }
        });
    }

    /// <summary>
    /// Promotions for a feed that can't wait (Home, tabs): the cached list (kept fresh as <see cref="PromosFor"/> does), else a
    /// build started in the background and awaited at most <paramref name="waitMs"/>. Empty when it isn't ready; the next
    /// call has it. A cold build takes seconds (CaughtUpNew reads every followed show's episodes).
    /// </summary>
    public List<PromoDto> PromosQuick(Viewer v, int waitMs = 600)
    {
        if (_promoCache.ContainsKey(v.User.Id))
        {
            return PromosFor(v);
        }

        var id = v.User.Id;
        var build = Task.Run(() => RebuildPromos(id));
        return build.Wait(waitMs) && _promoCache.TryGetValue(id, out var c) ? c.List : [];
    }

    private void RebuildPromos(Guid userId)
    {
        if (!_promoBuilding.TryAdd(userId, 0))
        {
            return;
        }

        try
        {
            var user = _users.GetUserById(userId);
            if (user is not null)
            {
                _promoDirty.TryRemove(userId, out _);
                _promoCache[userId] = (DateTime.UtcNow, BuildPromos(_viewers.For(user)));
            }
        }
        catch (Exception)
        {
            // Keep serving the old list.
        }
        finally
        {
            _promoBuilding.TryRemove(userId, out _);
        }
    }

    /// <summary>Page load (POST /cantv/clips/warm): build this person's list in the background if it's missing or old.</summary>
    public void WarmPromos(Viewer v)
    {
        if (_promoCache.TryGetValue(v.User.Id, out var c) && DateTime.UtcNow - c.At < PromoTtl && !_promoDirty.ContainsKey(v.User.Id))
        {
            return;
        }

        var id = v.User.Id;
        _ = Task.Run(() => RebuildPromos(id));
    }

    public object TitleSearch(string q, int limit = 20)
    {
        if (string.IsNullOrWhiteSpace(q) || q.Trim().Length < 2)
        {
            return Array.Empty<object>();
        }

        return _library.GetItemList(new InternalItemsQuery
        {
            SearchTerm = q.Trim(),
            IncludeItemTypes = [BaseItemKind.Movie, BaseItemKind.Series],
            Recursive = true,
            Limit = limit,
        }).Select(i => new
        {
            itemId = i.Id.ToString("N"),
            key = _index.GetKey(i)?.ToString(),
            name = i.Name,
            year = i.ProductionYear,
            type = i is Series ? "Series" : "Movie",
            anime = IsAnime(i),
        }).Where(x => x.key is not null).ToList();
    }

    public object PromoAdminList() => _store.Promos(false).Select(p =>
    {
        var name = NameOfKey(p.MediaKey, out var itemId);
        var active = (p.StartsAt is null || string.CompareOrdinal(p.StartsAt, Store.Now()) <= 0) && (p.EndsAt is null || string.CompareOrdinal(p.EndsAt, Store.Now()) > 0);
        return new
        {
            id = p.Id,
            mediaKey = p.MediaKey,
            name = name ?? p.MediaKey,
            itemId,
            missing = name is null,
            label = p.Label,
            note = p.Note,
            audience = p.Audience,
            groupIds = p.GroupIds,
            userIds = p.UserIds,
            animeAware = p.AnimeAware,
            startsAt = p.StartsAt,
            endsAt = p.EndsAt,
            priority = p.Priority,
            active,
            createdBy = Name(p.CreatedBy),
            createdAt = p.CreatedAt,
            updatedAt = p.UpdatedAt,
        };
    }).ToList();

    private static readonly string[] Labels = ["auto", "recommended", "newSeason", "newEpisode", "justAdded", "custom"];

    public long SavePromo(Viewer admin, long id, PromoRequest r)
    {
        var k = CommentService.ParseKey(r.MediaKey);
        if (k.Kind is not (KeyKind.Movie or KeyKind.Series) || !_index.ThreadExists(k))
        {
            throw new ApiException(404, "not_found", "pick a movie or show from this library");
        }

        var label = Labels.Contains(r.Label) ? r.Label! : "auto";
        if (label == "custom" && string.IsNullOrWhiteSpace(r.Note))
        {
            throw new ApiException(400, "validation", "a custom label needs its text");
        }

        var audience = r.Audience is "targets" ? "targets" : "all";
        var groups = (r.GroupIds ?? []).Where(g => g > 0).Distinct().ToArray();
        var users = (r.UserIds ?? []).Select(u => u.Replace("-", string.Empty, StringComparison.Ordinal).ToLowerInvariant()).Where(u => u.Length == 32).Distinct().ToArray();
        if (audience == "targets" && groups.Length == 0 && users.Length == 0)
        {
            throw new ApiException(400, "validation", "choose at least one group or person, or send it to everyone");
        }

        static string? Iso(string? s) => DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d)
            ? d.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture) : null;
        var existing = id == 0 ? null : _store.GetPromo(id) ?? throw new ApiException(404, "not_found", "no such promotion");
        var row = new PromoRow(
            id,
            k.ToString(),
            label,
            string.IsNullOrWhiteSpace(r.Note) ? null : r.Note.Trim()[..Math.Min(80, r.Note.Trim().Length)],
            audience,
            groups,
            users,
            r.AnimeAware ?? true,
            Iso(r.StartsAt),
            Iso(r.EndsAt),
            Math.Clamp(r.Priority ?? 0, -100, 100),
            existing?.CreatedBy ?? admin.Id,
            existing?.CreatedAt ?? Store.Now(),
            Store.Now());
        var newId = _store.SavePromo(row);
        _store.Log(admin.Id, id == 0 ? "promo.create" : "promo.update", $"promo:{newId}", $"{NameOfKey(row.MediaKey, out _)} · {label} · {audience}");
        ForgetPromos();
        return newId;
    }

    public void DeletePromo(Viewer admin, long id)
    {
        var p = _store.GetPromo(id) ?? throw new ApiException(404, "not_found", "no such promotion");
        _store.DeletePromo(id);
        _store.Log(admin.Id, "promo.delete", $"promo:{id}", NameOfKey(p.MediaKey, out _));
        ForgetPromos();
    }

    public long SaveGroup(Viewer admin, long? id, string? name, IEnumerable<string>? members)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ApiException(400, "validation", "a group needs a name");
        }

        var ids = (members ?? []).Select(u => u.Replace("-", string.Empty, StringComparison.Ordinal).ToLowerInvariant()).Where(u => u.Length == 32).ToList();
        try
        {
            var gid = _store.SaveGroup(id, name.Trim()[..Math.Min(40, name.Trim().Length)], ids);
            _store.Log(admin.Id, id is null ? "group.create" : "group.update", $"group:{gid}", $"{name.Trim()} ({ids.Count})");
            ForgetPromos();
            return gid;
        }
        catch (Microsoft.Data.Sqlite.SqliteException e) when (e.SqliteErrorCode == 19)
        {
            throw new ApiException(409, "exists", "a group with that name already exists");
        }
    }

    public void DeleteGroup(Viewer admin, long id)
    {
        _store.DeleteGroup(id);
        _store.Log(admin.Id, "group.delete", $"group:{id}", null);
        ForgetPromos();
    }

    /// <summary>
    /// What Home's banner leads with for this person: admin promotions aimed at them (best first), then "New episode" /
    /// "New season" of shows they're watching. Titles they rated Ass/Bad or marked Not interested never show.
    /// </summary>
    public List<PromoDto> PromosFor(Viewer v)
    {
        if (_promoCache.TryGetValue(v.User.Id, out var c) && DateTime.UtcNow - c.At < PromoStaleMax)
        {
            if (DateTime.UtcNow - c.At >= PromoTtl || _promoDirty.ContainsKey(v.User.Id))
            {
                var id = v.User.Id;
                _ = Task.Run(() => RebuildPromos(id));
            }

            return c.List;
        }

        var list = BuildPromos(v);
        _promoCache[v.User.Id] = (DateTime.UtcNow, list);
        return list;
    }

    private List<PromoDto> BuildPromos(Viewer v)
    {
        var cfg = Plugin.Instance!.Configuration;
        var max = Math.Clamp(cfg.PromoMax, 0, 20);
        var avoid = _store.DismissalsOf(v.Id).Select(d => d.Key)
            .Concat(_store.RatingsOfUser(v.Id, 5000).Where(r => r.Value <= 2).Select(r => r.Key))
            .ToHashSet(StringComparer.Ordinal);
        var groups = _store.GroupsOf(v.Id);
        var list = new List<PromoDto>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        double? animeShare = null;

        foreach (var p in _store.Promos(true))
        {
            if (list.Count >= max)
            {
                break;
            }

            if (p.Audience == "targets" && !p.UserIds.Contains(v.Id) && !p.GroupIds.Any(groups.Contains))
            {
                continue;
            }

            if (avoid.Contains(p.MediaKey) || !seen.Add(p.MediaKey))
            {
                continue;
            }

            var title = VisibleTitle(p.MediaKey, v.User);
            if (title is null)
            {
                continue;
            }

            if (p.AnimeAware && IsAnime(title))
            {
                animeShare ??= SummaryOf(v.User).AnimeShare;
                if (animeShare < cfg.AnimeAwareMinShare && !Started(v.User, title))
                {
                    continue;
                }
            }

            var label = p.Label == "auto" ? AutoLabel(v.User, title) : p.Label;
            list.Add(Dto(p.Id, title, p.MediaKey, label, p.Note, "admins"));
        }

        if (cfg.AutoNewForYou && list.Count < max)
        {
            foreach (var (title, label) in NewForYou(v.User))
            {
                if (list.Count >= max)
                {
                    break;
                }

                var key = _index.GetKey(title)?.ToString();
                if (key is null || avoid.Contains(key) || !seen.Add(key))
                {
                    continue;
                }

                list.Add(Dto(null, title, key, label, null, "auto"));
            }
        }

        return list;
    }

    private PromoDto Dto(long? id, BaseItem title, string key, string label, string? note, string by) => new(
        id,
        title.Id.ToString("N"),
        key,
        title.Name,
        title is Series ? "Series" : "Movie",
        title.ProductionYear,
        label,
        label switch
        {
            "newSeason" => "New season",
            "newEpisode" => "New episode",
            "justAdded" => "Just added",
            "custom" => note ?? "Recommended by admins",
            _ => "Recommended by admins",
        },
        label == "custom" ? null : note,
        by,
        ScheduleService.Dto(_schedule.Of(title)));

    private bool Started(User user, BaseItem title)
    {
        if (title is Movie)
        {
            var d = _userData.GetUserData(user, title);
            return d is not null && (d.Played || d.PlaybackPositionTicks > 0);
        }

        return _library.GetItemList(new InternalItemsQuery(user)
        {
            AncestorIds = [title.Id],
            IncludeItemTypes = [BaseItemKind.Episode],
            IsPlayed = true,
            Recursive = true,
            Limit = 1,
        }).Count > 0;
    }

    /// <summary>New season / New episode (from this person's own progress) / Just added / Recommended.</summary>
    private string AutoLabel(User user, BaseItem title)
    {
        var since = DateTime.UtcNow.AddDays(-Window);
        if (title is not Series)
        {
            return title.DateCreated >= since ? "justAdded" : "recommended";
        }

        var fresh = _library.GetItemList(new InternalItemsQuery(user)
        {
            AncestorIds = [title.Id],
            IncludeItemTypes = [BaseItemKind.Episode],
            MinDateCreated = since,
            Recursive = true,
            Limit = 300,
        }).OfType<Episode>().ToList();
        if (title.DateCreated >= since)
        {
            return "justAdded";
        }

        if (fresh.Count == 0)
        {
            return "recommended";
        }

        var played = PlayedEpisodes(user, title);
        if (played.Count > 0 && CaughtUpNew(user, title) is { } caught)
        {
            return caught.Label;
        }

        // Not started (or nothing new since their last play): a whole season added recently reads as a new season.
        var newest = fresh.Where(e => e.ParentIndexNumber is > 0).MaxBy(e => e.ParentIndexNumber ?? 0);
        if (newest?.ParentIndexNumber is int season && season > 1 && SeasonIsNew(user, title, season, since))
        {
            return "newSeason";
        }

        return played.Count > 0 ? "recommended" : "newEpisode";
    }

    private List<Episode> PlayedEpisodes(User user, BaseItem series) => _library.GetItemList(new InternalItemsQuery(user)
    {
        AncestorIds = [series.Id],
        IncludeItemTypes = [BaseItemKind.Episode],
        IsPlayed = true,
        Recursive = true,
        Limit = 3000,
    }).OfType<Episode>().ToList();

    /// <summary>
    /// "newSeason" / "newEpisode" when this person is caught up and something new arrived (owner, Dec 1 2026; "Netflix doesn't
    /// have that"): episodes past the furthest one they played, added inside the window and after their last play, with every
    /// earlier episode played. Old episodes filled in behind their position don't count. "newSeason" only when the first new
    /// episode opens a season after the one they finished. Season 0 and missing episodes are left out; several versions of one
    /// episode count once. Returns the newest arrival too, for ordering. Null = not watching, not caught up, or nothing new.
    /// </summary>
    private (string Label, DateTime At)? CaughtUpNew(User user, BaseItem series)
    {
        // Played first: most followed-show candidates have none for this viewer, and then the full episode list isn't needed.
        var playedIds = PlayedEpisodes(user, series).Select(e => e.Id).ToHashSet();
        if (playedIds.Count == 0)
        {
            return null;
        }

        var since = DateTime.UtcNow.AddDays(-Window);
        var eps = _library.GetItemList(new InternalItemsQuery(user)
        {
            AncestorIds = [series.Id],
            IncludeItemTypes = [BaseItemKind.Episode],
            IsVirtualItem = false,
            Recursive = true,
            Limit = 5000,
        }).OfType<Episode>().Where(e => e.ParentIndexNumber is > 0 && e.IndexNumber is not null).ToList();
        if (eps.Count == 0)
        {
            return null;
        }

        var byPos = eps.GroupBy(e => (S: e.ParentIndexNumber!.Value, E: e.IndexNumber!.Value))
            .Select(g => (Pos: g.Key, Played: g.Any(e => playedIds.Contains(e.Id)), Added: g.Min(e => e.DateCreated), Any: g.First()))
            .OrderBy(x => x.Pos.S).ThenBy(x => x.Pos.E).ToList();
        var furthestIdx = byPos.FindLastIndex(x => x.Played);
        if (furthestIdx < 0)
        {
            return null;   // never watched it
        }

        var lastEp = _library.GetItemList(new InternalItemsQuery(user)
        {
            AncestorIds = [series.Id],
            IncludeItemTypes = [BaseItemKind.Episode],
            IsPlayed = true,
            Recursive = true,
            OrderBy = [(ItemSortBy.DatePlayed, Jellyfin.Database.Implementations.Enums.SortOrder.Descending)],
            Limit = 1,
        }).FirstOrDefault();
        var lastPlay = (lastEp is null ? null : _userData.GetUserData(user, lastEp)?.LastPlayedDate) ?? DateTime.MinValue;

        var fresh = byPos.Skip(furthestIdx + 1).Where(x => !x.Played && x.Added >= since && x.Added > lastPlay).ToList();
        if (fresh.Count == 0)
        {
            return null;
        }

        var firstNew = byPos.IndexOf(fresh[0]);
        if (byPos.Take(firstNew).Any(x => !x.Played))
        {
            return null;   // earlier episodes still unwatched: Next Up / Continue Watching cover it
        }

        var label = fresh[0].Pos.S > byPos[furthestIdx].Pos.S ? "newSeason" : "newEpisode";
        return (label, fresh.Max(x => x.Added));
    }

    private bool SeasonIsNew(User user, BaseItem series, int season, DateTime since)
    {
        var all = _library.GetItemList(new InternalItemsQuery(user)
        {
            AncestorIds = [series.Id],
            IncludeItemTypes = [BaseItemKind.Episode],
            Recursive = true,
            Limit = 3000,
        }).OfType<Episode>().Where(e => e.ParentIndexNumber == season).ToList();
        return all.Count > 0 && all.All(e => e.DateCreated >= since);
    }

    /// <summary>Shows this person is caught up on that got a new episode or season (CaughtUpNew), newest arrival first.</summary>
    private List<(BaseItem Title, string Label)> NewForYou(User user)
    {
        var since = DateTime.UtcNow.AddDays(-Window);
        var seriesIds = _library.GetItemList(new InternalItemsQuery(user)
        {
            IncludeItemTypes = [BaseItemKind.Episode],
            MinDateCreated = since,
            IsVirtualItem = false,
            Recursive = true,
            Limit = 1000,
        }).OfType<Episode>().Where(e => e.SeriesId != Guid.Empty).GroupBy(e => e.SeriesId)
            .OrderByDescending(g => g.Max(e => e.DateCreated)).Take(40).Select(g => g.First().Series).OfType<Series>().ToList();
        var found = new List<(BaseItem Title, string Label, DateTime At)>();
        foreach (var series in seriesIds)
        {
            if (CaughtUpNew(user, series) is { } c)
            {
                found.Add((series, c.Label, c.At));
            }
        }

        return found.OrderByDescending(f => f.At).Select(f => (f.Title, f.Label)).ToList();
    }

}

public sealed class PromoRequest
{
    public string? MediaKey { get; set; }

    public string? Label { get; set; }

    public string? Note { get; set; }

    public string? Audience { get; set; }

    public long[]? GroupIds { get; set; }

    public string[]? UserIds { get; set; }

    public bool? AnimeAware { get; set; }

    public string? StartsAt { get; set; }

    public string? EndsAt { get; set; }

    public int? Priority { get; set; }
}

public sealed class GroupRequest
{
    public string? Name { get; set; }

    public string[]? Members { get; set; }
}

public sealed class TasteEditRequest
{
    public int? Value { get; set; }

    public bool? On { get; set; }
}
