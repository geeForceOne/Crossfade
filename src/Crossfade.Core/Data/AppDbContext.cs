using Crossfade.Core.Models;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Crossfade.Core.Data;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : IdentityDbContext<AppUser>(options)
{
    public DbSet<UserSettings> UserSettings => Set<UserSettings>();
    public DbSet<ProviderApp> ProviderApps => Set<ProviderApp>();
    public DbSet<ProviderConnection> Connections => Set<ProviderConnection>();
    public DbSet<PlaylistLink> Links => Set<PlaylistLink>();
    public DbSet<LinkSide> LinkSides => Set<LinkSide>();
    public DbSet<Song> Songs => Set<Song>();
    public DbSet<SongItem> SongItems => Set<SongItem>();
    public DbSet<SyncEvent> SyncEvents => Set<SyncEvent>();
    public DbSet<QuotaUsage> QuotaUsage => Set<QuotaUsage>();
    public DbSet<Notice> Notices => Set<Notice>();
    public DbSet<EmailSettings> EmailSettings => Set<EmailSettings>();
    public DbSet<SiteSettings> SiteSettings => Set<SiteSettings>();
    public DbSet<AccountRequest> AccountRequests => Set<AccountRequest>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);

        b.Entity<UserSettings>(e =>
        {
            e.HasKey(x => x.UserId);
            e.HasOne<AppUser>().WithOne().HasForeignKey<UserSettings>(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Language).HasMaxLength(8);
            e.Property(x => x.RegionFormat).HasMaxLength(16);
            e.Property(x => x.TimeZone).HasMaxLength(64);
            e.HasIndex(x => x.HomepageTokenHash);
        });

        b.Entity<ProviderApp>(e =>
        {
            e.HasKey(x => x.ProviderKey);
            e.Property(x => x.ProviderKey).HasMaxLength(32);
            e.Property(x => x.ClientId).HasMaxLength(256);
        });

        b.Entity<ProviderConnection>(e =>
        {
            e.HasOne<AppUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.ProviderKey).HasMaxLength(32);
            e.Property(x => x.ExternalId).HasMaxLength(128);
            e.Property(x => x.AccountName).HasMaxLength(200);
            e.Property(x => x.LastError).HasMaxLength(SyncEvent.MaxDetailLength);
            // Several accounts per service (YouTube brand accounts), each once.
            e.HasIndex(x => new { x.UserId, x.ProviderKey, x.ExternalId }).IsUnique();
        });

        b.Entity<PlaylistLink>(e =>
        {
            e.HasOne<AppUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Name).HasMaxLength(PlaylistLink.MaxNameLength);
            e.Property(x => x.LastError).HasMaxLength(SyncEvent.MaxDetailLength);
            e.HasIndex(x => x.UserId);
            e.HasIndex(x => x.NextCheckAt);
        });

        b.Entity<LinkSide>(e =>
        {
            e.HasOne(x => x.Link).WithMany(l => l.Sides).HasForeignKey(x => x.LinkId).OnDelete(DeleteBehavior.Cascade);
            // A connection can't be removed while a link uses it (the UI says so).
            e.HasOne(x => x.Connection).WithMany().HasForeignKey(x => x.ConnectionId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.ProviderKey).HasMaxLength(32);
            e.Property(x => x.PlaylistId).HasMaxLength(128);
            e.Property(x => x.PlaylistName).HasMaxLength(300);
            e.Property(x => x.PlaylistUrl).HasMaxLength(500);
            e.Property(x => x.ChangeToken).HasMaxLength(200);
        });

        b.Entity<Song>(e =>
        {
            e.HasOne(x => x.Link).WithMany(l => l.Songs).HasForeignKey(x => x.LinkId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Title).HasMaxLength(Song.MaxTextLength);
            e.Property(x => x.Artist).HasMaxLength(Song.MaxTextLength);
            e.Property(x => x.Album).HasMaxLength(Song.MaxTextLength);
            e.Property(x => x.Isrc).HasMaxLength(16);
            e.HasIndex(x => new { x.LinkId, x.State });
        });

        b.Entity<SongItem>(e =>
        {
            e.HasOne(x => x.Song).WithMany(s => s.Items).HasForeignKey(x => x.SongId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<LinkSide>().WithMany().HasForeignKey(x => x.SideId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.TrackId).HasMaxLength(128);
            e.Property(x => x.ItemId).HasMaxLength(128);
            e.Property(x => x.Title).HasMaxLength(Song.MaxTextLength);
            e.Property(x => x.Artist).HasMaxLength(Song.MaxTextLength);
            e.HasIndex(x => new { x.SongId, x.SideId }).IsUnique();
            e.HasIndex(x => new { x.SideId, x.TrackId });
        });

        b.Entity<SyncEvent>(e =>
        {
            e.HasOne<PlaylistLink>().WithMany().HasForeignKey(x => x.LinkId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.SongTitle).HasMaxLength(Song.MaxTextLength);
            e.Property(x => x.SongArtist).HasMaxLength(Song.MaxTextLength);
            e.Property(x => x.Detail).HasMaxLength(SyncEvent.MaxDetailLength);
            e.HasIndex(x => new { x.LinkId, x.At });
        });

        b.Entity<QuotaUsage>(e =>
        {
            e.Property(x => x.ProviderKey).HasMaxLength(32);
            e.HasIndex(x => new { x.ProviderKey, x.Day }).IsUnique();
        });

        b.Entity<Notice>(e =>
        {
            e.HasOne<AppUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Detail).HasMaxLength(SyncEvent.MaxDetailLength);
            e.HasIndex(x => x.UserId);
        });

        b.Entity<SiteSettings>(e => e.Property(x => x.Id).ValueGeneratedNever());

        b.Entity<AccountRequest>(e =>
        {
            e.Property(x => x.Email).HasMaxLength(AccountRequest.MaxEmailLength);
            e.Property(x => x.Name).HasMaxLength(AppUser.MaxDisplayNameLength);
            e.Property(x => x.Message).HasMaxLength(AccountRequest.MaxMessageLength);
        });
    }
}
