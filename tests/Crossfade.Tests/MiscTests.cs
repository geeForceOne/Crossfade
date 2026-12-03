using System.Text.RegularExpressions;
using Crossfade.Core.Backup;
using Crossfade.Core.Localization;
using Crossfade.Core.Sync;
using Crossfade.Core.Providers;

namespace Crossfade.Tests;

public class MiscTests
{
    [Fact]
    public void BackupEncryptionRoundTrips()
    {
        var data = System.Text.Encoding.UTF8.GetBytes("playlists");
        var encrypted = BackupCrypto.Encrypt(data, "secret");
        Assert.True(BackupCrypto.IsEncrypted(encrypted));
        Assert.Equal(data, BackupCrypto.Decrypt(encrypted, "secret"));
        Assert.Throws<Crossfade.Core.InputException>(() => BackupCrypto.Decrypt(encrypted, "wrong"));
    }

    // Only English ships, so every browser gets the English UI, but its region format.
    [Fact]
    public void BrowserLanguageMapsToSettings()
    {
        Assert.Equal(("en", "de-CH"), Regions.FromBrowser("de-CH"));
        Assert.Equal(("en", "de-DE"), Regions.FromBrowser("de"));
        Assert.Equal(("en", "en-GB"), Regions.FromBrowser("en-GB"));
        Assert.Equal(("en", "fr-CH"), Regions.FromBrowser("fr-CH"));
    }

    [Fact]
    public void ZurichIsAlwaysOffered()
    {
        Assert.Contains("Europe/Zurich", Regions.TimeZoneIds);
        Assert.Contains("America/Los_Angeles", Regions.TimeZoneIds);
    }

    [Fact]
    public void YouTubeChecksStayWithinTheQuota()
    {
        var yt = new YouTubeMusicProvider(new HttpClient());
        var spotify = new SpotifyProvider(new HttpClient());
        Assert.Equal(1, QuotaService.CheckMinutes(yt, 2, 1));
        Assert.Equal(3, QuotaService.CheckMinutes(yt, 6, 1));
        Assert.Equal(5, QuotaService.CheckMinutes(yt, 2, 5));
        Assert.Equal(1, QuotaService.CheckMinutes(spotify, 50, 1));
    }

    // Each translation file (Localization/<code>.json) must cover every text the code shows.
    // Crossfade ships in English only, so this checks nothing until a language is added.
    [Fact]
    public void EveryTranslationCoversEveryText()
    {
        var languages = L.Languages.Where(l => l != L.English).ToList();
        if (languages.Count == 0) return;
        var src = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../src"));
        const string str = "\"((?:[^\"\\\\]|\\\\.)*)\"";
        var patterns = new[]
        {
            new Regex(@"\b[Tt]\[\s*" + str),
            new Regex(@"\b[Tt]\.Plural\([^,]+,\s*" + str + @"\s*,\s*" + str),
            new Regex(@"(?:InputException|NotFoundException)\(\s*" + str),
        };
        var keys = new SortedSet<string>();
        foreach (var file in Directory.EnumerateFiles(src, "*.*", SearchOption.AllDirectories)
                     .Where(f => (f.EndsWith(".cs") || f.EndsWith(".razor")) && !f.Contains("obj") && !f.Contains("bin") && !f.Contains("Migrations")))
        {
            var text = File.ReadAllText(file);
            foreach (var p in patterns)
                foreach (Match m in p.Matches(text))
                    foreach (var g in m.Groups.Cast<Group>().Skip(1).Where(g => g.Success && g.Value.Length > 0))
                        keys.Add(Regex.Unescape(g.Value));
        }
        foreach (var language in languages)
            Assert.Empty(keys.Where(k => L.Text(language, k) == k && k.Any(char.IsLetter)).Take(20));
    }
}
