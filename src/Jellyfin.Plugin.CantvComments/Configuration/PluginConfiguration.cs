using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.CantvComments.Configuration;

public class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>Users who can read but never write (comments, reactions, ratings, reports). For example a shared demo account.
    /// Defaults below are for a fresh install on any server (0.5.55); this server's config file sets every value explicitly.</summary>
    public string[] ReadOnlyUserIds { get; set; } = [];

    /// <summary>"all" = image links from any https host render inline; "allowlist" = only hosts in EmbedAllowlist.</summary>
    public string EmbedMode { get; set; } = "allowlist";

    public string[] EmbedAllowlist { get; set; } = ["media.giphy.com", "i.giphy.com"];

    /// <summary>Accounts whose parental cap score is below this never receive NSFW comments (PG-13 = 13).</summary>
    public int RestrictedBelowScore { get; set; } = 13;

    /// <summary>Path of a root-only file holding the GIPHY API key (never the key itself).</summary>
    public string GiphyKeyFile { get; set; } = string.Empty;

    public int MaxBodyLength { get; set; } = 2000;

    /// <summary>
    /// Optional file (container path, e.g. /config/plugins/configurations/cantv-comments/omdb.key, mode 600, owned by
    /// the Jellyfin user) holding the owner's own OMDb API key. Only used for titles Jellyfin's own OMDb
    /// cache (/cache/omdb) doesn't have. Empty = never call OMDb from this plugin.
    /// </summary>
    public string OmdbKeyFile { get; set; } = string.Empty;

    /// <summary>
    /// File (container path, mode 600, owned by the Jellyfin user) holding a TMDB API key. Used only for "next episode"
    /// lookups by TMDB id (when a show's next episode airs, and whether it's a finale). Empty = episodes-only guess.
    /// </summary>
    public string TmdbKeyFile { get; set; } = "/config/plugins/configurations/cantv-comments/tmdb.key";

    // ---------------- admin page (0.5.0) ----------------

    /// <summary>Posting new comments and replies (reading always works). Off = everyone is read-only.</summary>
    public bool CommentsPostingEnabled { get; set; } = true;

    /// <summary>Preview clips and trailers for everyone (hover cards, Home banner, details). Off = stills only.</summary>
    public bool PreviewsEnabled { get; set; } = true;

    /// <summary>Which preview kinds may play. Only ever a subset of hook, clip, teaser, trailer (the owner's allow-list).</summary>
    public string[] PreviewKinds { get; set; } = ["hook", "clip", "teaser", "trailer"];

    /// <summary>Titles without clips fall back to their store trailer (hover cards, Home banner).</summary>
    public bool StoreTrailerFallback { get; set; } = true;

    /// <summary>A later season's clips and trailers wait until the earlier seasons are finished.</summary>
    public bool SeasonGate { get; set; } = true;

    /// <summary>Most promotions one person gets at a time (Home banner).</summary>
    public int PromoMax { get; set; } = 5;

    /// <summary>"New episode" / "New season" / "Just added" look back this many days.</summary>
    public int NewWindowDays { get; set; } = 14;

    /// <summary>Besides admin promotions, offer "New episode" / "New season" of shows the person is watching.</summary>
    public bool AutoNewForYou { get; set; } = true;

    /// <summary>
    /// Home banner: each viewer's own Seerr requests that arrived (until watched, or 3 days), before the promotions (owner,
    /// Dec 1 2026). Off until the owner confirms (Seerr can't tell a person's own requests from ones made with the API key,
    /// which count as the admin's).
    /// </summary>
    public bool RequestedSlides { get; set; }

    /// <summary>Seerr's address as seen from the Jellyfin container (LAN, never public). Read-only API calls. Empty = no Seerr.</summary>
    public string SeerrUrl { get; set; } = string.Empty;

    /// <summary>File (container path, mode 600) holding Seerr's API key; it never leaves the server.</summary>
    public string SeerrKeyFile { get; set; } = "/config/plugins/configurations/cantv-comments/seerr.key";

    /// <summary>"Open in app" (feature `handoff`): the web's button hands the signed-in person to Selfish with a one-time ticket.</summary>
    public bool HandoffEnabled { get; set; } = true;

    /// <summary>Administrator accounts may use "Open in app" too (owner, Dec 1 2026: yes, with this switch).</summary>
    public bool HandoffAllowAdmins { get; set; } = true;

    /// <summary>"Sign in another device" (0.5.47, feature `signinLinks`): one-time 10-minute links + QR that sign Selfish in as the
    /// person on another device. Owner: every account and profile, admins too. Off until cantv.us's policy text is live.</summary>
    public bool SigninLinksEnabled { get; set; }

    /// <summary>"Continue in browser" (0.5.47, feature `handoffStart`): the app opens cantv/handoff/start, the person confirms on
    /// the web, and the app gets a PKCE-bound ticket. Off until cantv.us's policy text is live.</summary>
    public bool HandoffStartEnabled { get; set; }

    /// <summary>Server-side download conversions (feature `download`, 0.5.41): one file with every chosen dub and subtitle.</summary>
    public bool DownloadsEnabled { get; set; } = true;

    /// <summary>Conversions running at once (owner, Dec 3 2026: the 4070 Ti's driver allows 8 NVENC sessions; 3 leaves room for playback).</summary>
    public int DownloadMaxJobs { get; set; } = 3;

    /// <summary>A conversion doesn't start if the cache disk would drop under this many GB free.</summary>
    public int DownloadMinFreeGb { get; set; } = 20;

    /// <summary>CPU conversions (advanced.encoder "sw") at once; 0 turns software encoding off.</summary>
    public int DownloadMaxSoftwareJobs { get; set; } = 1;

    /// <summary>Threads per CPU conversion.</summary>
    public int DownloadSoftwareThreads { get; set; } = 8;

    /// <summary>"Allow custom ffmpeg options" (0.5.44): advanced.ffmpegArgs, a strict allowlist of output options and filters (DownloadArgs).</summary>
    public bool AllowFfmpegArgs { get; set; }

    /// <summary>
    /// Hours added to each show's own release time (the earliest its episodes have landed here) in "New episodes drop on
    /// Saturday ~3pm", so the time shown is when the episode is surely on the server. 0–48.
    /// </summary>
    public int ScheduleDelayHours { get; set; } = 0;

    /// <summary>Below this share of anime in their history, anime-aware promotions of anime titles are skipped.</summary>
    public double AnimeAwareMinShare { get; set; } = 0.1;

    /// <summary>"New" / "New Season" / "New Episodes" tag colour in the apps (#RRGGBB; owner, Nov 27 2026: white).</summary>
    public string BadgeBg { get; set; } = "#FFFFFF";

    /// <summary>The tag's text colour (#RRGGBB).</summary>
    public string BadgeFg { get; set; } = "#141414";

    // ---------------- previews from the library (0.5.16) ----------------

    /// <summary>
    /// The preview store (container path): index.json, clips/&lt;id&gt;/, hls-*/, leadin.json per title. While it's the
    /// default, it's served as /web/trailers (Jellyfin's web folder + the VPS cache); any other folder is served by the
    /// plugin itself at /cantv/clips/store/.
    /// </summary>
    public string PreviewStoreDir { get; set; } = "/jellyfin/jellyfin-web/trailers";

    /// <summary>Clips someone drops into a title's trailers/ or clips/ folder play as previews by themselves. Off by default: it writes
    /// MP4 copies into AutoClipDir on the media disk.</summary>
    public bool AutoClipsEnabled { get; set; }

    /// <summary>Where the plugin writes its MP4 copies of MKV clips (stream copy, never re-encoded). HDD (owner rule).</summary>
    public string AutoClipDir { get; set; } = "/media/.cantv-autoclips";

    /// <summary>Hand-dropped clips wait this long after Jellyfin finds them (a pipeline may still be working on them).</summary>
    public int AutoClipMinAgeHours { get; set; } = 24;

    /// <summary>Title ids or clip (extra) ids, 32-hex, that never auto-play.</summary>
    public string[] AutoClipExclude { get; set; } = [];

    /// <summary>Per-preview start times set by an admin, winning over the measured lead-in.</summary>
    public StartOverride[] StartOverrides { get; set; } = [];
}

/// <summary>One admin-set preview start: Id = a clip's extraId (32-hex) or a store preview's "trailer-…" id.</summary>
public class StartOverride
{
    public string Id { get; set; } = string.Empty;

    public double Start { get; set; }

    /// <summary>What it is, for the admin list ("Title - Trailer").</summary>
    public string Label { get; set; } = string.Empty;
}
