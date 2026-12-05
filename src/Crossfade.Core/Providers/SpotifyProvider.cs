using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Crossfade.Core.Providers;

// Spotify Web API, as it is for apps in Development Mode since February 2026: playlist contents
// under /playlists/{id}/items with the track in "item", removals as {"items":[{"uri"}]}, at most
// 10 search results, and only playlists the user owns or collaborates on can be read in full.
public sealed partial class SpotifyProvider(HttpClient http) : IMusicProvider
{
    public const string ProviderKey = "spotify";
    private const string Api = "https://api.spotify.com/v1";
    private const string Scopes = "playlist-read-private playlist-read-collaborative playlist-modify-private playlist-modify-public";

    public string Key => ProviderKey;
    public string Name => "Spotify";
    public string Color => "#1ed760";

    public ProviderCapabilities Capabilities { get; } = new(HasIsrc: true);

    public ProviderSetup Setup { get; } = new("Spotify for Developers", "https://developer.spotify.com/dashboard",
    [
        "Sign in with a Spotify Premium account (Spotify requires Premium for apps in Development Mode) and click “Create app”.",
        "Enter any name and description, paste the redirect URI below, and tick “Web API”.",
        "Open the app's Settings, copy the Client ID and the Client secret, and paste them here.",
        "Under “User Management”, add the name and Spotify email address of everyone who will connect (at most 5 people).",
    ], RedirectNeedsHttpsOrLoopback: true);

    public string AuthorizeUrl(OAuthApp app, string redirectUri, string state) =>
        "https://accounts.spotify.com/authorize?response_type=code&show_dialog=true" +
        $"&client_id={ProviderHttp.Query(app.ClientId)}&scope={ProviderHttp.Query(Scopes)}" +
        $"&redirect_uri={ProviderHttp.Query(redirectUri)}&state={ProviderHttp.Query(state)}";

    public Task<OAuthTokens> ExchangeCodeAsync(OAuthApp app, string code, string redirectUri, CancellationToken ct) =>
        ProviderHttp.TokenAsync(http, "https://accounts.spotify.com/api/token", app,
            new Dictionary<string, string> { ["grant_type"] = "authorization_code", ["code"] = code, ["redirect_uri"] = redirectUri },
            basicAuth: true, keepRefreshToken: null, ct);

    public Task<OAuthTokens> RefreshAsync(OAuthApp app, string refreshToken, CancellationToken ct) =>
        ProviderHttp.TokenAsync(http, "https://accounts.spotify.com/api/token", app,
            new Dictionary<string, string> { ["grant_type"] = "refresh_token", ["refresh_token"] = refreshToken },
            basicAuth: true, keepRefreshToken: refreshToken, ct);

    public async Task<ProviderAccount> GetAccountAsync(IProviderSession session, CancellationToken ct)
    {
        var me = await GetAsync(session, $"{Api}/me", ct);
        var id = me.Str("id") ?? throw new ProviderException("Spotify didn't say which account this is.");
        return new ProviderAccount(id, me.Str("display_name") ?? id);
    }

    public async Task<IReadOnlyList<RemotePlaylist>> GetPlaylistsAsync(IProviderSession session, CancellationToken ct)
    {
        var me = (await GetAccountAsync(session, ct)).ExternalId;
        var result = new List<RemotePlaylist>();
        string? url = $"{Api}/me/playlists?limit=50";
        while (url is not null)
        {
            var page = await GetAsync(session, url, ct);
            foreach (var p in page.Items("items"))
            {
                if (p.Str("id") is not { } id) continue;
                var owner = p["owner"].Str("id");
                var collaborative = p["collaborative"]?.GetValue<bool>() == true;
                // The playlist's song count moved from "tracks" to "items" in 2026.
                var count = (p["items"] ?? p["tracks"]).Int("total");
                result.Add(new RemotePlaylist(id, p.Str("name") ?? id, count, p["external_urls"].Str("spotify"), owner == me || collaborative));
            }
            url = page.Str("next");
        }
        return result;
    }

    public async Task<RemotePlaylist> CreatePlaylistAsync(IProviderSession session, string name, CancellationToken ct)
    {
        var p = await ProviderHttp.ReadAsync(await session.SendAsync(() => ProviderHttp.Json(HttpMethod.Post, $"{Api}/me/playlists",
            new { name, @public = false, description = "Kept in step by Crossfade." }), 0, ct), ct);
        return new RemotePlaylist(p.Str("id")!, p.Str("name") ?? name, 0, p["external_urls"].Str("spotify"), true);
    }

    public async Task<string?> GetChangeTokenAsync(IProviderSession session, string playlistId, CancellationToken ct) =>
        (await GetAsync(session, $"{Api}/playlists/{playlistId}?fields=snapshot_id", ct)).Str("snapshot_id");

    // /me/playlists lists each playlist with its snapshot_id, 50 per page.
    public async Task<IReadOnlyDictionary<string, string?>?> GetChangeTokensAsync(IProviderSession session, CancellationToken ct)
    {
        var result = new Dictionary<string, string?>();
        string? url = $"{Api}/me/playlists?limit=50";
        while (url is not null)
        {
            var page = await GetAsync(session, url, ct);
            foreach (var p in page.Items("items"))
                if (p.Str("id") is { } id)
                    result[id] = p.Str("snapshot_id");
            url = page.Str("next");
        }
        return result;
    }

    public async Task<IReadOnlyList<RemoteTrack>> GetTracksAsync(IProviderSession session, string playlistId, CancellationToken ct)
    {
        var result = new List<RemoteTrack>();
        string? url = $"{Api}/playlists/{playlistId}/items?limit=50&additional_types=track";
        while (url is not null)
        {
            var page = await GetAsync(session, url, ct);
            foreach (var entry in page.Items("items"))
            {
                if (entry["is_local"]?.GetValue<bool>() == true) continue;
                if (Track(entry["item"] ?? entry["track"]) is { } t)
                    result.Add(t);
            }
            url = page.Str("next");
        }
        return result;
    }

    public async Task<IReadOnlyList<RemoteTrack>> AddTracksAsync(IProviderSession session, string playlistId, IReadOnlyList<string> trackIds, CancellationToken ct)
    {
        foreach (var chunk in trackIds.Chunk(100))
        {
            var uris = chunk.Select(Uri).ToArray();
            await ProviderHttp.EnsureAsync(await session.SendAsync(() =>
                ProviderHttp.Json(HttpMethod.Post, $"{Api}/playlists/{playlistId}/items", new { uris }), 0, ct), ct);
        }
        // Spotify entries have no id of their own: a track is removed by its URI.
        return trackIds.Select(id => new RemoteTrack(id, null, "", "")).ToList();
    }

    public async Task RemoveTracksAsync(IProviderSession session, string playlistId, IReadOnlyList<RemoteTrack> entries, CancellationToken ct)
    {
        foreach (var chunk in entries.Select(e => e.TrackId).Distinct().Chunk(100))
        {
            var items = chunk.Select(id => new { uri = Uri(id) }).ToArray();
            await ProviderHttp.EnsureAsync(await session.SendAsync(() =>
                ProviderHttp.Json(HttpMethod.Delete, $"{Api}/playlists/{playlistId}/items", new { items }), 0, ct), ct);
        }
    }

    public async Task<IReadOnlyList<RemoteTrack>> SearchAsync(IProviderSession session, TrackQuery query, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(query.Isrc))
        {
            var byIsrc = await SearchQueryAsync(session, $"isrc:{query.Isrc}", ct);
            if (byIsrc.Count > 0)
                return byIsrc;
        }
        var title = Strip(query.Title);
        var results = new List<RemoteTrack>();
        if (query.Artist.Length > 0)
            results.AddRange(await SearchQueryAsync(session, $"track:{title} artist:{query.Artist}", ct));
        // Free text finds what the field search misses (other spellings, "feat." in the title).
        results.AddRange(await SearchQueryAsync(session, $"{query.Artist} {title}".Trim(), ct));
        return results.DistinctBy(t => t.TrackId).ToList();
    }

    public async Task<RemoteTrack?> GetTrackAsync(IProviderSession session, string linkOrId, CancellationToken ct)
    {
        if (ParseTrackId(linkOrId) is not { } id)
            return null;
        return Track(await ProviderHttp.ReadAsync(await session.SendAsync(() => new HttpRequestMessage(HttpMethod.Get, $"{Api}/tracks/{id}"), 0, ct), ct, allowNotFound: true));
    }

    public string TrackUrl(string trackId) => $"https://open.spotify.com/track/{trackId}";

    // "https://open.spotify.com/track/ID?si=…", "spotify:track:ID" or the bare 22-character id.
    public static string? ParseTrackId(string input)
    {
        var m = TrackIdPattern().Match(input.Trim());
        return m.Success ? m.Groups["id"].Value : null;
    }

    private async Task<IReadOnlyList<RemoteTrack>> SearchQueryAsync(IProviderSession session, string q, CancellationToken ct)
    {
        var page = await GetAsync(session, $"{Api}/search?type=track&limit=10&q={ProviderHttp.Query(q)}", ct);
        return page["tracks"].Items("items").Select(Track).OfType<RemoteTrack>().ToList();
    }

    private static async Task<JsonNode> GetAsync(IProviderSession session, string url, CancellationToken ct) =>
        await ProviderHttp.ReadAsync(await session.SendAsync(() => new HttpRequestMessage(HttpMethod.Get, url), 0, ct), ct);

    private static RemoteTrack? Track(JsonNode? t)
    {
        if (t?.Str("id") is not { } id || (t.Str("type") ?? "track") != "track")
            return null;
        var artists = string.Join(", ", t.Items("artists").Select(a => a.Str("name")).OfType<string>());
        return new RemoteTrack(id, null, t.Str("name") ?? "", artists, t["album"].Str("name"), t.Int("duration_ms"), t["external_ids"].Str("isrc"));
    }

    private static string Uri(string trackId) => $"spotify:track:{trackId}";

    // Quotes and colons would be read as search syntax.
    private static string Strip(string s) => s.Replace("\"", "").Replace(":", " ");

    [GeneratedRegex(@"^(?:(?:https?://)?open\.spotify\.com/(?:intl-[a-z]+/)?track/|spotify:track:)?(?<id>[A-Za-z0-9]{22})(?:[?#/].*)?$")]
    private static partial Regex TrackIdPattern();
}
