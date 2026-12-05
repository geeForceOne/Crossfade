using System.Text.Json;
using Crossfade.Core.Providers;

namespace Crossfade.Web.Demo;

// Demo mode, for screenshots and trying the app without real accounts: Spotify and YouTube Music
// with invented playlists and songs, kept in a JSON file in the data folder. Only in Development,
// and only with Demo__Enabled=true (see Program.cs). Signing in returns straight to the callback;
// nothing is sent to the real services.
public sealed class DemoProvider(IMusicProvider real, DemoCatalog catalog) : IMusicProvider
{
    public string Key => real.Key;
    public string Name => real.Name;
    public string Color => real.Color;
    public ProviderCapabilities Capabilities => real.Capabilities with { CheckCost = 0, ReadPageCost = 0, AddCost = 0, RemoveCost = 0, CreatePlaylistCost = 0 };
    public ProviderSetup Setup => real.Setup;

    public string AuthorizeUrl(OAuthApp app, string redirectUri, string state) =>
        $"{redirectUri}?code=demo&state={Uri.EscapeDataString(state)}";

    public Task<OAuthTokens> ExchangeCodeAsync(OAuthApp app, string code, string redirectUri, CancellationToken ct) => Task.FromResult(Tokens());
    public Task<OAuthTokens> RefreshAsync(OAuthApp app, string refreshToken, CancellationToken ct) => Task.FromResult(Tokens());
    private static OAuthTokens Tokens() => new("demo", "demo", DateTime.UtcNow.AddYears(1));

    public Task<ProviderAccount> GetAccountAsync(IProviderSession session, CancellationToken ct) =>
        Task.FromResult(new ProviderAccount($"demo-{Key}", DemoCatalog.AccountName(Key)));

    public Task<IReadOnlyList<RemotePlaylist>> GetPlaylistsAsync(IProviderSession session, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<RemotePlaylist>>(catalog.Playlists(Key).Select(p => new RemotePlaylist(p.Id, p.Name, p.Entries.Count, null, true)).ToList());

    public Task<RemotePlaylist> CreatePlaylistAsync(IProviderSession session, string name, CancellationToken ct)
    {
        var p = catalog.Create(Key, name);
        return Task.FromResult(new RemotePlaylist(p.Id, p.Name, 0, null, true));
    }

    public Task<string?> GetChangeTokenAsync(IProviderSession session, string playlistId, CancellationToken ct) =>
        Task.FromResult<string?>(catalog.ChangeToken(Key, playlistId));

    public Task<IReadOnlyDictionary<string, string?>?> GetChangeTokensAsync(IProviderSession session, CancellationToken ct) =>
        Task.FromResult<IReadOnlyDictionary<string, string?>?>(catalog.Playlists(Key).ToDictionary(p => p.Id, p => (string?)catalog.ChangeToken(Key, p.Id)));

    public Task<IReadOnlyList<RemoteTrack>> GetTracksAsync(IProviderSession session, string playlistId, CancellationToken ct) =>
        Task.FromResult(catalog.Tracks(Key, playlistId));

    public Task<IReadOnlyList<RemoteTrack>> AddTracksAsync(IProviderSession session, string playlistId, IReadOnlyList<string> trackIds, CancellationToken ct) =>
        Task.FromResult(catalog.Add(Key, playlistId, trackIds));

    public Task RemoveTracksAsync(IProviderSession session, string playlistId, IReadOnlyList<RemoteTrack> entries, CancellationToken ct)
    {
        catalog.Remove(Key, playlistId, entries);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<RemoteTrack>> SearchAsync(IProviderSession session, TrackQuery query, CancellationToken ct) =>
        Task.FromResult(catalog.Search(Key, query));

    public Task<RemoteTrack?> GetTrackAsync(IProviderSession session, string linkOrId, CancellationToken ct) =>
        Task.FromResult(catalog.Track(Key, linkOrId.Trim()));

    public string TrackUrl(string trackId) => real.TrackUrl(trackId);
}

// The invented music: every song with how each service writes it, and the playlists.
public sealed class DemoCatalog
{
    private sealed record DemoSong(string Title, string Artist, string Album, int Seconds, string? YouTubeTitle = null, bool OnSpotify = true, bool OnYouTube = true, string? SpotifyTitle = null);

    public sealed class Playlist
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public List<Entry> Entries { get; set; } = [];
        public int Version { get; set; }
    }

    public sealed record Entry(string TrackId, string ItemId);

    private static readonly DemoSong[] Songs =
    [
        new("Midnight Static", "The Lanterns", "Afterglow Radio", 214),
        new("Neon Rivers", "Juno Vale", "City of Glass", 198),
        new("Slow Motion Summer", "Harbor & Pine", "Saltwater Letters", 241),
        new("Paper Planes Over Lisbon", "Odette Marais", "Postcards", 226, YouTubeTitle: "Paper Planes Over Lisbon (Remastered 2011)", SpotifyTitle: "Paper Planes Over Lisbon - 2011 Remaster"),
        new("Glass Harbor", "Kestrel Bay", "Low Tide", 203),
        new("Glass Harbor (Night Swim Remix)", "Kestrel Bay", "Low Tide Remixes", 287, OnSpotify: false),
        new("Velvet Underground Station", "Mono Atlas", "Transit", 232),
        new("Northern Lights, Southern Heart", "Ivy Calder", "Compass", 219),
        new("Satellite Lullaby", "Nova Sorrel", "Orbit Songs", 245),
        new("Copper Skies", "The Wild Meridian", "Copper Skies", 207),
        new("Tidal", "Lumen Fields", "Tidal", 263),
        new("Ghost in the Jukebox", "Rosalind Fry", "Vinyl Hearts", 189),
        new("Coffee & Cigarettes at 3AM", "Dex Holloway", "Insomnia Tapes", 176),
        new("Electric Daydream", "Pixel Parade", "Arcade Love", 201),
        new("Saltwater Hymn", "Harbor & Pine", "Saltwater Letters", 254),
        new("Wildflower Highway", "June Carrow", "Wildflower Highway", 228),
        new("Static Hearts", "Neon Sparrow", "Signal Loss", 194),
        new("The Long Way Home", "Ivy Calder", "Compass", 272),
        new("Golden Hour Avenue", "Sunday Fuzz", "Polaroids", 211),
        new("Echoes of Tomorrow", "Atlas Grey", "Echoes", 249),
        new("Lavender Smoke", "Mira Solano", "Soft Rebellion", 197),
        new("Bicycle Days", "The Paper Kites Club", "Summer Reels", 183),
        new("Undertow", "Lumen Fields", "Tidal", 236),
        new("Moonlit Arcade", "Pixel Parade", "Arcade Love", 222),
        new("River of Strangers", "Callum Reyes", "Driftwood", 258),
        new("City of Glass", "Juno Vale", "City of Glass", 215),
        new("Afterglow", "The Lanterns", "Afterglow Radio", 230, YouTubeTitle: "Afterglow (Live at the Roundhouse)"),
        new("Sundial", "Odette Marais", "Postcards", 204),
        new("Hold the Line, Caroline", "Dex Holloway", "Insomnia Tapes", 199),
        new("Kaleidoscope Eyes", "Mira Solano", "Soft Rebellion", 216),
        new("Highway Prayers", "June Carrow", "Wildflower Highway", 243),
        new("Blue Hour", "Nova Sorrel", "Orbit Songs", 221),
        new("Morning Pages", "Sunday Fuzz", "Polaroids", 188),
        new("Fireflies in July", "Callum Reyes", "Driftwood", 205),
        new("Sleepwalker's Waltz", "Rosalind Fry", "Vinyl Hearts", 234),
        new("Concrete Gardens", "Mono Atlas", "Transit", 212, OnYouTube: false),
        new("Silver Lining Boulevard", "Atlas Grey", "Echoes", 226),
        new("Weightless", "Neon Sparrow", "Signal Loss", 239),
    ];

    // Playlists by service: name and the songs (indexes into Songs).
    private static readonly Dictionary<string, (string Name, int[] Songs)[]> Seed = new()
    {
        ["spotify"] =
        [
            ("Late Night Drive", [0, 1, 6, 12, 16, 8, 19, 24, 25, 26, 35, 13, 23, 36]),
            ("Sunday Morning", [2, 14, 21, 18, 32, 27, 33, 15, 7]),
            ("Throwbacks", [3, 4, 11, 28, 34, 9, 29]),
            ("Road Trip 2026", [15, 30, 17, 9, 24, 33]),
            ("Focus Flow", [10, 22, 31, 19, 8]),
            ("Dinner for Two", [20, 11, 34, 27]),
            ("Gym Rotation", [13, 16, 23, 37]),
        ],
        ["ytmusic"] =
        [
            ("Late Night Drive", [0, 1, 6, 12, 16, 8, 19, 24, 25, 13, 23, 37]),
            ("Old Favorites", [3, 5, 11, 28, 31, 9]),
            ("Chill Evenings", [20, 10, 22, 31, 2]),
            ("Party Starters", [13, 23, 16, 1]),
            ("Liked music", [0, 2, 4, 8, 10, 12, 14, 17, 20]),
        ],
    };

    public static string AccountName(string key) => key == "spotify" ? "alexrivera" : "Alex Rivera";

    private readonly string _path;
    private readonly Lock _lock = new();
    private Dictionary<string, List<Playlist>> _playlists;

    public DemoCatalog(string dataDirectory)
    {
        _path = Path.Combine(dataDirectory, "demo-playlists.json");
        _playlists = File.Exists(_path)
            ? JsonSerializer.Deserialize<Dictionary<string, List<Playlist>>>(File.ReadAllText(_path))!
            : Seed.ToDictionary(s => s.Key, s => s.Value.Select((p, i) => new Playlist
            {
                Id = $"{Prefix(s.Key)}pl{i + 1}",
                Name = p.Name,
                Entries = p.Songs.Where(n => Exists(s.Key, n)).Select(n => new Entry(TrackId(s.Key, n), Guid.NewGuid().ToString("N")[..12])).ToList(),
            }).ToList());
    }

    public IReadOnlyList<Playlist> Playlists(string key)
    {
        lock (_lock) return _playlists[key].ToList();
    }

    public Playlist Create(string key, string name)
    {
        lock (_lock)
        {
            var p = new Playlist { Id = $"{Prefix(key)}pl{_playlists[key].Count + 1}", Name = name };
            _playlists[key].Add(p);
            Save();
            return p;
        }
    }

    public string ChangeToken(string key, string playlistId)
    {
        lock (_lock) return $"v{Find(key, playlistId).Version}";
    }

    public IReadOnlyList<RemoteTrack> Tracks(string key, string playlistId)
    {
        lock (_lock) return Find(key, playlistId).Entries.Select(e => Track(key, e.TrackId)! with { ItemId = e.ItemId }).ToList();
    }

    public IReadOnlyList<RemoteTrack> Add(string key, string playlistId, IReadOnlyList<string> trackIds)
    {
        lock (_lock)
        {
            var p = Find(key, playlistId);
            var added = trackIds.Select(id => new Entry(id, Guid.NewGuid().ToString("N")[..12])).ToList();
            p.Entries.AddRange(added);
            p.Version++;
            Save();
            return added.Select(e => Track(key, e.TrackId)! with { ItemId = e.ItemId }).ToList();
        }
    }

    public void Remove(string key, string playlistId, IReadOnlyList<RemoteTrack> entries)
    {
        lock (_lock)
        {
            var p = Find(key, playlistId);
            p.Entries.RemoveAll(e => entries.Any(x => x.ItemId is { } item ? item == e.ItemId : x.TrackId == e.TrackId));
            p.Version++;
            Save();
        }
    }

    // Songs whose title or artist share words with the query, most shared first.
    public IReadOnlyList<RemoteTrack> Search(string key, TrackQuery query)
    {
        var words = TrackText.Normalize($"{TrackText.SplitTitle(query.Title).Name} {query.Artist}").Split(' ').ToHashSet();
        return Enumerable.Range(0, Songs.Length).Where(n => Exists(key, n))
            .Select(n => (Track: Track(key, TrackId(key, n))!, Shared: TrackText.Normalize($"{Title(key, n)} {Songs[n].Artist}").Split(' ').Count(words.Contains)))
            .Where(x => x.Shared >= 2)
            .OrderByDescending(x => x.Shared).Take(5).Select(x => x.Track).ToList();
    }

    public RemoteTrack? Track(string key, string trackId)
    {
        var prefix = Prefix(key);
        if (!trackId.StartsWith(prefix, StringComparison.Ordinal) || !int.TryParse(trackId[prefix.Length..], out var n) || n < 0 || n >= Songs.Length || !Exists(key, n))
            return null;
        var s = Songs[n];
        var spotify = key == "spotify";
        return new RemoteTrack(trackId, null, Title(key, n), s.Artist, s.Album, (s.Seconds + (spotify ? 0 : 1)) * 1000,
            spotify ? $"QZDEMO{n:D6}" : null);
    }

    private static string Title(string key, int n) =>
        key == "spotify" ? Songs[n].SpotifyTitle ?? Songs[n].Title : Songs[n].YouTubeTitle ?? Songs[n].Title;

    private static bool Exists(string key, int n) => key == "spotify" ? Songs[n].OnSpotify : Songs[n].OnYouTube;
    private static string Prefix(string key) => key == "spotify" ? "sp" : "yt";
    private static string TrackId(string key, int n) => $"{Prefix(key)}{n}";

    private Playlist Find(string key, string playlistId) =>
        _playlists[key].FirstOrDefault(p => p.Id == playlistId) ?? throw new ProviderException("This playlist doesn't exist.");

    private void Save() => File.WriteAllText(_path, JsonSerializer.Serialize(_playlists));
}
