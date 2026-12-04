using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Drawing;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.CantvComments.Services;

/// <summary>
/// The apps' Home, built on the server (0.5.17, owner Nov 28 2026; spec plans/sampler-home-api.md, from Selfish's
/// home-rows.md, browse-tabs.md → Home and home-more-rows.md). Reads the account's homeRows (DisplayPreferences
/// usersettings / client selfish) and discover.py's blob (DisplayPreferences cantv-discover), never writes either.
/// Clients keep their own Home as the fallback.
/// </summary>
public sealed partial class HomeService
{
    private const int RowMin = 8;          // generated rows need 8 titles after filtering (owner, Nov 28 2026)
    private const int RowCap = 20;
    private const int BatchRows = 4;
    private const int BatchSeeds = 8;
    private const int RoundBatches = 6;

    /// <summary>"more" batches Home carries inline (0.5.29), and how long Home waits for the visit's pools to make them.</summary>
    private const int InlineBatches = 2;

    private static readonly TimeSpan InlineWait = TimeSpan.FromMilliseconds(400);
    private static readonly TimeSpan VisitIdle = TimeSpan.FromHours(2);

    private readonly ILibraryManager _library;
    private readonly IUserDataManager _userData;
    private readonly IDisplayPreferencesManager _prefs;
    private readonly IImageProcessor _images;
    private readonly IServerApplicationHost _host;
    private readonly TasteService _taste;
    private readonly SeenService _seen;
    private readonly AdminService _admin;
    private readonly ScheduleService _schedule;
    private readonly SeerrService _seerr;
    private readonly ILogger<HomeService> _log;

    private readonly ConcurrentDictionary<string, Visit> _visits = new(StringComparer.Ordinal);

    public HomeService(ILibraryManager library, IUserDataManager userData, IDisplayPreferencesManager prefs, IImageProcessor images,
        IServerApplicationHost host, TasteService taste, AdminService admin, ScheduleService schedule, SeerrService seerr, SeenService seen, ILogger<HomeService> log)
    {
        _seerr = seerr;
        _seen = seen;
        _schedule = schedule;
        _library = library;
        _userData = userData;
        _prefs = prefs;
        _images = images;
        _host = host;
        _taste = taste;
        _admin = admin;
        _log = log;
        _userData.UserDataSaved += (_, e) =>
        {
            _catalogs.TryRemove(e.UserId, out (DateTime, List<Title>) _);
            _saved.TryRemove(e.UserId, out (DateTime, List<Saved>) _);
            foreach (var k in _pools.Keys.Where(k => k.User == e.UserId).ToList())
            {
                _pools.TryRemove(k, out (DateTime, Pools) _);
            }
        };
    }

    private string Server => string.IsNullOrWhiteSpace(_host.FriendlyName) ? "Jellyfin" : _host.FriendlyName;

    // ------------------------------------------------------------------ prefs

    /// <summary>Jellyfin's DisplayPreferences id for a string id: MD5 over its UTF-16 bytes, as a Guid (GetMD5).</summary>
    public static Guid PrefId(string id) => new(MD5.HashData(Encoding.Unicode.GetBytes(id)));

    private string? Custom(User user, string id, string client, string key)
    {
        try
        {
            return _prefs.ListCustomItemDisplayPreferences(user.Id, PrefId(id), client).TryGetValue(key, out var v) ? v : null;
        }
        catch (Exception e)
        {
            _log.LogDebug(e, "[cantv-comments] home: can't read {Id}/{Client}", id, client);
            return null;
        }
    }

    private sealed record HomeRow(string Id, bool On);

    private List<CollectionFolder> Libraries(User user)
        => _library.GetUserRootFolder().GetChildren(user, true).OfType<CollectionFolder>()
            .Where(f => f.CollectionType?.ToString().ToLowerInvariant() is "movies" or "tvshows").ToList();

    /// <summary>
    /// The account's Home rows in order, as the apps read them: missing = the default list; a list without "layout":2 is moved
    /// in memory (Discover rows after nextup/top10 and on; latest/recent/favorites/collections off); "genres" goes after
    /// nextup (else continue, else first); other known ids it lacks are appended with their default state. Unknown ids are kept (the client fills them).
    /// </summary>
    private List<HomeRow> RowsOf(User user, List<CollectionFolder> libs)
    {
        var defaults = new List<HomeRow> { new("continue", true), new("nextup", true), new("genres", true), new("top10", true), new("discover:*", true), new("favorites", false) };
        defaults.AddRange(libs.Select(l => new HomeRow("latest:" + l.Id.ToString("N"), false)));
        defaults.Add(new("recent", false));
        defaults.Add(new("collections", false));

        var raw = Custom(user, "usersettings", "selfish", "homeRows");
        List<HomeRow>? rows = null;
        var layout2 = false;
        if (!string.IsNullOrEmpty(raw))
        {
            try
            {
                using var doc = JsonDocument.Parse(raw);
                layout2 = doc.RootElement.TryGetProperty("layout", out var l) && l.ValueKind == JsonValueKind.Number && l.GetInt32() >= 2;
                if (doc.RootElement.TryGetProperty("rows", out var arr) && arr.ValueKind == JsonValueKind.Array)
                {
                    rows = arr.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object && e.TryGetProperty("id", out var i) && i.ValueKind == JsonValueKind.String)
                        .Select(e => new HomeRow(e.GetProperty("id").GetString()!, !e.TryGetProperty("on", out var o) || o.ValueKind != JsonValueKind.False)).ToList();
                }
            }
            catch (JsonException)
            {
                rows = null;
            }
        }

        if (rows is null)
        {
            return defaults;
        }

        if (!layout2)
        {
            rows = rows.Select(r => r.Id.StartsWith("latest:", StringComparison.Ordinal) || r.Id is "recent" or "favorites" or "collections" ? r with { On = false } : r).ToList();
            rows.RemoveAll(r => r.Id == "discover:*");
            var after = rows.FindIndex(r => r.Id == "top10");
            after = after >= 0 ? after : rows.FindIndex(r => r.Id == "nextup");
            after = after >= 0 ? after : rows.FindIndex(r => r.Id == "continue");
            rows.Insert(after + 1, new HomeRow("discover:*", true));
        }

        // 0.5.52 (all clients agree): a stored list without "genres" gets it right after nextup, else after continue,
        // else first; never appended at the end. A list that has it keeps the viewer's position.
        if (rows.All(r => r.Id != "genres"))
        {
            var at = rows.FindIndex(r => r.Id == "nextup");
            at = at >= 0 ? at : rows.FindIndex(r => r.Id == "continue");
            rows.Insert(at + 1, new HomeRow("genres", true));
        }

        foreach (var d in defaults.Where(d => rows.All(r => r.Id != d.Id)))
        {
            rows.Add(d);
        }

        return rows;
    }

    // ------------------------------------------------------------------ the Discover blob

    private sealed record BlobRow(string Kind, List<Guid> Ids, string? Seed, string? Genre, List<JsonElement>? Items);

    private sealed record Blob(Guid? Hero, int? HeroMatch, List<Guid> HeroBecause, List<BlobRow> Rows);

    private Blob? BlobOf(User user)
    {
        var raw = Custom(user, "cantv-discover", "cantv-discover", "rows");
        if (string.IsNullOrEmpty(raw))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(raw);
            var r = doc.RootElement;
            static Guid? G(JsonElement e) => e.ValueKind == JsonValueKind.String && Guid.TryParse(e.GetString(), out var g) ? g : null;
            var rows = new List<BlobRow>();
            if (r.TryGetProperty("rows", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var row in arr.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Object))
                {
                    var kind = row.TryGetProperty("kind", out var k) ? k.GetString() ?? string.Empty : string.Empty;
                    var ids = row.TryGetProperty("ids", out var i) && i.ValueKind == JsonValueKind.Array
                        ? i.EnumerateArray().Select(G).Where(g => g is not null).Select(g => g!.Value).ToList() : [];
                    var items = row.TryGetProperty("items", out var it) && it.ValueKind == JsonValueKind.Array ? it.EnumerateArray().Select(x => x.Clone()).ToList() : null;
                    rows.Add(new BlobRow(kind, ids, row.TryGetProperty("seed", out var s) ? s.GetString() : null,
                        row.TryGetProperty("genre", out var gn) ? gn.GetString() : null, items));
                }
            }

            var because = r.TryGetProperty("heroBecause", out var hb) && hb.ValueKind == JsonValueKind.Array
                ? hb.EnumerateArray().Select(x => x.TryGetProperty("id", out var id) ? G(id) : null).Where(g => g is not null).Select(g => g!.Value).ToList() : [];
            return new Blob(r.TryGetProperty("hero", out var h) ? G(h) : null,
                r.TryGetProperty("heroMatch", out var m) && m.ValueKind == JsonValueKind.Number ? m.GetInt32() : null, because, rows);
        }
        catch (JsonException e)
        {
            _log.LogWarning(e, "[cantv-comments] home: unreadable Discover blob for {User}", user.Username);
            return null;
        }
    }

    // ------------------------------------------------------------------ building Home

    /// <summary>One row of the response. Ids are N-format Jellyfin ids.</summary>
    public sealed class Row
    {
        public required string Key { get; init; }

        public required string Id { get; init; }

        public string? Kind { get; init; }

        public required string Fill { get; init; }

        public string? Group { get; init; }

        public Dictionary<string, object?>? Title { get; set; }

        public List<string>? Ids { get; set; }

        public List<JsonElement>? Items { get; init; }

        public bool Ranked { get; init; }

        public bool NotInterested { get; init; }

        /// <summary>Where the row's View more card goes (browse tabs, Library), e.g. {tab:"library", type:"movies"}.</summary>
        public object? ViewMore { get; set; }

        /// <summary>Extra fields for client rows that need them (the Library grid's sortKey and query).</summary>
        public Dictionary<string, object?>? Extra { get; init; }

        public object Dto()
        {
            var d = new Dictionary<string, object?> { ["key"] = Key, ["id"] = Id, ["fill"] = Fill };
            void Put(string k, object? v)
            {
                if (v is not null)
                {
                    d[k] = v;
                }
            }

            Put("kind", Kind);
            if (Fill == "server")
            {
                Put("group", Group);
                Put("title", Title);
                Put("ids", Ids);
                Put("items", Items);
                Put("ranked", Ranked ? true : null);
                Put("notInterested", NotInterested ? true : null);
            }

            Put("viewMore", ViewMore);
            foreach (var kv in Extra ?? [])
            {
                Put(kv.Key, kv.Value);
            }

            return d;
        }
    }

    private static Dictionary<string, object?> T(string key, string text, params (string K, object? V)[] ps)
    {
        var p = ps.ToDictionary(x => x.K, x => x.V);
        return new Dictionary<string, object?> { ["key"] = key, ["params"] = p, ["text"] = text };
    }

    /// <summary>GET cantv/tabs/home/me: banner + rows in order, and a new visit for the generated rows.</summary>
    public object Home(Viewer v, bool cards, bool bannerOnly = false)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var user = v.User;
        var avoid = _taste.AvoidIds(v.Id);
        var libs = Libraries(user);
        var blob = BlobOf(user);
        var homeRows = RowsOf(user, libs);
        var tPrefs = sw.ElapsedMilliseconds;

        bool Ok(BaseItem? i) => i is Movie or Series && HasArt(i) && i.IsVisible(user) && !avoid.Contains(i.Id.ToString("N"));
        List<string> Clean(IEnumerable<Guid> ids, int max) => ids.Distinct().Select(id => _library.GetItemById(id)).Where(Ok).Take(max).Select(i => i!.Id.ToString("N")).ToList();

        // ---- rows
        var rows = new List<Row>();
        var judged = new HashSet<string>(StringComparer.Ordinal);   // BTS-4: what counts as "already shown" for the dedupe
        var seedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seedOf = new Dictionary<string, string>(StringComparer.Ordinal);   // Discover row key → its "Because you watched" title
        foreach (var hr in homeRows.Where(r => r.On))
        {
            switch (hr.Id)
            {
                case "continue":
                case "nextup":
                    rows.Add(new Row { Key = hr.Id, Id = hr.Id, Fill = "client" });
                    break;
                case "top10":
                    var pop = blob?.Rows.FirstOrDefault(r => r.Kind == "popular");
                    var top = pop is null ? [] : Clean(pop.Ids, 10);
                    if (top.Count >= 5)
                    {
                        rows.Add(new Row { Key = "top10", Id = "top10", Kind = "top10", Fill = "server", Ranked = true, Ids = top, Title = T("top10", "Top 10 on " + Server + " this month", ("server", Server)) });
                    }

                    break;
                case "discover:*":
                    if (blob is null)
                    {
                        break;
                    }

                    var n = 0;
                    foreach (var br in blob.Rows.Where(r => r.Kind is not ("popular" or "request")))
                    {
                        var ids = Clean(br.Ids, 24);
                        var title = br.Kind switch
                        {
                            "top" => T("topPicks", "Top picks for " + user.Username, ("name", user.Username)),
                            "because" => T("because", "Because you watched " + br.Seed, ("title", br.Seed)),
                            "trending" => T("trending", "Trending this week"),
                            "anime" => T("animePicks", "Anime picks"),
                            "genre" => T("genre", br.Genre ?? string.Empty, ("name", br.Genre)),
                            "new" => T("newOn", "New on " + Server, ("server", Server)),
                            "gems" => T("gems", "Hidden gems"),
                            "toprated" => T("topRated", "Top rated"),
                            _ => T(br.Kind, br.Kind),
                        };
                        if (br.Kind != "new" && !Dedupe(ids, judged, 4))
                        {
                            continue;
                        }

                        if (br.Seed is not null)
                        {
                            seedNames.Add(br.Seed);
                            seedOf["discover:" + n] = br.Seed;
                        }

                        rows.Add(new Row { Key = "discover:" + n++, Id = "discover:*", Group = "discover", Kind = br.Kind, Fill = "server", Ids = ids, Title = title, NotInterested = true });
                    }

                    // "From the catalog": the Seerr request row sits right after the Discover rows.
                    if (blob.Rows.FirstOrDefault(r => r.Kind == "request") is { Items.Count: > 0 } req)
                    {
                        rows.Add(new Row { Key = "requests", Id = "requests", Kind = "requests", Fill = "server", Items = req.Items, Title = T("requests", "Not on " + Server + " yet · request it", ("server", Server)) });
                    }

                    break;
                case "favorites":
                    rows.Add(Query(hr.Id, "favorites", T("favorites", "Favorites"), user, new InternalItemsQuery(user)
                    {
                        IncludeItemTypes = [BaseItemKind.Movie, BaseItemKind.Series],
                        IsFavorite = true,
                        Recursive = true,
                        OrderBy = [(ItemSortBy.SortName, SortOrder.Ascending)],
                        Limit = 24,
                    }, avoid: null));
                    break;
                case "recent":
                    rows.Add(Latest(hr.Id, T("recent", "Recently added"), user, libs));
                    break;
                case "collections":
                    rows.Add(Query(hr.Id, "collections", T("collections", "Collections"), user, new InternalItemsQuery(user)
                    {
                        IncludeItemTypes = [BaseItemKind.BoxSet],
                        Recursive = true,
                        OrderBy = [(ItemSortBy.DateCreated, SortOrder.Descending)],
                        Limit = 24,
                    }, avoid: null, titlesOnly: false));
                    break;
                default:
                    if (hr.Id.StartsWith("latest:", StringComparison.Ordinal) && Guid.TryParse(hr.Id[7..], out var lid) && libs.FirstOrDefault(l => l.Id == lid) is { } lib)
                    {
                        rows.Add(Latest(hr.Id, T("latest", "Latest " + lib.Name, ("library", lib.Name)), user, [lib]));
                    }
                    else if (hr.Id.StartsWith("genre:", StringComparison.Ordinal))
                    {
                        var g = hr.Id[6..];
                        rows.Add(Query(hr.Id, "genre", T("genre", g, ("name", g)), user, new InternalItemsQuery(user)
                        {
                            IncludeItemTypes = [BaseItemKind.Movie, BaseItemKind.Series],
                            Genres = [g],
                            Recursive = true,
                            OrderBy = [(ItemSortBy.DateCreated, SortOrder.Descending)],
                            Limit = 24,
                        }, avoid: null));
                    }
                    else if (hr.Id.StartsWith("collection:", StringComparison.Ordinal) && Guid.TryParse(hr.Id[11..], out var cid) && _library.GetItemById(cid) is Folder box && box.IsVisible(user))
                    {
                        var kids = box.GetChildren(user, true).Where(i => i is Movie or Series)
                            .OrderBy(i => i.PremiereDate ?? DateTime.MaxValue).Take(60).Select(i => i.Id.ToString("N")).ToList();
                        rows.Add(new Row { Key = hr.Id, Id = hr.Id, Kind = "collection", Fill = "server", Ids = kids, Title = T("collection", box.Name, ("name", box.Name)) });
                    }
                    else
                    {
                        rows.Add(new Row { Key = hr.Id, Id = hr.Id, Fill = "client" });   // apple:*, a library that's gone, newer clients' rows
                    }

                    break;
            }
        }

        rows.RemoveAll(r => r.Fill == "server" && (r.Ids?.Count ?? 0) == 0 && (r.Items?.Count ?? 0) == 0);
        UniqueTitles(rows);   // e.g. a "genre:Action" row and Discover's "Action" become one row
        var tRows = sw.ElapsedMilliseconds;

        // ---- banner, up to 8 slides (owner, Dec 1 2026), in this order:
        //      1. the viewer's own Seerr requests that arrived (source "requested", SeerrService; off until the owner turns it on);
        //      1b. (0.5.36, owner Dec 3) up to 5 of their favorites, then loved, then liked titles with something left to watch (source "saved");
        //      2. admin promotions (source "promo");
        //      3. shows the viewer is caught up on with a new episode or season (source "newEpisodes", AdminService.CaughtUpNew);
        //      4. the Discover hero (source "hero"), then Discover picks to fill up (source "pick").
        var slides = new List<object>();
        var bannerIds = new List<string>();
        void Slide(string id, object slide)
        {
            if (slides.Count < BannerMax && !bannerIds.Contains(id) && BannerReady(id))
            {
                bannerIds.Add(id);
                slides.Add(slide);
            }
        }

        foreach (var item in _seerr.ArrivedFor(user).Where(Ok))
        {
            var id = item.Id.ToString("N");
            Slide(id, new { itemId = id, source = "requested", line = new { kind = "requested", label = "Your request" } });
        }

        // 0.5.36: the viewer's favorites / liked titles with something left to watch (HomeSaved.cs), up to SavedMax.
        var savedN = 0;
        foreach (var s in SavedFor(v))
        {
            if (savedN >= SavedMax || slides.Count >= BannerMax)
            {
                break;
            }

            var sid = s.Item.Id.ToString("N");
            if (Ok(s.Item) && !bannerIds.Contains(sid) && BannerReady(sid))
            {
                Slide(sid, new { itemId = sid, source = "saved", line = SavedLine(s) });
                savedN++;
            }
        }

        var promos = _admin.PromosQuick(v);
        foreach (var p in promos.Where(p => p.By != "auto").Concat(promos.Where(p => p.By == "auto")))
        {
            Slide(p.ItemId, new
            {
                itemId = p.ItemId,
                source = p.By == "auto" ? "newEpisodes" : "promo",
                promoId = p.Id,
                line = p.Schedule is not null ? (object)new { kind = "schedule", schedule = p.Schedule, label = p.Text } : new { kind = "promo", label = p.Text },
            });
        }

        if (blob?.Hero is { } hero && Clean([hero], 1) is [var heroId])
        {
            var seeds = Clean(blob.HeroBecause, 2);
            Slide(heroId, new
            {
                itemId = heroId,
                source = "hero",
                line = seeds.Count > 0 ? (object)new { kind = "because", seeds, match = blob.HeroMatch } : new { kind = "pitch", match = blob.HeroMatch },
            });
        }

        foreach (var (id, line) in PicksOf(rows, seedOf, user, bannerIds))
        {
            Slide(id, new { itemId = id, source = "pick", line });
        }

        // ---- ?only=banner (0.5.32, the web Home banner refreshes every 60 s): the slides alone, no visit, no generated rows.
        if (bannerOnly)
        {
            return new
            {
                v = 1,
                built = DateTime.UtcNow,
                banner = new { slides },
                cards = cards ? Cards(bannerIds) : null,
                ms = new { prefs = tPrefs, rows = tRows - tPrefs, total = sw.ElapsedMilliseconds },
            };
        }

        // ---- the visit: what the generated rows must not repeat
        var visit = NewVisit(user.Id);
        visit.Judged.UnionWith(judged);
        visit.AllShown.UnionWith(bannerIds);
        foreach (var r in rows.Where(r => r.Ids is not null))
        {
            visit.AllShown.UnionWith(r.Ids!);
        }

        visit.SeedNames.UnionWith(seedNames);
        visit.Titles.UnionWith(rows.Select(TitleText).OfType<string>());
        visit.DiscoverOn = homeRows.Any(r => r.Id == "discover:*" && r.On);
        if (visit.DiscoverOn)
        {
            Prewarm(visit, v);
        }

        // More recommendations on Home itself (owner, Dec 1 2026: "it should have multiple"): the first InlineBatches "more"
        // batches go inline after the Discover rows, recorded in the visit exactly as "more" would (same rows for the same
        // (visit, round, batch), deduped against everything on the page), and the cursor starts after them. Only when the
        // visit's pools are ready within InlineWait, so a cold Home never waits seconds; otherwise the cursor stays at 0.
        var inline = new List<Row>();
        var cursor = (Round: 0, Batch: 0);
        if (visit.DiscoverOn && visit.Building is { } building && building.Wait(InlineWait) && building.Result is { } pools)
        {
            lock (visit.Lock)
            {
                visit.Pools = pools;
                for (var b = 0; b < InlineBatches; b++)
                {
                    var res = MakeBatch(visit, v, 0, b);
                    visit.Exhausted |= res.Exhausted;
                    visit.Done[(0, b)] = res;
                    visit.Next[0] = b + 1;
                    inline.AddRange(res.Rows);
                    cursor = res.End ? (1, 0) : (0, b + 1);
                    if (res.End)
                    {
                        break;
                    }
                }
            }

            var at = rows.FindLastIndex(r => r.Group == "discover");
            rows.InsertRange(at >= 0 ? at + 1 : rows.Count, inline);
        }

        // The other tabs come next: warm the viewer's catalog and anime set now, so a cold Movies tab doesn't take seconds
        // (Selfish, Nov 28: 2.3 s against its 3 s budget). Cached; nothing happens when they're already warm.
        _ = Task.Run(() =>
        {
            try
            {
                CatalogOf(user);
                AnimeIdsOf(user);
            }
            catch (Exception e)
            {
                _log.LogDebug(e, "[cantv-comments] home: tab prewarm failed");
            }
        });

        return new
        {
            v = 1,
            visit = visit.Id,
            built = DateTime.UtcNow,
            banner = new { slides },
            rows = rows.Select(r => r.Dto()),
            more = visit.DiscoverOn && !visit.Exhausted ? new { round = cursor.Round, batch = cursor.Batch } : null,
            limits = new { rowMin = RowMin, rowCap = RowCap, batchRows = BatchRows, batchSeeds = BatchSeeds, roundBatches = RoundBatches },
            cards = cards ? Cards(bannerIds.Concat(rows.Where(r => r.Ids is not null).SelectMany(r => r.Ids!))) : null,
            ms = new { prefs = tPrefs, rows = tRows - tPrefs, total = sw.ElapsedMilliseconds },
        };
    }

    /// <summary>
    /// BTS-4 duplicate rule, in place: ≥ 70 % already shown → drop (false); else the repeats move to the end; fewer than
    /// <paramref name="min"/> titles → drop. A kept row is added to the shown set.
    /// </summary>
    private static bool Dedupe(List<string> ids, HashSet<string> shown, int min)
    {
        if (ids.Count == 0)
        {
            return false;
        }

        var rep = ids.Where(shown.Contains).ToList();
        if (rep.Count >= 0.7 * ids.Count)
        {
            return false;
        }

        var fresh = ids.Where(i => !shown.Contains(i)).ToList();
        ids.Clear();
        ids.AddRange(fresh);
        ids.AddRange(rep);
        if (ids.Count < min)
        {
            return false;
        }

        shown.UnionWith(ids);
        return true;
    }

    /// <summary>Most banner slides a browse tab sends (Selfish, Nov 29 2026: the apps' own tab pages had up to 8).</summary>
    private const int BannerMax = 8;

    /// <summary>
    /// Banner picks from the page's Discover rows: 3 from Top picks, then each other Discover row's first pick (not already in
    /// <paramref name="skip"/>). A "Because you watched X" row's pick gets the `because` line with X's id, else `pitch`.
    /// </summary>
    private List<(string Id, object Line)> PicksOf(List<Row> rows, Dictionary<string, string> seedOf, User user, ICollection<string> skip)
    {
        var picks = new List<(string Id, object Line)>();
        foreach (var r in rows.Where(r => r.Group == "discover" && r.Ids is { Count: > 0 }).OrderBy(r => r.Kind == "top" ? 0 : 1))
        {
            object line = new { kind = "pitch", match = (int?)null };
            if (seedOf.TryGetValue(r.Key, out var seedName)
                && _library.GetItemList(new InternalItemsQuery(user) { Name = seedName, IncludeItemTypes = [BaseItemKind.Movie, BaseItemKind.Series], Recursive = true, Limit = 1 }) is [var seed])
            {
                line = new { kind = "because", seeds = new List<string> { seed.Id.ToString("N") }, match = (int?)null };
            }

            foreach (var id in r.Ids!.Where(i => !skip.Contains(i) && picks.All(p => p.Id != i)).Take(r.Kind == "top" ? 3 : 1))
            {
                picks.Add((id, line));
            }
        }

        return picks;
    }

    private static string? TitleText(Row r) => r.Fill == "server" && r.Title?.GetValueOrDefault("text") is string t && t.Length > 0 ? t : null;

    /// <summary>Adds <paramref name="ids"/> to the end of <paramref name="keep"/> (no repeats), up to 24 or the row's own size if bigger. Ranked rows stay as they are.</summary>
    private static void MergeInto(Row keep, IEnumerable<string> ids)
    {
        if (keep.Ranked || keep.Ids is null)
        {
            return;
        }

        var cap = Math.Max(24, keep.Ids.Count);
        keep.Ids.AddRange(ids.Distinct().Where(i => !keep.Ids.Contains(i)).Take(Math.Max(0, cap - keep.Ids.Count)).ToList());
    }

    /// <summary>
    /// Row titles are unique within a tab (Selfish, Nov 29 2026): a later server row whose title text is already used
    /// gives its titles to the first row with that title (the first row's order first, deduped, capped) and is dropped.
    /// </summary>
    private static void UniqueTitles(List<Row> rows)
    {
        var first = new Dictionary<string, Row>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in rows.ToList())
        {
            if (TitleText(r) is not { } text)
            {
                continue;
            }

            if (!first.TryGetValue(text, out var keep))
            {
                first[text] = r;
                continue;
            }

            MergeInto(keep, r.Ids ?? []);
            rows.Remove(r);
        }
    }

    private Row Query(string key, string kind, Dictionary<string, object?> title, User user, InternalItemsQuery q, HashSet<string>? avoid, bool titlesOnly = true)
    {
        var ids = _library.GetItemList(q).Where(i => !titlesOnly || i is Movie or Series).Select(i => i.Id.ToString("N"))
            .Where(i => avoid is null || !avoid.Contains(i)).ToList();
        return new Row { Key = key, Id = key, Kind = kind, Fill = "server", Ids = ids, Title = title };
    }

    /// <summary>Latest in some libraries: newest movies and shows (new episodes grouped into their show), 24.</summary>
    private Row Latest(string key, Dictionary<string, object?> title, User user, List<CollectionFolder> libs)
    {
        // One library: its folder as the parent (Jellyfin expands a library's folders); several = every movie and show library.
        var items = _library.GetItemList(new InternalItemsQuery(user)
        {
            IncludeItemTypes = [BaseItemKind.Movie, BaseItemKind.Episode],
            ParentId = libs.Count == 1 ? libs[0].Id : Guid.Empty,
            Recursive = true,
            IsVirtualItem = false,
            OrderBy = [(ItemSortBy.DateCreated, SortOrder.Descending)],
            Limit = 300,
        });
        var ids = new List<string>();
        foreach (var i in items)
        {
            var id = (i is Episode e ? e.SeriesId : i.Id).ToString("N");
            if (!ids.Contains(id))
            {
                ids.Add(id);
            }

            if (ids.Count >= 24)
            {
                break;
            }
        }

        return new Row { Key = key, Id = key, Kind = key.StartsWith("latest:", StringComparison.Ordinal) ? "latest" : "recent", Fill = "server", Ids = ids, Title = title };
    }

    // ------------------------------------------------------------------ cards (?fields=card)

    private Dictionary<string, object> Cards(IEnumerable<string> ids)
    {
        var map = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (var id in ids.Distinct())
        {
            if (!Guid.TryParse(id, out var g) || _library.GetItemById(g) is not { } item)
            {
                continue;
            }

            var tags = new Dictionary<string, string>();
            var blur = new Dictionary<string, Dictionary<string, string>>();
            void Note(ImageType t, ItemImageInfo info, string tag)
            {
                if (!string.IsNullOrEmpty(info.BlurHash))
                {
                    (blur.TryGetValue(t.ToString(), out var d) ? d : blur[t.ToString()] = new())[tag] = info.BlurHash;
                }
            }

            foreach (var t in new[] { ImageType.Primary, ImageType.Thumb, ImageType.Logo })
            {
                var info = item.GetImageInfo(t, 0);
                if (info is not null && _images.GetImageCacheTag(item, info) is { } tag)
                {
                    tags[t.ToString()] = tag;
                    Note(t, info, tag);
                }
            }

            var backdrops = new List<string>();
            foreach (var info in item.GetImages(ImageType.Backdrop))
            {
                if (_images.GetImageCacheTag(item, info) is { } tag)
                {
                    backdrops.Add(tag);
                    Note(ImageType.Backdrop, info, tag);
                }
            }

            var ep = item as Episode;
            map[id] = new
            {
                Name = item.Name,
                Type = item.GetBaseItemKind().ToString(),
                ProductionYear = item.ProductionYear,
                RunTimeTicks = item is Series ? null : item.RunTimeTicks,
                OfficialRating = item.OfficialRating,
                SeriesId = ep?.SeriesId.ToString("N"),
                SeriesName = ep?.SeriesName,
                ParentIndexNumber = ep?.ParentIndexNumber,
                IndexNumber = ep?.IndexNumber,
                ImageTags = tags,
                BackdropImageTags = backdrops,
                ImageBlurHashes = blur,
            };
        }

        return map;
    }

    // ------------------------------------------------------------------ "Home keeps recommending" (home-more-rows.md)

    private sealed class Visit
    {
        public required string Id { get; init; }

        public required Guid UserId { get; init; }

        /// <summary>The tab the visit belongs to ("home", "movies", …) and which titles belong to it.</summary>
        public string Tab { get; init; } = "home";

        public Func<BaseItem, bool> Member { get; init; } = _ => true;

        public DateTime LastUsed { get; set; } = DateTime.UtcNow;

        public bool DiscoverOn { get; set; }

        /// <summary>Rows that count for the duplicate rule (Discover rows after their dedupe + every generated row).</summary>
        public HashSet<string> Judged { get; } = new(StringComparer.Ordinal);

        /// <summary>Everything server-filled on Home this visit (banner, every row, generated rows).</summary>
        public HashSet<string> AllShown { get; } = new(StringComparer.Ordinal);

        /// <summary>Seeds used this visit (ids and names), incl. the Discover rows' "Because you watched" names.</summary>
        public HashSet<string> SeedNames { get; } = new(StringComparer.OrdinalIgnoreCase);

        public HashSet<Guid> SeedIds { get; } = [];

        /// <summary>Row titles already on the page this visit; a generated row never repeats one.</summary>
        public HashSet<string> Titles { get; } = new(StringComparer.OrdinalIgnoreCase);

        public HashSet<string> GemGenres { get; } = new(StringComparer.OrdinalIgnoreCase);

        public HashSet<(string, int)> MixPairs { get; } = [];

        public Dictionary<(int Round, int Batch), (List<Row> Rows, bool End, bool Exhausted)> Done { get; } = [];

        /// <summary>0.5.53: a round's first batch came back empty (or no seed was left): nothing new will come, so no "more" cursor.</summary>
        public bool Exhausted { get; set; }

        /// <summary>Generated "picks" rows so far (a genre page allows one per visit).</summary>
        public int PicksRows { get; set; }

        public bool IsGenre => Tab.StartsWith("genre:", StringComparison.Ordinal);

        /// <summary>A genre page's genre, as the library spells it (its one picks row is "<genre> picks").</summary>
        public string? GenreName { get; set; }

        public Dictionary<int, int> Next { get; } = [];

        public int RowNo { get; set; }

        public Pools? Pools { get; set; }

        public Task<Pools?>? Building { get; set; }

        public List<string> GemsQueue { get; set; } = [];

        public List<string> PicksQueue { get; set; } = [];

        public object Lock { get; } = new();
    }

    private sealed record Title(BaseItem Item, string Id, int? Year, string[] Genres, float? Rating, bool Played, bool Anime, string[] Tags, string[] Studios, bool InProgress = false);

    /// <summary>
    /// Titles like the seed, of the same type, best first (24), scored in memory like Jellyfin's old SimilarTo: shared genres 10,
    /// shared tags (TMDB keywords) 4, shared studios 3, same decade 2, then community rating. Jellyfin 12.4 moved "similar" to
    /// providers that can call remote services; this stays local (no third party).
    /// </summary>
    private static List<Title> Similar(Pools p, BaseItem seed)
    {
        var g = (seed.Genres ?? []).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var t = (seed.Tags ?? []).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var st = (seed.Studios ?? []).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var dec = seed.ProductionYear / 10;
        var type = seed.GetType();
        return p.Catalog.Where(c => c.Item.Id != seed.Id && c.Item.GetType() == type)
            .Select(c => (c, s: (c.Genres.Count(g.Contains) * 10) + (c.Tags.Count(t.Contains) * 4) + (c.Studios.Count(st.Contains) * 3) + (dec is not null && c.Year / 10 == dec ? 2 : 0)))
            .Where(x => x.s >= 10)
            .OrderByDescending(x => x.s).ThenByDescending(x => x.c.Rating ?? 0)
            .Take(24).Select(x => x.c).ToList();
    }

    private sealed class Pools
    {
        public required List<BaseItem> History { get; init; }

        public required List<BaseItem> Favourites { get; init; }

        public required List<string> TopGenres { get; init; }

        public required List<(string Genre, int Decade)> GenreDecades { get; init; }

        public required List<string> ServerGenres { get; init; }

        public required bool AnimeOk { get; init; }

        public required List<Title> Catalog { get; init; }

        public required HashSet<string> Avoid { get; init; }

        public required User User { get; init; }
    }

    private Visit NewVisit(Guid userId, string tab = "home", Func<BaseItem, bool>? member = null)
    {
        foreach (var old in _visits.Where(kv => DateTime.UtcNow - kv.Value.LastUsed > VisitIdle).Select(kv => kv.Key).ToList())
        {
            _visits.TryRemove(old, out _);
        }

        var id = Convert.ToHexString(RandomNumberGenerator.GetBytes(5)).ToLowerInvariant();
        var v = new Visit { Id = id, UserId = userId, Tab = tab, Member = member ?? (_ => true) };
        _visits[id] = v;
        return v;
    }

    /// <summary>Builds the visit's seed pools in the background (the first "more" used to wait ~1.7 s for them).</summary>
    /// <summary>A viewer's pools per tab, shared by their visits for 3 minutes and dropped when their watch data changes
    /// (0.5.29: Home's inline batches need them within InlineWait, and a build takes ~0.5 s).</summary>
    private readonly ConcurrentDictionary<(Guid User, string Tab), (DateTime At, Pools Pools)> _pools = new();

    private void Prewarm(Visit visit, Viewer v)
    {
        var key = (v.User.Id, visit.Tab);
        if (_pools.TryGetValue(key, out var c) && DateTime.UtcNow - c.At < TimeSpan.FromMinutes(3))
        {
            visit.Building = Task.FromResult<Pools?>(c.Pools);
            return;
        }

        // "more" waits for this task instead of building the same pools a second time.
        visit.Building = Task.Run(() =>
        {
            try
            {
                var pools = BuildPools(v, visit.Member);
                _pools[key] = (DateTime.UtcNow, pools);
                return pools;
            }
            catch (Exception e)
            {
                _log.LogDebug(e, "[cantv-comments] home: prewarm failed");
                return null;
            }
        });
    }

    /// <summary>
    /// A show the viewer dropped: at most 2 episodes played of one with 6 or more, nothing played for 30 days. Never a
    /// "Because you watched" seed (idea from Reco+'s abandoned signal, research Nov 28 2026; our own code).
    /// </summary>
    private bool Abandoned(User user, BaseItem title)
    {
        if (title is not Series)
        {
            return false;
        }

        // Counts only (a long show has hundreds of episodes): played ≤ 2, then total ≥ 6, then the last play.
        InternalItemsQuery Q(bool? played) => new(user)
        {
            AncestorIds = [title.Id],
            IncludeItemTypes = [BaseItemKind.Episode],
            IsVirtualItem = false,
            Recursive = true,
            IsPlayed = played,
        };
        if (_library.GetCount(Q(true)) > 2 || _library.GetCount(Q(null)) < 6)
        {
            return false;
        }

        var q = Q(true);
        q.OrderBy = [(ItemSortBy.DatePlayed, SortOrder.Descending)];
        q.Limit = 1;
        var last = _library.GetItemList(q).FirstOrDefault() is { } ep ? _userData.GetUserData(user, ep)?.LastPlayedDate : null;
        return DateTime.UtcNow - (last ?? DateTime.MinValue) > TimeSpan.FromDays(30);
    }

    private readonly ConcurrentDictionary<Guid, (DateTime At, List<Title> List)> _catalogs = new();

    /// <summary>
    /// Every movie and show the viewer can see, with what the tabs and generated rows need (played, in progress, genres,
    /// tags, studios, rating). Cached 5 min per viewer, dropped when their watch data changes.
    /// </summary>
    private List<Title> CatalogOf(User user)
    {
        if (_catalogs.TryGetValue(user.Id, out var c) && DateTime.UtcNow - c.At < TimeSpan.FromMinutes(5))
        {
            return c.List;
        }

        var list = _library.GetItemList(new InternalItemsQuery(user)
        {
            IncludeItemTypes = [BaseItemKind.Movie, BaseItemKind.Series],
            Recursive = true,
            IsVirtualItem = false,
        }).Where(HasArt).Select(i =>
        {
            var ud = _userData.GetUserData(user, i);
            return new Title(i, i.Id.ToString("N"), i.ProductionYear, i.Genres ?? [], i.CommunityRating, ud?.Played == true, IsAnime(i), i.Tags ?? [], i.Studios ?? [], ud?.PlaybackPositionTicks > 0);
        }).ToList();
        _catalogs[user.Id] = (DateTime.UtcNow, list);
        return list;
    }

    /// <summary>0.5.35 (Selfish, Dec 2 2026: a half-scanned "Hawkeye" showed as plain text on black): a title with no
    /// poster, backdrop or thumb never goes in a row; the catalog leaves it out too.</summary>
    internal static bool HasArt(BaseItem i) => i.HasImage(ImageType.Primary) || i.HasImage(ImageType.Backdrop) || i.HasImage(ImageType.Thumb);

    /// <summary>0.5.35: a banner slide needs a backdrop (the banner is drawn on it).</summary>
    private bool BannerReady(string id) => Guid.TryParse(id, out var g) && _library.GetItemById(g) is { } i && i.HasImage(ImageType.Backdrop);

    private static bool IsAnime(BaseItem i)
        => (i.Tags ?? []).Any(t => t.Equals("anime", StringComparison.OrdinalIgnoreCase)) || (i.Genres ?? []).Any(g => g.Equals("Anime", StringComparison.OrdinalIgnoreCase));

    private Pools BuildPools(Viewer v, Func<BaseItem, bool> member)
    {
        var user = v.User;
        BaseItem TitleOf(BaseItem i) => i is Episode e && e.Series is { } s ? s : i;

        var history = new List<BaseItem>();
        foreach (var i in _library.GetItemList(new InternalItemsQuery(user)
        {
            IncludeItemTypes = [BaseItemKind.Movie, BaseItemKind.Episode],
            IsPlayed = true,
            Recursive = true,
            OrderBy = [(ItemSortBy.DatePlayed, SortOrder.Descending)],
            Limit = 150,
        }).Select(TitleOf))
        {
            if (i is (Movie or Series) && member(i) && history.All(h => h.Id != i.Id))
            {
                history.Add(i);
            }

            if (history.Count >= 40)
            {
                break;
            }
        }

        var favs = _library.GetItemList(new InternalItemsQuery(user)
        {
            IncludeItemTypes = [BaseItemKind.Movie, BaseItemKind.Series],
            IsFavorite = true,
            Recursive = true,
            OrderBy = [(ItemSortBy.DatePlayed, SortOrder.Descending), (ItemSortBy.SortName, SortOrder.Ascending)],
            Limit = 40,
        }).Where(member).ToList();

        var catalog = CatalogOf(user).Where(t => member(t.Item)).ToList();

        var seeds = history.Concat(favs).GroupBy(i => i.Id).Select(g => g.First()).ToList();
        var topGenres = seeds.SelectMany(s => (s.Genres ?? []).Distinct()).GroupBy(g => g, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase).Select(g => g.Key).ToList();
        var pairs = seeds.Where(s => s.ProductionYear >= 1900)
            .SelectMany(s => (s.Genres ?? []).Distinct().Select(g => (Genre: g, Decade: s.ProductionYear!.Value - (s.ProductionYear!.Value % 10))))
            .GroupBy(p => p).OrderByDescending(g => g.Count()).ThenBy(g => g.Key.Genre, StringComparer.OrdinalIgnoreCase).ThenByDescending(g => g.Key.Decade)
            .Select(g => g.Key).ToList();
        var anime = seeds.Count(IsAnime);

        return new Pools
        {
            History = history,
            Favourites = favs,
            TopGenres = topGenres,
            GenreDecades = pairs,
            ServerGenres = catalog.SelectMany(t => t.Genres).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(g => g, StringComparer.OrdinalIgnoreCase).ToList(),
            AnimeOk = seeds.Count < 5 || anime >= 0.1 * seeds.Count,
            Catalog = catalog,
            Avoid = _taste.AvoidIds(v.Id),
            User = user,
        };
    }

    public sealed class VisitGoneException(string message) : Exception(message);

    /// <summary>GET cantv/tabs/home/me/more: one batch of generated rows, the same every time for (visit, round, batch).</summary>
    public object More(Viewer v, string tab, string visitId, int round, int batch, bool cards)
    {
        if (!_visits.TryGetValue(visitId ?? string.Empty, out var visit) || visit.UserId != v.User.Id || visit.Tab != tab)
        {
            throw new ApiException(410, "visit_gone", "start a new visit with GET cantv/tabs/" + tab + "/me");
        }

        if (!visit.DiscoverOn)
        {
            throw new ApiException(404, "no_more", "the Discover rows are off for this account");
        }

        lock (visit.Lock)
        {
            visit.LastUsed = DateTime.UtcNow;
            var expected = visit.Next.GetValueOrDefault(round);
            var lastRound = visit.Next.Count == 0 ? 0 : visit.Next.Keys.Max();
            if (round < 0 || batch < 0 || batch > expected || round > lastRound + 1 || (round == lastRound + 1 && !RoundEnded(visit, lastRound)))
            {
                throw new ApiException(409, "out_of_order", JsonSerializer.Serialize(new { next = new { round = lastRound, batch = visit.Next.GetValueOrDefault(lastRound) } }));
            }

            if (!visit.Done.TryGetValue((round, batch), out var res) && visit.Exhausted)
            {
                res = ([], true, true);   // nothing new will come; answer without building
            }
            else if (!visit.Done.ContainsKey((round, batch)))
            {
                if (visit.Pools is null && visit.Building is { } building && building.Wait(TimeSpan.FromSeconds(15)))
                {
                    visit.Pools = building.Result;
                }

                visit.Pools ??= BuildPools(v, visit.Member);
                res = MakeBatch(visit, v, round, batch);
                visit.Exhausted |= res.Exhausted;
                visit.Done[(round, batch)] = res;
                visit.Next[round] = batch + 1;
            }

            return new
            {
                visit = visit.Id,
                round,
                batch,
                rows = res.Rows.Select(r => r.Dto()),
                end = res.End,
                exhausted = res.Exhausted,
                next = res.End ? null : new { round, batch = batch + 1 },
                more = res.End && !res.Exhausted ? new { round = round + 1, batch = 0 } : null,
                cards = cards ? Cards(res.Rows.SelectMany(r => r.Ids ?? [])) : null,
            };
        }
    }

    private static bool RoundEnded(Visit visit, int round)
        => visit.Done.Where(kv => kv.Key.Round == round).Any(kv => kv.Value.End);

    private static int Seed(params object[] parts)
        => BitConverter.ToInt32(MD5.HashData(Encoding.UTF8.GetBytes(string.Join("|", parts))), 0);

    private static List<T2> Shuffle<T2>(IEnumerable<T2> src, int seed)
    {
        var list = src.ToList();
        var rnd = new Random(seed);
        for (var i = list.Count - 1; i > 0; i--)
        {
            var j = rnd.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }

        return list;
    }

    private (List<Row> Rows, bool End, bool Exhausted) MakeBatch(Visit visit, Viewer v, int round, int batch)
    {
        var pools = visit.Pools!;
        // 0.5.53 (Selfish): a genre page's own rows already hold its gems, decades and mixes, so its "more" is only
        // "Because you watched", "More like" and one picks row per visit.
        string[] slots = visit.IsGenre ? ["because", "moreLike", "picks"]
            : round == 0 ? ["because", "moreLike", "mix", "gems"] : ["because", "moreLike", "mix", "picks"];
        string[] fallback = visit.IsGenre ? slots
            : round == 0 ? ["because", "moreLike", "mix", "gems", "picks"] : ["because", "moreLike", "mix", "picks", "gems"];
        var rows = new List<Row>();
        var attempts = 0;
        var slot = 0;
        var dry = false;
        while (rows.Count < BatchRows && attempts < BatchSeeds)
        {
            var want = slots[slot++ % slots.Length];
            var seed = TakeSeed(visit, pools, want, round, batch) ?? fallback.Select(k => TakeSeed(visit, pools, k, round, batch)).FirstOrDefault(s => s is not null);
            if (seed is null)
            {
                dry = true;
                break;   // nothing left to seed a row
            }

            attempts++;
            var row = BuildRow(visit, v, pools, seed.Value, round);
            if (row is not null)
            {
                rows.Add(row);
                if (row.Kind == "picks")
                {
                    visit.PicksRows++;
                }
            }
        }

        var end = rows.Count == 0 || batch + 1 >= RoundBatches;
        // Exhausted: an empty batch when no seed was left, or a whole round's first batch empty (every seed made only
        // repeats). Rows already returned stay; the client stops asking.
        var exhausted = rows.Count == 0 && (dry || batch == 0);
        return (rows, end, exhausted);
    }

    private readonly record struct SeedPick(string Kind, BaseItem? Item, string? Genre, int Decade);

    private SeedPick? TakeSeed(Visit visit, Pools p, string kind, int round, int batch)
    {
        bool Fresh(BaseItem i) => !visit.SeedIds.Contains(i.Id) && !visit.SeedNames.Contains(i.Name ?? string.Empty);
        switch (kind)
        {
            case "because":
            case "moreLike":
                var pool = kind == "because" ? p.History : p.Favourites;
                BaseItem? item = null;
                foreach (var cand in pool.Where(Fresh))
                {
                    // A dropped show never seeds "Because you watched" (checked only for seeds actually used: it costs queries).
                    if (kind == "because" && Abandoned(p.User, cand))
                    {
                        visit.SeedIds.Add(cand.Id);
                        continue;
                    }

                    item = cand;
                    break;
                }

                if (item is null)
                {
                    return null;
                }

                visit.SeedIds.Add(item.Id);
                visit.SeedNames.Add(item.Name ?? string.Empty);
                return new SeedPick(kind, item, null, 0);
            case "mix":
                var pair = p.GenreDecades.FirstOrDefault(x => !visit.MixPairs.Contains(x));
                if (pair.Genre is null)
                {
                    return null;
                }

                visit.MixPairs.Add(pair);
                return new SeedPick(kind, null, pair.Genre, pair.Decade);
            case "gems":
                if (round == 0)
                {
                    var g = p.TopGenres.FirstOrDefault(x => !visit.GemGenres.Contains(x));
                    if (g is null)
                    {
                        return null;
                    }

                    visit.GemGenres.Add(g);
                    return new SeedPick(kind, null, g, 0);
                }

                if (p.TopGenres.Count == 0)
                {
                    return null;
                }

                if (visit.GemsQueue.Count == 0)
                {
                    visit.GemsQueue = Shuffle(p.TopGenres, Seed(visit.Id, "gems", round, batch));
                }

                var gg = visit.GemsQueue[0];
                visit.GemsQueue.RemoveAt(0);
                return new SeedPick(kind, null, gg, 0);
            case "picks":
                if (visit.IsGenre && visit.PicksRows >= 1)
                {
                    return null;   // one picks row per genre-page visit
                }

                if (visit.IsGenre)
                {
                    // 0.5.54 (Selfish): always the page's own genre, never a co-genre's title (the page's mix rows cover those).
                    // Dropped by the title rule when the page already has "<genre> picks".
                    return visit.GenreName is { } own ? new SeedPick(kind, null, own, 0) : null;
                }

                if (p.ServerGenres.Count == 0)
                {
                    return new SeedPick("explore", null, null, 0);
                }

                if (visit.PicksQueue.Count == 0)
                {
                    var others = Shuffle(p.ServerGenres.Where(g => !p.TopGenres.Contains(g, StringComparer.OrdinalIgnoreCase)), Seed(visit.Id, "picks", round, batch));
                    visit.PicksQueue = (round == 0 || visit.RowNo == 0 ? p.TopGenres : Shuffle(p.TopGenres, Seed(visit.Id, "top", round, batch))).Concat(others).ToList();
                }

                var pg = visit.PicksQueue[0];
                visit.PicksQueue.RemoveAt(0);
                return new SeedPick(kind, null, pg, 0);
        }

        return null;
    }

    private Row? BuildRow(Visit visit, Viewer v, Pools p, SeedPick s, int round)
    {
        var user = v.User;
        var rnd = Seed(visit.Id, round, visit.RowNo, s.Kind, s.Item?.Id.ToString("N") ?? s.Genre ?? string.Empty);
        bool Has(Title t, string? g) => g is null || t.Genres.Contains(g, StringComparer.OrdinalIgnoreCase);
        var seedAnime = s.Item is not null && IsAnime(s.Item);
        bool Keep(Title t) => !t.Played && !p.Avoid.Contains(t.Id) && (p.AnimeOk || !t.Anime || (s.Kind is "because" or "moreLike" && seedAnime))
            && (s.Item is null || t.Item.Id != s.Item.Id);

        List<Title> cands;
        Dictionary<string, object?> title;
        string? mainGenre = s.Genre;
        switch (s.Kind)
        {
            case "because":
            case "moreLike":
                cands = Similar(p, s.Item!);
                mainGenre = s.Item!.Genres?.FirstOrDefault();
                title = s.Kind == "because"
                    ? T("because", "Because you watched " + s.Item.Name, ("title", s.Item.Name), ("seedId", s.Item.Id.ToString("N")))
                    : T("moreLike", "More like " + s.Item.Name, ("title", s.Item.Name), ("seedId", s.Item.Id.ToString("N")));
                break;
            case "mix":
                cands = Shuffle(p.Catalog.Where(t => Has(t, s.Genre) && t.Year >= s.Decade && t.Year <= s.Decade + 9), rnd);
                title = T("mix", s.Genre + " from the " + s.Decade + "s", ("genre", s.Genre), ("decade", s.Decade));
                break;
            case "gems":
                cands = Shuffle(p.Catalog.Where(t => Has(t, s.Genre) && t.Rating >= 7.5f), rnd);
                title = T("gems", "Hidden gems in " + s.Genre, ("genre", s.Genre));
                break;
            case "picks":
                cands = Shuffle(p.Catalog.Where(t => Has(t, s.Genre)), rnd);
                title = T("picks", s.Genre + " picks", ("genre", s.Genre));
                break;
            default:
                cands = Shuffle(p.Catalog, rnd);
                title = T("explore", "More to explore");
                break;
        }

        if (title.GetValueOrDefault("text") is string text && visit.Titles.Contains(text))
        {
            return null;   // row titles are unique within a tab
        }

        // 1. filter (played, the seed, Not interested / Bad / Ass, anime)
        var ids = cands.Where(Keep).Select(t => t.Id).Distinct().Take(24).ToList();

        // 2. fewer than 8: top up with well-rated titles of the seed's main genre and type (mixes and gems: the same genre,
        //    without their year or rating limit), not already on Home where possible (owner, Nov 28 2026).
        if (ids.Count < RowMin)
        {
            var type = s.Item?.GetType();
            var extra = Shuffle(p.Catalog.Where(t => Keep(t) && !ids.Contains(t.Id) && Has(t, mainGenre)
                && (s.Kind is "mix" or "gems" || (t.Rating >= 7f && (type is null || t.Item.GetType() == type)))), rnd + 1);
            ids.AddRange(extra.Where(t => !visit.AllShown.Contains(t.Id)).Concat(extra.Where(t => visit.AllShown.Contains(t.Id)))
                .Select(t => t.Id).Distinct().Take(12 - ids.Count));
        }

        // 3. "More picks" rounds: nothing already shown this visit, where possible.
        if (round >= 1)
        {
            var unseen = ids.Where(i => !visit.AllShown.Contains(i)).ToList();
            if (unseen.Count >= RowMin)
            {
                ids = unseen;
            }
        }

        // 4. duplicate rule against everything judged above, then the cap.
        if (!Dedupe(ids, visit.Judged, RowMin))
        {
            return null;
        }

        if (ids.Count > RowCap)
        {
            ids = ids.Take(RowCap).ToList();
        }

        visit.AllShown.UnionWith(ids);
        if (title.GetValueOrDefault("text") is string shownTitle)
        {
            visit.Titles.Add(shownTitle);
        }

        var key = "more-" + visit.Id + "-" + visit.RowNo++;
        return new Row { Key = key, Id = key, Kind = s.Kind, Fill = "server", Group = "more", Ids = ids, Title = title, NotInterested = true };
    }
}
