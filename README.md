# Crossfade

Keep a Spotify playlist and a YouTube Music playlist in step, both ways. Add a song on one side and it shows up on the other within a minute or two; remove it and it disappears there too.

- **Two-way sync** of linked playlists, checked every minute (adjustable).
- **A preview before the first sync:** both playlists end up with every song, and nothing is removed until you start.
- **Matching** by ISRC where possible, otherwise by title, artists and length using YouTube Music's own search. Low-confidence best guesses are flagged in the songs list and history and can be replaced with one click or a pasted link.
- **Safe:** a link pauses on its own when many songs disappear from a playlist at once, instead of deleting them from the other side. Removed songs can be restored.
- **Multi-user** with invites, an email and an in-app notice when a service needs to be connected again or a link keeps failing, backups and restore, dark and light themes, region formats, installable as an app, and a [gethomepage.dev](https://gethomepage.dev) widget.

Built so more services can be added later: each one is a provider behind the same interface.

## Privacy and intended use

Crossfade is designed to be self-hosted for a household or a small group of people who trust each other. It is not built to be offered as a public service.

- Sign-in tokens of the music services, their client secrets and the SMTP password are stored encrypted with ASP.NET Data Protection. Playlists, songs and history are stored in readable form in the SQLite database in the `/data` volume.
- Administrators can download backups, which contain every user's data.
- Run it on a machine you control and put it behind HTTPS if it is reachable from the internet.

## Run it with Docker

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

Open http://localhost:8340 and create the admin user. Everything (database, keys, backups) lives in the `/data` volume. Keep `restart: unless-stopped`: a restore from the Backups page restarts the app.

## Set up the services

Each service needs an app registration of your own; **Admin settings** shows the exact steps and the redirect URI to register. The redirect URI comes from the app address set under **Admin settings → Mail server** (for example `https://music.example.net`).

- **Spotify:** create an app at developer.spotify.com, add the redirect URI and each user's Spotify account under *User Management* (at most 5 users in development mode; the app owner needs Premium). Spotify accepts only `https://` addresses or `http://127.0.0.1:PORT`.
- **YouTube Music:** create a Google Cloud project and enable the *YouTube Data API v3*. In *Google Auth Platform*, fill in *Branding*, choose *External* under *Audience* and add your Google accounts as test users, then create a client of type *Web application* under *Clients* with the redirect URI. While the app is in *Testing*, Google ends every sign-in after 7 days and Crossfade asks you to connect again. To avoid that, publish it: enter a home page and privacy policy link under *Branding* (this repo's [GitHub Pages site](https://geeforceone.github.io/crossfade/) and its [privacy policy](https://geeforceone.github.io/crossfade/privacy.html) work, with `geeforceone.github.io` as the authorized domain), then click *Publish app* under *Audience*. No verification is needed for personal use; Google warns that the app isn't verified when someone connects. The project's daily quota (10,000 units) is shared by all users: adding or removing a song costs 50 units, so about 180 changes a day. Crossfade keeps a reserve and checks YouTube links less often when needed.
- **Several accounts:** each user can connect more than one account per service, such as YouTube brand accounts (Google asks which channel to use when you sign in). A link can join playlists of any two accounts.

If the redirect address can't be opened from the device you sign in on, the Services page lets you paste the address the service sent you to.

Example values in this README (`music.example.net`) are invented. Never commit your own client IDs or secrets; they belong in the app, not in files.

## Develop

```
dotnet build Crossfade.slnx
dotnet run --project src/Crossfade.Web     # http://127.0.0.1:5340, data in ./data
dotnet test tests/Crossfade.Tests
docker compose up --build                  # http://localhost:8340
```

.NET 11, Blazor Server, SQLite. `src/Crossfade.Core` holds all logic (no UI); `src/Crossfade.Web` is the web UI and host.

## License

MIT
