using System.Globalization;
using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.CantvComments.Keys;

public enum KeyKind
{
    Movie,
    Series,
    Season,
    Episode,
}

/// <summary>
/// Provider-id based identity key (shared cantv contract). Formats:
///   movie:tmdb:603
///   series:tmdb:1396
///   series:tmdb:1396:s02           (season)
///   series:tmdb:1396:s02:e05       (episode)
/// Provider is tmdb, else tvdb, imdb, anilist, else jf (Jellyfin item id, flagged as fallback).
/// Seasons/episodes are zero-padded to at least 2 digits.
/// </summary>
public sealed partial record CantvKey(KeyKind Kind, string Provider, string ProviderId, int? Season, int? Episode)
{
    public static readonly string[] ProviderOrder = ["tmdb", "tvdb", "imdb", "anilist", "jf"];

    [GeneratedRegex(@"^(movie|series):(tmdb|tvdb|imdb|anilist|jf):([A-Za-z0-9_.-]{1,64})(?::s(\d{1,4})(?::e(\d{1,5}))?)?$")]
    private static partial Regex KeyRegex();

    public bool IsFallback => Provider != "tmdb";

    /// <summary>Key of the thread this key belongs to (series for season/episode, itself otherwise).</summary>
    public CantvKey ThreadKey => Kind is KeyKind.Season or KeyKind.Episode
        ? new CantvKey(KeyKind.Series, Provider, ProviderId, null, null)
        : this;

    public CantvKey? SeasonKey => Kind == KeyKind.Episode
        ? new CantvKey(KeyKind.Season, Provider, ProviderId, Season, null)
        : null;

    public static CantvKey ForMovie(string provider, string id) => new(KeyKind.Movie, provider, id, null, null);

    public static CantvKey ForSeries(string provider, string id) => new(KeyKind.Series, provider, id, null, null);

    public CantvKey WithSeason(int season) => new(KeyKind.Season, Provider, ProviderId, season, null);

    public CantvKey WithEpisode(int season, int episode) => new(KeyKind.Episode, Provider, ProviderId, season, episode);

    public static bool TryParse(string? value, out CantvKey key)
    {
        key = null!;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var m = KeyRegex().Match(value.Trim());
        if (!m.Success)
        {
            return false;
        }

        var isMovie = m.Groups[1].Value == "movie";
        int? season = m.Groups[4].Success ? int.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture) : null;
        int? episode = m.Groups[5].Success ? int.Parse(m.Groups[5].Value, CultureInfo.InvariantCulture) : null;
        if (isMovie && season is not null)
        {
            return false;
        }

        var kind = isMovie ? KeyKind.Movie
            : episode is not null ? KeyKind.Episode
            : season is not null ? KeyKind.Season
            : KeyKind.Series;
        key = new CantvKey(kind, m.Groups[2].Value, m.Groups[3].Value, season, episode);
        return true;
    }

    public override string ToString()
    {
        var head = (Kind == KeyKind.Movie ? "movie" : "series") + ":" + Provider + ":" + ProviderId;
        return Kind switch
        {
            KeyKind.Season => head + ":s" + Season!.Value.ToString("00", CultureInfo.InvariantCulture),
            KeyKind.Episode => head + ":s" + Season!.Value.ToString("00", CultureInfo.InvariantCulture)
                                    + ":e" + Episode!.Value.ToString("00", CultureInfo.InvariantCulture),
            _ => head,
        };
    }
}
