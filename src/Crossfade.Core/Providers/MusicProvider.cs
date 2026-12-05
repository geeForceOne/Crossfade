namespace Crossfade.Core.Providers;

// The app registration a user signs in through (entered by an admin in Admin settings).
public sealed record OAuthApp(string ClientId, string ClientSecret);

public sealed record OAuthTokens(string AccessToken, string? RefreshToken, DateTime ExpiresAt);

public sealed record ProviderAccount(string ExternalId, string Name);

public sealed record RemotePlaylist(string Id, string Name, int? TrackCount, string? Url, bool Editable);

// A song as a provider lists it. TrackId is the provider's id for the recording (Spotify track id,
// YouTube video id); ItemId is the playlist entry's own id where the provider has one.
public sealed record RemoteTrack(
    string TrackId, string? ItemId, string Title, string Artist, string? Album = null, int? DurationMs = null, string? Isrc = null);

// What to look for on another provider.
public sealed record TrackQuery(string Title, string Artist, string? Album = null, int? DurationMs = null, string? Isrc = null);

// What the setup guide in Admin settings shows for a provider.
public sealed record ProviderSetup(string ConsoleName, string ConsoleUrl, IReadOnlyList<string> Steps, bool RedirectNeedsHttpsOrLoopback);

public sealed record ProviderCapabilities(
    // Tracks carry an ISRC, so matches by ISRC are exact.
    bool HasIsrc,

    // Units per day shared by every user of the instance (null: no daily quota), the day starting
    // at midnight in QuotaTimeZone.
    int? DailyQuota = null,
    string QuotaTimeZone = "UTC",

    // The change token can miss changes (e.g. a count, which stays the same after one removal and
    // one addition), so the playlist is also read in full every FullReadMinutes.
    bool WeakChangeToken = false,
    int FullReadMinutes = 60,

    // Quota cost of each call (units).
    int CheckCost = 0,
    int ReadPageCost = 0,
    int ReadPageSize = 50,
    int AddCost = 0,
    int RemoveCost = 0,
    int CreatePlaylistCost = 0);

// A provider's access to one signed-in account: sends requests with its token (refreshing it
// when needed) and books the quota they use.
public interface IProviderSession
{
    string ProviderKey { get; }

    Task<HttpResponseMessage> SendAsync(Func<HttpRequestMessage> request, int quotaUnits, CancellationToken ct);
}

// A music service. Everything the sync engine does goes through this interface, so a new service
// is one new implementation registered in ProviderRegistry.
public interface IMusicProvider
{
    // Stable id stored in the database, e.g. "spotify".
    string Key { get; }
    string Name { get; }

    // CSS color of the service's brand, used for its badge.
    string Color { get; }
    ProviderCapabilities Capabilities { get; }
    ProviderSetup Setup { get; }

    string AuthorizeUrl(OAuthApp app, string redirectUri, string state);
    Task<OAuthTokens> ExchangeCodeAsync(OAuthApp app, string code, string redirectUri, CancellationToken ct);

    // Throws ProviderAuthException when the provider refuses the refresh token.
    Task<OAuthTokens> RefreshAsync(OAuthApp app, string refreshToken, CancellationToken ct);
    Task<ProviderAccount> GetAccountAsync(IProviderSession session, CancellationToken ct);

    Task<IReadOnlyList<RemotePlaylist>> GetPlaylistsAsync(IProviderSession session, CancellationToken ct);
    Task<RemotePlaylist> CreatePlaylistAsync(IProviderSession session, string name, CancellationToken ct);

    // A cheap value that changes when the playlist changes.
    Task<string?> GetChangeTokenAsync(IProviderSession session, string playlistId, CancellationToken ct);

    // The change tokens of all the account's playlists by playlist id, read with one request per
    // ReadPageSize playlists, so one account check serves all its links. Null where the provider
    // can't; a playlist missing from the answer is checked on its own.
    Task<IReadOnlyDictionary<string, string?>?> GetChangeTokensAsync(IProviderSession session, CancellationToken ct) =>
        Task.FromResult<IReadOnlyDictionary<string, string?>?>(null);
    Task<IReadOnlyList<RemoteTrack>> GetTracksAsync(IProviderSession session, string playlistId, CancellationToken ct);

    // Adds the tracks in this order; returns the new entries (with their ItemId where there is one).
    Task<IReadOnlyList<RemoteTrack>> AddTracksAsync(IProviderSession session, string playlistId, IReadOnlyList<string> trackIds, CancellationToken ct);
    Task RemoveTracksAsync(IProviderSession session, string playlistId, IReadOnlyList<RemoteTrack> entries, CancellationToken ct);

    // Candidates for a song from another provider, best first as the provider ranks them.
    Task<IReadOnlyList<RemoteTrack>> SearchAsync(IProviderSession session, TrackQuery query, CancellationToken ct);

    // A track from a link or id the user pasted, or null when it isn't one of this provider's.
    Task<RemoteTrack?> GetTrackAsync(IProviderSession session, string linkOrId, CancellationToken ct);
    string TrackUrl(string trackId);
}

// The provider no longer accepts the account's sign-in; the user has to connect again.
public sealed class ProviderAuthException(string message) : Exception(message);

// The provider asked to slow down (HTTP 429); nothing more is sent to it until Until has passed.
// QuotaUsedUp: the app's quota is used up (Spotify's "QUOTA_EXCEEDED"), a wait of hours.
public sealed class ProviderRateLimitException(string service, TimeSpan retryAfter, bool quotaUsedUp = false)
    : Exception(quotaUsedUp
        ? $"{service}'s quota for this app is used up. Try again in {Logging.LogText.Duration(retryAfter)}."
        : $"{service} asked to slow down; nothing is sent to it for {Logging.LogText.Duration(retryAfter)}.")
{
    public string Service { get; } = service;
    public TimeSpan RetryAfter { get; } = retryAfter;
    public bool QuotaUsedUp { get; } = quotaUsedUp;
    public DateTime Until { get; } = DateTime.UtcNow + retryAfter;
}

// Not enough of the provider's daily quota is left; it resets at the start of the provider's day.
public sealed class ProviderQuotaException(string providerName) : Exception($"The daily {providerName} API quota is used up.");

// Any other refusal by the provider, with its message.
public sealed class ProviderException(string message) : Exception(message);
