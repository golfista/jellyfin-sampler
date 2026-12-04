using System.Text.Json;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Entities;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.CantvComments.Services;

/// <summary>
/// The viewers' own Seerr requests that arrived (owner, Dec 1 2026): the Home banner's first slides ("Your request") and the
/// per-viewer "requested" badge. cantv.us OK'd it on three hard limits, which the policy wording relies on (tell cantv.us
/// before changing any):
/// 1. each viewer only ever sees their own requests (matched by their Jellyfin user id): never on profiles, never to admins
///    through Sampler, never in Top 10s, recommendations or co-watching;
/// 2. memory only, read-only: nothing written to disk or the plugin DB, no record of shown/dismissed slides;
/// 3. the Seerr API key stays on the server (a key file, never sent to a browser or app, never logged).
/// 0.5.28 (owner: "loads fast in each reload or each boot up"): the arrived requests of every account are preloaded at startup
/// and refreshed every 3 minutes, and again shortly after new items land, so a viewer's first Home after a reboot already has
/// them. Still memory only; only the last 3 days' arrivals are kept.
/// </summary>
public sealed class SeerrService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(5) };
    private static readonly TimeSpan UserMapTtl = TimeSpan.FromHours(1);

    /// <summary>A request shows until the viewer has watched it, or this long after it arrived.</summary>
    public static readonly TimeSpan ShowFor = TimeSpan.FromDays(3);

    private readonly ILibraryManager _library;
    private readonly IUserDataManager _userData;
    private readonly ILogger<SeerrService> _log;
    private readonly SemaphoreSlim _refreshing = new(1, 1);
    private volatile Dictionary<Guid, List<Arrived>> _byUser = new();
    private (DateTime At, Dictionary<int, Guid> BySeerrId)? _users;

    public SeerrService(ILibraryManager library, IUserDataManager userData, ILogger<SeerrService> log)
    {
        _library = library;
        _userData = userData;
        _log = log;
    }

    /// <summary>One arrived request: the Jellyfin title, when it arrived here, and the requested seasons (series; empty = all).</summary>
    public sealed record Arrived(Guid ItemId, DateTime At, int[] Seasons);

    private static bool On => Plugin.Instance?.Configuration.RequestedSlides == true;

    /// <summary>Up to <paramref name="max"/> of this viewer's arrived requests, newest arrival first, still unwatched and under 3 days old. Memory only, never waits.</summary>
    public List<BaseItem> ArrivedFor(User user, int max = 3)
    {
        var res = new List<BaseItem>();
        if (!On || !_byUser.TryGetValue(user.Id, out var list))
        {
            return res;
        }

        foreach (var a in list.Where(Fresh).OrderByDescending(a => a.At))
        {
            if (_library.GetItemById(a.ItemId) is not { } item || !item.IsVisible(user) || Watched(user, item, a.Seasons) || res.Any(r => r.Id == item.Id))
            {
                continue;
            }

            res.Add(item);
            if (res.Count >= max)
            {
                break;
            }
        }

        return res;
    }

    /// <summary>When this viewer's request for <paramref name="title"/> arrived, if it's still "Request available" for them (badge).</summary>
    public DateTime? RequestedAt(User user, BaseItem title)
    {
        if (!On || !_byUser.TryGetValue(user.Id, out var list))
        {
            return null;
        }

        var a = list.Where(x => x.ItemId == title.Id && Fresh(x)).MaxBy(x => x.At);
        return a is not null && !Watched(user, title, a.Seasons) ? a.At : null;
    }

    private static bool Fresh(Arrived a) => DateTime.UtcNow - a.At < ShowFor;

    /// <summary>A movie played to the end; a series once an episode of the requested seasons (all, if none named) is played.</summary>
    private bool Watched(User user, BaseItem item, int[] seasons)
    {
        if (item is Movie)
        {
            return _userData.GetUserData(user, item)?.Played == true;
        }

        return _library.GetItemList(new InternalItemsQuery(user)
        {
            AncestorIds = [item.Id],
            IncludeItemTypes = [BaseItemKind.Episode],
            IsPlayed = true,
            Recursive = true,
            Limit = 500,
        }).OfType<Episode>().Any(e => seasons.Length == 0 || seasons.Contains(e.ParentIndexNumber ?? -1));
    }

    /// <summary>
    /// Reloads every account's arrived requests: the 200 most recently modified requests (a request is modified when it
    /// becomes available, and the server sees about ten a day), kept when the title arrived here in the last 3 days.
    /// </summary>
    public async Task Refresh(CancellationToken ct)
    {
        if (!On)
        {
            _byUser = new();
            return;
        }

        if (!await _refreshing.WaitAsync(0, ct).ConfigureAwait(false))
        {
            return;
        }

        try
        {
            var cfg = Plugin.Instance!.Configuration;
            var keyFile = cfg.SeerrKeyFile;
            var baseUrl = (cfg.SeerrUrl ?? string.Empty).TrimEnd('/');
            if (string.IsNullOrEmpty(baseUrl) || string.IsNullOrEmpty(keyFile) || !File.Exists(keyFile))
            {
                return;
            }

            var key = (await File.ReadAllTextAsync(keyFile, ct).ConfigureAwait(false)).Trim();
            var users = await UsersOf(baseUrl, key, ct).ConfigureAwait(false);
            var cutoff = DateTime.UtcNow - ShowFor;
            var next = new Dictionary<Guid, List<Arrived>>();
            for (var skip = 0; skip < 200; skip += 100)
            {
                using var doc = await Get($"{baseUrl}/api/v1/request?take=100&skip={skip}&sort=modified&filter=all", key, ct).ConfigureAwait(false);
                var results = doc.RootElement.GetProperty("results");
                foreach (var r in results.EnumerateArray())
                {
                    if (!r.TryGetProperty("requestedBy", out var by) || by.ValueKind != JsonValueKind.Object || !by.TryGetProperty("id", out var bid)
                        || !users.TryGetValue(bid.GetInt32(), out var userId))
                    {
                        continue;
                    }

                    if (!r.TryGetProperty("media", out var m) || m.ValueKind != JsonValueKind.Object
                        || !m.TryGetProperty("jellyfinMediaId", out var jf) || jf.ValueKind != JsonValueKind.String || !Guid.TryParse(jf.GetString(), out var itemId))
                    {
                        continue;   // not on the server (yet)
                    }

                    var seasons = r.TryGetProperty("seasons", out var ss) && ss.ValueKind == JsonValueKind.Array
                        ? ss.EnumerateArray().Where(s => s.TryGetProperty("seasonNumber", out var n) && n.ValueKind == JsonValueKind.Number).Select(s => s.GetProperty("seasonNumber").GetInt32()).ToArray()
                        : [];
                    if (ArrivedAt(itemId, seasons) is { } at && at >= cutoff)
                    {
                        if (!next.TryGetValue(userId, out var list))
                        {
                            next[userId] = list = [];
                        }

                        list.Add(new Arrived(itemId, at, seasons));
                    }
                }

                if (results.GetArrayLength() < 100)
                {
                    break;
                }
            }

            _byUser = next;
            _log.LogDebug("[cantv-comments] seerr: {Titles} arrived requests for {Users} accounts", next.Sum(kv => kv.Value.Count), next.Count);   // counts only
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception e)
        {
            _log.LogDebug("[cantv-comments] seerr: refresh failed ({Type})", e.GetType().Name);   // never the URL or key
        }
        finally
        {
            _refreshing.Release();
        }
    }

    private static async Task<JsonDocument> Get(string url, string key, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Add("X-Api-Key", key);
        using var resp = await Http.SendAsync(req, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        await using var body = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        return await JsonDocument.ParseAsync(body, cancellationToken: ct).ConfigureAwait(false);
    }

    /// <summary>When it arrived here: a movie's DateCreated; a series' newest episode of the requested seasons (all if none named).</summary>
    private DateTime? ArrivedAt(Guid itemId, int[] seasons)
    {
        var item = _library.GetItemById(itemId);
        if (item is Movie)
        {
            return item.DateCreated;
        }

        if (item is not Series)
        {
            return null;
        }

        return _library.GetItemList(new InternalItemsQuery
        {
            AncestorIds = [item.Id],
            IncludeItemTypes = [BaseItemKind.Episode],
            IsVirtualItem = false,
            Recursive = true,
            Limit = 3000,
        }).OfType<Episode>().Where(e => seasons.Length == 0 || seasons.Contains(e.ParentIndexNumber ?? -1))
            .Select(e => (DateTime?)e.DateCreated).DefaultIfEmpty(null).Max();
    }

    /// <summary>Seerr user id → Jellyfin user id (Seerr stores the N-format Jellyfin id). Cached 1 h.</summary>
    private async Task<Dictionary<int, Guid>> UsersOf(string baseUrl, string key, CancellationToken ct)
    {
        if (_users is { } u && DateTime.UtcNow - u.At < UserMapTtl)
        {
            return u.BySeerrId;
        }

        using var doc = await Get($"{baseUrl}/api/v1/user?take=500&skip=0", key, ct).ConfigureAwait(false);
        var map = new Dictionary<int, Guid>();
        foreach (var x in doc.RootElement.GetProperty("results").EnumerateArray())
        {
            if (x.TryGetProperty("jellyfinUserId", out var j) && j.ValueKind == JsonValueKind.String && Guid.TryParse(j.GetString(), out var g) && x.TryGetProperty("id", out var i))
            {
                map[i.GetInt32()] = g;
            }
        }

        _users = (DateTime.UtcNow, map);
        return map;
    }
}

/// <summary>Keeps <see cref="SeerrService"/>'s requests loaded: at startup, every 3 minutes, and ~2 minutes after new items land
/// (Seerr marks a request available after its own library sync).</summary>
public sealed class SeerrPreload : IHostedService, IDisposable
{
    private static readonly TimeSpan Every = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan AfterAdd = TimeSpan.FromMinutes(2);

    private readonly SeerrService _seerr;
    private readonly ILibraryManager _library;
    private readonly CancellationTokenSource _stop = new();
    private DateTime _kickAt = DateTime.MaxValue;
    private Task? _loop;

    public SeerrPreload(SeerrService seerr, ILibraryManager library)
    {
        _seerr = seerr;
        _library = library;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _library.ItemAdded += OnItemAdded;
        _loop = Task.Run(() => Loop(_stop.Token), CancellationToken.None);
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _library.ItemAdded -= OnItemAdded;
        await _stop.CancelAsync().ConfigureAwait(false);
        if (_loop is not null)
        {
            try
            {
                await _loop.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // stopping
            }
        }
    }

    public void Dispose() => _stop.Dispose();

    private void OnItemAdded(object? sender, ItemChangeEventArgs e)
    {
        if (e.Item is Movie or Series or Episode && _kickAt == DateTime.MaxValue)
        {
            _kickAt = DateTime.UtcNow + AfterAdd;
        }
    }

    private async Task Loop(CancellationToken ct)
    {
        await Task.Delay(TimeSpan.FromSeconds(20), ct).ConfigureAwait(false);   // let the library finish loading
        var next = DateTime.MinValue;
        while (!ct.IsCancellationRequested)
        {
            var now = DateTime.UtcNow;
            if (now >= next || now >= _kickAt)
            {
                _kickAt = DateTime.MaxValue;
                await _seerr.Refresh(ct).ConfigureAwait(false);
                next = DateTime.UtcNow + Every;
            }

            await Task.Delay(TimeSpan.FromSeconds(15), ct).ConfigureAwait(false);
        }
    }
}
