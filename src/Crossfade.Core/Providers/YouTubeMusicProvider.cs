using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml;

namespace Crossfade.Core.Providers;

// YouTube Music. Playlists are read and changed through the official YouTube Data API v3
// (YT Music playlists are YouTube playlists), which has a daily quota of 10,000 units per Google
// Cloud project: a list page costs 1, adding or removing a song 50. Matching uses YouTube
// Music's own web search (the one music.youtube.com calls), which needs no sign-in and no quota
// and finds songs rather than videos. It is unofficial and can change without notice.
public sealed partial class YouTubeMusicProvider(HttpClient http) : IMusicProvider
{
    public const string ProviderKey = "ytmusic";
    private const string Api = "https://www.googleapis.com/youtube/v3";
    private const string Scope = "https://www.googleapis.com/auth/youtube";

    // YouTube Music's search filter for songs (as ytmusicapi builds it).
    private const string SongsFilter = "EgWKAQIIAWoMEA4QChADEAQQCRAF";
    private const string VideosFilter = "EgWKAQIQAWoMEA4QChADEAQQCRAF";

    public string Key => ProviderKey;
    public string Name => "YouTube Music";
    public string Color => "#ff0033";

    public ProviderCapabilities Capabilities { get; } = new(
        HasIsrc: false, DailyQuota: 10_000, QuotaTimeZone: "America/Los_Angeles", WeakChangeToken: true, FullReadMinutes: 60,
        CheckCost: 1, ReadPageCost: 1, ReadPageSize: 50, AddCost: 50, RemoveCost: 50, CreatePlaylistCost: 50);

    public ProviderSetup Setup { get; } = new("Google Cloud Console", "https://console.cloud.google.com/auth/overview",
    [
        "Create a project (or pick one), open “APIs & Services → Library” and enable the “YouTube Data API v3”.",
        "Open “Google Auth Platform”. Under “Branding”, enter the app name and your email; under “Audience”, choose “External” and add everyone who will connect as a test user.",
        "While the app is in “Testing”, Google ends every sign-in after 7 days and Crossfade asks to connect again. To avoid that, fill in a home page and privacy policy link under “Branding” and click “Publish app” under “Audience”. Google warns that the app isn't verified when someone connects; that's expected.",
        "Under “Clients”, create a client of type “Web application”, add the redirect URI below, and paste the Client ID and the Client secret here. Google shows the secret only once.",
    ], RedirectNeedsHttpsOrLoopback: false);

    public string AuthorizeUrl(OAuthApp app, string redirectUri, string state) =>
        "https://accounts.google.com/o/oauth2/v2/auth?response_type=code&access_type=offline&prompt=consent%20select_account&include_granted_scopes=true" +
        $"&client_id={ProviderHttp.Query(app.ClientId)}&scope={ProviderHttp.Query(Scope)}" +
        $"&redirect_uri={ProviderHttp.Query(redirectUri)}&state={ProviderHttp.Query(state)}";

    public Task<OAuthTokens> ExchangeCodeAsync(OAuthApp app, string code, string redirectUri, CancellationToken ct) =>
        ProviderHttp.TokenAsync(http, "https://oauth2.googleapis.com/token", app,
            new Dictionary<string, string> { ["grant_type"] = "authorization_code", ["code"] = code, ["redirect_uri"] = redirectUri },
            basicAuth: false, keepRefreshToken: null, ct);

    public Task<OAuthTokens> RefreshAsync(OAuthApp app, string refreshToken, CancellationToken ct) =>
        ProviderHttp.TokenAsync(http, "https://oauth2.googleapis.com/token", app,
            new Dictionary<string, string> { ["grant_type"] = "refresh_token", ["refresh_token"] = refreshToken },
            basicAuth: false, keepRefreshToken: refreshToken, ct);

    public async Task<ProviderAccount> GetAccountAsync(IProviderSession session, CancellationToken ct)
    {
        var page = await GetAsync(session, $"{Api}/channels?part=snippet&mine=true", 1, ct);
        var channel = page.Items("items").FirstOrDefault();
        return channel?.Str("id") is { } id
            ? new ProviderAccount(id, channel["snippet"].Str("title") ?? id)
            : throw new ProviderException("This Google account has no YouTube channel. Open YouTube Music once with it, then connect again.");
    }

    public async Task<IReadOnlyList<RemotePlaylist>> GetPlaylistsAsync(IProviderSession session, CancellationToken ct)
    {
        var result = new List<RemotePlaylist>();
        string? token = null;
        do
        {
            var page = await GetAsync(session,
                $"{Api}/playlists?part=snippet,contentDetails&mine=true&maxResults=50{(token is null ? "" : "&pageToken=" + token)}", 1, ct);
            foreach (var p in page.Items("items"))
            {
                if (p.Str("id") is not { } id) continue;
                result.Add(new RemotePlaylist(id, p["snippet"].Str("title") ?? id, p["contentDetails"].Int("itemCount"), PlaylistUrl(id), true));
            }
            token = page.Str("nextPageToken");
        } while (token is not null);
        return result;
    }

    public async Task<RemotePlaylist> CreatePlaylistAsync(IProviderSession session, string name, CancellationToken ct)
    {
        var p = await ProviderHttp.ReadAsync(await session.SendAsync(() => ProviderHttp.Json(HttpMethod.Post, $"{Api}/playlists?part=snippet,status",
            new { snippet = new { title = name, description = "Kept in step by Crossfade." }, status = new { privacyStatus = "private" } }),
            Capabilities.CreatePlaylistCost, ct), ct);
        var id = p.Str("id")!;
        return new RemotePlaylist(id, name, 0, PlaylistUrl(id), true);
    }

    // The number of songs: one unit, but blind to one removal plus one addition in between, which
    // the hourly full read catches (WeakChangeToken).
    public async Task<string?> GetChangeTokenAsync(IProviderSession session, string playlistId, CancellationToken ct)
    {
        var page = await GetAsync(session, $"{Api}/playlists?part=contentDetails&id={ProviderHttp.Query(playlistId)}", Capabilities.CheckCost, ct);
        var p = page.Items("items").FirstOrDefault() ?? throw new ProviderException("The YouTube playlist no longer exists or isn't yours.");
        return p["contentDetails"].Int("itemCount")?.ToString(CultureInfo.InvariantCulture);
    }

    // The item counts of all the channel's playlists: one unit per 50 playlists.
    public async Task<IReadOnlyDictionary<string, string?>?> GetChangeTokensAsync(IProviderSession session, CancellationToken ct)
    {
        var result = new Dictionary<string, string?>();
        string? token = null;
        do
        {
            var page = await GetAsync(session,
                $"{Api}/playlists?part=contentDetails&mine=true&maxResults=50{(token is null ? "" : "&pageToken=" + token)}", Capabilities.CheckCost, ct);
            foreach (var p in page.Items("items"))
                if (p.Str("id") is { } id)
                    result[id] = p["contentDetails"].Int("itemCount")?.ToString(CultureInfo.InvariantCulture);
            token = page.Str("nextPageToken");
        } while (token is not null);
        return result;
    }

    public async Task<IReadOnlyList<RemoteTrack>> GetTracksAsync(IProviderSession session, string playlistId, CancellationToken ct)
    {
        var result = new List<RemoteTrack>();
        string? token = null;
        do
        {
            var page = await GetAsync(session,
                $"{Api}/playlistItems?part=snippet,contentDetails&maxResults=50&playlistId={ProviderHttp.Query(playlistId)}{(token is null ? "" : "&pageToken=" + token)}",
                Capabilities.ReadPageCost, ct);
            foreach (var item in page.Items("items"))
            {
                var videoId = item["contentDetails"].Str("videoId");
                var snippet = item["snippet"];
                // Deleted and private videos have no owner; they can't be matched or played.
                if (videoId is null || snippet.Str("videoOwnerChannelTitle") is not { } channel)
                    continue;
                var (title, artist) = TrackText.FromYouTube(snippet.Str("title") ?? "", channel);
                result.Add(new RemoteTrack(videoId, item.Str("id"), title, artist));
            }
            token = page.Str("nextPageToken");
        } while (token is not null);
        return await WithVideoDetailsAsync(session, result, ct);
    }

    // The playlist only names the uploading channel, which for many songs is an automatic one
    // ("Release - Topic", "Various Artists - Topic") rather than the artist. Videos YouTube makes
    // from a label's delivery describe the song exactly ("Provided to YouTube by …", then
    // "Title · Artist · Artist", then the album), and every video has its length: one more call
    // per 50 videos, 1 unit each.
    private async Task<IReadOnlyList<RemoteTrack>> WithVideoDetailsAsync(IProviderSession session, List<RemoteTrack> tracks, CancellationToken ct)
    {
        var details = new Dictionary<string, (string? Description, int? DurationMs)>();
        foreach (var chunk in tracks.Select(t => t.TrackId).Distinct().Chunk(50))
        {
            var page = await GetAsync(session,
                $"{Api}/videos?part=snippet,contentDetails&maxResults=50&fields=items(id,snippet(description),contentDetails(duration))&id={string.Join(',', chunk)}",
                Capabilities.ReadPageCost, ct);
            foreach (var video in page.Items("items"))
                if (video.Str("id") is { } id)
                    details[id] = (video["snippet"].Str("description"), ParseDuration(video["contentDetails"].Str("duration")));
        }
        return tracks.Select(t =>
        {
            if (!details.TryGetValue(t.TrackId, out var d)) return t;
            t = t with { DurationMs = d.DurationMs ?? t.DurationMs };
            return TrackText.FromYouTubeDescription(d.Description) is { } song
                ? t with { Title = song.Title, Artist = song.Artist, Album = song.Album ?? t.Album }
                : t;
        }).ToList();
    }

    // "PT3M45S" -> 225000.
    internal static int? ParseDuration(string? iso)
    {
        if (string.IsNullOrEmpty(iso)) return null;
        try { return (int)XmlConvert.ToTimeSpan(iso).TotalMilliseconds; }
        catch (FormatException) { return null; }
    }

    // One call (50 units) per song: the API has no batch insert.
    public async Task<IReadOnlyList<RemoteTrack>> AddTracksAsync(IProviderSession session, string playlistId, IReadOnlyList<string> trackIds, CancellationToken ct)
    {
        var added = new List<RemoteTrack>();
        foreach (var videoId in trackIds)
        {
            var item = await ProviderHttp.ReadAsync(await session.SendAsync(() => ProviderHttp.Json(HttpMethod.Post, $"{Api}/playlistItems?part=snippet",
                new { snippet = new { playlistId, resourceId = new { kind = "youtube#video", videoId } } }), Capabilities.AddCost, ct), ct);
            added.Add(new RemoteTrack(videoId, item.Str("id"), item["snippet"].Str("title") ?? "", ""));
        }
        return added;
    }

    public async Task RemoveTracksAsync(IProviderSession session, string playlistId, IReadOnlyList<RemoteTrack> entries, CancellationToken ct)
    {
        foreach (var entry in entries)
        {
            if (entry.ItemId is null) continue;
            // Already gone is fine.
            await ProviderHttp.EnsureAsync(await session.SendAsync(() =>
                new HttpRequestMessage(HttpMethod.Delete, $"{Api}/playlistItems?id={ProviderHttp.Query(entry.ItemId)}"), Capabilities.RemoveCost, ct), ct, allowNotFound: true);
        }
    }

    public async Task<IReadOnlyList<RemoteTrack>> SearchAsync(IProviderSession session, TrackQuery query, CancellationToken ct)
    {
        var q = $"{query.Artist} {query.Title}".Trim();
        var songs = await MusicSearchAsync(q, SongsFilter, ct);
        // Some recordings exist only as videos on YouTube (live versions, uploads).
        return songs.Count > 0 ? songs : await MusicSearchAsync(q, VideosFilter, ct);
    }

    public async Task<RemoteTrack?> GetTrackAsync(IProviderSession session, string linkOrId, CancellationToken ct)
    {
        if (ParseVideoId(linkOrId) is not { } id)
            return null;
        var page = await GetAsync(session, $"{Api}/videos?part=snippet,contentDetails&id={id}", 1, ct);
        if (page.Items("items").FirstOrDefault() is not { } v)
            return null;
        var (title, artist) = TrackText.FromYouTube(v["snippet"].Str("title") ?? "", v["snippet"].Str("channelTitle") ?? "");
        var duration = ParseDuration(v["contentDetails"].Str("duration"));
        return new RemoteTrack(id, null, title, artist, null, duration);
    }

    public string TrackUrl(string trackId) => $"https://music.youtube.com/watch?v={trackId}";

    public static string PlaylistUrl(string playlistId) => $"https://music.youtube.com/playlist?list={playlistId}";

    // music.youtube.com/watch?v=ID, youtube.com/watch?v=ID, youtu.be/ID, or the bare 11-character id.
    public static string? ParseVideoId(string input)
    {
        var s = input.Trim();
        var m = VideoIdPattern().Match(s);
        if (m.Success) return m.Groups["id"].Value;
        return BareIdPattern().IsMatch(s) ? s : null;
    }

    // After a 429 from the search, no search is sent until then.
    private DateTime _searchWaitUntil;

    private async Task<IReadOnlyList<RemoteTrack>> MusicSearchAsync(string q, string filter, CancellationToken ct)
    {
        if (_searchWaitUntil > DateTime.UtcNow)
            throw new ProviderRateLimitException("YouTube Music search", _searchWaitUntil - DateTime.UtcNow);
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://music.youtube.com/youtubei/v1/search?prettyPrint=false");
        var body = new
        {
            context = new { client = new { clientName = "WEB_REMIX", clientVersion = $"1.{DateTime.UtcNow:yyyyMMdd}.01.00", hl = "en", gl = "US" } },
            query = q,
            @params = filter,
        };
        request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        request.Headers.TryAddWithoutValidation("Origin", "https://music.youtube.com");
        request.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0 Safari/537.36");
        using var response = await http.SendAsync(request, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            var wait = response.Headers.RetryAfter?.Delta is { } delta && delta > TimeSpan.FromMinutes(5) ? delta : TimeSpan.FromMinutes(5);
            _searchWaitUntil = DateTime.UtcNow + wait;
            throw new ProviderRateLimitException("YouTube Music search", wait);
        }
        if (!response.IsSuccessStatusCode)
            throw new ProviderException("YouTube Music search: " + ProviderHttp.ErrorText(response.StatusCode, text));
        return ParseSearch(JsonNode.Parse(text));
    }

    // The songs in a YouTube Music search answer: each is a musicResponsiveListItemRenderer whose
    // first column is the title (with the video id) and whose second is
    // "Artist, Artist • Album • 3:45" (for videos: "Artist • 12M views • 3:45").
    internal static IReadOnlyList<RemoteTrack> ParseSearch(JsonNode? root)
    {
        var result = new List<RemoteTrack>();
        foreach (var item in Find(root, "musicResponsiveListItemRenderer"))
        {
            var columns = item.Items("flexColumns").Select(c => c["musicResponsiveListItemFlexColumnRenderer"]?["text"]).ToList();
            if (columns.Count < 2) continue;
            var titleRuns = columns[0].Items("runs").ToList();
            var title = string.Concat(titleRuns.Select(r => r.Str("text")));
            var videoId = titleRuns.Select(r => r["navigationEndpoint"]?["watchEndpoint"].Str("videoId")).FirstOrDefault(v => v is not null)
                ?? item["playlistItemData"].Str("videoId");
            if (videoId is null || title.Length == 0) continue;

            // The second column in segments split by "•"; the first segment holds the artists, unless
            // it is only a type label ("Song", "Video") that some answers put in front.
            var segments = new List<List<JsonNode>> { new() };
            foreach (var run in columns[1].Items("runs"))
            {
                if ((run.Str("text") ?? "").Trim() == "•") segments.Add([]);
                else segments[^1].Add(run);
            }
            if (segments.Count > 1 && segments[0].Count == 1 && segments[0][0].Str("text")?.Trim() is "Song" or "Video")
                segments.RemoveAt(0);

            string? album = null;
            int? duration = null;
            foreach (var run in segments.Skip(1).SelectMany(s => s))
            {
                var text = (run.Str("text") ?? "").Trim();
                var page = run["navigationEndpoint"]?["browseEndpoint"]?["browseEndpointContextSupportedConfigs"]?["browseEndpointContextMusicConfig"].Str("pageType");
                if (page == "MUSIC_PAGE_TYPE_ALBUM") album = text;
                else if (DurationPattern().IsMatch(text)) duration = Duration(text);
            }
            var artists = segments[0].Select(r => (r.Str("text") ?? "").Trim()).Where(t => t.Length > 0 && t != "," && t != "&");
            result.Add(new RemoteTrack(videoId, null, title, string.Join(", ", artists), album, duration));
        }
        return result;
    }

    private static int Duration(string text)
    {
        var parts = text.Split(':').Select(p => int.Parse(p, CultureInfo.InvariantCulture)).Reverse().ToArray();
        var seconds = parts[0] + (parts.Length > 1 ? parts[1] * 60 : 0) + (parts.Length > 2 ? parts[2] * 3600 : 0);
        return seconds * 1000;
    }

    private static IEnumerable<JsonNode> Find(JsonNode? node, string key)
    {
        switch (node)
        {
            case JsonObject o:
                foreach (var (k, v) in o)
                {
                    if (k == key && v is not null) yield return v;
                    else foreach (var x in Find(v, key)) yield return x;
                }
                break;
            case JsonArray a:
                foreach (var v in a)
                    foreach (var x in Find(v, key)) yield return x;
                break;
        }
    }

    private async Task<JsonNode> GetAsync(IProviderSession session, string url, int units, CancellationToken ct) =>
        await ProviderHttp.ReadAsync(await session.SendAsync(() => new HttpRequestMessage(HttpMethod.Get, url), units, ct), ct);

    [GeneratedRegex(@"(?:[?&]v=|youtu\.be/|/shorts/)(?<id>[A-Za-z0-9_-]{11})")]
    private static partial Regex VideoIdPattern();

    [GeneratedRegex(@"^[A-Za-z0-9_-]{11}$")]
    private static partial Regex BareIdPattern();

    [GeneratedRegex(@"^\d{1,2}(:\d{2}){1,2}$")]
    private static partial Regex DurationPattern();
}
