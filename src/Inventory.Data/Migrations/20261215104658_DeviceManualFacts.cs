using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory.Data.Migrations
{
    /// <inheritdoc />
    public partial class DeviceManualFacts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ScannedFirmware",
                table: "NetworkDevices",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ScannedFirmwareSource",
                table: "NetworkDevices",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ScannedModel",
                table: "NetworkDevices",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ScannedModelSource",
                table: "NetworkDevices",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ScannedPartNumber",
                table: "NetworkDevices",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ScannedPartNumberSource",
                table: "NetworkDevices",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ScannedSerialNumber",
                table: "NetworkDevices",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ScannedSerialNumberSource",
                table: "NetworkDevices",
                type: "INTEGER",
                nullable: true);

            // Was bisher galt, kam aus dem Scan: das sind die Scan-Werte, bis jemand etwas von Hand einträgt.
            migrationBuilder.Sql(
                "UPDATE NetworkDevices SET ScannedModel = Model, ScannedModelSource = ModelSource, ScannedPartNumber = PartNumber, "
                + "ScannedPartNumberSource = PartNumberSource, ScannedSerialNumber = SerialNumber, ScannedSerialNumberSource = SerialNumberSource, "
                + "ScannedFirmware = Firmware, ScannedFirmwareSource = FirmwareSource;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ScannedFirmware",
                table: "NetworkDevices");

            migrationBuilder.DropColumn(
                name: "ScannedFirmwareSource",
                table: "NetworkDevices");

            migrationBuilder.DropColumn(
                name: "ScannedModel",
                table: "NetworkDevices");

            migrationBuilder.DropColumn(
                name: "ScannedModelSource",
                table: "NetworkDevices");

            migrationBuilder.DropColumn(
                name: "ScannedPartNumber",
                table: "NetworkDevices");

            migrationBuilder.DropColumn(
                name: "ScannedPartNumberSource",
                table: "NetworkDevices");

            migrationBuilder.DropColumn(
                name: "ScannedSerialNumber",
                table: "NetworkDevices");

            migrationBuilder.DropColumn(
                name: "ScannedSerialNumberSource",
                table: "NetworkDevices");
        }
    }
}
