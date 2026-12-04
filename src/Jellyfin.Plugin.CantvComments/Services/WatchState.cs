using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Plugin.CantvComments.Keys;
using MediaBrowser.Controller.Library;

namespace Jellyfin.Plugin.CantvComments.Services;

public readonly record struct WatchInfo(bool Played, long PositionTicks);

/// <summary>Reads a viewer's own Played / resume position for keys, in-process (no HTTP).</summary>
public sealed class WatchStateService
{
    private readonly KeyIndex _index;
    private readonly IUserDataManager _userData;

    public WatchStateService(KeyIndex index, IUserDataManager userData)
    {
        _index = index;
        _userData = userData;
    }

    /// <summary>
    /// True when the viewer has finished the whole show: every regular episode (specials don't count) is played.
    /// Computed from the episodes, because a series' own stored user data doesn't carry a reliable Played flag.
    /// </summary>
    public bool SeriesPlayed(User user, CantvKey seriesKey)
    {
        var eps = _index.EpisodesOf(seriesKey).Where(e => !e.Key.Contains(":s00:", StringComparison.Ordinal)).ToList();
        if (eps.Count == 0)
        {
            return false;
        }

        // Several library copies can share a key: the key counts as played if any copy is.
        return eps.GroupBy(e => e.Key).All(g => g.Any(e =>
        {
            var item = _index.GetItem(e.Id);
            return item is not null && _userData.GetUserData(user, item)?.Played == true;
        }));
    }

    /// <summary>
    /// State for each requested key of one thread (movie key, or episode keys of a series).
    /// Several library copies sharing a key: played if any copy is played, furthest position wins.
    /// </summary>
    public Dictionary<string, WatchInfo> For(User user, CantvKey threadKey, IReadOnlyCollection<string> keys)
    {
        var result = new Dictionary<string, WatchInfo>(StringComparer.Ordinal);
        if (keys.Count == 0)
        {
            return result;
        }

        IEnumerable<(string Key, Guid Id)> candidates = threadKey.Kind == KeyKind.Movie
            ? _index.ResolveThread(threadKey).Select(i => (threadKey.ToString(), i.Id))
            : _index.EpisodesOf(threadKey).Where(e => keys.Contains(e.Key));

        foreach (var (key, id) in candidates)
        {
            var item = _index.GetItem(id);
            if (item is null)
            {
                continue;
            }

            var data = _userData.GetUserData(user, item);
            var info = new WatchInfo(data?.Played ?? false, data?.PlaybackPositionTicks ?? 0);
            if (result.TryGetValue(key, out var prev))
            {
                info = new WatchInfo(prev.Played || info.Played, Math.Max(prev.PositionTicks, info.PositionTicks));
            }

            result[key] = info;
        }

        return result;
    }
}
