using Jellyfin.Plugin.CantvComments.Services;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.CantvComments.Api;

/// <summary>
/// Preview files for players that can't send a token (a &lt;video src&gt;, the tvOS Top Shelf), 0.5.16:
///
///   /cantv/clips/file/&lt;extraId&gt;/&lt;version&gt;.mp4   a hand-dropped clip, from its file or the plugin's MP4 copy
///   /cantv/clips/store/&lt;path&gt;                      the preview store, only when it isn't Jellyfin's /web/trailers
///
/// Only files that pass every hand-added-preview rule are served (never an arbitrary item), with byte ranges. The version
/// is the file's mtime, in the path, so the VPS can cache by path.
/// </summary>
[ApiController]
[AllowAnonymous]
[Route("cantv/clips")]
public sealed class ClipFileController : CantvControllerBase
{
    private readonly ILibraryManager _library;
    private readonly ClipService _clips;

    public ClipFileController(ILibraryManager library, ClipService clips)
    {
        _library = library;
        _clips = clips;
    }

    [HttpGet("file/{id}/{ver}.mp4")]
    [HttpHead("file/{id}/{ver}.mp4")]
    public ActionResult ClipFile([FromRoute] string id, [FromRoute] string ver)
    {
        if (!Guid.TryParse(id, out var extraId) || _library.GetItemById(extraId) is not { } extra || extra.OwnerId == Guid.Empty
            || (_library.GetItemById(extra.OwnerId) is MediaBrowser.Controller.Entities.TV.Season sea ? sea.Series : _library.GetItemById(extra.OwnerId))
                is not ({ } title and (Movie or Series)))
        {
            return Error(404, "not_found", "no such preview");
        }

        var clip = _clips.ClipsOf(title).FirstOrDefault(c => c.Id == extraId);
        if (clip is null || ClipService.WebHls(ClipService.StoreKey(title), extraId) is not null
            || _clips.AutoOf(title, clip) is not { State: ClipService.AutoState.Direct or ClipService.AutoState.Ready, File: { } file })
        {
            return Error(404, "not_found", "no such preview");
        }

        // The version in the path changes whenever the file does, so this can be cached for good.
        Response.Headers.CacheControl = "public, max-age=2592000, immutable";
        return PhysicalFile(file, "video/mp4", enableRangeProcessing: true);
    }

    private static readonly Dictionary<string, string> StoreTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".mp4"] = "video/mp4",
        [".m4s"] = "video/iso.segment",
        [".txt"] = "text/plain; charset=utf-8",
        [".json"] = "application/json; charset=utf-8",
        [".jpg"] = "image/jpeg",
        [".png"] = "image/png",
    };

    [HttpGet("store/{**path}")]
    [HttpHead("store/{**path}")]
    public ActionResult StoreFile([FromRoute] string? path)
    {
        // The default store is Jellyfin's own /web/trailers (and the VPS cache); this route only serves another folder.
        path = (path ?? string.Empty).TrimStart('/');
        if (ClipService.TrailerDir == ClipService.DefaultTrailerDir || path.Length == 0 || path.Length > 400
            || path.Contains("..", StringComparison.Ordinal) || path.Contains('\\', StringComparison.Ordinal)
            || !StoreTypes.TryGetValue(System.IO.Path.GetExtension(path), out var type))
        {
            return Error(404, "not_found", "no such file");
        }

        var file = System.IO.Path.GetFullPath(System.IO.Path.Combine(ClipService.TrailerDir, path));
        if (!file.StartsWith(ClipService.TrailerDir + "/", StringComparison.Ordinal) || !System.IO.File.Exists(file))
        {
            return Error(404, "not_found", "no such file");
        }

        Response.Headers.CacheControl = path.EndsWith("index.json", StringComparison.Ordinal) ? "public, max-age=120" : "public, max-age=604800";
        return PhysicalFile(file, type, enableRangeProcessing: true);
    }
}
