using System.Net;
using System.Net.Http.Headers;
using Crossfade.Core.Logging;
using Crossfade.Core.Providers;
using Crossfade.Core.Sync;
using Microsoft.Extensions.Logging;

namespace Crossfade.Tests;

public class LoggingTests
{
    private static readonly DateTime At = new(2026, 12, 5, 7, 36, 41, 123, DateTimeKind.Utc);

    [Fact]
    public void LogLinesRoundTrip()
    {
        var entries = new[]
        {
            new LogEntry(At, LogLevel.Warning, "ProviderHttpLog", "link 2 · Spotify connection 1", "GET api.spotify.com/v1/me → 429\nBody: {}", null),
            new LogEntry(At.AddSeconds(1), LogLevel.Error, "Scheduler", "", "Scheduled job failed", "System.Exception: boom\n   at X.Y()"),
            new LogEntry(At.AddSeconds(2), LogLevel.Information, "SyncEngine", "link 2", "Checked\tin 12 ms", null),
        };
        var text = string.Concat(entries.Select(LogFiles.Format));
        var parsed = LogFiles.Parse(text.Split('\n'));

        Assert.Equal(3, parsed.Count);
        Assert.Equal(At, parsed[0].AtUtc);
        Assert.Equal(LogLevel.Warning, parsed[0].Level);
        Assert.Equal("link 2 · Spotify connection 1", parsed[0].Context);
        Assert.Equal("GET api.spotify.com/v1/me → 429", parsed[0].Message);
        Assert.Equal("Body: {}", parsed[0].Exception);
        Assert.Equal("Scheduled job failed", parsed[1].Message);
        Assert.Equal("System.Exception: boom\n   at X.Y()", parsed[1].Exception);
        Assert.Equal("Checked in 12 ms", parsed[2].Message);
        Assert.Null(parsed[2].Exception);
    }

    [Fact]
    public void AspNetScopesAreTrimmed()
    {
        var line = LogFiles.Format(new LogEntry(At, LogLevel.Information, "X",
            "SpanId:1, TraceId:2, ParentId:0 · ConnectionId:abc · RequestPath:/connect/spotify/callback RequestId:abc:1 · Spotify connection 1", "m", null));
        Assert.Contains("\trequest /connect/spotify/callback · Spotify connection 1\t", line);

        var blazor = LogFiles.Format(new LogEntry(At, LogLevel.Information, "X",
            "RequestPath:/_blazor RequestId:abc:2 · TransportConnectionId:xyz · page /links/new · user 1", "m", null));
        Assert.Contains("\tpage /links/new · user 1\t", blazor);
    }

    [Fact]
    public void ShortCategoryKeepsTheClassName()
    {
        Assert.Equal("SyncEngine", LogFiles.ShortCategory("Crossfade.Core.Sync.SyncEngine"));
        Assert.Equal("Program", LogFiles.ShortCategory("Program"));
    }

    [Fact]
    public void OnlyLogFilesCanBeOpened()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            File.WriteAllText(Path.Combine(dir, "crossfade-2026-12-05.log"), "");
            Assert.NotNull(LogFiles.PathOf(dir, "crossfade-2026-12-05.log"));
            Assert.Null(LogFiles.PathOf(dir, "../crossfade-2026-12-05.log"));
            Assert.Null(LogFiles.PathOf(dir, "crossfade.db"));
            Assert.Null(LogFiles.PathOf(dir, "crossfade-2026-12-06.log"));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void OldLogFilesAreDeleted()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            foreach (var day in new[] { "2026-11-20", "2026-11-21", "2026-11-22", "2026-12-05" })
                File.WriteAllText(Path.Combine(dir, LogFiles.NameOf(day)), "");
            LogFiles.DeleteOld(dir, At);
            Assert.Equal(["2026-12-05", "2026-11-22"], LogFiles.List(dir).Select(f => f.Day.ToString("yyyy-MM-dd")));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task FileLoggerWritesEntriesWithScopes()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            using (var provider = new FileLoggerProvider(dir, () => At))
            {
                var logger = provider.CreateLogger("Crossfade.Core.Sync.SyncEngine");
                using (logger.BeginScope("link {LinkId}", 7))
                    logger.LogInformation("Checked in {Ms} ms", 12);
            }
            var entry = Assert.Single(await LogFiles.ReadAsync(dir, "crossfade-2026-12-05.log"));
            Assert.Equal("SyncEngine", entry.Source);
            Assert.Equal("link 7", entry.Context);
            Assert.Equal("Checked in 12 ms", entry.Message);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task A429IsLoggedWithRetryAfterAndTheBodyStaysReadable()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            string body;
            using (var provider = new FileLoggerProvider(dir, () => At))
            using (var factory = LoggerFactory.Create(b => b.AddProvider(provider)))
            {
                var handler = new ProviderHttpLog(factory.CreateLogger<ProviderHttpLog>()) { InnerHandler = new Stub() };
                using var http = new HttpClient(handler);
                using var response = await http.GetAsync("https://api.spotify.com/v1/me?access_token=invented");
                body = await response.Content.ReadAsStringAsync();
            }
            Assert.Equal("{\"error\":{\"status\":429}}", body);
            var entry = Assert.Single(await LogFiles.ReadAsync(dir, "crossfade-2026-12-05.log"));
            Assert.Equal(LogLevel.Warning, entry.Level);
            Assert.StartsWith("GET api.spotify.com/v1/me?access_token=… → 429 Too Many Requests", entry.Message);
            Assert.Contains("Retry-After: 7200 s", entry.Message);
            Assert.Contains("Body: {\"error\":{\"status\":429}}", entry.Exception);
            Assert.DoesNotContain("invented", entry.Message + entry.Exception);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    private sealed class Stub : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Content = new StringContent("{\"error\":{\"status\":429}}") };
            response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(7200));
            return Task.FromResult(response);
        }
    }

    [Fact]
    public void RequestAddressesLoseTheirSecrets()
    {
        Assert.Equal("api.spotify.com/v1/search?q=track:Blue artist:Nova&type=track&limit=10",
            ProviderHttpLog.Redact(new Uri("https://api.spotify.com/v1/search?q=track%3ABlue+artist%3ANova&type=track&limit=10")));
        Assert.Equal("music.youtube.com/youtubei/v1/search?key=…&prettyPrint=false",
            ProviderHttpLog.Redact(new Uri("https://music.youtube.com/youtubei/v1/search?key=AIzaInvented&prettyPrint=false")));
        Assert.Equal("accounts.example.test/token?code=…&client_secret=…",
            ProviderHttpLog.Redact(new Uri("https://accounts.example.test/token?code=abc&client_secret=xyz")));
    }

    [Fact]
    public void RetryAfterReadsSecondsAndDates()
    {
        using var seconds = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        seconds.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(3600));
        Assert.Equal(TimeSpan.FromHours(1), ConnectionService.RetryAfter(seconds, At));

        using var date = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        var whole = new DateTime(2026, 12, 5, 7, 36, 41, DateTimeKind.Utc); // HTTP dates have whole seconds
        date.Headers.RetryAfter = new RetryConditionHeaderValue(new DateTimeOffset(whole.AddMinutes(10)));
        Assert.Equal(TimeSpan.FromMinutes(10), ConnectionService.RetryAfter(date, whole));

        using var none = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        Assert.Equal(TimeSpan.FromMinutes(1), ConnectionService.RetryAfter(none, At));
    }
}

public class QuotaWaitTests
{
    [Theory]
    [InlineData(0.5, "1 s")]
    [InlineData(45, "45 s")]
    [InlineData(60, "1 min")]
    [InlineData(3599, "1 h")]
    [InlineData(3600, "1 h")]
    [InlineData(12828, "3 h 34 min")]
    public void WaitsAreWrittenAsDurations(double seconds, string text) =>
        Assert.Equal(text, LogText.Duration(TimeSpan.FromSeconds(seconds)));

    [Fact]
    public void AUsedUpQuotaWaitsAtLeastAnHourButLongerWhenAsked()
    {
        Assert.Equal(TimeSpan.FromHours(1), ConnectionService.LimitWait(TimeSpan.FromMinutes(1), quotaUsedUp: true));
        Assert.Equal(TimeSpan.FromSeconds(12828), ConnectionService.LimitWait(TimeSpan.FromSeconds(12828), quotaUsedUp: true));
        Assert.Equal(TimeSpan.FromMinutes(1), ConnectionService.LimitWait(TimeSpan.FromMinutes(1), quotaUsedUp: false));
    }

    [Fact]
    public void AUsedUpQuotaHasItsOwnMessage()
    {
        var ex = new ProviderRateLimitException("Spotify", TimeSpan.FromHours(4), quotaUsedUp: true);
        Assert.Equal("Spotify's quota for this app is used up. Try again in 4 h.", ex.Message);
    }

    [Theory]
    [InlineData(0, 1, 1)]
    [InlineData(1, 1, 2)]
    [InlineData(2, 1, 5)]
    [InlineData(3, 1, 10)]
    [InlineData(4, 1, 15)]
    [InlineData(9, 1, 15)]
    [InlineData(0, 6, 6)]
    [InlineData(4, 20, 20)]
    public void QuietLinksAreCheckedLessOftenUpTo15Minutes(int quietChecks, int intervalMinutes, int expected) =>
        Assert.Equal(TimeSpan.FromMinutes(expected), SyncEngine.NextWait(TimeSpan.FromMinutes(intervalMinutes), quietChecks));
}
