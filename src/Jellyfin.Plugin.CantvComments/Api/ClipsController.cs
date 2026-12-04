using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Plugin.CantvComments.Services;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.CantvComments.Api;

/// <summary>Per-person preview clips (hover cards, hero, details) and the hover card's facts.</summary>
[ApiController]
[Authorize]
[Route("cantv/clips")]
public sealed class ClipsController : CantvControllerBase
{
    private static readonly string[] Slots = ["card", "hero", "details", "episode"];

    /// <summary>
    /// slot=episode (0.5.33): an episode or season id → its show and that season number. Anything else (a show, a movie,
    /// specials, an episode without a season number) → no season, so no clip: an episode tile stays still rather than play a
    /// whole-series trailer that may show later seasons (owner via Selfish, Dec 2 2026).
    /// </summary>
    private (BaseItem? Title, int? Season, int? Episode) EpisodeTarget(Guid id, Jellyfin.Database.Implementations.Entities.User user)
    {
        var item = _library.GetItemById(id);
        var (season, episode) = item switch
        {
            Episode e => (e.ParentIndexNumber ?? e.Season?.IndexNumber, e.IndexNumber),
            Season s => (s.IndexNumber, (int?)null),
            _ => ((int?)null, (int?)null),
        };
        return season is int n && n > 0 ? (_clips.TitleOf(id, user), n, episode) : (null, null, null);
    }
    private static readonly TimeSpan FactsTtl = TimeSpan.FromMinutes(15);
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, (DateTime At, string? Quality, bool Spatial, int? Seasons, string? Badge)> Facts = new();

    private readonly ClipService _clips;
    private readonly ViewerFactory _viewers;
    private readonly ILibraryManager _library;
    private readonly IUserDataManager _userData;
    private readonly LangService _langs;
    private readonly ScheduleService _schedule;
    private readonly SeerrService _seerr;
    private readonly AdminService _admin;
    private readonly IUserManager _users;

    public ClipsController(ClipService clips, ViewerFactory viewers, ILibraryManager library, IUserDataManager userData, LangService langs, ScheduleService schedule, AdminService admin, IUserManager users, SeerrService seerr)
    {
        _seerr = seerr;
        _users = users;
        _admin = admin;
        _schedule = schedule;
        _langs = langs;
        _clips = clips;
        _viewers = viewers;
        _library = library;
        _userData = userData;
    }

    /// <summary>
    /// One pick per requested title (movie/series/season/episode ids, comma-separated, max 60), keyed by the id as sent.
    /// playable=true (default) only returns clips that have a web copy; nothing is ever transcoded for a preview.
    /// </summary>
    [HttpGet("pick")]
    public ActionResult PickMany([FromQuery] string? ids, [FromQuery] string? slot, [FromQuery] string? aspect, [FromQuery] bool playable = true, [FromQuery] string? lang = null, [FromQuery] string? codecs = null)
        => Run(_viewers, v =>
        {
            var s = Slots.Contains(slot) ? slot! : "card";
            var a = aspect == "9x16" ? "9x16" : "16x9";
            var cs = ClipService.ParseCodecs(codecs);
            var result = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (var raw in (ids ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().Take(60))
            {
                var (title, season, episode) = !Guid.TryParse(raw, out var g) ? (null, null, null)
                    : s == "episode" ? EpisodeTarget(g, v.User) : (_clips.TitleOf(g, v.User), (int?)null, (int?)null);
                var p = title is null ? null : _clips.PickFor(v.User, title, s, a, playable, v.User.AudioLanguagePreference ?? lang, cs, season, episode);
                if (p is not null)
                {
                    result[raw] = Dto(title!, p);
                }
                else
                {
                    // No clip: the title's store video plays instead (hover cards, Home banner). Details pages do their own trailer,
                    // so there only hand-made store previews count (Colorful Stage, Nov 24 2026). Episode tiles: that season's entries only.
                    var tp = title is not null ? ClipService.TrailerFor(title, v.User, lang, title is Series ? _clips.ProgressOf(v.User, title) : null, cs, previewsOnly: s == "details", onlySeason: season) : null;
                    result[raw] = tp is null ? null : TrailerDto(title!, tp);
                }
            }

            return new { slot = s, aspect = a, picks = result };
        });

    /// <summary>Called once when the site loads: starts building this person's taste profile in the background.</summary>
    [HttpPost("warm")]
    public ActionResult Warm()
        => Run(_viewers, v =>
        {
            _clips.AffinityOf(v.User);
            _admin.WarmPromos(v);
            return null;
        });

    /// <summary>
    /// A trimmed HLS master for native players (0.4.20): only the video variant and ONE audio rendition, no subtitle group,
    /// absolute URIs. ffmpeg/libmpv download every rendition playlist before playing; Netflix clip masters carry up to
    /// 14 audio + 30 subtitle renditions, which took longer than the client's start timeout (Cyberpunk: Edgerunners).
    /// {id} = a clip's extraId; or ?url=/web/trailers/…/master.m3u8.txt for any HLS copy in the store (Apple trailers).
    /// audio = language code; missing/unknown → the viewer's Jellyfin audio preference if present, else DEFAULT=YES.
    /// </summary>
    [HttpGet("master/{id?}")]
    public ActionResult Master([FromRoute] string? id, [FromQuery] string? url, [FromQuery] string? audio)
    {
        var viewer = _viewers.From(User);
        if (viewer is null)
        {
            return Error(401, "unauthorized", "sign in as a user");
        }

        string? rel = null; // path under /web/trailers, without query
        if (!string.IsNullOrEmpty(id) && Guid.TryParse(id, out var extraId))
        {
            var extra = _library.GetItemById(extraId);
            var title = extra is null || extra.OwnerId == Guid.Empty ? null : _clips.TitleOf(extra.OwnerId, viewer.User);
            var hls = title is null ? null : ClipService.WebHls(ClipService.StoreKey(title), extraId);
            rel = hls?.Split('?')[0];
        }
        else if (!string.IsNullOrEmpty(url))
        {
            rel = url.Split('?')[0];
        }

        var prefix = ClipService.TrailerUrl + "/";
        if (rel is null || !rel.StartsWith(prefix, StringComparison.Ordinal) || rel.Contains("..", StringComparison.Ordinal)
            || !rel.EndsWith(".m3u8.txt", StringComparison.Ordinal))
        {
            return Error(404, "not_found", "no HLS copy for that clip");
        }

        var file = Path.Combine(ClipService.TrailerDir, rel[prefix.Length..]);
        if (!System.IO.File.Exists(file))
        {
            return Error(404, "not_found", "no HLS copy for that clip");
        }

        var proto = Request.Headers["X-Forwarded-Proto"].FirstOrDefault() ?? Request.Scheme;
        var baseUrl = proto + "://" + Request.Host.Value + rel[..(rel.LastIndexOf('/') + 1)];
        var ver = "?v=" + System.IO.File.GetLastWriteTimeUtc(file).Ticks.ToString("x", System.Globalization.CultureInfo.InvariantCulture);
        var text = ClipService.TrimMaster(System.IO.File.ReadAllLines(file), baseUrl, ver, audio, viewer.User.AudioLanguagePreference);
        if (text is null)
        {
            return Error(404, "not_found", "that HLS copy has no video variant");
        }

        Response.Headers.CacheControl = "private, max-age=300";
        return Content(text, "application/vnd.apple.mpegurl; charset=utf-8");
    }

    /// <summary>All of a title's previews this person may see, in play order (best first). Playable (web copy) only.</summary>
    [HttpGet("list/{id}")]
    public ActionResult List([FromRoute] string id, [FromQuery] string? slot, [FromQuery] string? aspect, [FromQuery] string? lang = null, [FromQuery] string? codecs = null)
        => Run(_viewers, v =>
        {
            var s = Slots.Contains(slot) ? slot! : "details";
            var title = Guid.TryParse(id, out var g) ? _clips.TitleOf(g, v.User) : null;
            if (title is null)
            {
                throw new ApiException(404, "not_found", "no such movie or show");
            }

            // slot=episode (0.5.33): only the episode's/season's own season; a show or movie id gets an empty list.
            var (_, season, episode) = s == "episode" ? EpisodeTarget(g, v.User) : (null, null, null);
            if (s == "episode" && season is null)
            {
                return new { slot = s, clips = new List<object>() };
            }

            var cs = ClipService.ParseCodecs(codecs);
            var ranked = _clips.RankFor(v.User, title, s, aspect == "9x16" ? "9x16" : "16x9", true, v.User.AudioLanguagePreference ?? lang, cs, season, episode);
            if (ranked.Count > 0)
            {
                return new { slot = s, clips = ranked.Select(p => Dto(title, p)).ToList() };
            }

            // No Jellyfin clips: the store's hand-made previews in play order (outside details also teasers/trailers), at most 12.
            // Store trailers only outside the details page (discover.js plays those itself there).
            var prog = title is Series ? _clips.ProgressOf(v.User, title) : null;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var store = new List<object>();
            for (var i = 0; i < 12; i++)
            {
                var tp = ClipService.TrailerFor(title, v.User, lang, prog, cs, previewsOnly: s == "details", skip: seen, onlySeason: season);
                if (tp is null || !seen.Add(tp.Item))
                {
                    break;
                }

                store.Add(TrailerDto(title, tp));
            }

            return new { slot = s, clips = store };
        });

    /// <summary>"New episodes every &lt;day&gt;" for a show still airing weekly / every other week; null otherwise.</summary>
    [HttpGet("schedule/{id}")]
    public ActionResult Schedule([FromRoute] string id)
        => Run(_viewers, v =>
        {
            var title = Guid.TryParse(id, out var g) ? _clips.TitleOf(g, v.User) : null;
            if (title is null)
            {
                throw new ApiException(404, "not_found", "no such movie or show");
            }

            return new { id = title.Id.ToString("N"), schedule = ScheduleService.Dto(_schedule.Of(title)) };
        });

    /// <summary>Everything the hover card shows for one title, plus its card preview pick.</summary>
    [HttpGet("card/{id}")]
    public ActionResult Card([FromRoute] string id, [FromQuery] string? lang = null, [FromQuery] string? codecs = null)
        => Run(_viewers, v =>
        {
            var title = Guid.TryParse(id, out var g) ? _clips.TitleOf(g, v.User) : null;
            if (title is null)
            {
                throw new ApiException(404, "not_found", "no such movie or show");
            }

            var sw = System.Diagnostics.Stopwatch.StartNew();
            var cs = ClipService.ParseCodecs(codecs);
            var ranked = _clips.RankFor(v.User, title, "card", "16x9", true, v.User.AudioLanguagePreference ?? lang, cs);
            var pick = ranked.Count > 0 ? ranked[0] : null;
            var trailer = pick is null ? ClipService.TrailerFor(title, v.User, lang, title is Series ? _clips.ProgressOf(v.User, title) : null, cs) : null;
            var tRank = sw.ElapsedMilliseconds;
            var data = _userData.GetUserData(v.User, title);
            var moods = _clips.MoodsOf(title.Id).Take(3).ToArray();
            // Title facts (same for everyone) are cached: for a long show they cost several episode queries.
            if (!Facts.TryGetValue(title.Id, out var f) || DateTime.UtcNow - f.At > FactsTtl)
            {
                var (q, sp) = Quality(title, v);
                int? sc = null;
                if (title is Series)
                {
                    sc = _library.GetItemList(new InternalItemsQuery(v.User)
                    {
                        ParentId = title.Id,
                        IncludeItemTypes = [BaseItemKind.Season],
                        IsVirtualItem = false,
                    }).Count(s => (s.IndexNumber ?? 0) > 0);
                }

                f = (DateTime.UtcNow, q, sp, sc, BadgeOf(title, v)?.Kind);
                Facts[title.Id] = f;
            }

            var (quality, spatial, seasons) = (f.Quality, f.Spatial, f.Seasons);
            var tFacts = sw.ElapsedMilliseconds;
            var langs = _langs.Flags(title, v.User, lang);
            var tLangs = sw.ElapsedMilliseconds;

            return new
            {
                id = title.Id.ToString("N"),
                type = title is Series ? "series" : "movie",
                name = title.Name,
                year = title.ProductionYear,
                // 0.5.46: series span "2018–2021" / "2018–" (Continuing) / "2018".
                endYear = title is Series ? title.EndDate?.Year : null,
                status = (title as Series)?.Status?.ToString(),
                officialRating = title.OfficialRating,
                runTimeTicks = title is Series ? null : title.RunTimeTicks,
                seasons,
                quality,
                spatial,
                badge = ViewerBadge(title, v)?.Kind,
                // "New episodes every <day>": next expected arrival (UTC); the client shows its weekday in local time.
                schedule = ScheduleService.Dto(_schedule.Of(title)),
                moods = moods.Length > 0 ? moods : (title.Genres ?? []).Take(3).ToArray(),
                moodsFrom = moods.Length > 0 ? "netflix" : "genres",
                hasLogo = title.HasImage(ImageType.Logo),
                hasBackdrop = title.HasImage(ImageType.Backdrop),
                isFavorite = data?.IsFavorite == true,
                langs,
                ms = new { rank = tRank, facts = tFacts - tRank, langs = tLangs - tFacts },
                played = data?.Played == true,
                clip = pick is not null ? Dto(title, pick) : trailer is not null ? TrailerDto(title, trailer) : null,
                // The browser draws one of these on every hover (weight = e^(3·(score − best))), no server round trip.
                clips = ranked.Take(8).Select(p => new { clip = Dto(title, p), weight = Math.Round(Math.Exp(3 * (p.Score - ranked[0].Score)), 4) }),
            };
        });

    private static object Dto(BaseItem title, ClipService.Pick p) => new
    {
        titleId = title.Id.ToString("N"),
        extraId = p.Clip.Id.ToString("N"),
        name = p.Clip.Name,
        kind = p.Clip.Kind,
        aspect = p.Clip.Aspect,
        moment = p.Clip.Moment,
        season = p.Clip.Season,
        // 0.5.33: "tag" | "folder" | "name" (null when season is null); episode = the episode it comes from, when known.
        seasonFrom = p.Clip.Season is null ? null : p.Clip.SeasonFrom,
        episode = p.Clip.Episode,
        runTimeTicks = p.Clip.RunTimeTicks,
        width = p.Clip.Width,
        height = p.Clip.Height,
        hls = p.Hls,
        // A hand-dropped clip (0.5.16): a plain MP4 (only when hls is null). Clients that only read hls show the still.
        mp4 = p.Hls is null ? p.Mp4 : null,
        crop = p.Hls is not null ? ClipService.CropOf(ClipService.StoreKey(title), p.Clip.Id) is double cr ? Math.Round(cr, 3) : (double?)null
            : p.Mp4 is not null ? ClipService.AutoLeadOf(p.Clip.Id).Zoom : null,
        tagged = p.Clip.Tagged,
        alternatives = p.Alternatives,
        subsFollow = p.Hls is null ? null : ClipService.SubsFollowOf(ClipService.StoreKey(title), p.Clip.Id),
        // Seconds to skip before showing anything (a rating card, black, logo cards). Players start at max(leadIn, resume).
        // An admin-set start wins (0.5.16).
        leadIn = ClipService.StartOverrideOf(p.Clip.Id.ToString("N"))
            ?? (p.Hls is not null ? ClipService.LeadInOf(ClipService.StoreKey(title), "clips/" + p.Clip.Id.ToString("N") + "/master.m3u8.txt")
                : p.Mp4 is not null ? ClipService.AutoLeadOf(p.Clip.Id).Start : 0),
        source = p.Hls is not null ? "pipeline" : p.Mp4 is not null ? "library" : null,
    };

    /// <summary>A store trailer shaped like a clip pick (kind "trailer", hls or mp4, external subtitles).</summary>
    /// <summary>The id a store preview goes by (DTO extraId, admin start overrides).</summary>
    public static string TrailerId(ClipService.TrailerPick t) => "trailer-" + t.Key + "-" + t.Item + "-" + t.Lang;

    private static object TrailerDto(BaseItem title, ClipService.TrailerPick t) => new
    {
        titleId = title.Id.ToString("N"),
        extraId = TrailerId(t),
        // Hand-made previews keep their own name ("Preview 3"); never "Trailer" or "fan" (owner).
        name = title.Name + (t.Kind == "teaser" ? " - Teaser" : t.Kind is "clip" or "hook" or "preview" ? " - " + (string.IsNullOrWhiteSpace(t.Name) ? "Preview" : t.Name) : " - Trailer"),
        kind = t.Kind,
        aspect = "16x9",
        moment = (string?)null,
        // index.json "season"/"episode" (0.5.33; was always null before).
        season = t.Season,
        seasonFrom = t.Season is null ? null : "store",
        episode = t.Episode,
        runTimeTicks = (long)(t.Duration * 10_000_000),
        hls = t.IsHls ? t.Url : null,
        mp4 = t.IsHls ? null : t.Url,
        hq = t.HqUrl is null ? null : new { url = t.HqUrl, height = t.HqHeight, codec = t.HqCodec, leadIn = ClipService.StartOverrideOf(TrailerId(t)) ?? t.HqLeadIn, crop = t.HqCrop },
        leadIn = ClipService.StartOverrideOf(TrailerId(t)) ?? t.LeadIn,
        lang = t.Lang,
        subs = t.Subs.Select(s => new { lang = s.Lang, url = s.Url, auto = s.Auto }),
        // Letterbox zoom measured by leadin.py (null = not measured yet); hq.crop is the hq file's own.
        crop = t.Crop,
        tagged = false,
        alternatives = 0,
        source = "trailer-store",
    };

    /// <summary>4K/HD and Atmos ("Spatial Audio"), from the movie file or the show's newest episode.</summary>
    private (string? Quality, bool Spatial) Quality(BaseItem title, Viewer v)
    {
        var item = title;
        if (title is Series)
        {
            item = _library.GetItemList(new InternalItemsQuery(v.User)
            {
                AncestorIds = [title.Id],
                IncludeItemTypes = [BaseItemKind.Episode],
                IsVirtualItem = false,
                Recursive = true,
                OrderBy = [(ItemSortBy.DateCreated, SortOrder.Descending)],
                Limit = 1,
            }).FirstOrDefault() ?? title;
        }

        var streams = item.GetMediaStreams();
        var video = streams.FirstOrDefault(s => s.Type == MediaStreamType.Video);
        var quality = video?.Width is int w ? (w >= 3000 ? "4K" : w >= 1200 ? "HD" : null) : null;
        var spatial = streams.Any(s => s.Type == MediaStreamType.Audio &&
            ((s.Profile ?? string.Empty).Contains("Atmos", StringComparison.OrdinalIgnoreCase) || (s.Title ?? string.Empty).Contains("Atmos", StringComparison.OrdinalIgnoreCase)));
        return (quality, spatial);
    }

    /// <summary>
    /// "Recently added" markers for many titles at once (Selfish, Nov 27 2026): the same rule as the hover card's badge.
    /// ids = movie/series ids, comma-separated, max 100. Each id maps to {kind, at, season} or null.
    /// kind: "new" (movie or whole show just added; shown as "Recently Added"), "newSeason", "newEpisodes"; at = when the newest file arrived (UTC); season = the
    /// newest season with new episodes (shows only). Cached 15 min per title. "newEpisodes" and "newSeason" only show to people who
/// have played the show, or when it's popular (owner, Nov 27 2026; see <see cref="Shows"/>).
    /// </summary>
    [HttpGet("badges")]
    public ActionResult Badges([FromQuery] string? ids)
        => Run(_viewers, v =>
        {
            var result = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (var raw in (ids ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().Take(100))
            {
                var title = Guid.TryParse(raw, out var g) ? _clips.TitleOf(g, v.User) : null;
                var b = title is null ? null : ViewerBadge(title, v);

                result[raw] = b is null ? null : new { kind = b.Kind, at = DateTime.SpecifyKind(b.At, DateTimeKind.Utc), season = b.Season };
            }

            var cfg = Plugin.Instance?.Configuration;
            return new { badges = result, style = new { bg = Hex(cfg?.BadgeBg, "#FFFFFF"), fg = Hex(cfg?.BadgeFg, "#141414") } };
        });

    // Show id -> how many people played it in the last 30 days. One pass over everyone's recent plays, rebuilt in the
    // background every 30 min (a per-show count across all users cost seconds per request).
    private static volatile Dictionary<Guid, int>? _watchers;
    private static DateTime _watchersAt = DateTime.MinValue;
    private static int _watchersBuilding;

    /// <summary>
    /// "New Episodes" and "New Season" only for people who have played the show (finished or started an episode), or
    /// when the show is popular: at least 3 people played it in the last 30 days (owner, Nov 27 2026; New Season too
    /// since 0.5.15). Counts only, never who. "Recently Added" shows to everyone.
    /// </summary>
    private bool Shows(string? kind, BaseItem title, Viewer v)
    {
        if (kind != "newEpisodes" && kind != "newSeason")
        {
            return true;
        }

        if (_clips.ProgressOf(v.User, title).Started)
        {
            return true;
        }

        var w = _watchers;
        if ((w is null || DateTime.UtcNow - _watchersAt > TimeSpan.FromMinutes(30)) && Interlocked.Exchange(ref _watchersBuilding, 1) == 0)
        {
            _ = Task.Run(() =>
            {
                try
                {
                    _watchers = CountWatchers();
                    _watchersAt = DateTime.UtcNow;
                }
                finally
                {
                    Interlocked.Exchange(ref _watchersBuilding, 0);
                }
            });
        }

        // Until the first count is ready (a minute after a restart), only people who watch the show see it.
        return w is not null && w.TryGetValue(title.Id, out var n) && n >= 3;
    }

    private Dictionary<Guid, int> CountWatchers()
    {
        var since = DateTime.UtcNow.AddDays(-30);
        var counts = new Dictionary<Guid, int>();
        foreach (var user in _users.GetUsers())
        {
            var shows = new HashSet<Guid>();
            foreach (var ep in _library.GetItemList(new InternalItemsQuery(user)
            {
                IncludeItemTypes = [BaseItemKind.Episode],
                IsVirtualItem = false,
                Recursive = true,
                OrderBy = [(ItemSortBy.DatePlayed, SortOrder.Descending)],
                Limit = 400,
            }).OfType<Episode>())
            {
                if (_userData.GetUserData(user, ep)?.LastPlayedDate is not { } d || d < since)
                {
                    break;
                }

                if (ep.SeriesId != Guid.Empty)
                {
                    shows.Add(ep.SeriesId);
                }
            }

            foreach (var id in shows)
            {
                counts[id] = counts.GetValueOrDefault(id) + 1;
            }
        }

        return counts;
    }

    private static string Hex(string? v, string dflt)
        => v is { Length: 7 } && v[0] == '#' && v.Skip(1).All(Uri.IsHexDigit) ? v.ToUpperInvariant() : dflt;

    private sealed record BadgeInfo(string Kind, DateTime At, int? Season);

    /// <summary>
    /// The badge this viewer sees. "requested" (0.5.28, owner: a small "Request available" tag) wins: the viewer's own Seerr
    /// request arrived and they haven't watched it yet, for 3 days at most (the banner's rule; only ever their own). Else the
    /// title's badge through the per-viewer rules (ForViewer, Shows).
    /// </summary>
    private BadgeInfo? ViewerBadge(BaseItem title, Viewer v)
    {
        if (_seerr.RequestedAt(v.User, title) is { } at)
        {
            return new BadgeInfo("requested", at, null);
        }

        var b = ForViewer(BadgeOf(title, v), title, v);
        return b is not null && Shows(b.Kind, title, v) ? b : null;
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, (DateTime At, BadgeInfo? B)> BadgeCache = new();

    private BadgeInfo? BadgeOf(BaseItem title, Viewer v)
    {
        if (BadgeCache.TryGetValue(title.Id, out var c) && DateTime.UtcNow - c.At < FactsTtl)
        {
            return c.B;
        }

        var b = Badge(title, v);
        BadgeCache[title.Id] = (DateTime.UtcNow, b);
        return b;
    }

    /// <summary>
    /// The title's badge as this viewer should see it (owner, Nov 28 2026: "since i have been watching this it should say
    /// new eps"). A show the viewer has started never says "Recently Added": it says "New Episodes" when it has episodes
    /// they haven't played that arrived in the window + 7 days, else nothing. "New Season" / "New Episodes" also go away
    /// once they've played every new episode. Titles the viewer hasn't started keep the title's own badge.
    /// </summary>
    private BadgeInfo? ForViewer(BadgeInfo? b, BaseItem title, Viewer v)
    {
        if (b is null || title is not Series || !_clips.ProgressOf(v.User, title).Started)
        {
            return b;
        }

        var days = Math.Clamp(Plugin.Instance?.Configuration.NewWindowDays ?? 14, 1, 120);
        var unplayed = _library.GetItemList(new InternalItemsQuery(v.User)
        {
            AncestorIds = [title.Id],
            IncludeItemTypes = [BaseItemKind.Episode],
            IsVirtualItem = false,
            Recursive = true,
            MinDateCreated = DateTime.UtcNow.AddDays(-(days + 7)),
        }).OfType<Episode>().Where(e => (e.ParentIndexNumber ?? 0) > 0 && _userData.GetUserData(v.User, e)?.Played != true).ToList();
        if (unplayed.Count == 0)
        {
            return null;
        }

        return b.Kind == "new" ? new BadgeInfo("newEpisodes", unplayed.Max(e => e.DateCreated), unplayed.Max(e => e.ParentIndexNumber)) : b;
    }

    /// <summary>"newSeason" / "newEpisodes" (shows) or "new" (movies), from when the files arrived.</summary>
    private BadgeInfo? Badge(BaseItem title, Viewer v)
    {
        var now = DateTime.UtcNow;
        // Admin page setting "New looks back (days)" (default 14); a new season = none of it older than that + 7 days.
        var days = Math.Clamp(Plugin.Instance?.Configuration.NewWindowDays ?? 14, 1, 120);
        if (title is not Series)
        {
            return now - title.DateCreated < TimeSpan.FromDays(days) ? new BadgeInfo("new", title.DateCreated, null) : null;
        }

        var eps = _library.GetItemList(new InternalItemsQuery(v.User)
        {
            AncestorIds = [title.Id],
            IncludeItemTypes = [BaseItemKind.Episode],
            IsVirtualItem = false,
            Recursive = true,
            MinDateCreated = now.AddDays(-(days + 7)),
        }).OfType<Episode>().Where(e => (e.ParentIndexNumber ?? 0) > 0).ToList();
        if (eps.Count == 0 || eps.Max(e => e.DateCreated) < now.AddDays(-days))
        {
            return null;
        }

        var latestSeason = eps.Max(e => e.ParentIndexNumber ?? 0);
        var newest = eps.Max(e => e.DateCreated);
        // A whole show that just arrived (none of its episodes older than the window + 7 days) is "Recently Added",
        // like a movie, not "New Episodes" (owner, Nov 27 2026).
        var oldest = _library.GetItemList(new InternalItemsQuery(v.User)
        {
            AncestorIds = [title.Id],
            IncludeItemTypes = [BaseItemKind.Episode],
            IsVirtualItem = false,
            Recursive = true,
            OrderBy = [(ItemSortBy.DateCreated, SortOrder.Ascending)],
            Limit = 1,
        }).FirstOrDefault();
        if (oldest is null || oldest.DateCreated >= now.AddDays(-(days + 7)))
        {
            return new BadgeInfo("new", newest, latestSeason);
        }

        if (latestSeason > 1)
        {
            // A new season = every episode of it arrived recently (none before the window).
            var season = _library.GetItemList(new InternalItemsQuery(v.User)
            {
                AncestorIds = [title.Id],
                IncludeItemTypes = [BaseItemKind.Episode],
                IsVirtualItem = false,
                Recursive = true,
                ParentIndexNumber = latestSeason,
            });
            var older = season.Where(e => e.DateCreated < now.AddDays(-(days + 7))).ToList();
            if (older.Count == 0)
            {
                return new BadgeInfo("newSeason", newest, latestSeason);
            }
        }

        return new BadgeInfo("newEpisodes", newest, latestSeason);
    }
}
