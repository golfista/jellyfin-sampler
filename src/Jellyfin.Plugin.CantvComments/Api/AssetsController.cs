using System.Globalization;
using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.CantvComments.Api;

/// <summary>
/// Web files (widget.js, widget.css, settings.html). A copy in {DataPath}/cantv-comments/web/ wins over the one built
/// into the DLL, so display-only changes ship by copying a file, with no Jellyfin restart. The cache-busting token in
/// the injected tags includes that file's modification time, so browsers pick up a new copy on their next page load.
/// </summary>
public static class WebAssets
{
    public static string OverrideDir => Path.Combine(Plugin.Instance?.DataFolder ?? "/tmp", "web");

    private static string? OverridePath(string name)
    {
        var p = Path.Combine(OverrideDir, name);
        return File.Exists(p) ? p : null;
    }

    /// <summary>Plugin version, plus the override file's mtime when there is one.</summary>
    public static string VersionOf(string name)
    {
        var v = Plugin.Instance?.Version.ToString() ?? "0";
        var p = OverridePath(name);
        return p is null ? v : v + "-" + File.GetLastWriteTimeUtc(p).Ticks.ToString("x", CultureInfo.InvariantCulture);
    }

    public static Stream? Open(string name)
    {
        var p = OverridePath(name);
        if (p is not null)
        {
            return File.OpenRead(p);
        }

        return Assembly.GetExecutingAssembly().GetManifestResourceStream(typeof(Plugin).Namespace + ".Web." + name);
    }
}

[ApiController]
[Route("cantv/comments")]
public sealed class AssetsController : ControllerBase
{
    private ActionResult Resource(string name, string contentType, bool cache)
    {
        var stream = WebAssets.Open(name);
        if (stream is null)
        {
            return NotFound();
        }

        // Tags carry ?v=<version-mtime>, so a long cache is safe; a new copy gets a new URL.
        Response.Headers.CacheControl = cache ? "public, max-age=604800" : "no-store";
        return File(stream, contentType);
    }

    [HttpGet("widget.js")]
    [AllowAnonymous]
    public ActionResult Script() => Resource("widget.js", "application/javascript; charset=utf-8", cache: true);

    [HttpGet("widget.css")]
    [AllowAnonymous]
    public ActionResult Style() => Resource("widget.css", "text/css; charset=utf-8", cache: true);

    /// <summary>Self-hosted QR encoder (qrcode-generator 1.4.4, MIT, Kazuhiko Arase) for "Sign in another device" (0.5.47):
    /// no CDN on a sign-in page (cantv.us). Loaded only when that dialog opens.</summary>
    [HttpGet("qrcode.js")]
    [AllowAnonymous]
    public ActionResult Qr() => Resource("qrcode.js", "application/javascript; charset=utf-8", cache: true);

    /// <summary>hls.js 1.7.4 (Apache-2.0, video-dev/hls.js; byte-identical to the npm release), for servers whose web folder
    /// has no web/hls-1.7.4.min.js (0.5.55, the generic-server pass). widget.js tries the web copy first.</summary>
    [HttpGet("hls.js")]
    [AllowAnonymous]
    public ActionResult Hls() => Resource("hls.min.js", "application/javascript; charset=utf-8", cache: true);

    /// <summary>The "Comments" page under the user's Settings menu (loaded by Plugin Pages with the user's token).</summary>
    [HttpGet("settings")]
    [AllowAnonymous]
    public ActionResult Settings() => Resource("settings.html", "text/html; charset=utf-8", cache: false);
}
