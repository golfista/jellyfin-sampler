using Jellyfin.Plugin.CantvComments.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.CantvComments.Api;

/// <summary>
/// The apps' tabs built on the server (spec plans/sampler-home-api.md): Home (0.5.17, feature `home`); Movies, Series,
/// Anime, the user's own browse tabs and Library (0.5.18, feature `tabs`). Clients keep their own tabs as the fallback
/// (plugin missing, feature off, error, timeout).
/// </summary>
[ApiController]
[Authorize]
[Route("cantv/tabs")]
public sealed class TabsController : CantvControllerBase
{
    private readonly HomeService _home;
    private readonly ViewerFactory _viewers;

    public TabsController(HomeService home, ViewerFactory viewers)
    {
        _home = home;
        _viewers = viewers;
    }

    /// <summary>The tab list as the server reads navTabs.</summary>
    [HttpGet("me")]
    public ActionResult Tabs() => Run(_viewers, v => _home.TabsOf(v));

    /// <summary>A tab's banner and rows: home, movies, series, anime, browse:&lt;id&gt;, library (?type=movies|series|anime).</summary>
    [HttpGet("{tabId}/me")]
    /// excludeAnime=1 (0.5.34): the app shows the Anime tab, so Movies/Series/Library leave anime out even when navTabs was never saved.
    /// A string since 0.5.45: ASP.NET's bool binder answers 400 to "1"; 1/true/yes/on all count.
    public ActionResult Tab([FromRoute] string tabId, [FromQuery] string? fields = null, [FromQuery] string? type = null, [FromQuery] string? only = null, [FromQuery] string? excludeAnime = null)
        => Run(_viewers, v => tabId switch
        {
            "home" => _home.Home(v, Cards(fields), only == "banner"),
            "library" => _home.Library(v, type, Cards(fields), Flag(excludeAnime)),
            _ => _home.Browse(v, tabId, Cards(fields), Flag(excludeAnime)),
        });

    private static bool Flag(string? s) => s is not null && s.Trim().ToLowerInvariant() is "1" or "true" or "yes" or "on";

    /// <summary>The next batch of generated rows, the same every time for (visit, round, batch).</summary>
    [HttpGet("{tabId}/me/more")]
    public ActionResult More([FromRoute] string tabId, [FromQuery] string? visit, [FromQuery] int round = 0, [FromQuery] int batch = 0, [FromQuery] string? fields = null)
        => Run(_viewers, v => _home.More(v, tabId, visit ?? string.Empty, round, batch, Cards(fields)));

    /// <summary>Every anime movie/show the caller can see, with a version; If-None-Match with that version answers 304.</summary>
    [HttpGet("anime-ids")]
    public ActionResult AnimeIds()
    {
        var v = _viewers.From(User);
        if (v is null)
        {
            return Error(401, "unauthorized", "sign in as a user");
        }

        var (version, ids) = _home.AnimeIdsOf(v.User);
        var etag = "\"" + version + "\"";
        Response.Headers.ETag = etag;
        Response.Headers.CacheControl = "private, max-age=600";
        if (Request.Headers.IfNoneMatch.Any(h => h == etag || h == version))
        {
            return StatusCode(304);
        }

        return Ok(new { version, ids });
    }

    private static bool Cards(string? fields) => (fields ?? string.Empty).Split(',').Any(f => f.Trim().Equals("card", StringComparison.OrdinalIgnoreCase));
}
