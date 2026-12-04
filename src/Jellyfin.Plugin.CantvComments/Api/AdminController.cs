using System.Globalization;
using Jellyfin.Plugin.CantvComments.Data;
using Jellyfin.Plugin.CantvComments.Services;
using MediaBrowser.Common.Api;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.CantvComments.Api;

public sealed class ResolveRequest
{
    /// <summary>dismiss | delete_comment | ban_user</summary>
    public string Action { get; set; } = "dismiss";

    /// <summary>24h | 7d | permanent</summary>
    public string? BanDuration { get; set; }

    public string? Reason { get; set; }
}

public sealed class BanRequest
{
    public string? Duration { get; set; }

    public string? Reason { get; set; }
}

[ApiController]
[Authorize(Policy = Policies.RequiresElevation)]
[Route("cantv/comments/admin")]
public sealed class AdminController : CantvControllerBase
{
    private readonly Store _store;
    private readonly ViewerFactory _viewers;
    private readonly IUserManager _users;

    public AdminController(Store store, ViewerFactory viewers, IUserManager users)
    {
        _store = store;
        _viewers = viewers;
        _users = users;
    }

    private object CommentSummary(long id)
    {
        var c = _store.GetComment(id);
        return c is null
            ? new { id, missing = true }
            : new
            {
                id = c.Id,
                mediaKey = c.MediaKey,
                episodeKey = c.EpisodeKey,
                userId = c.UserId,
                username = _viewers.NameOf(c.UserId),
                body = c.Body,
                isNsfw = c.IsNsfw,
                isSpoiler = c.IsSpoiler,
                createdAt = c.CreatedAt,
                deleted = c.DeletedAt is not null,
            };
    }

    [HttpGet("reports")]
    public ActionResult Reports([FromQuery] string? status) => Run(_viewers, _ =>
        _store.ListReports(status != "resolved", 200).Select(r => new
        {
            id = r.Id,
            reason = r.Reason,
            detail = r.Detail,
            createdAt = r.CreatedAt,
            resolvedAt = r.ResolvedAt,
            resolution = r.Resolution,
            reporter = _viewers.NameOf(r.ReporterId),
            comment = CommentSummary(r.CommentId),
        }).ToList());

    private static DateTime? Expiry(string? duration) => duration switch
    {
        "24h" => DateTime.UtcNow.AddHours(24),
        "7d" => DateTime.UtcNow.AddDays(7),
        _ => null,
    };

    [HttpPost("reports/{id:long}/resolve")]
    public ActionResult Resolve([FromRoute] long id, [FromBody] ResolveRequest body) => Run(_viewers, v =>
    {
        var report = _store.GetReport(id) ?? throw new ApiException(404, "not_found", "no such report");
        var comment = _store.GetComment(report.CommentId);
        switch (body.Action)
        {
            case "dismiss":
                break;
            case "delete_comment":
                _store.SoftDelete(report.CommentId, v.Id);
                _store.Log(v.Id, "delete_comment", report.CommentId.ToString(CultureInfo.InvariantCulture), "report " + id);
                break;
            case "ban_user":
                if (comment is null)
                {
                    throw new ApiException(404, "not_found", "comment gone");
                }

                _store.Ban(comment.UserId, v.Id, body.Reason, Expiry(body.BanDuration));
                _store.SoftDelete(report.CommentId, v.Id);
                _store.Log(v.Id, "ban_user", comment.UserId, body.BanDuration ?? "permanent");
                break;
            default:
                throw new ApiException(400, "validation", "action must be dismiss, delete_comment or ban_user");
        }

        _store.ResolveReportsForComment(report.CommentId, v.Id, body.Action == "dismiss" ? "dismissed" : body.Action == "ban_user" ? "banned_user" : "deleted_comment");
        return new { ok = true };
    });

    [HttpPost("users/{userId}/ban")]
    public ActionResult Ban([FromRoute] string userId, [FromBody] BanRequest body) => Run(_viewers, v =>
    {
        var u = _viewers.UserOf(userId) ?? throw new ApiException(404, "not_found", "no such user");
        _store.Ban(Viewer.IdOf(u.Id), v.Id, body.Reason, Expiry(body.Duration));
        _store.Log(v.Id, "ban_user", Viewer.IdOf(u.Id), body.Duration ?? "permanent");
        return new { ok = true };
    });

    [HttpDelete("users/{userId}/ban")]
    public ActionResult Unban([FromRoute] string userId) => Run(_viewers, v =>
    {
        var u = _viewers.UserOf(userId) ?? throw new ApiException(404, "not_found", "no such user");
        _store.Unban(Viewer.IdOf(u.Id));
        _store.Log(v.Id, "unban_user", Viewer.IdOf(u.Id), null);
        return new { ok = true };
    });

    /// <summary>All users with their comment-related status (restricted, read-only, banned, image embeds).</summary>
    [HttpGet("users")]
    public ActionResult Users() => Run(_viewers, _ => _users.GetUsers().Select(u =>
    {
        var v = _viewers.For(u);
        return new
        {
            userId = v.Id,
            username = u.Username,
            isAdmin = v.IsAdmin,
            isRestricted = v.IsRestricted,
            isReadOnly = v.IsReadOnly,
            ban = v.Ban is null ? null : new { reason = v.Ban.Reason, expiresAt = v.Ban.ExpiresAt },
            embedImages = v.EmbedImages,
            embedAdminAllow = v.Prefs.EmbedAdminAllow,
        };
    }).OrderBy(u => u.username, StringComparer.OrdinalIgnoreCase).ToList());

    /// <summary>Restricted accounts: only the admin decides whether image links render as images.</summary>
    [HttpPut("users/{userId}/embed")]
    public ActionResult SetEmbed([FromRoute] string userId, [FromQuery] bool allow) => Run(_viewers, v =>
    {
        var u = _viewers.UserOf(userId) ?? throw new ApiException(404, "not_found", "no such user");
        var id = Viewer.IdOf(u.Id);
        var prefs = _store.GetPrefs(id);
        _store.SavePrefs(id, prefs with { EmbedAdminAllow = allow });
        _store.Log(v.Id, allow ? "embed_allow" : "embed_deny", id, null);
        return new { ok = true };
    });

    [HttpGet("search")]
    public ActionResult Search([FromQuery] string? q) => Run(_viewers, _ =>
    {
        if (string.IsNullOrWhiteSpace(q) || q.Trim().Length < 2)
        {
            throw new ApiException(400, "validation", "search for at least 2 characters");
        }

        return _store.Search(q.Trim(), 100).Select(c => CommentSummary(c.Id)).ToList();
    });
}
