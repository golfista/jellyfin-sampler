using System.Collections.Concurrent;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;

namespace Jellyfin.Plugin.CantvComments.Services;

/// <summary>
/// The hover card's language flags: what the TITLE (the real movie / show, not the preview clip) offers in audio and
/// subtitles, compared with what this person watches in. Codes are short BCP-47-ish: "ja", "en", "es-419", "es-ES", "pt-BR".
/// </summary>
public sealed class LangService
{
    private static readonly TimeSpan TitleTtl = TimeSpan.FromHours(1);

    private static readonly Dictionary<string, string> Iso2 = new(StringComparer.OrdinalIgnoreCase)
    {
        ["eng"] = "en", ["spa"] = "es", ["jpn"] = "ja", ["fre"] = "fr", ["fra"] = "fr", ["ger"] = "de", ["deu"] = "de",
        ["ita"] = "it", ["por"] = "pt", ["kor"] = "ko", ["chi"] = "zh", ["zho"] = "zh", ["rus"] = "ru", ["tha"] = "th",
        ["pol"] = "pl", ["tur"] = "tr", ["ara"] = "ar", ["hin"] = "hi", ["dut"] = "nl", ["nld"] = "nl", ["swe"] = "sv",
        ["nor"] = "no", ["nob"] = "no", ["dan"] = "da", ["fin"] = "fi", ["cze"] = "cs", ["ces"] = "cs", ["hun"] = "hu",
        ["gre"] = "el", ["ell"] = "el", ["heb"] = "he", ["ind"] = "id", ["may"] = "ms", ["msa"] = "ms", ["vie"] = "vi",
        ["ukr"] = "uk", ["rum"] = "ro", ["ron"] = "ro", ["fil"] = "fil", ["tgl"] = "fil", ["cat"] = "ca",
    };

    private readonly ILibraryManager _library;
    private readonly IUserDataManager _userData;
    private readonly ConcurrentDictionary<Guid, (DateTime At, TitleLangs L)> _titles = new();

    public LangService(ILibraryManager library, IUserDataManager userData)
    {
        _library = library;
        _userData = userData;
    }

    public sealed record TitleLangs(string? Source, HashSet<string> Audio, HashSet<string> Subs);

    /// <summary>"spa" + "Español — Latinoamérica" -> "es-419"; region from the library's track names (and language_ietf).</summary>
    public static string? CodeOf(MediaStream s)
    {
        if (string.IsNullOrEmpty(s.Language) || s.Language is "und" or "zxx" or "mis")
        {
            return null;
        }

        var b = Iso2.TryGetValue(s.Language, out var two) ? two : s.Language.Length >= 2 ? s.Language[..2].ToLowerInvariant() : s.Language;
        var t = ((s.Title ?? string.Empty) + " " + (s.DisplayTitle ?? string.Empty)).ToLowerInvariant();
        return b switch
        {
            "es" when t.Contains("latinoam", StringComparison.Ordinal) || t.Contains("latin america", StringComparison.Ordinal) || t.Contains("latino", StringComparison.Ordinal) => "es-419",
            "es" when t.Contains("españa", StringComparison.Ordinal) || t.Contains("spain", StringComparison.Ordinal) || t.Contains("castellano", StringComparison.Ordinal) => "es-ES",
            "pt" when t.Contains("brasil", StringComparison.Ordinal) || t.Contains("brazil", StringComparison.Ordinal) => "pt-BR",
            "pt" when t.Contains("portugal", StringComparison.Ordinal) => "pt-PT",
            "fr" when t.Contains("canada", StringComparison.Ordinal) => "fr-CA",
            _ => b,
        };
    }

    /// <summary>"spa" / "es-ES" / "en-US" -> short code (region kept only where the library tells variants apart).</summary>
    public static string? Normalize(string? lang)
    {
        if (string.IsNullOrWhiteSpace(lang) || lang == "orig")
        {
            return null;
        }

        var parts = lang.Trim().Split('-', '_');
        var b = Iso2.TryGetValue(parts[0], out var two) ? two : parts[0].ToLowerInvariant();
        if (parts.Length > 1)
        {
            var r = parts[1].ToUpperInvariant();
            if (b == "es")
            {
                return r == "ES" ? "es-ES" : "es-419";
            }

            if (b == "pt")
            {
                return r == "PT" ? "pt-PT" : "pt-BR";
            }

            if (b == "fr" && r == "CA")
            {
                return "fr-CA";
            }
        }

        return b;
    }

    /// <summary>Audio + subtitle languages of the movie file, or of a sample of the show's episodes (one per season + the newest).</summary>
    public TitleLangs ForTitle(BaseItem title, User user)
    {
        if (_titles.TryGetValue(title.Id, out var c) && DateTime.UtcNow - c.At < TitleTtl)
        {
            return c.L;
        }

        var items = new List<BaseItem>();
        if (title is Series)
        {
            var eps = _library.GetItemList(new InternalItemsQuery(user)
            {
                AncestorIds = [title.Id],
                IncludeItemTypes = [BaseItemKind.Episode],
                IsVirtualItem = false,
                Recursive = true,
            }).OfType<Episode>().Where(e => (e.ParentIndexNumber ?? 0) > 0).ToList();
            items.AddRange(eps.GroupBy(e => e.ParentIndexNumber).Select(g => g.OrderBy(e => e.IndexNumber ?? 0).First()));
            items.AddRange(eps.OrderByDescending(e => e.DateCreated).Take(2));
        }
        else
        {
            items.Add(title);
        }

        var audio = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var subs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? source = null;
        foreach (var it in items.DistinctBy(i => i.Id))
        {
            var streams = it.GetMediaStreams();
            var firstAudio = true;
            foreach (var s in streams)
            {
                var code = CodeOf(s);
                if (s.Type == MediaStreamType.Audio)
                {
                    // The library puts the source language first (mkv-mux standard).
                    if (firstAudio && source is null && code is not null)
                    {
                        source = code;
                    }

                    firstAudio = false;
                    if (code is not null && !(s.Title ?? string.Empty).Contains("(AD)", StringComparison.Ordinal))
                    {
                        audio.Add(code);
                    }
                }
                else if (s.Type == MediaStreamType.Subtitle && code is not null && !s.IsForced)
                {
                    subs.Add(code);
                }
            }
        }

        // TMDB's original language (tag-media writes "🌐 Source: Japanese") wins over the first track when present.
        var tag = (title.Tags ?? []).FirstOrDefault(t => t.StartsWith("🌐 Source:", StringComparison.Ordinal));
        if (tag is not null)
        {
            var name = tag["🌐 Source:".Length..].Trim();
            var byName = System.Globalization.CultureInfo.GetCultures(System.Globalization.CultureTypes.NeutralCultures)
                .FirstOrDefault(ci => string.Equals(ci.EnglishName, name, StringComparison.OrdinalIgnoreCase));
            if (byName is not null)
            {
                var two = byName.TwoLetterISOLanguageName;
                source = audio.FirstOrDefault(a => a.Split('-')[0] == two) ?? two;
            }
        }

        var l = new TitleLangs(source, audio, subs);
        _titles[title.Id] = (DateTime.UtcNow, l);
        return l;
    }

    /// <summary>
    /// The card's flags. source: the original language. dub: the person's audio language (from their Jellyfin setting,
    /// else the browser) when it isn't the original. subs: their subtitle language (unless SubtitleMode is None).
    /// </summary>
    public object Flags(BaseItem title, User user, string? browserLang)
    {
        var t = ForTitle(title, user);
        var src = t.Source;
        string Best(HashSet<string> set, string code) => set.Contains(code) ? code : set.FirstOrDefault(a => a.Split('-')[0] == code.Split('-')[0]) ?? code;

        var want = Normalize(user.AudioLanguagePreference) ?? Normalize(browserLang);
        object? dub = null;
        if (want is not null && (src is null || src.Split('-')[0] != want.Split('-')[0]))
        {
            var avail = t.Audio.Contains(want) || t.Audio.Any(a => a.Split('-')[0] == want.Split('-')[0]);
            dub = new { code = avail ? Best(t.Audio, want) : want, available = avail };
        }

        object? subs = null;
        if (user.SubtitleMode != SubtitlePlaybackMode.None)
        {
            var sl = Normalize(user.SubtitleLanguagePreference) ?? want;
            if (sl is not null && !(src is not null && sl.Split('-')[0] == src.Split('-')[0] && dub is null))
            {
                var avail = t.Subs.Contains(sl) || t.Subs.Any(a => a.Split('-')[0] == sl.Split('-')[0]);
                subs = new { code = avail ? Best(t.Subs, sl) : sl, available = avail };
            }
        }

        return new
        {
            source = src,
            dub,
            subs,
        };
    }
}
