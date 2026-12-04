using System.Collections.Concurrent;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Plugin.CantvComments.Data;
using Jellyfin.Plugin.CantvComments.Keys;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.CantvComments.Services;

/// <summary>
/// "Seen before" for movies (0.5.39, owner Dec 3 2026; see SeenStore). Seeds each user once (every movie already played or
/// started), then adds a row whenever Jellyfin marks a movie played and removes it when the person marks it unplayed.
/// Read only for the viewer themselves: their banner (HomeSaved) and GET cantv/taste/seen.
/// </summary>
public sealed class SeenService : IHostedService
{
    private static readonly TimeSpan Ttl = TimeSpan.FromMinutes(10);

    private readonly Store _store;
    private readonly KeyIndex _index;
    private readonly ILibraryManager _library;
    private readonly IUserManager _users;
    private readonly IUserDataManager _userData;
    private readonly ILogger<SeenService> _log;
    private readonly ConcurrentDictionary<Guid, (DateTime At, HashSet<string> Keys)> _cache = new();
    private readonly object _seedLock = new();
    private readonly ConcurrentDictionary<Guid, (DateTime At, Dictionary<string, (int S, int E, DateTime At)> Shows)> _shows = new();
    private readonly ConcurrentDictionary<(Guid User, Guid Series), Timer> _recheck = new();

    public SeenService(Store store, KeyIndex index, ILibraryManager library, IUserManager users, IUserDataManager userData, ILogger<SeenService> log)
    {
        _store = store;
        _index = index;
        _library = library;
        _users = users;
        _userData = userData;
        _log = log;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _userData.UserDataSaved += OnSaved;
        _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(45)).ConfigureAwait(false);   // let startup settle (GetKey reads provider ids, no index needed)
            foreach (var u in _users.GetUsers().ToList())
            {
                try
                {
                    EnsureSeeded(u.Id);
                    EnsureShowsSeeded(u.Id);
                }
                catch (Exception ex)
                {
                    _log.LogWarning(ex, "[cantv-comments] seen: seeding a user failed");
                }
            }
        }, CancellationToken.None);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _userData.UserDataSaved -= OnSaved;
        return Task.CompletedTask;
    }

    /// <summary>The movie's key (shared by every library copy), or null.</summary>
    public string? KeyOf(BaseItem item) => item is Movie ? _index.GetKey(item)?.ToString() : null;

    /// <summary>Keys of the movies this person has seen. Null while their seed hasn't run (callers fall back to "never started").</summary>
    public HashSet<string>? SeenFor(Guid userId)
    {
        if (_cache.TryGetValue(userId, out var c) && DateTime.UtcNow - c.At < Ttl)
        {
            return c.Keys;
        }

        var uid = userId.ToString("N");
        if (!_store.SeenSeeded(uid))
        {
            // A user created after startup (a new household profile): seed now in the background; until then callers fall back.
            _ = Task.Run(() =>
            {
                try
                {
                    EnsureSeeded(userId);
                }
                catch (Exception ex)
                {
                    _log.LogWarning(ex, "[cantv-comments] seen: seeding a user failed");
                }
            });
            return null;
        }

        var keys = _store.SeenKeys(uid);
        _cache[userId] = (DateTime.UtcNow, keys);
        return keys;
    }

    /// <summary>The furthest episode this person has finished in a show, and when; null if none or not seeded yet.</summary>
    public (int S, int E, DateTime At)? ShowFor(Guid userId, BaseItem series)
    {
        if (_index.GetKey(series)?.ToString() is not { } key)
        {
            return null;
        }

        if (!(_shows.TryGetValue(userId, out var c) && DateTime.UtcNow - c.At < Ttl))
        {
            var uid = userId.ToString("N");
            if (!_store.ShowsSeeded(uid))
            {
                _ = Task.Run(() =>
                {
                    try
                    {
                        EnsureShowsSeeded(userId);
                    }
                    catch (Exception ex)
                    {
                        _log.LogWarning(ex, "[cantv-comments] seen: seeding shows failed");
                    }
                });
                return null;
            }

            c = (DateTime.UtcNow, _store.SeenShows(uid));
            _shows[userId] = c;
        }

        return c.Shows.TryGetValue(key, out var v) ? v : null;
    }

    private static (int S, int E)? PosOf(Episode e) => e.ParentIndexNumber is > 0 && e.IndexNumber is { } n ? (e.ParentIndexNumber.Value, n) : null;

    /// <summary>The furthest episode marked played in a show right now, with its last play date.</summary>
    private ((int S, int E) Pos, DateTime At)? FurthestPlayed(User user, BaseItem series)
    {
        ((int S, int E) Pos, DateTime At)? best = null;
        foreach (var e in _library.GetItemList(new InternalItemsQuery(user)
        {
            AncestorIds = [series.Id],
            IncludeItemTypes = [BaseItemKind.Episode],
            IsPlayed = true,
            Recursive = true,
            Limit = 5000,
        }).OfType<Episode>())
        {
            if (PosOf(e) is { } p && (best is null || p.CompareTo(best.Value.Pos) > 0))
            {
                best = (p, _userData.GetUserData(user, e)?.LastPlayedDate ?? DateTime.UtcNow);
            }
        }

        return best;
    }

    private void EnsureShowsSeeded(Guid userId)
    {
        var uid = userId.ToString("N");
        lock (_seedLock)
        {
            if (_store.ShowsSeeded(uid) || _users.GetUserById(userId) is not { } user)
            {
                return;
            }

            var n = 0;
            var best = new Dictionary<Guid, ((int S, int E) Pos, DateTime At)>();
            foreach (var e in _library.GetItemList(new InternalItemsQuery(user)
            {
                IncludeItemTypes = [BaseItemKind.Episode],
                IsPlayed = true,
                Recursive = true,
            }).OfType<Episode>())
            {
                if (e.SeriesId == Guid.Empty || PosOf(e) is not { } p)
                {
                    continue;
                }

                if (!best.TryGetValue(e.SeriesId, out var b) || p.CompareTo(b.Pos) > 0)
                {
                    best[e.SeriesId] = (p, _userData.GetUserData(user, e)?.LastPlayedDate ?? DateTime.UtcNow);
                }
            }

            foreach (var (sid, b) in best)
            {
                if (_library.GetItemById(sid) is { } series && _index.GetKey(series)?.ToString() is { } key)
                {
                    _store.SetShowSeen(uid, key, b.Pos.S, b.Pos.E, b.At, "seed");
                    n++;
                }
            }

            _store.MarkShowsSeeded(uid);
            _shows.TryRemove(userId, out _);
            _log.LogInformation("[cantv-comments] seen: seeded a user with {Count} shows", n);
        }
    }

    /// <summary>After the person marks episodes unwatched (many events for a whole show): reset the show to what's still played.</summary>
    private void RecheckShowSoon(Guid userId, Guid seriesId)
    {
        var k = (userId, seriesId);
        var t = new Timer(_ =>
        {
            _recheck.TryRemove(k, out var _);
            try
            {
                if (_users.GetUserById(userId) is not { } user || _library.GetItemById(seriesId) is not { } series || _index.GetKey(series)?.ToString() is not { } key)
                {
                    return;
                }

                var uid = userId.ToString("N");
                if (FurthestPlayed(user, series) is { } f)
                {
                    _store.SetShowSeen(uid, key, f.Pos.S, f.Pos.E, f.At, "unmarked", force: true);
                }
                else
                {
                    _store.DeleteShowSeen(uid, key);
                }

                _shows.TryRemove(userId, out var _);
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "[cantv-comments] seen: rechecking a show failed");
            }
        }, null, Timeout.Infinite, Timeout.Infinite);
        var cur = _recheck.AddOrUpdate(k, t, (_, old) => { old.Dispose(); return t; });
        cur.Change(TimeSpan.FromSeconds(3), Timeout.InfiniteTimeSpan);
    }

    public bool Seen(Guid userId, BaseItem item) => KeyOf(item) is { } k && SeenFor(userId) is { } s && s.Contains(k);

    private void EnsureSeeded(Guid userId)
    {
        var uid = userId.ToString("N");
        lock (_seedLock)
        {
            if (_store.SeenSeeded(uid) || _users.GetUserById(userId) is not { } user)
            {
                return;
            }

            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var m in _library.GetItemList(new InternalItemsQuery(user) { IncludeItemTypes = [BaseItemKind.Movie], Recursive = true, IsVirtualItem = false }))
            {
                var d = _userData.GetUserData(user, m);
                if (d is null || !(d.Played || d.PlayCount > 0 || d.PlaybackPositionTicks > 0))
                {
                    continue;
                }

                if (KeyOf(m) is { } k)
                {
                    keys.Add(k);
                }
            }

            _store.MarkSeen(uid, keys, "seed");
            _store.SetSeenSeeded(uid);
            _cache.TryRemove(userId, out _);
            _log.LogInformation("[cantv-comments] seen: seeded a user with {Count} movies", keys.Count);
        }
    }

    private void OnSaved(object? sender, UserDataSaveEventArgs e)
    {
        try
        {
            if (e.Item is Episode ep && e.UserData is not null && ep.SeriesId != Guid.Empty)
            {
                if (e.UserData.Played && PosOf(ep) is { } p && ep.Series is { } series && _index.GetKey(series)?.ToString() is { } skey)
                {
                    _store.SetShowSeen(e.UserId.ToString("N"), skey, p.S, p.E, DateTime.UtcNow, "finished");
                    _shows.TryRemove(e.UserId, out _);
                }
                else if (!e.UserData.Played && e.SaveReason == UserDataSaveReason.TogglePlayed)
                {
                    RecheckShowSoon(e.UserId, ep.SeriesId);   // the person marked it unwatched themselves
                }

                return;
            }

            if (e.Item is not Movie || e.UserData is null || KeyOf(e.Item) is not { } key)
            {
                return;
            }

            var uid = e.UserId.ToString("N");
            if (e.UserData.Played)
            {
                if (SeenFor(e.UserId) is { } s && s.Contains(key))
                {
                    return;
                }

                _store.MarkSeen(uid, [key], "finished");
                _cache.TryRemove(e.UserId, out _);
            }
            else if (e.SaveReason == UserDataSaveReason.TogglePlayed)
            {
                _store.Unsee(uid, key);   // the person marked it unwatched themselves
                _cache.TryRemove(e.UserId, out _);
            }
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "[cantv-comments] seen: saving failed");
        }
    }
}
