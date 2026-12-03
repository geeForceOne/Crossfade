using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Crossfade.Core.Data.Migrations;

/// <inheritdoc />
public partial class _20261203100420_InitialCreate : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "AccountRequests",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                Email = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                Name = table.Column<string>(type: "TEXT", maxLength: 80, nullable: false),
                Message = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AccountRequests", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "AspNetRoles",
            columns: table => new
            {
                Id = table.Column<string>(type: "TEXT", nullable: false),
                Name = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true),
                NormalizedName = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true),
                ConcurrencyStamp = table.Column<string>(type: "TEXT", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AspNetRoles", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "AspNetUsers",
            columns: table => new
            {
                Id = table.Column<string>(type: "TEXT", nullable: false),
                DisplayName = table.Column<string>(type: "TEXT", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                LastActiveAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                SeenVersion = table.Column<string>(type: "TEXT", nullable: true),
                NotifyInviteAccepted = table.Column<bool>(type: "INTEGER", nullable: false),
                NotifyAccountRequests = table.Column<bool>(type: "INTEGER", nullable: false),
                UserName = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true),
                NormalizedUserName = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true),
                Email = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true),
                NormalizedEmail = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true),
                EmailConfirmed = table.Column<bool>(type: "INTEGER", nullable: false),
                PasswordHash = table.Column<string>(type: "TEXT", nullable: true),
                SecurityStamp = table.Column<string>(type: "TEXT", nullable: true),
                ConcurrencyStamp = table.Column<string>(type: "TEXT", nullable: true),
                PhoneNumber = table.Column<string>(type: "TEXT", nullable: true),
                PhoneNumberConfirmed = table.Column<bool>(type: "INTEGER", nullable: false),
                TwoFactorEnabled = table.Column<bool>(type: "INTEGER", nullable: false),
                LockoutEnd = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                LockoutEnabled = table.Column<bool>(type: "INTEGER", nullable: false),
                AccessFailedCount = table.Column<int>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AspNetUsers", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "EmailSettings",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                Host = table.Column<string>(type: "TEXT", nullable: true),
                Port = table.Column<int>(type: "INTEGER", nullable: false),
                Security = table.Column<int>(type: "INTEGER", nullable: false),
                UserName = table.Column<string>(type: "TEXT", nullable: true),
                PasswordProtected = table.Column<string>(type: "TEXT", nullable: true),
                From = table.Column<string>(type: "TEXT", nullable: true),
                FromName = table.Column<string>(type: "TEXT", nullable: true),
                PublicUrl = table.Column<string>(type: "TEXT", nullable: true),
                UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_EmailSettings", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "ProviderApps",
            columns: table => new
            {
                ProviderKey = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                ClientId = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true),
                ClientSecretProtected = table.Column<string>(type: "TEXT", nullable: true),
                UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProviderApps", x => x.ProviderKey);
            });

        migrationBuilder.CreateTable(
            name: "QuotaUsage",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                ProviderKey = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                Day = table.Column<DateOnly>(type: "TEXT", nullable: false),
                Units = table.Column<int>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_QuotaUsage", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "SiteSettings",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false),
                AllowAccountRequests = table.Column<bool>(type: "INTEGER", nullable: false),
                SyncMinutes = table.Column<int>(type: "INTEGER", nullable: false),
                AutoBackups = table.Column<bool>(type: "INTEGER", nullable: false),
                BackupTime = table.Column<TimeOnly>(type: "TEXT", nullable: false),
                BackupKeep = table.Column<int>(type: "INTEGER", nullable: false),
                BackupTimeZone = table.Column<string>(type: "TEXT", nullable: false),
                LastAutoBackupAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                LastAutoBackupError = table.Column<string>(type: "TEXT", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SiteSettings", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "AspNetRoleClaims",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                RoleId = table.Column<string>(type: "TEXT", nullable: false),
                ClaimType = table.Column<string>(type: "TEXT", nullable: true),
                ClaimValue = table.Column<string>(type: "TEXT", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AspNetRoleClaims", x => x.Id);
                table.ForeignKey(
                    name: "FK_AspNetRoleClaims_AspNetRoles_RoleId",
                    column: x => x.RoleId,
                    principalTable: "AspNetRoles",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "AspNetUserClaims",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                UserId = table.Column<string>(type: "TEXT", nullable: false),
                ClaimType = table.Column<string>(type: "TEXT", nullable: true),
                ClaimValue = table.Column<string>(type: "TEXT", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AspNetUserClaims", x => x.Id);
                table.ForeignKey(
                    name: "FK_AspNetUserClaims_AspNetUsers_UserId",
                    column: x => x.UserId,
                    principalTable: "AspNetUsers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "AspNetUserLogins",
            columns: table => new
            {
                LoginProvider = table.Column<string>(type: "TEXT", nullable: false),
                ProviderKey = table.Column<string>(type: "TEXT", nullable: false),
                ProviderDisplayName = table.Column<string>(type: "TEXT", nullable: true),
                UserId = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AspNetUserLogins", x => new { x.LoginProvider, x.ProviderKey });
                table.ForeignKey(
                    name: "FK_AspNetUserLogins_AspNetUsers_UserId",
                    column: x => x.UserId,
                    principalTable: "AspNetUsers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "AspNetUserRoles",
            columns: table => new
            {
                UserId = table.Column<string>(type: "TEXT", nullable: false),
                RoleId = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AspNetUserRoles", x => new { x.UserId, x.RoleId });
                table.ForeignKey(
                    name: "FK_AspNetUserRoles_AspNetRoles_RoleId",
                    column: x => x.RoleId,
                    principalTable: "AspNetRoles",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_AspNetUserRoles_AspNetUsers_UserId",
                    column: x => x.UserId,
                    principalTable: "AspNetUsers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "AspNetUserTokens",
            columns: table => new
            {
                UserId = table.Column<string>(type: "TEXT", nullable: false),
                LoginProvider = table.Column<string>(type: "TEXT", nullable: false),
                Name = table.Column<string>(type: "TEXT", nullable: false),
                Value = table.Column<string>(type: "TEXT", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AspNetUserTokens", x => new { x.UserId, x.LoginProvider, x.Name });
                table.ForeignKey(
                    name: "FK_AspNetUserTokens_AspNetUsers_UserId",
                    column: x => x.UserId,
                    principalTable: "AspNetUsers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "Connections",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                UserId = table.Column<string>(type: "TEXT", nullable: false),
                ProviderKey = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                ExternalId = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                AccountName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                AccessTokenProtected = table.Column<string>(type: "TEXT", nullable: true),
                RefreshTokenProtected = table.Column<string>(type: "TEXT", nullable: true),
                AccessTokenExpiresAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                Status = table.Column<int>(type: "INTEGER", nullable: false),
                LastError = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                AlertSent = table.Column<bool>(type: "INTEGER", nullable: false),
                ConnectedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Connections", x => x.Id);
                table.ForeignKey(
                    name: "FK_Connections_AspNetUsers_UserId",
                    column: x => x.UserId,
                    principalTable: "AspNetUsers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "Links",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                UserId = table.Column<string>(type: "TEXT", nullable: false),
                Name = table.Column<string>(type: "TEXT", maxLength: 120, nullable: false),
                State = table.Column<int>(type: "INTEGER", nullable: false),
                Paused = table.Column<bool>(type: "INTEGER", nullable: false),
                SortOrder = table.Column<int>(type: "INTEGER", nullable: false),
                LastCheckedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                LastSyncedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                NextCheckAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                ForceSync = table.Column<bool>(type: "INTEGER", nullable: false),
                FailureCount = table.Column<int>(type: "INTEGER", nullable: false),
                LastError = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                AlertSent = table.Column<bool>(type: "INTEGER", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Links", x => x.Id);
                table.ForeignKey(
                    name: "FK_Links_AspNetUsers_UserId",
                    column: x => x.UserId,
                    principalTable: "AspNetUsers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "Notices",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                UserId = table.Column<string>(type: "TEXT", nullable: false),
                Kind = table.Column<int>(type: "INTEGER", nullable: false),
                ConnectionId = table.Column<int>(type: "INTEGER", nullable: true),
                LinkId = table.Column<int>(type: "INTEGER", nullable: true),
                Detail = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Notices", x => x.Id);
                table.ForeignKey(
                    name: "FK_Notices_AspNetUsers_UserId",
                    column: x => x.UserId,
                    principalTable: "AspNetUsers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "UserSettings",
            columns: table => new
            {
                UserId = table.Column<string>(type: "TEXT", nullable: false),
                Theme = table.Column<int>(type: "INTEGER", nullable: false),
                Language = table.Column<string>(type: "TEXT", maxLength: 8, nullable: false),
                RegionFormat = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                TimeZone = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                EmailAlerts = table.Column<bool>(type: "INTEGER", nullable: false),
                HomepageTokenHash = table.Column<string>(type: "TEXT", nullable: true),
                HomepageTokenCreatedAt = table.Column<DateTime>(type: "TEXT", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_UserSettings", x => x.UserId);
                table.ForeignKey(
                    name: "FK_UserSettings_AspNetUsers_UserId",
                    column: x => x.UserId,
                    principalTable: "AspNetUsers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "LinkSides",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                LinkId = table.Column<int>(type: "INTEGER", nullable: false),
                Position = table.Column<int>(type: "INTEGER", nullable: false),
                ConnectionId = table.Column<int>(type: "INTEGER", nullable: false),
                ProviderKey = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                PlaylistId = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                PlaylistName = table.Column<string>(type: "TEXT", maxLength: 300, nullable: false),
                PlaylistUrl = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                ChangeToken = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                LastReadAt = table.Column<DateTime>(type: "TEXT", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_LinkSides", x => x.Id);
                table.ForeignKey(
                    name: "FK_LinkSides_Connections_ConnectionId",
                    column: x => x.ConnectionId,
                    principalTable: "Connections",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_LinkSides_Links_LinkId",
                    column: x => x.LinkId,
                    principalTable: "Links",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "Songs",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                LinkId = table.Column<int>(type: "INTEGER", nullable: false),
                Title = table.Column<string>(type: "TEXT", maxLength: 300, nullable: false),
                Artist = table.Column<string>(type: "TEXT", maxLength: 300, nullable: false),
                Album = table.Column<string>(type: "TEXT", maxLength: 300, nullable: true),
                DurationMs = table.Column<int>(type: "INTEGER", nullable: true),
                Isrc = table.Column<string>(type: "TEXT", maxLength: 16, nullable: true),
                OriginSideId = table.Column<int>(type: "INTEGER", nullable: false),
                State = table.Column<int>(type: "INTEGER", nullable: false),
                RemovedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                RemovedOnSideId = table.Column<int>(type: "INTEGER", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Songs", x => x.Id);
                table.ForeignKey(
                    name: "FK_Songs_Links_LinkId",
                    column: x => x.LinkId,
                    principalTable: "Links",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "SyncEvents",
            columns: table => new
            {
                Id = table.Column<long>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                LinkId = table.Column<int>(type: "INTEGER", nullable: false),
                At = table.Column<DateTime>(type: "TEXT", nullable: false),
                Kind = table.Column<int>(type: "INTEGER", nullable: false),
                SideId = table.Column<int>(type: "INTEGER", nullable: true),
                SongId = table.Column<int>(type: "INTEGER", nullable: true),
                SongTitle = table.Column<string>(type: "TEXT", maxLength: 300, nullable: true),
                SongArtist = table.Column<string>(type: "TEXT", maxLength: 300, nullable: true),
                Confidence = table.Column<int>(type: "INTEGER", nullable: true),
                Count = table.Column<int>(type: "INTEGER", nullable: false),
                Detail = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SyncEvents", x => x.Id);
                table.ForeignKey(
                    name: "FK_SyncEvents_Links_LinkId",
                    column: x => x.LinkId,
                    principalTable: "Links",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "SongItems",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                SongId = table.Column<int>(type: "INTEGER", nullable: false),
                SideId = table.Column<int>(type: "INTEGER", nullable: false),
                TrackId = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                ItemId = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                Title = table.Column<string>(type: "TEXT", maxLength: 300, nullable: true),
                Artist = table.Column<string>(type: "TEXT", maxLength: 300, nullable: true),
                Present = table.Column<bool>(type: "INTEGER", nullable: false),
                Match = table.Column<int>(type: "INTEGER", nullable: false),
                Confidence = table.Column<int>(type: "INTEGER", nullable: false),
                RetryAfter = table.Column<DateTime>(type: "TEXT", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SongItems", x => x.Id);
                table.ForeignKey(
                    name: "FK_SongItems_LinkSides_SideId",
                    column: x => x.SideId,
                    principalTable: "LinkSides",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_SongItems_Songs_SongId",
                    column: x => x.SongId,
                    principalTable: "Songs",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_AspNetRoleClaims_RoleId",
            table: "AspNetRoleClaims",
            column: "RoleId");

        migrationBuilder.CreateIndex(
            name: "RoleNameIndex",
            table: "AspNetRoles",
            column: "NormalizedName",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_AspNetUserClaims_UserId",
            table: "AspNetUserClaims",
            column: "UserId");

        migrationBuilder.CreateIndex(
            name: "IX_AspNetUserLogins_UserId",
            table: "AspNetUserLogins",
            column: "UserId");

        migrationBuilder.CreateIndex(
            name: "IX_AspNetUserRoles_RoleId",
            table: "AspNetUserRoles",
            column: "RoleId");

        migrationBuilder.CreateIndex(
            name: "EmailIndex",
            table: "AspNetUsers",
            column: "NormalizedEmail");

        migrationBuilder.CreateIndex(
            name: "UserNameIndex",
            table: "AspNetUsers",
            column: "NormalizedUserName",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Connections_UserId_ProviderKey",
            table: "Connections",
            columns: new[] { "UserId", "ProviderKey" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Links_NextCheckAt",
            table: "Links",
            column: "NextCheckAt");

        migrationBuilder.CreateIndex(
            name: "IX_Links_UserId",
            table: "Links",
            column: "UserId");

        migrationBuilder.CreateIndex(
            name: "IX_LinkSides_ConnectionId",
            table: "LinkSides",
            column: "ConnectionId");

        migrationBuilder.CreateIndex(
            name: "IX_LinkSides_LinkId",
            table: "LinkSides",
            column: "LinkId");

        migrationBuilder.CreateIndex(
            name: "IX_Notices_UserId",
            table: "Notices",
            column: "UserId");

        migrationBuilder.CreateIndex(
            name: "IX_QuotaUsage_ProviderKey_Day",
            table: "QuotaUsage",
            columns: new[] { "ProviderKey", "Day" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_SongItems_SideId_TrackId",
            table: "SongItems",
            columns: new[] { "SideId", "TrackId" });

        migrationBuilder.CreateIndex(
            name: "IX_SongItems_SongId_SideId",
            table: "SongItems",
            columns: new[] { "SongId", "SideId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Songs_LinkId_State",
            table: "Songs",
            columns: new[] { "LinkId", "State" });

        migrationBuilder.CreateIndex(
            name: "IX_SyncEvents_LinkId_At",
            table: "SyncEvents",
            columns: new[] { "LinkId", "At" });

        migrationBuilder.CreateIndex(
            name: "IX_UserSettings_HomepageTokenHash",
            table: "UserSettings",
            column: "HomepageTokenHash");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "AccountRequests");

        migrationBuilder.DropTable(
            name: "AspNetRoleClaims");

        migrationBuilder.DropTable(
            name: "AspNetUserClaims");

        migrationBuilder.DropTable(
            name: "AspNetUserLogins");

        migrationBuilder.DropTable(
            name: "AspNetUserRoles");

        migrationBuilder.DropTable(
            name: "AspNetUserTokens");

        migrationBuilder.DropTable(
            name: "EmailSettings");

        migrationBuilder.DropTable(
            name: "Notices");

        migrationBuilder.DropTable(
            name: "ProviderApps");

        migrationBuilder.DropTable(
            name: "QuotaUsage");

        migrationBuilder.DropTable(
            name: "SiteSettings");

        migrationBuilder.DropTable(
            name: "SongItems");

        migrationBuilder.DropTable(
            name: "SyncEvents");

        migrationBuilder.DropTable(
            name: "UserSettings");

        migrationBuilder.DropTable(
            name: "AspNetRoles");

        migrationBuilder.DropTable(
            name: "LinkSides");

        migrationBuilder.DropTable(
            name: "Songs");

        migrationBuilder.DropTable(
            name: "Connections");

        migrationBuilder.DropTable(
            name: "Links");

        migrationBuilder.DropTable(
            name: "AspNetUsers");
    }
}
