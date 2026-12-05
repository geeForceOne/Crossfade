using System.Diagnostics;
using System.Net;
using System.Text;
using Microsoft.Extensions.Logging;

namespace Crossfade.Core.Providers;

// Logs every request to a music service: method, address (secrets removed), status and duration.
// Who asked for it (a link's sync, a page) comes from the logging scope around the call. Refusals
// are logged with their body, and a 429 also with Retry-After and the other response headers,
// because that's what tells how long a service wants Crossfade to wait.
public sealed class ProviderHttpLog(ILogger<ProviderHttpLog> logger) : DelegatingHandler(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(10) })
{
    private const int MaxBody = 1000;

    // Query parameters whose values never go into the log.
    private static readonly HashSet<string> Secret = new(StringComparer.OrdinalIgnoreCase)
    {
        "key", "access_token", "refresh_token", "id_token", "token", "code", "client_secret", "client_id", "state", "password",
    };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var url = Redact(request.RequestUri);
        var clock = Stopwatch.StartNew();
        HttpResponseMessage response;
        try
        {
            response = await base.SendAsync(request, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            logger.LogInformation("{Method} {Url} canceled after {Ms} ms", request.Method, url, clock.ElapsedMilliseconds);
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning("{Method} {Url} failed after {Ms} ms: {Error}", request.Method, url, clock.ElapsedMilliseconds, ex.Message);
            throw;
        }

        var status = (int)response.StatusCode;
        var ms = clock.ElapsedMilliseconds;
        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            logger.LogWarning("{Method} {Url} → 429 Too Many Requests in {Ms} ms. Retry-After: {RetryAfter}.\nHeaders: {Headers}\nBody: {Body}",
                request.Method, url, ms, RetryAfterText(response), Headers(response), await BodyAsync(response, ct));
        }
        else if (status >= 400)
        {
            logger.LogWarning("{Method} {Url} → {Status} {Reason} in {Ms} ms.\nBody: {Body}",
                request.Method, url, status, response.ReasonPhrase, ms, await BodyAsync(response, ct));
        }
        else
        {
            logger.LogInformation("{Method} {Url} → {Status} in {Ms} ms", request.Method, url, status, ms);
        }
        return response;
    }

    // The address without secrets: "api.spotify.com/v1/search?q=…&type=track" (query values of
    // secret parameters replaced by "…").
    public static string Redact(Uri? uri)
    {
        if (uri is null) return "";
        var text = uri.Host + uri.AbsolutePath;
        if (uri.Query.Length <= 1) return text;
        var parts = uri.Query[1..].Split('&').Select(p =>
        {
            var eq = p.IndexOf('=');
            var name = eq < 0 ? p : p[..eq];
            return Secret.Contains(Uri.UnescapeDataString(name)) ? name + "=…" : Uri.UnescapeDataString(p.Replace('+', ' '));
        });
        return text + "?" + string.Join("&", parts);
    }

    // "3600 s (until 08:36:41 UTC)", or "none".
    public static string RetryAfterText(HttpResponseMessage response)
    {
        var header = response.Headers.RetryAfter;
        if (header?.Delta is { } delta)
            return $"{delta.TotalSeconds:0} s (until {DateTime.UtcNow + delta:HH:mm:ss} UTC)";
        if (header?.Date is { } date)
            return $"until {date.UtcDateTime:yyyy-MM-dd HH:mm:ss} UTC";
        return "none";
    }

    private static string Headers(HttpResponseMessage response)
    {
        var sb = new StringBuilder();
        foreach (var (name, values) in response.Headers.Concat(response.Content.Headers))
        {
            if (name.Equals("Set-Cookie", StringComparison.OrdinalIgnoreCase)) continue;
            if (sb.Length > 0) sb.Append("; ");
            sb.Append(name).Append(": ").Append(string.Join(", ", values));
        }
        return sb.ToString();
    }

    // Buffered, so whoever called still reads the whole body.
    private static async Task<string> BodyAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            await response.Content.LoadIntoBufferAsync(ct);
            var body = (await response.Content.ReadAsStringAsync(ct)).Trim();
            if (body.Length == 0) return "(empty)";
            return body.Length > MaxBody ? body[..MaxBody] + "…" : body;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            return "(unreadable: " + ex.Message + ")";
        }
    }
}
