using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Crossfade.Core.Data.Migrations;

/// <inheritdoc />
public partial class _20261203115241_SongItemReplace : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "Replace",
            table: "SongItems",
            type: "INTEGER",
            nullable: false,
            defaultValue: false);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "Replace",
            table: "SongItems");
    }
}
