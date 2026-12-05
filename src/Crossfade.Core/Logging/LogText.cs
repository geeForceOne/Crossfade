using System.Globalization;

namespace Crossfade.Core.Logging;

public static class LogText
{
    // A wait as a duration ("45 s", "12 min", "3 h 34 min"). Clock times in UTC would be misread
    // on the Logs page, which shows the local time.
    public static string Duration(TimeSpan span)
    {
        if (span < TimeSpan.Zero) span = TimeSpan.Zero;
        if (span.TotalSeconds < 60) return string.Create(CultureInfo.InvariantCulture, $"{Math.Ceiling(span.TotalSeconds):0} s");
        var minutes = (int)Math.Ceiling(span.TotalMinutes);
        if (minutes < 60) return string.Create(CultureInfo.InvariantCulture, $"{minutes} min");
        return minutes % 60 == 0
            ? string.Create(CultureInfo.InvariantCulture, $"{minutes / 60} h")
            : string.Create(CultureInfo.InvariantCulture, $"{minutes / 60} h {minutes % 60} min");
    }
}
