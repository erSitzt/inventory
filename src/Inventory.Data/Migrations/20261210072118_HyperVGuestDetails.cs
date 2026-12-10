using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory.Data.Migrations
{
    /// <inheritdoc />
    public partial class HyperVGuestDetails : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "GuestAddresses",
                table: "HostedVirtualMachines",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "GuestAddressesUtc",
                table: "HostedVirtualMachines",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "GuestHostName",
                table: "HostedVirtualMachines",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "GuestOs",
                table: "HostedVirtualMachines",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "GuestAddresses",
                table: "HostedVirtualMachines");

            migrationBuilder.DropColumn(
                name: "GuestAddressesUtc",
                table: "HostedVirtualMachines");

            migrationBuilder.DropColumn(
                name: "GuestHostName",
                table: "HostedVirtualMachines");

            migrationBuilder.DropColumn(
                name: "GuestOs",
                table: "HostedVirtualMachines");
        }
    }
}
