using Jellyfin.Plugin.CantvComments.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.CantvComments.Api;

/// <summary>Server-side download conversions (feature `download`, 0.5.41; see DownloadService). Every job is its owner's only.</summary>
[ApiController]
[Authorize]
[Route("cantv/download")]
public sealed class DownloadController : CantvControllerBase
{
    private readonly DownloadService _downloads;
    private readonly ViewerFactory _viewers;

    public DownloadController(DownloadService downloads, ViewerFactory viewers)
    {
        _downloads = downloads;
        _viewers = viewers;
    }

    /// <summary>Encoders, HDR, limits and whether this person may download / convert.</summary>
    [HttpGet("options")]
    public async Task<ActionResult> Options()
    {
        var v = _viewers.From(User);
        return v is null ? Error(401, "unauthorized", "sign in as a user") : Json(await _downloads.Options(v.User).ConfigureAwait(false));
    }

    /// <summary>Starts (queues) a conversion: 202 with the job.</summary>
    [HttpPost]
    public async Task<ActionResult> Create([FromBody] DownloadService.Request? body)
    {
        var v = _viewers.From(User);
        if (v is null)
        {
            return Error(401, "unauthorized", "sign in as a user");
        }

        try
        {
            return Json(await _downloads.Create(v.User, body ?? new DownloadService.Request()).ConfigureAwait(false), 202);
        }
        catch (ApiException e)
        {
            return Error(e.Status, e.Code, e.Message);
        }
    }

    /// <summary>The caller's jobs (after an app restart).</summary>
    [HttpGet]
    public ActionResult Mine() => Run(_viewers, v => new { jobs = _downloads.Mine(v.User) });

    [HttpGet("{id}")]
    public ActionResult Status([FromRoute] string id) => Run(_viewers, v => _downloads.Status(v.User, id));

    [HttpDelete("{id}")]
    public ActionResult Cancel([FromRoute] string id) => Run(_viewers, v =>
    {
        _downloads.Delete(v.User, id);
        return null;
    });

    /// <summary>The finished file, with Range (resume) and a real Content-Length.</summary>
    [HttpGet("{id}/file")]
    [HttpHead("{id}/file")]
    public ActionResult File([FromRoute] string id)
    {
        var v = _viewers.From(User);
        if (v is null)
        {
            return Error(401, "unauthorized", "sign in as a user");
        }

        try
        {
            var (path, type, name) = _downloads.File_(v.User, id);
            Response.Headers.CacheControl = "no-store";
            return PhysicalFile(path, type, name, enableRangeProcessing: true);
        }
        catch (ApiException e)
        {
            return Error(e.Status, e.Code, e.Message);
        }
    }
}
