using System.Reflection;
using System.Runtime.Loader;
using System.Text.RegularExpressions;
using Jellyfin.Plugin.CantvComments.Data;
using MediaBrowser.Common.Net;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json.Linq;

namespace Jellyfin.Plugin.CantvComments.Startup;

/// <summary>Payload File Transformation hands to our callback.</summary>
public sealed class TransformPayload
{
    [System.Text.Json.Serialization.JsonPropertyName("contents")]
    [Newtonsoft.Json.JsonProperty("contents")]
    public string? Contents { get; set; }
}

/// <summary>Callbacks invoked by File Transformation (by reflection) on every request for the matched file.</summary>
public static class Transforms
{
    private const string Marker = "plugin=\"CantvComments\"";

    public static string IndexHtml(TransformPayload payload)
    {
        var html = payload.Contents ?? string.Empty;
        if (html.Contains(Marker, StringComparison.Ordinal))
        {
            return html;
        }

        var root = Plugin.Instance?.BaseUrl ?? string.Empty;
        var tags = $"<link {Marker} rel=\"stylesheet\" href=\"{root}/cantv/comments/widget.css?v={Api.WebAssets.VersionOf("widget.css")}\" />"
                 + $"<script {Marker} src=\"{root}/cantv/comments/widget.js?v={Api.WebAssets.VersionOf("widget.js")}\" defer></script>";
        return Regex.Replace(html, "(</body>)", tags + "$1", RegexOptions.IgnoreCase);
    }
}

/// <summary>Registers the index.html transform and the user Settings page at server start.</summary>
public sealed class StartupTask : IScheduledTask
{
    private static readonly Guid TransformId = Guid.Parse("4c8a1d5e-2b7f-4a39-9d0e-6f1c3b8a7e21");

    private readonly ILogger<StartupTask> _logger;
    private readonly IServerConfigurationManager _config;
    private readonly CommentsDb _db;

    public StartupTask(ILogger<StartupTask> logger, IServerConfigurationManager config, CommentsDb db)
    {
        _logger = logger;
        _config = config;
        _db = db;
    }

    public string Name => "Sampler startup";

    public string Key => "Jellyfin.Plugin.CantvComments.Startup";

    public string Description => "Injects the comments script into the web client and registers the Social settings page.";

    public string Category => "Startup Services";

    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
    {
        yield return new TaskTriggerInfo { Type = TaskTriggerInfoType.StartupTrigger };
    }

    public Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        var baseUrl = _config.GetNetworkConfiguration().BaseUrl?.Trim().Trim('/') ?? string.Empty;
        if (Plugin.Instance is not null)
        {
            Plugin.Instance.BaseUrl = baseUrl.Length > 0 ? "/" + baseUrl : string.Empty;
        }

        // Touch the DB so migrations run at startup rather than on the first request.
        using (_db.Open())
        {
        }

        var assemblies = AssemblyLoadContext.All.SelectMany(x => x.Assemblies).ToList();

        var ft = assemblies.FirstOrDefault(a => a.FullName?.Contains(".FileTransformation", StringComparison.Ordinal) ?? false);
        var ftInterface = ft?.GetType("Jellyfin.Plugin.FileTransformation.PluginInterface");
        if (ftInterface is null)
        {
            _logger.LogWarning("[cantv-comments] File Transformation plugin not found: the comments script won't be injected into the web client");
        }
        else
        {
            var payload = new JObject
            {
                ["id"] = TransformId.ToString(),
                ["fileNamePattern"] = "index.html",
                ["callbackAssembly"] = typeof(Transforms).Assembly.FullName,
                ["callbackClass"] = typeof(Transforms).FullName,
                ["callbackMethod"] = nameof(Transforms.IndexHtml),
            };
            ftInterface.GetMethod("RegisterTransformation")?.Invoke(null, [payload]);
            _logger.LogInformation("[cantv-comments] index.html transform registered");
        }

        var pp = assemblies.FirstOrDefault(a => a.FullName?.Contains("Jellyfin.Plugin.PluginPages", StringComparison.Ordinal) ?? false);
        var ppInterface = pp?.GetTypes().FirstOrDefault(t => t.FullName == "Jellyfin.Plugin.PluginPages.PluginInterface");
        if (ppInterface is null)
        {
            _logger.LogWarning("[cantv-comments] Plugin Pages not found: the Social settings page won't appear in the user menu");
        }
        else
        {
            var page = new JObject
            {
                ["Id"] = "Jellyfin.Plugin.CantvComments",
                ["Url"] = "/cantv/comments/settings",
                ["DisplayText"] = "Sampler",
                ["Icon"] = "forum",
                ["Version"] = 3,
            };
            ppInterface.GetMethod("RegisterPage")?.Invoke(null, [page]);
            _logger.LogInformation("[cantv-comments] settings page registered with Plugin Pages");
        }

        return Task.CompletedTask;
    }
}

/// <summary>Weekly VACUUM INTO copy of comments.db (the apps snapshot/replication covers it too).</summary>
public sealed class BackupTask : IScheduledTask
{
    private readonly CommentsDb _db;
    private readonly Store _store;
    private readonly ILogger<BackupTask> _logger;

    public BackupTask(CommentsDb db, Store store, ILogger<BackupTask> logger)
    {
        _db = db;
        _store = store;
        _logger = logger;
    }

    public string Name => "Sampler backup";

    public string Key => "Jellyfin.Plugin.CantvComments.Backup";

    public string Description => "Weekly copy of the comments database (keeps 4); drops admin log entries older than a year.";

    public string Category => "cantv";

    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
    {
        yield return new TaskTriggerInfo
        {
            Type = TaskTriggerInfoType.WeeklyTrigger,
            DayOfWeek = DayOfWeek.Sunday,
            TimeOfDayTicks = TimeSpan.FromHours(5).Ticks,
        };
    }

    public Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        // Privacy policy: admin/moderation log entries are kept one year.
        var pruned = _store.PruneLog(DateTime.UtcNow.AddYears(-1));
        _db.Backup();
        _logger.LogInformation("[cantv-comments] backup written ({Pruned} log entries older than a year removed)", pruned);
        return Task.CompletedTask;
    }
}
