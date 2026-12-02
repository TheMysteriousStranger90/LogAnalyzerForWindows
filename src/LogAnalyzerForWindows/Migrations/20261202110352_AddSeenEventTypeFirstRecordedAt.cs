using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LogAnalyzerForWindows.Migrations
{
    /// <inheritdoc />
    public partial class AddSeenEventTypeFirstRecordedAt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "FirstRecordedAt",
                table: "SeenEventTypes",
                type: "TEXT",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            // Kinds of events recorded before this column existed: when their earliest stored entry was written.
            // Without stored entries (none yet: the table is new) the default stays, i.e. "long ago", never "new".
            migrationBuilder.Sql(
                """
                UPDATE "SeenEventTypes"
                SET "FirstRecordedAt" = (
                    SELECT MIN(e."CreatedAt") FROM "LogEntries" AS e WHERE e."Fingerprint" = "SeenEventTypes"."Fingerprint")
                WHERE EXISTS (SELECT 1 FROM "LogEntries" AS e WHERE e."Fingerprint" = "SeenEventTypes"."Fingerprint");
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "FirstRecordedAt",
                table: "SeenEventTypes");
        }
    }
}
