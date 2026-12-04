# Privacy

What Sampler keeps, where, for how long, and what leaves the server. Change this page together with the service's privacy policy.

## Stored on the server (SQLite)

| Data | Kept until |
|---|---|
| Comments, every edit, reactions, votes | Deleted by the author or an admin. Deleted comments stay as "deleted" so replies make sense. They also stay when the account is deleted, as part of other people's threads. |
| Ratings, Not interested, per-person settings, spoiler reveals, group memberships | The person changes them, or their Jellyfin account is deleted (removed at once). |
| Reports, bans | Resolved or lifted by an admin. |
| Admin log (incl. admin edits to someone's taste) | 1 year, or until the account it's about is deleted. |
| Promotions and groups | Deleted by an admin. |
| Weekly database copies | The newest 4 are kept (about a month). |

## Never stored

- **Computed taste** (anime share, genres, series vs. movies): computed on demand and held in memory for up to 30 minutes.
- **Clip resume positions and the sticky per-title clip:** browser memory only, gone on reload.
- **Who watches a show** for the "≥ 3 viewers" tag rule: only a count per show, in memory, rebuilt every 30 minutes.

## Who sees what

- People see their own data. Profiles show what the person allows; a private profile shows only the name.
- **Admins** (Jellyfin administrators) can see and edit anyone's ratings, Not interested list and favorites. People aren't shown admin edits; they go to the admin log.
- Promotions never reveal who else got them or which group was targeted.
- Plays on private profiles still count toward popularity ("≥ 3 viewers"), but only combined, never by person.

## What leaves the server

| Service | When | What is sent |
|---|---|---|
| **TMDB** | Next-episode lookups for continuing shows (cached 6 h) | The show's TMDB id only. Never user ids, names, IPs or per-person timing. |
| **OMDb** | Only if an OMDb key file is set, and only for titles Jellyfin's own OMDb cache lacks | The title's IMDb id. |
| **jsDelivr** | The browser loads flag images for hover cards | A normal image request from the viewer's browser. |
| **Image hosts** | When a comment embeds an image and the viewer allows embeds | A normal image request from the viewer's browser. |

Nothing else: previews, comments and ratings are all served from the Jellyfin server itself.
