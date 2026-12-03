# Release notes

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
