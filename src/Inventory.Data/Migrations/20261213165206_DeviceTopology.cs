using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory.Data.Migrations
{
    /// <inheritdoc />
    public partial class DeviceTopology : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "LldpChassisId",
                table: "NetworkDevices",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SnmpUser",
                table: "NetworkDevices",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SnmpVersion",
                table: "NetworkDevices",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "DeviceNeighbors",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    NetworkDeviceId = table.Column<int>(type: "INTEGER", nullable: false),
                    LocalPort = table.Column<string>(type: "TEXT", nullable: false),
                    ChassisId = table.Column<string>(type: "TEXT", nullable: true),
                    PortId = table.Column<string>(type: "TEXT", nullable: true),
                    PortDescription = table.Column<string>(type: "TEXT", nullable: true),
                    SystemName = table.Column<string>(type: "TEXT", nullable: true),
                    SystemDescription = table.Column<string>(type: "TEXT", nullable: true),
                    ManagementAddress = table.Column<string>(type: "TEXT", nullable: true),
                    Capabilities = table.Column<int>(type: "INTEGER", nullable: false),
                    NeighborDeviceId = table.Column<int>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DeviceNeighbors", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DeviceNeighbors_NetworkDevices_NeighborDeviceId",
                        column: x => x.NeighborDeviceId,
                        principalTable: "NetworkDevices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_DeviceNeighbors_NetworkDevices_NetworkDeviceId",
                        column: x => x.NetworkDeviceId,
                        principalTable: "NetworkDevices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "DevicePortMacs",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    NetworkDeviceId = table.Column<int>(type: "INTEGER", nullable: false),
                    Port = table.Column<string>(type: "TEXT", nullable: false),
                    MacAddress = table.Column<string>(type: "TEXT", nullable: false),
                    Vlan = table.Column<int>(type: "INTEGER", nullable: true),
                    Uplink = table.Column<bool>(type: "INTEGER", nullable: false),
                    PortMacCount = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DevicePortMacs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DevicePortMacs_NetworkDevices_NetworkDeviceId",
                        column: x => x.NetworkDeviceId,
                        principalTable: "NetworkDevices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DeviceNeighbors_NeighborDeviceId",
                table: "DeviceNeighbors",
                column: "NeighborDeviceId");

            migrationBuilder.CreateIndex(
                name: "IX_DeviceNeighbors_NetworkDeviceId",
                table: "DeviceNeighbors",
                column: "NetworkDeviceId");

            migrationBuilder.CreateIndex(
                name: "IX_DevicePortMacs_MacAddress",
                table: "DevicePortMacs",
                column: "MacAddress");

            migrationBuilder.CreateIndex(
                name: "IX_DevicePortMacs_NetworkDeviceId",
                table: "DevicePortMacs",
                column: "NetworkDeviceId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DeviceNeighbors");

            migrationBuilder.DropTable(
                name: "DevicePortMacs");

            migrationBuilder.DropColumn(
                name: "LldpChassisId",
                table: "NetworkDevices");

            migrationBuilder.DropColumn(
                name: "SnmpUser",
                table: "NetworkDevices");

            migrationBuilder.DropColumn(
                name: "SnmpVersion",
                table: "NetworkDevices");
        }
    }
}
