using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Jellyfin.Data;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.MediaInfo;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.CantvComments.Services;

/// <summary>
/// 0.5.41 (owner via Selfish, Dec 3 2026): downloads converted on the server into ONE file with every chosen dub and subtitle
/// (plain Jellyfin maps one audio per conversion). Job model: POST makes a job (queued, at most <see cref="MaxJobs"/> ffmpeg runs
/// at once), the app polls it, then fetches the finished file with Range (resume). Files live in {CachePath}/cantv-downloads
/// (apps/jellyfin-cache, never snapshotted), deleted when the app stops polling a queued/running job (1 h), 6 h after the last
/// fetch, on DELETE, and at startup. Jobs are memory only, each visible to its owner only, never reported as playback.
/// Logs carry counts and exit codes, no names or titles.
/// </summary>
public sealed partial class DownloadService : IHostedService, IDisposable
{
    private static readonly TimeSpan PollGrace = TimeSpan.FromHours(1);   // Selfish: phones suspend apps in the background
    private static readonly TimeSpan KeepDone = TimeSpan.FromHours(6);
    private const int PerUser = 2;
    private const int MaxQueued = 12;

    private readonly ILibraryManager _library;
    private readonly IMediaSourceManager _sources;
    private readonly IMediaEncoder _encoder;
    private readonly IServerConfigurationManager _config;
    private readonly IApplicationPaths _paths;
    private readonly ILogger<DownloadService> _log;
    private readonly ConcurrentDictionary<string, Job> _jobs = new();
    private readonly object _lock = new();
    private Timer? _sweep;
    private Task<Caps>? _caps;

    public DownloadService(ILibraryManager library, IMediaSourceManager sources, IMediaEncoder encoder, IServerConfigurationManager config,
        IApplicationPaths paths, ILogger<DownloadService> log)
    {
        _library = library;
        _sources = sources;
        _encoder = encoder;
        _config = config;
        _paths = paths;
        _log = log;
    }

    public static bool Enabled => Plugin.Instance?.Configuration.DownloadsEnabled != false;

    private static int MaxJobs => Math.Clamp(Plugin.Instance?.Configuration.DownloadMaxJobs ?? 3, 1, 8);

    /// <summary>CPU (x264 / x265 / SVT-AV1) conversions at once; 0 = software encoding off.</summary>
    private static int MaxSoftwareJobs => Math.Clamp(Plugin.Instance?.Configuration.DownloadMaxSoftwareJobs ?? 1, 0, 4);

    private static bool SoftwareAllowed => MaxSoftwareJobs > 0;

    /// <summary>Threads per CPU conversion (the NAS has 32; its load sits around 16 with everything else).</summary>
    private static int SoftwareThreads => Math.Clamp(Plugin.Instance?.Configuration.DownloadSoftwareThreads ?? 8, 1, 32);

    /// <summary>Wall-clock limit = runtime × this (at least 30 min hardware, 1 h software); the run is killed past it.</summary>
    private const double HwLimitFactor = 4;
    private const double SwLimitFactor = 20;

    private string Dir => Path.Combine(_paths.CachePath, "cantv-downloads");

    public Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (Directory.Exists(Dir))
            {
                foreach (var f in Directory.EnumerateFiles(Dir))
                {
                    File.Delete(f);   // jobs are memory only: anything here is from before the restart
                }
            }
        }
        catch (Exception e)
        {
            _log.LogWarning(e, "[cantv-comments] downloads: clearing the folder failed");
        }

        _sweep = new Timer(_ => Sweep(), null, TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(20));
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _sweep?.Dispose();
        foreach (var j in _jobs.Values)
        {
            Cancel(j, "server stopping");
        }

        return Task.CompletedTask;
    }

    public void Dispose() => _sweep?.Dispose();

    // ---------- capabilities ----------

    internal sealed record Caps(bool Av1Hw, bool HevcHw, bool H264Hw, bool Hdr10Hw, bool Nvenc);

    private Task<Caps> CapsAsync() => _caps ??= Task.Run(ProbeCaps);

    private async Task<Caps> ProbeCaps()
    {
        var enc = _config.GetEncodingOptions();
        var nvenc = string.Equals(enc.HardwareAccelerationType.ToString(), "nvenc", StringComparison.OrdinalIgnoreCase) && enc.EnableHardwareEncoding;
        if (!nvenc)
        {
            return new Caps(false, false, false, false, false);
        }

        async Task<bool> Try(string codec, string fmt, params string[] extra)
        {
            var args = new List<string> { "-nostdin", "-v", "error", "-init_hw_device", "cuda=cu:0", "-f", "lavfi", "-i", "color=c=black:s=1280x720:r=24:d=0.25", "-vf", "format=" + fmt, "-c:v", codec };
            args.AddRange(extra);
            args.AddRange(["-f", "null", "-"]);
            var (code, _) = await RunQuick(args).ConfigureAwait(false);
            return code == 0;
        }

        var av1 = await Try("av1_nvenc", "nv12").ConfigureAwait(false);
        var hevc = await Try("hevc_nvenc", "nv12").ConfigureAwait(false);
        var h264 = await Try("h264_nvenc", "nv12").ConfigureAwait(false);
        var hdr = await Try("hevc_nvenc", "p010le", "-profile:v", "main10").ConfigureAwait(false);
        _log.LogInformation("[cantv-comments] downloads: NVENC av1={Av1} hevc={Hevc} h264={H264} 10-bit={Hdr}", av1, hevc, h264, hdr);
        return new Caps(av1, hevc, h264, hdr, av1 || hevc || h264);
    }

    private async Task<(int Code, string Err)> RunQuick(List<string> args)
    {
        var psi = new ProcessStartInfo(_encoder.EncoderPath) { RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false };
        args.ForEach(psi.ArgumentList.Add);
        try
        {
            using var p = Process.Start(psi)!;
            var err = p.StandardError.ReadToEndAsync();
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            try
            {
                await p.WaitForExitAsync(cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                p.Kill(true);
                return (-1, "timeout");
            }

            return (p.ExitCode, await err.ConfigureAwait(false));
        }
        catch (Exception e)
        {
            return (-1, e.Message);
        }
    }

    /// <summary>GET cantv/download/options.</summary>
    public async Task<object> Options(User user)
    {
        var caps = await CapsAsync().ConfigureAwait(false);
        var enc = _config.GetEncodingOptions();
        object? Enc(bool allowed, bool hw) => allowed ? new { hw } : null;
        return new
        {
            enabled = Enabled,
            allowed = new
            {
                download = user.HasPermission(PermissionKind.EnableContentDownloading),
                convert = user.HasPermission(PermissionKind.EnableContentDownloading) && user.HasPermission(PermissionKind.EnableVideoPlaybackTranscoding),
            },
            encoders = new
            {
                av1 = Enc(enc.AllowAv1Encoding, caps.Av1Hw),
                hevc = Enc(enc.AllowHevcEncoding, caps.HevcHw),
                h264 = Enc(true, caps.H264Hw),
            },
            hdr10 = caps.Hdr10Hw && (enc.AllowHevcEncoding || enc.AllowAv1Encoding),
            containers = new[] { "mkv", "mp4" },
            audioCodecs = new[] { "copy", "aac", "ac3", "eac3", "opus" },
            maxJobs = MaxJobs,
            perUser = PerUser,
            effort = new[] { "fast", "balanced", "best" },
            rate = new { modes = new[] { "bitrate", "cq" }, cqDefault = CqDefault },
            software = new { enabled = SoftwareAllowed, maxJobs = MaxSoftwareJobs, threads = SoftwareThreads },
            limits = new { hwFactor = HwLimitFactor, swFactor = SwLimitFactor, hwMinMinutes = 30, swMinMinutes = 60 },
            advanced = new Dictionary<string, object>
            {
                ["av1_nvenc"] = AdvancedSupport("av1_nvenc"),
                ["hevc_nvenc"] = AdvancedSupport("hevc_nvenc"),
                ["h264_nvenc"] = AdvancedSupport("h264_nvenc"),
                ["libsvtav1"] = AdvancedSupport("libsvtav1"),
                ["libx265"] = AdvancedSupport("libx265"),
                ["libx264"] = AdvancedSupport("libx264"),
            },
            audioAdvanced = new { sampleRate = new[] { 44100, 48000 }, layout = new[] { "stereo", "5.1", "7.1" } },
            allowFfmpegArgs = Plugin.Instance?.Configuration.AllowFfmpegArgs != false,
            ffmpegArgs = FfArgsSupport(),
        };
    }

    // ---------- jobs ----------

    public sealed class AudioReq
    {
        public int Index { get; set; }

        public string? Codec { get; set; }

        public int? Channels { get; set; }

        public int? Kbps { get; set; }

        /// <summary>0.5.43: 44100 or 48000 (conversions only).</summary>
        public int? SampleRate { get; set; }

        /// <summary>0.5.43: stereo, 5.1 or 7.1 (conversions only; overrides channels; never more than the source has).</summary>
        public string? Layout { get; set; }
    }

    public sealed class Request
    {
        public string? ItemId { get; set; }

        public string? MediaSourceId { get; set; }

        public int? MaxHeight { get; set; }

        public string? VideoCodec { get; set; }

        public long? VideoBitrate { get; set; }

        public string? Hdr { get; set; }

        public string? Container { get; set; }

        public List<AudioReq>? Audio { get; set; }

        public List<int>? Subs { get; set; }

        /// <summary>0.5.43: fast | balanced (default) | best.</summary>
        public string? Effort { get; set; }

        /// <summary>0.5.43: {mode:"bitrate"} (default) or {mode:"cq", level}.</summary>
        public RateReq? Rate { get; set; }

        /// <summary>0.5.43: checked per encoder (DownloadTuning).</summary>
        public AdvancedReq? Advanced { get; set; }
    }

    internal sealed class Job
    {
        public required string Id { get; init; }

        public required Guid UserId { get; init; }

        public required Guid ItemId { get; init; }

        public required List<string> Args { get; init; }

        public required string Part { get; init; }

        public required string Final { get; init; }

        public required string FileName { get; init; }

        public required string Container { get; init; }

        public required double Seconds { get; init; }

        public required long Estimate { get; init; }

        public DateTime Created { get; } = DateTime.UtcNow;

        public string State { get; set; } = "queued";

        public double Progress { get; set; }

        public string? Error { get; set; }

        public DateTime Touched { get; set; } = DateTime.UtcNow;

        public DateTime? Done { get; set; }

        public DateTime? Started { get; set; }

        public bool Software { get; init; }

        public bool Guess { get; init; }

        public TimeSpan Limit { get; init; }

        public CancellationTokenSource Cts { get; } = new();
    }

    private static ApiException Bad(string code, string msg) => new(400, code, msg);

    /// <summary>POST cantv/download: validates, builds the ffmpeg run, queues it.</summary>
    public async Task<object> Create(User user, Request r)
    {
        if (!Enabled)
        {
            throw new ApiException(503, "disabled", "server downloads are turned off");
        }

        if (!user.HasPermission(PermissionKind.EnableContentDownloading))
        {
            throw new ApiException(403, "not_allowed", "this account may not download");
        }

        if (!Guid.TryParse(r.ItemId, out var itemId) || _library.GetItemById(itemId) is not Video item || !item.IsVisible(user))
        {
            throw new ApiException(404, "not_found", "no such video");
        }

        var all = _sources.GetStaticMediaSources(item, false, user);
        var src = string.IsNullOrEmpty(r.MediaSourceId)
            ? all.FirstOrDefault()
            : all.FirstOrDefault(s => Guid.TryParse(s.Id, out var a) && Guid.TryParse(r.MediaSourceId, out var b) && a == b);
        if (src is null || src.Protocol != MediaProtocol.File || src.VideoType is not (null or VideoType.VideoFile) || !File.Exists(src.Path))
        {
            throw new ApiException(404, "no_source", "that version can't be converted (missing, remote, disc folder or ISO)");
        }

        var container = (r.Container ?? "mkv").ToLowerInvariant();
        if (container is not ("mkv" or "mp4"))
        {
            throw Bad("bad_container", "container is mkv or mp4");
        }

        var vcodec = (r.VideoCodec ?? "hevc").ToLowerInvariant();
        if (vcodec is not ("av1" or "hevc" or "h264" or "copy"))
        {
            throw Bad("bad_video_codec", "videoCodec is av1, hevc, h264 or copy");
        }

        var enc = _config.GetEncodingOptions();
        if ((vcodec == "av1" && !enc.AllowAv1Encoding) || (vcodec == "hevc" && !enc.AllowHevcEncoding))
        {
            throw Bad("codec_off", vcodec + " encoding is turned off on this server");
        }

        var audioReq = r.Audio ?? [];
        var subsReq = r.Subs ?? [];
        var converts = vcodec != "copy" || audioReq.Any(a => !string.Equals(a.Codec ?? "copy", "copy", StringComparison.OrdinalIgnoreCase));
        if (converts && !(vcodec == "copy" ? user.HasPermission(PermissionKind.EnableAudioPlaybackTranscoding) : user.HasPermission(PermissionKind.EnableVideoPlaybackTranscoding)))
        {
            throw new ApiException(403, "no_transcoding", "this account may not use server conversions");
        }

        if (audioReq.Count == 0)
        {
            throw Bad("no_audio", "pick at least one audio stream");
        }

        var streams = src.MediaStreams ?? [];
        var video = streams.Where(s => s.Type == MediaStreamType.Video && !s.IsExternal && s.Codec is not ("mjpeg" or "png" or "bmp")).OrderBy(s => s.Index).FirstOrDefault()
            ?? throw new ApiException(404, "no_video", "the file has no video stream");
        var seconds = (src.RunTimeTicks ?? item.RunTimeTicks ?? 0) / 1e7;
        if (seconds <= 0)
        {
            throw new ApiException(422, "no_runtime", "the file's length is unknown (not scanned yet?)");
        }

        lock (_lock)
        {
            var mine = _jobs.Values.Count(j => j.UserId == user.Id && j.State is "queued" or "running");
            if (mine >= PerUser || _jobs.Values.Count(j => j.State == "queued") >= MaxQueued)
            {
                throw mine >= PerUser
                    ? new ApiException(429, "user_limit", $"at most {PerUser} conversions at a time per person")
                    : new ApiException(429, "server_busy", "the server's download queue is full");
            }
        }

        var caps = await CapsAsync().ConfigureAwait(false);
        var id = Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(Dir);
        var ext = container == "mp4" ? ".mp4" : ".mkv";
        var part = Path.Combine(Dir, id + ".part" + ext);
        var final = Path.Combine(Dir, id + ext);
        var (args, estimate, software, guess) = BuildArgs(src, video, vcodec, r, audioReq, subsReq, container, caps, seconds, part);
        var free = new DriveInfo(Dir).AvailableFreeSpace;
        var minFree = (Plugin.Instance?.Configuration.DownloadMinFreeGb ?? 20) * 1024L * 1024 * 1024;
        var pending = _jobs.Values.Where(j => j.State is "queued" or "running").Sum(j => j.Estimate);
        if (free - pending - (long)(estimate * 1.25) < minFree)
        {
            throw new ApiException(507, "no_space", "not enough free space on the server for this conversion right now");
        }

        var job = new Job
        {
            Id = id,
            UserId = user.Id,
            ItemId = item.Id,
            Args = args,
            Part = part,
            Final = final,
            FileName = SafeName(item) + ext,
            Container = container,
            Seconds = seconds,
            Estimate = estimate,
            Software = software,
            Guess = guess,
            Limit = TimeSpan.FromSeconds(Math.Max(software ? 3600 : 1800, seconds * (software ? SwLimitFactor : HwLimitFactor))),
        };
        _jobs[id] = job;
        Pump();
        return Dto(job);
    }

    private static string SafeName(BaseItem item)
    {
        var name = item is MediaBrowser.Controller.Entities.TV.Episode e
            ? $"{e.SeriesName} S{e.ParentIndexNumber ?? 0:00}E{e.IndexNumber ?? 0:00} - {e.Name}"
            : item.ProductionYear is { } y ? $"{item.Name} ({y})" : item.Name;
        var sb = new StringBuilder();
        foreach (var ch in name ?? "download")
        {
            sb.Append(Path.GetInvalidFileNameChars().Contains(ch) || ch is ':' or '/' or '\\' or '?' or '*' or '"' or '<' or '>' or '|' ? ' ' : ch);
        }

        var s = System.Text.RegularExpressions.Regex.Replace(sb.ToString(), @"\s+", " ").Trim();   // "Cyberpunk: Edgerunners" → "Cyberpunk Edgerunners"
        return s.Length == 0 ? "download" : s.Length > 150 ? s[..150].Trim() : s;
    }

    private static readonly HashSet<string> NvdecCodecs = new(StringComparer.OrdinalIgnoreCase) { "hevc", "av1", "vp9", "mpeg2video", "vc1", "vp8" };
    private static readonly HashSet<string> TextSubs = new(StringComparer.OrdinalIgnoreCase) { "subrip", "srt", "ass", "ssa", "webvtt", "vtt", "mov_text", "text" };
    private static readonly HashSet<string> Mp4Audio = new(StringComparer.OrdinalIgnoreCase) { "aac", "ac3", "eac3", "opus", "flac", "mp3", "alac" };

    /// <summary>Default video bitrate (bit/s) for an output height: H.264 2160 30, 1440 16, 1080 8, 720 4, 480 1.5 Mbit/s; HEVC 0.6x, AV1 0.5x (spec §1).</summary>
    private static long DefaultBitrate(int height, string codec)
    {
        double mbps = height >= 2000 ? 30 : height >= 1300 ? 16 : height >= 1000 ? 8 : height >= 700 ? 4 : 1.5;
        mbps *= codec switch { "hevc" => 0.6, "av1" => 0.5, _ => 1.0 };
        return (long)(mbps * 1_000_000);
    }

    private static bool IsHdr(MediaStream v)
        => v.ColorTransfer is "smpte2084" or "arib-std-b67" || v.VideoRange == VideoRange.HDR;

    private (List<string> Args, long Estimate, bool Software, bool Guess) BuildArgs(MediaSourceInfo src, MediaStream video, string vcodec, Request r, List<AudioReq> audioReq,
        List<int> subsReq, string container, Caps caps, double seconds, string output)
    {
        var streams = src.MediaStreams ?? [];
        var a = new List<string> { "-nostdin", "-v", "error", "-nostats", "-progress", "pipe:1", "-y", "-analyzeduration", "200M", "-probesize", "1G" };
        long videoBps;
        var vf = (string?)null;
        var venc = new List<string>();
        var software = false;
        var guess = false;
        string? userEnc = null;   // the video encoder, for ffmpegArgs (null = video copy)
        string? userDl = null;    // NVENC path: the CUDA frames' format to download for a person's -vf
        var userTen = false;
        var fps = video.AverageFrameRate is > 1 and < 300 ? video.AverageFrameRate.Value : video.RealFrameRate is > 1 and < 300 ? video.RealFrameRate.Value : 24.0;

        if (vcodec == "copy")
        {
            videoBps = video.BitRate ?? (src.Bitrate is { } sb ? sb * 8 / 10 : 8_000_000);
            venc.AddRange(["-c:v:0", "copy"]);
            if (container == "mp4" && video.Codec == "hevc")
            {
                venc.AddRange(["-tag:v:0", "hvc1"]);
            }
        }
        else
        {
            var w = video.Width ?? 1920;
            var h = video.Height ?? 1080;
            var maxH = Math.Clamp(r.MaxHeight ?? h, 144, 4320);
            var maxW = (int)Math.Round(maxH * 16.0 / 9.0);
            var scale = Math.Min(1.0, Math.Min((double)maxW / w, (double)maxH / h));
            var ow = Math.Max(2, (int)Math.Round(w * scale / 2) * 2);
            var oh = Math.Max(2, (int)Math.Round(h * scale / 2) * 2);
            var hdrSrc = IsHdr(video);
            var keepHdr = hdrSrc && vcodec != "h264" && !string.Equals(r.Hdr, "sdr", StringComparison.OrdinalIgnoreCase)
                && video.VideoRangeType != VideoRangeType.DOVI;   // DV profile 5 has no HDR10 base: tone-map it
            var tonemap = hdrSrc && !keepHdr;
            videoBps = r.VideoBitrate is > 100_000 ? r.VideoBitrate.Value : DefaultBitrate(oh, vcodec);
            if (r.VideoBitrate is null && video.BitRate is > 0 && videoBps > video.BitRate)
            {
                videoBps = video.BitRate.Value;   // never above the source
            }

            var wantSw = r.Advanced?.Encoder?.ToLowerInvariant() switch
            {
                null or "" or "hw" => false,
                "sw" => true,
                _ => throw new ApiException(400, "bad_advanced", "advanced.encoder is hw or sw"),
            };
            if (wantSw && !SoftwareAllowed)
            {
                throw new ApiException(400, "bad_advanced", "software encoding is turned off on this server");
            }

            var hw = !wantSw && vcodec switch { "av1" => caps.Av1Hw, "hevc" => caps.HevcHw, _ => caps.H264Hw } && (!keepHdr || caps.Hdr10Hw);
            software = !hw;
            var (encArgs, isGuess, tenBit) = EncoderArgs(vcodec, hw, keepHdr, videoBps, fps, r);
            guess = isGuess;
            userEnc = EncoderName(vcodec, hw);
            userTen = tenBit;
            userDl = hw ? (tenBit ? "p010le" : tonemap ? "yuv420p" : "nv12") : null;
            if (hw)
            {
                var cudaDecode = NvdecCodecs.Contains(video.Codec ?? string.Empty) || (video.Codec == "h264" && (video.BitDepth ?? 8) <= 8);
                a.AddRange(["-init_hw_device", "cuda=cu:0", "-filter_hw_device", "cu"]);
                if (cudaDecode)
                {
                    a.AddRange(["-hwaccel", "cuda", "-hwaccel_output_format", "cuda", "-hwaccel_flags", "+unsafe_output"]);
                }

                var chain = new List<string>();
                if (!cudaDecode)
                {
                    chain.Add("format=" + ((video.BitDepth ?? 8) > 8 ? "p010le" : "nv12"));
                    chain.Add("hwupload_cuda");
                }

                if (tonemap)
                {
                    chain.Add($"setparams=color_primaries=bt2020:color_trc={video.ColorTransfer ?? "smpte2084"}:colorspace=bt2020nc");
                    chain.Add($"scale_cuda=w={ow}:h={oh}");
                    chain.Add($"tonemap_cuda=format={(tenBit ? "p010" : "yuv420p")}:p=bt709:t=bt709:m=bt709:tonemap=bt2390:peak=100:desat=0");
                }
                else
                {
                    chain.Add($"scale_cuda=w={ow}:h={oh}:format={(tenBit ? "p010" : "nv12")}");
                }

                vf = string.Join(',', chain);
                venc.AddRange(encArgs);
            }
            else
            {
                // Software fallback (no NVENC for this codec): CPU scale and tone-map (jellyfin-ffmpeg's tonemapx).
                var chain = new List<string> { $"scale={ow}:{oh}" };
                if (tonemap)
                {
                    chain.Add($"setparams=color_primaries=bt2020:color_trc={video.ColorTransfer ?? "smpte2084"}:colorspace=bt2020nc");
                    chain.Add($"tonemapx=tonemap=bt2390:desat=0:peak=100:t=bt709:m=bt709:p=bt709:format={(tenBit ? "yuv420p10le" : "yuv420p")}");
                }
                else
                {
                    chain.Add("format=" + (tenBit ? "yuv420p10le" : "yuv420p"));
                }

                vf = string.Join(',', chain);
                venc.AddRange(encArgs);
                venc.AddRange(["-threads", SoftwareThreads.ToString(CultureInfo.InvariantCulture)]);
            }

            if (keepHdr)
            {
                venc.AddRange(["-color_primaries", video.ColorPrimaries ?? "bt2020", "-color_trc", video.ColorTransfer ?? "smpte2084", "-colorspace", video.ColorSpace ?? "bt2020nc"]);
            }
            else if (tonemap)
            {
                venc.AddRange(["-color_primaries", "bt709", "-color_trc", "bt709", "-colorspace", "bt709"]);
            }

            if (container == "mp4" && vcodec == "hevc")
            {
                venc.AddRange(["-tag:v:0", "hvc1"]);
            }
        }

        // 0.5.44: the person's own options, strict allowlist (DownloadArgs).
        var audioConv = audioReq.Select(x => !string.Equals(x.Codec ?? "copy", "copy", StringComparison.OrdinalIgnoreCase)).ToList();
        var user = ParseFfmpegArgs(r.Advanced?.FfmpegArgs, userEnc, audioConv);
        if (user.Vf is { } uvf)
        {
            vf = userDl is not null
                ? $"{vf},hwdownload,format={userDl},{uvf},format={(userTen ? "p010le" : "nv12")}"
                : $"{vf},{uvf},format={(userTen ? "yuv420p10le" : "yuv420p")}";
        }

        venc.AddRange(user.Video);

        a.AddRange(["-i", "file:" + src.Path]);

        // External subtitle files: one input each.
        var subs = new List<(MediaStream S, string Map)>();
        var inputs = 1;
        foreach (var idx in subsReq.Distinct())
        {
            var s = streams.FirstOrDefault(x => x.Index == idx && x.Type == MediaStreamType.Subtitle)
                ?? throw Bad("bad_subtitle", $"no subtitle stream {idx}");
            var text = s.IsTextSubtitleStream || TextSubs.Contains(s.Codec ?? string.Empty);
            if (container == "mp4" && !text)
            {
                throw Bad("bitmap_in_mp4", $"subtitle {idx} is a picture subtitle; mp4 takes text subtitles only");
            }

            if (s.IsExternal)
            {
                if (string.IsNullOrEmpty(s.Path) || !File.Exists(s.Path))
                {
                    throw Bad("bad_subtitle", $"subtitle file {idx} is missing");
                }

                a.AddRange(["-i", "file:" + s.Path]);
                subs.Add((s, inputs++ + ":0"));
            }
            else
            {
                subs.Add((s, "0:" + s.Index));
            }
        }

        a.AddRange(["-map", "0:" + video.Index]);
        if (vf is not null)
        {
            a.AddRange(["-vf", vf]);
        }

        a.AddRange(venc);

        long audioBps = 0;
        var ai = 0;
        foreach (var req in audioReq)
        {
            var s = streams.FirstOrDefault(x => x.Index == req.Index && x.Type == MediaStreamType.Audio && !x.IsExternal)
                ?? throw Bad("bad_audio", $"no audio stream {req.Index}");
            var codec = (req.Codec ?? "copy").ToLowerInvariant();
            a.AddRange(["-map", "0:" + s.Index]);
            var k = ai.ToString(CultureInfo.InvariantCulture);
            if (codec == "copy" && (req.SampleRate is not null || req.Layout is not null))
            {
                throw Bad("bad_audio", $"audio {req.Index}: sampleRate and layout need a conversion, not copy");
            }

            if (codec == "copy")
            {
                if (container == "mp4" && !Mp4Audio.Contains(s.Codec ?? string.Empty))
                {
                    throw Bad("audio_in_mp4", $"audio {req.Index} ({s.Codec}) can't be copied into mp4; convert it or use mkv");
                }

                a.AddRange(["-c:a:" + k, "copy"]);
                audioBps += s.BitRate ?? 640_000;
            }
            else
            {
                var srcCh = s.Channels ?? 2;
                var maxCh = codec switch { "ac3" or "eac3" => 6, _ => 8 };
                var wantCh = req.Layout switch
                {
                    null => req.Channels ?? srcCh,
                    "stereo" => 2,
                    "5.1" => 6,
                    "7.1" => 8,
                    _ => throw Bad("bad_audio", $"audio {req.Index}: layout is stereo, 5.1 or 7.1"),
                };
                if (req.Layout is "7.1" && maxCh < 8)
                {
                    throw Bad("bad_audio", $"audio {req.Index}: {codec} goes up to 5.1");
                }

                var ch = Math.Clamp(wantCh, 1, Math.Min(srcCh, maxCh));
                var kbps = req.Kbps ?? codec switch
                {
                    "ac3" => ch > 2 ? 448 : 192,
                    "eac3" => ch > 2 ? 640 : 224,
                    "opus" => ch > 6 ? 384 : ch > 2 ? 256 : 128,
                    _ => ch > 6 ? 512 : ch > 2 ? 384 : 160,
                };
                kbps = Math.Clamp(kbps, 32, codec == "ac3" ? 640 : 1536);
                var name = codec switch { "aac" => "aac", "ac3" => "ac3", "eac3" => "eac3", "opus" => "libopus", _ => throw Bad("bad_audio_codec", "audio codec is copy, aac, ac3, eac3 or opus") };
                a.AddRange(["-c:a:" + k, name, "-b:a:" + k, kbps + "k", "-ac:a:" + k, ch.ToString(CultureInfo.InvariantCulture)]);
                if (req.SampleRate is { } sr)
                {
                    a.AddRange(["-ar:a:" + k, sr is 44100 or 48000 ? sr.ToString(CultureInfo.InvariantCulture) : throw Bad("bad_audio", $"audio {req.Index}: sampleRate is 44100 or 48000")]);
                }
                else if (codec == "opus")
                {
                    a.AddRange(["-ar:a:" + k, "48000"]);
                }
                if (codec == "opus" && ch > 2)
                {
                    a.AddRange(["-mapping_family:a:" + k, "1"]);
                }

                audioBps += kbps * 1000L;
            }

            a.AddRange(["-disposition:a:" + k, ai == 0 ? "default" : "0"]);
            ai++;
        }

        a.AddRange(user.Audio);
        if (user.Af is { } uaf)
        {
            a.AddRange(["-filter:a", uaf]);
        }

        var si = 0;
        foreach (var (s, map) in subs)
        {
            var k = si.ToString(CultureInfo.InvariantCulture);
            a.AddRange(["-map", map, "-c:s:" + k, container == "mp4" ? "mov_text" : "copy"]);
            if (s.IsExternal)
            {
                if (!string.IsNullOrEmpty(s.Language))
                {
                    a.AddRange(["-metadata:s:s:" + k, "language=" + s.Language]);
                }

                if (!string.IsNullOrEmpty(s.Title))
                {
                    a.AddRange(["-metadata:s:s:" + k, "title=" + s.Title]);
                }
            }

            a.AddRange(["-disposition:s:" + k, s.IsForced ? "forced" : "0"]);
            si++;
        }

        if (container == "mkv" && subs.Any(x => x.S.Codec is "ass" or "ssa"))
        {
            a.AddRange(["-map", "0:t?", "-c:t", "copy"]);   // the fonts ASS subtitles use
        }

        a.AddRange(["-map_metadata", "0", "-map_chapters", "0", "-max_muxing_queue_size", "4096"]);
        if (container == "mp4")
        {
            a.AddRange(["-movflags", "+faststart", "-f", "mp4"]);
        }
        else
        {
            a.AddRange(["-f", "matroska"]);
        }

        a.Add(output);
        var estimate = (long)((videoBps + audioBps) / 8.0 * seconds * 1.02);
        if (src.Size is > 0 && estimate > src.Size && vcodec == "copy")
        {
            estimate = src.Size.Value;
        }

        if (guess && r.VideoBitrate is null)
        {
            estimate = (long)(estimate * 0.8);   // CQ: no target size; a rough guess from the default bitrate
        }

        return (a, estimate, software, guess);
    }

    private void Pump()
    {
        lock (_lock)
        {
            var running = _jobs.Values.Count(j => j.State == "running" && !j.Software);
            var runningSw = _jobs.Values.Count(j => j.State == "running" && j.Software);
            foreach (var j in _jobs.Values.Where(j => j.State == "queued").OrderBy(j => j.Created))
            {
                if (j.Software ? runningSw >= MaxSoftwareJobs : running >= MaxJobs)
                {
                    continue;
                }

                j.State = "running";
                j.Started = DateTime.UtcNow;
                if (j.Software)
                {
                    runningSw++;
                }
                else
                {
                    running++;
                }

                _ = Task.Run(() => RunJob(j));
            }
        }
    }

    private async Task RunJob(Job j)
    {
        var nice = File.Exists("/usr/bin/nice") ? "/usr/bin/nice" : null;
        var psi = new ProcessStartInfo(nice ?? _encoder.EncoderPath) { RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false };
        if (nice is not null)
        {
            psi.ArgumentList.Add("-n");
            psi.ArgumentList.Add(j.Software ? "19" : "15");
            psi.ArgumentList.Add(_encoder.EncoderPath);
        }

        j.Args.ForEach(psi.ArgumentList.Add);
        var stderr = new StringBuilder();
        try
        {
            using var p = Process.Start(psi)!;
            p.ErrorDataReceived += (_, e) =>
            {
                if (e.Data is { } line && stderr.Length < 8000)
                {
                    stderr.AppendLine(line);
                }
            };
            p.BeginErrorReadLine();
            using var reg = j.Cts.Token.Register(() =>
            {
                try
                {
                    p.Kill(true);
                }
                catch (Exception)
                {
                    // already gone
                }
            });

            using var limit = new Timer(_ =>
            {
                j.Error = $"took longer than this server allows ({j.Limit.TotalHours:0.#} h)";
                try
                {
                    p.Kill(true);
                }
                catch (Exception)
                {
                    // already gone
                }
            }, null, j.Limit, Timeout.InfiniteTimeSpan);

            string? line;
            while ((line = await p.StandardOutput.ReadLineAsync().ConfigureAwait(false)) is not null)
            {
                if (line.StartsWith("out_time_us=", StringComparison.Ordinal) && long.TryParse(line.AsSpan(12), out var us) && us > 0)
                {
                    j.Progress = Math.Clamp(us / 1e6 / j.Seconds, 0, 0.999);
                }
            }

            await p.WaitForExitAsync().ConfigureAwait(false);
            if (j.Cts.IsCancellationRequested)
            {
                return;
            }

            if (p.ExitCode != 0 || !File.Exists(j.Part) || new FileInfo(j.Part).Length == 0)
            {
                var last = stderr.ToString().Trim().Split('\n').LastOrDefault()?.Trim() ?? string.Empty;
                j.Error ??= "conversion failed (ffmpeg exit " + p.ExitCode + "): " + (last.Length > 300 ? last[..300] : last);
                j.State = "failed";
                j.Done = DateTime.UtcNow;
                Delete(j.Part);
                _log.LogWarning("[cantv-comments] downloads: a conversion failed (exit {Code})", p.ExitCode);
                return;
            }

            File.Move(j.Part, j.Final, true);
            j.Progress = 1;
            j.State = "done";
            j.Done = DateTime.UtcNow;
            j.Touched = DateTime.UtcNow;
            _log.LogInformation("[cantv-comments] downloads: a conversion finished in {Min:0.0} min", (DateTime.UtcNow - j.Created).TotalMinutes);
        }
        catch (Exception e)
        {
            j.Error = "conversion failed to start";
            j.State = "failed";
            j.Done = DateTime.UtcNow;
            Delete(j.Part);
            _log.LogWarning(e, "[cantv-comments] downloads: a conversion failed to start");
        }
        finally
        {
            Pump();
        }
    }

    private static void Delete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception)
        {
            // gone already or busy; the startup clean-up catches it
        }
    }

    private void Cancel(Job j, string why)
    {
        if (j.State is "queued" or "running")
        {
            j.State = "cancelled";
            j.Error = why;
            j.Done = DateTime.UtcNow;
        }

        j.Cts.Cancel();
        _jobs.TryRemove(j.Id, out _);
        _ = Task.Run(async () =>
        {
            await Task.Delay(1500).ConfigureAwait(false);   // let ffmpeg die before removing its file
            Delete(j.Part);
            Delete(j.Final);
        });
    }

    private void Sweep()
    {
        var now = DateTime.UtcNow;
        foreach (var j in _jobs.Values)
        {
            if (j.State is "queued" or "running" && now - j.Touched > PollGrace)
            {
                Cancel(j, "the app stopped asking");
                _log.LogInformation("[cantv-comments] downloads: dropped a conversion nobody was polling");
            }
            else if (j.State is "done" or "failed" && now - j.Touched > KeepDone)
            {
                Cancel(j, "expired");
            }
        }

        Pump();
    }

    internal Job Own(User user, string id)
    {
        if (_jobs.TryGetValue(id, out var j) && j.UserId == user.Id)
        {
            j.Touched = DateTime.UtcNow;
            return j;
        }

        throw new ApiException(404, "not_found", "no such download job");
    }

    public object Status(User user, string id) => Dto(Own(user, id));

    public IEnumerable<object> Mine(User user)
        => _jobs.Values.Where(j => j.UserId == user.Id).OrderBy(j => j.Created).Select(j => { j.Touched = DateTime.UtcNow; return Dto(j); }).ToList();

    public void Delete(User user, string id) => Cancel(Own(user, id), "cancelled");

    /// <summary>The finished file: (path, content type, download name), or 409 while it isn't ready.</summary>
    internal (string Path, string Type, string Name) File_(User user, string id)
    {
        var j = Own(user, id);
        if (j.State != "done" || !File.Exists(j.Final))
        {
            throw new ApiException(409, "not_ready", j.State == "failed" ? j.Error ?? "failed" : "the file isn't ready yet");
        }

        return (j.Final, j.Container == "mp4" ? "video/mp4" : "video/x-matroska", j.FileName);
    }

    private static object Dto(Job j)
    {
        long bytes = 0;
        try
        {
            var f = j.State == "done" ? j.Final : j.Part;
            bytes = File.Exists(f) ? new FileInfo(f).Length : 0;
        }
        catch (IOException)
        {
        }

        return new
        {
            id = j.Id,
            itemId = j.ItemId.ToString("N"),
            state = j.State,
            progress = Math.Round(j.Progress, 4),
            bytes,
            estimateBytes = j.State == "done" ? bytes : j.Estimate,
            estimateIsGuess = j.State != "done" && j.Guess,
            software = j.Software,
            etaSeconds = j.State == "running" && j.Started is { } st && j.Progress > 0.01 && (DateTime.UtcNow - st).TotalSeconds > 5
                ? (int?)Math.Round((DateTime.UtcNow - st).TotalSeconds * (1 - j.Progress) / j.Progress)
                : null,
            error = j.Error,
            fileName = j.FileName,
            container = j.Container,
            createdAt = j.Created,
        };
    }
}
