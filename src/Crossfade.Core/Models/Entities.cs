using Microsoft.AspNetCore.Identity;

namespace Crossfade.Core.Models;

public sealed class AppUser : IdentityUser
{
    public const int MaxDisplayNameLength = 80;

    // Optional; without one the UI uses the first part of the email address.
    public string? DisplayName { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? LastActiveAt { get; set; }

    // The last version whose "what's new" banner this person closed (see WhatsNewService).
    public string? SeenVersion { get; set; }

    // Admin notifications; only used while the person is an admin.
    public bool NotifyInviteAccepted { get; set; } = true;
    public bool NotifyAccountRequests { get; set; } = true;

    public string ShownName => ShownNameFor(DisplayName, Email, UserName);

    public static string ShownNameFor(string? displayName, string? email, string? userName) =>
        !string.IsNullOrWhiteSpace(displayName) ? displayName.Trim()
        : !string.IsNullOrWhiteSpace(email) ? email.Split('@')[0]
        : userName ?? "?";
}

// One row per user; created on first use with values from the browser.
public sealed class UserSettings
{
    public string UserId { get; set; } = "";
    public Theme Theme { get; set; } = Theme.Dark;

    // UI and email language. Only "en" exists for now; kept so more languages can be added.
    public string Language { get; set; } = "en";

    // Number and date formats, e.g. "de-CH". Independent of the language.
    public string RegionFormat { get; set; } = "de-CH";

    // IANA id; times in the app and in emails are shown in it.
    public string TimeZone { get; set; } = "Europe/Zurich";

    // Email when a connection or a link needs attention (the in-app notice shows either way).
    public bool EmailAlerts { get; set; } = true;

    // SHA-256 (hex) of the user's homepage widget token; the token itself is shown once.
    public string? HomepageTokenHash { get; set; }
    public DateTime? HomepageTokenCreatedAt { get; set; }
}

// The app registration at a provider (Spotify app, Google Cloud OAuth client), entered once by an
// admin and shared by every user. The secret is encrypted with Data Protection.
public sealed class ProviderApp
{
    public string ProviderKey { get; set; } = "";
    public string? ClientId { get; set; }
    public string? ClientSecretProtected { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

// A user's signed-in account at a provider. Tokens are encrypted with Data Protection.
public sealed class ProviderConnection
{
    public int Id { get; set; }
    public string UserId { get; set; } = "";
    public string ProviderKey { get; set; } = "";

    // The provider's id and name for the account (e.g. a Spotify user id, a YouTube channel).
    public string? ExternalId { get; set; }
    public string? AccountName { get; set; }

    public string? AccessTokenProtected { get; set; }
    public string? RefreshTokenProtected { get; set; }
    public DateTime? AccessTokenExpiresAt { get; set; }

    // NeedsReconnect when the provider refused the refresh token (revoked, expired).
    public ConnectionStatus Status { get; set; } = ConnectionStatus.Ok;
    public string? LastError { get; set; }

    // The problem email for the current NeedsReconnect was sent.
    public bool AlertSent { get; set; }
    public DateTime ConnectedAt { get; set; } = DateTime.UtcNow;
}

// Two (or later more) playlists kept in step. A song added on any side is added to every other
// side; a song removed on any side is removed from every other side.
public sealed class PlaylistLink
{
    public const int MaxNameLength = 120;

    public int Id { get; set; }
    public string UserId { get; set; } = "";
    public string Name { get; set; } = "";
    public LinkState State { get; set; } = LinkState.Preview;
    public bool Paused { get; set; }
    public int SortOrder { get; set; }

    public DateTime? LastCheckedAt { get; set; }
    public DateTime? LastSyncedAt { get; set; }
    public DateTime? NextCheckAt { get; set; }

    // Set by "Sync now" or after a change; the next tick syncs even when nothing seems changed.
    public bool ForceSync { get; set; }

    // Checks in a row that found nothing to do; the check interval grows with them (1, 2, 5, 10,
    // 15 minutes). A change, "Sync now" or opening the link or the overview starts over.
    public int QuietChecks { get; set; }

    // Consecutive failed syncs and the last problem; the alert email goes out once per streak.
    public int FailureCount { get; set; }
    public string? LastError { get; set; }
    public bool AlertSent { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public List<LinkSide> Sides { get; set; } = [];
    public List<Song> Songs { get; set; } = [];
}

// One playlist of a link.
public sealed class LinkSide
{
    public int Id { get; set; }
    public int LinkId { get; set; }
    public PlaylistLink? Link { get; set; }
    public int Position { get; set; }
    public int ConnectionId { get; set; }
    public ProviderConnection? Connection { get; set; }
    public string ProviderKey { get; set; } = "";
    public string PlaylistId { get; set; } = "";
    public string PlaylistName { get; set; } = "";
    public string? PlaylistUrl { get; set; }

    // The provider's cheap "has it changed?" value (Spotify's snapshot_id, YouTube's item count),
    // as of the last full read.
    public string? ChangeToken { get; set; }
    public DateTime? LastReadAt { get; set; }
}

// A song of a link, the same recording on every side.
public sealed class Song
{
    public const int MaxTextLength = 300;

    public int Id { get; set; }
    public int LinkId { get; set; }
    public PlaylistLink? Link { get; set; }
    public string Title { get; set; } = "";
    public string Artist { get; set; } = "";
    public string? Album { get; set; }
    public int? DurationMs { get; set; }
    public string? Isrc { get; set; }

    // The side it was first seen on.
    public int OriginSideId { get; set; }
    public SongState State { get; set; } = SongState.Active;
    public DateTime? RemovedAt { get; set; }
    public int? RemovedOnSideId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public List<SongItem> Items { get; set; } = [];
}

// A song on one side: the provider's track (Spotify track id, YouTube video id) and, while it is
// in the playlist, the playlist entry.
public sealed class SongItem
{
    public int Id { get; set; }
    public int SongId { get; set; }
    public Song? Song { get; set; }
    public int SideId { get; set; }

    // Null when no match was found on that side.
    public string? TrackId { get; set; }

    // The playlist entry's own id where the provider has one (YouTube needs it to remove).
    public string? ItemId { get; set; }
    public string? Title { get; set; }
    public string? Artist { get; set; }
    public bool Present { get; set; }
    public MatchKind Match { get; set; }

    // 0–100; below TrackMatcher.Confident it was a best guess.
    public int Confidence { get; set; }

    // NotFound: the next search waits until then.
    public DateTime? RetryAfter { get; set; }

    // The user chose the song's version from the other side: the next sync swaps this entry for
    // a match of that version (adds the match, then removes this one).
    public bool Replace { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

// The history of a link, newest first in the UI.
public sealed class SyncEvent
{
    public const int MaxDetailLength = 500;

    public long Id { get; set; }
    public int LinkId { get; set; }
    public DateTime At { get; set; } = DateTime.UtcNow;
    public SyncEventKind Kind { get; set; }
    public int? SideId { get; set; }
    public int? SongId { get; set; }
    public string? SongTitle { get; set; }
    public string? SongArtist { get; set; }
    public int? Confidence { get; set; }
    public int Count { get; set; }
    public string? Detail { get; set; }
}

// Units of a provider's daily API quota used, per day in the provider's quota time zone.
public sealed class QuotaUsage
{
    public int Id { get; set; }
    public string ProviderKey { get; set; } = "";
    public DateOnly Day { get; set; }
    public int Units { get; set; }
}

// A message for the overview until the user closes it or the problem is fixed.
public sealed class Notice
{
    public int Id { get; set; }
    public string UserId { get; set; } = "";
    public NoticeKind Kind { get; set; }
    public int? ConnectionId { get; set; }
    public int? LinkId { get; set; }
    public string? Detail { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class EmailSettings
{
    public int Id { get; set; }
    public string? Host { get; set; }
    public int Port { get; set; } = 587;
    public EmailSecurity Security { get; set; } = EmailSecurity.StartTls;
    public string? UserName { get; set; }
    public string? PasswordProtected { get; set; }
    public string? From { get; set; }
    public string? FromName { get; set; }

    // The app's public address for links in emails, e.g. https://crossfade.example.com.
    public string? PublicUrl { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

// Instance-wide settings; a single row with Id 1.
public sealed class SiteSettings
{
    public int Id { get; set; } = 1;
    public bool AllowAccountRequests { get; set; }

    // How often links are checked for changes, in minutes.
    public int SyncMinutes { get; set; } = 1;

    public bool AutoBackups { get; set; } = true;
    public TimeOnly BackupTime { get; set; } = new(3, 0);
    public int BackupKeep { get; set; } = 14;

    // The time zone BackupTime is in: the one of the admin who last saved the backup settings.
    public string BackupTimeZone { get; set; } = "Europe/Zurich";
    public DateTime? LastAutoBackupAt { get; set; }
    public string? LastAutoBackupError { get; set; }
}

public sealed class AccountRequest
{
    public const int MaxEmailLength = 256;
    public const int MaxMessageLength = 1000;

    public int Id { get; set; }
    public string Email { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Message { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
