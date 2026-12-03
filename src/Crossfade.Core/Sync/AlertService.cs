using Crossfade.Core.Data;
using Crossfade.Core.Email;
using Crossfade.Core.Localization;
using Crossfade.Core.Models;
using Crossfade.Core.Providers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using static Crossfade.Core.Email.EmailLayout;

namespace Crossfade.Core.Sync;

public sealed record NoticeView(int Id, NoticeKind Kind, int? ConnectionId, int? LinkId, string? Name, string? Detail, DateTime CreatedAt);

// Problems that need the user: a notice on the overview until it's fixed, and one email per
// problem (not per failed sync) when the user's "Email me about problems" is on.
public sealed class AlertService(
    IDbContextFactory<AppDbContext> dbFactory, EmailSender email, EmailSettingsService emailSettings, ProviderRegistry providers,
    ILogger<AlertService> logger)
{
    // Failed syncs in a row before a link counts as failing.
    public const int FailuresBeforeAlert = 5;

    public async Task<IReadOnlyList<NoticeView>> ListAsync(string userId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var notices = await db.Notices.AsNoTracking().Where(n => n.UserId == userId).OrderByDescending(n => n.CreatedAt).ToListAsync(ct);
        var links = await db.Links.AsNoTracking().Where(l => l.UserId == userId).Select(l => new { l.Id, l.Name }).ToListAsync(ct);
        var connections = await db.Connections.AsNoTracking().Where(c => c.UserId == userId).Select(c => new { c.Id, c.ProviderKey, c.AccountName }).ToListAsync(ct);
        // "YouTube Music (Leider Geil Channel)": with several accounts, which one.
        string ConnectionName(int? id) => connections.FirstOrDefault(c => c.Id == id) is { } c
            ? string.IsNullOrEmpty(c.AccountName) ? providers.NameOf(c.ProviderKey) : $"{providers.NameOf(c.ProviderKey)} ({c.AccountName})"
            : "";
        return notices.Select(n => new NoticeView(n.Id, n.Kind, n.ConnectionId, n.LinkId,
                n.Kind == NoticeKind.Reconnect ? ConnectionName(n.ConnectionId) : links.FirstOrDefault(l => l.Id == n.LinkId)?.Name,
                n.Detail, n.CreatedAt))
            .ToList();
    }

    public async Task DismissAsync(string userId, int noticeId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        await db.Notices.Where(n => n.Id == noticeId && n.UserId == userId).ExecuteDeleteAsync(ct);
    }

    public async Task ConnectionBrokenAsync(int connectionId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var c = await db.Connections.FirstOrDefaultAsync(x => x.Id == connectionId, ct);
        if (c is null) return;
        if (!await db.Notices.AnyAsync(n => n.ConnectionId == c.Id && n.Kind == NoticeKind.Reconnect, ct))
            db.Notices.Add(new Notice { UserId = c.UserId, Kind = NoticeKind.Reconnect, ConnectionId = c.Id, Detail = c.LastError });
        await db.SaveChangesAsync(ct);
        if (c.AlertSent) return;

        var provider = providers.NameOf(c.ProviderKey);
        if (await SendAsync(db, c.UserId, (t, name, link) => Build(t,
                t["Connect {0} again", provider],
                t["Hello {0}, {1} no longer accepts Crossfade's sign-in for {2}. Your links with {1} are paused until you connect it again.", name, provider, c.AccountName ?? provider],
                t["Open Services in Crossfade and click “Connect again”."],
                t["Open Services"], link + "services"), ct))
        {
            c.AlertSent = true;
            await db.SaveChangesAsync(ct);
        }
    }

    public async Task ConnectionFixedAsync(int connectionId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        await db.Notices.Where(n => n.ConnectionId == connectionId).ExecuteDeleteAsync(ct);
    }

    public async Task LinkFailingAsync(int linkId, string reason, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var link = await db.Links.FirstOrDefaultAsync(l => l.Id == linkId, ct);
        if (link is null) return;
        var notice = await db.Notices.FirstOrDefaultAsync(n => n.LinkId == linkId && n.Kind == NoticeKind.LinkFailing, ct);
        if (notice is null)
            db.Notices.Add(new Notice { UserId = link.UserId, Kind = NoticeKind.LinkFailing, LinkId = linkId, Detail = reason });
        else
            notice.Detail = reason;
        await db.SaveChangesAsync(ct);
        if (link.AlertSent) return;

        if (await SendAsync(db, link.UserId, (t, name, url) => Build(t,
                t["“{0}” isn't syncing", link.Name],
                t["Hello {0}, the link “{1}” couldn't sync the last few times. The last problem was: {2}", name, link.Name, reason],
                t["Crossfade keeps trying. Open the link to see its history, or pause it."],
                t["Open the link"], url + $"links/{link.Id}"), ct))
        {
            link.AlertSent = true;
            await db.SaveChangesAsync(ct);
        }
    }

    public async Task LinkFixedAsync(int linkId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        await db.Notices.Where(n => n.LinkId == linkId && n.Kind == NoticeKind.LinkFailing).ExecuteDeleteAsync(ct);
    }

    // True when the email went out (or the user doesn't want one, so it counts as done).
    private async Task<bool> SendAsync(AppDbContext db, string userId, Func<Texts, string, string, EmailMessage> build, CancellationToken ct)
    {
        var settings = await db.UserSettings.AsNoTracking().FirstOrDefaultAsync(s => s.UserId == userId, ct);
        if (settings is { EmailAlerts: false })
            return true;
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct);
        var mail = await emailSettings.GetAsync(ct);
        if (user?.Email is null || !mail.IsConfigured)
            return false;
        var t = new Texts(settings?.Language, Regions.Culture(settings?.RegionFormat));
        var link = (mail.PublicUrl ?? "").TrimEnd('/') + "/";
        try
        {
            await email.SendAsync(user.Email, user.ShownName, build(t, user.ShownName, link), null, ct);
            return true;
        }
        catch (EmailException ex)
        {
            logger.LogWarning(ex, "Couldn't send a problem email to user {UserId}", userId);
            return false;
        }
    }

    private static EmailMessage Build(Texts t, string subject, string intro, string action, string button, string link)
    {
        var footer = t["You get this email because “Email me about problems” is on in Crossfade's Settings."];
        var text = $"{intro}\n\n{action}\n\n{link}\n\n{footer}\n";
        var body = Paragraph(intro) + Paragraph(action, marginBottom: 24) + Button(button, link) + Paragraph(footer, muted: true, marginBottom: 0);
        return new EmailMessage(subject, text, Html(subject, body, t.Language));
    }
}
