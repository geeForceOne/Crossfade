# Crossfade

A multi-user, Docker-hosted Blazor Server app (.NET 11, SQLite/EF Core) that keeps two linked playlists on different music services (Spotify, YouTube Music) in step, both ways, about every minute. User handling, settings, backups, release notes and the design system come from the sibling projects LaLira (D:\Programming\LaLira) and Recall (D:\Programming\LearningPortal); follow their patterns.

## Commands

```
dotnet build Crossfade.slnx
dotnet run --project src/Crossfade.Web       # http://127.0.0.1:5340, data in ./data
dotnet test tests/Crossfade.Tests
docker compose up --build                    # host port 8340
dotnet ef migrations add <Name> --project src/Crossfade.Core --startup-project src/Crossfade.Web --output-dir Data/Migrations
```

- Use `127.0.0.1`, not `localhost`: Spotify refuses `localhost` redirect URIs.
- Demo mode for screenshots and UI checks (Development only): `Demo__Enabled=true Storage__DataDirectory=../../demo-data`. Invented playlists in `demo-playlists.json`; never real names or data. Settings are cached: restart after changing them in the database.

## Git and releases

- Commit as `geeForceOne <1780268+geeForceOne@users.noreply.github.com>`.
- Never commit databases, keys, backups, `.env`, client IDs/secrets or tokens.
- Release: notes in `CHANGELOG.md`, merged via a `release/X.Y.Z` PR, then push tag `vX.Y.Z`; the workflow publishes `ghcr.io/geeforceone/crossfade` and the GitHub release.

## Product rules (easy to break by accident)

- Two-way sync: additions and removals both sync; a removal is recorded and can be restored. The first sync only merges (nothing is removed) and starts from a Preview the user confirms.
- A best guess (match score <60) is still added, because that's the user's choice; it's flagged and replaceable.
- Safety: ≥10 songs and more than half of a playlist gone at once pauses the link instead of removing them.
- English only, but every text goes through `T["..."]` (keyed by its English wording) and every date and number through `Format` with the user's region format and time zone, never the server culture.

## External services (verify current docs before coding against them)

- **Spotify (Feb 2026 API):** playlist contents under `/playlists/{id}/items` (track in `item`), search limit ≤10. Development Mode: at most 5 users, owner needs Premium, and the request quota counts the whole developer account (every client ID, the dev copy too). A used-up quota answers 429 `QUOTA_EXCEEDED` with a Retry-After of hours.
- **YouTube Data API:** 10,000 units/day per Google Cloud project, shared by all users, reset at midnight Pacific; list page 1, insert/delete 50. Matching uses YouTube Music's internal search (`music.youtube.com/youtubei/v1/search`, client `WEB_REMIX`, no quota); if it breaks, check its JSON shape first (`YouTubeMusicProvider.ParseSearch`, has a test).
- **Google OAuth** must stay published (Testing signs users out after 7 days). The privacy policy in `docs/` must match the scopes the providers request.

## Conventions

- **Migrations are never regenerated or edited once they exist**; a schema change is a new migration.
- Every query is scoped by user ID.
- Core throws `InputException`/`NotFoundException` with English messages; the UI translates them.
- Shared `ConfirmDialog`, `PromptDialog` and `Toast` in `Components/Shared/`; pages inherit `AppPage` (`RunAsync`, `ErrorText`, `PageToken`).
- Navigating to `/connect/...` needs `forceLoad: true` (a server endpoint, not a page).
