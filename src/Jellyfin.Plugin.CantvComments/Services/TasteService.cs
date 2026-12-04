using Jellyfin.Plugin.CantvComments.Data;
using Jellyfin.Plugin.CantvComments.Keys;

namespace Jellyfin.Plugin.CantvComments.Services;

/// <summary>
/// A person's taste signals that this plugin owns: their 4-tier ratings and their "Not interested" list.
/// Private: only the person (and server-side jobs with an admin key, e.g. Discover) can read it.
/// </summary>
public sealed class TasteService
{
    public static readonly string[] TierNames = ["", "ass", "bad", "like", "love"];

    private readonly Store _store;
    private readonly KeyIndex _index;

    public TasteService(Store store, KeyIndex index)
    {
        _store = store;
        _index = index;
    }

    /// <summary>Jellyfin item ids (N format) of every library copy of a movie or series key.</summary>
    private List<string> ItemIds(string key)
        => CantvKey.TryParse(key, out var k) && k.Kind is KeyKind.Movie or KeyKind.Series
            ? _index.ResolveThread(k).Select(i => i.Id.ToString("N")).ToList()
            : [];

    /// <summary>
    /// Titles never to recommend to this user: movies/series they rated Ass or Bad, and their "Not interested" list.
    /// Ratings of single seasons or episodes don't hide the whole show.
    /// </summary>
    public List<object> Avoid(string userId)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var list = new List<object>();
        foreach (var (key, _) in _store.DismissalsOf(userId))
        {
            var ids = ItemIds(key);
            if (ids.Count > 0 && seen.Add(key))
            {
                list.Add(new { key, reason = "notInterested", itemIds = ids });
            }
        }

        foreach (var (key, value, _) in _store.RatingsOfUser(userId, 5000))
        {
            if (value > 2)
            {
                continue;
            }

            var ids = ItemIds(key);
            if (ids.Count > 0 && seen.Add(key))
            {
                list.Add(new { key, reason = TierNames[value], itemIds = ids });
            }
        }

        return list;
    }

    /// <summary>The avoid list as a set of Jellyfin item ids (N format): Not interested + Bad + Ass titles, every library copy.</summary>
    public HashSet<string> AvoidIds(string userId)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, _) in _store.DismissalsOf(userId))
        {
            set.UnionWith(ItemIds(key));
        }

        foreach (var (key, value, _) in _store.RatingsOfUser(userId, 5000))
        {
            if (value is >= 1 and <= 2)
            {
                set.UnionWith(ItemIds(key));
            }
        }

        return set;
    }

    /// <summary>Everything Discover needs for one user: all ratings (any level, with item ids for titles) and the avoid list.</summary>
    public object Signals(string userId) => new
    {
        userId,
        ratings = _store.RatingsOfUser(userId, 5000).Select(r => new
        {
            key = r.Key,
            value = r.Value,
            tier = r.Value is >= 1 and <= 4 ? TierNames[r.Value] : null,
            updatedAt = r.UpdatedAt,
            itemIds = ItemIds(r.Key),
        }),
        notInterested = _store.DismissalsOf(userId).Select(d => new { key = d.Key, createdAt = d.CreatedAt, itemIds = ItemIds(d.Key) }),
        avoid = Avoid(userId),
    };

    /// <summary>The person's ratings of whole movies/series, with the library copies' item ids (for genre affinity).</summary>
    public IEnumerable<(List<string> ItemIds, int Value)> RatedTitles(string userId)
    {
        foreach (var (key, value, _) in _store.RatingsOfUser(userId, 5000))
        {
            var ids = ItemIds(key);
            if (ids.Count > 0)
            {
                yield return (ids, value);
            }
        }
    }

    public bool SetNotInterested(Viewer viewer, string rawKey, bool on)
    {
        var k = CommentService.ParseKey(rawKey);
        if (k.Kind is not (KeyKind.Movie or KeyKind.Series) || !_index.ThreadExists(k))
        {
            throw new ApiException(404, "not_found", "no such movie or show in this library");
        }

        if (viewer.IsReadOnly)
        {
            throw new ApiException(403, "read_only", "this account can't change recommendations");
        }

        _store.SetDismissed(k.ToString(), viewer.Id, on);
        _store.TouchTaste(viewer.Id);
        return on;
    }
}
