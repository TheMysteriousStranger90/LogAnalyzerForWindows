using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LogAnalyzerForWindows.Migrations
{
    /// <inheritdoc />
    public partial class AddLogEntryRecordIdAndLogName : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "LogName",
                table: "LogEntries",
                type: "TEXT",
                maxLength: 256,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "RecordId",
                table: "LogEntries",
                type: "INTEGER",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "LogName",
                table: "LogEntries");

            migrationBuilder.DropColumn(
                name: "RecordId",
                table: "LogEntries");
        }
    }
}
