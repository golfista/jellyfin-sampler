using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.CantvComments.Services;

/// <summary>
/// 0.5.44 (owner via Selfish, Dec 4 2026): `advanced.ffmpegArgs`, a STRICT ALLOWLIST for everyone (admins included). The text is
/// split into tokens here (no shell, ever), every token must be a known output option followed by one value that passes its rule,
/// and -vf / -af graphs are parsed into single filter chains whose filters and parameters come from fixed tables (none of them
/// opens a file or a socket). Anything else is a 400 naming the token. The result is a list of arguments the server builds itself.
/// </summary>
public sealed partial class DownloadService
{
    internal const int FfArgsMaxLength = 1000;

    internal sealed record FfArgs(List<string> Video, List<string> Audio, string? Vf, string? Af);

    private static ApiException BadFf(string why) => new(400, "bad_ffmpeg_args", "advanced.ffmpegArgs: " + why);

    // ---------- value rules ----------

    private static readonly Rule Expr = new("expr");
    private static readonly Rule Bitrate = new("bitrate", 16_000, 300_000_000);
    private static readonly Rule AudioBitrate = new("bitrate", 16_000, 1_536_000);
    private static readonly Rule Ratio = new("ratio");
    private static readonly Rule Color = new("color");
    private static readonly Rule Points = new("points");
    private static readonly Rule Db = new("db");
    private static readonly Rule PanArgs = new("pan");

    private static bool Check(Rule rule, string v)
    {
        switch (rule.Kind)
        {
            case "expr":
                // ffmpeg expressions (iw/2, trunc(ow/a/2)*2, -2): letters, digits and arithmetic only.
                return v.Length <= 64 && Regex.IsMatch(v, @"^[A-Za-z0-9_(\-][A-Za-z0-9_.+\-*/()]*$") && !v.Contains("//", StringComparison.Ordinal);
            case "bitrate":
                var m = Regex.Match(v, @"^([0-9]{1,9})(\.[0-9]{1,3})?([kKM]?)$");
                if (!m.Success)
                {
                    return false;
                }

                var n = double.Parse(m.Groups[1].Value + m.Groups[2].Value, CultureInfo.InvariantCulture) * (m.Groups[3].Value switch { "k" or "K" => 1e3, "M" => 1e6, _ => 1 });
                return n >= rule.Min && n <= rule.Max;
            case "ratio":
                return Regex.IsMatch(v, @"^[0-9]{1,5}([/:.][0-9]{1,5})?$");
            case "color":
                return Regex.IsMatch(v, @"^(#|0x)?[0-9a-fA-F]{6}([0-9a-fA-F]{2})?$") || Regex.IsMatch(v, "^[a-z]{3,20}$");
            case "points":
                return v.Length <= 200 && Regex.IsMatch(v, @"^[0-9.]+/[0-9.]+( [0-9.]+/[0-9.]+)*$");
            case "db":
                return Regex.IsMatch(v, @"^-?[0-9]{1,3}(\.[0-9]{1,3})?(dB)?$");
            case "pan":
                return v.Length <= 300 && Regex.IsMatch(v, @"^(mono|stereo|2\.1|3\.0|4\.0|quad|5\.0|5\.1|6\.1|7\.1|[1-8]c)(\|[A-Za-z0-9]{1,4}\s*[=<]\s*[A-Za-z0-9.*+\- ]{1,60})+$");
            default:
                return rule.Ok(v);
        }
    }

    private static object DescribeRule(Rule r) => r.Kind switch
    {
        "expr" => new { type = "expr", note = "ffmpeg expression: letters, digits, + - * / ( ) ." },
        "bitrate" => new { type = "bitrate", min = r.Min, max = r.Max, note = "e.g. 4000000, 4000k, 4M" },
        "ratio" => new { type = "ratio", note = "e.g. 16/9, 1" },
        "color" => new { type = "color", note = "name or #RRGGBB" },
        "points" => new { type = "points", note = "x/y x/y ..." },
        "db" => new { type = "db", note = "e.g. 0.8 or -3dB" },
        "pan" => new { type = "pan", note = "layout|out=in+0.5*in|..." },
        "pairnum" => new { type = "pair", min = r.Min, max = r.Max },
        _ => r.Describe(),
    };

    // ---------- filters ----------

    internal sealed record Filter(string[] Positional, Dictionary<string, Rule> Params);

    private static Filter F(string[] positional, params (string Name, Rule Rule)[] p)
        => new(positional, p.ToDictionary(x => x.Name, x => x.Rule, StringComparer.Ordinal));

    private static readonly string[] ColorNames = ["black", "white", "gray"];
    private static readonly Rule Primaries = Rule.Of("bt709", "bt2020", "smpte170m", "bt470bg", "input");
    private static readonly Rule Transfer = Rule.Of("bt709", "smpte2084", "arib-std-b67", "smpte170m", "linear", "bt2020-10", "input");
    private static readonly Rule Matrix = Rule.Of("bt709", "bt2020nc", "bt2020c", "smpte170m", "bt470bg", "input");
    private static readonly Rule Range = Rule.Of("tv", "pc", "limited", "full", "input");
    private static readonly Rule PixFmts = new("pixfmts");

    /// <summary>Video filters a person may add after the server's own scaling/tone-mapping (CPU frames).</summary>
    internal static readonly Dictionary<string, Filter> VideoFilters = new(StringComparer.Ordinal)
    {
        ["scale"] = F(["w", "h"], ("w", Expr), ("h", Expr), ("width", Expr), ("height", Expr),
            ("flags", Rule.Of("bicubic", "bilinear", "lanczos", "spline", "neighbor", "area", "bicublin", "gauss", "sinc", "fast_bilinear")),
            ("force_original_aspect_ratio", Rule.Of("disable", "decrease", "increase")), ("force_divisible_by", Rule.Int(1, 64))),
        ["crop"] = F(["w", "h", "x", "y"], ("w", Expr), ("h", Expr), ("x", Expr), ("y", Expr), ("exact", Bool01)),
        ["pad"] = F(["w", "h", "x", "y", "color"], ("w", Expr), ("h", Expr), ("x", Expr), ("y", Expr), ("color", Color)),
        ["fps"] = F(["fps"], ("fps", Rule.Num(1, 240)), ("round", Rule.Of("zero", "inf", "down", "up", "near"))),
        ["setsar"] = F(["r"], ("r", Ratio), ("sar", Ratio), ("ratio", Ratio), ("max", Rule.Int(1, 1000))),
        ["setdar"] = F(["r"], ("r", Ratio), ("dar", Ratio), ("ratio", Ratio), ("max", Rule.Int(1, 1000))),
        ["format"] = F(["pix_fmts"], ("pix_fmts", PixFmts)),
        ["unsharp"] = F(["lx", "ly", "la", "cx", "cy", "ca"],
            ("lx", Rule.Int(3, 23)), ("ly", Rule.Int(3, 23)), ("la", Rule.Num(-2, 5)), ("cx", Rule.Int(3, 23)), ("cy", Rule.Int(3, 23)), ("ca", Rule.Num(-2, 5)),
            ("luma_msize_x", Rule.Int(3, 23)), ("luma_msize_y", Rule.Int(3, 23)), ("luma_amount", Rule.Num(-2, 5)),
            ("chroma_msize_x", Rule.Int(3, 23)), ("chroma_msize_y", Rule.Int(3, 23)), ("chroma_amount", Rule.Num(-2, 5))),
        ["hqdn3d"] = F(["luma_spatial", "chroma_spatial", "luma_tmp", "chroma_tmp"],
            ("luma_spatial", Rule.Num(0, 100)), ("chroma_spatial", Rule.Num(0, 100)), ("luma_tmp", Rule.Num(0, 100)), ("chroma_tmp", Rule.Num(0, 100))),
        ["nlmeans"] = F(["s", "p", "pc", "r", "rc"], ("s", Rule.Num(1, 30)), ("p", Rule.Int(1, 99)), ("pc", Rule.Int(0, 99)), ("r", Rule.Int(1, 99)), ("rc", Rule.Int(0, 99))),
        ["bm3d"] = F([], ("sigma", Rule.Num(0, 99999)), ("block", Rule.Int(8, 64)), ("bstep", Rule.Int(1, 64)), ("group", Rule.Int(1, 256)),
            ("range", Rule.Int(1, 2147)), ("mstep", Rule.Int(1, 64)), ("thmse", Rule.Num(0, 999)), ("hdthr", Rule.Num(0, 999)),
            ("estim", Rule.Of("basic", "final")), ("planes", Rule.Int(0, 15))),
        ["deband"] = F([], ("1thr", Rule.Num(0.00003, 0.5)), ("2thr", Rule.Num(0.00003, 0.5)), ("3thr", Rule.Num(0.00003, 0.5)), ("4thr", Rule.Num(0.00003, 0.5)),
            ("range", Rule.Int(-128, 128)), ("direction", Rule.Num(-6.3, 6.3)), ("blur", Bool01), ("coupling", Bool01)),
        ["gradfun"] = F(["strength", "radius"], ("strength", Rule.Num(0.51, 64)), ("radius", Rule.Int(4, 32))),
        ["eq"] = F([], ("contrast", Rule.Num(-1000, 1000)), ("brightness", Rule.Num(-1, 1)), ("saturation", Rule.Num(0, 3)), ("gamma", Rule.Num(0.1, 10)),
            ("gamma_r", Rule.Num(0.1, 10)), ("gamma_g", Rule.Num(0.1, 10)), ("gamma_b", Rule.Num(0.1, 10)), ("gamma_weight", Rule.Num(0, 1))),
        ["colorlevels"] = F([], new[] { "rimin", "gimin", "bimin", "rimax", "gimax", "bimax", "romin", "gomin", "bomin", "romax", "gomax", "bomax" }
            .Select(k => (k, Rule.Num(-1, 1))).Append(("preserve", Rule.Of("none", "lum", "max", "avg", "sum", "nrm", "pwr"))).ToArray()),
        ["curves"] = F([], ("preset", Rule.Of("none", "color_negative", "cross_process", "darker", "increase_contrast", "lighter", "linear_contrast",
            "medium_contrast", "negative", "strong_contrast", "vintage")), ("master", Points), ("m", Points), ("red", Points), ("r", Points),
            ("green", Points), ("g", Points), ("blue", Points), ("b", Points), ("all", Points)),
        ["tonemap"] = F(["tonemap"], ("tonemap", Rule.Of("none", "linear", "gamma", "clip", "reinhard", "hable", "mobius")), ("param", Rule.Num(0, 100)),
            ("desat", Rule.Num(0, 10)), ("peak", Rule.Num(0, 10000))),
        ["zscale"] = F(["w", "h"], ("w", Expr), ("h", Expr), ("t", Transfer), ("transfer", Transfer), ("tin", Transfer), ("transferin", Transfer),
            ("m", Matrix), ("matrix", Matrix), ("min", Matrix), ("matrixin", Matrix), ("p", Primaries), ("primaries", Primaries),
            ("pin", Primaries), ("primariesin", Primaries), ("r", Range), ("range", Range), ("rin", Range), ("rangein", Range),
            ("npl", Rule.Num(1, 10000)), ("dither", Rule.Of("none", "ordered", "random", "error_diffusion")),
            ("filter", Rule.Of("point", "bilinear", "bicubic", "spline16", "spline36", "lanczos"))),
        ["yadif"] = F(["mode", "parity", "deint"], ("mode", Rule.Int(0, 3)), ("parity", Rule.Int(-1, 1)), ("deint", Rule.Int(0, 1))),
        ["bwdif"] = F(["mode", "parity", "deint"], ("mode", Rule.Int(0, 1)), ("parity", Rule.Int(-1, 1)), ("deint", Rule.Int(0, 1))),
        ["hflip"] = F([]),
        ["vflip"] = F([]),
        ["transpose"] = F(["dir"], ("dir", Rule.Of("0", "1", "2", "3", "cclock_flip", "clock", "cclock", "clock_flip")),
            ("passthrough", Rule.Of("none", "portrait", "landscape"))),
    };

    /// <summary>Audio filters (applied to every converted audio track).</summary>
    internal static readonly Dictionary<string, Filter> AudioFilters = new(StringComparer.Ordinal)
    {
        ["aresample"] = F(["sample_rate"], ("sample_rate", Rule.Of("22050", "24000", "32000", "44100", "48000", "88200", "96000")),
            ("resampler", Rule.Of("swr")), ("async", Rule.Int(0, 100000))),
        ["loudnorm"] = F([], ("I", Rule.Num(-70, -5)), ("i", Rule.Num(-70, -5)), ("LRA", Rule.Num(1, 50)), ("lra", Rule.Num(1, 50)),
            ("TP", Rule.Num(-9, 0)), ("tp", Rule.Num(-9, 0)), ("offset", Rule.Num(-99, 99)), ("linear", Rule.Of("true", "false")),
            ("dual_mono", Rule.Of("true", "false")), ("measured_I", Rule.Num(-99, 0)), ("measured_LRA", Rule.Num(0, 99)),
            ("measured_TP", Rule.Num(-99, 99)), ("measured_thresh", Rule.Num(-99, 0))),
        ["volume"] = F(["volume"], ("volume", Db), ("precision", Rule.Of("fixed", "float", "double")),
            ("replaygain", Rule.Of("drop", "ignore", "track", "album"))),
        ["dynaudnorm"] = F([], ("f", Rule.Int(10, 8000)), ("g", Rule.Int(3, 301)), ("p", Rule.Num(0, 1)), ("m", Rule.Num(1, 100)), ("r", Rule.Num(0, 1)),
            ("n", Bool01), ("c", Bool01), ("b", Bool01), ("s", Rule.Num(0, 30))),
        ["acompressor"] = F([], ("level_in", Rule.Num(0.015625, 64)), ("mode", Rule.Of("downward", "upward")), ("threshold", Rule.Num(0.000976563, 1)),
            ("ratio", Rule.Num(1, 20)), ("attack", Rule.Num(0.01, 2000)), ("release", Rule.Num(0.01, 9000)), ("makeup", Rule.Num(1, 64)),
            ("knee", Rule.Num(1, 8)), ("link", Rule.Of("average", "maximum")), ("detection", Rule.Of("peak", "rms")), ("mix", Rule.Num(0, 1))),
        ["highpass"] = F(["f"], ("f", Rule.Num(1, 96000)), ("frequency", Rule.Num(1, 96000)), ("p", Rule.Of("1", "2")), ("poles", Rule.Of("1", "2")),
            ("t", Rule.Of("h", "q", "o", "s", "k")), ("width_type", Rule.Of("h", "q", "o", "s", "k")), ("w", Rule.Num(0, 99999)), ("width", Rule.Num(0, 99999)),
            ("m", Rule.Num(0, 1)), ("mix", Rule.Num(0, 1))),
        ["lowpass"] = F(["f"], ("f", Rule.Num(1, 96000)), ("frequency", Rule.Num(1, 96000)), ("p", Rule.Of("1", "2")), ("poles", Rule.Of("1", "2")),
            ("t", Rule.Of("h", "q", "o", "s", "k")), ("width_type", Rule.Of("h", "q", "o", "s", "k")), ("w", Rule.Num(0, 99999)), ("width", Rule.Num(0, 99999)),
            ("m", Rule.Num(0, 1)), ("mix", Rule.Num(0, 1))),
        ["pan"] = F(["args"], ("args", PanArgs)),
    };

    private static readonly HashSet<string> PixFmtNames = new(StringComparer.Ordinal) { "yuv420p", "yuv420p10le", "nv12", "p010le", "yuv422p", "yuv422p10le", "yuv444p", "yuv444p10le", "gbrpf32le", "gbrp" };

    /// <summary>Parses "f1=a:b,f2=k=v" against a filter table. One chain only: no labels, no ';', no quotes or escapes.</summary>
    private static string ParseGraph(string graph, Dictionary<string, Filter> table, string kind)
    {
        if (graph.Length > 600)
        {
            throw BadFf($"-{kind} is too long");
        }

        foreach (var ch in new[] { '[', ']', ';', '\\', '\'', '"', '`', '$', '\n', '\r' })
        {
            if (graph.Contains(ch, StringComparison.Ordinal))
            {
                throw BadFf($"-{kind}: '{ch}' isn't allowed (one simple chain of filters only)");
            }
        }

        var outFilters = new List<string>();
        foreach (var raw in graph.Split(','))
        {
            var f = raw.Trim();
            if (f.Length == 0)
            {
                throw BadFf($"-{kind}: empty filter");
            }

            var eq = f.IndexOf('=', StringComparison.Ordinal);
            var name = eq < 0 ? f : f[..eq];
            var args = eq < 0 ? string.Empty : f[(eq + 1)..];
            if (!table.TryGetValue(name, out var spec))
            {
                throw BadFf($"filter '{name}' isn't allowed in -{kind}");
            }

            var parts = new List<string>();
            if (args.Length > 0)
            {
                if (name == "pan")
                {
                    if (!Check(PanArgs, args))
                    {
                        throw BadFf("pan: bad channel mapping");
                    }

                    outFilters.Add("pan=" + args);
                    continue;
                }

                var pos = 0;
                var named = false;
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var a in args.Split(':'))
                {
                    var kv = a.Split('=', 2);
                    string key, val;
                    if (kv.Length == 2)
                    {
                        key = kv[0].Trim();
                        val = kv[1].Trim();
                        named = true;
                    }
                    else
                    {
                        if (named || pos >= spec.Positional.Length)
                        {
                            throw BadFf($"{name}: unexpected value '{a}' (use name=value)");
                        }

                        key = spec.Positional[pos++];
                        val = a.Trim();
                    }

                    if (!spec.Params.TryGetValue(key, out var rule))
                    {
                        throw BadFf($"{name}: parameter '{key}' isn't allowed");
                    }

                    var ok = rule.Kind == "pixfmts"
                        ? val.Split('|').All(PixFmtNames.Contains)
                        : Check(rule, val);
                    if (!ok || val.Length == 0)
                    {
                        throw BadFf($"{name}: bad value for '{key}'");
                    }

                    if (!seen.Add(key))
                    {
                        throw BadFf($"{name}: '{key}' given twice");
                    }

                    parts.Add(key + "=" + val);
                }
            }

            outFilters.Add(parts.Count == 0 ? name : name + "=" + string.Join(':', parts));
        }

        return string.Join(',', outFilters);
    }

    // ---------- options ----------

    /// <summary>Video output options: rule per encoder ("*" = every encoder). Value rules that depend on the encoder are built below.</summary>
    private static Rule? VideoRule(string opt, string enc)
    {
        var nv = enc.EndsWith("_nvenc", StringComparison.Ordinal);
        var svt = enc == "libsvtav1";
        return opt switch
        {
            "b" or "maxrate" or "minrate" => Bitrate,
            "bufsize" => svt ? null : new Rule("bitrate", 16_000, 600_000_000),
            "preset" => nv ? Rule.Of(NvPresets) : svt ? Rule.Int(0, 13) : Rule.Of(X26xPresets),
            "tune" => enc switch { "libx264" => Rule.Of("film", "animation", "grain"), "libx265" => Rule.Of("animation", "grain"), _ => null },
            "g" => Rule.Int(1, 1200),
            "keyint_min" => nv ? null : Rule.Int(1, 1200),
            "bf" => svt ? null : nv ? Rule.Int(0, 4) : Rule.Int(0, 16),
            "refs" => enc == "libx264" ? Rule.Int(1, 16) : null,
            "profile" => enc switch
            {
                "h264_nvenc" or "libx264" => Rule.Of("baseline", "main", "high"),
                "hevc_nvenc" or "libx265" => Rule.Of("main", "main10"),
                _ => null,
            },
            "level" => enc switch
            {
                "h264_nvenc" or "libx264" => Rule.Of("3.0", "3.1", "4.0", "4.1", "4.2", "5.0", "5.1", "5.2", "6.0", "6.1", "6.2"),
                "hevc_nvenc" => Rule.Of("3", "3.1", "4", "4.1", "5", "5.1", "5.2", "6", "6.1", "6.2"),
                "av1_nvenc" => Rule.Of("4.0", "4.1", "5.0", "5.1", "5.2", "5.3", "6.0", "6.1", "6.2", "6.3"),
                _ => null,
            },
            "pix_fmt" => nv ? null : enc == "libx264" ? Rule.Of("yuv420p") : Rule.Of("yuv420p", "yuv420p10le"),
            "color_primaries" => Rule.Of("bt709", "bt2020", "smpte170m", "bt470bg"),
            "color_trc" => Rule.Of("bt709", "smpte2084", "arib-std-b67", "smpte170m", "bt2020-10"),
            "colorspace" => Rule.Of("bt709", "bt2020nc", "smpte170m", "bt470bg"),
            "color_range" => Rule.Of("tv", "pc"),
            "sc_threshold" => enc == "libx264" ? Rule.Int(0, 100) : null,
            "rc-lookahead" => nv ? Rule.Int(0, 32) : enc == "libx264" ? Rule.Int(0, 250) : null,
            "spatial-aq" or "temporal-aq" => nv ? Bool01 : null,
            "aq-strength" => nv ? Rule.Int(1, 15) : enc == "libx264" ? Rule.Num(0, 3) : null,
            "aq-mode" => enc == "libx264" ? Rule.Int(0, 3) : null,
            "multipass" => nv ? Rule.Of("disabled", "qres", "fullres") : null,
            "rc" => nv ? Rule.Of("vbr", "cbr", "constqp") : null,
            "crf" => nv ? null : svt ? Rule.Int(1, 63) : Rule.Int(0, 51),
            "cq" => nv ? Rule.Int(0, 51) : null,
            "qp" => svt ? Rule.Int(1, 63) : Rule.Int(0, 51),
            "qmin" or "qmax" => nv || enc == "libx264" ? Rule.Int(0, 51) : null,
            "b_ref_mode" or "weighted_pred" or "nonref_p" or "no-scenecut" or "b_adapt" or "strict_gop" or "tier"
                => nv ? Params["nvenc"][opt] : null,
            "x264-params" => enc == "libx264" ? new Rule("encparams") : null,
            "x265-params" => enc == "libx265" ? new Rule("encparams") : null,
            "svtav1-params" => svt ? new Rule("encparams") : null,
            _ => null,
        };
    }

    private static readonly string[] VideoOptionNames =
    [
        "b", "maxrate", "minrate", "bufsize", "preset", "tune", "g", "keyint_min", "bf", "refs", "profile", "level", "pix_fmt",
        "color_primaries", "color_trc", "colorspace", "color_range", "sc_threshold", "rc-lookahead", "spatial-aq", "temporal-aq",
        "aq-strength", "aq-mode", "multipass", "rc", "crf", "cq", "qp", "qmin", "qmax", "b_ref_mode", "weighted_pred", "nonref_p",
        "no-scenecut", "b_adapt", "strict_gop", "tier", "x264-params", "x265-params", "svtav1-params",
    ];

    private static readonly Dictionary<string, Rule> AudioOptions = new(StringComparer.Ordinal)
    {
        ["b"] = AudioBitrate,
        ["ar"] = Rule.Of("22050", "24000", "32000", "44100", "48000", "88200", "96000"),
        ["ac"] = Rule.Int(1, 8),
    };

    /// <summary>Splits on whitespace; "double" or 'single' quotes group one token. No escapes, no shell.</summary>
    private static List<string> Tokenize(string s)
    {
        var tokens = new List<string>();
        var cur = new StringBuilder();
        var inToken = false;
        char quote = '\0';
        foreach (var ch in s)
        {
            if (ch is '\\' or '`' or '$' or '\0' || char.IsControl(ch) && ch is not (' ' or '\t'))
            {
                throw BadFf($"character '{(char.IsControl(ch) ? "\\x" + ((int)ch).ToString("x2", CultureInfo.InvariantCulture) : ch.ToString())}' isn't allowed");
            }

            if (quote != '\0')
            {
                if (ch == quote)
                {
                    quote = '\0';
                }
                else
                {
                    cur.Append(ch);
                }

                continue;
            }

            if (ch is '"' or '\'')
            {
                quote = ch;
                inToken = true;
            }
            else if (ch is ' ' or '\t')
            {
                if (inToken)
                {
                    tokens.Add(cur.ToString());
                    cur.Clear();
                    inToken = false;
                }
            }
            else
            {
                cur.Append(ch);
                inToken = true;
            }
        }

        if (quote != '\0')
        {
            throw BadFf("unclosed quote");
        }

        if (inToken)
        {
            tokens.Add(cur.ToString());
        }

        return tokens;
    }

    private static readonly Regex Protocolish = new(@"^[A-Za-z][A-Za-z0-9+.\-]{1,15}:(?!$)|://|^/|^~|\.\.", RegexOptions.Compiled);

    /// <summary>
    /// Checks the free-text options. enc = the video encoder that will run, or null for a video copy. audio = per output audio
    /// track whether it's converted (true) or copied. Returns arguments to append (video opts as -opt:v:0, audio as -opt:a:N).
    /// </summary>
    internal static FfArgs ParseFfmpegArgs(string? text, string? enc, IReadOnlyList<bool> audio)
    {
        var res = new FfArgs([], [], null, null);
        if (string.IsNullOrWhiteSpace(text))
        {
            return res;
        }

        if (Plugin.Instance?.Configuration.AllowFfmpegArgs == false)
        {
            throw BadFf("turned off on this server");
        }

        if (text.Length > FfArgsMaxLength)
        {
            throw BadFf($"longer than {FfArgsMaxLength} characters");
        }

        var t = Tokenize(text);
        string? vf = null, af = null;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < t.Count; i += 2)
        {
            var tok = t[i];
            var m = Regex.Match(tok, @"^-([a-z0-9_\-]{1,20})(?::([va]))?(?::([0-9]{1,2}))?$");
            if (!m.Success)
            {
                throw BadFf($"'{Short(tok)}' isn't an option (options start with -, each followed by one value)");
            }

            var name = m.Groups[1].Value;
            var spec = m.Groups[2].Success ? m.Groups[2].Value : null;
            int? idx = m.Groups[3].Success ? int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture) : null;
            if (i + 1 >= t.Count)
            {
                throw BadFf($"'{tok}' needs a value");
            }

            var val = t[i + 1];
            if (val.Length == 0 || val.Length > 600)
            {
                throw BadFf($"'{tok}': empty or too long value");
            }

            if (name is "filter_complex" or "lavfi" or "filter_complex_script" or "filter_script")
            {
                throw BadFf($"'{tok}' isn't allowed; use -vf / -af with one chain");
            }

            if (name is "vf" or "af" || (name == "filter" && spec is not null))
            {
                var isVideo = name == "vf" || (name == "filter" && spec == "v");
                if (idx is not null && !(isVideo && idx == 0))
                {
                    throw BadFf($"'{tok}': filters apply to the video, or to every converted audio track");
                }

                if (isVideo)
                {
                    if (enc is null)
                    {
                        throw BadFf("-vf needs a video conversion (videoCodec isn't copy)");
                    }

                    if (vf is not null)
                    {
                        throw BadFf("-vf given twice");
                    }

                    vf = ParseGraph(val, VideoFilters, "vf");
                }
                else
                {
                    if (audio.Count == 0 || audio.Any(c => !c))
                    {
                        throw BadFf("-af needs every chosen audio track converted (not copy)");
                    }

                    if (af is not null)
                    {
                        throw BadFf("-af given twice");
                    }

                    af = ParseGraph(val, AudioFilters, "af");
                }

                continue;
            }

            if (Protocolish.IsMatch(val) && !(name.EndsWith("-params", StringComparison.Ordinal)))
            {
                throw BadFf($"'{Short(val)}' looks like a path or URL");
            }

            // Audio: -b:a[:N], -ar[:a[:N]], -ac[:a[:N]].
            var isAudioOpt = spec == "a" || (spec is null && name is "ar" or "ac");
            if (isAudioOpt)
            {
                if (!AudioOptions.TryGetValue(name, out var arule))
                {
                    throw BadFf($"'{tok}' isn't an allowed audio option");
                }

                if (!Check(arule, val))
                {
                    throw BadFf($"bad value '{Short(val)}' for {tok}");
                }

                var targets = idx is { } n ? [n] : Enumerable.Range(0, audio.Count).Where(k => audio[k]).ToList();
                foreach (var k in targets)
                {
                    if (k >= audio.Count)
                    {
                        throw BadFf($"'{tok}': there are only {audio.Count} audio tracks (0-based)");
                    }

                    if (!audio[k])
                    {
                        throw BadFf($"'{tok}': audio track {k} is copied, not converted");
                    }

                    if (!seen.Add("a" + k + name))
                    {
                        throw BadFf($"'{tok}' sets something twice");
                    }

                    res.Audio.AddRange([$"-{name}:a:{k}", val]);
                }

                if (targets.Count == 0)
                {
                    throw BadFf($"'{tok}': no converted audio track to apply it to");
                }

                continue;
            }

            // Video: -opt, -opt:v, -opt:v:0 (and -b:v).
            if ((name == "b" && spec != "v") || (spec is not null && spec != "v") || (idx is not null && idx != 0))
            {
                throw BadFf($"'{tok}' isn't an allowed option (video options take :v or :v:0)");
            }

            if (enc is null)
            {
                throw BadFf($"'{tok}' needs a video conversion (videoCodec isn't copy)");
            }

            if (!VideoOptionNames.Contains(name))
            {
                throw BadFf($"'{tok}' isn't an allowed option");
            }

            var rule = VideoRule(name, enc) ?? throw BadFf($"'{tok}' isn't available for {enc}");
            var ok = rule.Kind == "encparams" ? EncParamsOk(enc, val) : Check(rule, val);
            if (!ok)
            {
                throw BadFf($"bad value '{Short(val)}' for {tok} ({enc})");
            }

            if (!seen.Add("v" + name))
            {
                throw BadFf($"'{tok}' given twice");
            }

            res.Video.AddRange([$"-{name}:v:0", val]);
        }

        return res with { Vf = vf, Af = af };
    }

    private static string Short(string s) => s.Length > 40 ? s[..40] + "…" : s;

    private static bool EncParamsOk(string enc, string val)
    {
        if (!Params.TryGetValue(enc, out var table))
        {
            return false;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var part in val.Split(':', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var kv = part.Split('=', 2);
            if (kv.Length != 2 || !table.TryGetValue(kv[0], out var rule) || !seen.Add(kv[0]))
            {
                return false;
            }

            if (!(rule.Kind == "pairnum" ? PairNum(kv[1], rule.Max) : rule.Ok(kv[1])))
            {
                return false;
            }
        }

        return seen.Count > 0;
    }

    /// <summary>GET options: the option and filter tables, so the apps can check as the person types.</summary>
    internal static object FfArgsSupport()
    {
        var encs = new[] { "av1_nvenc", "hevc_nvenc", "h264_nvenc", "libsvtav1", "libx265", "libx264" };
        object Filters(Dictionary<string, Filter> t) => t.ToDictionary(
            kv => kv.Key,
            kv => (object)new
            {
                positional = kv.Value.Positional,
                @params = kv.Value.Params.ToDictionary(p => p.Key, p => p.Value.Kind == "pixfmts" ? new { type = "enum", values = PixFmtNames.ToArray(), separator = "|" } : DescribeRule(p.Value)),
            });
        return new
        {
            maxLength = FfArgsMaxLength,
            syntax = "-option value pairs; quotes group a value; no shell. Video options as -opt, -opt:v or -opt:v:0; audio -b:a[:N], -ar[:a[:N]], -ac[:a[:N]] (N = 0-based among chosen audio, converted tracks only); -vf / -af one chain of allowed filters.",
            video = encs.ToDictionary(e => e, e => VideoOptionNames.Select(n => (n, r: VideoRule(n, e))).Where(x => x.r is not null)
                .ToDictionary(x => x.n, x => x.r!.Kind == "encparams" ? (object)new { type = "encoderParams", keys = "see advanced.<encoder>.encoderParams" } : DescribeRule(x.r!))),
            audio = AudioOptions.ToDictionary(kv => kv.Key, kv => DescribeRule(kv.Value)),
            videoFilters = Filters(VideoFilters),
            audioFilters = Filters(AudioFilters),
            notes = new[]
            {
                "Your -vf runs after the server's own scaling and tone-mapping, on CPU frames, and the result is converted back to the encoder's pixel format.",
                "Options given here override the matching advanced / preset values.",
                "Refused: -i, -map, -c, -f, -y, -filter_complex, output files, paths, URLs, and every option or filter not listed.",
            },
        };
    }
}
