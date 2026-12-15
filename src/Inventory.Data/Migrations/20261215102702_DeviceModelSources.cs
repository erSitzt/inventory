using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory.Data.Migrations
{
    /// <inheritdoc />
    public partial class DeviceModelSources : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "FirmwareSource",
                table: "NetworkDevices",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ModelSource",
                table: "NetworkDevices",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PartNumber",
                table: "NetworkDevices",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PartNumberSource",
                table: "NetworkDevices",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SerialNumberSource",
                table: "NetworkDevices",
                type: "INTEGER",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "FirmwareSource",
                table: "NetworkDevices");

            migrationBuilder.DropColumn(
                name: "ModelSource",
                table: "NetworkDevices");

            migrationBuilder.DropColumn(
                name: "PartNumber",
                table: "NetworkDevices");

            migrationBuilder.DropColumn(
                name: "PartNumberSource",
                table: "NetworkDevices");

            migrationBuilder.DropColumn(
                name: "SerialNumberSource",
                table: "NetworkDevices");
        }
    }
}
