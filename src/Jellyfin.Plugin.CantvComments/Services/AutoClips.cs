using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Model.Entities;

namespace Jellyfin.Plugin.CantvComments.Services;

/// <summary>
/// Hand-dropped clips (0.5.16, owner Nov 28 2026): a clip someone puts in a title's trailers/ or clips/ folder plays as a
/// preview by itself, without the clip pipeline. Never transcoded:
/// - a browser-friendly MP4 (H.264 / AV1 / VP9 + AAC / Opus / FLAC / MP3) is served as it is (<see cref="AutoState.Direct"/>);
/// - an MKV (or an MP4 carrying audio a browser can't play next to audio it can) with those codecs inside is copied into an MP4 by
///   <c>AutoClipTask</c> (ffmpeg -c copy, only the playable tracks) into the auto copies folder (<see cref="AutoState.Ready"/>);
/// - anything else keeps its still and is listed in the admin page with the reason.
/// Rules agreed with nf cuts (Nov 27–28): only the Trailer and Clip extra types; never a file with a kind: tag (the pipeline's);
/// untagged ones wait 24 h; a title whose store has Apple trailers skips its untagged trailers/ files (those are Apple's
/// MKVs); the admin exclusion list. A pipeline web copy (clips/&lt;id&gt;/master.m3u8.txt) always wins.
/// </summary>
public sealed partial class ClipService
{
    public enum AutoState
    {
        /// <summary>Auto previews are off (admin setting).</summary>
        Off,

        /// <summary>Not a Trailer or Clip extra (extras/, featurettes, …).</summary>
        WrongType,

        /// <summary>Has a kind: tag: it belongs to the clip pipeline.</summary>
        Pipeline,

        /// <summary>On the admin exclusion list.</summary>
        Excluded,

        /// <summary>An untagged trailers/ file on a title whose store has Apple trailers (Apple's own MKVs).</summary>
        Apple,

        /// <summary>Younger than the wait (24 h).</summary>
        Young,

        /// <summary>Video or audio a browser can't play without re-encoding.</summary>
        Incompatible,

        /// <summary>Needs an MP4 copy, not made yet.</summary>
        Pending,

        /// <summary>Plays straight from the file.</summary>
        Direct,

        /// <summary>Plays from the plugin's MP4 copy.</summary>
        Ready,
    }

    /// <summary>What happens with one clip. Url is set for Direct and Ready; File = the file that gets served.</summary>
    public sealed record AutoStatus(AutoState State, string Reason, string? Url = null, string? File = null);

    private static readonly string[] BrowserVideo = ["h264", "av1", "vp9"];

    /// <summary>The admin setting "Auto copies folder" (0.5.16), default on the HDD.</summary>
    public static string AutoDir => Plugin.Instance?.Configuration.AutoClipDir is { Length: > 1 } d ? d.TrimEnd('/') : "/media/.cantv-autoclips";

    /// <summary>The MP4 copy of a clip (whether or not it exists yet).</summary>
    public static string AutoCopyPath(Guid clipId) => System.IO.Path.Combine(AutoDir, clipId.ToString("N") + ".mp4");

    public AutoStatus AutoOf(BaseItem title, ClipInfo c)
    {
        var cfg = Plugin.Instance?.Configuration;
        if (cfg is not null && !cfg.AutoClipsEnabled)
        {
            return new(AutoState.Off, "hand-added previews are off");
        }

        if (c.ExtraType is not (ExtraType.Trailer or ExtraType.Clip))
        {
            return new(AutoState.WrongType, "not in a trailers/ or clips/ folder");
        }

        if (c.Tagged)
        {
            return new(AutoState.Pipeline, "made by the clip pipeline");
        }

        var exclude = cfg?.AutoClipExclude ?? [];
        if (exclude.Contains(title.Id.ToString("N"), StringComparer.OrdinalIgnoreCase) || exclude.Contains(c.Id.ToString("N"), StringComparer.OrdinalIgnoreCase))
        {
            return new(AutoState.Excluded, "on the exclusion list");
        }

        if (c.ExtraType == ExtraType.Trailer && StoreHasApple(StoreKey(title)))
        {
            return new(AutoState.Apple, "the title already has its Apple trailer");
        }

        var wait = TimeSpan.FromHours(Math.Clamp(cfg?.AutoClipMinAgeHours ?? 24, 0, 24 * 14));
        if (DateTime.UtcNow - c.Created < wait)
        {
            return new(AutoState.Young, "waits until " + (c.Created + wait).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " UTC");
        }

        if (c.VideoCodec is null || !BrowserVideo.Contains(c.VideoCodec))
        {
            return new(AutoState.Incompatible, (c.VideoCodec ?? "no").ToUpperInvariant() + " video");
        }

        if (c.AudioOk.Length == 0 && c.AudioBad.Length > 0)
        {
            return new(AutoState.Incompatible, string.Join(", ", c.AudioBad.Distinct()) + " audio");
        }

        if (!System.IO.File.Exists(c.Path))
        {
            return new(AutoState.Incompatible, "file not found");
        }

        var ext = System.IO.Path.GetExtension(c.Path).ToLowerInvariant();
        if (ext is ".mp4" or ".m4v" && c.AudioBad.Length == 0)
        {
            return new(AutoState.Direct, "plays from the file", FileUrl(c.Id, c.Path), c.Path);
        }

        var copy = AutoCopyPath(c.Id);
        if (System.IO.File.Exists(copy) && new FileInfo(copy).Length > 0 && System.IO.File.GetLastWriteTimeUtc(copy) >= System.IO.File.GetLastWriteTimeUtc(c.Path))
        {
            return new(AutoState.Ready, "plays from its MP4 copy", FileUrl(c.Id, copy), copy);
        }

        return new(AutoState.Pending, "waiting for its MP4 copy (Sampler task \"Prepare hand-added previews\")");
    }

    /// <summary>
    /// /cantv/clips/file/&lt;id&gt;/&lt;version&gt;.mp4: the version is the served file's mtime, in the PATH (not the query),
    /// because the VPS caches these by path in 4 MB slices.
    /// </summary>
    private static string FileUrl(Guid clipId, string file)
        => "/cantv/clips/file/" + clipId.ToString("N") + "/" + System.IO.File.GetLastWriteTimeUtc(file).Ticks.ToString("x", CultureInfo.InvariantCulture) + ".mp4";

    private static readonly ConcurrentDictionary<string, (DateTime Mtime, bool Apple)> _apple = new(StringComparer.Ordinal);

    /// <summary>True when the title's store index.json lists a video from Apple (cantv-clipjob places those MKVs untagged).</summary>
    private static bool StoreHasApple(string? key)
    {
        if (key is null)
        {
            return false;
        }

        try
        {
            var path = System.IO.Path.Combine(TrailerDir, key, "index.json");
            if (!System.IO.File.Exists(path))
            {
                return false;
            }

            var mt = System.IO.File.GetLastWriteTimeUtc(path);
            if (_apple.TryGetValue(key, out var c) && c.Mtime == mt)
            {
                return c.Apple;
            }

            var apple = false;
            using (var doc = JsonDocument.Parse(System.IO.File.ReadAllBytes(path)))
            {
                foreach (var list in new[] { "videos", "tracks" })
                {
                    if (doc.RootElement.TryGetProperty(list, out var arr) && arr.ValueKind == JsonValueKind.Array)
                    {
                        apple |= arr.EnumerateArray().Any(v => v.ValueKind == JsonValueKind.Object && v.TryGetProperty("src", out var s)
                            && s.ValueKind == JsonValueKind.String && s.GetString() == "apple");
                    }
                }
            }

            _apple[key] = (mt, apple);
            return apple;
        }
        catch (Exception)
        {
            // Unreadable index: assume Apple, so its MKVs never show up twice.
            return true;
        }
    }

    private static readonly ConcurrentDictionary<string, (DateTime Mtime, Dictionary<string, (double Start, double? Zoom)> Map)> _autoLead = new(StringComparer.Ordinal);

    /// <summary>
    /// Lead-in and letterbox of a hand-dropped clip, from &lt;auto dir&gt;/leadin.json (written by tools/leadin.py
    /// --autoclips, keyed by extraId; the plugin lists the files in sources.json).
    /// </summary>
    public static (double Start, double? Zoom) AutoLeadOf(Guid clipId)
    {
        try
        {
            var path = System.IO.Path.Combine(AutoDir, "leadin.json");
            if (!System.IO.File.Exists(path))
            {
                return (0, null);
            }

            var mt = System.IO.File.GetLastWriteTimeUtc(path);
            if (!_autoLead.TryGetValue(path, out var c) || c.Mtime != mt)
            {
                var map = new Dictionary<string, (double, double?)>(StringComparer.Ordinal);
                using var doc = JsonDocument.Parse(System.IO.File.ReadAllBytes(path));
                if (doc.RootElement.TryGetProperty("files", out var files) && files.ValueKind == JsonValueKind.Object)
                {
                    foreach (var f in files.EnumerateObject().Where(f => f.Value.ValueKind == JsonValueKind.Object))
                    {
                        var v = f.Value;
                        var start = v.TryGetProperty("start", out var s) && s.ValueKind == JsonValueKind.Number && s.GetDouble() > 0 ? Math.Min(s.GetDouble(), 30) : 0;
                        map[f.Name] = (start, ZoomOf(v));
                    }
                }

                c = (mt, map);
                _autoLead[path] = c;
            }

            return c.Map.TryGetValue(clipId.ToString("N"), out var r) ? r : (0, null);
        }
        catch (Exception)
        {
            return (0, null);
        }
    }

    /// <summary>An admin-set start for this preview id (extraId or "trailer-…"), else null.</summary>
    public static double? StartOverrideOf(string id)
    {
        var o = Plugin.Instance?.Configuration.StartOverrides?.FirstOrDefault(s => string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase));
        return o is null ? null : Math.Clamp(o.Start, 0, 120);
    }
}
