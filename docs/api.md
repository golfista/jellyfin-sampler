# API reference

Every route is relative to the Jellyfin server. **The code wins** where this page and `Api/*.cs` disagree.

## Basics

- **Auth:** the signed-in user's Jellyfin token, sent the normal Jellyfin way:
  `Authorization: MediaBrowser Client="…", Device="…", DeviceId="…", Version="…", Token="<user token>"`.
  - Jellyfin 12 rejects `X-Emby-Authorization`, and `?api_key=` / `X-Emby-Token` get 401.
  - **API keys can't use these routes** (401 `unauthorized`); everything is per user. The exceptions: `GET /cantv/key/{itemId}`, the public HLS route, and the web assets.
- **JSON:** camelCase both ways (input is case-insensitive). An empty success is **204**.
- **Errors:** `{ "error": "<code>", "message": "<text>" }`.

  | Code | HTTP |
  |---|---|
  | `unauthorized` | 401 |
  | `validation` | 400 |
  | `not_found` | 404 |
  | `forbidden`, `banned`, `read_only`, `restricted`, `hidden` | 403 |
  | `rate_limited` | 429, with `Retry-After` |

- **Version and features:** `GET /cantv/comments/me` → `version` and `features`. Current features:
  `leadIn`, `clipMaster`, `hlsPublic`, `codecFilter`, `hlsStart`, `trailerCrop`, `promos`, `schedule`, `badges`, `badgeStyle`,
  `libraryClips` (Clip `mp4` for hand-added clips, 0.5.16), `startOverride` (admin-set `leadIn`, 0.5.16), `badgeForViewer` (0.5.16), `home` (0.5.17), `tabs` (0.5.18).
  A 404 with an HTML or empty body (not the JSON error shape) means this version lacks the route.
- **Reverse proxy:** every `/cantv/<area>/` prefix must be proxied to Jellyfin: `comments`, `key`, `ratings`, `profiles`, `taste`, `clips`, `admin`, `promos`.

## Keys

Comments, ratings and taste use **provider keys**, not Jellyfin ids. That way a title keeps its thread across libraries and versions:

`movie:tmdb:603` · `series:tmdb:1396` · `series:tmdb:1396:s02` · `series:tmdb:1396:s02:e05`

The provider order is tmdb → tvdb → imdb → anilist → `jf:<itemId>`. **Never build keys yourself:**

`GET /cantv/key/{itemId}` →
```json
{ "key": "series:tmdb:1396:s02:e05", "isFallbackKey": false, "kind": "episode",
  "threadKey": "series:tmdb:1396", "seasonKey": "series:tmdb:1396:s02", "episodeKey": "series:tmdb:1396:s02:e05" }
```
`threadKey` is the comment thread (always the movie or series); `key` is for rating that exact item.

Preview routes (`/cantv/clips/*`) take **Jellyfin item ids** instead. Seasons and episodes resolve to their series.

---

## Previews: `/cantv/clips`

| Route | Use |
|---|---|
| `GET card/{id}?lang=&codecs=` | Hover or focus card: facts plus ranked clips. One call per card. Facts include `year`, and since 0.5.46 `endYear` and `status` (series only: `Continuing`/`Ended`) for the year span: "2018–2021", "2018–Now" while Continuing ("2018–Ahora" in Spanish; owner, Dec 4, all apps match), just "2026" for a running show that started in the viewer's current year, "2018" for one year. Continuing shows also have an `endYear` (their latest episode), so check `status` first. |
| `GET pick?ids=a,b,c&slot=card\|hero\|details\|episode&aspect=16x9\|9x16&lang=&codecs=` | One pick per title, up to 60 ids. For rows and banners. `slot=episode` (0.5.33): episode tiles, see below. |
| `GET list/{id}?slot=details&aspect=&lang=&codecs=` | Every playable clip, best first (details-page queue, up to 12 store previews when there are no clips). |
| `GET badges?ids=a,b,c` | Tags for up to 100 titles, plus the tag colours. |
| `GET schedule/{id}` | `{id, schedule}` for one show. |
| `GET master/{extraId}?audio=` · `GET master?url=<hls>&audio=` | Trimmed HLS master for native players. |
| `GET hls/<path>.m3u8?audio=&start=<s>\|auto` | Public, token-free HLS (for players that can't send headers). |
| `POST warm` | Optional, once at start: builds the person's taste and promos in the background. 204. |

`lang` = the app's UI language. The server prefers the user's Jellyfin `AudioLanguagePreference` and only uses `lang` when that's empty.

### card

```jsonc
{
  "id": "…", "type": "movie|series", "name": "…", "year": 2022, "officialRating": "PG",
  "runTimeTicks": 73000000000,            // null for series
  "seasons": 3,                           // series only
  "quality": "4K|HD|null", "spatial": true,   // spatial = Atmos
  "badge": "new|newSeason|newEpisodes|null",  // already filtered for this viewer
  "schedule": Schedule | null,           // see "schedule" below
  "moods": ["Exciting"], "moodsFrom": "netflix|genres",
  "hasLogo": true, "hasBackdrop": true, "isFavorite": false, "played": false,
  "langs": { "source": "ja", "dub": { "code": "es-419", "available": true } | null,
                              "subs": { "code": "en", "available": true } | null },
  "clip": Clip | Trailer | null,          // the server's top pick
  "clips": [ { "clip": Clip, "weight": 1.0 } ],   // up to 8, for a local weighted draw
  "ms": { "rank": 3, "facts": 0, "langs": 1 }     // timings, debug only
}
```

### pick / list

- `pick` → `{ "slot", "aspect", "picks": { "<id as sent>": Clip | Trailer | null } }`. `slot=card|hero` falls back to the store trailer; `slot=details` doesn't.
- `list` → `{ "slot", "clips": [Clip, …] }`.
- **`slot=episode` (0.5.33, feature `episodeClips`): episode tiles** (Next Up, Continue Watching). Send **episode or season ids**. Each id only gets clips of its own season (`season ==` the episode's season), plus store entries whose index.json `"season"` matches. **Never a whole-series clip or trailer**: nothing for that season → `null` (`pick`) or `[]` (`list`), and the tile stays still. A show or movie id, or a specials episode → null. A clip of that exact episode ranks a bit higher. The usual rules still apply (spoiler gate, kinds, codecs, playable only). Owner rule via Selfish, Dec 2 2026.

### Clip

```jsonc
{
  "titleId": "…", "extraId": "…",       // extraId identifies the clip
  "name": "Suzume - Hook 05", "kind": "hook|moment|teaser|trailer", "aspect": "16x9|9x16",
  "moment": "…|null", "season": 2,
  "seasonFrom": "tag|folder|name|null", // 0.5.33: season: tag, a "Season NN/" extras folder, or guessed from the name
  "episode": 5,                         // 0.5.33: episode: tag, or SxxEyy / "Episode N" in the name; null = unknown or whole season
  "runTimeTicks": 757420000, "width": 1920, "height": 1080,
  "hls": "/web/trailers/movie-916224/clips/<extraId>/master.m3u8.txt?v=<hex>",
  "mp4": null,                          // hand-added clip (0.5.16): "/cantv/clips/file/<extraId>/<ver>.mp4", only when hls is null
  "crop": 1.333,                        // zoom to hide baked-in bars; null = as is
  "tagged": true, "alternatives": 4,
  "subsFollow": { "en": "ja", "es-419": "ja", "pt": "", "en-forced": "en" },
  "leadIn": 0,                          // seconds to skip at the start (an admin-set start wins)
  "source": "pipeline|library"
}
```

- **`mp4` (0.5.16, `libraryClips`):** a clip someone added by hand to a `trailers/` or `clips/` folder, served as one MP4 with byte ranges and no token (`<video src>` works). It's either the file itself or the plugin's stream-copied MP4 of an MKV. Video is H.264, AV1 or VP9; audio is AAC, Opus, FLAC or MP3. A client that only reads `hls` shows the still for these, which is safe.
- **`codecs=`** also filters `mp4` clips by their video codec.

### Trailer (store)

```jsonc
{
  "titleId": "…", "extraId": "trailer-<storeKey>-<item>-<lang>", "name": "<Title> - Trailer",
  "kind": "trailer|teaser|clip|hook", "aspect": "16x9", "runTimeTicks": …,
  "hls": "…m3u8.txt?v=…" | null,          // Apple (4K Dolby Vision HLS)
  "mp4": "…/en.mp4?v=…" | null,           // YouTube / Prime, H.264 ≤1080p
  "hq": { "url": "…", "height": 2160, "codec": "vp9|av01", "leadIn": 6.5, "crop": 1.343 } | null,
  "leadIn": 6.5, "lang": "en",
  "subs": [ { "lang": "es-419", "url": "…vtt.txt?v=…", "auto": false } ],
  "source": "trailer-store", "crop": 1.35, "tagged": false, "alternatives": 0,
  "season": 2 | null, "seasonFrom": "store" | null, "episode": null   // 0.5.33: index.json "season"/"episode" (season was always null before)
}
```

### badges

`GET badges?ids=a,b,c` (max 100; no ids = colours only) →
```json
{ "badges": { "<id>": { "kind": "new|newSeason|newEpisodes", "at": "2026-11-26T03:00:00Z", "season": 3 } },
  "style": { "bg": "#FFFFFF", "fg": "#141414" } }
```
- `kind: "new"` is labelled **Recently Added**.
- `at` = when the newest file arrived. `season` = the newest season with new episodes (shows only).
- **The answer is per viewer:** `newSeason` and `newEpisodes` come back as `null` unless the caller has played the show, or ≥ 3 people played it in 30 days.
- **Shows the caller has started (0.5.16, `badgeForViewer`):** never `new`. They get `newEpisodes` when the caller has unplayed episodes that arrived within the window + 7 days (21 days by default), otherwise `null`. `newSeason` / `newEpisodes` also become `null` once the caller has played every new episode. The hover card uses the same rule.
- Each title is cached for 15 minutes. The first call after a server restart can take a few seconds while counts warm up, so fetch it off the UI thread.

### schedule

```jsonc
{ "every": 7 | 14 | null,      // null = no regular rhythm; only the next episode's date is known
  "next": "<ISO UTC>",         // when the next episode should be watchable here
  "timeKnown": true,           // false = only the day is known; don't show a time
  "last": "<ISO UTC>" | null,
  "season": 2, "episode": 5, "firstSeason": false,
  "finale": "season" | "series" | null }
```
Ended shows, binge drops, irregular gaps and shows on a break get `null`. Show today / tomorrow / weekday, never a date. On the web, `window.cantvSchedule(schedule)` formats it.

### Trimmed master

- **Why:** ffmpeg and libmpv download every rendition playlist before playing, and some masters carry 14 audio and 30 subtitle renditions.
- **What it returns:** a master with the video, **one** audio rendition (`audio=`, else the user's preference, else `DEFAULT=YES`) and no subtitles. URIs are absolute.
- **Headers:** `application/vnd.apple.mpegurl`, `Cache-Control: private, max-age=300`.

### Public HLS

- `GET /cantv/clips/hls/<path>.m3u8` re-serves `/web/trailers/<path>.m3u8.txt` with an HLS content type and **no token**. It only exposes files that are already public.
- A master comes back trimmed, the same way as above.
- Media playlists come back with absolute segment URLs.
- `?start=auto` adds `#EXT-X-START` at the measured lead-in. It goes on media playlists only, since ffmpeg rejects it in a master.

### Codec filter

- **Format:** `codecs=avc1,hvc1,av01`. The aliases `h264`, `hevc`, `vp9` and `av1` are accepted.
- **Clips:** a clip is kept only if its master's `CODECS` include one of them. Otherwise `pick` and `card` fall through to the store trailer.
- **Store trailers:** a store `mp4` counts as `avc1`. An `hq` copy in an unlisted codec comes back as `hq: null`.
- **Always include `avc1`**, or every YouTube trailer disappears.

### Preview files (anonymous, 0.5.16)

- `GET /cantv/clips/file/<extraId>/<version>.mp4`: a hand-added clip (the `mp4` field). Only clips that pass every hand-added rule are served. Byte ranges are supported; `Cache-Control: immutable`, since the version (the file's mtime) is in the path. The VPS caches these in 4 MB slices.
- `GET /cantv/clips/store/<path>`: the preview store, only when an admin moved it off the default folder (then every store URL in the DTOs points here instead of `/web/trailers/`).

---

## Comments: `/cantv/comments`

| Route | Body / query | Returns |
|---|---|---|
| `GET me` | – | `{userId, username, isAdmin, isRestricted, isReadOnly, canWrite, ban, prefs, lockedPrefs, embedMode, embedAllowlist, reactionSet, maxBodyLength, version, features}` |
| `PUT me/prefs` | the full `prefs` object | the new `me` |
| `GET thread/{threadKey}` | `episode`, `sort=top\|newest\|oldest\|timestamp`, `cursor`, `limit` (50, max 100; `timestamp` max 1000), `positionTicks` | `{items:[Comment], nextCursor, itemIds}` |
| `GET thread/{threadKey}/episodes` | – | `[{key, season, episode, name, itemId}]` |
| `POST thread/{threadKey}` | `{body, episodeKey?, parentId?, timestampTicks?, isSpoiler, isNsfw, showRating=true}` | Comment |
| `GET {id}` · `PATCH {id}` · `DELETE {id}` | PATCH: any of `body, isSpoiler, isNsfw, timestampTicks, clearTimestamp, showRating` | Comment / 204 (soft delete) |
| `GET {id}/history` | – | `[{version, body, isSpoiler, isNsfw, createdAt, current}]` |
| `POST {id}/reveal` | – | Comment, unblurred for this user |
| `PUT {id}/react` · `DELETE {id}/react` | `{emoji}` from `reactionSet` | Comment |
| `PUT {id}/vote` | `{value: 1\|-1\|0}` | Comment |
| `POST {id}/report` | `{reason: spam\|harassment\|spoiler_not_marked\|should_be_nsfw\|inappropriate\|other, detail?}` | 204 |
| `PUT {id}/pin?value=` · `PUT {id}/nsfw?value=` | admin | Comment |
| `GET counts?keys=k1,k2` | up to 200 keys | `{threadKey: count}` |

### Comment

```jsonc
{ "id": 12, "mediaKey": "series:tmdb:1396", "episodeKey": "…" | null, "parentId": null,
  "userId": "…", "username": "…", "authorRating": 4 | null, "showRating": true,
  "body": "…" | null,                   // null when blurred or deleted
  "timestampTicks": 7300000000 | null, "isSpoiler": false, "isNsfw": false,
  "createdAt": "…", "editedAt": null, "editCount": 0, "deleted": false,
  "reactions": {"🔥": 2}, "myReaction": "🔥" | null, "likes": 3, "dislikes": 0, "myVote": 1,
  "blurred": false, "blurReason": "not_watched|future_timestamp|nsfw|manual_spoiler" | null,
  "isPinned": false, "isMine": false, "canEdit": false, "canDelete": false,
  "replyCount": 2, "repliesHidden": false, "replies": [Comment] }
```

- **Replies:** all replies at any depth are flattened into `replies`. Rebuild nesting from `parentId`. A reply inherits its top-level comment's episode.
- **Paging:** pass `nextCursor` back as `cursor`. Pinned comments lead the first page of every sort except `timestamp`.
- **Spoilers are gated server-side.** While playing, send `positionTicks` so timestamped comments unblur as you pass them.
- **Rate limits:** posts 1 / 10 s and 20 / h; reactions 60 / min; votes 120 / min; ratings 60 / min; reports 5 / h. Admins are exempt.

### Admin: `/cantv/comments/admin`

| Route | |
|---|---|
| `GET reports?status=open\|resolved` | Reports with their comments |
| `POST reports/{id}/resolve` | `{action: dismiss\|delete_comment\|ban_user, …}` |
| `GET users` | People with comment stats and ban state |
| `POST users/{userId}/ban` · `DELETE users/{userId}/ban` | Ban (reason, expiry) / unban |
| `PUT users/{userId}/embed` | Per-person embed rights |
| `GET search?q=` | Search all comments |

---

## Ratings: `/cantv`

| Route | Returns |
|---|---|
| `GET ratings/{key}` | `{mine: 1..4\|null, notInterested}` |
| `PUT ratings/{key}` `{value: 1..4}` | `{mine}` |
| `DELETE ratings/{key}` | `{mine: null}` |
| `GET ratings/{key}/summary` | `{liked: 0..100\|null, tiers:{ass,bad,like,love}, avg, avg10, count, scale: 4, mine}`. Show `liked` ("87% liked (n)"). |
| `GET ratings/{key}/external` | `{imdb:{rating,votes}\|null, rottenTomatoes:{critic}\|null, metacritic, imdbId, source, fetchedAt}` |

1 Ass · 2 Bad · 3 I like it · 4 I love it. Ass or Bad on a movie or series also adds it to the avoid list.

## Taste: `/cantv/taste`

| Route | Returns |
|---|---|
| `GET me` | `{avoid: [{key, reason: notInterested\|ass\|bad, itemIds}]}`: never recommend these to the caller |
| `PUT notinterested/{key}` · `DELETE notinterested/{key}` | `{notInterested}` |
| `GET admin/changes?since=` | Admin: who changed taste since a time (for recommendation jobs) |
| `GET admin/users/{userId}` | Admin: one person's taste for recommendation jobs |

Filter `avoid[].itemIds` out of every row and banner **before** drawing it, so numbered rows stay 1–10.

## Profiles: `/cantv/profiles`

`GET {userId|me}` → the profile as the caller may see it (hidden sections left out). Sections include `nowWatching`, `syncPlay`, `bingeing`, `history`, `stats`, `ratings`, `topRated`, `taste`, `commentStats`, `recentComments`, `favorites`.

## Home: `/cantv/tabs` (0.5.17, feature `home`)

The apps' Home, built on the server. Clients keep their own Home as the fallback (plugin missing, no `home` feature, error or timeout).

| Route | Returns |
|---|---|
| `GET tabs/home/me?only=banner[&fields=card]` (0.5.32) | `{v, built, banner{slides}, cards?, ms}`: the banner alone, no visit and no generated rows (the web Home banner's 60 s refresh) |
| `GET tabs/home/me[?fields=card]` | `{v, visit, built, banner{slides}, rows[], more{round,batch}\|null, limits, cards?, ms}` |
| `GET tabs/home/me/more?visit=&round=&batch=[&fields=card]` | `{visit, round, batch, rows[], end, next\|null, more\|null, cards?}` |

- **Rows** follow the account's `homeRows` (DisplayPreferences `usersettings`, client `selfish`), read the way the apps read it: the default list when missing; the `layout:2` move applied in memory. The server never writes it.
  ```jsonc
  { "key": "discover:1", "id": "discover:*", "group": "discover", "kind": "because", "fill": "server",
    "title": { "key": "because", "params": { "title": "Your Name." }, "text": "Because you watched Your Name." },
    "ids": ["…"], "notInterested": true }
  { "key": "continue", "id": "continue", "fill": "client" }        // the client fills it, in this place
  ```
  - `fill: "client"`: `continue`, `nextup`, `apple:*`, and any id the server doesn't know.
  - Server kinds: `top10` (`ranked: true`), the Discover rows (`top`, `because`, `trending`, `anime`, `genre`, `new`, `gems`, `toprated`; `group: "discover"`), `requests` (`items` = TMDB entries `{tmdb, type, title, year, poster, backdrop}`), `favorites`, `latest`, `recent`, `collections`, `genre`, `collection`.
  - Title keys: `top10{server}`, `topPicks{name}`, `because{title}`, `trending`, `animePicks`, `genre{name}`, `newOn{server}`, `gems`, `topRated`, `requests{server}`, `favorites`, `latest{library}`, `recent`, `collections`, `collection{name}`, and for generated rows `moreLike{title,seedId}`, `mix{genre,decade}`, `gems{genre}`, `picks{genre}`, `explore`.
- **Already filtered:** Not interested / Bad / Ass, parental access, one card per show. The Discover rows get the BTS-4 duplicate rule.
- **Row titles are unique within a tab** (0.5.22). When two server rows would carry the same title (a `genre:Action` row and Discover's "Action"), the first one keeps its place and order and gets the other's titles after its own (no repeats, up to 24), and the other is dropped. A generated `more` row never repeats a title already on the page.
- **Banner slides** (0.5.24–0.5.25, owner Dec 1 2026), up to 8, in this order:
  1. `source: "requested"`: up to 3 of the viewer's own Seerr requests that arrived, newest first, until watched (a movie played to the end; a series once an episode of the requested seasons is played) or 3 days after arriving. `line: {kind: "requested", label: "Your request"}`. Behind the admin switch "RequestedSlides" (on since Dec 1). Only ever the viewer's own requests. Since 0.5.28 every account's arrived requests are preloaded in memory from Seerr on the LAN (at startup, every 3 minutes, and ~2 minutes after new items land), so the first Home after a reboot has them. The same titles carry the per-viewer badge `requested` ("Request available") in `clips/badges` and `clips/card/{id}.badge`, ahead of new/newSeason/newEpisodes (feature `requestedBadge`).
  2. `source: "promo"`: admin promotions.
  3. `source: "newEpisodes"`: shows the viewer is **caught up on** that got a new episode or season (every earlier episode played; old episodes filled in behind them don't count; "New season" only when the previous season is finished). Newest arrival first.
  4. `source: "hero"`: the Discover hero, then `source: "pick"`: Discover picks (3 from Top picks, then each other Discover row's first pick) to fill up.
  - Lines: `{kind: "promo", label} | {kind: "schedule", schedule, label} | {kind: "because", seeds: [ids], match} | {kind: "pitch", match} | {kind: "requested", label}`; `match` is null except on the hero.
  - Promotions come from a cache; a viewer's first Home after a restart waits at most 600 ms for them and may come without them (the next load has them).
- **Inline batches** (0.5.29–0.5.30, owner: more recommendations on Home): Home carries the first 2 `more` batches (up to 8 generated rows, `group:"more"`) right after the Discover rows, and the `more` cursor then starts at `{round:0, batch:2}`. Always start from the cursor in the response. They're recorded in the visit exactly as `more` would make them, and everything later is deduped against them. They're included only when the viewer's pools are ready within 400 ms (pools are cached per viewer and tab for 3 minutes), so the first Home after a restart usually has none and a cursor of 0.
- **`more`** ("Home keeps recommending", Selfish's home-more-rows.md):
  - Each batch is up to 4 rows from these kinds: `because`, `moreLike`, `mix`, `gems` (round 0) or `picks` (later rounds).
  - A row needs ≥ 8 titles after filtering; short rows are topped up with well-rated titles of the seed's genre. It's capped at 20 and judged against everything above it.
  - A round is at most 6 batches. `end: true` means show "That's all for now" + "More picks", and More picks calls `round+1, batch=0`.
  - **`exhausted: true`** (0.5.53): nothing new will come this visit (a round's first batch came back empty, or no seed was left). Then `more` and `next` are null: hide More picks and stop asking. Home's own `more` cursor is null when the inline batches already ran dry. Before 0.5.53 an empty batch still offered `round+1` forever.
  - The same `(visit, round, batch)` always returns the same rows. Skipping ahead → 409. An expired visit (2 h idle, or a server restart) → 410 `visit_gone`: start again with `GET tabs/home/me`.
  - The visit's state lives in server memory only.
  - "Similar" is scored locally from genres, tags and studios. No outside service is called.
- **`?fields=card`** adds `cards: {id: {name, type, productionYear, runTimeTicks, officialRating, seriesId, seriesName, parentIndexNumber, indexNumber, imageTags, backdropImageTags, imageBlurHashes}}`. The names are camelCase, Jellyfin's DTO fields lower-cased by the server's JSON settings. There's no user data; fetch that yourself.
- **Shows you dropped** (≤ 2 episodes played of one with ≥ 6, nothing played for 30 days) never seed "Because you watched" (0.5.18).

### The other tabs (0.5.18–0.5.20, feature `tabs`)

| Route | Returns |
|---|---|
| `GET tabs/me` | `{tabs, animeTab, libraryTab, libraryTabType, browse[{id,name}], stored}`: how the server reads `navTabs` |
| `GET tabs/{movies\|series\|anime\|browse:<id>}/me[?fields=card][&excludeAnime=1]` (excludeAnime takes 1/true/yes/on; before 0.5.45 only `true` worked and `1` got 400) | `{v, tab, visit, built, banner, rows, more, animeVersion, limits, cards?, ms}` |
| `GET tabs/{tab}/me/more?visit=&round=&batch=` | the same as Home's `more`, limited to the tab |
| `GET tabs/library/me[?type=movies\|series\|anime][&fields=card]` | `{v, tab, type, choices, rows, animeVersion, cards?}` |
| `GET tabs/anime-ids` | `{version, ids}`, with `ETag: "<version>"`. Send `If-None-Match` to get 304 when nothing changed |

- **Which titles a tab holds:** Movies = `Movie`, Series = `Series`, Anime = tag `anime` or genre `Anime`. With the Anime tab on (`navTabs`), Movies and Series leave anime out. `browse:<id>` = its `navTabs.browse` filter (types, genres, tags, studios, libs, years, match). An unknown tab → 404.
- **Browse rows, top to bottom:**
  - `continue` (client);
  - `nextup` (client, when the tab has shows);
  - `top10` (popular titles in the tab, hidden under 5);
  - `recent` (24, with `viewMore`);
  - the Discover rows limited to the tab;
  - up to 6 `genre:<name>` rows (genres by the viewer's plays, then by size; ≥ 8 titles; 24 each, unplayed first, then by rating). A genre a Discover row already shows under the same title is merged into that Discover row (its picks first) and doesn't count toward the 6 (0.5.22).
- **Browse banner** (0.5.22): up to 8 slides, with Home's slide shape and line kinds. In order: the tab's admin promotions, then caught-up shows (`source: "newEpisodes"`), the Discover hero (when it's in the tab), the tab's Discover picks (`source: "pick"`, was `"discover"` in 0.5.22–0.5.23; 3 from Top picks, then each other Discover row's first pick; `line` is `because` with the row's seed for a "Because you watched" row, else `pitch`) up to 6 slides, then recently added titles the viewer hasn't started (`source: "recent"`, `line: null`, or `schedule` with `label: null` for a show whose schedule is already cached; 0.5.23) up to 8, then more Discover picks if those ran short. `match` is null except on the hero.
- **`viewMore`:** `{tab: "library", type}` on Movies, Series and Anime while the Library tab is on, else `{grid: "browse:<tab>"}`.
- **Library rows:**
  - `favorites` (24, `viewMore: {favorites: type}` when there are more);
  - then `{key: "grid", fill: "client", kind: "grid", sortKey: "browse:<type>", query: {includeItemTypes, excludeAnime, onlyAnime}, title}`.
  - The type comes from `type=`, else the stored `libraryTabType`; `anime` reads as `movies` while the Anime tab is off.
- **Never written by the server:** `navTabs`, `libraryTabType` and `homeRows`.

### Genre pages (0.5.50–0.5.51, feature `genreTabs`)

Owner via Selfish, Dec 4 2026 (Selfish's home-rows spec, "Genres row and genre pages"). The page a Genres tile opens.

| Route | Returns |
|---|---|
| `GET tabs/genre:<name>/me[?fields=card][&excludeAnime=1]` | `{v, tab, genre, visit, built, banner, rows, more, animeVersion, limits, cards?, ms}` |
| `GET tabs/genre:<name>/me/more?visit=&round=&batch=` | Home's `more`, every row inside the genre |

- **`<name>`** is URI-encoded (`genre:Science%20Fiction`, `genre:Action%20%26%20Adventure`) and matched case-insensitively; `genre` in the response is the library's own spelling. Use the same `tab` string for `/more`, or it answers 410. A genre with no titles the viewer can see → 404 `unknown_tab`. A genre name containing `/` can't be used.
- **Titles:** movies and shows with that genre. While the Anime tab is on (`navTabs`, or `excludeAnime=1`), anime is left out, unless the genre is `Anime` itself. Not interested / Bad / Ass, parental access and titles without art are filtered as everywhere.
- **Rows**, top to bottom; every server row has at least 8 titles (`limits.rowMin`) after the page's duplicate rule (0.5.51: titles not yet on the page go first in each catalog row), at most 24, and a row that comes up short is left out:
  1. the viewer's Discover rows limited to the genre (`group: "discover"`, kinds and titles as on Home; a Discover genre row for the page's own genre is titled `picks{genre}`, "Drama picks", 0.5.51);
  2. `newIn` (kind `new`): titles added in the last 180 days, newest first (a show counts from its latest episode). Title key `newIn{name}`;
  3. `topRated` (kind `toprated`): by community rating, ones the viewer started at the end. `topRated`;
  4. `movies` and `series` (kinds `movies`/`series`, only when the genre has both): newest release first, started ones at the end. `genreMovies{name}`, `genreSeries{name}`;
  5. `anime` (kind `anime`): only while the Anime tab is off and the genre isn't Anime. `anime`;
  6. `gems` (kind `gems`): not started, rating ≥ 7, released 3+ years ago, not already on the page. `gems`;
  7. `decade:<1990>` (kind `decade`): up to 3 decades with 8+ titles, only when there are at least 2, newest decade first. `genreDecade{name, decade}` ("Drama from the 90s"; 2000 and later read "2000s");
  8. `mix:<other genre>` (kind `mix`): up to 4 of the commonest co-genres. `genreMix{name, other}` ("Drama + Comedy");
  9. `{key: "grid", fill: "client", kind: "grid", sortKey: "genre:<name>", query: {includeItemTypes: "Movie,Series", genres: [name], excludeAnime, onlyAnime: false}, title}` = Browse all. `allGenre{name}`.
  - Draw the `more` batches after the server rows and before the grid. The generated rows come from the same pools as Home's, kept to the genre. Since 0.5.53 they are only `because`, `moreLike` and at most one `picks` row per visit, always `picks{genre}` with the page's own genre (0.5.54; 0.5.53 could title it with a co-genre such as "Horror picks", though its titles were inside the page genre). It is skipped when the page already has that title. (The page's own rows already hold its gems, decades and mixes), and `exhausted` ends the paging.
  - No `continue`, `nextup` or `top10` rows on a genre page.
  - **"Popular in <genre>" isn't served.** A ranking of what other people play is a cantv.us item. And on Dec 4 only 4 titles on the whole server had 3+ distinct viewers in 30 days (no genre more than 2), so at the ≥3-viewer floor the row could never reach 8.
- **Banner**, up to 8 slides in Home's order, kept to the genre: `requested`, `saved`, `promo` / `newEpisodes`, `hero`, Discover `pick`s up to 6, then `recent` (titles from `newIn` the viewer hasn't started), then more picks.
- **Home's `genres` row** (0.5.50): the default `homeRows` list has `{id: "genres"}` right after `nextup`; a stored list without it gets it (on) right after `nextup`, else after `continue`, else first, never at the end (0.5.52; 0.5.50–0.5.51 appended it). A stored list that has it keeps the viewer's position. It's `fill: "client"`: the apps draw the tiles.

## Promotions: `/cantv/promos`

`GET me` →
```jsonc
{ "promos": [ { "id", "itemId", "mediaKey", "name", "type": "Movie|Series", "year",
                "label": "recommended|newSeason|newEpisode|justAdded|custom",
                "text": "Recommended by admins", "note": "…" | null, "by": "admins|auto", "schedule": { … } | null } ] }
```
- Best first, at most the admin's "most promotions per person".
- Put them first in the Home banner with the `text` chip. Never show who else got a promotion or which group it was for.
- Each list is fresh for 10 minutes. After that, or after a play or taste change, the last list is served at once and rebuilt in the background.

## Admin page: `/cantv/admin` (elevation required)

| Route | |
|---|---|
| `GET titles?q=` | Title search for the promotion picker |
| `GET promos` · `POST promos` · `PUT promos/{id}` · `DELETE promos/{id}` | Manage promotions |
| `GET promos/preview/{userId}` | What one person's banner would get |
| `GET groups` · `POST groups` · `PUT groups/{id}` · `DELETE groups/{id}` | User groups |
| `GET taste/users` · `GET taste/users/{id}` | Everyone's taste summary / one person's details |
| `PUT\|DELETE taste/users/{id}/ratings/{key}` | Change or remove a rating |
| `PUT\|DELETE taste/users/{id}/notinterested/{key}` | Change Not interested |
| `PUT\|DELETE taste/users/{id}/favorites/{itemId}` | Change favorites |
| `GET log` | Admin log |
| `GET previews/library` | Hand-added clips with their state (`direct`, `ready`, `pending`, `young`, `incompatible`, `excluded`, …) and reason (0.5.16) |
| `GET previews/title/{id}` | Every preview of a title with its measured start and any override |
| `PUT previews/start` `{id, start, label}` | Set a preview's start (`start: null` = automatic again) |
| `GET previews/exclude` · `PUT\|DELETE previews/exclude/{id}` | The never-auto-play list (title or clip ids) |

## Web assets (anonymous)

`GET /cantv/comments/widget.js`, `widget.css` and `settings` (the settings page). They're injected into Jellyfin's `index.html` with an mtime `?v=` stamp.

## Open in app: `/cantv/handoff` (0.5.27, feature `handoff`)

The web's "Open in app" button (title page and the Settings menu) opens Selfish signed in as the same person, without putting a Jellyfin token in a link. The ticket travels only in POST bodies, never in a URL path or query that a server would log (the VPS doesn't log this location at all).

| Route | Auth | Body | Returns |
|---|---|---|---|
| `POST handoff` | signed in | `{itemId?}` | `{ticket, expiresIn: 120, link}`; `link` = `selfish://open?server=<public URL>&ticket=<t>[&item=<id>]` |
| `POST handoff/info` | none | `{ticket}` | `{userId, userName, serverId, serverName}` |
| `POST handoff/approve` | none | `{ticket, code}` | 204: the app's Quick Connect `code` is authorized for the ticket's user and the ticket is used up |

- Tickets: 128 random bits, single use, 2 minutes, bound to one user, in memory only (a restart drops them). Three failed approves burn a ticket.
- Errors (`{error, message}`): 404 `ticket_gone` · 409 `code_unknown` · 409 `code_used` · 403 `not_allowed` (admin accounts while `HandoffAllowAdmins` is off) · 503 `quickconnect_off` · 429 `rate_limited` (10 tickets per user per 10 min; 20 info/approve calls per IP per minute) · 404 `off` (feature switched off).
- The app's flow: already signed in as that user on that server → just open (the item if given). Otherwise confirm, `POST /QuickConnect/Initiate`, `POST handoff/approve {ticket, code}`, then `GET /QuickConnect/Connect?secret=` → its own session for its own device.
- Admin switches: `HandoffEnabled`, `HandoffAllowAdmins` (both on). Owner, Dec 1 2026: `selfish://` only for now; any app can claim a custom scheme, so verified https links (App Links / Universal Links) are the possible next step.

### Sign in another device (0.5.47, feature `signinLinks`)

On the web, a signed-in person makes a one-time link or QR code. It signs Selfish in on another device to that same profile, with the same limits. Owner, Dec 4 2026: every account and profile may make links, admins included. The privacy text is cantv.us 813f7eb.

| Route | Auth | Body | Returns |
|---|---|---|---|
| `POST handoff/links` | signed in | — | `{id, ticket, expiresIn: 600, expiresAt, link, webLink}` |
| `GET handoff/links` | signed in | — | the caller's own links: `[{id, createdAt, expiresAt, state: "open"\|"used"\|"signedOut", usedAt, device, canSignOut}]` (never the ticket) |
| `DELETE handoff/links` · `DELETE handoff/links/{id}` | signed in | — | `{revoked: n}`. Without an id, cancels every open link; with one, cancels that link or hides a used one |
| `POST handoff/links/{id}/signout` | signed in | — | `{signedOut: n}`: Jellyfin's own logout for the device that used the link (the caller's own device only) |
| `POST handoff/linked` | signed in **with the app's new session** | `{ticket}` | `{ok: true}`. Optional since 0.5.48: the server finds the device itself (the device row Jellyfin creates when the link is approved). This call is only a hint, accepted when that device was created after the link was used |
| `GET /cantv/link` | none | — | the https landing page (static HTML) |

- **Link forms:**
  - `link` = `selfish://open?server=<public URL>&ticket=<t>`.
  - `webLink` = `https://<server>/cantv/link#t=<t>`. The ticket is in the **fragment**: browsers never send it, so no server log has it.
  - The landing page reads `#t`, clears it with `history.replaceState`, tries `selfish://open?…`, and shows the https link to paste into Selfish. It loads no third-party scripts and sends `Referrer-Policy: no-referrer`.
  - **The app's "Connect with a sign-in link" box should accept both forms.** For the https form, take `t` from the `#t=` fragment and the server from everything before `/cantv/link`.
- **Redeeming** works like Open in app: `POST handoff/info {ticket}` (now with `kind: "signin"`), then the person confirms, then `POST /QuickConnect/Initiate`, `POST handoff/approve {ticket, code}`, `GET /QuickConnect/Connect?secret=`, `POST /Users/AuthenticateWithQuickConnect`. Then `POST handoff/linked {ticket}` with the new token.
- **Limits:**
  - 10 minutes, single use, at most 3 open per person (409 `too_many_links`), 10 made per person per hour (429).
  - A used entry stays listed 1 hour after use, then it's gone.
  - Memory only, so a restart drops everything. Logs carry counts only, never names, tickets, codes or device names.
- **Admin switch:** `SigninLinksEnabled` (off by default). The web shows "Sign in another device" in the user menu only while it's on.

### Continue in browser (0.5.47, feature `handoffStart`)

The app signs in by letting the person confirm on the website. Tickets are bound to a PKCE challenge, so a ticket caught by another app that claims `selfish://` is useless.

1. **App:** make a random `verifier` (43–128 characters of `A-Z a-z 0-9 . _ ~ -`) and `challenge` = base64url(SHA-256(ASCII verifier)) without padding (43 characters, S256 only). Optionally make a `nonce` (16–128 characters of `A-Z a-z 0-9 _ -`).
2. **App:** open `https://<server>/cantv/handoff/start?challenge=<c>&nonce=<n>&device=<name>` in the browser. `device` is shown to the person as the name the device gives itself, cut to 64 characters; it's never stored or logged.
   - That route checks the parameters (400 page if they're bad, 404 page while the switch is off) and redirects into the web client. **There is no `return` parameter: the only redirect ever made is `selfish://open`.**
3. **Web:** if the person isn't signed in, the normal login runs first, Sign in with cantv included; the browser keeps the request in localStorage for up to 10 minutes. Then it asks "A device calling itself '<device>' wants to sign in to Selfish as <user>." On confirm it calls `POST handoff {challenge, nonce}` with the person's own token and goes to `selfish://open?server=<url>&ticket=<t>&nonce=<n>`.
4. **App:** reject the link if `nonce` isn't the one it made. Then `POST handoff/info` (returns `kind: "start"`, `nonce`, `needsVerifier: true`), and keep showing the app's own "Sign in as X?" confirm.
5. **App:** `POST /QuickConnect/Initiate`, then `POST handoff/approve {ticket, code, verifier}`. A wrong or missing verifier gets 403 `bad_verifier` and counts as a failed attempt (three burn the ticket). Then `GET /QuickConnect/Connect?secret=` and `POST /Users/AuthenticateWithQuickConnect`.

- These tickets live 2 minutes, single use, and follow `HandoffAllowAdmins`.
- `POST handoff` with a `challenge` and/or `nonce` answers 404 `off` while the switch is off, and 400 `bad_challenge` / `bad_nonce` for bad values.
- **Admin switch:** `HandoffStartEnabled` (off by default; needs `HandoffEnabled` too).

**Every ticket** (open, start, signin) is 128 random bits, bound to one user, memory only, and never logged. `handoff/info` now also returns `kind`, `nonce`, `needsVerifier` and `expiresIn`. The VPS has `location = /cantv/link` and `location ^~ /cantv/handoff`, both with access_log off.

## Blocking people: `/cantv/comments/me/blocks` (0.5.31, feature `blocks`)

App Store guideline 1.2: apps with comments let people report content and block abusive users.

| Route | Returns |
|---|---|
| `GET comments/me/blocks` | `[{userId, username, at}]`, newest first |
| `PUT comments/me/blocks/{userId}` | 204. 404 `not_found` (no such user), 400 `validation` (yourself) |
| `DELETE comments/me/blocks/{userId}` | 204 (also when they weren't blocked) |

- A blocked person's comments and replies, with everything under them, are left out of every thread and of `comments/counts`, **for the blocker only**. Nobody else is affected and the blocked person is never told. Moderation is unchanged; admins still see everything.
- Stored as `user_blocks (blocker_id, blocked_id, created_at)` (schema v9). Deleted on unblock and when either account is deleted.
- Web: "Block" in a comment's ⋯ menu (in-menu confirm), and "Blocked people" with Unblock in Settings → Sampler (shown only when there are any).

## Downloads: `/cantv/download` (0.5.41–0.5.44, feature `download`)

Server-side conversions for downloads: ONE file with the chosen video settings, **every chosen dub and every chosen subtitle** (plain Jellyfin maps one audio per conversion). One ffmpeg run per job on Jellyfin's own ffmpeg (NVENC on this server). It is never reported as playback. Spec on the client side: Selfish `reports/spec/download-options.md`.

| Route | Body | Returns |
|---|---|---|
| `GET download/options` | | `{enabled, allowed:{download, convert}, encoders:{av1, hevc, h264}, hdr10, containers:["mkv","mp4"], audioCodecs:["copy","aac","ac3","eac3","opus"], maxJobs, perUser}`. Each encoder is `{hw:bool}`, or `null` when the server doesn't allow that codec (Jellyfin's Allow AV1 / HEVC encoding). `hdr10` = HEVC/AV1 10-bit output keeps HDR. |
| `POST download` | see below | **202** + the job |
| `GET download` | | `{jobs:[job…]}`: the caller's jobs (after an app restart) |
| `GET download/{id}` | | the job |
| `GET`/`HEAD download/{id}/file` | | the finished file: real `Content-Length`, `Accept-Ranges`, 206 for `Range` (resume), `Content-Disposition` with the title's name. 409 `not_ready` before it's done. |
| `DELETE download/{id}` | | 204: cancels the run (if any) and deletes the file |

**Body of `POST download`** (JSON):

```json
{
  "itemId": "<movie or episode id>",
  "mediaSourceId": "<version id, optional: the first version>",
  "maxHeight": 1080,
  "videoCodec": "av1" | "hevc" | "h264" | "copy",
  "videoBitrate": 4000000,
  "hdr": "keep" | "sdr",
  "container": "mkv" | "mp4",
  "audio": [ { "index": 1, "codec": "copy" }, { "index": 3, "codec": "aac", "channels": 6, "kbps": 384 } ],
  "subs": [ 15, 18, 52 ]
}
```

- `index` / `subs` = Jellyfin `MediaStream.Index` of that media source. External subtitle files (`IsExternal`) are allowed and become extra inputs (their language and title are written into the file). At least one audio. The first audio is the default track; forced subtitles keep the forced flag.
- **Video:** `maxHeight` fits the picture in a 16:9 box of that height (`maxHeight × 16/9` wide), never upscaling, so a 1920×804 scope film counts as 1080. `videoBitrate` in bit/s; without it: H.264 2160 30 · 1440 16 · 1080 8 · 720 4 · 480 1.5 Mbit/s, HEVC 0.6×, AV1 0.5×, never above the source's own video bitrate. `copy` keeps the video as is (only the dubs/subs change).
- **HDR:** `keep` (default) keeps HDR10 / HLG in 10-bit HEVC (Main 10) or AV1, with the mastering-display and light-level data. Dolby Vision 8.1 comes out as its HDR10 base (the RPU can't survive a re-encode). DV profile 5 and every H.264 output are tone-mapped to SDR (bt2390), as is any HDR source with `sdr`.
- **Audio:** `copy`, or `aac` / `ac3` / `eac3` / `opus` with `channels` (capped at the source's; AC-3/E-AC-3 at 5.1) and `kbps` (defaults: AAC 160 stereo / 384 5.1 / 512 7.1; AC-3 192 / 448; E-AC-3 224 / 640; Opus 128 / 256 / 384).
- **Subtitles:** MKV copies every subtitle codec (SRT, ASS, PGS, VobSub…) and, when an ASS/SSA track is chosen, the file's font attachments. MP4 takes text subtitles only (as `mov_text`) and only MP4-friendly audio for `copy` (AAC, AC-3, E-AC-3, Opus, FLAC, MP3, ALAC).
- **Job:** `{id, itemId, state:"queued"|"running"|"done"|"failed"|"cancelled", progress 0..1, bytes, estimateBytes, etaSeconds|null, error|null, fileName, container, createdAt}`. `bytes` is the size so far; `estimateBytes` the size estimate ((video + audio bitrates) × runtime), the real size once done. `etaSeconds` once the run has been going a few seconds.
- **Limits:** `maxJobs` runs at once on the server (`DownloadMaxJobs`, default 3; the 4070 Ti's driver allows 8 NVENC sessions and playback needs the rest), the others wait as `queued`. At most `perUser` (2) queued/running jobs per person.
- **Lifetime:** a queued/running job lives until it finishes, unless it's DELETEd or **nobody asks about it for 1 hour** (any of `GET download`, `GET download/{id}`, `/file` counts). A done or failed job and its file are kept **6 h after the last request**, then deleted. Everything is memory only; a server restart drops jobs and their files.
- **Errors** (`{error, message}`): 403 `not_allowed` (Jellyfin's "Allow media downloading" is off for this account) · 403 `no_transcoding` (a conversion without the account's transcoding permission; `videoCodec:"copy"` with only audio conversions needs audio transcoding) · 404 `not_found` / `no_source` (remote, ISO or disc-folder versions can't be converted) · 400 `bad_container` `bad_video_codec` `codec_off` `no_audio` `bad_audio` `bad_audio_codec` `bad_subtitle` `bitmap_in_mp4` `audio_in_mp4` · 422 `no_runtime` · **429 `user_limit`** (this person already has 2 jobs) or **429 `server_busy`** (the server queue is full), both with `Retry-After` · 507 `no_space` · 503 `disabled`.
- Files live in `{CachePath}/cantv-downloads` (on this server `apps/jellyfin-cache`, which is never snapshotted); a job doesn't start if it would leave less than `DownloadMinFreeGb` (20) free. ffmpeg runs at nice 15. Logs carry counts, durations and exit codes only, no names or titles.
- Admin settings: `DownloadsEnabled`, `DownloadMaxJobs`, `DownloadMinFreeGb`.

### Effort, quality mode and advanced settings (0.5.43)

Optional in the `POST download` body, for conversions (`videoCodec` other than `copy`):

- **`effort`**: `fast` | `balanced` (default) | `best`. NVENC p2 / p5 / p7 + `multipass fullres`; x264/x265 veryfast / medium / slow; SVT-AV1 preset 10 / 7 / 4.
- **`rate`**: `{"mode":"bitrate"}` (default: VBR at `videoBitrate`, maxrate 1.5×, bufsize 3×) or `{"mode":"cq","level":N}` (NVENC `-rc vbr -cq N -b:v 0`, x264/x265/SVT `-crf N`). Default levels H.264 23, HEVC 26, AV1 30. Ranges 0–51 (SVT-AV1 1–63). In CQ mode `estimateBytes` is a guess (`estimateIsGuess: true` on the job).
- **`advanced`** (every field optional; checked against the table for the encoder that will run; unknown values → **400 `bad_advanced`** naming the field):
  - `encoder`: `hw` (NVENC, default) | `sw` (CPU: x264 / x265 / SVT-AV1). CPU jobs run one at a time (`DownloadMaxSoftwareJobs` 1, `0` turns them off), 8 threads (`DownloadSoftwareThreads`), nice 19. With `sw`, HDR keeps its colour tags; the mastering-display data was only checked on NVENC.
  - `preset` (NVENC p1–p7; x264/x265 ultrafast…veryslow; SVT 0–13; wins over `effort`), `tune` (x264 film/animation/grain; x265 animation/grain; NVENC and SVT none), `multipass` (NVENC: true = fullres, false, or `disabled`/`qres`/`fullres`), `rc` (NVENC vbr/cbr; CPU vbr), `maxrateKbps` 100–200000, `bufsizeKbps` 100–400000 (not SVT), `cq` (exact CQ/CRF; implies CQ mode), `profile` (H.264 baseline/main/high; HEVC main/main10; AV1 none), `bitDepth` 8|10 (H.264 8 only; keeping HDR needs 10; main10 ⇔ 10), `keyintSec` 0.5–20 (default 10 s), `bframes` (NVENC 0–4, x264/x265 0–16, not SVT), `lookahead` (NVENC 0–32, x264/x265 0–250, SVT 0–120), `aq` bool (not SVT; use `aq-mode` in encoderParams).
  - `encoderParams`: `"key=value:key=value"`, each key from the encoder's allow-list with its value rule (NVENC: temporal-aq, aq-strength, b_ref_mode, weighted_pred, nonref_p, no-scenecut, b_adapt, strict_gop, tier (HEVC); x264: aq-mode, aq-strength, psy-rd, deblock, ref, me, subme, trellis, merange, b-adapt, b-pyramid, direct, mbtree, rc-lookahead, min-keyint; x265: aq-mode, aq-strength, psy-rd, psy-rdoq, sao, no-sao, limit-sao, selective-sao, rd, ctu, ref, bframes, rc-lookahead, strong-intra-smoothing, me, subme, merange, rskip, tskip, cutree, min-keyint; SVT: tune, film-grain, film-grain-denoise, enable-overlays, scd, enable-tf, enable-qm, qm-min, qm-max, sharpness, enable-variance-boost, variance-boost-strength, lookahead, irefresh-type, enable-cdef, enable-restoration, fast-decode, aq-mode). Options that read or write files are never in the lists. NVENC: `weighted_pred=1` and the H.264 baseline profile force 0 B-frames (400 if `bframes` > 0).
  - `ffmpegArgs` (0.5.44, owner: a **strict allowlist for everyone**, admins included; admin switch `AllowFfmpegArgs`: on here; off by default on a fresh install since 0.5.55): free text that the server splits into tokens itself. There is no shell. "Double" or 'single' quotes group a value; backslash, backtick, `$` and control characters are refused. Max 1000 characters. Only `-option value` pairs from the tables in `GET options → ffmpegArgs` are accepted:
    - **Video** (per encoder, same value rules as `advanced`):
      - Options: -b:v -maxrate -minrate -bufsize -preset -tune -g -keyint_min -bf -refs -profile:v -level -pix_fmt (CPU only) -color_primaries -color_trc -colorspace -color_range -sc_threshold -rc-lookahead -spatial-aq -temporal-aq -aq-strength -aq-mode -multipass -rc -crf -cq -qp -qmin -qmax.
      - The NVENC extras: b_ref_mode, weighted_pred, nonref_p, no-scenecut, b_adapt, strict_gop, tier.
      - -x264-params / -x265-params / -svtav1-params, checked with the encoderParams tables.
      - Written as `-opt`, `-opt:v` or `-opt:v:0`; the server always applies them to the one video stream.
    - **Audio**: -b:a, -ar, -ac, as `-opt:a` (every converted track) or `-opt:a:N` (N = 0-based among the chosen audio tracks). Copied tracks refuse them.
    - **-vf**: one chain (no labels, `;`, quotes or escapes) of scale, crop, pad, fps, setsar, setdar, format, unsharp, hqdn3d, nlmeans, bm3d, deband, gradfun, eq, colorlevels, curves (no psfile/plot), tonemap, zscale, yadif, bwdif, hflip, vflip, transpose.
      - Every parameter is checked by name and value. Positional values map to the documented order.
      - Expressions may use only letters, digits and `+ - * / ( ) .`.
      - The chain runs after the server's own scaling and tone-mapping, on CPU frames (on NVENC they're downloaded from the GPU first), then is converted back to the encoder's format.
      - The GPU filters (scale_cuda, tonemap_cuda) belong to the server's own chain and aren't offered.
    - **-af**: one chain of aresample (swr only; soxr isn't built into this ffmpeg), loudnorm, volume, dynaudnorm, acompressor, highpass, lowpass, pan. It applies to every audio track, so every chosen audio track must be converted.
    - **Refused** with 400 `bad_ffmpeg_args`, naming the token: -i, -map, -c, -f, -y, -filter_complex / -lavfi / -filter_script, -metadata, -attach, -dump_attachment, -passlogfile, any value that looks like a path or URL, unknown options, filters or parameters, and an option given twice.
    - These options come after the server's own, so they win over `effort` / `rate` / `advanced` for the same setting. nice, the wall-clock limit and the job slots still apply.
- **Per audio**: `sampleRate` 44100|48000 and `layout` stereo|5.1|7.1 (conversions only, 400 with `copy`; never more channels than the source; AC-3/E-AC-3 up to 5.1). Opus always runs at 48 kHz.
- **`GET download/options`** adds `effort`, `rate {modes, cqDefault}`, `software {enabled, maxJobs, threads}`, `limits`, `advanced {<encoder>: {field: rule}}` (rules are `{type:"int"|"number", min, max}`, `{type:"enum", values}`, `{type:"bool"}`; `encoderParams.keys` likewise), `audioAdvanced`, `allowFfmpegArgs`. Encoder names: `av1_nvenc`, `hevc_nvenc`, `h264_nvenc` (hw) and `libsvtav1`, `libx265`, `libx264` (sw).
- **Wall-clock limit**: runtime × 4 on NVENC (at least 30 min), × 20 on the CPU (at least 1 h). Past it the run is killed and the job fails with that reason.
- Job adds `estimateIsGuess` and `software`.
