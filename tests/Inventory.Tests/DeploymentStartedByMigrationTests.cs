using Inventory.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Inventory.Tests;

public class DeploymentStartedByMigrationTests
{
    [Fact]
    public async Task Older_deployments_get_their_starter_from_the_audit_log()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new InventoryDbContext(new DbContextOptionsBuilder<InventoryDbContext>().UseSqlite(connection).Options);
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync("20261221152259_ComputerMacSightings");

        for (var id = 1; id <= 5; id++)
            await InsertAsync(connection, "Deployments", new() { ["Id"] = id, ["PackageName"] = "7-Zip", ["CreatedUtc"] = "2026-12-01 10:00:00.1234567" });
        async Task Audit(string time, string user, string action, string details) =>
            await InsertAsync(connection, "AuditEntries", new() { ["TimeUtc"] = time, ["User"] = user, ["Action"] = action, ["Details"] = details });
        await Audit("2026-12-01 10:00:01.5", "anna", "Deployment gestartet", "#1 7-Zip 24 auf PC-1");
        // Weder ein Abbruch noch #12 ist der Start von #1 oder #2.
        await Audit("2026-12-01 10:00:00.5", "carl", "Deployment cancelled", "#1 7-Zip");
        await Audit("2026-12-01 10:00:00.5", "carl", "Deployment started", "#22 7-Zip on PC-1");
        await Audit("2026-12-01 10:00:02", "bert", "Deployment started via API", "#2 7-Zip on PC-1");
        await Audit("2026-12-01 10:00:02", "dora", "Deployment request approved", "7-Zip → #3 (API token)");
        // Lange danach: gehört nicht zum Start.
        await Audit("2026-12-03 10:00:00", "emil", "Deployment started", "#4 7-Zip on PC-1");

        await migrator.MigrateAsync();

        var starters = await db.Deployments.AsNoTracking().OrderBy(d => d.Id).Select(d => d.StartedBy).ToListAsync();
        Assert.Equal(["anna", "bert", "dora", null, null], starters);
    }

    /// <summary>Fügt eine Zeile im alten Schema ein; Pflichtspalten ohne Angabe bekommen 0 bzw. leer.</summary>
    private static async Task InsertAsync(SqliteConnection connection, string table, Dictionary<string, object> values)
    {
        await using (var info = connection.CreateCommand())
        {
            info.CommandText = $"PRAGMA table_info(\"{table}\")";
            await using var reader = await info.ExecuteReaderAsync();
            while (await reader.ReadAsync())
                if (reader.GetBoolean(3) && !reader.GetBoolean(5))
                    values.TryAdd(reader.GetString(1), reader.GetString(2) == "TEXT" ? "" : 0);
        }
        await using var insert = connection.CreateCommand();
        insert.CommandText = $"INSERT INTO \"{table}\" ({string.Join(", ", values.Keys.Select(k => $"\"{k}\""))}) VALUES ({string.Join(", ", values.Keys.Select(k => "@" + k))})";
        foreach (var (key, value) in values)
            insert.Parameters.AddWithValue("@" + key, value);
        await insert.ExecuteNonQueryAsync();
    }
}
