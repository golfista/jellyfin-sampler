# Sampler

**Make a Jellyfin server feel like a streaming service.** Hover a poster and a preview starts. Every movie and show gets comments and ratings. Home builds itself around what each person watches.

[![License: GPL-3.0](https://img.shields.io/badge/license-GPL--3.0-blue)](LICENSE)
[![Jellyfin 12.4](https://img.shields.io/badge/Jellyfin-12.4-AA5CC3)](https://jellyfin.org)
[![Latest release](https://img.shields.io/github/v/release/golfista/jellyfin-sampler)](https://github.com/golfista/jellyfin-sampler/releases)

Sampler is a server plugin with two halves: web client code that Jellyfin's own web UI loads, and a JSON API under `/cantv/*` that native apps use for the same features.

---

## Features

### Previews
- **Hover cards.** Rest the pointer on a poster and a card opens with a short clip, the facts (quality such as 4K, spatial audio, seasons or runtime, moods) and language flags for the original audio, your dub and your subtitles.
- **Home banner and details pages** play previews too, with captions drawn in the viewer's own Jellyfin subtitle style.
- **Spoiler-safe.** A later season's clips wait until you've finished the season before it.
- **Picked for you.** What you rate, favorite and watch steers which clip you get.
- **Never transcoded.** Only pre-made browser copies play; without one, the card shows a still.

### Talk and rate
- **Comments** on every movie and show: replies, reactions, votes, pins. Episode and timestamp comments stay blurred until you've watched that far, and timestamped ones appear on the player's seek bar.
- **Four-tier ratings:** Ass, Bad, I like it, I love it. Titles show the server's own "% liked" next to IMDb, Rotten Tomatoes and Metacritic.
- **Profiles** per person, with a private option and a Join button for their SyncPlay group.
- **Moderation:** reports, NSFW controls, bans, blocks.

### A Home that knows you
- **Server-built Home and tabs for apps:** Continue watching, Next up, Genres, your Discover rows, "Because you watched", "More like", decades, hidden gems, genre pages, and a banner that leads with your own requests and favorites.
- **"Not interested"** and anything you rate Bad or Ass is never recommended to you.
- **Tags:** "Recently Added", "New Season", "New Episodes", worked out from when files actually arrived.
- **Schedules:** "New episodes every Saturday", "Season Finale drops on Friday ~3pm".

### For admins
- **Promotions** on the Home banner for everyone, a group or chosen people.
- **Everyone's taste** (view and edit), groups, settings, moderation, and an admin log.
- **Downloads:** server-side conversions into one MKV or MP4 with every chosen dub and subtitle, using the server's encoder settings.

People find their own settings under **Settings → Sampler**. Admins find the admin page under **Dashboard → Plugins → Sampler**.

## Install

**Requirements**
- Jellyfin **12.4** (target ABI 12.4.0.0).
- For the web parts (hover cards, comments panel, Settings → Sampler): the third-party **[File Transformation](https://github.com/IAmParadox27/jellyfin-plugin-file-transformation)** and **[Plugin Pages](https://github.com/IAmParadox27/jellyfin-plugin-pages)** plugins. Without them the API still works for native apps, but nothing is added to the web client.

**Steps**
1. Dashboard → Plugins → Repositories → **+**, and add
   ```
   https://raw.githubusercontent.com/golfista/jellyfin-sampler/main/manifest.json
   ```
2. Dashboard → Plugins → Catalog → **Sampler** → Install.
3. Restart Jellyfin.

## Setup

Everything works out of the box except what needs your own data or keys. Each item below stays **off until you set it up** in Dashboard → Plugins → Sampler → Settings.

| What | For | What leaves the server |
|---|---|---|
| **TMDB** key file | Next-episode times ("drops Saturday ~3pm") | TMDB ids only |
| **OMDb** key file | IMDb / Rotten Tomatoes / Metacritic scores Jellyfin's own OMDb cache lacks | IMDb ids only |
| **Seerr** address + key file | "Your request" banner slides and badges | Read-only calls to your own Seerr |
| **Previews** | Clips and trailers on cards, banner and details | Nothing: files on your own server ([Previews](docs/previews.md)) |
| **Hand-added clips** | Trailer and clip extras you drop next to a title play as previews | Nothing; MKVs are copied (not re-encoded) to MP4 |

Home's **Discover** and **Top 10** rows come from an external recommender that writes them into Jellyfin's display preferences ([API reference → Home](docs/api.md)). Sampler doesn't include one; without it, those rows don't appear and the rest of Home works as usual.

## Privacy

Written for the server's admin: on your server you are the operator, and what Sampler keeps about your users is yours to explain to them.

**Stored** in SQLite in Jellyfin's data folder (`cantv-comments/comments.db`), with a weekly copy (the last 4 are kept):
- comments with their edit history, reactions, votes, pins and reports. **A comment its author deletes is hidden, but its text and edit history are kept** (moderation needs them);
- ratings (four tiers), the "Not interested" list and comment blocks;
- each person's Sampler settings (NSFW mode, profile privacy and hidden sections);
- the "seen" lists: movies finished and how far each show was watched, used only for that person's own Home banner;
- admin promotions and user groups, and an admin log (moderation and admin taste edits) pruned after a year;
- cached IMDb / Rotten Tomatoes / Metacritic scores per title.

**Kept in memory only, never written:** computed taste profiles (at most 30 minutes), Home and tab visits, sign-in link and "Open in app" tickets (minutes), clip resume positions. Download conversions are files in Jellyfin's cache folder, deleted 6 hours after the last request and at every start.

**Who sees what, by default:**
- **Profile sheets are visible to every signed-in user**: what the person is watching now, their SyncPlay group, watch history, stats, ratings, taste, comments and favorites. Each person can make their profile private or hide single sections in Settings → Sampler. The admin page says this too.
- Comments are visible to every signed-in user; episode and timestamp comments stay blurred until the reader has watched that far.
- On title pages, ratings show only combined (the title's "% liked"); a person's own ratings show on their profile sheet unless they hide that section.
- Administrators always see full profiles, and can view and edit anyone's ratings, "Not interested" list and favorites on the admin page. The person isn't shown those edits; they are written to the admin log.

**Other people's viewing:** Sampler uses it in one place. A show's "New Season" and "New Episodes" tags show to people who don't watch it only when at least 3 different people played it in the last 30 days, and it never says who. Recommendations ("Because you watched", "More like") come from the viewer's own history and the library's genres, tags and studios.

**Outside services** are all off until you set them up (see [Setup](#setup)). Viewers' browsers load flag images from jsDelivr and, in comments, images from the allowed hosts (GIPHY by default), so those hosts see viewers' IP addresses.

**Deleting a person's data:** delete their Jellyfin account. Sampler then removes their ratings, "Not interested" list, blocks, settings, seen lists, group memberships, reveal marks and the admin log entries about them. Their comments stay, shown as from a deleted user. Weekly copies age out within 4 weeks.

## Documentation

| Page | Read it for |
|---|---|
| [Features](docs/features.md) | Everything a viewer sees, in detail |
| [Previews](docs/previews.md) | How clips are found, ranked, gated, played and subtitled |
| [Admin guide](docs/admin.md) | The admin page, every setting and its default |
| [API reference](docs/api.md) | Every route, request and response |
| [Building a client](docs/clients.md) | What a native app has to do to match the web |
| [Architecture](docs/architecture.md) | Source layout, data storage, caches, how the web code is injected |
| [Development](docs/development.md) | Build, versions, conventions |
| [Privacy](docs/privacy.md) | The longer privacy write-up |

Internal names are older than the visible one: the assembly is `Jellyfin.Plugin.CantvComments`, routes start with `/cantv/`, and the data folder is `cantv-comments/`. They stay that way so existing installs keep their data.

## Build from source

Needs the .NET 10 SDK.

```sh
./build.sh      # dotnet publish -c Release -> dist/
```

Copy `dist/Jellyfin.Plugin.CantvComments.dll` into a `Sampler_<version>/` folder under Jellyfin's `plugins/` folder and restart. More in [Development](docs/development.md).

## Status

Built for one family server and shared as is. Issues are welcome; there's no support promise. Development happens elsewhere and versions are published here when they're ready, so commits arrive in batches.

Works alongside **[Household](https://github.com/golfista/jellyfin-household)** (profile picker for linked accounts), but neither needs the other.

## License

Copyright (C) 2026 golfista

Sampler is free software: you can redistribute it and/or modify it under the terms of the **GNU General Public License version 3** as published by the Free Software Foundation. It comes with no warranty. See [LICENSE](LICENSE).

Bundled third-party code keeps its own licence: see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

Sampler is an independent project, not affiliated with Jellyfin, Netflix, TMDB or any streaming service.
