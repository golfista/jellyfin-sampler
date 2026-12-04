# Features

What a viewer sees in the Jellyfin web client once Sampler is installed. Native apps get the same data through the [API](api.md) and draw their own UI ([Building a client](clients.md)).

## Previews

### Hover cards (desktop web)

- Rest the pointer on a poster for **400 ms** and a card opens over it, centred on the poster and kept inside the row, clear of the top bar.
- About a second later a **preview clip** fades in. A second hover on the same title resumes the same clip where it stopped. A new clip is drawn only after it plays to the end, after you start real playback, or after a reload.
- The card shows:
  - the title's logo and art (wide cards keep their own art; tall posters switch to thumb or backdrop art);
  - quality (4K / HD) and Atmos;
  - season count for shows;
  - moods ("Exciting", "Dark", …);
  - the tag ("Recently Added", "New Season", "New Episodes");
  - the next-episode schedule;
  - **language flags**: the original language, your dub (or "no Spanish dub"), and your subtitles (or "no English subtitles").
- The logo and the sound button fade out after 2.2 s of no movement. Touch devices get no hover cards.

### Home banner (Spotlight)

- The banner on Home and Discover plays a preview behind each slide, about 0.9 s after it shows. The synopsis fades out a few seconds later so the clip is visible.
- At the end the art fades back.
- On big screens the banner may play a higher-quality copy (VP9 / AV1, up to 4K) when the browser can decode it.
- It pauses when you scroll away.
- Titles an admin promoted come first, with their chip ("Recommended by admins", "New season", …).

### Details page

- The top preview starts about 1.2 s after opening a movie or show.
- **Play the other previews one after another** is off by default, since later clips can spoil.
- A clip already playing in a hover card or the banner carries on in the details page from the same frame.

### What decides which preview

See [Previews](previews.md). In short:
- Real clips come first: hooks, then moments, then teasers, then trailers. A store trailer from Apple TV, Prime Video or YouTube is used only when a title has no clip.
- Clips about a later season wait until you've finished the seasons before it.
- Your ratings, favorites and plays tilt the draw towards the kind of scene you like.

### Audio and subtitles

Previews follow your **Jellyfin** playback settings:
- **Audio:** your preferred audio language if the clip has it, else the original.
- **Subtitles** follow your subtitle mode (None, Only forced, Default, Smart, Always) and subtitle language.
  - If the dub you prefer doesn't exist, the original plays with subtitles in your language.
  - A subtitle track is shown only when it was written for the audio that's actually playing.
- Captions use your Jellyfin subtitle appearance (font, size, colour). Italics are kept; song lyrics are italic with ♪.

### Settings → Sampler → Previews (per browser)

| Setting | Default |
|---|---|
| Play preview clips (hover cards, Home banner, details pages) | on |
| Show a card with a preview when hovering a poster | on |
| Play previews with sound | on (falls back to muted if the browser blocks it) |
| On details pages, keep playing the title's other previews one after another | off |

## Comments

- **One thread per movie or show.** Show comments can be tagged to an episode, and there's an episode picker.
- **Replies** at any depth, **reactions** (👍 ❤️ 😂 😮 😢 🔥, one per person), **likes / dislikes**, and **pins** (admins).
- **Spoiler protection is automatic and per viewer:**
  - A comment tagged to an episode or movie stays blurred until you've started it.
  - A comment with a **timestamp** ("1:21:11") stays blurred until your playback passes that point. Typing a time in the text sets it.
  - A comment marked as a spoiler stays blurred until you reveal it (remembered).
  - The server never sends blurred text, so no client can peek.
- **NSFW:** hide, blur or show, your choice. Accounts with a parental limit below PG-13 never see NSFW comments.
- **Edits** are unlimited and every version is kept (viewable history). Deleting leaves "deleted" in place so replies stay readable.
- **Reports** (spam, harassment, unmarked spoiler, should be NSFW, inappropriate, other) go to the admins' Moderation tab.
- **Images and links:** image links show inline when you allow it (any https host by default; admins can switch to an allow-list).
- **In the player:**
  - avatars on the seek bar at comment timestamps;
  - an optional strip under the seek bar that shows comments as playback reaches them;
  - a side panel;
  - clicking a timestamp seeks there.
- Limits: 1 post per 10 s and 20 per hour; reactions, votes and ratings are rate-limited too (admins exempt). Read-only accounts (such as a demo account) can read but not post.

## Ratings

- **Four tiers:** 1 Ass · 2 Bad · 3 I like it · 4 I love it. Ass and I love it use a double-thumb icon.
- Works on movies, shows, seasons and episodes.
- Each title shows **"87% liked (n)"** from the server's own ratings, next to **IMDb**, **Rotten Tomatoes** and **Metacritic** scores. Those come from Jellyfin's OMDb cache, so the browser never calls OMDb.
- Rating a movie or show Bad or Ass also puts it on your avoid list (below).

## Taste and "Not interested"

- **Not interested** (⊘ on cards and rows, with undo) removes a title from your recommendations and banners.
- Your **avoid list** = Not interested + Bad + Ass. It's filtered out before rows are drawn, so a Top 10 still counts 1 to 10.
- Your taste (ratings, favorites, what you watched) also shapes:
  - which preview you see;
  - the Discover tab;
  - the Discover tab's anime mix (worked out by the Discover job from this data): under 10% anime in your history means no anime picks, and a brand-new account starts at about 20%;
  - anime-aware promotions, which skip people under the admin's anime share.

## Tags: Recently Added, New Season, New Episodes

| Tag | When |
|---|---|
| **Recently Added** | A movie added in the last 14 days (admin setting), or a whole show none of which is older than that window + 7 days. Shown to everyone. |
| **New Season** | A show's newest season (2 or later), none of which is older than the window + 7 days. |
| **New Episodes** | New episodes of a season that was already here. |

**New Season** and **New Episodes** only show to someone who has played the show, or to everyone when at least 3 people played it in the last 30 days. Only counts are kept, never who.

A show you've started never says **Recently Added**. It says **New Episodes** while it has episodes you haven't played that arrived in the last 21 days, and nothing once you've played them.

Colours are set by the admin (default white on near-black) and are the same on the web and in apps.

## Schedules

For continuing shows, the hover card, banner and details page say when the next episode lands:
- "New episodes every Saturday" (or "every other Saturday");
- "New episodes drop tomorrow ~3pm";
- "New season, new episodes drop on Saturday ~3pm";
- "Season Finale drops on Friday" / "Series Finale drops on …".

It uses today / tomorrow / a weekday, never a date. The time is when episodes usually show up on this server (plus an admin delay), not the broadcast time.

## Profiles

- A profile sheet per person:
  - what they're watching now, and what they're bingeing;
  - recent history and stats (hours all time and this month, titles watched, top genres, anime share, longest binge);
  - recent and top ratings;
  - favorites and recent comments;
  - a **taste match** with you, once you share at least 5 rated titles.
- **Private profile** hides everything except the name. People can also hide single sections.
- If the person is in a SyncPlay group, a **Join** button joins it.

## Settings → Sampler (per person)

- **NSFW comments:** hide / blur / show.
- **In the player:** show comments on the seek bar; show comments under the seek bar as playback reaches them.
- **Images:** show image links as images.
- **Previews:** the four switches above.
- **Your profile:** private on or off.

Admins can lock some of these for everyone.
