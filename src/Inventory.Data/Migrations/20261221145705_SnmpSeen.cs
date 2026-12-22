using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory.Data.Migrations
{
    /// <inheritdoc />
    public partial class SnmpSeen : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "SnmpSeenUtc",
                table: "NetworkDevices",
                type: "TEXT",
                nullable: true);

            // Die SNMP-Version steht seit dem 13.12.2026 bei jeder Antwort: Wer sie hat, hat seither geantwortet, höchstens beim letzten
            // Sehen. Wer früher geantwortet hat und keine hat, seither nicht mehr: Dort bleibt die Zeit leer (verstummt, seit wann unbekannt).
            migrationBuilder.Sql("UPDATE NetworkDevices SET SnmpSeenUtc = LastSeenUtc WHERE SnmpResponded = 1 AND SnmpVersion IS NOT NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SnmpSeenUtc",
                table: "NetworkDevices");
        }
    }
}
