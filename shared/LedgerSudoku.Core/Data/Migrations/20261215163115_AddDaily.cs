using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LedgerSudoku.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddDaily : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "DailyPuzzles",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PuzzleDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Difficulty = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    Clues = table.Column<string>(type: "char(81)", unicode: false, fixedLength: true, maxLength: 81, nullable: false),
                    Solution = table.Column<string>(type: "char(81)", unicode: false, fixedLength: true, maxLength: 81, nullable: false),
                    ClueCount = table.Column<int>(type: "int", nullable: false),
                    BlobArchivePath = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DailyPuzzles", x => x.Id);
                    table.CheckConstraint("CK_DailyPuzzles_ClueCount", "[ClueCount] >= 17 AND [ClueCount] <= 81");
                    table.CheckConstraint("CK_DailyPuzzles_Clues", "[Clues] COLLATE Latin1_General_BIN NOT LIKE '%[^0-9]%'");
                    table.CheckConstraint("CK_DailyPuzzles_Difficulty", "[Difficulty] IN ('Easy', 'Medium', 'Hard', 'Expert', 'Master')");
                    table.CheckConstraint("CK_DailyPuzzles_Id_NotEmpty", "[Id] <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("CK_DailyPuzzles_Solution", "[Solution] COLLATE Latin1_General_BIN NOT LIKE '%[^1-9]%'");
                });

            migrationBuilder.CreateTable(
                name: "DailyAttempts",
                columns: table => new
                {
                    DailyPuzzleId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserOid = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    StartedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    SubmittedGameId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RejectedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DailyAttempts", x => new { x.DailyPuzzleId, x.UserOid });
                    table.ForeignKey(
                        name: "FK_DailyAttempts_DailyPuzzles_DailyPuzzleId",
                        column: x => x.DailyPuzzleId,
                        principalTable: "DailyPuzzles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_DailyAttempts_Users_UserOid",
                        column: x => x.UserOid,
                        principalTable: "Users",
                        principalColumn: "Oid",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "DailyScores",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    GameId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DailyPuzzleId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserOid = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    ServerElapsedSeconds = table.Column<int>(type: "int", nullable: false),
                    ClientSeconds = table.Column<int>(type: "int", nullable: false),
                    SubmittedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    VerifiedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DailyScores", x => x.Id);
                    table.CheckConstraint("CK_DailyScores_ClientSeconds", "[ClientSeconds] >= 0 AND [ClientSeconds] <= 604800");
                    table.CheckConstraint("CK_DailyScores_GameId_NotEmpty", "[GameId] <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("CK_DailyScores_Id_NotEmpty", "[Id] <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("CK_DailyScores_ServerElapsedSeconds", "[ServerElapsedSeconds] >= 0 AND [ServerElapsedSeconds] <= 86400");
                    table.ForeignKey(
                        name: "FK_DailyScores_DailyPuzzles_DailyPuzzleId",
                        column: x => x.DailyPuzzleId,
                        principalTable: "DailyPuzzles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_DailyScores_Users_UserOid",
                        column: x => x.UserOid,
                        principalTable: "Users",
                        principalColumn: "Oid",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Games_DailyPuzzleId",
                table: "Games",
                column: "DailyPuzzleId");

            migrationBuilder.CreateIndex(
                name: "IX_DailyAttempts_UserOid",
                table: "DailyAttempts",
                column: "UserOid");

            migrationBuilder.CreateIndex(
                name: "UX_DailyPuzzles_PuzzleDate",
                table: "DailyPuzzles",
                column: "PuzzleDate",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DailyScores_Leaderboard",
                table: "DailyScores",
                columns: new[] { "DailyPuzzleId", "ServerElapsedSeconds", "SubmittedAtUtc" })
                .Annotation("SqlServer:Include", new[] { "UserOid" });

            migrationBuilder.CreateIndex(
                name: "IX_DailyScores_UserOid",
                table: "DailyScores",
                column: "UserOid");

            migrationBuilder.CreateIndex(
                name: "UX_DailyScores_DailyPuzzleId_UserOid",
                table: "DailyScores",
                columns: new[] { "DailyPuzzleId", "UserOid" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_DailyScores_GameId",
                table: "DailyScores",
                column: "GameId",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Games_DailyPuzzles_DailyPuzzleId",
                table: "Games",
                column: "DailyPuzzleId",
                principalTable: "DailyPuzzles",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Games_DailyPuzzles_DailyPuzzleId",
                table: "Games");

            migrationBuilder.DropTable(
                name: "DailyAttempts");

            migrationBuilder.DropTable(
                name: "DailyScores");

            migrationBuilder.DropTable(
                name: "DailyPuzzles");

            migrationBuilder.DropIndex(
                name: "IX_Games_DailyPuzzleId",
                table: "Games");
        }
    }
}
