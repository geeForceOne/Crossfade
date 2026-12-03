using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Crossfade.Core.Providers;

// Small helpers shared by the providers: JSON requests, OAuth token calls and error messages.
internal static class ProviderHttp
{
    public static HttpRequestMessage Json(HttpMethod method, string url, object? body = null)
    {
        var request = new HttpRequestMessage(method, url);
        if (body is not null)
            request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        return request;
    }

    // The response as JSON; a refusal becomes a ProviderException with the provider's own message.
    public static async Task<JsonNode> ReadAsync(HttpResponseMessage response, CancellationToken ct, bool allowNotFound = false)
    {
        using (response)
        {
            var text = await response.Content.ReadAsStringAsync(ct);
            if (allowNotFound && response.StatusCode == HttpStatusCode.NotFound)
                return new JsonObject();
            if (!response.IsSuccessStatusCode)
                throw new ProviderException(ErrorText(response.StatusCode, text));
            return string.IsNullOrWhiteSpace(text) ? new JsonObject() : JsonNode.Parse(text) ?? new JsonObject();
        }
    }

    public static async Task EnsureAsync(HttpResponseMessage response, CancellationToken ct, bool allowNotFound = false)
    {
        using (response)
        {
            if (response.IsSuccessStatusCode || (allowNotFound && response.StatusCode == HttpStatusCode.NotFound))
                return;
            throw new ProviderException(ErrorText(response.StatusCode, await response.Content.ReadAsStringAsync(ct)));
        }
    }

    // "403: The request cannot be completed because you have exceeded your quota." from the error
    // shapes Spotify and Google use.
    public static string ErrorText(HttpStatusCode status, string body)
    {
        string? message = null;
        try
        {
            var node = JsonNode.Parse(body);
            var error = node?["error"];
            message = error switch
            {
                JsonObject o => o["message"]?.GetValue<string>(),
                JsonValue v => node?["error_description"]?.GetValue<string>() ?? v.GetValue<string>(),
                _ => null,
            };
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
        }
        message ??= body.Length > 200 ? body[..200] : body;
        return $"{(int)status}: {(string.IsNullOrWhiteSpace(message) ? status.ToString() : message.Trim())}";
    }

    // The reason code in a Google error ("quotaExceeded", "playlistItemsNotAccessible"...).
    public static string? GoogleReason(string body)
    {
        try
        {
            return JsonNode.Parse(body)?["error"]?["errors"]?[0]?["reason"]?.GetValue<string>();
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    // An OAuth 2 token request (authorization code or refresh). invalid_grant means the refresh
    // token is no longer accepted.
    public static async Task<OAuthTokens> TokenAsync(
        HttpClient http, string url, OAuthApp app, IDictionary<string, string> form, bool basicAuth, string? keepRefreshToken, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        var fields = new Dictionary<string, string>(form);
        if (basicAuth)
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic",
                Convert.ToBase64String(Encoding.UTF8.GetBytes($"{app.ClientId}:{app.ClientSecret}")));
        else
        {
            fields["client_id"] = app.ClientId;
            fields["client_secret"] = app.ClientSecret;
        }
        request.Content = new FormUrlEncodedContent(fields);
        using var response = await http.SendAsync(request, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
        {
            var error = TryString(text, "error");
            if (error is "invalid_grant" or "invalid_client" or "unauthorized_client")
                throw new ProviderAuthException(ErrorText(response.StatusCode, text));
            throw new ProviderException(ErrorText(response.StatusCode, text));
        }
        var node = JsonNode.Parse(text)!;
        var access = node["access_token"]?.GetValue<string>() ?? throw new ProviderException("The sign-in answer had no access token.");
        var refresh = node["refresh_token"]?.GetValue<string>() ?? keepRefreshToken;
        var seconds = node["expires_in"]?.GetValue<int>() ?? 3600;
        return new OAuthTokens(access, refresh, DateTime.UtcNow.AddSeconds(seconds));
    }

    private static string? TryString(string json, string key)
    {
        try
        {
            return JsonNode.Parse(json)?[key]?.GetValue<string>();
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    public static string? Str(this JsonNode? node, string key) =>
        node?[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    public static int? Int(this JsonNode? node, string key) =>
        node?[key] is JsonValue v && v.TryGetValue<int>(out var i) ? i
        : node?[key] is JsonValue s && s.TryGetValue<string>(out var text) && int.TryParse(text, out var parsed) ? parsed
        : null;

    public static IEnumerable<JsonNode> Items(this JsonNode? node, string key) =>
        node?[key] is JsonArray a ? a.OfType<JsonNode>() : [];

    public static string Query(string value) => Uri.EscapeDataString(value);
}
