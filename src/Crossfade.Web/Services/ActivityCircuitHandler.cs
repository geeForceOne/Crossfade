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
        using var scope = logger.BeginScope(_scope ??= new PageScope(this));
        await next(context);
    };

    private PageScope? _scope;

    // Read when a line is written, not when the interaction starts: a click on a link navigates
    // during the interaction, and the lines after it belong to the new page.
    private sealed class PageScope(ActivityCircuitHandler owner)
    {
        public override string ToString() => $"page /{owner.PagePath()} · user {owner._userId ?? "?"}";
    }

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
