using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory.Data.Migrations
{
    /// <inheritdoc />
    public partial class DeploymentStartedBy : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "StartedBy",
                table: "Deployments",
                type: "TEXT",
                nullable: true);

            // Bisherige Deployments: Zeitpläne über ihren Verweis, alle anderen aus dem Audit-Log. Dort steht die Nummer am Anfang
            // ("#12 Paket on PC-1") oder, nach einer freigegebenen Anfrage, hinter dem Pfeil ("Paket → #12 (…)"). Die Zeitspanne
            // hält die Suche über den Index klein. Die Aktionen stehen in der Sprache des Servers im Protokoll.
            migrationBuilder.Sql("UPDATE Deployments SET StartedBy = (SELECT s.Name FROM Schedules s WHERE s.Id = Deployments.ScheduleId) WHERE ScheduleId IS NOT NULL;");
            migrationBuilder.Sql("""
                UPDATE Deployments SET StartedBy = (
                    SELECT a.User FROM AuditEntries a
                    WHERE a.TimeUtc >= Deployments.CreatedUtc AND a.TimeUtc <= datetime(Deployments.CreatedUtc, '+1 hour')
                      AND ((a.Action IN ('Deployment started', 'Deployment gestartet', 'Deployment retried', 'Deployment wiederholt',
                                         'Deployment started via API', 'Deployment über API gestartet', 'Deployment started via MCP', 'Deployment über MCP gestartet')
                            AND a.Details LIKE '#' || Deployments.Id || ' %')
                        OR (a.Action IN ('Deployment request approved', 'Deployment-Anfrage freigegeben')
                            AND a.Details LIKE '%→ #' || Deployments.Id || ' (%'))
                    ORDER BY a.Id LIMIT 1)
                WHERE ScheduleId IS NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "StartedBy",
                table: "Deployments");
        }
    }
}
