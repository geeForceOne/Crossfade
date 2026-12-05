using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;

namespace Crossfade.Core.Logging;

public sealed record LogEntry(DateTime AtUtc, LogLevel Level, string Source, string Context, string Message, string? Exception);

public sealed record LogFileInfo(string Name, DateOnly Day, long Size);

// The log file format: one line per entry, tab-separated, readable as plain text:
//   2026-12-05 07:36:41.123  WRN  ConnectionService  link 2 · Spotify connection 1  message
// Further lines of the message and the exception follow, each indented by two spaces.
public static partial class LogFiles
{
    public const int KeepDays = 14;
    private const string Prefix = "crossfade-";
    private const string TimeFormat = "yyyy-MM-dd HH:mm:ss.fff";

    public static string NameOf(string day) => $"{Prefix}{day}.log";

    public static string ShortCategory(string category)
    {
        var generic = category.IndexOf('`');
        if (generic >= 0) category = category[..generic];
        var dot = category.LastIndexOf('.');
        return dot >= 0 ? category[(dot + 1)..] : category;
    }

    public static string Format(LogEntry e)
    {
        var sb = new StringBuilder();
        sb.Append(e.AtUtc.ToString(TimeFormat, CultureInfo.InvariantCulture)).Append('\t')
            .Append(LevelCode(e.Level)).Append('\t')
            .Append(OneLine(e.Source)).Append('\t')
            .Append(OneLine(CleanContext(e.Context))).Append('\t');
        var lines = e.Message.Replace("\r\n", "\n").Split('\n');
        sb.Append(lines[0].Replace('\t', ' ')).Append('\n');
        foreach (var line in lines.Skip(1))
            sb.Append("  ").Append(line).Append('\n');
        if (e.Exception is not null)
            foreach (var line in e.Exception.Replace("\r\n", "\n").Split('\n'))
                sb.Append("  ").Append(line).Append('\n');
        return sb.ToString();
    }

    // The entries of one file in their order. Continuation lines join the entry above; a line that
    // isn't an entry at all (a file edited by hand) becomes one so nothing is hidden.
    public static List<LogEntry> Parse(IEnumerable<string> lines)
    {
        var result = new List<LogEntry>();
        LogEntry? current = null;
        var more = new StringBuilder();
        void Flush()
        {
            if (current is null) return;
            result.Add(more.Length == 0 ? current : current with { Exception = more.ToString().TrimEnd('\n') });
            more.Clear();
            current = null;
        }
        foreach (var line in lines)
        {
            if (line.StartsWith("  ", StringComparison.Ordinal) && current is not null)
            {
                more.Append(line[2..]).Append('\n');
                continue;
            }
            Flush();
            if (line.Length == 0) continue;
            var parts = line.Split('\t', 5);
            current = parts.Length == 5 && DateTime.TryParseExact(parts[0], TimeFormat, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var at)
                ? new LogEntry(at, ParseLevel(parts[1]), parts[2], CleanContext(parts[3]), parts[4], null)
                : new LogEntry(DateTime.MinValue, LogLevel.Information, "", "", line, null);
        }
        Flush();
        return result;
    }

    public static IReadOnlyList<LogFileInfo> List(string directory)
    {
        if (!Directory.Exists(directory)) return [];
        return new DirectoryInfo(directory).GetFiles(Prefix + "*.log")
            .Select(f => DayOf(f.Name) is { } day ? new LogFileInfo(f.Name, day, f.Length) : null)
            .OfType<LogFileInfo>()
            .OrderByDescending(f => f.Day)
            .ToList();
    }

    // The full path of a log file by its name, or null for anything that isn't one (no paths).
    public static string? PathOf(string directory, string name) =>
        DayOf(name) is not null && Path.GetFileName(name) == name && File.Exists(Path.Combine(directory, name)) ? Path.Combine(directory, name) : null;

    public static async Task<List<LogEntry>> ReadAsync(string directory, string name, CancellationToken ct = default)
    {
        if (PathOf(directory, name) is not { } path) return [];
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var lines = new List<string>();
        while (await reader.ReadLineAsync(ct) is { } line)
            lines.Add(line);
        return Parse(lines);
    }

    public static void DeleteOld(string directory, DateTime utcNow)
    {
        var oldest = DateOnly.FromDateTime(utcNow).AddDays(-KeepDays + 1);
        foreach (var f in List(directory).Where(f => f.Day < oldest))
        {
            try { File.Delete(Path.Combine(directory, f.Name)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    public static string LevelCode(LogLevel level) => level switch
    {
        LogLevel.Trace => "TRC",
        LogLevel.Debug => "DBG",
        LogLevel.Information => "INF",
        LogLevel.Warning => "WRN",
        LogLevel.Error => "ERR",
        LogLevel.Critical => "CRT",
        _ => "---",
    };

    private static LogLevel ParseLevel(string code) => code switch
    {
        "TRC" => LogLevel.Trace,
        "DBG" => LogLevel.Debug,
        "WRN" => LogLevel.Warning,
        "ERR" => LogLevel.Error,
        "CRT" => LogLevel.Critical,
        _ => LogLevel.Information,
    };

    // ASP.NET Core adds its own scopes; only the request path is worth keeping.
    internal static string CleanContext(string context) =>
        string.Join(" · ", context.Split(" · ", StringSplitOptions.RemoveEmptyEntries).Select(CleanScope).Where(s => s.Length > 0));

    private static string CleanScope(string scope)
    {
        if (scope.StartsWith("SpanId:", StringComparison.Ordinal) || scope.StartsWith("ConnectionId:", StringComparison.Ordinal)
            || scope.StartsWith("TransportConnectionId:", StringComparison.Ordinal) || scope.StartsWith("request /_blazor", StringComparison.Ordinal))
            return "";
        if (scope.StartsWith("RequestPath:", StringComparison.Ordinal))
        {
            // The Blazor circuit's connection: the page scope says more.
            var path = scope["RequestPath:".Length..].Split(' ')[0];
            return path.StartsWith("/_blazor", StringComparison.Ordinal) ? "" : "request " + path;
        }
        return scope;
    }

    private static string OneLine(string text) => text.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');

    private static DateOnly? DayOf(string name) =>
        FileName().Match(name) is { Success: true } m && DateOnly.TryParseExact(m.Groups[1].Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            ? day : null;

    [GeneratedRegex(@"^crossfade-(\d{4}-\d{2}-\d{2})\.log$")]
    private static partial Regex FileName();
}
