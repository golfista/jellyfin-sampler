using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;

namespace Jellyfin.Plugin.CantvComments.Services;

/// <summary>
/// 0.5.36 (owner, Dec 3 2026): the viewer's own favorites and liked titles lead the banner (up to 5), Netflix "watch later" style:
/// a movie they haven't finished, or a show with episodes they haven't played (never started, partway, or new episodes or a
/// new season since they caught up). Line <c>{kind:"saved", reason:"loved"|"favorite"|"liked", label}</c>.
/// Their own data only, shown only to them, memory only (3 min, dropped on UserDataSaved).
/// </summary>
public sealed partial class HomeService
{
    /// <summary>At most this many favorites/likes slides per banner (the banner itself holds 8).</summary>
    private const int SavedMax = 5;   // owner, Dec 3 2026

    private readonly ConcurrentDictionary<Guid, (DateTime At, List<Saved> List)> _saved = new();

    /// <summary>"New" labels only while the arrival is this recent (older arrivals still count as unfinished, without the label).</summary>
    private const int SavedNewDays = 30;

    internal sealed record Saved(BaseItem Item, string Reason, bool Fresh, DateTime At, string? News);

    /// <summary>Two separate tags (owner, Dec 3): label = why ("In your favorites" / "You loved this" / "In your likes"), only this viewer has it;
    /// news + newsLabel = "New Season" / "New Episodes" or null, the same tag caught-up viewers get without a favorite.</summary>
    private static object SavedLine(Saved s)
    {
        var why = s.Reason switch { "loved" => "You loved this", "favorite" => "In your favorites", _ => "In your likes" };
        var news = s.News switch { "newSeason" => "New Season", "newEpisodes" => "New Episodes", _ => null };
        return new { kind = "saved", reason = s.Reason, label = why, news = s.News, newsLabel = news };
    }

    /// <summary>
    /// Eligible favorites/liked titles, best first: favorites, then loved, then liked; within each, shows with something new
    /// since the viewer's last play (newest arrival first), then the rest in a per-viewer daily order (different ones each day).
    /// </summary>
    private List<Saved> SavedFor(Viewer v)
    {
        var user = v.User;
        if (_saved.TryGetValue(user.Id, out var c) && DateTime.UtcNow - c.At < TimeSpan.FromMinutes(3))
        {
            return c.List;
        }

        // Reason per title: favorite > loved > liked (owner: favorites first, then loved, then liked). Ratings of whole movies/series; every library copy.
        var reasons = new Dictionary<Guid, string>();
        foreach (var (ids, value) in _taste.RatedTitles(v.Id))
        {
            if (value < 3)
            {
                continue;
            }

            foreach (var s in ids)
            {
                if (Guid.TryParse(s, out var g))
                {
                    reasons[g] = value == 4 ? "loved" : "liked";
                }
            }
        }

        foreach (var i in _library.GetItemList(new InternalItemsQuery(user)
        {
            IncludeItemTypes = [BaseItemKind.Movie, BaseItemKind.Series],
            IsFavorite = true,
            Recursive = true,
            Limit = 500,
        }))
        {
            reasons[i.Id] = "favorite";
        }

        var list = new List<Saved>();
        var titles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (id, reason) in reasons)
        {
            if (_library.GetItemById(id) is not { } item || item is not (Movie or Series) || !item.IsVisible(user))
            {
                continue;
            }

            if (Eligible(user, item) is not { } e || !titles.Add(item.GetBaseItemKind() + "|" + item.Name + "|" + item.ProductionYear))
            {
                continue;   // finished, or another library copy of the same title
            }

            list.Add(new Saved(item, reason, e.Fresh, e.At, e.News));
        }

        var day = DateTime.UtcNow.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture);
        static int Rank(string r) => r switch { "favorite" => 0, "loved" => 1, _ => 2 };
        list = list.OrderBy(s => Rank(s.Reason)).ThenByDescending(s => s.Fresh)
            .ThenByDescending(s => s.Fresh ? s.At : DateTime.MinValue).ThenBy(s => DayOrder(user.Id, day, s.Item.Id))
            .ToList();
        _saved[user.Id] = (DateTime.UtcNow, list);
        return list;
    }

    private static uint DayOrder(Guid user, string day, Guid item)
        => BitConverter.ToUInt32(MD5.HashData(Encoding.UTF8.GetBytes(user.ToString("N") + day + item.ToString("N"))), 0);

    /// <summary>
    /// Null = nothing left to watch: a movie ever started or played, or a show watched up to its furthest episode (skipped older episodes don't
    /// count). A show comes back when episodes past that point arrive. Fresh = every episode past that point arrived after they
    /// reached it (0.5.40: a rewatch since doesn't change that); News = newSeason when the first of them opens a later season, else newEpisodes (only
    /// within SavedNewDays of the arrival). A never-started show or movie is plain "watch later" (not fresh, no news).
    /// </summary>
    private (bool Fresh, DateTime At, string? News)? Eligible(User user, BaseItem item)
    {
        if (item is Movie)
        {
            // 0.5.38 (owner, Dec 3): only movies never started. Jellyfin clears Played when a rewatch starts and counts starts,
            // not finishes, so a half-done rewatch looked unwatched (one account: a movie with 42 starts, Played false). A paused first
            // watch is in Continue Watching anyway.
            // 0.5.39: with the person's seen list (SeenService), a paused first watch shows again and a rewatch never does.
            var md = _userData.GetUserData(user, item);
            if (md is { Played: true })
            {
                return null;
            }

            var seen = _seen.SeenFor(user.Id);
            if (seen is null)
            {
                return md?.PlayCount > 0 || md?.PlaybackPositionTicks > 0 ? null : (false, item.DateCreated, null);   // not seeded yet
            }

            return _seen.KeyOf(item) is { } mk && seen.Contains(mk) ? null : (false, item.DateCreated, null);
        }

        var eps = _library.GetItemList(new InternalItemsQuery(user)
        {
            AncestorIds = [item.Id],
            IncludeItemTypes = [BaseItemKind.Episode],
            IsVirtualItem = false,
            Recursive = true,
            Limit = 5000,
        }).OfType<Episode>().Where(e => e.ParentIndexNumber is > 0 && e.IndexNumber is not null).ToList();
        if (eps.Count == 0)
        {
            return null;
        }

        var data = eps.ToDictionary(e => e.Id, e => _userData.GetUserData(user, e));
        var played = eps.Where(e => data[e.Id]?.Played == true).ToList();
        // 0.5.40: Jellyfin clears an episode's Played when it starts again, so a rewatch can hide how far they got; the
        // seen list keeps the furthest episode ever finished and when they got there.
        var stored = _seen.ShowFor(user.Id, item);
        if (played.Count == 0 && stored is null)
        {
            return (false, eps.Max(e => e.DateCreated), null);   // never started: watch later
        }

        static (int S, int E) Pos(Episode e) => (e.ParentIndexNumber!.Value, e.IndexNumber!.Value);
        (int S, int E) furthestPlayed = played.Count > 0 ? played.Select(Pos).Max() : (0, 0);
        (int S, int E) furthest = stored is { } st && (st.S, st.E).CompareTo(furthestPlayed) >= 0 ? (st.S, st.E) : furthestPlayed;
        var after = eps.Where(e => Pos(e).CompareTo(furthest) > 0 && data[e.Id]?.Played != true).ToList();
        if (after.Count == 0)
        {
            return null;   // finished (up to the newest episode there is)
        }

        // When they reached that point: the seen list's date, else the furthest played episode's last play. Episodes after it
        // that all arrived later = they were caught up, even if they've been rewatching earlier episodes since.
        var reached = stored is { } st2 && (st2.S, st2.E).CompareTo(furthest) == 0
            ? st2.At
            : played.Where(e => Pos(e) == furthest).Max(e => data[e.Id]?.LastPlayedDate) ?? DateTime.MinValue;
        var newest = after.Max(e => e.DateCreated);
        if (!after.All(e => e.DateCreated > reached))
        {
            return (false, newest, null);   // partway through: unfinished, nothing "new"
        }

        var first = after.OrderBy(Pos).First();
        var news = newest >= DateTime.UtcNow.AddDays(-SavedNewDays) ? (Pos(first).S > furthest.S ? "newSeason" : "newEpisodes") : null;
        return (true, newest, news);
    }
}
