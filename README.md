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
