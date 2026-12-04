using Jellyfin.Plugin.CantvComments.Data;
using Jellyfin.Plugin.CantvComments.Keys;
using Jellyfin.Plugin.CantvComments.Services;
using Jellyfin.Data.Events.Users;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Events;
using MediaBrowser.Controller.Plugins;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Plugin.CantvComments;

public sealed class PluginServiceRegistrator : IPluginServiceRegistrator
{
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection.AddSingleton<CommentsDb>();
        serviceCollection.AddSingleton<Store>();
        serviceCollection.AddSingleton<KeyIndex>();
        serviceCollection.AddSingleton<WatchStateService>();
        serviceCollection.AddSingleton<ViewerFactory>();
        serviceCollection.AddSingleton<CommentService>();
        serviceCollection.AddSingleton<ExternalRatingsService>();
        serviceCollection.AddSingleton<ProfileService>();
        serviceCollection.AddSingleton<TasteService>();
        serviceCollection.AddSingleton<ClipService>();
        serviceCollection.AddSingleton<LangService>();
        serviceCollection.AddSingleton<ScheduleService>();
        serviceCollection.AddSingleton<SeerrService>();
        serviceCollection.AddHostedService<SeerrPreload>();
        serviceCollection.AddSingleton<HandoffService>();
        serviceCollection.AddSingleton<AdminService>();
        serviceCollection.AddSingleton<SeenService>();
        serviceCollection.AddHostedService(sp => sp.GetRequiredService<SeenService>());
        serviceCollection.AddSingleton<HomeService>();
        serviceCollection.AddSingleton<DownloadService>();
        serviceCollection.AddHostedService(sp => sp.GetRequiredService<DownloadService>());
        serviceCollection.AddScoped<IEventConsumer<UserDeletedEventArgs>, UserCleanup>();
    }
}
