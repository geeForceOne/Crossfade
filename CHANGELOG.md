# Release notes

## 1.1.1 - 2026-12-05

### Fixed
- Crossfade sends far fewer requests to Spotify, so it stays within Spotify's quota for apps in Development Mode. Links where nothing changes are checked less often, up to every 15 minutes, and every minute again as soon as something changes or you open the overview or the link. One check per account covers all its links.
- When Spotify's quota for the app is used up, Crossfade waits as long as Spotify asks (often hours) and says so: "Spotify's quota for this app is used up. Try again in 4 hours."
- Admin → Logs: lines name the page they came from after moving to another page, and waits are written as durations instead of UTC times.

## 1.1.0 - 2026-12-05

### New
- Admin → Logs: what Crossfade did, newest first. Every request to a music service with its answer, every sync, and every problem. Search, filter and download; one file per day, kept for 14 days.

### Fixed
- When a service asks Crossfade to slow down, nothing more is sent to it until the wait it asked for is over, from any link or page. The message names the service and says how long to wait.

## 1.0.1 - 2026-12-03

### Fixed
- New link: either service can be on either side again. Picking the other side's account swaps the two sides, and the ⇄ button between them does the same.
- Admin settings: the client ID and client secret fields use the full width and show the text as typed, not in capitals.

## 1.0.0 - 2026-12-03

### New
- Link a Spotify playlist with a YouTube Music playlist and Crossfade keeps them in step both ways: a song added on one side is added on the other, a song removed on one side is removed on the other.
- Checks for changes every minute (adjustable in Admin settings). YouTube links are checked less often when needed to stay within YouTube's daily quota.
- The first sync shows what it will copy to each side before anything changes. Songs that may be the same on both sides (written differently, or two versions of one song) are listed in pairs: keep both, or pick the version both sides should have.
- Songs are matched by ISRC where possible, otherwise by title, artists and length. A best guess is marked in the history and can be replaced with one click or a pasted link, and any song can be given one side's version on both sides.
- Connect several accounts per service, such as YouTube brand accounts, and link playlists of any two of them.
- A history per link, where removed songs can be put back.
- A link pauses on its own when many songs disappear from a playlist at once, instead of removing them from the other side.
- An email and a notice when a service needs to be connected again or a link keeps failing.
- Users and invites, account requests, backups and restore, dark and light themes, region formats, installable as an app, and a gethomepage.dev widget.
