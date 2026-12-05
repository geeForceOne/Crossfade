using System.Globalization;
using System.Security.Claims;
using Crossfade.Core;
using Crossfade.Core.Backup;
using Crossfade.Core.Email;
using Crossfade.Core.Sync;
using Crossfade.Core.Models;
using Crossfade.Core.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace Crossfade.Web.Services;

public static class Endpoints
{
    public static void MapCrossfadeEndpoints(this IEndpointRouteBuilder endpoints)
    {
        // A form post (with antiforgery) rather than a link, so a stray GET can't sign anyone out.
        endpoints.MapPost("/account/logout", async (SignInManager<AppUser> signInManager) =>
        {
            await signInManager.SignOutAsync();
            return TypedResults.LocalRedirect("~/account/login");
        });

        // Changing the password on the (interactive) Profile page rotates the security stamp, and an
        // interactive page can't set cookies, so it comes through here to get a fresh sign-in cookie.
        // Harmless as a GET: it only re-issues the caller's own cookie.
        endpoints.MapGet("/account/refresh-signin", async (HttpContext http, SignInManager<AppUser> signInManager,
            UserManager<AppUser> userManager, [FromQuery] string? returnUrl) =>
        {
            var user = await userManager.GetUserAsync(http.User);
            if (user is null)
                return Results.LocalRedirect("~/account/login");
            await signInManager.RefreshSignInAsync(user);
            return Results.LocalRedirect(IsLocal(returnUrl) ? returnUrl! : "~/profile");
        }).RequireAuthorization();

        // Connecting a music service: off to its sign-in page, and back with a code.
        // ?connection=ID signs in again for that account; without it, another account is added.
        endpoints.MapGet("/connect/{provider}", async (string provider, HttpContext http, ConnectionService connections, EmailSettingsService mail,
            [FromQuery] int? connection) =>
        {
            try
            {
                var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)!;
                var url = await connections.StartConnectAsync(userId, provider, connection, await ConnectRedirect.ForAsync(mail, http, provider), http.RequestAborted);
                return Results.Redirect(url);
            }
            catch (NotFoundException)
            {
                return Results.LocalRedirect("~/services");
            }
            catch (Exception ex) when (ex is InputException or InvalidOperationException)
            {
                return Results.LocalRedirect("~/services?error=" + Uri.EscapeDataString(ex is InputException ie ? string.Format(CultureInfo.InvariantCulture, ie.Message, ie.Args) : ex.Message));
            }
        }).RequireAuthorization();

        endpoints.MapGet("/connect/{provider}/callback", async (string provider, HttpContext http, ConnectionService connections, EmailSettingsService mail,
            [FromQuery] string? code, [FromQuery] string? state, [FromQuery] string? error) =>
        {
            try
            {
                var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)!;
                var key = await connections.CompleteConnectAsync(userId, code, state, error, await ConnectRedirect.ForAsync(mail, http, provider), http.RequestAborted);
                return Results.LocalRedirect("~/services?connected=" + Uri.EscapeDataString(key));
            }
            catch (Exception ex) when (ex is InputException or InvalidOperationException or NotFoundException or Core.Providers.ProviderException or Core.Providers.ProviderAuthException)
            {
                return Results.LocalRedirect("~/services?error=" + Uri.EscapeDataString(ex is InputException ie ? string.Format(CultureInfo.InvariantCulture, ie.Message, ie.Args) : ex.Message));
            }
        }).RequireAuthorization();

        // For a gethomepage.dev "customapi" widget: the person's links and today's activity, for
        // the person whose token is in the X-API-Key header.
        endpoints.MapGet("/api/homepage", async (HttpContext http, SettingsService settings, LinkService links) =>
        {
            var userId = await settings.FindUserByHomepageTokenAsync(http.Request.Headers["X-API-Key"].FirstOrDefault(), http.RequestAborted);
            if (userId is null)
                return Results.Unauthorized();
            var s = await settings.GetAsync(userId, http.RequestAborted);
            var stats = await links.HomepageAsync(userId, s.TimeZone, http.RequestAborted);
            return Results.Json(new
            {
                links = stats.Links,
                active = stats.Active,
                problems = stats.Problems,
                songs = stats.Songs,
                addedToday = stats.AddedToday,
                removedToday = stats.RemovedToday,
                lastSync = stats.LastSyncedAt is { } at ? DateTime.SpecifyKind(at, DateTimeKind.Utc).ToString("o", CultureInfo.InvariantCulture) : null,
            });
        });

        // Downloads a stored backup; admins only.
        endpoints.MapGet("/admin/backups/file/{name}", (string name, BackupService backups) =>
            backups.PathOf(name) is { } path
                ? Results.File(path, "application/zip", name)
                : Results.NotFound())
            .RequireAuthorization(p => p.RequireRole(Roles.Admin));

        // Downloads one day's log file; admins only.
        endpoints.MapGet("/admin/logs/file/{name}", (string name, StoragePaths paths) =>
            Crossfade.Core.Logging.LogFiles.PathOf(paths.LogsPath, name) is { } path
                ? Results.Stream(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete), "text/plain; charset=utf-8", name)
                : Results.NotFound())
            .RequireAuthorization(p => p.RequireRole(Roles.Admin));
    }

    private static bool IsLocal(string? url) =>
        !string.IsNullOrEmpty(url) && url.StartsWith('/') && !url.StartsWith("//") && !url.StartsWith("/\\");
}
