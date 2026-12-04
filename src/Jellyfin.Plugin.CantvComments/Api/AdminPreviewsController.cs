using System.Text.Json;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.CantvComments.Configuration;
using Jellyfin.Plugin.CantvComments.Data;
using Jellyfin.Plugin.CantvComments.Services;
using MediaBrowser.Common.Api;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.CantvComments.Api;

/// <summary>
/// The admin page's Previews tab (0.5.16): hand-added previews and why each does or doesn't play, the exclusion list, and
/// per-preview start times that win over the measured lead-in. Jellyfin administrators only.
/// </summary>
[ApiController]
[Authorize(Policy = Policies.RequiresElevation)]
[Route("cantv/admin/previews")]
public sealed class AdminPreviewsController : CantvControllerBase
{
    private readonly ILibraryManager _library;
    private readonly ClipService _clips;
    private readonly ViewerFactory _viewers;
    private readonly Store _store;

    public AdminPreviewsController(ILibraryManager library, ClipService clips, ViewerFactory viewers, Store store)
    {
        _library = library;
        _clips = clips;
        _viewers = viewers;
        _store = store;
    }

    /// <summary>Every untagged Trailer/Clip extra without a pipeline copy, with its state (plays, waiting, excluded, why not).</summary>
    [HttpGet("library")]
    public ActionResult Library() => Run(_viewers, _ =>
    {
        var rows = new List<object>();
        foreach (var title in _library.GetItemList(new InternalItemsQuery
        {
            IncludeItemTypes = [BaseItemKind.Movie, BaseItemKind.Series],
            Recursive = true,
            IsVirtualItem = false,
        }))
        {
            var key = ClipService.StoreKey(title);
            foreach (var c in _clips.ClipsOf(title))
            {
                if (c.Tagged || c.ExtraType is not (MediaBrowser.Model.Entities.ExtraType.Trailer or MediaBrowser.Model.Entities.ExtraType.Clip)
                    || ClipService.WebHls(key, c.Id) is not null)
                {
                    continue;
                }

                var a = _clips.AutoOf(title, c);
                if (a.State == ClipService.AutoState.Apple)
                {
                    continue; // Apple's own MKVs (748 of them): not hand-added, nothing to decide.
                }

                rows.Add(new
                {
                    titleId = title.Id.ToString("N"),
                    title = title.Name,
                    year = title.ProductionYear,
                    extraId = c.Id.ToString("N"),
                    name = c.Name,
                    kind = c.Kind,
                    folder = c.Folder,
                    file = Path.GetFileName(c.Path),
                    added = c.Created,
                    state = a.State.ToString().ToLowerInvariant(),
                    reason = a.Reason,
                    plays = a.State is ClipService.AutoState.Direct or ClipService.AutoState.Ready,
                });
            }
        }

        return rows;
    });

    /// <summary>Every preview of one title (pipeline clips, hand-added clips, store videos) with its start and any override.</summary>
    [HttpGet("title/{id}")]
    public ActionResult Title([FromRoute] Guid id) => Run(_viewers, _ =>
    {
        if (_library.GetItemById(id) is not ({ } title and (Movie or Series)))
        {
            throw new ApiException(404, "not_found", "no such movie or show");
        }

        var key = ClipService.StoreKey(title);
        var list = new List<object>();
        foreach (var c in _clips.ClipsOf(title).Where(c => c.Kind is "hook" or "clip" or "teaser" or "trailer"))
        {
            var hls = ClipService.WebHls(key, c.Id);
            var a = hls is null ? _clips.AutoOf(title, c) : null;
            if (hls is null && a!.State is not (ClipService.AutoState.Direct or ClipService.AutoState.Ready))
            {
                continue;
            }

            var pid = c.Id.ToString("N");
            list.Add(new
            {
                id = pid,
                name = c.Name,
                kind = c.Kind,
                source = hls is not null ? "pipeline" : "library",
                measured = hls is not null ? ClipService.LeadInOf(key, "clips/" + pid + "/master.m3u8.txt") : ClipService.AutoLeadOf(c.Id).Start,
                start = ClipService.StartOverrideOf(pid),
            });
        }

        foreach (var v in StoreVideos(key))
        {
            list.Add(new
            {
                id = v.Id,
                name = title.Name + " - " + (string.IsNullOrWhiteSpace(v.Name) ? v.Kind : v.Name) + " (" + v.Src + ", " + v.Lang + ")",
                kind = v.Kind,
                source = "store",
                measured = ClipService.LeadInOf(key, v.Rel),
                start = ClipService.StartOverrideOf(v.Id),
            });
        }

        return new { titleId = title.Id.ToString("N"), title = title.Name, previews = list };
    });

    /// <summary>Set (start ≥ 0) or clear (start null) an admin start for one preview.</summary>
    [HttpPut("start")]
    public ActionResult SetStart([FromBody] StartRequest body) => Run(_viewers, v =>
    {
        var cfg = Plugin.Instance?.Configuration ?? throw new ApiException(503, "unavailable", "plugin not loaded");
        if (string.IsNullOrWhiteSpace(body.Id) || body.Id.Length > 200)
        {
            throw new ApiException(400, "bad_request", "id is required");
        }

        var rest = (cfg.StartOverrides ?? []).Where(s => !string.Equals(s.Id, body.Id, StringComparison.OrdinalIgnoreCase)).ToList();
        if (body.Start is double s)
        {
            rest.Add(new StartOverride { Id = body.Id.Trim(), Start = Math.Round(Math.Clamp(s, 0, 120), 2), Label = (body.Label ?? string.Empty).Trim() });
        }

        cfg.StartOverrides = rest.ToArray();
        Plugin.Instance!.SaveConfiguration();
        _store.Log(v.User.Id.ToString("N"), "preview_start", body.Id, body.Start is null ? "cleared" : body.Start.Value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + " s");
        return null;
    });

    /// <summary>Exclude a title or one clip (32-hex id) from hand-added previews, or take it off the list.</summary>
    [HttpPut("exclude/{id}")]
    public ActionResult Exclude([FromRoute] Guid id) => Run(_viewers, v => SetExcluded(v, id, true));

    [HttpDelete("exclude/{id}")]
    public ActionResult Include([FromRoute] Guid id) => Run(_viewers, v => SetExcluded(v, id, false));

    /// <summary>The exclusion list with names.</summary>
    [HttpGet("exclude")]
    public ActionResult Excluded() => Run(_viewers, _ => (Plugin.Instance?.Configuration.AutoClipExclude ?? []).Select(x =>
    {
        var item = Guid.TryParse(x, out var g) ? _library.GetItemById(g) : null;
        var owner = item is not null && item.OwnerId != Guid.Empty ? _library.GetItemById(item.OwnerId) : null;
        return new { id = x, name = item is null ? "(gone)" : owner is null ? item.Name : owner.Name + " - " + item.Name, isTitle = item is Movie or Series };
    }).ToList());

    private object? SetExcluded(Viewer v, Guid id, bool on)
    {
        var cfg = Plugin.Instance?.Configuration ?? throw new ApiException(503, "unavailable", "plugin not loaded");
        var n = id.ToString("N");
        var list = (cfg.AutoClipExclude ?? []).Where(x => !string.Equals(x, n, StringComparison.OrdinalIgnoreCase)).ToList();
        if (on)
        {
            list.Add(n);
        }

        cfg.AutoClipExclude = list.ToArray();
        Plugin.Instance!.SaveConfiguration();
        _store.Log(v.User.Id.ToString("N"), on ? "preview_exclude" : "preview_include", n, null);
        return null;
    }

    private sealed record StoreVideo(string Id, string Rel, string Kind, string Src, string Lang, string? Name);

    /// <summary>The store's videos for a title, with the same ids the preview DTOs use ("trailer-&lt;key&gt;-&lt;item&gt;-&lt;lang&gt;").</summary>
    private static List<StoreVideo> StoreVideos(string? key)
    {
        var list = new List<StoreVideo>();
        var path = key is null ? null : Path.Combine(ClipService.TrailerDir, key, "index.json");
        if (path is null || !System.IO.File.Exists(path))
        {
            return list;
        }

        try
        {
            using var doc = JsonDocument.Parse(System.IO.File.ReadAllBytes(path));
            if (!doc.RootElement.TryGetProperty("videos", out var arr) || arr.ValueKind != JsonValueKind.Array)
            {
                return list;
            }

            string S(JsonElement e, string k) => e.TryGetProperty(k, out var x) && x.ValueKind == JsonValueKind.String ? x.GetString() ?? string.Empty : string.Empty;
            foreach (var e in arr.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object))
            {
                var rel = S(e, "hls") is { Length: > 0 } h ? h : S(e, "file");
                var item = S(e, "item") is { Length: > 0 } i ? i : "main";
                var lang = S(e, "lang");
                var id = "trailer-" + key + "-" + item + "-" + lang;
                if (rel.Length > 0 && list.All(x => x.Id != id))
                {
                    list.Add(new StoreVideo(id, rel, S(e, "kind") is { Length: > 0 } k ? k : "trailer", S(e, "src"), lang, S(e, "name")));
                }
            }
        }
        catch (JsonException)
        {
            // unreadable index: nothing to list
        }

        return list;
    }
}

public sealed class StartRequest
{
    public string Id { get; set; } = string.Empty;

    /// <summary>Seconds; null clears the override.</summary>
    public double? Start { get; set; }

    public string? Label { get; set; }
}
