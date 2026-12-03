using System.Globalization;
using System.Text.Json;

namespace Crossfade.Core.Localization;

// Translations, keyed by the English text. English needs no file; another language is a
// Localization/<code>.json file (embedded as Crossfade.<code>.json) that maps each English text to
// its translation, and is offered as soon as that file exists. Crossfade ships in English only;
// texts still go through T[...] everywhere so a language can be added without touching pages.
public static class L
{
    public const string English = "en";

    private static readonly Lazy<IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> Translations = new(Load);

    // English first, then every language with a translation file.
    public static IReadOnlyList<string> Languages => [English, .. Translations.Value.Keys.Order(StringComparer.Ordinal)];

    public static string Normalize(string? language)
    {
        var code = (language ?? "").Split('-')[0].ToLowerInvariant();
        return Translations.Value.ContainsKey(code) ? code : English;
    }

    public static string Text(string language, string english) =>
        Translations.Value.TryGetValue(Normalize(language), out var texts) && texts.TryGetValue(english, out var translated) ? translated : english;

    // The language's own name, e.g. "Deutsch".
    public static string NativeName(string language) => CultureInfo.GetCultureInfo(language).NativeName;

    private static IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Load()
    {
        var result = new Dictionary<string, IReadOnlyDictionary<string, string>>();
        var assembly = typeof(L).Assembly;
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith("Crossfade.", StringComparison.Ordinal) && n.EndsWith(".json", StringComparison.Ordinal)))
        {
            var code = name["Crossfade.".Length..^".json".Length];
            using var stream = assembly.GetManifestResourceStream(name)!;
            result[code] = JsonSerializer.Deserialize<Dictionary<string, string>>(stream) ?? [];
        }
        return result;
    }
}

// Texts for one person: their language for words, their region format for numbers and dates.
// Without arguments it follows the current request's cultures, which is what pages use;
// background jobs (emails) pass the recipient's settings.
public sealed class Texts(string? language = null, CultureInfo? format = null)
{
    public string Language => language ?? L.Normalize(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName);
    public CultureInfo Format => format ?? CultureInfo.CurrentCulture;

    public string this[string english] => L.Text(Language, english);

    public string this[string english, params object?[] args] => string.Format(Format, L.Text(Language, english), args);

    // one/many are English texts with {0} for the count, e.g. "{0} song" / "{0} songs".
    public string Plural(int count, string one, string many) =>
        string.Format(Format, L.Text(Language, count == 1 ? one : many), count);
}
