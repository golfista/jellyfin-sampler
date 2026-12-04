using Jellyfin.Data.Events.Users;
using Jellyfin.Plugin.CantvComments.Data;
using MediaBrowser.Controller.Events;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.CantvComments.Services;

/// <summary>
/// Privacy policy (Nov 23 2026): when a watch account is deleted, its ratings, "Not interested" list, cantv Social
/// settings and the admin log entries about it go with it. Comments stay, shown as from a deleted user.
/// </summary>
public sealed class UserCleanup : IEventConsumer<UserDeletedEventArgs>
{
    private readonly Store _store;
    private readonly ILogger<UserCleanup> _log;

    public UserCleanup(Store store, ILogger<UserCleanup> log)
    {
        _store = store;
        _log = log;
    }

    public Task OnEvent(UserDeletedEventArgs eventArgs)
    {
        var id = eventArgs.Argument.Id.ToString("N");
        try
        {
            _store.DeleteUserData(id);
            _log.LogInformation("[cantv-comments] deleted user {UserId}: ratings, list, settings and log entries removed", id);
        }
        catch (Exception e)
        {
            _log.LogError(e, "[cantv-comments] clean-up for deleted user {UserId} failed", id);
        }

        return Task.CompletedTask;
    }
}
