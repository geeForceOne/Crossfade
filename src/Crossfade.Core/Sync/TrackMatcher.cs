using Crossfade.Core.Providers;

namespace Crossfade.Core.Sync;

// How sure it is that two tracks are the same recording, 0–100. Same ISRC is 100; otherwise
// title, artists, version words ("live", "remix") and length are weighed.
public static class TrackMatcher
{
    // At or above: a match. Below LowConfidence it is shown as a best guess in the history.
    public const int Confident = 80;
    public const int LowConfidence = 60;

    // Below this, two songs already in the playlists are not taken to be the same song.
    public const int SameSong = 85;

    public static int Score(TrackQuery wanted, RemoteTrack candidate)
    {
        if (!string.IsNullOrEmpty(wanted.Isrc) && string.Equals(wanted.Isrc, candidate.Isrc, StringComparison.OrdinalIgnoreCase))
            return 100;

        var title = Similarity(TrackText.NormalizeTitle(wanted.Title), TrackText.NormalizeTitle(candidate.Title));
        var artist = ArtistScore(wanted.Artist, candidate.Artist, candidate.Title);
        var score = title * 0.6 + artist * 0.4;

        // A live version or a remix is a different recording.
        var wantedVersion = TrackText.VersionWords(wanted.Title);
        var candidateVersion = TrackText.VersionWords(candidate.Title);
        if (!wantedVersion.SetEquals(candidateVersion))
            score -= 15;

        if (wanted.DurationMs is { } a && candidate.DurationMs is { } b)
        {
            var diff = Math.Abs(a - b) / 1000.0;
            score += diff <= 3 ? 5 : diff <= 10 ? 0 : diff <= 30 ? -10 : -25;
        }
        return (int)Math.Clamp(Math.Round(score), 0, 99);
    }

    // Name and artists only, ignoring length and version words: high for two versions of one
    // song (the album version and a long remix).
    public static int NameScore(TrackQuery wanted, RemoteTrack candidate) =>
        (int)Math.Round(Similarity(TrackText.NormalizeTitle(wanted.Title), TrackText.NormalizeTitle(candidate.Title)) * 0.6
            + ArtistScore(wanted.Artist, candidate.Artist, candidate.Title) * 0.4);

    // The best candidate and its score, or null when there are none.
    public static (RemoteTrack Track, int Score)? Best(TrackQuery wanted, IEnumerable<RemoteTrack> candidates)
    {
        (RemoteTrack Track, int Score)? best = null;
        var rank = 0;
        foreach (var c in candidates)
        {
            // Ties go to the provider's own ranking.
            var s = Score(wanted, c) - Math.Min(rank++, 5) / 5;
            if (best is null || s > best.Value.Score)
                best = (c, s);
        }
        return best;
    }

    public static TrackQuery Query(RemoteTrack t) => new(t.Title, t.Artist, t.Album, t.DurationMs, t.Isrc);

    private static double ArtistScore(string wanted, string candidate, string candidateTitle)
    {
        var a = TrackText.Artists(wanted);
        var b = TrackText.Artists(candidate);
        if (a.Count == 0 || b.Count == 0)
            return 50;
        // Any shared artist counts fully (one side often lists only the main artist).
        var best = a.Max(x => b.Max(y => Similarity(x, y)));
        if (best < 70)
        {
            // Videos often name the artist only in the title.
            var titleWords = TrackText.Normalize(candidateTitle);
            if (a.Any(x => titleWords.Contains(x, StringComparison.Ordinal)))
                best = Math.Max(best, 85);
        }
        return best;
    }

    // 0–100 from the edit distance, with containment ("song" in "song radio edit") counted high.
    internal static double Similarity(string a, string b)
    {
        if (a.Length == 0 || b.Length == 0) return 0;
        if (a == b) return 100;
        var distance = Levenshtein(a, b);
        var ratio = (1.0 - (double)distance / Math.Max(a.Length, b.Length)) * 100;
        if (a.Contains(b, StringComparison.Ordinal) || b.Contains(a, StringComparison.Ordinal))
            ratio = Math.Max(ratio, 85);
        return ratio;
    }

    private static int Levenshtein(string a, string b)
    {
        var previous = new int[b.Length + 1];
        var current = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++) previous[j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + cost);
            }
            (previous, current) = (current, previous);
        }
        return previous[b.Length];
    }
}
