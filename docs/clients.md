# Building a client

The server provides data and enforces the rules. A native app (Selfish, the Apple apps, a TV app) draws its own UI. This page lists what an app has to do to behave like the web. Shapes are in the [API reference](api.md).

## At start

1. `GET /cantv/comments/me` once at login. Read `features` and feature-detect with it, not with the version number.
2. `POST /cantv/clips/warm` (optional). It builds the person's taste profile and promotions in the background, so the first cards are fast.
3. `GET /cantv/taste/me`. Refresh it on foreground and after the app's own rating or Not interested calls.
4. `GET /cantv/clips/badges` (no ids) for the tag colours, if the app draws tags.

## Rows and banners

- Filter `taste/me` → `avoid[].itemIds` out of every row and banner **before** drawing, so numbered rows stay 1 to 10.
- Home banner: `GET /cantv/promos/me` first (with the `text` chip), then the banner's usual titles. Skip any item already shown.
- Tags: `GET /cantv/clips/badges?ids=…` for the visible titles (max 100 per call).
  - The answer is already filtered for the viewer.
  - Show `new` as "Recently Added".
  - Call it **off the UI thread**: the first call after a server restart can take a few seconds.

## Previews

- **Which call:**
  - hover or focus card → `card/{id}`;
  - banner → `pick?slot=hero`;
  - details page → `list/{id}?slot=details`, item 0, about 1.2 s after opening.
- **Weighted draw:** pick from `card.clips[]` with probability ∝ `weight`. If it's empty, use `card.clip`, which may be a store trailer.
- **Sticky clips:** after a title showed a clip, the next focus shows the same clip, resumed. Draw again only after it ended, after real playback, or after an app restart.
  - Keep positions **in memory only**, never on disk.
  - Restart from `leadIn` when fewer than 4 s are left.
- **Start at `max(leadIn, resume)`**, using `hq.leadIn` when playing `hq`. Seek before the first frame shows.
- **Crop:** scale by `crop` (or `hq.crop`) about the centre.
- **Codecs:** send `codecs=` with what the device decodes. Always include `avc1`, and include `av01` wherever AV1 decodes, in hardware or software.
- **HLS quirks:**
  - Playlists are `.m3u8.txt` served as `text/plain`.
  - libmpv / ffmpeg: force `demuxer-lavf-format=hls`, and allow the `.txt` segment extensions (`allowed_segment_extensions=ALL`, `extension_picky=0`).
  - Prefer the **trimmed master** (`clips/master/…`) so the player doesn't fetch every rendition.
  - AVPlayer and the tvOS Top Shelf: use the **public HLS** route (`clips/hls/…`, proper MIME type, no token, `start=auto`).
- **Audio and subtitles:** follow the user's Jellyfin settings (`/Users/{id}` → `Configuration`) as in [Previews](previews.md#audio-and-subtitles), including the `subsFollow` filter. Re-check subtitles when the audio track changes.
- **Captions:** draw them yourself from the VTT (the web does). The player's own renderer may also line up, but that hasn't been verified.
- **Defaults** (local settings, per device): previews on, hover/focus cards on, sound on, "play the rest" off. If autoplay with sound is blocked, mute and keep a visible sound button.
- Never offer picture-in-picture for previews. Don't cache picks across a watch session, because progress changes the answer.

## Comments, ratings, profiles

- Get keys from `GET /cantv/key/{itemId}` and cache them per item.
- **Comments:**
  - Draw only what the server sends: `blurred` / `blurReason`, with a Reveal button that calls `reveal`.
  - While playing, send `positionTicks` with `sort=timestamp&limit=1000&episode=…` and refresh as playback advances.
  - Check `me.canWrite` before showing a composer. Respect `maxBodyLength`, `embedMode`, `embedAllowlist` and `prefs.embedImages`.
- **Ratings:** four tiers, and show `summary.liked` as "87% liked (n)". External scores come from the server, so the app never calls OMDb.
- **Profiles:** `GET /cantv/profiles/{id}`. Sections the person hid are simply absent.

## What the server already enforces

Spoiler gating (clips and comments), NSFW and parental limits, read-only and banned accounts, rate limits, library access (only titles the user can see), and the per-viewer tag rules. A client can't get around them.

## Privacy

- Keep clip positions and sticky picks in memory only.
- Don't send viewing data anywhere new without updating the privacy policy first.
- Flag images can come from jsDelivr (`flag-icons`) or be bundled.
