using Crossfade.Core.Email;

namespace Crossfade.Web.Services;

// The address a music service sends the user back to after signing in. It must match exactly what
// is registered with the service, so it comes from the app address in Admin settings when one is
// set (e.g. http://127.0.0.1:8340 or https://music.example.com), otherwise from the address the
// app was opened with.
public static class ConnectRedirect
{
    public static async Task<string> ForAsync(EmailSettingsService mail, HttpContext http, string provider) =>
        For((await mail.GetAsync(http.RequestAborted)).PublicUrl, $"{http.Request.Scheme}://{http.Request.Host}/", provider);

    public static string For(string? publicUrl, string baseUri, string provider)
    {
        var root = string.IsNullOrWhiteSpace(publicUrl) ? baseUri : publicUrl.Trim();
        return root.TrimEnd('/') + $"/connect/{provider}/callback";
    }
}
