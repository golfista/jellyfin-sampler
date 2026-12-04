using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using Jellyfin.Plugin.CantvComments.Data;
using Jellyfin.Plugin.CantvComments.Keys;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.CantvComments.Services;

public sealed class ExternalRatingsDto
{
    public object? Imdb { get; set; }

    public object? RottenTomatoes { get; set; }

    public int? Metacritic { get; set; }

    public string? ImdbId { get; set; }

    /// <summary>jellyfin-cache (Jellyfin's own OMDb cache) | omdb (fetched with the owner's key) | none</summary>
    public string Source { get; set; } = "none";

    public string? FetchedAt { get; set; }
}

/// <summary>
/// IMDb / Rotten Tomatoes / Metacritic for a key, read server-side. First choice is Jellyfin's own OMDb cache
/// ({CachePath}/omdb/{imdbId}.json, written by its OMDb metadata provider), so normally nothing leaves the server.
/// Only if that file is missing AND the owner configured OmdbKeyFile is OMDb called, and the answer is kept 7 days.
/// Browsers never talk to OMDb.
/// </summary>
public sealed class ExternalRatingsService
{
    private static readonly TimeSpan OwnCacheTtl = TimeSpan.FromDays(7);
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };

    private readonly KeyIndex _index;
    private readonly Store _store;
    private readonly IApplicationPaths _paths;
    private readonly ILogger<ExternalRatingsService> _logger;
    private readonly ConcurrentDictionary<string, (DateTime At, ExternalRatingsDto Dto)> _memo = new();

    public ExternalRatingsService(KeyIndex index, Store store, IApplicationPaths paths, ILogger<ExternalRatingsService> logger)
    {
        _index = index;
        _store = store;
        _paths = paths;
        _logger = logger;
    }

    private string? ImdbIdFor(CantvKey key)
    {
        if (key.Provider == "imdb" && key.Kind is KeyKind.Movie or KeyKind.Series)
        {
            return key.ProviderId;
        }

        BaseItem? item = key.Kind switch
        {
            KeyKind.Movie or KeyKind.Series => _index.ResolveThread(key).FirstOrDefault(),
            KeyKind.Episode => _index.EpisodesOf(key.ThreadKey).Where(e => e.Key == key.ToString()).Select(e => _index.GetItem(e.Id)).FirstOrDefault(),
            _ => null,
        };
        var id = item?.GetProviderId(MetadataProvider.Imdb);
        return id is not null && System.Text.RegularExpressions.Regex.IsMatch(id, "^tt[0-9]{5,10}$") ? id : null;
    }

    public async Task<ExternalRatingsDto> GetAsync(CantvKey key, CancellationToken ct)
    {
        var imdbId = ImdbIdFor(key);
        if (imdbId is null)
        {
            return new ExternalRatingsDto();
        }

        if (_memo.TryGetValue(imdbId, out var m) && DateTime.UtcNow - m.At < TimeSpan.FromHours(1))
        {
            return m.Dto;
        }

        ExternalRatingsDto dto;
        var cacheFile = Path.Combine(_paths.CachePath, "omdb", imdbId + ".json");
        if (File.Exists(cacheFile))
        {
            dto = Parse(await File.ReadAllTextAsync(cacheFile, ct).ConfigureAwait(false), "jellyfin-cache",
                File.GetLastWriteTimeUtc(cacheFile).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture));
        }
        else
        {
            dto = await FromOwnKeyAsync(imdbId, ct).ConfigureAwait(false) ?? new ExternalRatingsDto();
        }

        dto.ImdbId = imdbId;
        _memo[imdbId] = (DateTime.UtcNow, dto);
        return dto;
    }

    private async Task<ExternalRatingsDto?> FromOwnKeyAsync(string imdbId, CancellationToken ct)
    {
        var cached = _store.GetExternal(imdbId);
        if (cached is not null && DateTime.TryParse(cached.Value.FetchedAt, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var at)
            && DateTime.UtcNow - at < OwnCacheTtl)
        {
            return Parse(cached.Value.Json, "omdb", cached.Value.FetchedAt);
        }

        var keyFile = Plugin.Instance?.Configuration.OmdbKeyFile;
        if (string.IsNullOrWhiteSpace(keyFile) || !File.Exists(keyFile))
        {
            return cached is null ? null : Parse(cached.Value.Json, "omdb", cached.Value.FetchedAt);
        }

        try
        {
            var apiKey = (await File.ReadAllTextAsync(keyFile, ct).ConfigureAwait(false)).Trim();
            var url = "https://www.omdbapi.com/?i=" + Uri.EscapeDataString(imdbId) + "&tomatoes=true&apikey=" + Uri.EscapeDataString(apiKey);
            var json = await Http.GetStringAsync(url, ct).ConfigureAwait(false);
            using (var doc = JsonDocument.Parse(json))
            {
                if (doc.RootElement.TryGetProperty("Response", out var resp) && resp.GetString() == "False")
                {
                    return cached is null ? null : Parse(cached.Value.Json, "omdb", cached.Value.FetchedAt);
                }
            }

            _store.SaveExternal(imdbId, json);
            return Parse(json, "omdb", Store.Now());
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or IOException)
        {
            _logger.LogWarning("[cantv-comments] OMDb lookup for {Id} failed: {Msg}", imdbId, e.Message);
            return cached is null ? null : Parse(cached.Value.Json, "omdb", cached.Value.FetchedAt);
        }
    }

    private static ExternalRatingsDto Parse(string json, string source, string fetchedAt)
    {
        var dto = new ExternalRatingsDto { Source = source, FetchedAt = fetchedAt };
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            string? S(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

            if (double.TryParse(S("imdbRating"), NumberStyles.Float, CultureInfo.InvariantCulture, out var imdb))
            {
                int? votes = int.TryParse((S("imdbVotes") ?? string.Empty).Replace(",", string.Empty, StringComparison.Ordinal), NumberStyles.Integer, CultureInfo.InvariantCulture, out var vv) ? vv : null;
                dto.Imdb = new { rating = imdb, votes };
            }

            if (int.TryParse(S("Metascore"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var meta))
            {
                dto.Metacritic = meta;
            }

            if (root.TryGetProperty("Ratings", out var ratings) && ratings.ValueKind == JsonValueKind.Array)
            {
                foreach (var r in ratings.EnumerateArray())
                {
                    var src = r.TryGetProperty("Source", out var s) ? s.GetString() : null;
                    var val = r.TryGetProperty("Value", out var v) ? v.GetString() : null;
                    if (src == "Rotten Tomatoes" && val is not null && int.TryParse(val.TrimEnd('%'), NumberStyles.Integer, CultureInfo.InvariantCulture, out var rt))
                    {
                        dto.RottenTomatoes = new { critic = rt };
                    }
                    else if (src == "Metacritic" && dto.Metacritic is null && val is not null
                             && int.TryParse(val.Split('/')[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var mc))
                    {
                        dto.Metacritic = mc;
                    }
                }
            }
        }
        catch (JsonException)
        {
            // keep the empty result
        }

        return dto;
    }
}
