using Crossfade.Web.Components.Shared;

namespace Crossfade.Web.Services;

// The layout's shared dialogs, cascaded to every page so each one can await a confirmation or
// show a toast without declaring its own modal markup.
public sealed class AppUi
{
    public ConfirmDialog Confirm { get; internal set; } = default!;
    public PromptDialog Prompt { get; internal set; } = default!;
    public Toast Toast { get; internal set; } = default!;

    // The link list in the sidebar; pages refresh it after a change to links.
    public LinksNav? LinksNav { get; internal set; }

    public Task RefreshLinksAsync() => LinksNav?.RefreshAsync() ?? Task.CompletedTask;
}
