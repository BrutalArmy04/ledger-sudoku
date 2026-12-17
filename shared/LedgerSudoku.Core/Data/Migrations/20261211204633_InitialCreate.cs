using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LedgerSudoku.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Users",
                columns: table => new
                {
                    Oid = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    DisplayName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    LastSeenAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Users", x => x.Oid);
                });

            migrationBuilder.CreateTable(
                name: "Games",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserOid = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Difficulty = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    Result = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    StartedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    FinishedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Seconds = table.Column<int>(type: "int", nullable: false),
                    Mistakes = table.Column<int>(type: "int", nullable: false),
                    HintsUsed = table.Column<int>(type: "int", nullable: false),
                    DailyPuzzleId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ReceivedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Games", x => x.Id);
                    table.CheckConstraint("CK_Games_Difficulty", "[Difficulty] IN ('Easy', 'Medium', 'Hard', 'Expert', 'Master')");
                    table.CheckConstraint("CK_Games_FinishedAtUtc", "[FinishedAtUtc] >= [StartedAtUtc]");
                    table.CheckConstraint("CK_Games_HintsUsed", "[HintsUsed] >= 0 AND [HintsUsed] <= 81");
                    table.CheckConstraint("CK_Games_Id_NotEmpty", "[Id] <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("CK_Games_Mistakes", "[Mistakes] >= 0 AND [Mistakes] <= 10000");
                    table.CheckConstraint("CK_Games_Result", "[Result] IN ('Won', 'Abandoned')");
                    table.CheckConstraint("CK_Games_Seconds", "[Seconds] >= 0 AND [Seconds] <= 604800");
                    table.ForeignKey(
                        name: "FK_Games_Users_UserOid",
                        column: x => x.UserOid,
                        principalTable: "Users",
                        principalColumn: "Oid",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Games_UserOid_FinishedAtUtc",
                table: "Games",
                columns: new[] { "UserOid", "FinishedAtUtc", "Id" },
                descending: new[] { false, true, true });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Games");

            migrationBuilder.DropTable(
                name: "Users");
        }
    }
}
