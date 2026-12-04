using Jellyfin.Database.Implementations.Entities;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;

namespace Jellyfin.Plugin.CantvComments.Services;

/// <summary>
/// 0.5.50 (owner via Selfish, Dec 4 2026; Selfish's home-rows spec → "Genres row and genre pages"): the genre
/// discovery page, GET cantv/tabs/genre:&lt;name&gt;/me (+ /more), feature `genreTabs`. Members: movies and shows with that
/// genre (case-insensitive); while the Anime tab is on (navTabs, or excludeAnime=1) anime is left out unless the genre IS
/// "Anime". Banner in Home's order; rows: the viewer's Discover rows inside the genre, then the catalog rows (New in, Top
/// rated, movies, series, Anime, Hidden gems, decades, co-genre mixes), every one with at least RowMin titles, then the
/// client's Browse all grid. The generated "more" rows are restricted to the genre by the visit's member test.
/// "Popular in" isn't built: a server-wide play ranking needs cantv.us first, and at the ≥3-viewer floor no genre has 8.
/// </summary>
public sealed partial class HomeService
{
    private const int GenreMixes = 4;
    private const int GenreDecades = 3;

    public object Genre(Viewer v, string tab, bool cards, bool excludeAnime)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var user = v.User;
        var nav = NavOf(user);
        if (excludeAnime)
        {
            nav = nav with { AnimeTab = true };
        }

        var member = MemberOf(tab, nav, user) ?? throw new ApiException(404, "unknown_tab", "no such tab for this account");
        var avoid = _taste.AvoidIds(v.Id);
        var titles = CatalogOf(user).Where(t => member(t.Item) && !avoid.Contains(t.Id)).ToList();
        if (titles.Count == 0)
        {
            throw new ApiException(404, "unknown_tab", "no titles with this genre for this account");
        }

        var asked = tab[6..].Trim();
        var name = titles.SelectMany(t => t.Genres).FirstOrDefault(g => g.Equals(asked, StringComparison.OrdinalIgnoreCase)) ?? asked;
        var animeGenre = name.Equals("Anime", StringComparison.OrdinalIgnoreCase);
        var blob = BlobOf(user);

        bool Ok(BaseItem? i) => i is Movie or Series && HasArt(i) && i.IsVisible(user) && member(i) && !avoid.Contains(i.Id.ToString("N"));
        List<string> Clean(IEnumerable<Guid> ids, int max) => ids.Distinct().Select(id => _library.GetItemById(id)).Where(Ok).Take(max).Select(i => i!.Id.ToString("N")).ToList();
        static bool Started(Title t) => t.Played || t.InProgress;

        var rows = new List<Row>();
        var judged = new HashSet<string>(StringComparer.Ordinal);
        var seedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seedOf = new Dictionary<string, string>(StringComparer.Ordinal);

        // ---- 1. this viewer's recommendations inside the genre (the Discover rows, restricted)
        var n = 0;
        foreach (var br in blob?.Rows.Where(r => r.Kind is not ("popular" or "request" or "new")) ?? [])
        {
            var ids = Clean(br.Ids, 24);
            if (!Dedupe(ids, judged, RowMin))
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
                    "genre" when string.Equals(br.Genre, name, StringComparison.OrdinalIgnoreCase) => T("picks", name + " picks", ("genre", name)),
                    "genre" => T("genre", br.Genre ?? string.Empty, ("name", br.Genre)),
                    "gems" => T("gems", "Hidden gems"),
                    "toprated" => T("topRated", "Top rated"),
                    _ => T(br.Kind, br.Kind),
                },
            });
        }

        // ---- 2. the catalog rows; each one only with RowMin titles after the page's dedupe
        void Cat(string key, string kind, Dictionary<string, object?> title, IEnumerable<Title> src)
        {
            // titles not on the page yet first (stable: each row's own order within both halves), so later rows aren't all repeats
            var ids = src.Select(t => t.Id).Distinct().OrderBy(judged.Contains).Take(24).ToList();
            if (Dedupe(ids, judged, RowMin))
            {
                rows.Add(new Row { Key = key, Id = key, Kind = kind, Fill = "server", Ids = ids, Title = title });
            }
        }

        IEnumerable<Title> Best(IEnumerable<Title> src) => src.OrderBy(Started).ThenByDescending(t => t.Rating ?? 0);

        var newSince = DateTime.UtcNow.AddDays(-180);
        DateTime Added(Title t) => (t.Item is Series s ? s.DateLastMediaAdded : null) ?? t.Item.DateCreated;
        var recent = titles.Where(t => Added(t) >= newSince).OrderByDescending(Added).ToList();
        Cat("newIn", "new", T("newIn", "New in " + name, ("name", name)), recent);

        Cat("topRated", "toprated", T("topRated", "Top rated"), Best(titles.Where(t => t.Rating is > 0)));

        var movies = titles.Where(t => t.Item is Movie).ToList();
        var shows = titles.Where(t => t.Item is Series).ToList();
        if (movies.Count > 0 && shows.Count > 0)
        {
            IEnumerable<Title> Newest(IEnumerable<Title> src) => src.OrderBy(Started).ThenByDescending(t => t.Item.PremiereDate ?? DateTime.MinValue).ThenByDescending(t => t.Year ?? 0);
            Cat("movies", "movies", T("genreMovies", name + " movies", ("name", name)), Newest(movies));
            Cat("series", "series", T("genreSeries", name + " series", ("name", name)), Newest(shows));
        }

        if (!nav.AnimeTab && !animeGenre)
        {
            Cat("anime", "anime", T("anime", "Anime"), Best(titles.Where(t => t.Anime)));
        }

        var oldEnough = DateTime.UtcNow.Year - 3;
        Cat("gems", "gems", T("gems", "Hidden gems"),
            titles.Where(t => !Started(t) && t.Rating >= 7 && (t.Year ?? 9999) <= oldEnough && !judged.Contains(t.Id)).OrderByDescending(t => t.Rating));

        var decades = titles.Where(t => t.Year is > 1900).GroupBy(t => t.Year!.Value / 10 * 10)
            .Where(g => g.Count() >= RowMin).OrderByDescending(g => g.Count()).Take(GenreDecades).OrderByDescending(g => g.Key).ToList();
        if (decades.Count > 1)
        {
            foreach (var d in decades)
            {
                var label = d.Key >= 2000 ? d.Key + "s" : (d.Key % 100).ToString("00", System.Globalization.CultureInfo.InvariantCulture) + "s";
                Cat("decade:" + d.Key, "decade", T("genreDecade", name + " from the " + label, ("name", name), ("decade", d.Key)), Best(d));
            }
        }

        var mixes = titles.SelectMany(t => t.Genres.Distinct(StringComparer.OrdinalIgnoreCase))
            .Where(g => !g.Equals(name, StringComparison.OrdinalIgnoreCase) && !(nav.AnimeTab && !animeGenre && g.Equals("Anime", StringComparison.OrdinalIgnoreCase)))
            .GroupBy(g => g, StringComparer.OrdinalIgnoreCase).Select(g => (Name: g.Key, Count: g.Count()))
            .Where(g => g.Count >= RowMin && g.Count < titles.Count).OrderByDescending(g => g.Count).ToList();
        var mixRows = 0;
        foreach (var m in mixes)
        {
            if (mixRows >= GenreMixes)
            {
                break;
            }

            var before = rows.Count;
            Cat("mix:" + m.Name, "mix", T("genreMix", name + " + " + m.Name, ("name", name), ("other", m.Name)),
                Best(titles.Where(t => t.Genres.Contains(m.Name, StringComparer.OrdinalIgnoreCase))));
            mixRows += rows.Count > before ? 1 : 0;
        }

        UniqueTitles(rows);

        // ---- 3. Browse all: the client's A–Z grid of the genre (Library grid with the genre picked)
        rows.Add(new Row
        {
            Key = "grid", Id = "grid", Kind = "grid", Fill = "client",
            Extra = new Dictionary<string, object?>
            {
                ["sortKey"] = "genre:" + name,
                ["query"] = new { includeItemTypes = "Movie,Series", genres = new[] { name }, excludeAnime = nav.AnimeTab && !animeGenre, onlyAnime = false },
                ["title"] = T("allGenre", "All " + name, ("name", name)),
            },
        });

        // ---- banner, Home's order inside the genre: requests that arrived, saved, promotions + caught-up shows, the Discover
        //      hero, Discover picks to 6, then new titles the viewer hasn't started, then more picks.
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

        foreach (var t in recent.Where(t => !Started(t)))
        {
            var sched = ScheduleService.Dto(_schedule.Peek(t.Item));
            Slide(t.Id, new { itemId = t.Id, source = "recent", line = sched is not null ? new { kind = "schedule", schedule = sched, label = (string?)null } : null });
        }

        foreach (var (id, line) in picks)
        {
            Slide(id, new { itemId = id, source = "pick", line });
        }

        var visit = NewVisit(user.Id, tab, member);
        visit.GenreName = name;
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
            genre = name,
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
}
