using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory.Data.Migrations
{
    /// <inheritdoc />
    public partial class PackageImport : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Folder",
                table: "Packages",
                type: "TEXT",
                maxLength: 400,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReplacedDefinition",
                table: "Packages",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ReplacedUtc",
                table: "Packages",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "RequireApproved",
                table: "Deployments",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);
            // Wie vorher: ein von Hand gestartetes Deployment läuft weiter wie begonnen (ob sein Starter freigeben durfte, ist
            // nicht gespeichert). Zeitpläne und genehmigte Anträge verlangten schon immer freigegebene Pakete.
            migrationBuilder.Sql("UPDATE Deployments SET RequireApproved = 1 WHERE ScheduleId IS NOT NULL OR Id IN (SELECT DeploymentId FROM DeploymentRequests WHERE DeploymentId IS NOT NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Folder",
                table: "Packages");

            migrationBuilder.DropColumn(
                name: "ReplacedDefinition",
                table: "Packages");

            migrationBuilder.DropColumn(
                name: "ReplacedUtc",
                table: "Packages");

            migrationBuilder.DropColumn(
                name: "RequireApproved",
                table: "Deployments");
        }
    }
}
