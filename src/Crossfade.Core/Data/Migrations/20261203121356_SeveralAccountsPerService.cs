using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Crossfade.Core.Data.Migrations;

/// <inheritdoc />
public partial class _20261203121356_SeveralAccountsPerService : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_Connections_UserId_ProviderKey",
            table: "Connections");

        migrationBuilder.CreateIndex(
            name: "IX_Connections_UserId_ProviderKey_ExternalId",
            table: "Connections",
            columns: new[] { "UserId", "ProviderKey", "ExternalId" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_Connections_UserId_ProviderKey_ExternalId",
            table: "Connections");

        migrationBuilder.CreateIndex(
            name: "IX_Connections_UserId_ProviderKey",
            table: "Connections",
            columns: new[] { "UserId", "ProviderKey" },
            unique: true);
    }
}
