using System.Collections.Concurrent;
using Jellyfin.Data.Enums;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.CantvComments.Keys;

/// <summary>
/// Item → key and key → items. Movies and series are indexed in memory; episode lists are
/// cached per series. Invalidated by library events (not a TTL), so a Gelato merge or a rescan
/// that re-ids an item never leaves a stale mapping behind.
/// </summary>
public sealed class KeyIndex : IDisposable
{
    private static readonly TimeSpan EpisodeCacheTtl = TimeSpan.FromMinutes(30);

    private readonly ILibraryManager _library;
    private readonly ILogger<KeyIndex> _logger;
    private readonly object _buildLock = new();
    private volatile Dictionary<string, List<Guid>>? _threads;
    private readonly ConcurrentDictionary<Guid, (DateTime At, IReadOnlyList<(string Key, Guid Id)> Eps)> _episodes = new();

    public KeyIndex(ILibraryManager library, ILogger<KeyIndex> logger)
    {
        _library = library;
        _logger = logger;
        _library.ItemAdded += OnItemChanged;
        _library.ItemUpdated += OnItemChanged;
        _library.ItemRemoved += OnItemChanged;
    }

    public void Dispose()
    {
        _library.ItemAdded -= OnItemChanged;
        _library.ItemUpdated -= OnItemChanged;
        _library.ItemRemoved -= OnItemChanged;
    }

    private void OnItemChanged(object? sender, ItemChangeEventArgs e)
    {
        switch (e.Item)
        {
            case Movie or Series:
                _threads = null;
                if (e.Item is Series s)
                {
                    _episodes.TryRemove(s.Id, out _);
                }

                break;
            case Episode ep:
                _episodes.TryRemove(ep.SeriesId, out _);
                break;
            case Season se:
                _episodes.TryRemove(se.SeriesId, out _);
                break;
        }
    }

    // ---------- item → key ----------

    /// <summary>Key for a movie, series, season or episode; null for other item types.</summary>
    public CantvKey? GetKey(BaseItem item)
    {
        switch (item)
        {
            case Movie m:
                return KeyFor(m, isMovie: true);
            case Series s:
                return KeyFor(s, isMovie: false);
            case Season se:
            {
                var series = se.Series;
                if (series is null || se.IndexNumber is null)
                {
                    return CantvKey.ForSeries("jf", se.Id.ToString("N"));
                }

                return KeyFor(series, false).WithSeason(se.IndexNumber.Value);
            }

            case Episode ep:
            {
                var series = ep.Series;
                var season = ep.ParentIndexNumber ?? ep.Season?.IndexNumber;
                if (series is null || season is null || ep.IndexNumber is null)
                {
                    // Not identifiable as SxxEyy: key the episode on its own id (flagged fallback).
                    return CantvKey.ForSeries("jf", ep.Id.ToString("N"));
                }

                return KeyFor(series, false).WithEpisode(season.Value, ep.IndexNumber.Value);
            }

            default:
                return null;
        }
    }

    private static CantvKey KeyFor(BaseItem item, bool isMovie)
    {
        foreach (var provider in CantvKey.ProviderOrder)
        {
            string? id = provider switch
            {
                "tmdb" => item.GetProviderId(MetadataProvider.Tmdb),
                "tvdb" => item.GetProviderId(MetadataProvider.Tvdb),
                "imdb" => item.GetProviderId(MetadataProvider.Imdb),
                "anilist" => item.GetProviderId("AniList"),
                _ => item.Id.ToString("N"),
            };
            if (!string.IsNullOrWhiteSpace(id) && System.Text.RegularExpressions.Regex.IsMatch(id, "^[A-Za-z0-9_.-]{1,64}$"))
            {
                return isMovie ? CantvKey.ForMovie(provider, id) : CantvKey.ForSeries(provider, id);
            }
        }

        return isMovie ? CantvKey.ForMovie("jf", item.Id.ToString("N")) : CantvKey.ForSeries("jf", item.Id.ToString("N"));
    }

    // ---------- key → items ----------

    private Dictionary<string, List<Guid>> Threads
    {
        get
        {
            var t = _threads;
            if (t is not null)
            {
                return t;
            }

            lock (_buildLock)
            {
                if (_threads is not null)
                {
                    return _threads;
                }

                var started = DateTime.UtcNow;
                var map = new Dictionary<string, List<Guid>>(StringComparer.Ordinal);
                var items = _library.GetItemList(new InternalItemsQuery
                {
                    IncludeItemTypes = [BaseItemKind.Movie, BaseItemKind.Series],
                    Recursive = true,
                    IsVirtualItem = false,
                });
                foreach (var item in items)
                {
                    var key = GetKey(item);
                    if (key is null)
                    {
                        continue;
                    }

                    var k = key.ToString();
                    if (!map.TryGetValue(k, out var list))
                    {
                        map[k] = list = [];
                    }

                    list.Add(item.Id);
                }

                _logger.LogInformation("[cantv-comments] key index built: {Count} threads in {Ms} ms", map.Count, (DateTime.UtcNow - started).TotalMilliseconds);
                _threads = map;
                return map;
            }
        }
    }

    /// <summary>Library items (movies or series) for a thread key. Empty if the key isn't in the library.</summary>
    public IReadOnlyList<BaseItem> ResolveThread(CantvKey threadKey)
    {
        if (!Threads.TryGetValue(threadKey.ThreadKey.ToString(), out var ids))
        {
            return [];
        }

        return ids.Select(_library.GetItemById).Where(i => i is not null).Cast<BaseItem>().ToList();
    }

    public bool ThreadExists(CantvKey key) => Threads.ContainsKey(key.ThreadKey.ToString());

    /// <summary>All episodes of a series thread, as (episode key, item id). Several library copies may share a key.</summary>
    public IReadOnlyList<(string Key, Guid Id)> EpisodesOf(CantvKey seriesKey)
    {
        var result = new List<(string, Guid)>();
        foreach (var series in ResolveThread(seriesKey).OfType<Series>())
        {
            if (!_episodes.TryGetValue(series.Id, out var cached) || DateTime.UtcNow - cached.At > EpisodeCacheTtl)
            {
                var eps = _library.GetItemList(new InternalItemsQuery
                {
                    AncestorIds = [series.Id],
                    IncludeItemTypes = [BaseItemKind.Episode],
                    Recursive = true,
                    IsVirtualItem = false,
                });
                var list = new List<(string, Guid)>(eps.Count);
                foreach (var ep in eps)
                {
                    var k = GetKey(ep);
                    if (k is not null && k.Kind == KeyKind.Episode)
                    {
                        list.Add((k.ToString(), ep.Id));
                    }
                }

                cached = (DateTime.UtcNow, list);
                _episodes[series.Id] = cached;
            }

            result.AddRange(cached.Eps);
        }

        return result;
    }

    public BaseItem? GetItem(Guid id) => _library.GetItemById(id);
}
