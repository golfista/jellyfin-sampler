using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;

namespace Jellyfin.Plugin.CantvComments.Services;

/// <summary>
/// The apps' other tabs (0.5.18, feature `tabs`): Movies / Series / Anime / the user's own browse tabs, and Library.
/// Rules from Selfish's browse-tabs.md, applied on the server: anime = tag "anime" or genre "Anime"; with the Anime tab on
/// (navTabs), Movies and Series leave anime out; a browse tab is its navTabs.browse filter. Reads navTabs and
/// libraryTabType (DisplayPreferences usersettings / client selfish), never writes them.
/// </summary>
public sealed partial class HomeService
{
    private sealed record BrowseDef(string Id, string Name, string[] Types, string[] Genres, string[] Tags, string[] Studios, Guid[] Libs, int? From, int? To, bool All);

    private sealed record Nav(bool AnimeTab, bool LibraryTab, List<BrowseDef> Browse, string? LibraryType, string? Raw);

    private Nav NavOf(User user)
    {
        var raw = Custom(user, "usersettings", "selfish", "navTabs");
        var libType = Custom(user, "usersettings", "selfish", "libraryTabType");
        var animeTab = false;
        var libraryTab = true;   // on by default (Nov 27 2026)
        var browse = new List<BrowseDef>();
        if (!string.IsNullOrEmpty(raw))
        {
            try
            {
                using var doc = JsonDocument.Parse(raw);
                var r = doc.RootElement;
                if (r.TryGetProperty("tabs", out var tabs) && tabs.ValueKind == JsonValueKind.Array)
                {
                    foreach (var t in tabs.EnumerateArray().Where(t => t.ValueKind == JsonValueKind.Object))
                    {
                        var id = t.TryGetProperty("id", out var i) ? i.GetString() : null;
                        var on = !t.TryGetProperty("on", out var o) || o.ValueKind != JsonValueKind.False;
                        if (id == "anime")
                        {
                            animeTab = on;
                        }
                        else if (id == "library")
                        {
                            libraryTab = on;
                        }
                    }
                }

                if (r.TryGetProperty("browse", out var b) && b.ValueKind == JsonValueKind.Array)
                {
                    static string[] S(JsonElement e, string k) => e.TryGetProperty(k, out var a) && a.ValueKind == JsonValueKind.Array
                        ? a.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToArray() : [];
                    static int? Y(JsonElement e, int n) => e.TryGetProperty("years", out var y) && y.ValueKind == JsonValueKind.Array && y.GetArrayLength() > n
                        && y[n].ValueKind == JsonValueKind.Number ? y[n].GetInt32() : null;
                    foreach (var e in b.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object && e.TryGetProperty("id", out _)))
                    {
                        browse.Add(new BrowseDef(e.GetProperty("id").GetString() ?? string.Empty, e.TryGetProperty("name", out var n) ? n.GetString() ?? "Browse" : "Browse",
                            S(e, "types"), S(e, "genres"), S(e, "tags"), S(e, "studios"),
                            S(e, "libs").Select(x => Guid.TryParse(x, out var g) ? g : Guid.Empty).Where(g => g != Guid.Empty).ToArray(),
                            Y(e, 0), Y(e, 1), e.TryGetProperty("match", out var m) && m.GetString() == "all"));
                    }
                }
            }
            catch (JsonException)
            {
                // unreadable: the defaults
            }
        }

        return new Nav(animeTab, libraryTab, browse, libType, raw);
    }

    /// <summary>Which titles belong to a tab; null = no such tab.</summary>
    private Func<BaseItem, bool>? MemberOf(string tab, Nav nav, User user)
    {
        switch (tab)
        {
            case "movies":
                return i => i is Movie && !(nav.AnimeTab && IsAnime(i));
            case "series":
                return i => i is Series && !(nav.AnimeTab && IsAnime(i));
            case "anime":
                return i => i is Movie or Series && IsAnime(i);
        }

        // 0.5.50: genre:<name> (HomeGenre.cs). Anime stays out while the Anime tab is on, unless the genre is Anime itself.
        if (tab.StartsWith("genre:", StringComparison.Ordinal))
        {
            var g = tab[6..].Trim();
            if (g.Length == 0)
            {
                return null;
            }

            var animeGenre = g.Equals("Anime", StringComparison.OrdinalIgnoreCase);
            return i => i is Movie or Series && (i.Genres ?? []).Contains(g, StringComparer.OrdinalIgnoreCase) && (animeGenre || !(nav.AnimeTab && IsAnime(i)));
        }

        if (!tab.StartsWith("browse:", StringComparison.Ordinal) || nav.Browse.FirstOrDefault(b => b.Id == tab[7..]) is not { } def)
        {
            return null;
        }

        HashSet<Guid>? inLibs = null;
        if (def.Libs.Length > 0)
        {
            inLibs = def.Libs.SelectMany(lib => _library.GetItemIds(new InternalItemsQuery(user)
            {
                IncludeItemTypes = [BaseItemKind.Movie, BaseItemKind.Series],
                ParentId = lib,
                Recursive = true,
            })).ToHashSet();
        }

        var types = def.Types.Length == 0 ? ["Movie", "Series"] : def.Types;
        var chosen = def.Genres.Length + def.Tags.Length + def.Studios.Length;
        return i =>
        {
            if (!(i is Movie or Series) || !types.Contains(i is Movie ? "Movie" : "Series") || (inLibs is not null && !inLibs.Contains(i.Id)))
            {
                return false;
            }

            if ((def.From is int f && (i.ProductionYear ?? 0) < f) || (def.To is int t && (i.ProductionYear ?? 9999) > t))
            {
                return false;
            }

            if (chosen == 0)
            {
                return true;
            }

            var hits = def.Genres.Count(g => (i.Genres ?? []).Contains(g, StringComparer.OrdinalIgnoreCase))
                + def.Tags.Count(g => (i.Tags ?? []).Contains(g, StringComparer.OrdinalIgnoreCase))
                + def.Studios.Count(g => (i.Studios ?? []).Contains(g, StringComparer.OrdinalIgnoreCase));
            return def.All ? hits == chosen : hits > 0;
        };
    }

    /// <summary>GET cantv/tabs/{movies|series|anime|browse:&lt;id&gt;}/me: a browse page's banner and rows, and a visit for its "more".</summary>
    public object Browse(Viewer v, string tab, bool cards, bool excludeAnime = false)
    {
        if (tab.StartsWith("genre:", StringComparison.Ordinal))
        {
            return Genre(v, tab, cards, excludeAnime);
        }

        var sw = System.Diagnostics.Stopwatch.StartNew();
        var user = v.User;
        var nav = NavOf(user);
        if (excludeAnime)
        {
            nav = nav with { AnimeTab = true };   // the client says the Anime tab is on (its own default), whatever navTabs says
        }

        var member = MemberOf(tab, nav, user) ?? throw new ApiException(404, "unknown_tab", "no such tab for this account");
        var avoid = _taste.AvoidIds(v.Id);
        var blob = BlobOf(user);
        var libs = Libraries(user);

        bool Ok(BaseItem? i) => i is Movie or Series && HasArt(i) && i.IsVisible(user) && member(i) && !avoid.Contains(i.Id.ToString("N"));
        List<string> Clean(IEnumerable<Guid> ids, int max) => ids.Distinct().Select(id => _library.GetItemById(id)).Where(Ok).Take(max).Select(i => i!.Id.ToString("N")).ToList();

        var hasSeries = tab is "series" or "anime" || (tab.StartsWith("browse:", StringComparison.Ordinal) && nav.Browse.First(b => b.Id == tab[7..]) is var d && (d.Types.Length == 0 || d.Types.Contains("Series")));
        object ViewMore() => tab is "movies" or "series" or "anime" && nav.LibraryTab ? new { tab = "library", type = tab } : new { grid = "browse:" + tab };

        // ---- rows, top to bottom (browse-tabs.md)
        var rows = new List<Row> { new() { Key = "continue", Id = "continue", Fill = "client" } };
        if (hasSeries)
        {
            rows.Add(new Row { Key = "nextup", Id = "nextup", Fill = "client" });
        }

        var pop = blob?.Rows.FirstOrDefault(r => r.Kind == "popular");
        var top = pop is null ? [] : Clean(pop.Ids, 10);
        if (top.Count >= 5)
        {
            rows.Add(new Row { Key = "top10", Id = "top10", Kind = "top10", Fill = "server", Ranked = true, Ids = top, Title = T("top10", "Top 10 on " + Server + " this month", ("server", Server)) });
        }

        var recent = _library.GetItemList(new InternalItemsQuery(user)
        {
            IncludeItemTypes = tab == "movies" ? [BaseItemKind.Movie] : tab == "series" ? [BaseItemKind.Episode] : [BaseItemKind.Movie, BaseItemKind.Episode],
            Recursive = true,
            IsVirtualItem = false,
            OrderBy = [(ItemSortBy.DateCreated, SortOrder.Descending)],
            Limit = 600,
        }).Select(i => i is Episode e && e.Series is { } s ? s : i).Where(Ok).Select(i => i.Id.ToString("N")).Distinct().Take(24).ToList();
        if (recent.Count > 0)
        {
            rows.Add(new Row { Key = "recent", Id = "recent", Kind = "recent", Fill = "server", Ids = recent, Title = T("recent", "Recently added"), ViewMore = ViewMore() });
        }

        var judged = new HashSet<string>(StringComparer.Ordinal);
        var seedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seedOf = new Dictionary<string, string>(StringComparer.Ordinal);   // Discover row key → its "Because you watched" title
        var n = 0;
        foreach (var br in blob?.Rows.Where(r => r.Kind is not ("popular" or "request" or "new")) ?? [])
        {
            var ids = Clean(br.Ids, 24);
            if (!Dedupe(ids, judged, 4))
            {
                continue;
            }

            if (br.Seed is not null)
            {
                seedNames.Add(br.Seed);
                seedOf["discover:" + n] = br.Seed;
            }

            rows.Add(new Row
            {
                Key = "discover:" + n++, Id = "discover:*", Group = "discover", Kind = br.Kind, Fill = "server", Ids = ids, NotInterested = true,
                Title = br.Kind switch
                {
                    "top" => T("topPicks", "Top picks for " + user.Username, ("name", user.Username)),
                    "because" => T("because", "Because you watched " + br.Seed, ("title", br.Seed)),
                    "trending" => T("trending", "Trending this week"),
                    "anime" => T("animePicks", "Anime picks"),
                    "genre" => T("genre", br.Genre ?? string.Empty, ("name", br.Genre)),
                    "gems" => T("gems", "Hidden gems"),
                    "toprated" => T("topRated", "Top rated"),
                    _ => T(br.Kind, br.Kind),
                },
            });
        }

        // ---- up to 6 genre rows: genres by the viewer's plays in this tab, then by how many tab titles have them;
        //      skip genres under 8 titles and the tab's own genre; 24 each, unplayed first, then by rating.
        //      A genre a Discover row already shows under the same title goes into that row instead (Selfish, Nov 29: row
        //      titles are unique within a tab; Discover's picks first, then the genre's rest) and doesn't use up one of the 6.
        var catalog = CatalogOf(user);
        var titles = catalog.Where(t => member(t.Item) && !avoid.Contains(t.Id)).Select(t => (t.Item, Played: t.Played || t.InProgress)).ToList();
        var genres = titles.SelectMany(t => (t.Item.Genres ?? []).Distinct().Select(g => (g, t.Played)))
            .GroupBy(x => x.g, StringComparer.OrdinalIgnoreCase)
            .Select(g => (Name: g.Key, Played: g.Count(x => x.Played), Count: g.Count()))
            .Where(g => g.Count >= 8 && !(tab == "anime" && g.Name.Equals("Anime", StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(g => g.Played).ThenByDescending(g => g.Count).ToList();
        var genreRows = 0;
        foreach (var g in genres)
        {
            var same = rows.FirstOrDefault(r => TitleText(r) is { } t && t.Equals(g.Name, StringComparison.OrdinalIgnoreCase));
            if (same is null && genreRows >= 6)
            {
                continue;
            }

            var ids = titles.Where(t => (t.Item.Genres ?? []).Contains(g.Name, StringComparer.OrdinalIgnoreCase))
                .OrderBy(t => t.Played).ThenByDescending(t => t.Item.CommunityRating ?? 0).Take(24).Select(t => t.Item.Id.ToString("N")).ToList();
            if (same is not null)
            {
                MergeInto(same, ids);
                continue;
            }

            genreRows++;
            rows.Add(new Row { Key = "genre:" + g.Name, Id = "genre:" + g.Name, Kind = "genre", Fill = "server", Ids = ids, Title = T("genre", g.Name, ("name", g.Name)) });
        }

        UniqueTitles(rows);

        // ---- banner, up to 8 slides (Selfish, Nov 29: the apps' own tab pages had up to 8), with Home's line kinds:
        //      the tab's promotions, the Discover hero, then the tab's Discover picks (Top picks first, then each other
        //      Discover row's first pick) up to 6, then recently added titles the viewer hasn't started up to 8, then more
        //      Discover picks if those ran short.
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
            if (Guid.TryParse(p.ItemId, out var pid) && Ok(_library.GetItemById(pid)))
            {
                Slide(p.ItemId, new { itemId = p.ItemId, source = p.By == "auto" ? "newEpisodes" : "promo", promoId = p.Id, line = p.Schedule is not null ? (object)new { kind = "schedule", schedule = p.Schedule, label = p.Text } : new { kind = "promo", label = p.Text } });
            }
        }

        if (blob?.Hero is { } hero && Clean([hero], 1) is [var heroId])
        {
            var seeds = blob.HeroBecause.Select(g => g.ToString("N")).ToList();
            Slide(heroId, new { itemId = heroId, source = "hero", line = seeds.Count > 0 ? (object)new { kind = "because", seeds, match = blob.HeroMatch } : new { kind = "pitch", match = blob.HeroMatch } });
        }

        var picks = PicksOf(rows, seedOf, user, bannerIds);
        foreach (var (id, line) in picks.Where(_ => slides.Count < 6))
        {
            Slide(id, new { itemId = id, source = "pick", line });
        }

        var started = titles.Where(t => t.Played).Select(t => t.Item.Id.ToString("N")).ToHashSet(StringComparer.Ordinal);
        // Recently added slides carry no pitch (Selfish, Nov 29: the apps draw `pitch` as "You might like this"): a show with
        // a known schedule gets the schedule line (only when it's already cached, so the tab never waits on TMDB), else no line.
        foreach (var id in recent.Where(i => !started.Contains(i)))
        {
            var sched = Guid.TryParse(id, out var rid) ? ScheduleService.Dto(_schedule.Peek(_library.GetItemById(rid))) : null;
            Slide(id, new { itemId = id, source = "recent", line = sched is not null ? new { kind = "schedule", schedule = sched, label = (string?)null } : null });
        }

        foreach (var (id, line) in picks)
        {
            Slide(id, new { itemId = id, source = "pick", line });
        }

        var visit = NewVisit(user.Id, tab, member);
        visit.Judged.UnionWith(judged);
        visit.AllShown.UnionWith(bannerIds);
        foreach (var r in rows.Where(r => r.Ids is not null))
        {
            visit.AllShown.UnionWith(r.Ids!);
        }

        visit.SeedNames.UnionWith(seedNames);
        visit.Titles.UnionWith(rows.Select(TitleText).OfType<string>());
        visit.DiscoverOn = true;
        Prewarm(visit, v);

        return new
        {
            v = 1,
            tab,
            visit = visit.Id,
            built = DateTime.UtcNow,
            banner = new { slides },
            rows = rows.Select(r => r.Dto()),
            more = new { round = 0, batch = 0 },
            animeVersion = AnimeIdsOf(user).Version,
            limits = new { rowMin = RowMin, rowCap = RowCap, batchRows = BatchRows, batchSeeds = BatchSeeds, roundBatches = RoundBatches },
            cards = cards ? Cards(bannerIds.Concat(rows.Where(r => r.Ids is not null).SelectMany(r => r.Ids!))) : null,
            ms = sw.ElapsedMilliseconds,
        };
    }

    /// <summary>GET cantv/tabs/library/me[?type=movies|series|anime]: "Your favorites" of the type, then the client's A–Z grid.</summary>
    public object Library(Viewer v, string? type, bool cards, bool excludeAnime = false)
    {
        var user = v.User;
        var nav = NavOf(user);
        if (excludeAnime)
        {
            nav = nav with { AnimeTab = true };
        }

        var t = type ?? nav.LibraryType;
        t = t is "movies" or "series" or "anime" ? t : "movies";
        if (t == "anime" && !nav.AnimeTab)
        {
            t = "movies";
        }

        var member = MemberOf(t, nav, user)!;
        var favs = _library.GetItemList(new InternalItemsQuery(user)
        {
            IncludeItemTypes = t == "movies" ? [BaseItemKind.Movie] : t == "series" ? [BaseItemKind.Series] : [BaseItemKind.Movie, BaseItemKind.Series],
            IsFavorite = true,
            Recursive = true,
            OrderBy = [(ItemSortBy.SortName, SortOrder.Ascending)],
        }).Where(member).Select(i => i.Id.ToString("N")).ToList();

        var rows = new List<Row>();
        if (favs.Count > 0)
        {
            rows.Add(new Row
            {
                Key = "favorites", Id = "favorites", Kind = "favorites", Fill = "server", Ids = favs.Take(24).ToList(), Title = T("yourFavorites", "Your favorites"),
                ViewMore = favs.Count > 24 ? new { favorites = t } : null,
            });
        }

        rows.Add(new Row
        {
            Key = "grid", Id = "grid", Kind = "grid", Fill = "client",
            Extra = new Dictionary<string, object?>
            {
                ["sortKey"] = "browse:" + t,
                ["query"] = new { includeItemTypes = t == "movies" ? "Movie" : t == "series" ? "Series" : "Movie,Series", excludeAnime = t != "anime" && nav.AnimeTab, onlyAnime = t == "anime" },
                ["title"] = T(t == "movies" ? "allMovies" : t == "series" ? "allSeries" : "allAnime", t == "movies" ? "All movies" : t == "series" ? "All series" : "All anime"),
            },
        });

        return new
        {
            v = 1,
            tab = "library",
            type = t,
            choices = nav.AnimeTab ? new[] { "movies", "series", "anime" } : ["movies", "series"],
            rows = rows.Select(r => r.Dto()),
            animeVersion = AnimeIdsOf(user).Version,
            cards = cards ? Cards(rows.Where(r => r.Ids is not null).SelectMany(r => r.Ids!)) : null,
        };
    }

    private readonly ConcurrentDictionary<Guid, (DateTime At, string Version, List<string> Ids)> _animeIds = new();

    /// <summary>Every anime movie and show the viewer can see (tag "anime" or genre "Anime"), with a version that changes with the set. Cached 10 min.</summary>
    public (string Version, List<string> Ids) AnimeIdsOf(User user)
    {
        if (_animeIds.TryGetValue(user.Id, out var c) && DateTime.UtcNow - c.At < TimeSpan.FromMinutes(10))
        {
            return (c.Version, c.Ids);
        }

        var ids = _library.GetItemList(new InternalItemsQuery(user)
        {
            IncludeItemTypes = [BaseItemKind.Movie, BaseItemKind.Series],
            Recursive = true,
            IsVirtualItem = false,
        }).Where(IsAnime).Select(i => i.Id.ToString("N")).OrderBy(i => i, StringComparer.Ordinal).ToList();
        var version = Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(string.Join(",", ids))))[..16].ToLowerInvariant();
        _animeIds[user.Id] = (DateTime.UtcNow, version, ids);
        return (version, ids);
    }

    /// <summary>GET cantv/tabs/me: the tabs as the server reads navTabs (for prefetching), with the browse filters.</summary>
    public object TabsOf(Viewer v)
    {
        var nav = NavOf(v.User);
        var list = new List<string> { "home", "movies", "series" };
        if (nav.AnimeTab)
        {
            list.Add("anime");
        }

        list.AddRange(nav.Browse.Select(b => "browse:" + b.Id));
        if (nav.LibraryTab)
        {
            list.Add("library");
        }

        return new
        {
            tabs = list,
            animeTab = nav.AnimeTab,
            libraryTab = nav.LibraryTab,
            libraryTabType = nav.LibraryType,
            browse = nav.Browse.Select(b => new { id = b.Id, name = b.Name }),
            stored = nav.Raw is not null,
        };
    }
}
