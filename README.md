<div align="center">

<img src="docs/logo.svg" width="112" alt="Crossfade logo: two crossing curves over a level meter">

# Crossfade

**Your playlists, in step on every service.**

Keeps a Spotify playlist and a YouTube Music playlist the same, both ways. Self-hosted.

[![Release](https://img.shields.io/github/v/release/geeForceOne/crossfade?color=8b7cf6)](https://github.com/geeForceOne/crossfade/releases)
[![Docker image](https://img.shields.io/badge/docker-ghcr.io%2Fgeeforceone%2Fcrossfade-2496ed?logo=docker&logoColor=white)](https://github.com/geeForceOne/crossfade/pkgs/container/crossfade)
[![License: MIT](https://img.shields.io/badge/license-MIT-5ec8d8)](LICENSE)
[![.NET 11](https://img.shields.io/badge/.NET-11-512bd4?logo=dotnet&logoColor=white)](https://dotnet.microsoft.com)

</div>

<picture>
  <source media="(prefers-color-scheme: light)" srcset="docs/screenshots/link-light.png">
  <img src="docs/screenshots/link.png" alt="A linked playlist in Crossfade: Spotify and YouTube Music side by side, every song with how it was matched" width="100%">
</picture>

## Why Crossfade

You listen on Spotify at home and on YouTube Music in the car, or your partner uses the other one. Crossfade links one playlist on each service and keeps them the same: additions and removals, in both directions, about every minute.

### See it before it happens

Nothing changes until you've seen what the first sync will do. Both playlists end up with every song, and nothing is removed.

Songs that might be the same are paired up for you, such as a remaster written two different ways or a remix next to the album version. Keep both, or pick one side's version for both playlists.

<img src="docs/screenshots/preview.png" alt="The preview before the first sync, with songs that may be the same on both sides" width="100%">

### Matching you can trust

Exact matches by ISRC where both services know it. Otherwise by title, artists and length through YouTube Music's own search, without the "(Official Video)", "feat." and "Remastered" noise.

Unsure matches are added anyway but flagged as best guesses. One click shows the alternatives, or you paste the right link.

<img src="docs/screenshots/match.png" alt="The match dialog: candidates with their score, or paste a link" width="100%">

### Hard to break

If more than half of a playlist suddenly disappears, Crossfade pauses the link instead of emptying the other side. Every addition and removal is in the history, and a removed song can be put back on both sides with one click.

If something goes wrong, you get an email and a notice on the overview.

<img src="docs/screenshots/history.png" alt="The history of a link: songs added, removed and restored" width="100%">

### And also

- **Several accounts per service**: YouTube brand accounts, a family Spotify, any two accounts linked together.
- **For the whole household**: the first user is the admin and invites the others; everyone's links stay private.
- **Themes and formats**: dark and light themes, your own date and number format, installable as an app, works on your phone.
- **Backups built in**: daily automatic backups, download with an optional password, restore in one step.
- **A [homepage](https://gethomepage.dev) widget** with your links at a glance.

## A look around

**Overview.** Every link at a glance: its two playlists, how many songs each has, when it last synced, and a flagged best guess. A link that hasn't started yet is shown with a dashed border.

<img src="docs/screenshots/overview.png" alt="The overview: every link with its two playlists" width="100%">

**New link.** Pick one playlist on each service, or let Crossfade create a new private one. Playlists already in a link don't show up.

<img src="docs/screenshots/new-link.png" alt="Creating a link: one playlist on each service" width="100%">

**Services.** The accounts you've connected, one card per service, with "Connect again" and "Connect another account".

<img src="docs/screenshots/services.png" alt="Connected services and accounts" width="100%">

**On a phone.** The overview and a link, with the navigation at the bottom.

<p align="center">
<img src="docs/screenshots/phone-overview.png" alt="Crossfade on a phone: the overview" width="32%">
&nbsp;&nbsp;
<img src="docs/screenshots/phone-link.png" alt="Crossfade on a phone: a link" width="32%">
</p>

<sub>All names, playlists and songs in these screenshots are invented.</sub>

## Get started

```yaml
services:
  crossfade:
    image: ghcr.io/geeforceone/crossfade:latest
    ports:
      - "8340:8080"
    volumes:
      - crossfade-data:/data
    restart: unless-stopped

volumes:
  crossfade-data:
```

1. `docker compose up -d`, open http://localhost:8340 and create the admin user.
2. Register each service once under **Admin settings**. It shows every step and the redirect address to paste (see below).
3. Connect your accounts under **Services**, pick a playlist on each side under **New link**, check the preview, and press **Start syncing**.

Everything (database, keys, backups) lives in the `/data` volume. Keep `restart: unless-stopped`: a restore from the Backups page restarts the app.

## Set up the services

Each service needs an app registration of your own. **Admin settings** walks you through it and shows the redirect URI to register. That URI comes from the app address under **Admin settings → Mail server** (for example `https://music.example.net`).

<details>
<summary><b>Spotify</b></summary>

Create an app at developer.spotify.com, add the redirect URI, and add each user's Spotify account under *User Management*. In development mode Spotify allows at most 5 users, and the app owner needs Premium. Spotify accepts only `https://` addresses or `http://127.0.0.1:PORT`.

</details>

<details>
<summary><b>YouTube Music</b></summary>

Create a Google Cloud project and enable the *YouTube Data API v3*. In *Google Auth Platform*, fill in *Branding*, choose *External* under *Audience* and add your Google accounts as test users, then create a client of type *Web application* under *Clients* with the redirect URI.

While the app is in *Testing*, Google ends every sign-in after 7 days. To avoid that, publish it: enter a home page and privacy policy link under *Branding* (this repo's [GitHub Pages site](https://geeforceone.github.io/crossfade/) and its [privacy policy](https://geeforceone.github.io/crossfade/privacy.html) work, with `geeforceone.github.io` as an authorized domain, plus your server's own domain), then click *Publish app* under *Audience*. No verification is needed for personal use; Google warns that the app isn't verified when someone connects.

The project's daily quota (10,000 units) is shared by all users: adding or removing a song costs 50 units, so about 180 changes a day. Crossfade keeps a reserve and checks YouTube links less often when needed.

</details>

<details>
<summary><b>Several accounts</b></summary>

Each user can connect more than one account per service, such as YouTube brand accounts (Google asks which channel to use when you sign in). A link can join playlists of any two accounts.

</details>

If the redirect address can't be opened from the device you sign in on, the Services page lets you paste the address the service sent you to.

## Privacy

Crossfade is built to be self-hosted for a household or a small group of people who trust each other, not offered as a public service.

- Sign-ins to the music services, their client secrets and the SMTP password are stored **encrypted** (ASP.NET Data Protection). Playlists, songs and history are stored in readable form in the SQLite database in the `/data` volume.
- Crossfade only reads and changes the playlists you link, and talks to nobody but the music services and your mail server.
- Administrators can download backups, which contain every user's data.
- Run it on a machine you control, behind HTTPS if it's reachable from the internet.

Example values in this README (`music.example.net`) are invented. Never commit your own client IDs or secrets; they belong in the app, not in files.

## Develop

```
dotnet build Crossfade.slnx
dotnet run --project src/Crossfade.Web     # http://127.0.0.1:5340, data in ./data
dotnet test tests/Crossfade.Tests
docker compose up --build                  # http://localhost:8340
```

.NET 11, Blazor Server, SQLite. `src/Crossfade.Core` holds all logic (no UI); `src/Crossfade.Web` is the web UI and host. A new service is one provider class behind the same interface.

**Demo mode**, for screenshots or trying it without accounts: run with `Demo__Enabled=true` and a separate data folder (`Storage__DataDirectory=../../demo-data`). Spotify and YouTube Music are then replaced by invented playlists, and signing in returns straight away. It works only in Development.

## License

MIT
