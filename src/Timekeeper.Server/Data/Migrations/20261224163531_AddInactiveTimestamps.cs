using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Timekeeper.Server.Data.Migrations;

/// <inheritdoc />
public partial class _20261224163531_AddInactiveTimestamps : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "IsInactive",
            table: "Entries",
            type: "INTEGER",
            nullable: false,
            defaultValue: false);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "IsInactive",
            table: "Entries");
    }
}
