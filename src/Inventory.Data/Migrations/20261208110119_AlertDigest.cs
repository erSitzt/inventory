using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory.Data.Migrations
{
    /// <inheritdoc />
    public partial class AlertDigest : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "DigestMinutes",
                table: "AlertRules",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastDigestUtc",
                table: "AlertRules",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DeviceId",
                table: "AlertProblems",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Path",
                table: "AlertProblems",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_AlertProblems_DeviceId",
                table: "AlertProblems",
                column: "DeviceId");

            migrationBuilder.AddForeignKey(
                name: "FK_AlertProblems_NetworkDevices_DeviceId",
                table: "AlertProblems",
                column: "DeviceId",
                principalTable: "NetworkDevices",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_AlertProblems_NetworkDevices_DeviceId",
                table: "AlertProblems");

            migrationBuilder.DropIndex(
                name: "IX_AlertProblems_DeviceId",
                table: "AlertProblems");

            migrationBuilder.DropColumn(
                name: "DigestMinutes",
                table: "AlertRules");

            migrationBuilder.DropColumn(
                name: "LastDigestUtc",
                table: "AlertRules");

            migrationBuilder.DropColumn(
                name: "DeviceId",
                table: "AlertProblems");

            migrationBuilder.DropColumn(
                name: "Path",
                table: "AlertProblems");
        }
    }
}
