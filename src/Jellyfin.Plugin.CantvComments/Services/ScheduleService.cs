using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using Jellyfin.Data.Enums;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;

namespace Jellyfin.Plugin.CantvComments.Services;

/// <summary>
/// When a show's next episode lands on the server (owner, Nov 23–24 2026): "New season, new episodes drop on Saturday ~3pm",
/// "New episodes coming Sunday ~8am" (first season), "Season Finale drops on …".
/// <list type="bullet">
/// <item>TMDB's <c>next_episode_to_air</c> (by TMDB id only, server-side, cached 6 h) gives the next air date, its
/// season/episode and whether it's a finale. Jellyfin keeps no air days or future episodes for our shows.</item>
/// <item>The time comes from our own library: the median delay between an episode's air date and when it arrived here
/// over the last few episodes. <see cref="Schedule.Next"/> is that expected arrival in UTC; clients show its weekday and
/// hour in the viewer's own timezone. No local history = no time (Next is then the air date at 00:00 UTC, TimeKnown false).</item>
/// <item>Without a TMDB key/answer it falls back to the episodes alone: the last 3–4 airings 7 or 14 days apart.</item>
/// </list>
/// Ended shows, binge drops, irregular gaps and shows on a break get no schedule.
/// </summary>
public sealed class ScheduleService
{
    private static readonly TimeSpan Ttl = TimeSpan.FromHours(3);
    private static readonly TimeSpan TmdbTtl = TimeSpan.FromHours(6);
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(3) };

    private readonly ILibraryManager _library;
    private readonly ConcurrentDictionary<Guid, (DateTime At, Schedule? S)> _cache = new();
    private readonly ConcurrentDictionary<string, (DateTime At, bool Answered, TmdbNext? N)> _tmdb = new(StringComparer.Ordinal);

    public ScheduleService(ILibraryManager library) => _library = library;

    /// <summary>
    /// Every = 7 / 14 when the show keeps a steady rhythm (else null). Next = expected arrival here (UTC). Season/Episode =
    /// the next episode. Finale = "season" | "series" | null.
    /// </summary>
    /// <summary>
    /// AirDate = the next episode's air date (00:00 UTC of that date). Release = the show's own release time, as hours after
    /// that midnight: the EARLIEST an episode of it has landed here recently (null = never seen one). The shown time is
    /// AirDate + Release + the admins' global delay (Settings → Home promotions), added when the DTO is built.
    /// </summary>
    public sealed record Schedule(int? Every, DateTime AirDate, double? Release, DateTime? Last, int? Season, int? Episode, string? Finale);

    private sealed record TmdbNext(DateTime AirDate, int Season, int Episode, string? Type, string? Status, bool InProduction);

    public static object? Dto(Schedule? s) => s is null ? null : new
    {
        every = s.Every,
        next = NextOf(s).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
        timeKnown = s.Release is not null,
        last = s.Last?.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
        season = s.Season,
        episode = s.Episode,
        firstSeason = s.Season == 1,
        finale = s.Finale,
    };

    /// <summary>When the next episode should be watchable here: air date + the show's release time + the global delay.</summary>
    public static DateTime NextOf(Schedule s)
    {
        var delay = Math.Clamp(Plugin.Instance?.Configuration.ScheduleDelayHours ?? 0, 0, 48);
        return DateTime.SpecifyKind(s.AirDate.AddHours((s.Release ?? 0) + (s.Release is null ? 0 : delay)), DateTimeKind.Utc);
    }

    public Schedule? Of(BaseItem? title)
    {
        if (title is not Series series)
        {
            return null;
        }

        if (_cache.TryGetValue(series.Id, out var c) && DateTime.UtcNow - c.At < Ttl)
        {
            return c.S;
        }

        Schedule? s = null;
        try
        {
            s = Compute(series);
        }
        catch (Exception)
        {
            // A schedule is a nicety: never fail a card over it.
        }

        _cache[series.Id] = (DateTime.UtcNow, s);
        return s;
    }

    /// <summary>The cached schedule only, never waiting on TMDB; a miss starts the build in the background for the next call (tab banners).</summary>
    public Schedule? Peek(BaseItem? title)
    {
        if (title is not Series series)
        {
            return null;
        }

        if (_cache.TryGetValue(series.Id, out var c) && DateTime.UtcNow - c.At < Ttl)
        {
            return c.S;
        }

        _ = Task.Run(() => Of(series));
        return null;
    }

    private Schedule? Compute(Series series)
    {
        var now = DateTime.UtcNow;
        var eps = _library.GetItemList(new InternalItemsQuery
        {
            AncestorIds = [series.Id],
            IncludeItemTypes = [BaseItemKind.Episode],
            IsVirtualItem = false,
            Recursive = true,
            MinPremiereDate = now.AddDays(-80),
        }).OfType<Episode>()
            .Where(e => e.PremiereDate is not null && (e.ParentIndexNumber ?? 0) > 0)
            .GroupBy(e => (e.ParentIndexNumber, e.IndexNumber))
            .Select(g => g.OrderBy(e => e.DateCreated).First())
            .OrderBy(e => e.PremiereDate)
            .ToList();

        // Double episodes on one day count as one airing.
        var airings = eps.GroupBy(e => e.PremiereDate!.Value.Date).Select(g => (Aired: g.Key, Arrived: g.Min(e => e.DateCreated))).ToList();
        var recent = airings.TakeLast(4).ToList();

        // Rhythm from our own episodes (null when irregular or too few).
        int? every = null;
        if (recent.Count >= 3)
        {
            var gaps = recent.Skip(1).Select((a, i) => (a.Aired - recent[i].Aired).TotalDays).ToList();
            every = gaps.All(g => g is >= 6 and <= 8) ? 7 : gaps.All(g => g is >= 13 and <= 15) ? 14 : null;
        }

        // The show's release time: the earliest an episode landed here after its air date (second earliest of 4, so one
        // odd early file doesn't move it), on the hour. A backlog grabbed days later doesn't count.
        var offsets = recent.Select(a => (a.Arrived - a.Aired).TotalHours).Where(h => h is >= -24 and <= 14 * 24).OrderBy(h => h).ToList();
        double? offset = offsets.Count == 0 ? null : Math.Floor(offsets[offsets.Count >= 4 ? 1 : 0]);
        DateTime? lastArrived = airings.Count == 0 ? null : DateTime.SpecifyKind(airings.Max(a => a.Arrived), DateTimeKind.Utc);

        var (answered, t) = TmdbOf(series);
        if (answered && t is null)
        {
            // TMDB has no next episode (between seasons, or ended): no promise.
            return null;
        }

        if (t is not null)
        {
            // TMDB knows the next episode: trust its date; our arrival delay gives the time of day.
            if (t.AirDate < now.Date.AddDays(-3) || t.AirDate > now.Date.AddDays(45))
            {
                return null;
            }

            string? finale = t.Type == "finale"
                ? (t.Status is "Ended" or "Canceled" || !t.InProduction ? "series" : "season")
                : null;
            return new Schedule(every, DateTime.SpecifyKind(t.AirDate, DateTimeKind.Utc), offset, lastArrived, t.Season, t.Episode, finale);
        }

        // No TMDB answer: the episodes alone, only for a steady rhythm.
        if (series.Status == SeriesStatus.Ended || every is null || offset is null)
        {
            return null;
        }

        var lastAired = recent[^1].Aired;
        if ((now - lastAired).TotalDays > (every.Value * 2) + 3)
        {
            return null;
        }

        var guess = lastAired.AddDays(every.Value);
        while (guess.AddHours(offset.Value) < now.AddHours(-36))
        {
            guess = guess.AddDays(every.Value);
        }

        var lastEp = eps[^1];
        return new Schedule(every, DateTime.SpecifyKind(guess, DateTimeKind.Utc), offset, lastArrived, lastEp.ParentIndexNumber, lastEp.IndexNumber + 1, null);
    }

    /// <summary>TMDB's next episode for a show (by TMDB id only; nothing about any user is sent). Null if none or no key.</summary>
    private (bool Answered, TmdbNext? Next) TmdbOf(Series series)
    {
        var id = series.GetProviderId(MetadataProvider.Tmdb);
        var keyFile = Plugin.Instance?.Configuration.TmdbKeyFile;
        if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(keyFile) || !File.Exists(keyFile))
        {
            return (false, null);
        }

        if (_tmdb.TryGetValue(id, out var c) && DateTime.UtcNow - c.At < TmdbTtl)
        {
            return (c.Answered, c.N);
        }

        TmdbNext? n = null;
        try
        {
            var key = File.ReadAllText(keyFile).Trim();
            var json = Http.GetStringAsync($"https://api.themoviedb.org/3/tv/{Uri.EscapeDataString(id)}?api_key={Uri.EscapeDataString(key)}").GetAwaiter().GetResult();
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.TryGetProperty("next_episode_to_air", out var ne) && ne.ValueKind == JsonValueKind.Object
                && ne.TryGetProperty("air_date", out var ad) && DateTime.TryParseExact(ad.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var air))
            {
                n = new TmdbNext(
                    air,
                    ne.TryGetProperty("season_number", out var sn) && sn.ValueKind == JsonValueKind.Number ? sn.GetInt32() : 0,
                    ne.TryGetProperty("episode_number", out var en) && en.ValueKind == JsonValueKind.Number ? en.GetInt32() : 0,
                    ne.TryGetProperty("episode_type", out var et) ? et.GetString() : null,
                    root.TryGetProperty("status", out var st) ? st.GetString() : null,
                    !root.TryGetProperty("in_production", out var ip) || ip.ValueKind != JsonValueKind.False);
            }
        }
        catch (Exception)
        {
            // Network or TMDB trouble: try again after the TTL; the episodes-only rhythm is used meanwhile.
            _tmdb[id] = (DateTime.UtcNow - TmdbTtl + TimeSpan.FromMinutes(20), false, null);
            return (false, null);
        }

        _tmdb[id] = (DateTime.UtcNow, true, n);
        return (true, n);
    }
}
