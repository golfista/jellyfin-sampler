# Previews

How Sampler finds, ranks, gates and plays preview clips. The rules here are enforced on the server; clients only play what they're given.

## Two rules that never change

1. **Previews are never transcoded.** Only pre-made browser copies play. A title without one shows its still artwork. (Only the Trailer button may go through Jellyfin's normal player.)
2. **Clips are never skipped for "wrong" audio.** If a clip is bad, it gets fixed at the source, not filtered at play time.

## Where previews come from

### Clips (Jellyfin extras)

- Clips are a title's Jellyfin **extras** in `clips/`, `trailers/` and `extras/` folders. Copies of a `clips/` file in `extras/` are ignored.
- Each one is described by **tags**: `kind:`, `moment:`, `variant:`, `aspect:`, `season:`, `spoiler:`, `angle:`. Without tags, they're guessed from the file name.
- **Kinds:** `hook`, `clip` (moment), `teaser`, `trailer`, `recap`, `music`, `extra`. **Only hook, clip, teaser and trailer ever play.** Promos such as "Welcome to Netflix", date announcements and reunion specials count as `extra` and never play.
- A clip plays only if it has a **browser copy**:
  - The copy lives at `.cantv-trailers/<movie|tv>-<tmdb>/clips/<extraId>/master.m3u8.txt`.
  - It's an HLS master with one video variant, audio renditions `a-<lang>/` and WebVTT subtitle renditions `s-<lang>/`. Each rendition is a single fMP4 read by byte ranges.
  - Every playlist ends in `.m3u8.txt` because Jellyfin's `/web` refuses `.m3u8`, `.vtt` and `.m4s`.
  - Files are served from `/web/trailers/…?v=<mtime>`; the `?v=` stamp changes whenever a file is rebuilt.
- A `meta.json` next to the copy carries the **crop** (baked-in bars) and **subsFollow** (which audio each subtitle track was written for).

### Hand-added clips (0.5.16)

Drop a clip into a title's `trailers/` or `clips/` folder and it plays as a preview by itself, without the clip pipeline:

- **Which files:** only Jellyfin's Trailer and Clip extras (`trailers/`, `clips/`), never `extras/` or featurettes.
  - Not files with a `kind:` tag: those are the pipeline's, and they get their own copies.
  - On a title whose store has Apple trailers, `trailers/` files are skipped: they're Apple's MKVs.
  - Not titles or clips on the admin exclusion list.
  - A new file waits **24 hours** first, in case a pipeline is still working on it.
- **How it plays:** never transcoded.
  - An MP4 with browser-friendly video (H.264, AV1, VP9) and audio (AAC, Opus, FLAC, MP3) plays straight from the file.
  - An MKV with those codecs gets an MP4 copy: the same video and audio, copied, not re-encoded, playable audio tracks only. The copy is made by the scheduled task **Prepare hand-added previews**, every 6 h, in the auto copies folder (default `/media/.cantv-autoclips`, on the HDD).
  - Anything else (HEVC, AC-3, E-AC-3, DTS, TrueHD, PCM, xHE-AAC audio) keeps its still. The admin page's **Previews** tab lists it with the reason.
- **Served at** `/cantv/clips/file/<extraId>/<version>.mp4` (the `mp4` field of a Clip).
- **Lead-in and crop:** the task writes `sources.json` in the auto copies folder, and `tools/leadin.py --autoclips` measures those files into `leadin.json` there.

### Store trailers (fallback)

- A title **without any playable clip** gets one trailer from the trailer store, `.cantv-trailers/<key>/index.json`.
- Sources: Apple TV (4K Dolby Vision HLS), Prime Video and YouTube (H.264 MP4, with an optional big-screen `hq` copy in VP9 or AV1).
- **Choosing an entry:**
  1. the viewer's best language;
  2. then the best kind: hand-made preview > teaser > trailer;
  3. then a source tie-break: Apple > Prime > YouTube;
  4. then one at random.
- Entries whose video, `hq` or subtitle file is missing are skipped.
- On a show, an entry tagged `"season": N` waits until seasons 1 to N-1 are finished.
- The details page never gets a store trailer through `pick`; it can get the store's hand-made previews through `list`.

## Ranking

`RankFor` / `PickFor` in `Services/ClipService.cs` score every candidate:

1. **Kind:** hook > moment clip > teaser > trailer. The gap is bigger than the daily rotation and the language bonus combined, so clips always beat trailers.
2. **Spoiler gate** (from the viewer's watch progress):
   - `season:N` needs seasons 1 to N-1 finished;
   - `spoiler:1` needs the title started; `spoiler:2` needs it (or that season) finished.
   - Watching an episode clears the progress cache for that person at once, so the next season's clips unlock straight away.
3. **Taste affinity**, multiplied by the clip's `angle:` tags:

   | Signal | Weight |
   |---|---|
   | Rated I love it | 1.5 |
   | Favorite | 1.2 |
   | Rated I like it | 1 |
   | Watched | 0.6 |
   | Rated Bad | −0.6 |
   | Rated Ass | −1.2 |

4. **Language bonus** for the viewer's audio language.
5. **Daily jitter** per person, so the same title doesn't always open on the same clip.

The hover card gets up to 8 candidates with weights `e^(3·(score − best))` and draws one locally, so each hover can differ without another request. The best clip still wins most of the time.

## Lead-in

- US trailers often open with the MPA green-band or red-band card. Files are never cut. Instead, `tools/leadin.py` measures the first 20 s of every store video, `hq` copy and clip copy, and writes `<key>/leadin.json`.
- **What counts as a lead-in:**
  - a still card at the very start (black before it allowed), plus the black or fade after it;
  - green: ≥ 60% of the frame for ≥ 1 s;
  - red: ≥ 90% of the frame for ≥ 1.5 s.
- **Since Nov 28 2026 (owner):** also silent black at the start, and dark opening cards (distributor and studio logos on black), up to the first 12 s. If the dark part runs past 12 s, nothing is skipped: that's a dark trailer, not a lead-in.
- **An admin can set a start** for any preview (admin page → Previews → Preview start). It wins over the measured one.
- Every Clip and Trailer carries `leadIn` (seconds), and `hq.leadIn` covers the `hq` file. Players start at `max(leadIn, resume)`, and every "has it really started" threshold is relative to it.
- The scan runs after every download job and rescans only changed files.

## Crop (baked-in bars)

- **Clips:** `crop` comes from the clip's `meta.json` (letterbox or pillarbox).
- **Store trailers:**
  - The same scan measures the bars on every keyframe after the lead-in and keeps only clean, centred bars over 2% of the side.
  - Only **letterbox** is sent, as `h / croppedH`. A pillarboxed 4:3 trailer would lose too much height.
  - Values under 1.03 count as 1, and the factor is capped at 1.45.
  - `hq.crop` belongs to the `hq` file.
- `null` = not measured; `1` = measured, no bars. Clients scale the video by `crop` about its centre.

## Audio and subtitles

- **Audio:** the viewer's Jellyfin `AudioLanguagePreference` if the clip has it, else the `DEFAULT=YES` rendition (the original). Spanish means es-419 unless the device locale is es-ES.
- **Subtitles**, by Jellyfin `SubtitleMode`:

  | Mode | Shown |
  |---|---|
  | None | never |
  | OnlyForced | a forced track in the audio or subtitle language |
  | Default / Smart | full subtitles in the subtitle language (else the audio preference, else the browser language) when the audio isn't already in that language; otherwise forced subs if any |
  | Always | always, in that language |

- **subsFollow:** a subtitle file can be the transcript of a dub rather than of the original. A track is offered only when its `subsFollow` value is empty (unsure), missing, or equals the playing audio language.
- **Captions are drawn by Sampler's own renderer** on the web, not by the player:
  - The cues are fetched and shown by `currentTime` each frame.
  - Styling follows the user's Jellyfin subtitle appearance.
  - `<i> <b> <u>` are kept and other tags stripped. Identical cues repeated across segment seams show once.

## Codecs

- About 80% of clip copies are **AV1 10-bit**; the rest are H.264. There's one variant each and no H.264 fallback for AV1 clips.
- Store MP4s are always H.264. Apple trailers are H.264 or HEVC / Dolby Vision.
- Clients can pass `codecs=` to filter out what they can't decode; see [API](api.md#codec-filter). A filtered-out clip falls through to the store trailer, and with nothing left the still shows.
- The web relies on the browser's AV1 decoder. Native apps should list `av01` wherever they can decode it, in hardware or software.

## Caching

| What | How long |
|---|---|
| Clip catalog per title | 10 min |
| Taste profile per person | 30 min, rebuilt in the background (never blocks a request); `POST clips/warm` starts it on page load |
| Watch progress per person | 30 min, dropped at once on any watched-state change |
| Hover-card title facts (quality, Atmos, seasons, tag) | 15 min |
| Language flags | 1 h |
| Codec list per master | by file mtime |
| Lead-in / crop sidecars | by file mtime |

Clip resume positions and the "sticky" per-title pick live in browser memory only and are never stored.
