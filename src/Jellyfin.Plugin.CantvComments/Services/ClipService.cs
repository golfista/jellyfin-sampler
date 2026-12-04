using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Entities;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.CantvComments.Services;

/// <summary>One preview clip (a Jellyfin extra of a movie or series), described by its tags or, until those exist, its file name.</summary>
public sealed class ClipInfo
{
    public required Guid Id { get; init; }

    public required string Name { get; init; }

    /// <summary>hook | trailer | teaser | clip | recap | music | extra (only the first four are ever previews).</summary>
    public required string Kind { get; init; }

    /// <summary>16x9 | 9x16.</summary>
    public required string Aspect { get; init; }

    public string? Moment { get; init; }

    public string? Variant { get; init; }

    public int? Season { get; init; }

    /// <summary>Where Season came from (0.5.33): "tag" (season: tag), "folder" (a Season NN/ extras folder), "name" (guessed from the name); null = no season.</summary>
    public string? SeasonFrom { get; init; }

    /// <summary>The episode the clip was cut from or previews (0.5.33): episode: tag, else SxxEyy / "Episode N" in the name. Null = unknown or whole season.</summary>
    public int? Episode { get; init; }

    /// <summary>0 = safe for anyone, 1 = needs the title started, 2 = needs it (or that season) finished.</summary>
    public int Spoiler { get; init; }

    /// <summary>Genre (normalized) -> 0..100, from angle:&lt;genre&gt;=&lt;n&gt; tags.</summary>
    public required Dictionary<string, int> Angles { get; init; }

    public long RunTimeTicks { get; init; }

    public int Width { get; init; }

    public int Height { get; init; }

    /// <summary>trailers | clips | extras | … (the folder the file sits in).</summary>
    public required string Folder { get; init; }

    /// <summary>Audio languages (ISO 639-2) of the original file.</summary>
    public required string[] Languages { get; init; }

    /// <summary>True when the kind/aspect/spoiler came from Jellyfin tags, not guessed from the name.</summary>
    public bool Tagged { get; init; }

    // ---- for hand-dropped clips (0.5.16)

    /// <summary>Jellyfin's extra type (trailers/ = Trailer, clips/ = Clip, extras/ = Unknown).</summary>
    public ExtraType? ExtraType { get; init; }

    /// <summary>When Jellyfin first listed the file (UTC).</summary>
    public DateTime Created { get; init; }

    public string Path { get; init; } = string.Empty;

    /// <summary>The first video stream's codec (h264, av1, vp9, hevc, …) and stream index; null = no video.</summary>
    public string? VideoCodec { get; init; }

    public int VideoIndex { get; init; } = -1;

    /// <summary>Indexes of the audio streams a browser can play (AAC LC/HE, Opus, FLAC, MP3).</summary>
    public int[] AudioOk { get; init; } = [];

    /// <summary>Audio streams a browser can't play (AC-3, E-AC-3, DTS, TrueHD, PCM, xHE-AAC), as "codec" names.</summary>
    public string[] AudioBad { get; init; } = [];
}

/// <summary>
/// Picks the preview clip a person sees for a title (hover cards, hero, details), Netflix-style: one pick per title per person,
/// spoiler-gated by their own progress, leaning toward their taste, rotating day to day.
/// Previews are NEVER transcoded: only clips with a pre-made web copy (HLS in .cantv-trailers/&lt;key&gt;/clips/&lt;extraId&gt;/) can play;
/// without one the pick still comes back (so pages can show its name) with hls = null.
/// </summary>
public sealed partial class ClipService
{
    /// <summary>Where Jellyfin sees the trailer store by default (bind mount into its web folder).</summary>
    public const string DefaultTrailerDir = "/jellyfin/jellyfin-web/trailers";

    /// <summary>The preview store (admin setting "Preview store folder", 0.5.16).</summary>
    public static string TrailerDir => Plugin.Instance?.Configuration.PreviewStoreDir is { Length: > 1 } d ? d.TrimEnd('/') : DefaultTrailerDir;

    /// <summary>The URL the store is served at: Jellyfin's /web/trailers for the default folder, else the plugin's own route.</summary>
    public static string TrailerUrl => TrailerDir == DefaultTrailerDir ? "/web/trailers" : "/cantv/clips/store";

    private static readonly TimeSpan ClipTtl = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan TasteTtl = TimeSpan.FromMinutes(30);
    // Long, because watching anything (UserDataSaved) drops that person's cached progress straight away.
    private static readonly TimeSpan ProgressTtl = TimeSpan.FromMinutes(30);

    private readonly ILibraryManager _library;
    private readonly IUserDataManager _userData;
    private readonly TasteService _taste;
    private readonly ILogger<ClipService> _log;

    private readonly ConcurrentDictionary<Guid, (DateTime At, List<ClipInfo> Clips)> _clips = new();
    private readonly ConcurrentDictionary<Guid, (DateTime At, Dictionary<string, double> Affinity)> _affinity = new();
    private readonly ConcurrentDictionary<(Guid User, Guid Title), (DateTime At, Progress P)> _progress = new();
    private (DateTime Mtime, Dictionary<string, string[]> Map) _moods = (DateTime.MinValue, new());

    public ClipService(ILibraryManager library, IUserDataManager userData, TasteService taste, ILogger<ClipService> log)
    {
        _library = library;
        _userData = userData;
        _taste = taste;
        _log = log;
        _userData.UserDataSaved += (_, e) =>
        {
            foreach (var k in _progress.Keys.Where(k => k.User == e.UserId).ToList())
            {
                _progress.TryRemove(k, out (DateTime At, Progress P) _);
            }
        };
    }

    /// <summary>How far a person is into a title.</summary>
    public sealed record Progress(bool Started, bool Finished, int FinishedThroughSeason, int CurrentSeason);

    // ------------------------------------------------------------------ titles and their clips

    /// <summary>The movie or series behind any id (season/episode -> its series). Null if it isn't one, or the user can't see it.</summary>
    public BaseItem? TitleOf(Guid id, User user)
    {
        var item = _library.GetItemById(id);
        item = item switch
        {
            Episode e => e.Series,
            Season s => s.Series,
            _ => item,
        };
        return item is Movie or Series && item.IsVisible(user) ? item : null;
    }

    /// <summary>"movie-&lt;tmdb&gt;" / "tv-&lt;tmdb&gt;": the title's folder in the trailer store.</summary>
    public static string? StoreKey(BaseItem title)
    {
        var tmdb = title.GetProviderId(MetadataProvider.Tmdb);
        return string.IsNullOrEmpty(tmdb) ? null : (title is Series ? "tv-" : "movie-") + tmdb;
    }

    public List<ClipInfo> ClipsOf(BaseItem title)
    {
        if (_clips.TryGetValue(title.Id, out var c) && DateTime.UtcNow - c.At < ClipTtl)
        {
            return c.Clips;
        }

        var list = new List<ClipInfo>();
        void Add(IEnumerable<BaseItem> extras, int? folderSeason)
        {
            foreach (var x in extras)
            {
                if (x is not Video)
                {
                    continue;
                }

                try
                {
                    list.Add(Describe(x, folderSeason));
                }
                catch (Exception e)
                {
                    _log.LogWarning(e, "cantv clips: can't read extra {Id}", x.Id);
                }
            }
        }

        Add(title.GetExtras(), null);
        // 0.5.33: extras in a show's "Season NN/trailers|clips/" folders belong to the Season item; they carry that season.
        if (title is Series)
        {
            try
            {
                foreach (var season in _library.GetItemList(new InternalItemsQuery
                {
                    ParentId = title.Id,
                    IncludeItemTypes = [BaseItemKind.Season],
                    IsVirtualItem = false,
                }))
                {
                    if (season.IndexNumber is int sn && sn > 0)
                    {
                        Add(season.GetExtras(), sn);
                    }
                }
            }
            catch (Exception e)
            {
                _log.LogWarning(e, "cantv clips: can't read season extras of {Id}", title.Id);
            }
        }

        list = Dedupe(list);
        _clips[title.Id] = (DateTime.UtcNow, list);
        return list;
    }

    [GeneratedRegex(@"(?:season\s*|\bs)(\d{1,2})\b", RegexOptions.IgnoreCase)]
    private static partial Regex SeasonRe();

    // 0.5.33: "2nd Season", "第2期" (anime PVs). "Part N" and "Final Season" are never mapped: they don't follow Jellyfin's seasons.
    [GeneratedRegex(@"\b(\d{1,2})(?:st|nd|rd|th)\s+season\b|第\s*(\d{1,2})\s*期", RegexOptions.IgnoreCase)]
    private static partial Regex SeasonOrdRe();

    // "S02E05" / "S2 E5", else "Episode 5" / "Ep. 5" / "第5話".
    [GeneratedRegex(@"\bs(\d{1,2})\s*e(\d{1,3})\b", RegexOptions.IgnoreCase)]
    private static partial Regex SeasonEpRe();

    [GeneratedRegex(@"\b(?:episode|ep\.?)\s*(\d{1,3})\b|第\s*(\d{1,3})\s*話", RegexOptions.IgnoreCase)]
    private static partial Regex EpisodeRe();

    [GeneratedRegex(@"welcome to netflix|date announce|reunion special|farewell show|breakout[\s_-]*talent|\(extra\)", RegexOptions.IgnoreCase)]
    private static partial Regex ExtraRe();

    private static ClipInfo Describe(BaseItem x, int? folderSeason = null)
    {
        var tags = (x.Tags ?? []).Select(t => t.Trim()).Where(t => t.Contains(':', StringComparison.Ordinal)).ToList();
        string? Tag(string k) => tags.FirstOrDefault(t => t.StartsWith(k + ":", StringComparison.OrdinalIgnoreCase))?[(k.Length + 1)..].Trim().ToLowerInvariant();

        var path = x.Path ?? string.Empty;
        var file = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
        var folder = Path.GetFileName(Path.GetDirectoryName(path) ?? string.Empty).ToLowerInvariant();
        var name = (x.Name ?? file).ToLowerInvariant();
        var hay = file + " " + name;

        var kind = Tag("kind");
        var tagged = kind is not null;
        // Untagged files only (nf cuts tags kind:extra itself): Netflix promos that aren't previews of the title.
        kind ??= ExtraRe().IsMatch(hay) ? "extra"
            : hay.Contains("hook", StringComparison.Ordinal) || hay.Contains("product preview", StringComparison.Ordinal)
              || hay.Contains("shortpreview", StringComparison.Ordinal) || hay.Contains("portrait preview", StringComparison.Ordinal) ? "hook"
            : hay.Contains("recap", StringComparison.Ordinal) ? "recap"
            : hay.Contains("music video", StringComparison.Ordinal) ? "music"
            : hay.Contains("teaser", StringComparison.Ordinal) ? "teaser"
            : hay.Contains("trailer", StringComparison.Ordinal) || x.ExtraType == ExtraType.Trailer ? "trailer"
            : "clip";

        var moment = Tag("moment") ?? (hay.Contains("cliffhanger", StringComparison.Ordinal) ? "cliffhanger"
            : hay.Contains("villain", StringComparison.Ordinal) ? "villain"
            : hay.Contains("character intro", StringComparison.Ordinal) ? "character-intro"
            : hay.Contains("genre", StringComparison.Ordinal) ? "genre-moment"
            : hay.Contains("plot", StringComparison.Ordinal) ? "plot"
            : null);

        var w = x.Width;
        var h = x.Height;
        var aspect = Tag("aspect") ?? (hay.Contains("9x16", StringComparison.Ordinal) || (h > w && w > 0) ? "9x16" : "16x9");

        static int? Num(Match m) => m.Success && m.Groups.Cast<System.Text.RegularExpressions.Group>().Skip(1).FirstOrDefault(g => g.Success) is { } g
            && int.TryParse(g.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : null;

        // Season: the season: tag, else the Season NN/ folder the extra sits in, else the name.
        var se = SeasonEpRe().Match(name);
        int? season = int.TryParse(Tag("season"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var sn) ? sn : null;
        var seasonFrom = season is null ? null : "tag";
        if (season is null && folderSeason is int fs)
        {
            (season, seasonFrom) = (fs, "folder");
        }

        if (season is null)
        {
            season = se.Success ? int.Parse(se.Groups[1].Value, CultureInfo.InvariantCulture) : Num(SeasonRe().Match(name)) ?? Num(SeasonOrdRe().Match(name));
            seasonFrom = season is null ? null : "name";
        }

        int? episode = int.TryParse(Tag("episode"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var en) ? en
            : se.Success ? int.Parse(se.Groups[2].Value, CultureInfo.InvariantCulture)
            : Num(EpisodeRe().Match(name));

        var spoiler = int.TryParse(Tag("spoiler"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var sp) ? sp
            : kind == "recap" ? 2 : moment == "cliffhanger" ? 1 : 0;

        var angles = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var t in tags.Where(t => t.StartsWith("angle:", StringComparison.OrdinalIgnoreCase)))
        {
            var kv = t[6..].Split('=', 2);
            if (kv.Length == 2 && int.TryParse(kv[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var n))
            {
                angles[Norm(kv[0])] = Math.Clamp(n, 0, 100);
            }
        }

        var streams = x.GetMediaStreams();
        var langs = streams.Where(s => s.Type == MediaStreamType.Audio && !string.IsNullOrEmpty(s.Language))
            .Select(s => s.Language!.ToLowerInvariant()).Distinct().ToArray();
        var video = streams.FirstOrDefault(s => s.Type == MediaStreamType.Video);
        var audio = streams.Where(s => s.Type == MediaStreamType.Audio).ToList();

        return new ClipInfo
        {
            Id = x.Id,
            Name = x.Name ?? file,
            Kind = kind,
            Aspect = aspect,
            Moment = moment,
            Variant = Tag("variant"),
            Season = season,
            SeasonFrom = seasonFrom,
            Episode = episode,
            Spoiler = Math.Clamp(spoiler, 0, 2),
            Angles = angles,
            RunTimeTicks = x.RunTimeTicks ?? 0,
            Width = w,
            Height = h,
            Folder = folder,
            Languages = langs,
            Tagged = tagged,
            ExtraType = x.ExtraType,
            Created = x.DateCreated,
            Path = path,
            VideoCodec = video?.Codec?.ToLowerInvariant(),
            VideoIndex = video?.Index ?? -1,
            AudioOk = audio.Where(BrowserAudio).Select(s => s.Index).ToArray(),
            AudioBad = audio.Where(s => !BrowserAudio(s)).Select(s => (s.Codec ?? "?") + (string.IsNullOrEmpty(s.Profile) ? string.Empty : " " + s.Profile)).ToArray(),
        };
    }

    /// <summary>
    /// Audio a browser plays from an MP4: AAC LC / HE-AAC / HE-AACv2, Opus, FLAC, MP3. xHE-AAC (USAC, Netflix stereo) is
    /// reported as "aac" with profile "xHE-AAC" and many browsers can't decode it (nf cuts, Nov 28 2026).
    /// </summary>
    private static bool BrowserAudio(MediaStream s)
    {
        var c = (s.Codec ?? string.Empty).ToLowerInvariant();
        return c switch
        {
            "aac" => !(s.Profile ?? string.Empty).Contains("xhe", StringComparison.OrdinalIgnoreCase)
                     && !(s.Profile ?? string.Empty).Contains("usac", StringComparison.OrdinalIgnoreCase),
            "opus" or "flac" or "mp3" => true,
            _ => false,
        };
    }

    /// <summary>
    /// Older downloads left copies of the same Netflix clip in extras/ ("Season 1 Plot Clip") next to the new ones in clips/
    /// ("Cyberpunk - Edgerunners - Season 1 Plot Clip"): same last name part and same length = same clip; the clips/ or trailers/ copy wins.
    /// </summary>
    private static List<ClipInfo> Dedupe(List<ClipInfo> list)
        => list.GroupBy(c => (Last(c.Name), c.RunTimeTicks / 10_000_000))
            .Select(g => g.OrderBy(c => c.Folder is "clips" or "trailers" ? 0 : 1).ThenByDescending(c => c.Tagged).First())
            .ToList();

    private static string Last(string name)
    {
        var parts = name.Split(" - ");
        return parts[^1].Trim().ToLowerInvariant();
    }

    /// <summary>"Action &amp; Adventure" -> "actionadventure" (genre names compared loosely).</summary>
    public static string Norm(string s) => new(s.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

    /// <summary>The playable web copy of a clip, if one was made (never transcoded on demand).</summary>
    public static string? WebHls(string? storeKey, Guid clipId)
    {
        if (storeKey is null)
        {
            return null;
        }

        var rel = storeKey + "/clips/" + clipId.ToString("N");
        foreach (var f in new[] { "master.m3u8.txt", "master.m3u8" })
        {
            var full = Path.Combine(TrailerDir, rel, f);
            if (File.Exists(full))
            {
                // Versioned by the playlist's mtime: a rebuilt copy (e.g. subtitles added) is never served from a stale browser cache.
                return TrailerUrl + "/" + rel + "/" + f + "?v=" + File.GetLastWriteTimeUtc(full).Ticks.ToString("x", CultureInfo.InvariantCulture);
            }
        }

        return null;
    }

    /// <summary>
    /// Zoom that hides black bars baked into a clip, measured once by the web-copy job (ffmpeg cropdetect) and saved as
    /// clips/&lt;extraId&gt;/meta.json {"w":1920,"h":1080,"crop":{"w":1920,"h":804}}. 1 = no bars / not measured.
    /// </summary>
    public static double? CropOf(string? storeKey, Guid clipId)
    {
        if (storeKey is null)
        {
            return null;
        }

        try
        {
            var path = Path.Combine(TrailerDir, storeKey, "clips", clipId.ToString("N"), "meta.json");
            if (!File.Exists(path))
            {
                return null;
            }

            using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
            var r = doc.RootElement;
            if (!r.TryGetProperty("crop", out var c))
            {
                return 1;
            }

            double w = r.GetProperty("w").GetDouble(), h = r.GetProperty("h").GetDouble();
            double cw = c.GetProperty("w").GetDouble(), ch = c.GetProperty("h").GetDouble();
            if (w <= 0 || h <= 0 || cw <= 0 || ch <= 0)
            {
                return 1;
            }

            var scale = Math.Max(w / cw, h / ch);
            return scale < 1.03 ? 1 : Math.Min(scale, 1.45);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Which audio each subtitle rendition was timed/written for, measured by the web-copy job and saved in meta.json as
    /// "subs": {"en": "en", "en-forced": "ja", …} (rendition key → audio language it follows). Netflix's clip subtitles are
    /// often the DUB's script ("English" = English dub), which shows the wrong lines over the original audio.
    /// </summary>
    public static Dictionary<string, string>? SubsFollowOf(string? storeKey, Guid clipId)
    {
        if (storeKey is null)
        {
            return null;
        }

        try
        {
            var path = Path.Combine(TrailerDir, storeKey, "clips", clipId.ToString("N"), "meta.json");
            if (!File.Exists(path))
            {
                return null;
            }

            using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
            if (!doc.RootElement.TryGetProperty("subs", out var subs) || subs.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in subs.EnumerateObject())
            {
                if (p.Value.ValueKind == JsonValueKind.String)
                {
                    map[p.Name] = p.Value.GetString() ?? string.Empty;
                }
            }

            return map;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>A media playlist with its segment and #EXT-X-MAP URIs made absolute (map applied to each relative URI).</summary>
    public static string AbsMedia(string[] lines, Func<string, string> map)
    {
        var sb = new StringBuilder();
        foreach (var raw in lines)
        {
            var l = raw.Trim();
            if (l.StartsWith("#EXT-X-MAP:", StringComparison.Ordinal))
            {
                l = Regex.Replace(l, "URI=\"([^\"]*)\"", m => "URI=\"" + (m.Groups[1].Value.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? m.Groups[1].Value : map(m.Groups[1].Value)) + "\"");
            }
            else if (l.Length > 0 && !l.StartsWith('#') && !l.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                l = map(l);
            }

            sb.Append(l).Append('\n');
        }

        return sb.ToString();
    }

    private static readonly Regex HlsAttr = new("([A-Z0-9-]+)=(\"[^\"]*\"|[^,]*)", RegexOptions.Compiled);

    /// <summary>
    /// The master trimmed for native players: video variant(s) + ONE audio rendition (DEFAULT=YES), no subtitle group or
    /// I-frame playlists, every URI absolute (baseUrl + uri + ver). Audio: the requested language (exact, then by its first
    /// two letters), else the viewer's Jellyfin preference ("orig"/empty = none; Spanish prefers es-419), else the
    /// DEFAULT=YES rendition, else the first. Null when there's no video variant.
    /// </summary>
    public static string? TrimMaster(string[] lines, string baseUrl, string ver, string? audio, string? pref)
        => TrimMaster(lines, u => u.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? u : baseUrl + u + (u.Contains('?', StringComparison.Ordinal) ? string.Empty : ver), audio, pref);

    /// <summary>Same, with a caller-supplied URI mapping (relative child URI → absolute URL).</summary>
    public static string? TrimMaster(string[] lines, Func<string, string> absUri, string? audio, string? pref)
    {
        string? Attr(string line, string k) => HlsAttr.Matches(line).FirstOrDefault(m => m.Groups[1].Value == k)?.Groups[2].Value.Trim('"');

        // Apple masters carry the same language twice (GROUP "best" = 5.1 ac-3/ec-3, "aac" = stereo): AAC first, it plays everywhere.
        var audios = lines.Where(l => l.StartsWith("#EXT-X-MEDIA:", StringComparison.Ordinal) && Attr(l, "TYPE") == "AUDIO")
            .OrderBy(l => Attr(l, "GROUP-ID") == "aac" ? 0 : 1).ToList();
        string? chosen = null;
        if (!string.IsNullOrWhiteSpace(audio))
        {
            chosen = audios.FirstOrDefault(l => string.Equals(Attr(l, "LANGUAGE"), audio, StringComparison.OrdinalIgnoreCase))
                ?? audios.FirstOrDefault(l => Lang2(Attr(l, "LANGUAGE")) == Lang2(audio));
        }

        var want = string.IsNullOrEmpty(pref) || pref == "orig" ? string.Empty : Lang2(pref);
        if (chosen is null && want.Length > 0)
        {
            var m = audios.Where(l => Lang2(Attr(l, "LANGUAGE")) == want).ToList();
            chosen = m.FirstOrDefault(l => string.Equals(Attr(l, "LANGUAGE"), "es-419", StringComparison.OrdinalIgnoreCase)) ?? m.FirstOrDefault();
        }

        chosen ??= audios.FirstOrDefault(l => Attr(l, "DEFAULT") == "YES") ?? audios.FirstOrDefault();

        var sb = new StringBuilder("#EXTM3U\n");
        foreach (var l in lines.Where(l => l.StartsWith("#EXT-X-VERSION", StringComparison.Ordinal) || l.StartsWith("#EXT-X-INDEPENDENT-SEGMENTS", StringComparison.Ordinal)))
        {
            sb.Append(l.Trim()).Append('\n');
        }

        if (chosen is not null)
        {
            var a = Regex.Replace(chosen.Trim(), "DEFAULT=(YES|NO)", "DEFAULT=YES");
            var uri = Attr(a, "URI");
            if (uri is not null)
            {
                a = a.Replace("URI=\"" + uri + "\"", "URI=\"" + absUri(uri) + "\"", StringComparison.Ordinal);
            }

            sb.Append(a).Append('\n');
        }

        var variants = new List<(string Inf, string Uri)>();
        for (var i = 0; i + 1 < lines.Length; i++)
        {
            if (lines[i].StartsWith("#EXT-X-STREAM-INF:", StringComparison.Ordinal))
            {
                variants.Add((lines[i].Trim(), lines[i + 1].Trim()));
            }
        }

        // Only the variants that use the chosen audio's group (Apple: the "aac" variant, not the ac-3 one); else all of
        // them, pointed at that group.
        var group = chosen is null ? null : Attr(chosen, "GROUP-ID");
        var keep = variants.Where(v => group is not null && Attr(v.Inf, "AUDIO") == group).ToList();
        if (keep.Count == 0)
        {
            keep = variants;
        }

        foreach (var (inf0, uri) in keep)
        {
            var inf = Regex.Replace(inf0, ",SUBTITLES=\"[^\"]*\"|SUBTITLES=\"[^\"]*\",?", string.Empty);
            inf = Regex.Replace(inf, ",AUDIO=\"[^\"]*\"|AUDIO=\"[^\"]*\",?", string.Empty);
            if (group is not null)
            {
                inf += ",AUDIO=\"" + group + "\"";
            }

            sb.Append(inf).Append('\n').Append(absUri(uri)).Append('\n');
        }

        return keep.Count == 0 ? null : sb.ToString();
    }

    private static readonly ConcurrentDictionary<string, (DateTime Mtime, Dictionary<string, (double Start, double? Zoom)> Map)> _leadIns = new(StringComparer.Ordinal);

    /// <summary>
    /// Per-file measurements of &lt;key&gt;/leadin.json (tools/leadin.py), cached by the file's mtime:
    /// "start" = seconds of MPA green/red band card (+ the black after it) to skip; "w","h" + optional "crop" {w,h,x,y} =
    /// the picture box without baked-in letterbox bars (store videos and hq copies, Nov 21 2026). Files are never cut.
    /// </summary>
    private static Dictionary<string, (double Start, double? Zoom)>? SidecarOf(string storeKey)
    {
        var path = Path.Combine(TrailerDir, storeKey, "leadin.json");
        if (!File.Exists(path))
        {
            return null;
        }

        var mtime = File.GetLastWriteTimeUtc(path);
        if (_leadIns.TryGetValue(storeKey, out var c) && c.Mtime == mtime)
        {
            return c.Map;
        }

        var map = new Dictionary<string, (double, double?)>(StringComparer.Ordinal);
        using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
        if (doc.RootElement.TryGetProperty("files", out var files) && files.ValueKind == JsonValueKind.Object)
        {
            foreach (var f in files.EnumerateObject())
            {
                if (f.Value.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var v = f.Value;
                var start = v.TryGetProperty("start", out var s) && s.ValueKind == JsonValueKind.Number && s.GetDouble() > 0 ? Math.Min(s.GetDouble(), 30) : 0;
                map[f.Name] = (start, ZoomOf(v));
            }
        }

        _leadIns[storeKey] = (mtime, map);
        return map;
    }

    /// <summary>
    /// The zoom that hides letterbox bars (top + bottom) baked into a store video, from its leadin.json entry: null = not
    /// measured, 1 = no bars. Letterbox only: a pillarboxed 4:3 trailer zoomed to fill 16:9 would lose a quarter of its
    /// height (Netflix clips keep nf cuts' own rule, CropOf). Same limits as CropOf (under 1.03 ignored, capped 1.45).
    /// </summary>
    private static double? ZoomOf(JsonElement v)
    {
        if (!(v.TryGetProperty("w", out var we) && we.ValueKind == JsonValueKind.Number && v.TryGetProperty("h", out var he) && he.ValueKind == JsonValueKind.Number))
        {
            return null;
        }

        double w = we.GetDouble(), h = he.GetDouble();
        if (!v.TryGetProperty("crop", out var c) || c.ValueKind != JsonValueKind.Object || w <= 0 || h <= 0)
        {
            return 1;
        }

        double cw = c.TryGetProperty("w", out var x) ? x.GetDouble() : 0, ch = c.TryGetProperty("h", out var y) ? y.GetDouble() : 0;
        if (cw <= 0 || ch <= 0 || cw < w * 0.98)
        {
            return 1;
        }

        var scale = h / ch;
        return scale < 1.03 ? 1 : Math.Round(Math.Min(scale, 1.45), 3);
    }

    /// <summary>
    /// Seconds to skip at the start of a preview file: the MPA green/red band card (+ the black after it) that US trailers
    /// open with. Measured by tools/leadin.py into &lt;key&gt;/leadin.json {"files": {"&lt;rel path&gt;": {"start": 6.5}}}.
    /// The files themselves are never cut. 0 = play from the start.
    /// </summary>
    public static double LeadInOf(string? storeKey, string? rel)
    {
        if (storeKey is null || string.IsNullOrEmpty(rel))
        {
            return 0;
        }

        try
        {
            return SidecarOf(storeKey) is { } m && m.TryGetValue(rel, out var v) ? v.Start : 0;
        }
        catch (Exception)
        {
            return 0;
        }
    }

    /// <summary>Letterbox zoom of a store video or hq copy (see ZoomOf): null = not measured yet, 1 = no bars.</summary>
    public static double? StoreCropOf(string? storeKey, string? rel)
    {
        if (storeKey is null || string.IsNullOrEmpty(rel))
        {
            return null;
        }

        try
        {
            return SidecarOf(storeKey) is { } m && m.TryGetValue(rel, out var v) ? v.Zoom : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>A trailer from the trailer store (.cantv-trailers/&lt;key&gt;/index.json), used as the preview when a title has no clips.</summary>
    public sealed record TrailerPick(string Key, string Url, bool IsHls, string Lang, double Duration, List<(string Lang, string Url, bool Auto)> Subs, string Kind = "trailer", string Item = "main", string? HqUrl = null, int HqHeight = 0, string? HqCodec = null, double LeadIn = 0, double HqLeadIn = 0, double? Crop = null, double? HqCrop = null, string? Name = null, int? Season = null, int? Episode = null);

    private static readonly Dictionary<string, string> Lang2Map = new(StringComparer.OrdinalIgnoreCase)
    {
        ["eng"] = "en", ["spa"] = "es", ["jpn"] = "ja", ["fre"] = "fr", ["fra"] = "fr", ["ger"] = "de", ["deu"] = "de",
        ["ita"] = "it", ["por"] = "pt", ["kor"] = "ko", ["chi"] = "zh", ["zho"] = "zh", ["rus"] = "ru",
    };

    private static string Lang2(string? l)
    {
        l = (l ?? string.Empty).Trim();
        return Lang2Map.TryGetValue(l, out var m) ? m : (l.Length >= 2 ? l[..2].ToLowerInvariant() : string.Empty);
    }

    /// <summary>
    /// The trailer this person hears, chosen like Jellyfin picks audio: their preferred language if the store has it
    /// (es-419 before es-ES unless the browser is Spain's), else the original language, else English, else the first.
    /// </summary>
    /// <param name="previewsOnly">Details page: only hand-made previews (discover.js plays trailers and teasers itself).</param>
    /// <param name="skip">Items already offered (the details list asks repeatedly for the next one).</param>
    public static TrailerPick? TrailerFor(BaseItem title, User user, string? browserLang, Progress? progress = null, string[]? codecs = null, bool previewsOnly = false, ISet<string>? skip = null, int? onlySeason = null)
    {
        var cfg = Plugin.Instance?.Configuration;
        if (cfg is not null && (!cfg.PreviewsEnabled || !cfg.StoreTrailerFallback || !cfg.PreviewKinds.Any(k => k is "trailer" or "teaser")))
        {
            return null;
        }

        var key = StoreKey(title);
        if (key is null)
        {
            return null;
        }

        var path = Path.Combine(TrailerDir, key, "index.json");
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
            var root = doc.RootElement;
            var orig = root.TryGetProperty("orig", out var o) ? o.GetString() ?? string.Empty : string.Empty;
            // "videos" = every trailer and teaser (one entry per item per language); older files only have "tracks".
            JsonElement tracks;
            if (!(root.TryGetProperty("videos", out tracks) && tracks.ValueKind == JsonValueKind.Array && tracks.GetArrayLength() > 0)
                && !(root.TryGetProperty("tracks", out tracks) && tracks.ValueKind == JsonValueKind.Array && tracks.GetArrayLength() > 0))
            {
                return null;
            }

            var pref = user.AudioLanguagePreference;
            var want = string.IsNullOrEmpty(pref) || pref == "orig" ? string.Empty : Lang2(pref);
            var spain = string.Equals(browserLang, "es-ES", StringComparison.OrdinalIgnoreCase);
            // Several trailers/teasers per title ("item" + "kind" on each track): best language per item, then a random item.
            var perItem = new Dictionary<string, (JsonElement T, double S)>(StringComparer.Ordinal);
            foreach (var t in tracks.EnumerateArray())
            {
                // A show's Season N trailer/sneak peek (Apple "season": N) waits until seasons before N are finished, like season: clips.
                if (title is Series && t.TryGetProperty("season", out var sn) && sn.ValueKind == JsonValueKind.Number
                    && sn.GetInt32() > 1 && (progress?.FinishedThroughSeason ?? 0) < sn.GetInt32() - 1 && cfg?.SeasonGate != false)
                {
                    continue;
                }

                // Episode tiles (0.5.33): only entries made for that season, never a whole-series trailer.
                if (onlySeason is int os && !(t.TryGetProperty("season", out var osn) && osn.ValueKind == JsonValueKind.Number && osn.GetInt32() == os))
                {
                    continue;
                }

                // Admin page: kinds can be switched off. Store entries may also be hand-made previews (kind "clip" / "hook" /
                // "preview", e.g. the owner's Colorful Stage cuts, Nov 24 2026): they count as clips.
                var rawKind = (t.TryGetProperty("kind", out var tk) ? tk.GetString() ?? "trailer" : "trailer").ToLowerInvariant();
                var tkind = rawKind switch { "teaser" => "teaser", "hook" => "hook", "clip" or "preview" => "clip", _ => "trailer" };
                if ((cfg is not null && !cfg.PreviewKinds.Contains(tkind)) || (previewsOnly && tkind is "trailer" or "teaser"))
                {
                    continue;
                }

                // index.json can list a file the trailer job later removed (54 YouTube mp4s, Nov 13 2026): never offer a 404.
                var trel = t.TryGetProperty("hls", out var th) && !string.IsNullOrEmpty(th.GetString()) ? th.GetString()
                    : t.TryGetProperty("file", out var tf) ? tf.GetString() : null;
                if (string.IsNullOrEmpty(trel) || !File.Exists(Path.Combine(TrailerDir, key, trel)))
                {
                    continue;
                }

                // codecs= : an Apple hls entry by its master's CODECS; the store mp4 is always H.264 (the trailer job re-encodes to it).
                if (codecs is not null && !CodecOk(trel.EndsWith(".m3u8.txt", StringComparison.Ordinal) ? MasterCodecs(TrailerUrl + "/" + key + "/" + trel) : ["avc1"], codecs))
                {
                    continue;
                }

                var lang = t.TryGetProperty("lang", out var l) ? l.GetString() ?? string.Empty : string.Empty;
                var score = want.Length > 0 && Lang2(lang) == want ? 4 + (lang.Equals(spain ? "es-ES" : "es-419", StringComparison.OrdinalIgnoreCase) ? 0.5 : 0)
                    : Lang2(lang) == Lang2(orig) ? 3
                    : Lang2(lang) == "en" ? 2 : 1;
                // Apple TV trailers first (official subtitles in many languages, 4K/Atmos, every dub in one stream).
                // Apple TV first, then Prime (official subtitles), then YouTube.
                var source = t.TryGetProperty("src", out var src) ? src.GetString() : null;
                score += source == "apple" ? 0.3 : source == "prime" ? 0.2 : 0;
                var item = t.TryGetProperty("item", out var it) ? it.GetString() ?? "main" : "main";
                if (skip is not null && skip.Contains(item))
                {
                    continue;
                }

                if (!perItem.TryGetValue(item, out var cur) || score > cur.S)
                {
                    perItem[item] = (t, score);
                }
            }

            if (perItem.Count == 0)
            {
                return null;
            }

            // Items heard in the viewer's language (or the original) come first; then clips first, like real clips
            // (hand-made previews > teasers > trailers); among those, any one, at random.
            static int KindRank(JsonElement e)
            {
                var k = (e.TryGetProperty("kind", out var x) ? x.GetString() ?? "trailer" : "trailer").ToLowerInvariant();
                return k switch { "hook" or "clip" or "preview" => 2, "teaser" => 1, _ => 0 };
            }

            var topScore = perItem.Values.Max(v => Math.Floor(v.S));
            var pool = perItem.Where(kv => Math.Floor(kv.Value.S) == topScore).ToList();
            var topKind = pool.Max(kv => KindRank(kv.Value.T));
            pool = pool.Where(kv => KindRank(kv.Value.T) == topKind).ToList();
            var chosen = pool[Random.Shared.Next(pool.Count)];
            var tr = chosen.Value.T;
            var kind = (tr.TryGetProperty("kind", out var kd) ? kd.GetString() ?? "trailer" : "trailer").ToLowerInvariant();
            string? hqUrl = null, hqCodec = null;
            var hqHeight = 0;
            double hqLead = 0;
            double? hqCrop = null;
            if (tr.TryGetProperty("hq", out var hq) && hq.ValueKind == JsonValueKind.Object && hq.TryGetProperty("file", out var hf) && !string.IsNullOrEmpty(hf.GetString())
                && File.Exists(Path.Combine(TrailerDir, key, hf.GetString()!)))
            {
                hqUrl = TrailerUrl + "/" + key + "/" + hf.GetString();
                hqLead = StartField(hq) ?? LeadInOf(key, hf.GetString());
                hqCrop = StoreCropOf(key, hf.GetString());
                hqHeight = hq.TryGetProperty("height", out var hh) && hh.ValueKind == JsonValueKind.Number ? hh.GetInt32() : 0;
                hqCodec = hq.TryGetProperty("codec", out var hc) ? hc.GetString() : null;
                if (codecs is not null && !CodecOk([hqCodec ?? string.Empty], codecs))
                {
                    hqUrl = null; // the big-screen copy is VP9/AV1: not for this device
                }
            }
            var hls = tr.TryGetProperty("hls", out var h) ? h.GetString() : null;
            var file = tr.TryGetProperty("file", out var f) ? f.GetString() : null;
            var rel = !string.IsNullOrEmpty(hls) ? hls : file;
            if (string.IsNullOrEmpty(rel))
            {
                return null;
            }

            var ver = "?v=" + File.GetLastWriteTimeUtc(path).Ticks.ToString("x", CultureInfo.InvariantCulture);
            var subs = new List<(string, string, bool)>();
            if (tr.TryGetProperty("subs", out var ss) && ss.ValueKind == JsonValueKind.Array)
            {
                foreach (var sub in ss.EnumerateArray())
                {
                    var sl = sub.TryGetProperty("lang", out var x) ? x.GetString() : null;
                    var sf = sub.TryGetProperty("file", out var y) ? y.GetString() : null;
                    if (!string.IsNullOrEmpty(sl) && !string.IsNullOrEmpty(sf) && File.Exists(Path.Combine(TrailerDir, key, sf)))
                    {
                        subs.Add((sl, TrailerUrl + "/" + key + "/" + sf + ver, sub.TryGetProperty("auto", out var z) && z.ValueKind == JsonValueKind.True));
                    }
                }
            }

            return new TrailerPick(key, TrailerUrl + "/" + key + "/" + rel + ver, !string.IsNullOrEmpty(hls),
                tr.TryGetProperty("lang", out var la) ? la.GetString() ?? string.Empty : string.Empty,
                tr.TryGetProperty("duration", out var du) && du.ValueKind == JsonValueKind.Number ? du.GetDouble() : 0, subs, kind, chosen.Key,
                hqUrl is null ? null : hqUrl + "?v=" + File.GetLastWriteTimeUtc(path).Ticks.ToString("x", CultureInfo.InvariantCulture), hqHeight, hqCodec,
                StartField(tr) ?? LeadInOf(key, rel), hqLead, StoreCropOf(key, rel), hqCrop,
                tr.TryGetProperty("name", out var nm) && nm.ValueKind == JsonValueKind.String ? nm.GetString() : null,
                tr.TryGetProperty("season", out var tsn) && tsn.ValueKind == JsonValueKind.Number ? tsn.GetInt32() : null,
                tr.TryGetProperty("episode", out var ten) && ten.ValueKind == JsonValueKind.Number ? ten.GetInt32() : null);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>A job-written "start" (seconds of lead-in) on an index.json entry, when the job measured it itself.</summary>
    private static double? StartField(JsonElement e) =>
        e.TryGetProperty("start", out var s) && s.ValueKind == JsonValueKind.Number && s.GetDouble() >= 0 ? Math.Min(s.GetDouble(), 30) : null;

    // ------------------------------------------------------------------ the viewer

    public Progress ProgressOf(User user, BaseItem title)
    {
        if (_progress.TryGetValue((user.Id, title.Id), out var c) && DateTime.UtcNow - c.At < ProgressTtl)
        {
            return c.P;
        }

        Progress p;
        if (title is Series)
        {
            var eps = _library.GetItemList(new InternalItemsQuery(user)
            {
                AncestorIds = [title.Id],
                IncludeItemTypes = [BaseItemKind.Episode],
                IsVirtualItem = false,
                Recursive = true,
            }).OfType<Episode>().Where(e => (e.ParentIndexNumber ?? 0) > 0).ToList();
            var bySeason = eps.GroupBy(e => e.ParentIndexNumber ?? 1).OrderBy(g => g.Key)
                .Select(g => (Season: g.Key, Total: g.Count(), Done: g.Count(e => _userData.GetUserData(user, e)?.Played == true),
                    Touched: g.Any(e => { var d = _userData.GetUserData(user, e); return d is not null && (d.Played || d.PlaybackPositionTicks > 0); })))
                .ToList();
            var through = 0;
            foreach (var s in bySeason)
            {
                if (s.Done < s.Total)
                {
                    break;
                }

                through = s.Season;
            }

            var started = bySeason.Any(s => s.Touched);
            var current = bySeason.Where(s => s.Touched).Select(s => s.Season).DefaultIfEmpty(0).Max();
            p = new Progress(started, bySeason.Count > 0 && through == bySeason[^1].Season, through, current);
        }
        else
        {
            var d = _userData.GetUserData(user, title);
            var played = d?.Played == true;
            p = new Progress(played || (d?.PlaybackPositionTicks ?? 0) > 0, played, 0, 0);
        }

        _progress[(user.Id, title.Id)] = (DateTime.UtcNow, p);
        return p;
    }

    /// <summary>Genre -> -1..1 from the person's 4-tier ratings (I love it 1.5, I like it 1, Bad -0.6, Ass -1.2), favorites (1.2) and watched titles (0.6).</summary>
    private readonly ConcurrentDictionary<Guid, byte> _building = new();

    /// <summary>
    /// Never makes a pick wait: a missing or stale profile is (re)built in the background, and meanwhile the last one
    /// (or none) is used. The build reads ratings, favorites and watched titles, which can take a second or more.
    /// </summary>
    public Dictionary<string, double> AffinityOf(User user)
    {
        var have = _affinity.TryGetValue(user.Id, out var c);
        if (have && DateTime.UtcNow - c.At < TasteTtl)
        {
            return c.Affinity;
        }

        if (_building.TryAdd(user.Id, 0))
        {
            _ = Task.Run(() =>
            {
                try
                {
                    BuildAffinity(user);
                }
                catch (Exception e)
                {
                    _log.LogWarning(e, "cantv clips: taste profile build failed");
                }
                finally
                {
                    _building.TryRemove(user.Id, out _);
                }
            });
        }

        return have ? c.Affinity : new Dictionary<string, double>();
    }

    private Dictionary<string, double> BuildAffinity(User user)
    {

        var sum = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var (itemIds, value) in _taste.RatedTitles(user.Id.ToString("N")))
        {
            var w = value switch { 4 => 1.5, 3 => 1.0, 2 => -0.6, 1 => -1.2, _ => 0 };
            var item = itemIds.Select(i => Guid.TryParse(i, out var g) ? _library.GetItemById(g) : null).FirstOrDefault(i => i is not null);
            foreach (var g in item?.Genres ?? [])
            {
                foreach (var part in SplitGenre(g))
                {
                    sum[part] = sum.GetValueOrDefault(part) + w;
                }
            }
        }

        void Add(BaseItem? item, double w)
        {
            foreach (var g in item?.Genres ?? [])
            {
                foreach (var part in SplitGenre(g))
                {
                    sum[part] = sum.GetValueOrDefault(part) + w;
                }
            }
        }

        // Favorites (the heart) count like "I like it" plus a bit.
        foreach (var fav in _library.GetItemList(new InternalItemsQuery(user)
        {
            IncludeItemTypes = [BaseItemKind.Movie, BaseItemKind.Series],
            IsFavorite = true,
            Recursive = true,
            Limit = 2000,
        }))
        {
            Add(fav, 1.2);
        }

        // Watched: played movies, and shows with played episodes (once per show), lighter than a rating.
        foreach (var movie in _library.GetItemList(new InternalItemsQuery(user)
        {
            IncludeItemTypes = [BaseItemKind.Movie],
            IsPlayed = true,
            Recursive = true,
            Limit = 3000,
        }))
        {
            Add(movie, 0.6);
        }

        var seen = new HashSet<Guid>();
        foreach (var ep in _library.GetItemList(new InternalItemsQuery(user)
        {
            IncludeItemTypes = [BaseItemKind.Episode],
            IsPlayed = true,
            Recursive = true,
            Limit = 6000,
        }).OfType<Episode>())
        {
            if (ep.SeriesId != Guid.Empty && seen.Add(ep.SeriesId))
            {
                Add(ep.Series, 0.6);
            }
        }

        var max = sum.Values.Select(Math.Abs).DefaultIfEmpty(0).Max();
        var aff = max <= 0 ? new Dictionary<string, double>() : sum.ToDictionary(kv => kv.Key, kv => kv.Value / max, StringComparer.Ordinal);
        _affinity[user.Id] = (DateTime.UtcNow, aff);
        return aff;
    }

    /// <summary>"Action &amp; Adventure" counts as itself, "action" and "adventure".</summary>
    private static IEnumerable<string> SplitGenre(string g)
    {
        yield return Norm(g);
        var parts = g.Split(['&', '/', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .SelectMany(p => p.Split(" and ", StringSplitOptions.RemoveEmptyEntries)).Select(Norm).Where(p => p.Length > 0).ToList();
        if (parts.Count > 1)
        {
            foreach (var p in parts)
            {
                yield return p;
            }
        }
    }

    // ------------------------------------------------------------------ picking

    private static readonly ConcurrentDictionary<string, (DateTime Mtime, string[] Codecs)> _codecs = new(StringComparer.Ordinal);

    /// <summary>Video codec fourccs (lower case, e.g. "av01", "avc1", "hvc1", "dvh1") of a store HLS master, from its STREAM-INF CODECS. Cached by mtime.</summary>
    public static string[] MasterCodecs(string url)
    {
        try
        {
            var rel = url.Split('?')[0];
            if (!rel.StartsWith(TrailerUrl + "/", StringComparison.Ordinal))
            {
                return [];
            }

            var file = Path.Combine(TrailerDir, rel[(TrailerUrl.Length + 1)..]);
            var mt = File.GetLastWriteTimeUtc(file);
            if (_codecs.TryGetValue(file, out var c) && c.Mtime == mt)
            {
                return c.Codecs;
            }

            var found = new HashSet<string>(StringComparer.Ordinal);
            foreach (var l in File.ReadLines(file).Where(l => l.StartsWith("#EXT-X-STREAM-INF", StringComparison.Ordinal)))
            {
                var m = Regex.Match(l, "CODECS=\"([^\"]*)\"");
                foreach (var cc in m.Success ? m.Groups[1].Value.Split(',') : [])
                {
                    var f = cc.Trim().ToLowerInvariant();
                    f = f.Length >= 4 ? f[..4] : f;
                    if (f is not ("mp4a" or "ac-3" or "ec-3" or "opus" or "flac" or "alac" or "wvtt" or "stpp"))
                    {
                        found.Add(f);
                    }
                }
            }

            var arr = found.ToArray();
            _codecs[file] = (mt, arr);
            return arr;
        }
        catch (Exception)
        {
            return [];
        }
    }

    /// <summary>True when any video codec of the copy is in the allowed list ("vp9" also matches "vp09", "av1" matches "av01").</summary>
    public static bool CodecOk(IEnumerable<string> have, string[] allowed)
    {
        static string N(string x) => x.Trim().ToLowerInvariant() switch { "vp9" => "vp09", "av1" => "av01", "h264" => "avc1", "hevc" or "h265" => "hvc1", var o => o.Length >= 4 ? o[..4] : o };
        var ok = allowed.Select(N).ToHashSet(StringComparer.Ordinal);
        if (ok.Contains("hvc1"))
        {
            ok.Add("hev1");
        }

        return have.Any(h => ok.Contains(N(h)));
    }

    /// <summary>"avc1,hvc1" → normalised list; null/empty → no filter.</summary>
    public static string[]? ParseCodecs(string? q)
    {
        var a = (q ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return a.Length == 0 ? null : a;
    }

    /// <summary>A ranked clip. Hls = the pipeline's web copy; Mp4 = a hand-dropped clip's file (0.5.16), only when Hls is null.</summary>
    public sealed record Pick(ClipInfo Clip, double Score, string? Hls, int Alternatives, string? Mp4 = null);

    /// <summary>
    /// The clip this person should see for a title in a slot (card = hover card, hero = billboard, details = details page).
    /// Null when the title has no clip they may see. With playableOnly, clips without a web copy are skipped.
    /// </summary>
    public Pick? PickFor(User user, BaseItem title, string slot, string aspect, bool playableOnly, string? langPref, string[]? codecs = null, int? onlySeason = null, int? episode = null)
    {
        var ranked = RankFor(user, title, slot, aspect, playableOnly, langPref, codecs, onlySeason, episode);
        if (ranked.Count == 0)
        {
            return null;
        }

        // A taste-weighted draw, so it isn't the same clip every time (repeats allowed): weight = e^(3·(score − best)).
        // Kinds stay apart: a trailer (≥1.4 below a clip) has under ~2% of a clip's weight.
        var top = ranked[0].Score;
        var weights = ranked.Select(p => Math.Exp(3 * (p.Score - top))).ToList();
        var roll = Random.Shared.NextDouble() * weights.Sum();
        for (var i = 0; i < ranked.Count; i++)
        {
            roll -= weights[i];
            if (roll <= 0)
            {
                return ranked[i] with { Alternatives = ranked.Count - 1 };
            }
        }

        return ranked[^1] with { Alternatives = ranked.Count - 1 };
    }

    /// <summary>Every clip this person may see for the title in that slot, best first (same scoring as the pick).</summary>
    /// <remarks>onlySeason (slot "episode", 0.5.33): only clips of that season; a clip of that exact episode ranks a little higher.</remarks>
    public List<Pick> RankFor(User user, BaseItem title, string slot, string aspect, bool playableOnly, string? langPref, string[]? codecs = null, int? onlySeason = null, int? episode = null)
    {
        var cfg = Plugin.Instance?.Configuration;
        if (cfg is not null && !cfg.PreviewsEnabled)
        {
            return [];
        }

        // The admin may narrow the owner's allow-list (hook/clip/teaser/trailer), never widen it.
        var kinds = cfg?.PreviewKinds ?? ["hook", "clip", "teaser", "trailer"];
        var clips = ClipsOf(title);
        if (clips.Count == 0)
        {
            return [];
        }

        var prog = ProgressOf(user, title);
        var aff = AffinityOf(user);
        var key = StoreKey(title);
        var lang = LangOf(langPref);

        var scored = new List<Pick>();
        foreach (var c in clips)
        {
            // Allow-list: extra (Welcome to Netflix, reunions, cast spots), recap, music and any future kind never play as a preview.
            if (c.Aspect != aspect || c.Kind is not ("hook" or "clip" or "teaser" or "trailer") || !kinds.Contains(c.Kind) || !Allowed(c, title, prog)
                || (onlySeason is int os && c.Season != os))
            {
                continue;
            }

            var hls = WebHls(key, c.Id);
            // No pipeline copy: a hand-dropped clip may play from its file or the plugin's MP4 copy (0.5.16).
            var mp4 = hls is null && AutoOf(title, c) is { State: AutoState.Direct or AutoState.Ready } a ? a.Url : null;
            if (playableOnly && hls is null && mp4 is null)
            {
                continue;
            }

            // codecs= (0.4.23): only copies the device decodes (Apple TV: avc1,hvc1). A filtered title falls through to its store trailer.
            if (codecs is not null && !(hls is not null ? CodecOk(MasterCodecs(hls), codecs) : mp4 is not null && CodecOk([c.VideoCodec!], codecs)))
            {
                continue;
            }

            var s = Base(slot, c);

            // Series: the season the person is on (or the next one, once they finished one) beats seasons behind them.
            if (onlySeason is not null)
            {
                s += episode is int ep && c.Episode == ep ? 0.5 : 0;
            }
            else if (title is Series && c.Season is int cs)
            {
                var next = Math.Max(prog.CurrentSeason, prog.FinishedThroughSeason + 1);
                s += cs == next ? 1.2 : cs < next ? -0.6 : 0;
            }

            foreach (var (g, w) in c.Angles)
            {
                s += aff.GetValueOrDefault(g) * w / 100.0 * 1.5;
            }

            if (lang is not null && c.Languages.Contains(lang))
            {
                s += 0.4;
            }

            var secs = c.RunTimeTicks / 10_000_000.0;
            if (slot is "card" or "episode" && secs > 150)
            {
                s -= 0.6;
            }

            if (hls is not null || mp4 is not null)
            {
                s += 0.8;
            }

            scored.Add(new Pick(c, s, hls, 0, mp4));
        }

        return scored.OrderByDescending(p => p.Score).ToList();
    }

    private (DateTime Mtime, Dictionary<string, string[]> Map) _audit = (DateTime.MinValue, new());

    /// <summary>Audio tracks known not to belong to the clip's picture: the audit file in the plugin data folder, plus meta.json "badAudio".</summary>
    private HashSet<string> BadAudio(string? storeKey, Guid clipId)
    {
        var bad = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var path = Path.Combine(Plugin.Instance!.DataFolder, "clip-audio-audit.json");
            if (File.Exists(path))
            {
                var mt = File.GetLastWriteTimeUtc(path);
                if (mt != _audit.Mtime)
                {
                    using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
                    var map = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
                    if (doc.RootElement.TryGetProperty("clips", out var clips))
                    {
                        foreach (var p in clips.EnumerateObject())
                        {
                            map[p.Name] = p.Value.EnumerateArray().Select(e => e.GetString() ?? string.Empty).ToArray();
                        }
                    }

                    _audit = (mt, map);
                }

                if (_audit.Map.TryGetValue(clipId.ToString("N"), out var l))
                {
                    bad.UnionWith(l.Select(Lang2));
                }
            }

            if (storeKey is not null)
            {
                var meta = Path.Combine(TrailerDir, storeKey, "clips", clipId.ToString("N"), "meta.json");
                if (File.Exists(meta))
                {
                    using var doc = JsonDocument.Parse(File.ReadAllBytes(meta));
                    if (doc.RootElement.TryGetProperty("badAudio", out var ba) && ba.ValueKind == JsonValueKind.Array)
                    {
                        bad.UnionWith(ba.EnumerateArray().Select(e => Lang2(e.GetString())));
                    }
                }
            }
        }
        catch (Exception e)
        {
            _log.LogWarning(e, "cantv clips: can't read the audio audit");
        }

        return bad;
    }

    /// <summary>The audio this viewer would hear (their preferred language if the clip has it, else the clip's default) is flagged.</summary>
    private bool HeardAudioIsBad(ClipInfo c, string? storeKey, string? prefIso3)
    {
        var bad = BadAudio(storeKey, c.Id);
        if (bad.Count == 0)
        {
            return false;
        }

        var heard = prefIso3 is not null && c.Languages.Contains(prefIso3) ? prefIso3 : c.Languages.FirstOrDefault();
        return heard is not null && bad.Contains(Lang2(heard));
    }

    /// <summary>Spoiler gate, from the person's own progress.</summary>
    private static bool Allowed(ClipInfo c, BaseItem title, Progress p)
    {
        // A later season's clip is about what happens after the earlier ones: only once those are finished.
        if (title is Series && c.Season is int s && s > 1 && p.FinishedThroughSeason < s - 1 && Plugin.Instance?.Configuration.SeasonGate != false)
        {
            return false;
        }

        return c.Spoiler switch
        {
            0 => true,
            1 => p.Started,
            _ => title is Series && c.Season is int s2 ? p.FinishedThroughSeason >= s2 : p.Finished,
        };
    }

    /// <summary>
    /// Clips first everywhere (owner, Nov 9 2026): Netflix's hooks and moment clips, then teasers, then trailers.
    /// The gap between kinds (≥1.4) is bigger than rotation + language bonus, so taste/rotation choose AMONG clips
    /// and a trailer only plays when a title has no clip the viewer may see.
    /// </summary>
    private static double Base(string slot, ClipInfo c)
    {
        var moment = c.Moment is "character-intro" or "plot" or "genre-moment" ? 0.2 : 0;
        return slot switch
        {
            "details" => c.Kind switch { "clip" => 3.6 + moment, "hook" => 3.4, "teaser" => 1.8, _ => 1.5 },
            _ => c.Kind switch { "hook" => 3.5, "clip" => 3.3 + moment, "teaser" => 1.8, _ => 1.5 },
        };
    }

    private static double Jitter(Guid user, Guid clip, int day)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(user.ToString("N") + clip.ToString("N") + day.ToString(CultureInfo.InvariantCulture)));
        return BitConverter.ToUInt32(bytes, 0) / (double)uint.MaxValue;
    }

    /// <summary>"es-419" / "spa" / "es" -> "spa" (ISO 639-2, as the clips' audio tracks are tagged).</summary>
    private static string? LangOf(string? pref)
    {
        if (string.IsNullOrWhiteSpace(pref))
        {
            return null;
        }

        var p = pref.Trim().ToLowerInvariant().Split('-', '_')[0];
        if (p.Length == 3)
        {
            return p;
        }

        try
        {
            return CultureInfo.GetCultureInfo(p).ThreeLetterISOLanguageName;
        }
        catch (CultureNotFoundException)
        {
            return null;
        }
    }

    // ------------------------------------------------------------------ Netflix mood words for the hover card

    /// <summary>Netflix's own tag list for a title ("Explosive, Dystopian, Cyberpunk, …"), from {DataFolder}/nf-moods.json.</summary>
    public string[] MoodsOf(Guid titleId)
    {
        try
        {
            var path = Path.Combine(Plugin.Instance!.DataFolder, "nf-moods.json");
            if (!File.Exists(path))
            {
                return [];
            }

            var mt = File.GetLastWriteTimeUtc(path);
            if (mt != _moods.Mtime)
            {
                using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
                var map = new Dictionary<string, string[]>(StringComparer.Ordinal);
                foreach (var t in doc.RootElement.GetProperty("titles").EnumerateObject())
                {
                    map[t.Name] = t.Value.GetProperty("tags").EnumerateArray().Select(e => e.GetString() ?? string.Empty).Where(s => s.Length > 0).ToArray();
                }

                _moods = (mt, map);
            }

            return _moods.Map.GetValueOrDefault(titleId.ToString("N")) ?? [];
        }
        catch (Exception e)
        {
            _log.LogWarning(e, "cantv clips: can't read nf-moods.json");
            return [];
        }
    }
}
