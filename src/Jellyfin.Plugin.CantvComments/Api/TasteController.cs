using Jellyfin.Plugin.CantvComments.Data;
using Jellyfin.Plugin.CantvComments.Services;
using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.CantvComments.Api;

/// <summary>Your own taste signals (private), and "Not interested".</summary>
[ApiController]
[Authorize]
[Route("cantv/taste")]
public sealed class TasteController : CantvControllerBase
{
    private readonly TasteService _taste;
    private readonly ViewerFactory _viewers;
    private readonly SeenService _seen;
    private readonly MediaBrowser.Controller.Library.ILibraryManager _library;

    public TasteController(TasteService taste, ViewerFactory viewers, SeenService seen, MediaBrowser.Controller.Library.ILibraryManager library)
    {
        _taste = taste;
        _viewers = viewers;
        _seen = seen;
        _library = library;
    }

    /// <summary>
    /// 0.5.39: which of these movies the caller has seen before (a rewatch vs a first watch). Only the caller's own data;
    /// never an admin view. ids = movie item ids (max 200); other types are left out. seeded=false until their list exists.
    /// </summary>
    [HttpGet("seen")]
    public ActionResult Seen([FromQuery] string? ids) => Run(_viewers, v =>
    {
        var set = _seen.SeenFor(v.User.Id);
        var map = new Dictionary<string, bool>();
        foreach (var s in (ids ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(200))
        {
            if (Guid.TryParse(s, out var g) && _library.GetItemById(g) is { } item && item.IsVisible(v.User) && _seen.KeyOf(item) is { } k)
            {
                map[g.ToString("N")] = set is not null && set.Contains(k);
            }
        }

        return new { seeded = set is not null, seen = map };
    });

    /// <summary>Only ever the caller's own data: titles to keep out of their recommendations.</summary>
    [HttpGet("me")]
    public ActionResult Me() => Run(_viewers, v => new { avoid = _taste.Avoid(v.Id) });

    [HttpPut("notinterested/{mediaKey}")]
    public ActionResult NotInterested([FromRoute] string mediaKey)
        => Run(_viewers, v => new { notInterested = _taste.SetNotInterested(v, mediaKey, true) });

    [HttpDelete("notinterested/{mediaKey}")]
    public ActionResult Interested([FromRoute] string mediaKey)
        => Run(_viewers, v => new { notInterested = _taste.SetNotInterested(v, mediaKey, false) });
}

/// <summary>For server-side jobs (Discover) with the admin API key. Never exposed to other users.</summary>
[ApiController]
[Authorize(Policy = Policies.RequiresElevation)]
[Route("cantv/taste/admin")]
public sealed class TasteAdminController : CantvControllerBase
{
    private readonly TasteService _taste;
    private readonly Store _store;

    public TasteAdminController(TasteService taste, Store store)
    {
        _taste = taste;
        _store = store;
    }

    /// <summary>Users whose ratings / "Not interested" changed after `since` (ISO 8601 UTC). Poll this to recompute fast.</summary>
    [HttpGet("changes")]
    public ActionResult Changes([FromQuery] string? since)
        => Json(new
        {
            now = Store.Now(),
            changes = _store.TasteChangedSince(since ?? string.Empty).Select(c => new { userId = c.UserId, changedAt = c.ChangedAt }),
        });

    [HttpGet("users/{userId}")]
    public ActionResult User_([FromRoute] string userId)
        => Json(_taste.Signals(userId.Replace("-", string.Empty, StringComparison.Ordinal).ToLowerInvariant()));
}
