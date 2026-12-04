using System.Globalization;
using Jellyfin.Plugin.CantvComments.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.CantvComments.Api;

/// <summary>
/// The store's HLS copies re-served as real HLS for players that insist on it (0.4.22): tvOS Top Shelf / AVFoundation
/// refuses `master.m3u8.txt` served as text/plain (-11828) and can't send a token. No token needed: it only re-labels and
/// trims playlists of files that are already public under /web/trailers.
///
///   /cantv/clips/hls/&lt;path&gt;.m3u8        ↔  /web/trailers/&lt;path&gt;.m3u8.txt
///
/// A master comes back trimmed (video + ONE audio, no subtitles; ?audio=&lt;lang&gt;, else DEFAULT=YES) with its child
/// playlists pointing back here; a media playlist comes back with its segment and init URIs absolute to /web/trailers
/// (the media files themselves are served by Jellyfin as video/mp4). Content-Type application/vnd.apple.mpegurl.
/// </summary>
[ApiController]
[AllowAnonymous]
[Route("cantv/clips/hls")]
public sealed class HlsController : CantvControllerBase
{
    [HttpGet("{**path}")]
    public ActionResult Get([FromRoute] string? path, [FromQuery] string? audio, [FromQuery] string? start)
    {
        path = (path ?? string.Empty).TrimStart('/');
        if (!path.EndsWith(".m3u8", StringComparison.Ordinal) || path.Contains("..", StringComparison.Ordinal)
            || path.Contains('\\', StringComparison.Ordinal) || path.Length > 400)
        {
            return Error(404, "not_found", "no such playlist");
        }

        var file = Path.Combine(ClipService.TrailerDir, path + ".txt");
        if (!System.IO.File.Exists(file))
        {
            return Error(404, "not_found", "no such playlist");
        }

        var proto = Request.Headers["X-Forwarded-Proto"].FirstOrDefault() ?? Request.Scheme;
        var origin = proto + "://" + Request.Host.Value;
        var dir = path.Contains('/', StringComparison.Ordinal) ? path[..(path.LastIndexOf('/') + 1)] : string.Empty;
        var lines = System.IO.File.ReadAllLines(file);

        // ?start=<seconds> or ?start=auto (the measured lead-in for this copy, see leadin.json) (0.4.24): players that can't
        // seek before showing the first frame (tvOS Top Shelf) start there via #EXT-X-START, in the master and every child.
        double startAt = 0;
        if (string.Equals(start, "auto", StringComparison.OrdinalIgnoreCase))
        {
            var slash = path.IndexOf('/', StringComparison.Ordinal);
            var isMaster = lines.Any(l => l.StartsWith("#EXT-X-STREAM-INF", StringComparison.Ordinal));
            // A child playlist inherits the master's value through ?start=<n>, so "auto" only resolves on a master.
            startAt = slash > 0 && isMaster ? ClipService.LeadInOf(path[..slash], path[(slash + 1)..] + ".txt") : 0;
        }
        else if (double.TryParse(start, NumberStyles.Float, CultureInfo.InvariantCulture, out var s) && s > 0)
        {
            startAt = Math.Min(s, 30);
        }

        var startQ = startAt > 0 ? "?start=" + startAt.ToString("0.###", CultureInfo.InvariantCulture) : string.Empty;

        string text;
        var master = lines.Any(l => l.StartsWith("#EXT-X-STREAM-INF", StringComparison.Ordinal));
        if (master)
        {
            // Child playlists come back through this endpoint (".m3u8.txt" -> ".m3u8"), keeping the audio choice out of it.
            string Child(string u)
            {
                var rel = dir + u.Split('?')[0];
                return rel.EndsWith(".m3u8.txt", StringComparison.Ordinal)
                    ? origin + "/cantv/clips/hls/" + rel[..^4] + startQ
                    : origin + ClipService.TrailerUrl + "/" + rel;
            }

            var trimmed = ClipService.TrimMaster(lines, Child, audio, null);
            if (trimmed is null)
            {
                return Error(404, "not_found", "that master has no video variant");
            }

            text = trimmed;
        }
        else
        {
            text = ClipService.AbsMedia(lines, u => origin + ClipService.TrailerUrl + "/" + dir + u);
        }

        // Media playlists only: ffmpeg's hls demuxer turns a master that carries EXT-X-START into a media playlist and fails
        // ("Invalid data"); the spec allows it in either, and AVFoundation honours it in the media playlists.
        if (startAt > 0 && !master)
        {
            var tag = "#EXT-X-START:TIME-OFFSET=" + startAt.ToString("0.###", CultureInfo.InvariantCulture) + ",PRECISE=YES\n";
            text = text.StartsWith("#EXTM3U\n", StringComparison.Ordinal) ? "#EXTM3U\n" + tag + text[8..] : tag + text;
        }

        Response.Headers.CacheControl = "public, max-age=300";
        return Content(text, "application/vnd.apple.mpegurl");
    }
}
