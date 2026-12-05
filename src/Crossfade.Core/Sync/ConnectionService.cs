using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using Crossfade.Core.Data;
using Crossfade.Core.Logging;
using Crossfade.Core.Models;
using Crossfade.Core.Providers;
using Crossfade.Core.Security;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Crossfade.Core.Sync;

public sealed record ProviderAppView(string ProviderKey, string? ClientId, SecretStatus Secret)
{
    public bool Ready => !string.IsNullOrWhiteSpace(ClientId) && Secret == SecretStatus.Set;
}

public sealed record ConnectionView(
    int Id, string ProviderKey, string? AccountName, ConnectionStatus Status, string? LastError, DateTime ConnectedAt, int LinkCount);

// The provider app registrations (admin) and each user's signed-in accounts, with their tokens
// encrypted at rest. Hands out sessions that refresh tokens and book quota.
public sealed class ConnectionService(
    IDbContextFactory<AppDbContext> dbFactory, IDataProtectionProvider protection, ProviderRegistry providers, QuotaService quota,
    AlertService alerts, HttpClient http, ILogger<ConnectionService> logger)
{
    private readonly SecretProtector _secrets = new(protection, "Crossfade.ProviderSecrets");
    private readonly SecretProtector _tokens = new(protection, "Crossfade.ProviderTokens");
    private readonly ITimeLimitedDataProtector _state = protection.CreateProtector("Crossfade.OAuthState").ToTimeLimitedDataProtector();
    private readonly ConcurrentDictionary<int, SemaphoreSlim> _refreshLocks = new();

    // Per provider: after a 429, nothing is sent to it until then. A service's limit counts the whole
    // app (its client ID), so one link's or page's refusal holds back all of them.
    private readonly ConcurrentDictionary<string, Wait> _waitUntil = new();

    private sealed record Wait(DateTime Until, bool QuotaUsedUp);

    // Until when nothing is sent to the provider after a 429, or null.
    public DateTime? WaitingUntil(string providerKey) =>
        _waitUntil.TryGetValue(providerKey, out var wait) && wait.Until > DateTime.UtcNow ? wait.Until : null;

    // --- App registrations (Admin settings) ---

    public async Task<IReadOnlyList<ProviderAppView>> GetAppsAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var rows = await db.ProviderApps.AsNoTracking().ToListAsync(ct);
        return providers.All.Select(p => rows.FirstOrDefault(r => r.ProviderKey == p.Key) is { } r
                ? new ProviderAppView(p.Key, r.ClientId, _secrets.Read(r.ClientSecretProtected).Status)
                : new ProviderAppView(p.Key, null, SecretStatus.NotSet))
            .ToList();
    }

    // An empty secret keeps the stored one.
    public async Task SaveAppAsync(string providerKey, string? clientId, string? clientSecret, CancellationToken ct = default)
    {
        providers.Get(providerKey);
        clientId = clientId?.Trim();
        if (string.IsNullOrEmpty(clientId))
            throw new InputException("Enter the Client ID.");
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var row = await db.ProviderApps.FirstOrDefaultAsync(a => a.ProviderKey == providerKey, ct);
        if (row is null)
        {
            row = new ProviderApp { ProviderKey = providerKey };
            db.ProviderApps.Add(row);
        }
        row.ClientId = clientId;
        if (!string.IsNullOrWhiteSpace(clientSecret))
            row.ClientSecretProtected = _secrets.Protect(clientSecret.Trim());
        else if (row.ClientSecretProtected is null)
            throw new InputException("Enter the Client secret.");
        row.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
    }

    private async Task<OAuthApp> LoadAppAsync(string providerKey, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var row = await db.ProviderApps.AsNoTracking().FirstOrDefaultAsync(a => a.ProviderKey == providerKey, ct);
        var secret = _secrets.Read(row?.ClientSecretProtected);
        if (row?.ClientId is null || secret.Status != SecretStatus.Set)
            throw new InputException("{0} isn't set up yet. An admin enters its Client ID and secret in Admin settings.", providers.NameOf(providerKey));
        return new OAuthApp(row.ClientId, secret.Value!);
    }

    // --- Connecting ---

    // The provider's sign-in page; the state ties the answer to this user and expires after 15 minutes.
    // Starts signing in to a provider: a new account, or again for an existing connection
    // (connectionId), which then has to be the same account.
    public async Task<string> StartConnectAsync(string userId, string providerKey, int? connectionId, string redirectUri, CancellationToken ct = default)
    {
        var provider = providers.Get(providerKey);
        var app = await LoadAppAsync(providerKey, ct);
        if (connectionId is { } id)
        {
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            if (!await db.Connections.AnyAsync(c => c.Id == id && c.UserId == userId && c.ProviderKey == providerKey, ct))
                throw new NotFoundException();
        }
        var nonce = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8));
        var state = _state.Protect($"{userId}|{providerKey}|{nonce}|{connectionId}", TimeSpan.FromMinutes(15));
        return provider.AuthorizeUrl(app, redirectUri, state);
    }

    // The provider sent the user back with a code: exchange it, find out which account it is and
    // store the tokens. An account that is already connected is updated, not added twice.
    // Returns the provider's key.
    public async Task<string> CompleteConnectAsync(string userId, string? code, string? state, string? error, string redirectUri, CancellationToken ct = default)
    {
        if (!string.IsNullOrEmpty(error))
            throw new InputException(error == "access_denied" ? "The sign-in was canceled." : "The service refused the sign-in: {0}", error);
        string payload;
        try
        {
            payload = _state.Unprotect(state ?? "");
        }
        catch (CryptographicException)
        {
            throw new InputException("This sign-in link has expired. Start connecting again.");
        }
        var parts = payload.Split('|');
        if (parts.Length != 4 || parts[0] != userId)
            throw new InputException("This sign-in belongs to another user. Start connecting again.");
        if (string.IsNullOrEmpty(code))
            throw new InputException("The service didn't send a sign-in code. Start connecting again.");
        int? connectionId = int.TryParse(parts[3], out var cid) ? cid : null;

        var provider = providers.Get(parts[1]);
        var app = await LoadAppAsync(provider.Key, ct);
        OAuthTokens tokens;
        try
        {
            tokens = await provider.ExchangeCodeAsync(app, code, redirectUri, ct);
        }
        catch (Exception ex) when (ex is ProviderException or ProviderAuthException)
        {
            throw new InputException("The service refused the sign-in: {0}", ex.Message);
        }
        if (tokens.RefreshToken is null)
            throw new InputException("The service didn't allow staying signed in. Remove Crossfade from the account's connected apps, then connect again.");

        var account = await provider.GetAccountAsync(new TokenSession(provider, tokens.AccessToken, http), ct);

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var same = await db.Connections.FirstOrDefaultAsync(x => x.UserId == userId && x.ProviderKey == provider.Key && x.ExternalId == account.ExternalId, ct);
        ProviderConnection? c;
        if (connectionId is { } id)
        {
            c = await db.Connections.FirstOrDefaultAsync(x => x.Id == id && x.UserId == userId, ct) ?? throw new NotFoundException();
            if (c.ExternalId is not null && c.ExternalId != account.ExternalId)
                throw new InputException("You signed in as {0}, but this is {1}. Sign in with {1}, or use “Connect another account”.",
                    account.Name, c.AccountName ?? provider.Name);
        }
        else
            c = same;
        if (c is null)
        {
            c = new ProviderConnection { UserId = userId, ProviderKey = provider.Key };
            db.Connections.Add(c);
        }
        c.ExternalId = account.ExternalId;
        c.AccountName = account.Name;
        c.AccessTokenProtected = _tokens.Protect(tokens.AccessToken);
        c.RefreshTokenProtected = _tokens.Protect(tokens.RefreshToken);
        c.AccessTokenExpiresAt = tokens.ExpiresAt;
        c.Status = ConnectionStatus.Ok;
        c.LastError = null;
        c.AlertSent = false;
        c.ConnectedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        await alerts.ConnectionFixedAsync(c.Id, ct);
        return provider.Key;
    }

    public async Task<IReadOnlyList<ConnectionView>> ListAsync(string userId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Connections.AsNoTracking().Where(c => c.UserId == userId)
            .Select(c => new ConnectionView(c.Id, c.ProviderKey, c.AccountName, c.Status, c.LastError, c.ConnectedAt,
                db.LinkSides.Count(s => s.ConnectionId == c.Id)))
            .ToListAsync(ct);
    }

    public async Task DisconnectAsync(string userId, int connectionId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var c = await db.Connections.FirstOrDefaultAsync(x => x.Id == connectionId && x.UserId == userId, ct) ?? throw new NotFoundException();
        if (await db.LinkSides.AnyAsync(s => s.ConnectionId == c.Id, ct))
            throw new InputException("Links still use this account. Delete them first.");
        db.Notices.RemoveRange(db.Notices.Where(n => n.ConnectionId == c.Id));
        db.Connections.Remove(c);
        await db.SaveChangesAsync(ct);
    }

    // --- Sessions ---

    public async Task<IProviderSession> SessionAsync(string userId, int connectionId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var c = await db.Connections.AsNoTracking().FirstOrDefaultAsync(x => x.Id == connectionId && x.UserId == userId, ct) ?? throw new NotFoundException();
        if (c.Status == ConnectionStatus.NeedsReconnect)
            throw new ProviderAuthException($"Connect {providers.NameOf(c.ProviderKey)} again.");
        return new ConnectionSession(this, providers.Get(c.ProviderKey), c.Id);
    }

    private async Task<string> AccessTokenAsync(IMusicProvider provider, int connectionId, bool force, CancellationToken ct)
    {
        var gate = _refreshLocks.GetOrAdd(connectionId, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            var c = await db.Connections.FirstOrDefaultAsync(x => x.Id == connectionId, ct) ?? throw new NotFoundException();
            if (c.Status == ConnectionStatus.NeedsReconnect)
                throw new ProviderAuthException($"Connect {provider.Name} again.");
            var access = _tokens.Read(c.AccessTokenProtected);
            if (!force && access.Status == SecretStatus.Set && c.AccessTokenExpiresAt > DateTime.UtcNow.AddMinutes(2))
                return access.Value!;

            var refresh = _tokens.Read(c.RefreshTokenProtected);
            if (refresh.Status != SecretStatus.Set)
                return await NeedsReconnectAsync(db, c, "The stored sign-in can no longer be read.", ct);
            OAuthTokens tokens;
            try
            {
                tokens = await provider.RefreshAsync(await LoadAppAsync(provider.Key, ct), refresh.Value!, ct);
            }
            catch (ProviderAuthException ex)
            {
                return await NeedsReconnectAsync(db, c, ex.Message, ct);
            }
            c.AccessTokenProtected = _tokens.Protect(tokens.AccessToken);
            if (tokens.RefreshToken is not null && tokens.RefreshToken != refresh.Value)
                c.RefreshTokenProtected = _tokens.Protect(tokens.RefreshToken);
            c.AccessTokenExpiresAt = tokens.ExpiresAt;
            await db.SaveChangesAsync(ct);
            return tokens.AccessToken;
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<string> NeedsReconnectAsync(AppDbContext db, ProviderConnection c, string reason, CancellationToken ct)
    {
        logger.LogWarning("{Provider} sign-in of connection {Id} was refused: {Reason}", c.ProviderKey, c.Id, reason);
        c.Status = ConnectionStatus.NeedsReconnect;
        c.LastError = reason.Length > SyncEvent.MaxDetailLength ? reason[..SyncEvent.MaxDetailLength] : reason;
        await db.SaveChangesAsync(ct);
        await alerts.ConnectionBrokenAsync(c.Id, ct);
        throw new ProviderAuthException($"Connect {providers.NameOf(c.ProviderKey)} again.");
    }

    private async Task<HttpResponseMessage> SendAsync(IMusicProvider provider, int connectionId, Func<HttpRequestMessage> make, int units, CancellationToken ct)
    {
        using var scope = logger.BeginScope("{Provider} connection {ConnectionId}", provider.Name, connectionId);
        if (_waitUntil.TryGetValue(provider.Key, out var wait) && wait.Until > DateTime.UtcNow)
        {
            var left = wait.Until - DateTime.UtcNow;
            logger.LogInformation("Not sent: {Provider} asked to wait, {Left} left", provider.Name, LogText.Duration(left));
            throw new ProviderRateLimitException(provider.Name, left, wait.QuotaUsedUp);
        }
        if (units > 0 && !await quota.TryUseAsync(provider, units, ct))
            throw new ProviderQuotaException(provider.Name);

        var token = await AccessTokenAsync(provider, connectionId, force: false, ct);
        var response = await SendWithTokenAsync(make, token, ct);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            response.Dispose();
            token = await AccessTokenAsync(provider, connectionId, force: true, ct);
            response = await SendWithTokenAsync(make, token, ct);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                response.Dispose();
                await using var db = await dbFactory.CreateDbContextAsync(ct);
                var c = await db.Connections.FirstAsync(x => x.Id == connectionId, ct);
                await NeedsReconnectAsync(db, c, "The service no longer accepts the sign-in.", ct);
            }
        }
        await CheckLimitsAsync(provider, response, ct);
        return response;
    }

    private async Task<HttpResponseMessage> SendWithTokenAsync(Func<HttpRequestMessage> make, string token, CancellationToken ct)
    {
        var request = make();
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await http.SendAsync(request, ct);
    }

    // 429 and Google's quota refusals become exceptions the sync engine waits out. The request
    // itself, with Retry-After and the body, is logged by ProviderHttpLog.
    private async Task CheckLimitsAsync(IMusicProvider provider, HttpResponseMessage response, CancellationToken ct)
    {
        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            var retry = RetryAfter(response, DateTime.UtcNow);
            var body = await response.Content.ReadAsStringAsync(ct);
            response.Dispose();
            // The app's quota is used up: at least an hour (Google sends no Retry-After), or
            // longer when the service says so (Spotify: hours).
            var quotaUsedUp = body.Contains("QUOTA_EXCEEDED", StringComparison.Ordinal);
            retry = LimitWait(retry, quotaUsedUp);
            var wait = new Wait(DateTime.UtcNow + retry, quotaUsedUp);
            _waitUntil.AddOrUpdate(provider.Key, wait, (_, old) => old.Until > wait.Until ? old : wait);
            logger.LogWarning("{Provider} {What}: nothing is sent to it for {Wait}", provider.Name,
                quotaUsedUp ? "says the app's quota is used up" : "asked to slow down", LogText.Duration(retry));
            throw new ProviderRateLimitException(provider.Name, retry, quotaUsedUp);
        }
        if (response.StatusCode == HttpStatusCode.Forbidden)
        {
            await response.Content.LoadIntoBufferAsync(ct);
            var reason = ProviderHttp.GoogleReason(await response.Content.ReadAsStringAsync(ct));
            if (reason is "quotaExceeded" or "dailyLimitExceeded" or "rateLimitExceeded")
            {
                response.Dispose();
                await quota.MarkExhaustedAsync(provider, ct);
                throw new ProviderQuotaException(provider.Name);
            }
        }
    }

    internal static TimeSpan LimitWait(TimeSpan retryAfter, bool quotaUsedUp) =>
        quotaUsedUp && retryAfter < TimeSpan.FromHours(1) ? TimeSpan.FromHours(1) : retryAfter;

    // How long a 429 asks to wait: Retry-After in seconds or as a date, else a minute.
    internal static TimeSpan RetryAfter(HttpResponseMessage response, DateTime utcNow)
    {
        var header = response.Headers.RetryAfter;
        var wait = header?.Delta ?? (header?.Date is { } date ? date.UtcDateTime - utcNow : TimeSpan.FromMinutes(1));
        return wait < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : wait;
    }

    private sealed class ConnectionSession(ConnectionService owner, IMusicProvider provider, int connectionId) : IProviderSession
    {
        public string ProviderKey => provider.Key;

        public Task<HttpResponseMessage> SendAsync(Func<HttpRequestMessage> request, int quotaUnits, CancellationToken ct) =>
            owner.SendAsync(provider, connectionId, request, quotaUnits, ct);
    }

    // Right after the sign-in, before anything is stored.
    private sealed class TokenSession(IMusicProvider provider, string token, HttpClient http) : IProviderSession
    {
        public string ProviderKey => provider.Key;

        public Task<HttpResponseMessage> SendAsync(Func<HttpRequestMessage> make, int quotaUnits, CancellationToken ct)
        {
            var request = make();
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return http.SendAsync(request, ct);
        }
    }
}
