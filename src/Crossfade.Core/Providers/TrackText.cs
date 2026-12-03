using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Crossfade.Core.Providers;

// Song titles and artists as different services write them, made comparable.
public static partial class TrackText
{
    // Title and artist of a YouTube video. Auto-generated "Artist - Topic" channels carry the
    // artist in the channel name and the plain song title; music videos usually read
    // "Artist - Title (Official Video)" on the artist's own channel ("ArtistVEVO").
    public static (string Title, string Artist) FromYouTube(string videoTitle, string channel)
    {
        var title = videoTitle.Trim();
        var artist = TopicSuffix().Replace(channel.Trim(), "");
        artist = VevoSuffix().Replace(artist, "");
        if (TopicSuffix().IsMatch(channel))
            return (title, artist);

        var dash = DashSplit().Match(title);
        if (dash.Success)
            return (CleanVideoTitle(dash.Groups["title"].Value), dash.Groups["artist"].Value.Trim());
        return (CleanVideoTitle(title), artist);
    }

    // "Song (Official Music Video) [HD]" -> "Song"
    public static string CleanVideoTitle(string title) => Spaces().Replace(VideoNoise().Replace(title, ""), " ").Trim();

    // The song as a label delivered it to YouTube, from the video's description:
    //   Provided to YouTube by Some Label
    //
    //   I'm Going Home (1995 Version) · Marvin Gaye
    //
    //   The Album
    // Null for any other description.
    public static (string Title, string Artist, string? Album)? FromYouTubeDescription(string? description)
    {
        if (string.IsNullOrEmpty(description) || !description.Contains("Provided to YouTube by", StringComparison.Ordinal))
            return null;
        var lines = description.Split('\n').Select(l => l.Trim()).ToList();
        var at = lines.FindIndex(l => l.Contains(" · ", StringComparison.Ordinal));
        if (at < 0) return null;
        var parts = lines[at].Split(" · ", StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) return null;
        var album = lines.Skip(at + 1).FirstOrDefault(l => l.Length > 0);
        if (album is not null && (album.StartsWith('℗') || album.StartsWith('©') || album.StartsWith("Released on", StringComparison.Ordinal)))
            album = null;
        return (parts[0], string.Join(", ", parts.Skip(1)), album);
    }

    // "Song - 1995 Remaster (With Intro)" -> ("Song", "1995 Remaster With Intro"): the song's name, and
    // the version part, which services write differently ("(1995 Version)" on one, "- 1995 The
    // Master Version" on the other). A trailing " - …" or "(…)" counts only when it says so ("Mix",
    // "Live", "Version", "Remastered", …), so "Song - Part 2" and "Song (Pt. 2)" keep theirs.
    public static (string Name, string Version) SplitTitle(string title)
    {
        var name = Featuring().Replace(CleanVideoTitle(title), "").Trim();
        var parts = new List<string>();
        while (TrailingPart().Match(name) is { Success: true } m)
        {
            var part = m.Groups["part"].Value.Trim();
            var rest = name[..m.Index].TrimEnd();
            if (rest.Length == 0 || !VersionPart().IsMatch(part))
                break;
            parts.Insert(0, part);
            name = rest;
        }
        return (name, string.Join(" ", parts));
    }

    // Lower case, no accents, no punctuation, only the song's name (no "(feat. …)", no version part).
    public static string NormalizeTitle(string title) => Normalize(SplitTitle(title).Name);

    // The whole title, version part included, for "written the same" (no featured artists or
    // video noise, which say nothing about the recording).
    public static string TitleKey(string title) => Normalize(Featuring().Replace(CleanVideoTitle(title), ""));

    public static string Normalize(string text)
    {
        var decomposed = text.ToLowerInvariant().Replace("&", " and ").Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            var category = CharUnicodeInfo.GetUnicodeCategory(c);
            if (category == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(char.IsLetterOrDigit(c) ? c : ' ');
        }
        return Spaces().Replace(sb.ToString(), " ").Trim();
    }

    // The artists of "A, B & C feat. D" one by one, normalized.
    public static IReadOnlyList<string> Artists(string artist) =>
        ArtistSplit().Split(artist).Select(Normalize).Where(a => a.Length > 0).Distinct().ToList();

    // Words that mark a different recording of the same song.
    public static IReadOnlySet<string> VersionWords(string title)
    {
        var words = Normalize(title).Split(' ');
        return words.Where(w => VersionMarkers.Contains(w)).ToHashSet();
    }

    private static readonly HashSet<string> VersionMarkers =
        ["live", "remix", "acoustic", "instrumental", "karaoke", "cover", "demo", "edit", "mix", "unplugged", "orchestral", "piano", "slowed", "reverb", "sped", "nightcore", "extended"];

    [GeneratedRegex(@"\s*-\s*Topic$", RegexOptions.IgnoreCase)]
    private static partial Regex TopicSuffix();

    [GeneratedRegex(@"VEVO$", RegexOptions.IgnoreCase)]
    private static partial Regex VevoSuffix();

    [GeneratedRegex(@"^(?<artist>[^-–—]+?)\s+[-–—]\s+(?<title>.+)$")]
    private static partial Regex DashSplit();

    [GeneratedRegex(@"[\(\[](?:[^\)\]]*\b(?:official|video|audio|lyrics?|lyric video|visuali[sz]er|hd|hq|4k|mv|m/v|clip officiel)\b[^\)\]]*)[\)\]]", RegexOptions.IgnoreCase)]
    private static partial Regex VideoNoise();

    // "(feat. X)", "[with X]" anywhere, or a bare "feat. X" to the end; never a plain "with" in a
    // title ("Stay With Me").
    [GeneratedRegex(@"\s*[\(\[]\s*(?:feat|ft|featuring|with)\b\.?[^\)\]]*[\)\]]|\s+(?:feat|ft|featuring)\.?\s.*$", RegexOptions.IgnoreCase)]
    private static partial Regex Featuring();

    [GeneratedRegex(@"(?:\s+[-–—]\s+(?<part>[^-–—()\[\]]+)|\s*[\(\[](?<part>[^()\[\]]+)[\)\]])\s*$")]
    private static partial Regex TrailingPart();

    [GeneratedRegex(@"\b(?:version|mix|remix|edit|re-?master(?:ed)?|live|mono|stereo|single|album|radio|extended|acoustic|instrumental|demo|take|session|bonus|deluxe|original|dub|rework|cut|intro|outro|reprise|unplugged|a\s?cappella|acapella|orchestral|anniversary|explicit|clean|from|soundtrack|ost)\b", RegexOptions.IgnoreCase)]
    private static partial Regex VersionPart();

    [GeneratedRegex(@"\s*(?:,|&|\band\b|\bx\b|\bfeat\.?|\bft\.?|\bfeaturing\b|\bwith\b|/)\s*", RegexOptions.IgnoreCase)]
    private static partial Regex ArtistSplit();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
