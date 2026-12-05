# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## What this is

Crossfade is a multi-user, Docker-hosted web app that keeps two linked playlists on different music services in step, both ways, about every minute. It starts with Spotify and YouTube Music. It follows the architecture and patterns of its sibling projects LaLira (D:\Programming\LaLira) and Recall (D:\Programming\LearningPortal) and reuses their user handling, settings, backups, release notes and design system.

- **Links.** A link pairs one playlist on one service with one on another (an existing playlist, or a new private one created with the link). A playlist can be in only one link. A new link starts in **Preview**: the link page shows what the first sync will add to each side (a merge; nothing is removed) and "Start syncing" makes it **Active**.
- **Pairs before the first sync.** The preview lists songs that may be the same on both sides: taken as one song but written differently ("(1995 Version)" vs "- 1995 The Master Version"), or close (score ≥60, or same name and artists, e.g. a remix and the album version). Per pair the user keeps both (default: one song, nothing copied, removals still sync) or picks one side's version, which marks the other side's entry `SongItem.Replace`; the sync then adds the best match of that version and removes the old entry. The match dialog offers the same "X's version" choice after the first sync (`SyncEngine.UseVersionAsync`).
- **Several accounts per service.** A user can connect any number of accounts per provider (YouTube brand accounts: Google's chooser picks the channel, the channel ID is the account's `ExternalId`), unique per (user, provider, ExternalId). "Connect again" (`/connect/{provider}?connection=ID`) must sign in as the same account; without `connection` another account is added, or an existing one refreshed. A link joins two different connections (normally two services). Account names show next to the service only where the user has several accounts there (`SideView.AccountName`).
- **Two-way sync.** Additions and removals both sync. A song removed on one side is removed on the other, recorded in the history, and can be restored. Re-adding a removed song brings it back on both sides.
- **Matching.** ISRC when both sides know it (score 100), otherwise title (normalized: no feat./remaster/version noise), artists and duration, with a penalty for live/remix/acoustic words that only one side has. ≥80 is confident, <60 is a **best guess**: always added (the user's choice), flagged in the songs list and the history, and replaceable from search candidates or a pasted link. Nothing found → retried after a day.
- **Safety.** If ≥10 songs and more than half of a playlist disappear at once, the link pauses instead of removing them on the other side (`MassRemovalException`). Five failures in a row → an email (if the user's "Problem emails" switch is on) plus an overview notice; the same when a connection needs to be signed in again.
- **Overview, Services, New link, link page** are the user's pages; Admin settings registers each service's OAuth app (client ID and secret, step-by-step setup, the redirect URI to register), the sync interval and shows today's quota.
- **Homepage widget.** Per-user token (only its SHA-256 hash stored, prefix `cfd_`), `GET /api/homepage` with `X-API-Key`.
- **English only**, but every text goes through `T[...]` so a language can be added as `src/Crossfade.Core/Localization/<code>.json`. Region format (de-CH, de-DE, en-US, …) and time zone are per user and decide how dates and numbers look.

### Taken over from LaLira/Recall
- No open sign-up: the first user is admin and invites others; optional account requests from the sign-in page. Admin pages via the user menu.
- SMTP with test email, What's new banner and release-notes page from `CHANGELOG.md`, backups (daily automatic, download with optional password, restore with restart, `before-update-…` backup before migrating), Dark/Light/System themes, PWA install.

## Commands

```
dotnet build Crossfade.slnx
dotnet run --project src/Crossfade.Web       # http://127.0.0.1:5340, data in ./data
dotnet test tests/Crossfade.Tests
docker compose up --build                    # host port 8340
dotnet ef migrations add <Name> --project src/Crossfade.Core --startup-project src/Crossfade.Web --output-dir Data/Migrations
```

The dev address is `127.0.0.1`, not `localhost`: Spotify refuses `localhost` redirect URIs.

## Workflow

Queue feedback and change requests; start only when the user says "go". Questions that need no change can be answered right away.

## Git workflow

Never run `git commit` or `git push` unless the user explicitly asks in that turn; a commit approval is not a push approval. Every change starts on its own branch off an up-to-date main; after a merge, pull, delete merged branches (`-d`) and `git fetch --prune`. Commit as `geeForceOne <1780268+geeForceOne@users.noreply.github.com>`. Nothing secret is ever committed (databases, keys, backups, `.env`, client IDs/secrets, tokens); check staged files before every commit. Releases: push a `vX.Y.Z` tag; the workflow publishes `ghcr.io/geeforceone/crossfade` and a GitHub release from that version's `CHANGELOG.md` section.

## Architecture

.NET 11 (`net11.0`), Blazor Server (interactive server, prerendering off), `.slnx`, SQLite via EF Core (`IDbContextFactory`), ASP.NET Identity, Data Protection, MailKit.

- **`src/Crossfade.Core`**: models, persistence, providers, sync, alerts, backups, email. Every query is scoped by user ID.
- **`src/Crossfade.Web`**: UI, Identity, OAuth endpoints (`/connect/{provider}` and its `/callback`), the homepage API, the hosted `SchedulerHost`.
- **Providers** (`Core/Providers`): `IMusicProvider` per service (key, name, color, capabilities, setup steps, OAuth, playlists, tracks, search), registered in DI and listed by `ProviderRegistry`. A new service is a new provider class plus its registration; pages, admin settings and sync pick it up. Calls go through `IProviderSession.SendAsync`, which refreshes tokens, books quota, retries once after a 401 and maps 429/quota errors to exceptions.
- **Sync** (`Core/Sync/SyncEngine`): per link, check each side's cheap change token; read changed sides fully; `Reconcile` the read into the link's songs (relinked track IDs, removals, re-adds, same song already on the other side); push missing songs (search, add); remove songs removed elsewhere. One lock per link. The scheduler runs every minute and immediately when `SyncSignal` is woken ("Sync now", start, resume, restore). A link that finds nothing to do is checked less often: 1, 2, 5, 10, 15 min (`PlaylistLink.QuietChecks`, never longer than 15); a change, "Sync now" or opening the Overview or the link page goes back to 1 min. Where an account has several playlists to check, one account check per tick (`IMusicProvider.GetChangeTokensAsync`: Spotify `/me/playlists` with `snapshot_id`, YouTube `playlists.list mine=true` with `itemCount`) serves all its links, and links due within 15 min come along.
- **YouTube titles.** Playlist items only name the uploading channel, often an automatic one ("Release - Topic"). `videos.list` (1 unit per 50) adds each video's length and, for label-delivered videos, the exact title, artists and album from the description ("Provided to YouTube by …", "Title · Artist"; `TrackText.FromYouTubeDescription`). `TrackText.SplitTitle` separates a title's version part (" - 2001 Remaster", "(Album Version)"), counted only when it contains a version word.
- **YouTube quota.** The YouTube Data API allows 10,000 units a day per Google Cloud project, shared by all users, reset at midnight Pacific. A list page costs 1, insert/delete 50. Checks use the playlist's item count (1 unit) and a full read at most hourly; `QuotaService` keeps 1,000 units in reserve and lengthens YouTube check intervals so checks use at most 40% of the quota. Matching uses YouTube Music's internal search (`music.youtube.com/youtubei/v1/search`, client `WEB_REMIX`), which costs no quota; if it breaks, check its JSON shape first (`YouTubeMusicProvider.ParseSearch`, covered by a test).
- **Spotify (Feb 2026 API).** `/me/playlists`, `/playlists/{id}/items` (track in `item`, legacy `track`), add/remove via `/playlists/{id}/items`, search limit ≤10. Development mode: at most 5 users, each added in the Spotify dashboard, owner needs Premium. Redirect URIs: https or `http://127.0.0.1:PORT` only.
- **Google** signs users out after 7 days while the consent screen is in Testing; it must be published.

- **Demo mode** (`Web/Demo/DemoProvider.cs`, Development only, `Demo__Enabled=true` with `Storage__DataDirectory=../../demo-data`): the providers are swapped for invented playlists kept in `demo-playlists.json`; sign-in returns straight to the callback. Used for the README screenshots in `docs/screenshots/` (headless Chrome, 1440×900 at 2×, phone 390×844 at 3×). Never use real names or data there. Settings are cached: restart after changing them in the database.
- **GitHub Pages** (`docs/`): home page and privacy policy, needed to publish the Google OAuth app (no more 7-day sign-outs). Keep the privacy policy in step with the scopes the providers request.

- **Logging** (`Core/Logging`): console plus one file per day in `/data/logs` (kept 14 days), shown and downloadable on Admin → Logs. `ProviderHttpLog`, the handler of the shared `HttpClient`, logs every music service request (secret query values replaced by "…"); refusals with their body, a 429 also with Retry-After and headers. Scopes say who caused a line: `link N` (sync), `Spotify connection N` (`ConnectionService.SendAsync`), `page /path · user ID` (`ActivityCircuitHandler`). After a 429, `ConnectionService` sends nothing to that provider until Retry-After has passed, for every link and page; a `QUOTA_EXCEEDED` body waits at least an hour, longer if Retry-After says so (Spotify's Development Mode quota counts the whole developer account and asks for hours). Log lines write waits as durations, not UTC clock times.

### Hosting and secrets
- Everything persistent lives under `/data` (Docker volume); paths from `Storage__*`. The container listens on 8080.
- Client secrets, the SMTP password and all OAuth tokens are encrypted with Data Protection; an unreadable value counts as "not set" and the UI says so. OAuth redirects use the app address from Admin settings (`EmailSettings.PublicUrl`), else the current address; the Services page accepts a pasted callback address when the redirect can't be opened.

## Conventions

- **Verify external APIs, don't work from memory.** Spotify and YouTube change their APIs; check current docs before coding against them.
- Shared awaitable `ConfirmDialog`, `PromptDialog`, `Toast` in `Components/Shared/`; pages inherit `AppPage` (`RunAsync`, `ErrorText`, `PageToken`).
- Hand-written CSS in `wwwroot/css/app.css`, dark-first with a light theme. A service shows in its brand color through `--provider` (`ProviderBadge`). Every page uses the full width.
- **Logo:** two crossfade curves (fading out, fading in) over the faint bars of a level meter, a lit dot where they cross. Animated by `wwwroot/js/brand-motion.js` (draw, glide, pulse, swap): once on hover or on load, in a loop while busy. Below 40 px a simpler mark; `favicon.svg` is the simple mark with fixed colors. Nothing moves under `prefers-reduced-motion`.
- Texts keyed by their English wording (`T["..."]`, `T.Plural`); Core throws `InputException`/`NotFoundException` with English messages. Dates and numbers always through `Format` with the user's region format and time zone, never the server culture.
- **Migrations are never regenerated or edited once they exist**; a schema change is a new migration.
- Table cells are never `display: flex`; put a `<div class="row-actions">` or similar inside.
- **Gotcha:** numbers in SVG attributes use the invariant culture.
- **Gotcha:** write aria booleans as `"@(x ? "true" : "false")"`; Blazor drops `false` bool attributes.
- **Reconnect screen** (`Components/Layout/ReconnectModal.razor`, styled in app.css `.reconnect`): the animated logo and Crossfade's own texts, like MeuralImageBackup's. Blazor keeps `components-reconnect-show` while retrying or failed, so the CSS hides the first-attempt line in those states. A logo loop rests while hidden; the script calls `brandMotion.startLoops()` when the dialog opens.
- **Gotcha:** navigating to `/connect/...` needs `forceLoad: true`; it's a server endpoint, not a page.
