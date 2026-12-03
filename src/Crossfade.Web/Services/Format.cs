using System.Globalization;
using Crossfade.Core.Localization;

namespace Crossfade.Web.Services;

// Numbers and dates the way the person's region format writes them (the request's culture).
public static class Format
{
    private static CultureInfo C => CultureInfo.CurrentCulture;

    public static string Number(int value) => value.ToString("N0", C);

    public static string Date(DateOnly date) => date.ToString("d", C);

    public static string Date(DateTime utc, string timeZone) => Regions.LocalNow(utc, timeZone).ToString("d", C);

    public static string DateTime(DateTime utc, string timeZone) => Regions.LocalNow(utc, timeZone).ToString("g", C);

    public static string Time(DateTime utc, string timeZone) => Regions.LocalNow(utc, timeZone).ToString("t", C);

    public static string Time(TimeOnly time) => time.ToString("t", C);

    // "14:05" today, "Tue 14:05" this week, otherwise the date and time.
    public static string When(DateTime utc, string timeZone)
    {
        var local = Regions.LocalNow(utc, timeZone);
        var today = Regions.LocalToday(System.DateTime.UtcNow, timeZone);
        var day = DateOnly.FromDateTime(local);
        if (day == today) return local.ToString("t", C);
        if (day > today.AddDays(-6)) return CultureInfo.CurrentUICulture.DateTimeFormat.GetAbbreviatedDayName(local.DayOfWeek).TrimEnd('.') + " " + local.ToString("t", C);
        return local.ToString("g", C);
    }

    public static string Ago(Texts t, DateTime utc)
    {
        var span = System.DateTime.UtcNow - utc;
        if (span.TotalMinutes < 1) return t["just now"];
        if (span.TotalHours < 1) return t.Plural((int)span.TotalMinutes, "{0} minute ago", "{0} minutes ago");
        if (span.TotalDays < 1) return t.Plural((int)span.TotalHours, "{0} hour ago", "{0} hours ago");
        if (span.TotalDays < 60) return t.Plural((int)span.TotalDays, "{0} day ago", "{0} days ago");
        return utc.ToString("d", C);
    }

    public static string In(Texts t, DateTime utc)
    {
        var span = utc - System.DateTime.UtcNow;
        if (span.TotalMinutes < 1) return t["in less than a minute"];
        if (span.TotalHours < 1) return t.Plural((int)Math.Ceiling(span.TotalMinutes), "in {0} minute", "in {0} minutes");
        return t.Plural((int)Math.Round(span.TotalHours), "in {0} hour", "in {0} hours");
    }

    // "3:45"
    public static string Duration(int? ms) => ms is { } v ? $"{v / 60000}:{v / 1000 % 60:00}" : "";

    public static string Size(long bytes) =>
        bytes >= 1024 * 1024 ? (bytes / 1024d / 1024d).ToString("0.0", C) + " MB" : Math.Max(1, bytes / 1024).ToString(C) + " KB";
}
