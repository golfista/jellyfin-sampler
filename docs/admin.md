# Admin guide

Admins are any Jellyfin administrator. The admin page is **Dashboard → Plugins → Sampler** (also listed in the dashboard sidebar). Every admin route requires elevation.

## Tabs

### Promotions

Put a title at the front of the Home banner (Spotlight) and in apps.

- **Title:** search box over the library.
- **Label:** Recommended / New season / New episode / Just added / custom text. The chip people see is "Recommended by admins", "New season", "New episode", "Just added", or the custom text.
- **Audience:** everyone, a group, or chosen people.
- **Starts / Ends / Priority.**
- **Anime-aware:** shown only to people whose history is at least *Anime-aware below anime share* anime (default 10%).
- **Preview as:** see exactly what one person's banner would get.
- People never see who else got a promotion or which group it targeted.
- A person's own Not interested, Bad and Ass titles are always filtered out.
- With **Auto "new for you"** on, people also get automatic promos: "New episode" or "New season" for shows they're watching.

### Groups

Named lists of people for promotion audiences. Jellyfin has no user groups of its own; these live in the plugin's database.

### Taste

- Every person's ratings, Not interested list and favorites, plus a computed summary: anime share, series vs. movies and top genres.
- Admins can remove or change any of these on someone's behalf.
- Edits are written to the admin log and are not shown to the person.
- The summary is computed on demand and held in memory for up to 30 minutes. It's never stored.

### Previews (0.5.16)

- **Preview start:** find a title to see each of its previews with the start that was measured (skipping rating cards, black and dark logo cards). Type a time to override one, or **Automatic** to go back to the measured start.
- **Hand-added previews:** every clip added by hand to a `trailers/` or `clips/` folder, with what happens to it: plays from the file, plays from its MP4 copy, waiting (24 h, or for its copy), or won't play and why (e.g. "DTS audio", "HEVC video"). **Exclude** stops one from auto-playing; nothing is deleted.
- **Never auto-play:** the exclusion list (single clips or whole titles).

### Settings

Defaults are what a fresh install gets (0.5.55 made them safe for any server). A server whose config file already sets a value keeps it.

| Setting | Default | What it does |
|---|---|---|
| Comment posting | on | Off = everyone is read-only (reading still works). |
| Read-only users | none | These people can read but never post, react, rate or report. |
| Embeds | allow-list only | `all` = image links from any https host render inline; `allowlist` = only the listed hosts. |
| Embed allow-list | GIPHY (`media.giphy.com`, `i.giphy.com`) | Used in `allowlist` mode. |
| Restricted below score | 13 (PG-13) | Accounts with a parental limit below this never receive NSFW comments. |
| Max comment length | 2000 | Characters. |
| GIPHY key file | — | Reserved for GIF search; nothing uses it yet. |
| OMDb key file | — | Optional. Only used for titles Jellyfin's own OMDb cache lacks. Empty = never call OMDb. |
| TMDB key file | `/config/plugins/configurations/cantv-comments/tmdb.key` | Used only for "next episode" lookups by TMDB id. Missing file or empty = schedule guessed from episodes only. (Outside services) |
| Seerr address | empty | Seerr as the Jellyfin server reaches it (LAN). Empty = no Seerr: no "Your request" slides or badges. (Outside services) |
| Seerr key file | `/config/plugins/configurations/cantv-comments/seerr.key` | Seerr API key; read-only calls; never leaves the server. |
| Custom ffmpeg options | off | Downloads accept `advanced.ffmpegArgs` (strict allowlist; see api.md → Downloads). |
| Previews | on | Off = stills only, everywhere. |
| Preview kinds | hook, clip, teaser, trailer | Can only narrow this list, never widen it. |
| Store trailer fallback | on | Titles without clips play their store trailer. |
| Season gate | on | A later season's clips and trailers wait until earlier seasons are finished. |
| Hand-added clips play | off | Clips dropped into `trailers/` or `clips/` play as previews ([Previews](previews.md#hand-added-clips-0516)). |
| Hand-added clips wait (hours) | 24 | How long a new file waits before it plays. |
| Preview store folder | `/jellyfin/jellyfin-web/trailers` | Where the trailer store lives. The default is served as `/web/trailers`; another folder is served by the plugin. |
| Auto copies folder | `/media/.cantv-autoclips` | Where MP4 copies of hand-added MKVs go. Keep it on a big disk. |
| Most promotions per person | 5 | Home banner. |
| "New" looks back (days) | 14 | Window for Recently Added / New Season / New Episodes. A whole show or a new season counts as new if none of it is older than the window + 7 days. |
| Auto "new for you" | on | Automatic New episode / New season promos for shows the person watches. |
| Anime-aware below anime share | 0.1 | Anime-aware promos of anime titles skip people under this share. |
| "New" tag colour / text colour | `#FFFFFF` / `#141414` | Used by the web hover card and by apps (`badges` → `style`). "Default (white)" resets them. |
| Drop-time delay | 0 h | Added to each show's usual arrival time in "drops on Saturday ~3pm" (0–48). |

### Moderation

- **Reports:** open reports with the comment and reason. Resolve each one by dismissing it, deleting the comment or banning the author.
- **Users:** ban (with a reason and expiry) or unban, and per-person embed rights.
- **Search** across all comments.
- **Pin** and **mark NSFW** from the comment itself.

### Admin log

Every admin action: taste edits, bans, deletions, promotions. Entries older than a year are pruned by the weekly backup task.

## Data housekeeping

- **Weekly backup:** a consistent copy of the database (`VACUUM INTO`) in `backups/` next to it. The newest 4 are kept.
- **Deleting a Jellyfin user** deletes their ratings, Not interested list, prefs, spoiler reveals and group memberships. It also removes them from promotions aimed at chosen people and deletes the admin log entries about them. Their comments, reactions and votes stay, as part of other people's threads.
- Keys for third-party services are always read from files, never stored in the config.
