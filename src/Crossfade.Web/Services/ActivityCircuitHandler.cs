using System.Security.Claims;
using Crossfade.Core.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server.Circuits;

namespace Crossfade.Web.Services;

// Marks the signed-in person as active whenever their browser talks to the app (clicks, typing,
// navigation). UserActivityService throttles the database writes; the write itself runs in the
// background so it never delays the interaction.
// Everything an interaction causes is logged with the page and the user's id ("page links/new ·
// user 3f2…"), so a request to a music service shows which page made it.
public sealed class ActivityCircuitHandler(
    AuthenticationStateProvider auth, UserActivityService activity, NavigationManager nav, ILogger<ActivityCircuitHandler> logger) : CircuitHandler
{
    private string? _userId;

    public override Func<CircuitInboundActivityContext, Task> CreateInboundActivityHandler(
        Func<CircuitInboundActivityContext, Task> next) => async context =>
    {
        _ = RecordAsync();
        using var scope = logger.BeginScope("page /{Page} · user {UserId}", PagePath(), _userId ?? "?");
        await next(context);
    };

    private string PagePath()
    {
        try
        {
            var path = nav.ToBaseRelativePath(nav.Uri);
            var query = path.IndexOfAny(['?', '#']);
            return query >= 0 ? path[..query] : path;
        }
        catch (InvalidOperationException)
        {
            // Not initialized yet (the circuit is starting).
            return "?";
        }
    }

    private async Task RecordAsync()
    {
        try
        {
            var state = await auth.GetAuthenticationStateAsync();
            if (state.User.FindFirstValue(ClaimTypes.NameIdentifier) is { Length: > 0 } userId)
            {
                _userId = userId;
                await activity.RecordActivityAsync(userId);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Couldn't record user activity");
        }
    }
}
