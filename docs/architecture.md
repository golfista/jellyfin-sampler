# Architecture

## Pieces

```
Jellyfin server
├─ Sampler plugin (Jellyfin.Plugin.CantvComments.dll)
│  ├─ API controllers ── /cantv/*  (JSON for the web and for apps)
│  ├─ Services ───────── comments, taste, clips, schedules, promos, profiles …
│  ├─ SQLite ─────────── /config/data/cantv-comments/comments.db (+ weekly backups/)
│  └─ Web assets ─────── widget.js, widget.css, settings.html (embedded; a copy in the data dir wins)
├─ File Transformation plugin ── injects widget.js/css into index.html
├─ Plugin Pages plugin ───────── adds "Settings → Sampler" to the user menu
└─ /web/trailers/ ────────────── static clip copies and the trailer store (.cantv-trailers/)
```

The browser loads Jellyfin's normal web client. `widget.js` adds hover cards, Spotlight previews, comments, ratings, the player integration and the settings page, all talking to `/cantv/*`. Native apps call the same routes.

## Source map (`src/Jellyfin.Plugin.CantvComments/`)

| Path | What |
|---|---|
| `Plugin.cs`, `PluginServiceRegistrator.cs` | Plugin entry and DI registrations |
| `Startup/StartupTask.cs` | Registers the index.html transform (with an mtime `?v=`) and the settings page. Also holds the weekly `BackupTask`. |
| `Configuration/PluginConfiguration.cs`, `configPage.html` | Admin settings and the admin page (tabs) |
| `Data/CommentsDb.cs` | SQLite schema, migrations, weekly backup |
| `Data/Store.cs` | Comments, reactions, votes, ratings, reports, bans, prefs, Not interested |
| `Data/AdminStore.cs` | Promotions, groups, admin edits, user cleanup |
| `Keys/CantvKey.cs`, `Keys/KeyIndex.cs` | Provider keys (`movie:tmdb:603`, …) shared across libraries |
| `Services/CommentService.cs` | Threads, spoiler gating from watch progress, NSFW, moderation |
| `Services/TasteService.cs` | Ratings + Not interested → avoid list, change feed |
| `Services/ClipService.cs` | Clip catalog, ranking, spoiler gate, taste affinity, lead-in, crop, store fallback |
| `Services/LangService.cs` | Hover-card language flags |
| `Services/ScheduleService.cs` | "New episodes every …" and next-episode times (episodes + TMDB) |
| `Services/AdminService.cs` | Promotions per person, groups, admin taste views |
| `Services/ProfileService.cs` | Profile sheets |
| `Services/ExternalRatings.cs` | IMDb / RT / Metacritic from Jellyfin's OMDb cache |
| `Services/UserCleanup.cs` | Deletes a removed Jellyfin user's rows |
| `Services/Viewer.cs`, `WatchState.cs` | Who is calling, and their progress |
| `Api/*.cs` | Controllers ([API](api.md)) |
| `Web/widget.js`, `widget.css`, `settings.html` | The whole web side (LF line endings) |
| `tools/` | One-off helpers: `leadin.py` (lead-in and crop scan), `hlscheck.py` (validates HLS copies), `nfmoods.py` (moods data), seeders and migrations |

## Database

SQLite at `/config/data/cantv-comments/comments.db`. Tables:

| Table | Holds |
|---|---|
| `comments`, `comment_edits`, `comment_reveals`, `comment_votes`, `reactions` | Comments, every edit, per-user reveals, votes, reactions |
| `reports`, `user_bans`, `moderation_log` | Moderation |
| `ratings`, `dismissals`, `taste_changes` | Ratings, Not interested, a per-user "taste changed" stamp |
| `user_prefs` | Per-person settings (NSFW mode, embeds, player options, private profile) |
| `external_ratings` | Cached IMDb / RT / Metacritic |
| `promos`, `user_groups`, `user_group_members` | Promotions and groups |
| `schema_version` | Migrations |

The weekly backup task writes `backups/comments-<date>.db` (`VACUUM INTO`), keeps the newest 4, and prunes admin log entries older than a year.

## Caches (in memory)

| What | TTL | Notes |
|---|---|---|
| Key index (provider key → items) | built at start | |
| Clip catalog | 10 min | per title |
| Taste profile | 30 min | built in the background; `POST clips/warm` starts it |
| Watch progress | 30 min | dropped for a person on any `UserDataSaved` |
| Card facts | 15 min | quality, Atmos, seasons, tag kind |
| Tags (`badges`) | 15 min per title | the "≥3 viewers in 30 days" count is rebuilt every 30 min in one background pass |
| Language flags | 1 h | |
| Schedules (TMDB next episode) | 6 h | |
| Promotions per person | 10 min | stale-while-revalidate; rebuilt after plays or taste changes (30 s debounce) |
| Admin taste summaries | ≤ 30 min | never stored |

## Web injection

- `StartupTask` registers a transform with the **File Transformation** plugin. It adds `<script src="/cantv/comments/widget.js?v=<mtime>">` and the CSS to `index.html`, so no Jellyfin web files are edited.
- Files in `{DataPath}/cantv-comments/web/` win over the DLL's embedded copies. `webpush.sh` uses that to ship web-only changes without a restart.
- `window.cantvClips` = `{pick, list, card, play, stop, captions, takeHandoff, handBack, enabled, chain}` lets other scripts on the page (the Discover tab, the Spotlight iframe) reuse the preview player.
- `window.cantvSchedule(schedule)` formats schedule text. `window.cantvTaste` exposes `avoid()` / `notInterested()` and fires `cantv:taste-changed`.

## Auth inside the web

`api()` sends `Authorization: MediaBrowser Client="cantv-comments", Device="Web", DeviceId=<ApiClient.deviceId()>, Token=…`. Jellyfin folds it into the browser's own session, so no extra devices appear.

Previews never go through Jellyfin's playback manager, so SyncPlay and playback reporting never see them.
