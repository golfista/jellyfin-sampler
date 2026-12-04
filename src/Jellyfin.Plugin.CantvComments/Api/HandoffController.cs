using Jellyfin.Plugin.CantvComments.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.CantvComments.Api;

/// <summary>One-time sign-in tickets for Selfish (features `handoff`, `handoffStart`, `signinLinks`; see HandoffService). Tickets
/// travel in POST bodies, in selfish:// links, or in the #fragment of the https landing page, never in a URL path or query
/// that nginx or Jellyfin would log. The VPS location for /cantv/handoff and /cantv/link has access_log off.</summary>
[ApiController]
[Route("cantv/handoff")]
public sealed class HandoffController : CantvControllerBase
{
    private readonly HandoffService _handoff;
    private readonly ViewerFactory _viewers;

    public HandoffController(HandoffService handoff, ViewerFactory viewers)
    {
        _handoff = handoff;
        _viewers = viewers;
    }

    public sealed class CreateBody
    {
        public string? ItemId { get; set; }

        /// <summary>Continue in browser: base64url(SHA-256(verifier)) from the app's start URL.</summary>
        public string? Challenge { get; set; }

        /// <summary>Continue in browser: the app's nonce, echoed in the link and by handoff/info.</summary>
        public string? Nonce { get; set; }
    }

    public sealed class TicketBody
    {
        public string? Ticket { get; set; }

        public string? Code { get; set; }

        /// <summary>The PKCE verifier, required for tickets made by Continue in browser.</summary>
        public string? Verifier { get; set; }
    }

    /// <summary>A ticket for the signed-in viewer: {ticket, expiresIn, link}.</summary>
    [HttpPost]
    [Authorize]
    public ActionResult Create([FromBody] CreateBody? body)
        => Run(_viewers, v => _handoff.Create(v, body?.ItemId, ServerUrl(), body?.Challenge, body?.Nonce));

    /// <summary>Continue in browser, step 1 (opened by the app; no sign-in needed). Checks the parameters and hands them to the
    /// web client, which knows who is signed in (Jellyfin web keeps its token in localStorage, not a cookie). There's no
    /// return parameter on purpose: the web only ever redirects to selfish://open.</summary>
    [HttpGet("start")]
    [AllowAnonymous]
    public ActionResult Start([FromQuery] string? device, [FromQuery] string? nonce, [FromQuery] string? challenge)
    {
        Response.Headers.CacheControl = "no-store";
        Response.Headers["Referrer-Policy"] = "no-referrer";
        if (!HandoffService.StartEnabled)
        {
            return Page(404, "Continue in browser is turned off on this server.");
        }

        try
        {
            HandoffService.CheckStart(challenge, nonce);
        }
        catch (ApiException e)
        {
            return Page(400, "This sign-in request isn't valid (" + e.Code + "). Start again from the app.");
        }

        var name = (device ?? string.Empty).Trim();
        name = name[..Math.Min(64, name.Length)];
        var q = "cantvHandoffStart=1&challenge=" + challenge + (nonce is null ? string.Empty : "&nonce=" + nonce) + "&device=" + Uri.EscapeDataString(name);
        return Redirect(Request.PathBase.Value + "/web/#/home?" + q);
    }

    /// <summary>Who a ticket is for: {userId, userName, serverId, serverName, kind, nonce, needsVerifier, expiresIn}.</summary>
    [HttpPost("info")]
    [AllowAnonymous]
    public ActionResult Info([FromBody] TicketBody? body)
    {
        try
        {
            return Json(_handoff.Info(body?.Ticket, Ip()));
        }
        catch (ApiException e)
        {
            return Error(e.Status, e.Code, e.Message);
        }
    }

    /// <summary>Authorizes the app's Quick Connect code for the ticket's user and uses the ticket up. 204 on success.</summary>
    [HttpPost("approve")]
    [AllowAnonymous]
    public async Task<ActionResult> Approve([FromBody] TicketBody? body)
    {
        try
        {
            await _handoff.Approve(body?.Ticket, body?.Code, body?.Verifier, Ip()).ConfigureAwait(false);
            return NoContent();
        }
        catch (ApiException e)
        {
            return Error(e.Status, e.Code, e.Message);
        }
    }

    /// <summary>Sign-in links: after signing in, the app calls this with its NEW session so the person sees which device used
    /// the link and can sign it out. Device id/name come from the app's own Jellyfin authorization, not the body.</summary>
    [HttpPost("linked")]
    [Authorize]
    public ActionResult Linked([FromBody] TicketBody? body)
        => Run(_viewers, v => _handoff.Linked(v, body?.Ticket, Claim("Jellyfin-DeviceId"), Claim("Jellyfin-Device")));

    /// <summary>"Sign in another device": a new link {id, ticket, expiresIn, expiresAt, link, webLink}.</summary>
    [HttpPost("links")]
    [Authorize]
    public ActionResult CreateLink() => Run(_viewers, v => _handoff.CreateLink(v, ServerUrl()));

    /// <summary>The caller's own links: [{id, createdAt, expiresAt, state open|used|signedOut, usedAt, device, canSignOut}].</summary>
    [HttpGet("links")]
    [Authorize]
    public ActionResult Links() => Run(_viewers, v => _handoff.Links(v));

    /// <summary>Cancels every open link of the caller.</summary>
    [HttpDelete("links")]
    [Authorize]
    public ActionResult RevokeAll() => Run(_viewers, v => _handoff.Revoke(v, null));

    /// <summary>Cancels one link (or hides a used one).</summary>
    [HttpDelete("links/{id}")]
    [Authorize]
    public ActionResult Revoke([FromRoute] string id) => Run(_viewers, v => _handoff.Revoke(v, id));

    /// <summary>Signs out the device that used this link (Jellyfin's own logout for that device of the caller).</summary>
    [HttpPost("links/{id}/signout")]
    [Authorize]
    public async Task<ActionResult> SignOut([FromRoute] string id)
    {
        var v = _viewers.From(User);
        if (v is null)
        {
            return Error(401, "unauthorized", "sign in as a user");
        }

        try
        {
            return Json(await _handoff.SignOut(v, id).ConfigureAwait(false));
        }
        catch (ApiException e)
        {
            return Error(e.Status, e.Code, e.Message);
        }
    }

    private string? Claim(string type) => User.Claims.FirstOrDefault(c => c.Type.Equals(type, StringComparison.OrdinalIgnoreCase))?.Value;

    private string Ip() => HttpContext.Connection.RemoteIpAddress?.ToString() ?? "?";

    private ContentResult Page(int status, string text) => new()
    {
        StatusCode = status,
        ContentType = "text/html; charset=utf-8",
        Content = "<!doctype html><meta charset=utf-8><meta name=viewport content=\"width=device-width,initial-scale=1\"><title>Selfish</title>"
            + "<body style=\"font-family:system-ui,sans-serif;background:#101010;color:#eee;padding:2em;max-width:34em;margin:auto\"><p>"
            + System.Net.WebUtility.HtmlEncode(text) + "</p></body>",
    };

    /// <summary>The address the browser used (scheme from X-Forwarded-Proto behind the VPS), plus Jellyfin's base path.</summary>
    private string ServerUrl()
    {
        var proto = Request.Headers["X-Forwarded-Proto"].FirstOrDefault() ?? Request.Scheme;
        var host = Request.Headers["X-Forwarded-Host"].FirstOrDefault() ?? Request.Host.Value;
        return proto + "://" + host + Request.PathBase.Value;
    }
}
