# Sampler

A Jellyfin 12.4 server plugin that makes a library feel like a streaming service: **preview clips** on hover and on the Home banner, **comments and ratings** on every movie and show, a **taste profile** that steers what gets recommended, and an **admin page** for promotions, "Recently Added" / "New Episodes" tags and moderation.

It ships its own web client code, injected into Jellyfin's web UI, and a JSON API under `/cantv/*` for native apps.

> Internal names are older than the visible one: the assembly is `Jellyfin.Plugin.CantvComments`, routes start with `/cantv/`, and older notes call it "cantv Social" or "cantv Comments". Users only see "Sampler".

## What it does

| Area | What people get |
|---|---|
| **Previews** | Hover a poster and a card opens with a short clip, facts (4K, Atmos, seasons, moods) and language flags. The Home banner and details pages play previews too. Clips are picked by taste, never spoil a season you haven't reached, and never transcode. |
| **Comments** | One thread per movie or show, with replies, reactions, votes and pins. Comments tagged to an episode or a timestamp stay blurred until you've watched that far. NSFW comments follow your setting. Timestamped comments appear on the player's seek bar. |
| **Ratings** | Four tiers: Ass, Bad, I like it, I love it. Each title shows the server's own "% liked" next to IMDb, Rotten Tomatoes and Metacritic scores. |
| **Taste** | Ratings, favorites, plays and "Not interested" shape which previews you see and feed the Discover tab's recommendations. Anything you rate Bad or Ass, or mark Not interested, is never recommended to you. |
| **Tags** | "Recently Added", "New Season" and "New Episodes" on cards and in apps, worked out from when files arrived. The two "New" tags only show to people who watch the show, or when it's popular here. |
| **Schedules** | "New episodes every Saturday", "New episodes drop tomorrow ~3pm", "Season Finale drops on Friday", worked out from airings and from when episodes land on the server. |
| **Promotions** | Admins can feature a title on the Home banner for everyone, for a group or for chosen people, with a label and dates. |
| **Profiles** | A profile sheet per person (with a private option), and a Join button for their SyncPlay group. |
| **Admin page** | Promotions, user groups, everyone's taste (view and edit), settings, moderation (reports, bans) and an admin log. |

People find their own settings under **Settings → Sampler**. Admins find the admin page under **Dashboard → Plugins → Sampler**.

## Documentation

| Page | Read it for |
|---|---|
| [Features](docs/features.md) | Everything a viewer sees, in detail |
| [Previews](docs/previews.md) | How clips are found, ranked, gated, played and subtitled |
| [Admin guide](docs/admin.md) | The admin page, every setting and its default |
| [API reference](docs/api.md) | Every route, request and response |
| [Building a client](docs/clients.md) | What a native app has to do to match the web |
| [Architecture](docs/architecture.md) | Source layout, data storage, caches, how the web code is injected |
| [Development](docs/development.md) | Build, deploy, versioning, verifying a release |
| [Privacy](docs/privacy.md) | What is stored, for how long, and what leaves the server |

## Install

Requirements:
- Jellyfin **12.4** or newer in the 12.4 line (the plugin's target ABI is 12.4.0.0).
- For the web parts (hover cards, comments panel, Settings → Sampler): the third-party **[File Transformation](https://github.com/IAmParadox27/jellyfin-plugin-file-transformation)** and **[Plugin Pages](https://github.com/IAmParadox27/jellyfin-plugin-pages)** plugins. Without them the server API still works (native apps use it directly), but nothing is added to the web client.

1. Dashboard → Plugins → Repositories → **+**, and add:
   `https://raw.githubusercontent.com/golfista/jellyfin-sampler/main/manifest.json`
2. Dashboard → Plugins → Catalog → **Sampler** → Install.
3. Restart Jellyfin.

Every outside service is **off until you set it up** in Dashboard → Plugins → Sampler → Settings:

| Service | What it's for | What is sent |
|---|---|---|
| TMDB (key file) | "New episodes drop on Saturday ~3pm" next-episode times | TMDB ids only |
| OMDb (key file) | IMDb / Rotten Tomatoes / Metacritic scores Jellyfin's own OMDb cache lacks | IMDb ids only |
| Seerr (address + key file) | "Your request" banner slides and badges | Read-only calls on your LAN |

The web client loads flag images from jsDelivr for the hover card's language flags. Preview clips come only from files on your own server (see [Previews](docs/previews.md)); without a trailer store or clip copies the cards and banner simply show stills.

## Privacy

Written for the server's admin: on your server you are the operator, and what Sampler keeps about your users is yours to explain to them.

**Stored** in SQLite in Jellyfin's data folder (`cantv-comments/comments.db`), with a weekly copy (the last 4 are kept):
- comments with their edit history, reactions, votes, pins and reports;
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
- "Popular here" signals (the "New Episodes" tag for people who don't watch a show) need at least 3 different viewers and never say who.

**Outside services** are all off until you set them up: TMDB (TMDB ids only), OMDb (IMDb ids only) and your own Seerr (read-only, on your network). Viewers' browsers load flag images from jsDelivr and, in comments, images from the allowed hosts (GIPHY by default), so those hosts see viewers' IP addresses.

**Deleting a person's data:** delete their Jellyfin account. Sampler then removes their ratings, "Not interested" list, blocks, settings, seen lists, group memberships, reveal marks and the admin log entries about them. Their comments stay, shown as from a deleted user. Weekly copies age out within 4 weeks.

## Build from source

Needs the .NET 10 SDK.

```sh
./build.sh      # dotnet publish -c Release -> dist/
```

Copy `dist/Jellyfin.Plugin.CantvComments.dll` into a `Sampler_<version>/` folder under Jellyfin's `plugins/` folder and restart. More in [Development](docs/development.md).

## Status and licence

Built for one family server and published as is. Issues are welcome; there is no support promise.

MIT licence, see [LICENSE](LICENSE). Bundled third-party code is listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

Sampler is an independent project, not affiliated with Jellyfin, Netflix, TMDB or any streaming service.
