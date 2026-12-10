using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory.Data.Migrations
{
    /// <inheritdoc />
    public partial class ScanHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ScanAttempts",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ComputerId = table.Column<int>(type: "INTEGER", nullable: false),
                    StartedUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    FinishedUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Success = table.Column<bool>(type: "INTEGER", nullable: false),
                    Failure = table.Column<int>(type: "INTEGER", nullable: true),
                    Address = table.Column<string>(type: "TEXT", maxLength: 45, nullable: true),
                    AnsweringName = table.Column<string>(type: "TEXT", maxLength: 253, nullable: true),
                    Error = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: true),
                    JobId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ScanAttempts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ScanAttempts_Computers_ComputerId",
                        column: x => x.ComputerId,
                        principalTable: "Computers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ScanAttempts_ComputerId_FinishedUtc",
                table: "ScanAttempts",
                columns: new[] { "ComputerId", "FinishedUtc" });

            // Der Verlauf beginnt nicht leer: mit dem letzten erfolgreichen Scan und einem danach gescheiterten, soweit
            // dessen Zeit bekannt ist (ältere Fehler haben keine).
            migrationBuilder.Sql("""
                INSERT INTO ScanAttempts (ComputerId, FinishedUtc, Success)
                SELECT Id, LastScanUtc, 1 FROM Computers WHERE LastScanUtc IS NOT NULL;
                """);
            migrationBuilder.Sql("""
                INSERT INTO ScanAttempts (ComputerId, FinishedUtc, Success, Failure, Address, AnsweringName, Error)
                SELECT Id, LastScanAttemptUtc, 0, LastScanFailure, LastScanFailureAddress, LastScanFailureName, substr(LastScanError, 1, 2000)
                FROM Computers
                WHERE LastScanError IS NOT NULL AND LastScanAttemptUtc IS NOT NULL AND (LastScanUtc IS NULL OR LastScanAttemptUtc > LastScanUtc);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ScanAttempts");
        }
    }
}
