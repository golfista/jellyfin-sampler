using Jellyfin.Plugin.CantvComments.Data;
using Jellyfin.Plugin.CantvComments.Services;
using MediaBrowser.Common.Api;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.CantvComments.Api;

/// <summary>The dashboard page's admin routes (0.5.0): promotions, groups, everyone's taste. Jellyfin administrators only.</summary>
[ApiController]
[Authorize(Policy = Policies.RequiresElevation)]
[Route("cantv/admin")]
public sealed class AdminPageController : CantvControllerBase
{
    private readonly AdminService _admin;
    private readonly ViewerFactory _viewers;
    private readonly Store _store;
    private readonly IUserManager _users;

    public AdminPageController(AdminService admin, ViewerFactory viewers, Store store, IUserManager users)
    {
        _admin = admin;
        _viewers = viewers;
        _store = store;
        _users = users;
    }

    private Jellyfin.Database.Implementations.Entities.User Target(string userId)
        => Guid.TryParse(userId, out var g) ? _users.GetUserById(g) ?? throw new ApiException(404, "not_found", "no such user")
            : throw new ApiException(404, "not_found", "no such user");

    // ---- titles (for the promotion picker)

    [HttpGet("titles")]
    public ActionResult Titles([FromQuery] string? q) => Run(_viewers, _ => _admin.TitleSearch(q ?? string.Empty));

    // ---- promotions

    [HttpGet("promos")]
    public ActionResult Promos() => Run(_viewers, _ => _admin.PromoAdminList());

    [HttpPost("promos")]
    public ActionResult CreatePromo([FromBody] PromoRequest body) => Run(_viewers, v => new { id = _admin.SavePromo(v, 0, body) });

    [HttpPut("promos/{id:long}")]
    public ActionResult UpdatePromo([FromRoute] long id, [FromBody] PromoRequest body) => Run(_viewers, v => new { id = _admin.SavePromo(v, id, body) });

    [HttpDelete("promos/{id:long}")]
    public ActionResult DeletePromo([FromRoute] long id) => Run(_viewers, v =>
    {
        _admin.DeletePromo(v, id);
        return null;
    });

    /// <summary>Preview: what one person's Home banner would lead with right now.</summary>
    [HttpGet("promos/preview/{userId}")]
    public ActionResult PreviewPromos([FromRoute] string userId) => Run(_viewers, _ => _admin.PromosFor(_viewers.For(Target(userId))));

    // ---- groups

    [HttpGet("groups")]
    public ActionResult Groups() => Run(_viewers, _ => _store.Groups().Select(g => new { id = g.Id, name = g.Name, members = g.Members, createdAt = g.CreatedAt }));

    [HttpPost("groups")]
    public ActionResult CreateGroup([FromBody] GroupRequest body) => Run(_viewers, v => new { id = _admin.SaveGroup(v, null, body.Name, body.Members) });

    [HttpPut("groups/{id:long}")]
    public ActionResult UpdateGroup([FromRoute] long id, [FromBody] GroupRequest body) => Run(_viewers, v => new { id = _admin.SaveGroup(v, id, body.Name, body.Members) });

    [HttpDelete("groups/{id:long}")]
    public ActionResult DeleteGroup([FromRoute] long id) => Run(_viewers, v =>
    {
        _admin.DeleteGroup(v, id);
        return null;
    });

    // ---- everyone's taste (admins only; edits are logged and not shown to the person)

    [HttpGet("taste/users")]
    public ActionResult TasteUsers() => Run(_viewers, _ => _admin.UsersList());

    [HttpGet("taste/users/{userId}")]
    public ActionResult TasteUser([FromRoute] string userId) => Run(_viewers, _ => _admin.TasteOf(Target(userId)));

    [HttpPut("taste/users/{userId}/ratings/{mediaKey}")]
    public ActionResult SetRating([FromRoute] string userId, [FromRoute] string mediaKey, [FromBody] TasteEditRequest body) => Run(_viewers, v =>
    {
        _admin.SetRating(v, Target(userId), mediaKey, body.Value);
        return null;
    });

    [HttpDelete("taste/users/{userId}/ratings/{mediaKey}")]
    public ActionResult DeleteRating([FromRoute] string userId, [FromRoute] string mediaKey) => Run(_viewers, v =>
    {
        _admin.SetRating(v, Target(userId), mediaKey, null);
        return null;
    });

    [HttpPut("taste/users/{userId}/notinterested/{mediaKey}")]
    public ActionResult SetNotInterested([FromRoute] string userId, [FromRoute] string mediaKey) => Run(_viewers, v =>
    {
        _admin.SetNotInterested(v, Target(userId), mediaKey, true);
        return null;
    });

    [HttpDelete("taste/users/{userId}/notinterested/{mediaKey}")]
    public ActionResult ClearNotInterested([FromRoute] string userId, [FromRoute] string mediaKey) => Run(_viewers, v =>
    {
        _admin.SetNotInterested(v, Target(userId), mediaKey, false);
        return null;
    });

    [HttpPut("taste/users/{userId}/favorites/{itemId}")]
    public ActionResult SetFavorite([FromRoute] string userId, [FromRoute] Guid itemId) => Run(_viewers, v =>
    {
        _admin.SetFavorite(v, Target(userId), itemId, true);
        return null;
    });

    [HttpDelete("taste/users/{userId}/favorites/{itemId}")]
    public ActionResult ClearFavorite([FromRoute] string userId, [FromRoute] Guid itemId) => Run(_viewers, v =>
    {
        _admin.SetFavorite(v, Target(userId), itemId, false);
        return null;
    });

    // ---- log

    [HttpGet("log")]
    public ActionResult Log([FromQuery] int limit = 200) => Run(_viewers, _ => _store.LogEntries(null, Math.Clamp(limit, 1, 1000))
        .Select(l => new { at = l.At, admin = _viewers.NameOf(l.ActorId), action = l.Action, target = l.Target, detail = l.Detail }));
}

/// <summary>Your own Home promotions: "Recommended by admins" picks aimed at you, and new episodes/seasons of shows you watch.</summary>
[ApiController]
[Authorize]
[Route("cantv/promos")]
public sealed class PromosController : CantvControllerBase
{
    private readonly AdminService _admin;
    private readonly ViewerFactory _viewers;

    public PromosController(AdminService admin, ViewerFactory viewers)
    {
        _admin = admin;
        _viewers = viewers;
    }

    [HttpGet("me")]
    public ActionResult Me() => Run(_viewers, v => new { promos = _admin.PromosFor(v) });
}
