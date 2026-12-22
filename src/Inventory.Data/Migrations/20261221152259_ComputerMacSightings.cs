using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory.Data.Migrations
{
    /// <inheritdoc />
    public partial class ComputerMacSightings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ComputerMacSightings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ComputerId = table.Column<int>(type: "INTEGER", nullable: false),
                    MacAddress = table.Column<string>(type: "TEXT", maxLength: 17, nullable: false),
                    AdapterName = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    FirstSeenUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    LastSeenUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ComputerMacSightings", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ComputerMacSightings_Computers_ComputerId",
                        column: x => x.ComputerId,
                        principalTable: "Computers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ComputerMacSightings_ComputerId_MacAddress",
                table: "ComputerMacSightings",
                columns: new[] { "ComputerId", "MacAddress" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ComputerMacSightings_MacAddress",
                table: "ComputerMacSightings",
                column: "MacAddress");

            // Die Karten des letzten Scans sind die ersten Sichtungen: Fehlt eine beim nächsten Scan (Dock zu Hause), bleibt sie bekannt.
            migrationBuilder.Sql("""
                INSERT OR IGNORE INTO ComputerMacSightings (ComputerId, MacAddress, AdapterName, FirstSeenUtc, LastSeenUtc)
                SELECT a.ComputerId, upper(replace(a.MacAddress, '-', ':')), substr(a.Name, 1, 256), c.LastScanUtc, c.LastScanUtc
                FROM NetworkAdapters a JOIN Computers c ON c.Id = a.ComputerId
                WHERE a.MacAddress IS NOT NULL AND length(a.MacAddress) = 17 AND c.LastScanUtc IS NOT NULL
                  AND upper(replace(a.MacAddress, '-', ':')) <> '00:00:00:00:00:00';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ComputerMacSightings");
        }
    }
}
