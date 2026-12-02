using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LogAnalyzerForWindows.Migrations
{
    /// <inheritdoc />
    public partial class AddEventDetailsAndSearch : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Computer",
                table: "LogEntries",
                type: "TEXT",
                maxLength: 256,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EventDataJson",
                table: "LogEntries",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Fingerprint",
                table: "LogEntries",
                type: "TEXT",
                maxLength: 16,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "EventTypeStates",
                columns: table => new
                {
                    Fingerprint = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    Mark = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    ChangedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EventTypeStates", x => x.Fingerprint);
                });

            migrationBuilder.CreateTable(
                name: "LogEntryDetails",
                columns: table => new
                {
                    EntryId = table.Column<int>(type: "INTEGER", nullable: false),
                    Xml = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LogEntryDetails", x => x.EntryId);
                    table.ForeignKey(
                        name: "FK_LogEntryDetails_LogEntries_EntryId",
                        column: x => x.EntryId,
                        principalTable: "LogEntries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SeenEventTypes",
                columns: table => new
                {
                    Fingerprint = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    FirstSeen = table.Column<DateTime>(type: "TEXT", nullable: false),
                    LastSeen = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SeenEventTypes", x => x.Fingerprint);
                });

            migrationBuilder.CreateIndex(
                name: "IX_LogEntries_Fingerprint",
                table: "LogEntries",
                column: "Fingerprint");

            migrationBuilder.CreateIndex(
                name: "IX_LogEntries_SessionId_Fingerprint",
                table: "LogEntries",
                columns: new[] { "SessionId", "Fingerprint" });

            migrationBuilder.CreateIndex(
                name: "IX_SeenEventTypes_FirstSeen",
                table: "SeenEventTypes",
                column: "FirstSeen");

            // Full-text index over LogEntries (external content: the text is stored once, in LogEntries).
            // unicode61 folds case for non-ASCII letters too, so Cyrillic messages are searchable.
            // NOTE: a later migration that rebuilds LogEntries (SQLite table rebuild) drops these triggers;
            // such a migration must create them again.
            migrationBuilder.Sql(
                """
                CREATE VIRTUAL TABLE "LogEntriesFts" USING fts5(
                    "Message", "Source", "EventDataJson",
                    content='LogEntries', content_rowid='Id',
                    tokenize='unicode61 remove_diacritics 2');
                """);

            migrationBuilder.Sql(
                """
                CREATE TRIGGER "LogEntries_Fts_Insert" AFTER INSERT ON "LogEntries" BEGIN
                    INSERT INTO "LogEntriesFts"(rowid, "Message", "Source", "EventDataJson")
                    VALUES (new."Id", new."Message", new."Source", new."EventDataJson");
                END;
                """);

            migrationBuilder.Sql(
                """
                CREATE TRIGGER "LogEntries_Fts_Delete" AFTER DELETE ON "LogEntries" BEGIN
                    INSERT INTO "LogEntriesFts"("LogEntriesFts", rowid, "Message", "Source", "EventDataJson")
                    VALUES ('delete', old."Id", old."Message", old."Source", old."EventDataJson");
                END;
                """);

            // Only the indexed columns: filling in fingerprints must not rewrite the index.
            migrationBuilder.Sql(
                """
                CREATE TRIGGER "LogEntries_Fts_Update" AFTER UPDATE OF "Message", "Source", "EventDataJson" ON "LogEntries" BEGIN
                    INSERT INTO "LogEntriesFts"("LogEntriesFts", rowid, "Message", "Source", "EventDataJson")
                    VALUES ('delete', old."Id", old."Message", old."Source", old."EventDataJson");
                    INSERT INTO "LogEntriesFts"(rowid, "Message", "Source", "EventDataJson")
                    VALUES (new."Id", new."Message", new."Source", new."EventDataJson");
                END;
                """);

            // Index the entries stored before this migration.
            migrationBuilder.Sql("""INSERT INTO "LogEntriesFts"("LogEntriesFts") VALUES ('rebuild');""");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The triggers reference EventDataJson, so they go before the column.
            migrationBuilder.Sql("""DROP TRIGGER IF EXISTS "LogEntries_Fts_Update";""");
            migrationBuilder.Sql("""DROP TRIGGER IF EXISTS "LogEntries_Fts_Delete";""");
            migrationBuilder.Sql("""DROP TRIGGER IF EXISTS "LogEntries_Fts_Insert";""");
            migrationBuilder.Sql("""DROP TABLE IF EXISTS "LogEntriesFts";""");

            migrationBuilder.DropTable(
                name: "EventTypeStates");

            migrationBuilder.DropTable(
                name: "LogEntryDetails");

            migrationBuilder.DropTable(
                name: "SeenEventTypes");

            migrationBuilder.DropIndex(
                name: "IX_LogEntries_Fingerprint",
                table: "LogEntries");

            migrationBuilder.DropIndex(
                name: "IX_LogEntries_SessionId_Fingerprint",
                table: "LogEntries");

            migrationBuilder.DropColumn(
                name: "Computer",
                table: "LogEntries");

            migrationBuilder.DropColumn(
                name: "EventDataJson",
                table: "LogEntries");

            migrationBuilder.DropColumn(
                name: "Fingerprint",
                table: "LogEntries");
        }
    }
}
