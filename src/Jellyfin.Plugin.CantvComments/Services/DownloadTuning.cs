using System.Globalization;
using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.CantvComments.Services;

/// <summary>
/// 0.5.43 (owner via Selfish, Dec 4 2026): download presets `effort` and `rate`, and an `advanced` object for people who know
/// encoding. Everything is checked against fixed tables per encoder; nothing the app sends reaches ffmpeg as free text.
/// `encoderParams` ("k=v:k=v") is split and each key/value checked against <see cref="Params"/> (keys that read or write files,
/// such as x265 csv/analysis-*/dolby-vision-rpu or SVT fgs-table, are not in the tables). Unknown keys or values → 400.
/// </summary>
public sealed partial class DownloadService
{
    public sealed class RateReq
    {
        public string? Mode { get; set; }

        public int? Level { get; set; }
    }

    public sealed class AdvancedReq
    {
        /// <summary>"hw" (NVENC, default when available) or "sw" (x264 / x265 / SVT-AV1 on the CPU, one at a time).</summary>
        public string? Encoder { get; set; }

        public string? Preset { get; set; }

        public string? Tune { get; set; }

        /// <summary>NVENC only: true = fullres, or "qres" / "fullres" / "disabled".</summary>
        public System.Text.Json.JsonElement? Multipass { get; set; }

        public string? Rc { get; set; }

        public int? MaxrateKbps { get; set; }

        public int? BufsizeKbps { get; set; }

        public int? Cq { get; set; }

        public string? Profile { get; set; }

        public int? BitDepth { get; set; }

        public double? KeyintSec { get; set; }

        public int? Bframes { get; set; }

        public int? Lookahead { get; set; }

        public bool? Aq { get; set; }

        public string? EncoderParams { get; set; }

        public string? FfmpegArgs { get; set; }
    }

    /// <summary>A value rule: whole numbers in a range, decimals in a range, a fixed list, or a pair "a,b" of whole numbers.</summary>
    internal sealed record Rule(string Kind, double Min = 0, double Max = 0, string[]? Values = null)
    {
        public static Rule Int(int min, int max) => new("int", min, max);

        public static Rule Num(double min, double max) => new("number", min, max);

        public static Rule Of(params string[] v) => new("enum", Values: v);

        public static Rule Pair(int min, int max) => new("pair", min, max);

        public bool Ok(string v)
        {
            var inv = CultureInfo.InvariantCulture;
            switch (Kind)
            {
                case "int":
                    return Regex.IsMatch(v, "^-?[0-9]{1,6}$") && int.Parse(v, inv) is var i && i >= Min && i <= Max;
                case "number":
                    return Regex.IsMatch(v, "^-?[0-9]{1,6}(\\.[0-9]{1,4})?$") && double.Parse(v, inv) is var d && d >= Min && d <= Max;
                case "enum":
                    return Values!.Contains(v, StringComparer.Ordinal);
                case "pair":
                    var p = v.Split(',');
                    return p.Length == 2 && p.All(x => Regex.IsMatch(x, "^-?[0-9]{1,3}$") && int.Parse(x, inv) is var n && n >= Min && n <= Max);
                default:
                    return false;
            }
        }

        public object Describe() => Kind switch
        {
            "enum" => new { type = Kind, values = Values },
            _ => (object)new { type = Kind, min = Min, max = Max },
        };
    }

    // A property, not a field: DownloadArgs.cs's static tables (VideoFilters, AudioFilters) use it, and static fields of a
    // partial class initialise file by file, so a field here was still null when they were built (0.5.55: download/options
    // and every -vf crop/unsharp/deband parse threw NullReferenceException since 0.5.44).
    private static Rule Bool01 => Rule.Of("0", "1");

    /// <summary>encoderParams keys per encoder. NVENC keys become ffmpeg encoder options (-key value); the others go into
    /// -x264-params / -x265-params / -svtav1-params.</summary>
    internal static readonly Dictionary<string, Dictionary<string, Rule>> Params = new()
    {
        ["nvenc"] = new()
        {
            ["temporal-aq"] = Bool01,
            ["aq-strength"] = Rule.Int(1, 15),
            ["b_ref_mode"] = Rule.Of("disabled", "each", "middle"),
            ["weighted_pred"] = Bool01,
            ["nonref_p"] = Bool01,
            ["no-scenecut"] = Bool01,
            ["b_adapt"] = Bool01,
            ["strict_gop"] = Bool01,
            ["tier"] = Rule.Of("main", "high"),
        },
        ["libx264"] = new()
        {
            ["aq-mode"] = Rule.Int(0, 3),
            ["aq-strength"] = Rule.Num(0, 3),
            ["psy-rd"] = new Rule("pairnum", 0, 5),
            ["deblock"] = Rule.Pair(-6, 6),
            ["ref"] = Rule.Int(1, 16),
            ["me"] = Rule.Of("dia", "hex", "umh", "esa"),
            ["subme"] = Rule.Int(0, 11),
            ["trellis"] = Rule.Int(0, 2),
            ["merange"] = Rule.Int(4, 64),
            ["b-adapt"] = Rule.Int(0, 2),
            ["b-pyramid"] = Rule.Of("none", "strict", "normal"),
            ["direct"] = Rule.Of("none", "spatial", "temporal", "auto"),
            ["mbtree"] = Bool01,
            ["rc-lookahead"] = Rule.Int(0, 250),
            ["min-keyint"] = Rule.Int(1, 600),
        },
        ["libx265"] = new()
        {
            ["aq-mode"] = Rule.Int(0, 4),
            ["aq-strength"] = Rule.Num(0, 3),
            ["psy-rd"] = Rule.Num(0, 5),
            ["psy-rdoq"] = Rule.Num(0, 50),
            ["sao"] = Bool01,
            ["limit-sao"] = Bool01,
            ["selective-sao"] = Rule.Int(0, 4),
            ["rd"] = Rule.Int(1, 6),
            ["ctu"] = Rule.Of("16", "32", "64"),
            ["ref"] = Rule.Int(1, 16),
            ["bframes"] = Rule.Int(0, 16),
            ["rc-lookahead"] = Rule.Int(0, 250),
            ["strong-intra-smoothing"] = Bool01,
            ["me"] = Rule.Of("dia", "hex", "umh", "star", "sea"),
            ["subme"] = Rule.Int(0, 7),
            ["merange"] = Rule.Int(4, 256),
            ["rskip"] = Rule.Int(0, 2),
            ["tskip"] = Bool01,
            ["cutree"] = Bool01,
            ["min-keyint"] = Rule.Int(1, 600),
            ["no-sao"] = Bool01,
        },
        ["libsvtav1"] = new()
        {
            ["tune"] = Rule.Int(0, 2),
            ["film-grain"] = Rule.Int(0, 50),
            ["film-grain-denoise"] = Bool01,
            ["enable-overlays"] = Bool01,
            ["scd"] = Bool01,
            ["enable-tf"] = Rule.Int(0, 2),
            ["enable-qm"] = Bool01,
            ["qm-min"] = Rule.Int(0, 15),
            ["qm-max"] = Rule.Int(0, 15),
            ["sharpness"] = Rule.Int(-7, 7),
            ["enable-variance-boost"] = Bool01,
            ["variance-boost-strength"] = Rule.Int(1, 4),
            ["lookahead"] = Rule.Int(0, 120),
            ["irefresh-type"] = Rule.Of("1", "2"),
            ["enable-cdef"] = Bool01,
            ["enable-restoration"] = Bool01,
            ["fast-decode"] = Rule.Int(0, 2),
            ["aq-mode"] = Rule.Int(0, 2),
        },
    };

    private static readonly string[] X26xPresets = ["ultrafast", "superfast", "veryfast", "faster", "fast", "medium", "slow", "slower", "veryslow"];
    private static readonly string[] NvPresets = ["p1", "p2", "p3", "p4", "p5", "p6", "p7"];

    internal static readonly Dictionary<string, int> CqDefault = new() { ["h264"] = 23, ["hevc"] = 26, ["av1"] = 30 };

    /// <summary>The encoder ffmpeg uses for a codec on hardware or software.</summary>
    internal static string EncoderName(string vcodec, bool hw) => (vcodec, hw) switch
    {
        ("av1", true) => "av1_nvenc",
        ("hevc", true) => "hevc_nvenc",
        ("h264", true) => "h264_nvenc",
        ("av1", false) => "libsvtav1",
        ("hevc", false) => "libx265",
        _ => "libx264",
    };

    private static string ParamsKey(string enc) => enc.EndsWith("_nvenc", StringComparison.Ordinal) ? "nvenc" : enc;

    /// <summary>What each encoder accepts in `advanced` (GET options). Field missing = not supported by that encoder.</summary>
    internal static object AdvancedSupport(string enc)
    {
        var nv = enc.EndsWith("_nvenc", StringComparison.Ordinal);
        var d = new Dictionary<string, object>();
        d["preset"] = nv ? Rule.Of(NvPresets).Describe() : enc == "libsvtav1" ? Rule.Int(0, 13).Describe() : Rule.Of(X26xPresets).Describe();
        if (enc == "libx264")
        {
            d["tune"] = Rule.Of("film", "animation", "grain").Describe();
        }
        else if (enc == "libx265")
        {
            d["tune"] = Rule.Of("animation", "grain").Describe();
        }

        if (nv)
        {
            d["multipass"] = Rule.Of("disabled", "qres", "fullres").Describe();
            d["rc"] = Rule.Of("vbr", "cbr").Describe();
        }
        else
        {
            d["rc"] = Rule.Of("vbr").Describe();
        }

        d["maxrateKbps"] = Rule.Int(100, 200_000).Describe();
        if (enc != "libsvtav1")
        {
            d["bufsizeKbps"] = Rule.Int(100, 400_000).Describe();
        }

        d["cq"] = (enc == "libsvtav1" ? Rule.Int(1, 63) : Rule.Int(0, 51)).Describe();
        switch (enc)
        {
            case "h264_nvenc":
            case "libx264":
                d["profile"] = Rule.Of("baseline", "main", "high").Describe();
                d["bitDepth"] = Rule.Of("8").Describe();
                break;
            case "hevc_nvenc":
            case "libx265":
                d["profile"] = Rule.Of("main", "main10").Describe();
                d["bitDepth"] = Rule.Of("8", "10").Describe();
                break;
            default:
                d["bitDepth"] = Rule.Of("8", "10").Describe();
                break;
        }

        d["keyintSec"] = Rule.Num(0.5, 20).Describe();
        if (enc != "libsvtav1")
        {
            d["bframes"] = (nv ? Rule.Int(0, 4) : Rule.Int(0, 16)).Describe();
        }

        d["lookahead"] = (nv ? Rule.Int(0, 32) : enc == "libsvtav1" ? Rule.Int(0, 120) : Rule.Int(0, 250)).Describe();
        if (enc != "libsvtav1")
        {
            d["aq"] = new { type = "bool" };
        }

        d["encoderParams"] = new
        {
            syntax = nv ? "key=value:key=value (NVENC encoder options)" : "key=value:key=value (" + enc.Replace("lib", string.Empty, StringComparison.Ordinal) + "-params)",
            keys = Params[ParamsKey(enc)].ToDictionary(kv => kv.Key, kv => kv.Value.Kind == "pairnum" ? new { type = "pair", min = kv.Value.Min, max = kv.Value.Max } : kv.Value.Describe()),
        };
        return d;
    }

    private static ApiException BadAdv(string field, string why) => new(400, "bad_advanced", $"advanced.{field}: {why}");

    /// <summary>Video encoder arguments for one job (after the filter chain). Returns the args and whether the size is a guess (CQ).</summary>
    internal static (List<string> Args, bool Guess, bool TenBit) EncoderArgs(string vcodec, bool hw, bool keepHdr, long videoBps, double fps, Request r)
    {
        var enc = EncoderName(vcodec, hw);
        var nv = hw;
        var adv = r.Advanced ?? new AdvancedReq();
        var inv = CultureInfo.InvariantCulture;
        var args = new List<string> { "-c:v:0", enc };
        var effort = (r.Effort ?? "balanced").ToLowerInvariant();
        if (effort is not ("fast" or "balanced" or "best"))
        {
            throw new ApiException(400, "bad_effort", "effort is fast, balanced or best");
        }

        // Preset: advanced wins over effort.
        string preset;
        if (adv.Preset is { } ps)
        {
            var ok = nv ? NvPresets.Contains(ps) : enc == "libsvtav1" ? Rule.Int(0, 13).Ok(ps) : X26xPresets.Contains(ps);
            preset = ok ? ps : throw BadAdv("preset", $"'{ps}' isn't a {enc} preset");
        }
        else
        {
            preset = nv ? effort switch { "fast" => "p2", "best" => "p7", _ => "p5" }
                : enc == "libsvtav1" ? effort switch { "fast" => "10", "best" => "4", _ => "7" }
                : effort switch { "fast" => "veryfast", "best" => "slow", _ => "medium" };
        }

        args.AddRange(["-preset", preset]);
        if (nv)
        {
            args.AddRange(["-tune", "hq"]);
        }

        if (adv.Tune is { } tune)
        {
            var allowed = enc switch { "libx264" => new[] { "film", "animation", "grain" }, "libx265" => new[] { "animation", "grain" }, _ => Array.Empty<string>() };
            args.AddRange(["-tune", allowed.Contains(tune) ? tune : throw BadAdv("tune", allowed.Length == 0 ? $"{enc} has no tune" : $"'{tune}' isn't one of {string.Join(", ", allowed)}")]);
        }

        // Multipass (NVENC only).
        string? multipass = effort == "best" && nv ? "fullres" : null;
        if (adv.Multipass is { } mp)
        {
            if (!nv)
            {
                throw BadAdv("multipass", $"{enc} doesn't do multipass here");
            }

            multipass = mp.ValueKind switch
            {
                System.Text.Json.JsonValueKind.True => "fullres",
                System.Text.Json.JsonValueKind.False => "disabled",
                System.Text.Json.JsonValueKind.String when mp.GetString() is "disabled" or "qres" or "fullres" => mp.GetString(),
                _ => throw BadAdv("multipass", "true, false, disabled, qres or fullres"),
            };
        }

        if (multipass is not null)
        {
            args.AddRange(["-multipass", multipass]);
        }

        // Rate control.
        var mode = (r.Rate?.Mode ?? (adv.Cq is not null ? "cq" : "bitrate")).ToLowerInvariant();
        if (mode is not ("bitrate" or "cq"))
        {
            throw new ApiException(400, "bad_rate", "rate.mode is bitrate or cq");
        }

        var rc = adv.Rc?.ToLowerInvariant();
        if (rc is not null && rc != "vbr" && !(nv && rc == "cbr"))
        {
            throw BadAdv("rc", nv ? "vbr or cbr" : $"{enc} takes vbr only");
        }

        var maxBps = adv.MaxrateKbps is { } mk ? (Rule.Int(100, 200_000).Ok(mk.ToString(inv)) ? mk * 1000L : throw BadAdv("maxrateKbps", "100 to 200000")) : (long?)null;
        var bufBps = adv.BufsizeKbps is { } bk ? (enc != "libsvtav1" && Rule.Int(100, 400_000).Ok(bk.ToString(inv)) ? bk * 1000L : throw BadAdv("bufsizeKbps", enc == "libsvtav1" ? "SVT-AV1 has no bufsize" : "100 to 400000")) : (long?)null;
        var guess = false;
        if (mode == "cq")
        {
            if (rc == "cbr")
            {
                throw BadAdv("rc", "cbr doesn't go with cq");
            }

            var level = adv.Cq ?? r.Rate?.Level ?? CqDefault[vcodec];
            var range = enc == "libsvtav1" ? Rule.Int(1, 63) : Rule.Int(0, 51);
            if (!range.Ok(level.ToString(inv)))
            {
                throw new ApiException(400, "bad_rate", $"cq level for {enc} is {range.Min}–{range.Max}");
            }

            var l = level.ToString(inv);
            if (nv)
            {
                args.AddRange(["-rc", "vbr", "-cq", l, "-b:v", "0"]);
            }
            else
            {
                args.AddRange(["-crf", l]);
            }

            if (maxBps is { } m)
            {
                args.AddRange(["-maxrate", m.ToString(inv)]);
                if (enc != "libsvtav1")
                {
                    args.AddRange(["-bufsize", (bufBps ?? m * 2).ToString(inv)]);
                }
            }

            guess = true;
        }
        else
        {
            var b = videoBps.ToString(inv);
            var max = maxBps ?? (rc == "cbr" ? videoBps : videoBps * 3 / 2);
            if (nv)
            {
                args.AddRange(["-rc", rc ?? "vbr", "-b:v", b, "-maxrate", max.ToString(inv), "-bufsize", (bufBps ?? max * 2).ToString(inv)]);
            }
            else if (enc == "libsvtav1")
            {
                args.AddRange(["-b:v", b]);
                if (maxBps is { } m)
                {
                    args.AddRange(["-maxrate", m.ToString(inv)]);
                }
            }
            else
            {
                args.AddRange(["-b:v", b, "-maxrate", max.ToString(inv), "-bufsize", (bufBps ?? max * 2).ToString(inv)]);
            }
        }

        // Bit depth and profile.
        var depth = adv.BitDepth ?? (keepHdr ? 10 : 8);
        if (depth is not (8 or 10) || (depth == 10 && vcodec == "h264"))
        {
            throw BadAdv("bitDepth", vcodec == "h264" ? "H.264 here is 8-bit only" : "8 or 10");
        }

        if (keepHdr && depth == 8)
        {
            throw BadAdv("bitDepth", "keeping HDR needs 10-bit (or hdr:\"sdr\")");
        }

        var profile = adv.Profile ?? vcodec switch { "hevc" => depth == 10 ? "main10" : "main", "h264" => "high", _ => null };
        if (adv.Profile is { } pr)
        {
            var allowed = vcodec switch { "h264" => new[] { "baseline", "main", "high" }, "hevc" => new[] { "main", "main10" }, _ => Array.Empty<string>() };
            if (!allowed.Contains(pr))
            {
                throw BadAdv("profile", allowed.Length == 0 ? "AV1 has only its main profile" : $"'{pr}' isn't one of {string.Join(", ", allowed)}");
            }

            if (vcodec == "hevc" && (pr == "main10") != (depth == 10))
            {
                throw BadAdv("profile", "main10 goes with bitDepth 10, main with 8");
            }
        }

        if (profile is not null)
        {
            args.AddRange(["-profile:v:0", profile]);
        }

        if (depth == 10 && enc == "av1_nvenc")
        {
            args.AddRange(["-highbitdepth", "1"]);
        }

        // GOP, B-frames, lookahead, AQ.
        var gop = adv.KeyintSec is { } ks
            ? (Rule.Num(0.5, 20).Ok(ks.ToString(inv)) ? (int)Math.Max(1, Math.Round(ks * fps)) : throw BadAdv("keyintSec", "0.5 to 20"))
            : (int)Math.Round(10 * fps);
        args.AddRange(["-g", gop.ToString(inv)]);
        // NVENC refuses weighted prediction with B-frames, and H.264 baseline has none.
        var noB = (nv && Regex.IsMatch(adv.EncoderParams ?? string.Empty, @"(^|:)\s*weighted_pred\s*=\s*1")) || profile == "baseline";
        if (noB && adv.Bframes is > 0)
        {
            throw BadAdv("bframes", profile == "baseline" ? "the baseline profile has no B-frames" : "NVENC can't use weighted_pred with B-frames");
        }

        if (noB && adv.Bframes is null)
        {
            args.AddRange(["-bf", "0"]);
        }

        if (adv.Bframes is { } bf)
        {
            if (enc == "libsvtav1" || bf < 0 || bf > (nv ? 4 : 16))
            {
                throw BadAdv("bframes", enc == "libsvtav1" ? "SVT-AV1 sets its own" : $"0 to {(nv ? 4 : 16)}");
            }

            args.AddRange(["-bf", bf.ToString(inv)]);
        }

        var x26xParams = new List<string>();
        var svtParams = new List<string>();
        var la = adv.Lookahead ?? (nv ? 32 : (int?)null);
        if (la is { } lv)
        {
            var max = nv ? 32 : enc == "libsvtav1" ? 120 : 250;
            if (lv < 0 || lv > max)
            {
                throw BadAdv("lookahead", $"0 to {max}");
            }

            if (nv || enc == "libx264")
            {
                args.AddRange(["-rc-lookahead", lv.ToString(inv)]);
            }
            else if (enc == "libx265")
            {
                x26xParams.Add("rc-lookahead=" + lv.ToString(inv));
            }
            else
            {
                svtParams.Add("lookahead=" + lv.ToString(inv));
            }
        }

        var aq = adv.Aq ?? (nv ? true : (bool?)null);
        if (aq is { } aqv)
        {
            if (enc == "libsvtav1")
            {
                throw BadAdv("aq", "use encoderParams aq-mode for SVT-AV1");
            }

            if (nv)
            {
                args.AddRange(["-spatial-aq", aqv ? "1" : "0"]);
            }
            else if (enc == "libx264")
            {
                args.AddRange(["-aq-mode", aqv ? "1" : "0"]);
            }
            else
            {
                x26xParams.Add("aq-mode=" + (aqv ? "2" : "0"));
            }
        }

        // encoderParams: checked key by key.
        if (!string.IsNullOrWhiteSpace(adv.EncoderParams))
        {
            var table = Params[ParamsKey(enc)];
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var part in adv.EncoderParams.Split(':', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var kv = part.Split('=', 2);
                var k = kv[0];
                if (!table.TryGetValue(k, out var rule))
                {
                    throw BadAdv("encoderParams", $"'{k}' isn't an allowed {enc} option");
                }

                if (kv.Length != 2 || !(rule.Kind == "pairnum" ? PairNum(kv[1], rule.Max) : rule.Ok(kv[1])))
                {
                    throw BadAdv("encoderParams", $"bad value for '{k}'");
                }

                if (!seen.Add(k))
                {
                    throw BadAdv("encoderParams", $"'{k}' given twice");
                }

                if (nv)
                {
                    if (k == "tier" && vcodec != "hevc")
                    {
                        throw BadAdv("encoderParams", "tier is for HEVC only");
                    }

                    args.AddRange(["-" + k, kv[1]]);
                }
                else if (enc == "libsvtav1")
                {
                    svtParams.Add(k + "=" + kv[1]);
                }
                else
                {
                    x26xParams.Add(k + "=" + kv[1]);
                }
            }
        }

        if (x26xParams.Count > 0)
        {
            args.AddRange([enc == "libx265" ? "-x265-params" : "-x264-params", string.Join(':', x26xParams)]);
        }

        if (svtParams.Count > 0)
        {
            args.AddRange(["-svtav1-params", string.Join(':', svtParams)]);
        }

        return (args, guess, depth == 10);
    }

    private static bool PairNum(string v, double max)
    {
        var p = v.Split(',');
        return p.Length is 1 or 2 && p.All(x => Regex.IsMatch(x, "^[0-9]{1,2}(\\.[0-9]{1,3})?$") && double.Parse(x, CultureInfo.InvariantCulture) <= max);
    }
}
