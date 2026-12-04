using Jellyfin.Plugin.CantvComments.Configuration;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace Jellyfin.Plugin.CantvComments;

/// <summary>cantv Social (was cantv Comments): per-show comment threads, spoiler gating, ratings and profiles.</summary>
public class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    public const string PluginGuid = "dcaa8ebf-ca83-4054-8d81-fda9a3e90a04";

    public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
        : base(applicationPaths, xmlSerializer)
    {
        Instance = this;
        DataFolder = Path.Combine(applicationPaths.DataPath, "cantv-comments");
        Directory.CreateDirectory(DataFolder);
    }

    public static Plugin? Instance { get; private set; }

    /// <summary>Folder holding comments.db and its weekly backups.</summary>
    public string DataFolder { get; }

    /// <summary>Server base URL ("" or "/something"), set at startup.</summary>
    public string BaseUrl { get; set; } = string.Empty;

    public override string Name => "Sampler";

    public override Guid Id => Guid.Parse(PluginGuid);

    public override string Description => "Comment threads with timestamps, per-viewer spoilers, NSFW controls and ratings.";

    public IEnumerable<PluginPageInfo> GetPages()
    {
        yield return new PluginPageInfo
        {
            Name = "cantvcomments",
            EmbeddedResourcePath = GetType().Namespace + ".Configuration.configPage.html",
            // Listed in the dashboard's Plugins sidebar (like Jellyfin Enhanced), owner Nov 23.
            EnableInMainMenu = true,
            DisplayName = "Sampler",
            MenuIcon = "forum",
        };
    }
}
