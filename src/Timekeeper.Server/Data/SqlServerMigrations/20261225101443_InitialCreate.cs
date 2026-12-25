using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Timekeeper.Server.Data.SqlServerMigrations;

/// <inheritdoc />
public partial class _20261225101443_InitialCreate : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Entries",
            columns: table => new
            {
                UserId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Kind = table.Column<int>(type: "int", nullable: false),
                Date = table.Column<DateOnly>(type: "date", nullable: false),
                TimestampTicks = table.Column<long>(type: "bigint", nullable: true),
                TimestampOffsetMinutes = table.Column<int>(type: "int", nullable: true),
                DurationMinutes = table.Column<int>(type: "int", nullable: true),
                Note = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                ModifiedAtTicks = table.Column<long>(type: "bigint", nullable: false),
                IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                IsInactive = table.Column<bool>(type: "bit", nullable: false),
                Revision = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Entries", x => new { x.UserId, x.Id });
            });

        migrationBuilder.CreateTable(
            name: "Users",
            columns: table => new
            {
                UserId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                DatasetId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                LastRevision = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Users", x => x.UserId);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Entries_UserId_Revision",
            table: "Entries",
            columns: new[] { "UserId", "Revision" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "Entries");

        migrationBuilder.DropTable(
            name: "Users");
    }
}
