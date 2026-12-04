using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Jellyfin.Data;
using Jellyfin.Data.Queries;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Devices;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.QuickConnect;
using MediaBrowser.Controller.Session;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.CantvComments.Services;

/// <summary>
/// One-time tickets that sign Selfish in as a person, by approving the APP'S OWN Quick Connect request in-process (exactly as the
/// dashboard's Quick Connect "Authorize" would). The app ends up with its own Jellyfin session for its own device; no Jellyfin
/// token ever goes into a link. Tickets are 128 random bits, bound to one user, memory only (gone on restart), never logged.
/// Three kinds:
/// <list type="bullet">
/// <item>"open" (0.5.27, feature `handoff`): the web's "Open in app"; 2 minutes. Owner: admin accounts behind <c>HandoffAllowAdmins</c>.</item>
/// <item>"start" (0.5.47, feature `handoffStart`): the app opened cantv/handoff/start with a PKCE challenge, the person confirmed
/// on the web; 2 minutes; redeeming needs the verifier, so a ticket caught by another app that claims selfish:// is useless (cantv.us).</item>
/// <item>"signin" (0.5.47, feature `signinLinks`): "Sign in another device"; 10 minutes, at most 3 open per person, revocable.
/// Once used, the entry stays 1 hour with used-at and the device the app reports (POST handoff/linked), so the person can
/// sign that device out. Owner (Dec 4 2026): every account and profile may make them, admins too.</item>
/// </list>
/// </summary>
public sealed class HandoffService
{
    public static readonly TimeSpan Life = TimeSpan.FromMinutes(2);
    public static readonly TimeSpan LinkLife = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan UsedKeep = TimeSpan.FromHours(1);
    private const int MaxAttempts = 3;
    private const int TicketsPerUser = 10;           // open/start, per 10 minutes
    private const int LinksPerUser = 10;             // signin links made, per hour
    private const int OpenLinksMax = 3;              // signin links open at once
    private const int CallsPerIp = 20;               // info + approve, per minute

    private static readonly Regex ChallengeRx = new("^[A-Za-z0-9_-]{43}$", RegexOptions.Compiled);
    private static readonly Regex VerifierRx = new("^[A-Za-z0-9._~-]{43,128}$", RegexOptions.Compiled);
    private static readonly Regex NonceRx = new("^[A-Za-z0-9_-]{16,128}$", RegexOptions.Compiled);

    private readonly IQuickConnect _quickConnect;
    private readonly IUserManager _users;
    private readonly IServerApplicationHost _host;
    private readonly IDeviceManager _devices;
    private readonly ISessionManager _sessions;
    private readonly ILogger<HandoffService> _log;
    private readonly ConcurrentDictionary<string, Ticket> _tickets = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<Guid, List<DateTime>> _made = new();
    private readonly ConcurrentDictionary<Guid, List<DateTime>> _linksMade = new();
    private readonly ConcurrentDictionary<string, List<DateTime>> _calls = new(StringComparer.Ordinal);

    public HandoffService(IQuickConnect quickConnect, IUserManager users, IServerApplicationHost host, IDeviceManager devices, ISessionManager sessions, ILogger<HandoffService> log)
    {
        _quickConnect = quickConnect;
        _users = users;
        _host = host;
        _devices = devices;
        _sessions = sessions;
        _log = log;
    }

    private sealed class Ticket
    {
        public required string Kind { get; init; }       // open | start | signin

        public required string Id { get; init; }         // public id for the list/revoke (not the ticket)

        public required Guid UserId { get; init; }

        public required DateTime Created { get; init; }

        public required DateTime Expires { get; init; }

        public string? Challenge { get; init; }

        public string? Nonce { get; init; }

        public int Attempts { get; set; }

        public DateTime? UsedAt { get; set; }

        /// <summary>The device(s) that signed in with this link: found server-side (created right after approve), so a link
        /// redeemed by someone who never reports back can still be signed out. (id, name)</summary>
        public List<(string Id, string? Name)> Devices { get; } = [];

        public bool SignedOut { get; set; }
    }

    public static bool Enabled => Plugin.Instance?.Configuration.HandoffEnabled ?? false;

    public static bool LinksEnabled => Plugin.Instance?.Configuration.SigninLinksEnabled ?? false;

    public static bool StartEnabled => Enabled && (Plugin.Instance?.Configuration.HandoffStartEnabled ?? false);

    private static bool AdminsAllowed => Plugin.Instance?.Configuration.HandoffAllowAdmins ?? true;

    /// <summary>Checks the app-supplied start parameters (also used by GET handoff/start before it redirects).</summary>
    public static void CheckStart(string? challenge, string? nonce)
    {
        if (challenge is null || !ChallengeRx.IsMatch(challenge))
        {
            throw new ApiException(400, "bad_challenge", "challenge must be base64url(SHA-256(verifier)), 43 characters");
        }

        if (nonce is not null && !NonceRx.IsMatch(nonce))
        {
            throw new ApiException(400, "bad_nonce", "nonce must be 16-128 characters of A-Z a-z 0-9 _ -");
        }
    }

    /// <summary>POST cantv/handoff: an "open" ticket, or with a challenge a "start" ticket (Continue in browser).</summary>
    public object Create(Viewer v, string? itemId, string serverUrl, string? challenge = null, string? nonce = null)
    {
        var start = challenge is not null || nonce is not null;
        if (!Enabled || (start && !StartEnabled))
        {
            throw new ApiException(404, "off", start ? "Continue in browser is turned off" : "Open in app is turned off");
        }

        if (start)
        {
            CheckStart(challenge, nonce);
        }

        if (v.IsAdmin && !AdminsAllowed)
        {
            throw new ApiException(403, "not_allowed", "Open in app is off for administrator accounts");
        }

        if (!Allow(_made.GetOrAdd(v.User.Id, _ => []), TicketsPerUser, TimeSpan.FromMinutes(10)))
        {
            throw new ApiException(429, "rate_limited", "too many tickets, try again in a few minutes");
        }

        Sweep();
        var ticket = NewToken(16);
        var now = DateTime.UtcNow;
        _tickets[ticket] = new Ticket
        {
            Kind = start ? "start" : "open", Id = NewToken(9), UserId = v.User.Id, Created = now, Expires = now + Life,
            Challenge = challenge, Nonce = nonce,
        };
        var item = !start && Guid.TryParse(itemId, out var g) ? g.ToString("N") : null;
        var link = AppLink(serverUrl, ticket) + (item is null ? string.Empty : "&item=" + item) + (nonce is null ? string.Empty : "&nonce=" + nonce);
        if (start)
        {
            _log.LogInformation("[cantv-comments] handoff: a browser sign-in was confirmed");   // counts only
        }

        return new { ticket, expiresIn = (int)Life.TotalSeconds, link };
    }

    /// <summary>POST cantv/handoff/links: a "Sign in another device" link.</summary>
    public object CreateLink(Viewer v, string serverUrl)
    {
        if (!LinksEnabled)
        {
            throw new ApiException(404, "off", "sign-in links are turned off");
        }

        Sweep();
        var now = DateTime.UtcNow;
        var open = _tickets.Values.Count(t => t.Kind == "signin" && t.UserId == v.User.Id && t.UsedAt is null && t.Expires > now);
        if (open >= OpenLinksMax)
        {
            throw new ApiException(409, "too_many_links", "you already have 3 open sign-in links; cancel one first");
        }

        if (!Allow(_linksMade.GetOrAdd(v.User.Id, _ => []), LinksPerUser, TimeSpan.FromHours(1)))
        {
            throw new ApiException(429, "rate_limited", "too many sign-in links, try again later");
        }

        var ticket = NewToken(16);
        var t = new Ticket { Kind = "signin", Id = NewToken(9), UserId = v.User.Id, Created = now, Expires = now + LinkLife };
        _tickets[ticket] = t;
        _log.LogInformation("[cantv-comments] handoff: a sign-in link was made");   // counts only
        return new
        {
            id = t.Id,
            ticket,
            expiresIn = (int)LinkLife.TotalSeconds,
            expiresAt = t.Expires,
            link = AppLink(serverUrl, ticket),
            webLink = serverUrl + "/cantv/link#t=" + ticket,
        };
    }

    /// <summary>GET cantv/handoff/links: the caller's own links, open and recently used. Never the ticket itself.</summary>
    public object Links(Viewer v)
    {
        Sweep();
        foreach (var t in _tickets.Values.Where(t => t.Kind == "signin" && t.UserId == v.User.Id))
        {
            Resolve(t);
        }

        return _tickets.Values
            .Where(t => t.Kind == "signin" && t.UserId == v.User.Id)
            .OrderByDescending(t => t.Created)
            .Select(t => new
            {
                id = t.Id,
                createdAt = t.Created,
                expiresAt = t.Expires,
                state = t.UsedAt is null ? "open" : t.SignedOut ? "signedOut" : "used",
                usedAt = t.UsedAt,
                device = t.Devices.Count == 0 ? null : string.Join(", ", t.Devices.Select(d => d.Name ?? "?")),
                canSignOut = t.Devices.Count > 0 && !t.SignedOut,
            })
            .ToList();
    }

    /// <summary>DELETE cantv/handoff/links[/{id}]: cancels open links (and hides used ones). Returns how many.</summary>
    public object Revoke(Viewer v, string? id)
    {
        var n = 0;
        foreach (var kv in _tickets.Where(kv => kv.Value.Kind == "signin" && kv.Value.UserId == v.User.Id && (id is null ? kv.Value.UsedAt is null : kv.Value.Id == id)).ToList())
        {
            if (_tickets.TryRemove(kv.Key, out _))
            {
                n++;
            }
        }

        if (id is not null && n == 0)
        {
            throw new ApiException(404, "not_found", "no such link");
        }

        return new { revoked = n };
    }

    /// <summary>POST cantv/handoff/links/{id}/signout: signs out the device that used this link (the caller's own only).</summary>
    public async Task<object> SignOut(Viewer v, string id)
    {
        Sweep();
        var t = _tickets.Values.FirstOrDefault(x => x.Kind == "signin" && x.UserId == v.User.Id && x.Id == id)
            ?? throw new ApiException(404, "not_found", "no such link");
        Resolve(t);
        if (t.Devices.Count == 0 || t.SignedOut)
        {
            throw new ApiException(409, "no_device", "no device to sign out for this link");
        }

        var n = 0;
        foreach (var (devId, _) in t.Devices)
        {
            foreach (var d in _devices.GetDevices(new DeviceQuery { DeviceId = devId, UserId = v.User.Id }).Items)
            {
                await _sessions.Logout(d).ConfigureAwait(false);
                n++;
            }
        }

        t.SignedOut = true;
        _log.LogInformation("[cantv-comments] handoff: a device was signed out from a sign-in link");   // counts only
        return new { signedOut = n };
    }

    /// <summary>POST cantv/handoff/info (no sign-in): who the ticket is for, nothing secret.</summary>
    public object Info(string? ticket, string ip)
    {
        Limit(ip);
        var t = Find(ticket);
        var user = _users.GetUserById(t.UserId) ?? throw Gone();
        return new
        {
            userId = user.Id.ToString("N"),
            userName = user.Username,
            serverId = _host.SystemId,
            serverName = _host.FriendlyName,
            kind = t.Kind,
            nonce = t.Nonce,
            needsVerifier = t.Challenge is not null,
            expiresIn = Math.Max(0, (int)(t.Expires - DateTime.UtcNow).TotalSeconds),
        };
    }

    /// <summary>POST cantv/handoff/approve (no sign-in): authorizes the app's Quick Connect code for the ticket's user.</summary>
    public async Task Approve(string? ticket, string? code, string? verifier, string ip)
    {
        Limit(ip);
        var key = ticket ?? string.Empty;
        var t = Find(ticket);
        if ((t.Kind == "start" && !StartEnabled) || (t.Kind == "signin" && !LinksEnabled) || (t.Kind == "open" && !Enabled))
        {
            _tickets.TryRemove(key, out _);
            throw Gone();
        }

        if (t.Challenge is not null)
        {
            if (verifier is null || !VerifierRx.IsMatch(verifier) || !SameChallenge(verifier, t.Challenge))
            {
                throw Failed(key, t, 403, "bad_verifier", "the verifier doesn't match this ticket's challenge");
            }
        }

        if (!_quickConnect.IsEnabled)
        {
            throw new ApiException(503, "quickconnect_off", "Quick Connect is turned off on this server");
        }

        var user = _users.GetUserById(t.UserId);
        if (user is null || user.HasPermission(PermissionKind.IsDisabled))
        {
            _tickets.TryRemove(key, out _);
            throw Gone();
        }

        // Owner, Dec 4 2026: sign-in links for every account, admins too; the other kinds follow HandoffAllowAdmins.
        if (t.Kind != "signin" && user.HasPermission(PermissionKind.IsAdministrator) && !AdminsAllowed)
        {
            _tickets.TryRemove(key, out _);
            throw new ApiException(403, "not_allowed", "Open in app is off for administrator accounts");
        }

        if (string.IsNullOrWhiteSpace(code))
        {
            throw Failed(key, t, 409, "code_unknown", "no Quick Connect code");
        }

        // Jellyfin creates the new device row INSIDE AuthorizeRequest, so the device window starts before the call.
        var startedAt = DateTime.UtcNow;
        try
        {
            var ok = await _quickConnect.AuthorizeRequest(t.UserId, code.Trim()).ConfigureAwait(false);
            if (!ok)
            {
                throw Failed(key, t, 409, "code_unknown", "that Quick Connect code wasn't accepted");
            }
        }
        catch (ApiException)
        {
            throw;
        }
        catch (InvalidOperationException)
        {
            throw Failed(key, t, 409, "code_used", "that Quick Connect code is already authorized");
        }
        catch (Exception e) when (e.GetType().Name == "ResourceNotFoundException")
        {
            throw Failed(key, t, 409, "code_unknown", "no pending Quick Connect request with that code");
        }
        catch (Exception e) when (e.GetType().Name == "AuthenticationException")
        {
            throw new ApiException(503, "quickconnect_off", "Quick Connect is turned off on this server");
        }

        // Single use. A sign-in link stays listed (used) for an hour so the person can see it and sign that device out.
        if (t.Kind == "signin")
        {
            t.UsedAt = startedAt;
        }
        else
        {
            _tickets.TryRemove(key, out _);
        }

        _log.LogInformation("[cantv-comments] handoff: a Quick Connect request was authorized ({Kind})", t.Kind);   // no names, tickets or codes in logs
    }

    /// <summary>POST cantv/handoff/linked (signed in with the app's NEW session): records which device used a sign-in link.</summary>
    public object Linked(Viewer v, string? ticket, string? deviceId, string? deviceName)
    {
        if (string.IsNullOrEmpty(ticket) || !_tickets.TryGetValue(ticket, out var t) || t.Kind != "signin" || t.UsedAt is null
            || t.UserId != v.User.Id || DateTime.UtcNow - t.UsedAt > TimeSpan.FromMinutes(10))
        {
            throw Gone();
        }

        // A hint only: accepted when the reporting device's session was created after the link was used (so the creator's own
        // session can never be recorded, and signed out, as "the device").
        if (t.Devices.Count == 0 && !string.IsNullOrEmpty(deviceId))
        {
            var row = _devices.GetDevices(new DeviceQuery { DeviceId = deviceId, UserId = v.User.Id }).Items.FirstOrDefault();
            if (row is not null && Utc(row.DateCreated) >= t.UsedAt.Value)
            {
                t.Devices.Add((deviceId, Short(row.DeviceName ?? deviceName)));
            }
        }

        Resolve(t);
        return new { ok = true };
    }

    /// <summary>Finds the device(s) the link signed in: the user's device rows created within 2 minutes after approve (Quick
    /// Connect sign-in always creates a fresh row). Stops once something is found.</summary>
    private void Resolve(Ticket t)
    {
        if (t.UsedAt is not { } used || t.Devices.Count > 0)
        {
            return;
        }

        foreach (var d in _devices.GetDevices(new DeviceQuery { UserId = t.UserId }).Items
                     .Where(d => Utc(d.DateCreated) >= used && Utc(d.DateCreated) <= used + TimeSpan.FromMinutes(2))
                     .OrderBy(d => d.DateCreated))
        {
            t.Devices.Add((d.DeviceId, Short(d.DeviceName)));
        }
    }

    private static DateTime Utc(DateTime d) => d.Kind == DateTimeKind.Local ? d.ToUniversalTime() : DateTime.SpecifyKind(d, DateTimeKind.Utc);

    private static string? Short(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim()[..Math.Min(64, s.Trim().Length)];

    private static string AppLink(string serverUrl, string ticket) => "selfish://open?server=" + Uri.EscapeDataString(serverUrl) + "&ticket=" + ticket;

    private static string NewToken(int bytes) => Convert.ToBase64String(RandomNumberGenerator.GetBytes(bytes)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static bool SameChallenge(string verifier, string challenge)
    {
        var h = Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(h), Encoding.ASCII.GetBytes(challenge));
    }

    private Ticket Find(string? ticket)
    {
        Sweep();
        if (string.IsNullOrEmpty(ticket) || !_tickets.TryGetValue(ticket, out var t) || t.Expires <= DateTime.UtcNow || t.UsedAt is not null)
        {
            throw Gone();
        }

        return t;
    }

    /// <summary>A failed approve counts against the ticket; the third failure burns it.</summary>
    private ApiException Failed(string key, Ticket t, int status, string code, string message)
    {
        t.Attempts++;
        if (t.Attempts >= MaxAttempts)
        {
            _tickets.TryRemove(key, out _);
        }

        return new ApiException(status, code, message);
    }

    private static ApiException Gone() => new(404, "ticket_gone", "this link has expired or was already used");

    private void Limit(string ip)
    {
        if (!Allow(_calls.GetOrAdd(ip, _ => []), CallsPerIp, TimeSpan.FromMinutes(1)))
        {
            throw new ApiException(429, "rate_limited", "too many tries, wait a moment");
        }
    }

    private static bool Allow(List<DateTime> hits, int max, TimeSpan per)
    {
        lock (hits)
        {
            var now = DateTime.UtcNow;
            hits.RemoveAll(h => now - h > per);
            if (hits.Count >= max)
            {
                return false;
            }

            hits.Add(now);
            return true;
        }
    }

    private void Sweep()
    {
        var now = DateTime.UtcNow;
        foreach (var kv in _tickets.Where(kv => kv.Value.UsedAt is { } u ? now - u > UsedKeep : kv.Value.Expires <= now).ToList())
        {
            _tickets.TryRemove(kv.Key, out _);
        }

        foreach (var kv in _calls.Where(kv => { lock (kv.Value) { return kv.Value.All(h => now - h > TimeSpan.FromMinutes(1)); } }).ToList())
        {
            _calls.TryRemove(kv.Key, out _);
        }
    }
}
