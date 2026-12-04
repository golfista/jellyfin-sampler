using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.CantvComments.Services;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.CantvComments.Startup;

/// <summary>
/// "Prepare hand-added previews" (0.5.16): copies every hand-dropped MKV clip whose codecs a browser plays into an MP4
/// (ffmpeg -c copy: the same video and audio, never re-encoded; only the playable audio tracks), one at a time,
/// single-threaded at nice 19, into the auto copies folder on the HDD. Writes &lt;dir&gt;/sources.json (extraId → file) for
/// tools/leadin.py --autoclips, and removes copies nothing uses any more. Every 6 hours.
/// </summary>
public sealed partial class AutoClipTask : IScheduledTask
{
    /// <summary>Copies stop when the folder's disk would drop under this much free space (the media pool runs near full).</summary>
    private const long MinFreeBytes = 100L * 1024 * 1024 * 1024;

    private readonly ILibraryManager _library;
    private readonly ClipService _clips;
    private readonly IMediaEncoder _encoder;
    private readonly ILogger<AutoClipTask> _log;

    public AutoClipTask(ILibraryManager library, ClipService clips, IMediaEncoder encoder, ILogger<AutoClipTask> log)
    {
        _library = library;
        _clips = clips;
        _encoder = encoder;
        _log = log;
    }

    public string Name => "Prepare hand-added previews";

    public string Key => "Jellyfin.Plugin.CantvComments.AutoClips";

    public string Description => "Makes MP4 copies (no re-encoding) of clips added by hand to trailers/ or clips/ folders, so they play as previews.";

    public string Category => "cantv";

    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
    {
        yield return new TaskTriggerInfo { Type = TaskTriggerInfoType.IntervalTrigger, IntervalTicks = TimeSpan.FromHours(6).Ticks };
    }

    [GeneratedRegex("^[0-9a-f]{32}\\.mp4$")]
    private static partial Regex CopyName();

    public async Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        if (Plugin.Instance?.Configuration.AutoClipsEnabled == false)
        {
            return;
        }

        var dir = ClipService.AutoDir;
        try
        {
            Directory.CreateDirectory(dir);
            var ignore = Path.Combine(dir, ".ignore");
            if (!File.Exists(ignore))
            {
                await File.WriteAllTextAsync(ignore, string.Empty, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception e)
        {
            _log.LogWarning(e, "[cantv-comments] auto clips: can't use {Dir}", dir);
            return;
        }

        var titles = _library.GetItemList(new InternalItemsQuery
        {
            IncludeItemTypes = [BaseItemKind.Movie, BaseItemKind.Series],
            Recursive = true,
            IsVirtualItem = false,
        });

        var sources = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var keep = new HashSet<string>(StringComparer.Ordinal);
        var todo = new List<ClipInfo>();
        foreach (var title in titles)
        {
            var key = ClipService.StoreKey(title);
            foreach (var c in _clips.ClipsOf(title))
            {
                if (c.Kind is not ("hook" or "clip" or "teaser" or "trailer") || ClipService.WebHls(key, c.Id) is not null)
                {
                    continue;
                }

                var a = _clips.AutoOf(title, c);
                switch (a.State)
                {
                    case ClipService.AutoState.Direct:
                    case ClipService.AutoState.Ready:
                        sources[c.Id.ToString("N")] = a.File!;
                        keep.Add(c.Id.ToString("N") + ".mp4");
                        break;
                    case ClipService.AutoState.Pending:
                        keep.Add(c.Id.ToString("N") + ".mp4");
                        todo.Add(c);
                        break;
                }
            }
        }

        int done = 0, made = 0;
        foreach (var c in todo)
        {
            cancellationToken.ThrowIfCancellationRequested();
            progress.Report(100.0 * done++ / Math.Max(1, todo.Count));
            if (new DriveInfo(dir).AvailableFreeSpace - new FileInfo(c.Path).Length < MinFreeBytes)
            {
                _log.LogWarning("[cantv-comments] auto clips: stopping, less than 100 GB free under {Dir}", dir);
                break;
            }

            if (await Remux(c, cancellationToken).ConfigureAwait(false))
            {
                sources[c.Id.ToString("N")] = ClipService.AutoCopyPath(c.Id);
                made++;
            }
        }

        // sources.json for tools/leadin.py --autoclips (lead-in + letterbox), container paths (/media/... resolves the same there).
        var json = JsonSerializer.Serialize(new { v = 1, files = sources }, new JsonSerializerOptions { WriteIndented = true });
        var sourcesPath = Path.Combine(dir, "sources.json");
        if (!File.Exists(sourcesPath) || await File.ReadAllTextAsync(sourcesPath, cancellationToken).ConfigureAwait(false) != json)
        {
            await File.WriteAllTextAsync(sourcesPath + ".part", json, cancellationToken).ConfigureAwait(false);
            File.Move(sourcesPath + ".part", sourcesPath, true);
        }

        // Copies of clips that are gone, got a pipeline copy or were excluded. Only our own <32 hex>.mp4 files, a day old.
        foreach (var f in Directory.EnumerateFiles(dir, "*.mp4"))
        {
            var name = Path.GetFileName(f);
            if (CopyName().IsMatch(name) && !keep.Contains(name) && DateTime.UtcNow - File.GetLastWriteTimeUtc(f) > TimeSpan.FromDays(1))
            {
                File.Delete(f);
                _log.LogInformation("[cantv-comments] auto clips: removed unused copy {File}", name);
            }
        }

        _log.LogInformation("[cantv-comments] auto clips: {Ready} playable, {Made} of {Todo} copies made", sources.Count, made, todo.Count);
        progress.Report(100);
    }

    private async Task<bool> Remux(ClipInfo c, CancellationToken ct)
    {
        var outFile = ClipService.AutoCopyPath(c.Id);
        var part = outFile + ".part";
        var args = new List<string> { "-nostdin", "-v", "error", "-y", "-threads", "1", "-i", c.Path, "-map", "0:" + c.VideoIndex };
        foreach (var a in c.AudioOk)
        {
            args.AddRange(["-map", "0:" + a]);
        }

        args.AddRange(["-c", "copy", "-map_metadata", "0", "-movflags", "+faststart", "-f", "mp4", part]);

        var nice = File.Exists("/usr/bin/nice") ? "/usr/bin/nice" : null;
        var psi = new ProcessStartInfo(nice ?? _encoder.EncoderPath)
        {
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
        };
        if (nice is not null)
        {
            psi.ArgumentList.Add("-n");
            psi.ArgumentList.Add("19");
            psi.ArgumentList.Add(_encoder.EncoderPath);
        }

        args.ForEach(psi.ArgumentList.Add);
        try
        {
            using var p = Process.Start(psi)!;
            var err = p.StandardError.ReadToEndAsync(ct);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMinutes(15));
            try
            {
                await p.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                p.Kill(true);
                throw;
            }

            if (p.ExitCode != 0 || !File.Exists(part) || new FileInfo(part).Length == 0)
            {
                _log.LogWarning("[cantv-comments] auto clips: copy of {Path} failed: {Err}", c.Path, (await err.ConfigureAwait(false)).Trim());
                File.Delete(part);
                return false;
            }

            File.Move(part, outFile, true);
            _log.LogInformation("[cantv-comments] auto clips: copied {Path}", c.Path);
            return true;
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            _log.LogWarning(e, "[cantv-comments] auto clips: copy of {Path} failed", c.Path);
            try
            {
                File.Delete(part);
            }
            catch (IOException)
            {
                // ignore
            }

            return false;
        }
    }
}
