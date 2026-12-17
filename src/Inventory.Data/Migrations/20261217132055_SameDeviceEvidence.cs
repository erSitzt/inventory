using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory.Data.Migrations
{
    /// <inheritdoc />
    public partial class SameDeviceEvidence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "SnmpEngineId",
                table: "NetworkDevices",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TlsFingerprint",
                table: "NetworkDevices",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TlsNames",
                table: "NetworkDevices",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SnmpEngineId",
                table: "NetworkDevices");

            migrationBuilder.DropColumn(
                name: "TlsFingerprint",
                table: "NetworkDevices");

            migrationBuilder.DropColumn(
                name: "TlsNames",
                table: "NetworkDevices");
        }
    }
}
