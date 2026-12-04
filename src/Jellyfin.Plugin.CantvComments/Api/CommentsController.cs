using Jellyfin.Plugin.CantvComments.Data;
using Jellyfin.Plugin.CantvComments.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.CantvComments.Api;

[ApiController]
[Authorize]
[Route("cantv/comments")]
public sealed class CommentsController : CantvControllerBase
{
    private readonly CommentService _svc;
    private readonly ViewerFactory _viewers;
    private readonly Store _store;
    private readonly MediaBrowser.Controller.Library.IUserManager _users;

    public CommentsController(CommentService svc, ViewerFactory viewers, Store store, MediaBrowser.Controller.Library.IUserManager users)
    {
        _users = users;
        _svc = svc;
        _viewers = viewers;
        _store = store;
    }

    /// <summary>The caller's identity, permissions and settings (the widget's bootstrap call).</summary>
    [HttpGet("me")]
    public ActionResult Me() => Run(_viewers, v => MeOf(v));

    private static MeDto MeOf(Viewer v)
    {
        var cfg = Plugin.Instance!.Configuration;
        var p = v.Prefs;
        var locked = new List<string>();
        if (v.IsRestricted)
        {
            locked.Add("nsfwMode");
            locked.Add("embedImages");
        }

        return new MeDto
        {
            UserId = v.Id,
            Username = v.User.Username,
            IsAdmin = v.IsAdmin,
            IsRestricted = v.IsRestricted,
            IsReadOnly = v.IsReadOnly,
            CanWrite = v.CanWrite,
            Ban = v.Ban is null ? null : new { reason = v.Ban.Reason, expiresAt = v.Ban.ExpiresAt },
            LockedPrefs = locked,
            Prefs = new PrefsDto
            {
                NsfwMode = v.NsfwMode,
                EmbedImages = v.EmbedImages,
                BelowSeekbar = p.BelowSeekbar,
                ProfilePrivate = p.ProfilePrivate,
                HideHistory = p.HideHistory,
                HideNowWatching = p.HideNowWatching,
                HideBingeing = p.HideBingeing,
                HideStats = p.HideStats,
                HideRatings = p.HideRatings,
                HideTaste = p.HideTaste,
                HideComments = p.HideComments,
                HideFavorites = p.HideFavorites,
                HideSyncPlay = p.HideSyncPlay,
                BlockInvites = p.BlockInvites,
                HideSeekbar = p.HideSeekbar,
            },
            EmbedMode = cfg.EmbedMode,
            EmbedAllowlist = cfg.EmbedAllowlist,
            ReactionSet = CommentService.ReactionSet,
            MaxBodyLength = cfg.MaxBodyLength,
            Version = Plugin.Instance.Version.ToString(),
            Features = ["leadIn", "clipMaster", "hlsPublic", "codecFilter", "hlsStart", "trailerCrop", "promos", "schedule", "badges", "badgeStyle", "libraryClips", "startOverride", "badgeForViewer", "home", "tabs", "requestedBadge", "blocks", "episodeClips", "excludeAnime", "genreTabs", "savedSlides", "seenMovies", .. (DownloadService.Enabled ? new[] { "download" } : Array.Empty<string>()), .. (HandoffService.Enabled ? new[] { "handoff" } : Array.Empty<string>()), .. (HandoffService.LinksEnabled ? new[] { "signinLinks" } : Array.Empty<string>()), .. (HandoffService.StartEnabled ? new[] { "handoffStart" } : Array.Empty<string>())],
        };
    }

    [HttpPut("me/prefs")]
    public ActionResult SavePrefs([FromBody] PrefsDto body) => Run(_viewers, v =>
    {
        var mode = body.NsfwMode is "hide" or "blur" or "show" ? body.NsfwMode : throw new ApiException(400, "validation", "nsfwMode must be hide, blur or show");
        var old = v.Prefs;
        _store.SavePrefs(v.Id, old with
        {
            // Restricted accounts: NSFW is always hidden and embeds are admin-controlled, so those two are ignored.
            NsfwMode = v.IsRestricted ? old.NsfwMode : mode,
            EmbedImages = v.IsRestricted ? old.EmbedImages : body.EmbedImages,
            BelowSeekbar = body.BelowSeekbar,
            ProfilePrivate = body.ProfilePrivate,
            HideHistory = body.HideHistory,
            HideNowWatching = body.HideNowWatching,
            HideBingeing = body.HideBingeing,
            HideStats = body.HideStats,
            HideRatings = body.HideRatings,
            HideTaste = body.HideTaste,
            HideComments = body.HideComments,
            HideFavorites = body.HideFavorites,
            HideSyncPlay = body.HideSyncPlay,
            BlockInvites = body.BlockInvites,
            HideSeekbar = body.HideSeekbar,
        });
        return MeOf(_viewers.For(v.User));
    });

    [HttpGet("thread/{mediaKey}")]
    public ActionResult Thread(
        [FromRoute] string mediaKey,
        [FromQuery] string? episode,
        [FromQuery] string? sort,
        [FromQuery] string? cursor,
        [FromQuery] int? limit,
        [FromQuery] long? positionTicks)
        => Run(_viewers, v => _svc.GetThread(v, mediaKey, episode, sort, cursor, limit, positionTicks));

    [HttpGet("thread/{mediaKey}/episodes")]
    public ActionResult Episodes([FromRoute] string mediaKey) => Run(_viewers, _ => _svc.Episodes(mediaKey));

    [HttpPost("thread/{mediaKey}")]
    public ActionResult Post([FromRoute] string mediaKey, [FromBody] PostCommentRequest body)
        => Run(_viewers, v => _svc.Post(v, mediaKey, body));

    [HttpGet("{id:long}")]
    public ActionResult Get([FromRoute] long id) => Run(_viewers, v => _svc.GetOne(v, id));

    [HttpPatch("{id:long}")]
    public ActionResult Edit([FromRoute] long id, [FromBody] EditCommentRequest body) => Run(_viewers, v => _svc.Edit(v, id, body));

    [HttpDelete("{id:long}")]
    public ActionResult Delete([FromRoute] long id) => Run(_viewers, v =>
    {
        _svc.Delete(v, id);
        return null;
    });

    [HttpGet("{id:long}/history")]
    public ActionResult History([FromRoute] long id) => Run(_viewers, v => _svc.History(v, id));

    [HttpPost("{id:long}/reveal")]
    public ActionResult Reveal([FromRoute] long id) => Run(_viewers, v => _svc.Reveal(v, id));

    [HttpPut("{id:long}/react")]
    public ActionResult React([FromRoute] long id, [FromBody] ReactRequest body) => Run(_viewers, v => _svc.React(v, id, body.Emoji));

    /// <summary>Like (1), dislike (-1) or clear (0). Counts are public.</summary>
    [HttpPut("{id:long}/vote")]
    public ActionResult Vote([FromRoute] long id, [FromBody] VoteRequest body) => Run(_viewers, v => _svc.Vote(v, id, body.Value));

    [HttpDelete("{id:long}/react")]
    public ActionResult Unreact([FromRoute] long id) => Run(_viewers, v => _svc.React(v, id, null));

    [HttpPost("{id:long}/report")]
    public ActionResult Report([FromRoute] long id, [FromBody] ReportRequest body) => Run(_viewers, v =>
    {
        _svc.Report(v, id, body);
        return null;
    });

    /// <summary>Admin: pin (listed first) or unpin a top-level comment.</summary>
    [HttpPut("{id:long}/pin")]
    public ActionResult SetPin([FromRoute] long id, [FromQuery] bool value = true) => Run(_viewers, v => _svc.SetPinned(v, id, value));

    /// <summary>Admin: set or clear the NSFW flag on anyone's comment.</summary>
    [HttpPut("{id:long}/nsfw")]
    public ActionResult SetNsfw([FromRoute] long id, [FromQuery] bool value = true) => Run(_viewers, v => _svc.SetNsfwByAdmin(v, id, value));

    /// <summary>Comment counts for card badges: ?keys=movie:tmdb:1,series:tmdb:2 (NSFW not counted).</summary>
    [HttpGet("counts")]
    public ActionResult Counts([FromQuery] string? keys) => Run(_viewers, v =>
    {
        var list = (keys ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Take(200)
            .Select(k => Keys.CantvKey.TryParse(k, out var p) ? p.ThreadKey.ToString() : null)
            .Where(k => k is not null)
            .Cast<string>()
            .Distinct()
            .ToList();
        return _store.CountByMediaKeys(list, v.Blocked.Value);
    });

    /// <summary>People the viewer blocked (0.5.31, feature `blocks`): [{userId, username, at}], newest first.</summary>
    [HttpGet("me/blocks")]
    public ActionResult Blocks() => Run(_viewers, v => _store.BlocksOf(v.Id).Select(b => new { userId = b.UserId, username = _viewers.NameOf(b.UserId), at = b.At }).ToList());

    /// <summary>Block someone: their comments and replies disappear for the viewer only; they are never told. 204.</summary>
    [HttpPut("me/blocks/{userId}")]
    public ActionResult Block([FromRoute] string userId) => Run(_viewers, v =>
    {
        if (!Guid.TryParse(userId, out var g) || _users.GetUserById(g) is null)
        {
            throw new ApiException(404, "not_found", "no such user");
        }

        var id = g.ToString("N");
        if (id == v.Id)
        {
            throw new ApiException(400, "validation", "you can't block yourself");
        }

        _store.Block(v.Id, id);
        return null;
    });

    /// <summary>Unblock someone. 204 (also when they weren't blocked).</summary>
    [HttpDelete("me/blocks/{userId}")]
    public ActionResult Unblock([FromRoute] string userId) => Run(_viewers, v =>
    {
        if (Guid.TryParse(userId, out var g))
        {
            _store.Unblock(v.Id, g.ToString("N"));
        }

        return null;
    });
}
