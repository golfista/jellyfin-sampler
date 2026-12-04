using System.Security.Claims;
using Jellyfin.Data;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Plugin.CantvComments.Data;
using MediaBrowser.Controller.Library;

namespace Jellyfin.Plugin.CantvComments.Services;

/// <summary>Who is calling, and what they're allowed to see/do. Built once per request.</summary>
public sealed class Viewer
{
    public required User User { get; init; }

    public required string Id { get; init; }

    public required bool IsAdmin { get; init; }

    /// <summary>Parental cap below PG-13: never receives NSFW comments, can't post NSFW, image embeds admin-controlled.</summary>
    public required bool IsRestricted { get; init; }

    public required bool IsReadOnly { get; init; }

    public required BanRow? Ban { get; init; }

    public required PrefsRow Prefs { get; init; }

    /// <summary>The people this viewer blocked (0.5.31): their comments never reach this viewer. Loaded on first use.</summary>
    public Lazy<HashSet<string>> Blocked { get; init; } = new(() => new HashSet<string>(StringComparer.Ordinal));

    public string NsfwMode => IsRestricted ? "hide" : Prefs.NsfwMode;

    public bool EmbedImages => IsRestricted ? Prefs.EmbedAdminAllow : Prefs.EmbedImages ?? true;

    public bool CanWrite => !IsReadOnly && Ban is null;

    public static string IdOf(Guid id) => id.ToString("N");
}

public sealed class ViewerFactory
{
    private readonly IUserManager _users;
    private readonly Store _store;

    public ViewerFactory(IUserManager users, Store store)
    {
        _users = users;
        _store = store;
    }

    /// <summary>Null when the request isn't from a user (e.g. an API key).</summary>
    public Viewer? From(ClaimsPrincipal principal)
    {
        var raw = principal.Claims.FirstOrDefault(c => c.Type.Equals("Jellyfin-UserId", StringComparison.OrdinalIgnoreCase))?.Value;
        if (!Guid.TryParse(raw, out var uid) || uid == Guid.Empty)
        {
            return null;
        }

        var user = _users.GetUserById(uid);
        return user is null ? null : For(user);
    }

    public Viewer For(User user)
    {
        var cfg = Plugin.Instance!.Configuration;
        var id = Viewer.IdOf(user.Id);
        var cap = user.MaxParentalRatingScore;
        return new Viewer
        {
            User = user,
            Id = id,
            IsAdmin = user.HasPermission(PermissionKind.IsAdministrator),
            IsRestricted = cap is not null && cap.Value < cfg.RestrictedBelowScore,
            IsReadOnly = cfg.ReadOnlyUserIds.Any(r => string.Equals(r.Replace("-", string.Empty, StringComparison.Ordinal), id, StringComparison.OrdinalIgnoreCase)),
            Ban = _store.GetActiveBan(id),
            Prefs = _store.GetPrefs(id),
            Blocked = new Lazy<HashSet<string>>(() => _store.BlockedIds(id)),
        };
    }

    public string NameOf(string userIdN)
    {
        if (Guid.TryParse(userIdN, out var g))
        {
            var u = _users.GetUserById(g);
            if (u is not null)
            {
                return u.Username;
            }
        }

        return "[deleted user]";
    }

    public User? UserOf(string userIdN) => Guid.TryParse(userIdN, out var g) ? _users.GetUserById(g) : null;
}
