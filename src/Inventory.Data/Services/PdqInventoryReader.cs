using Inventory.Core.Pdq;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Localization;

namespace Inventory.Data.Services;

/// <summary>
/// Liest aus einer Kopie der PDQ-Inventory-Datenbank, welche Programme auf welchem Rechner installiert sind. Öffnet nur
/// lesend und liest nur die Rechner- und Programmtabellen.
/// </summary>
public static class PdqInventoryReader
{
    /// <param name="Software">Kurzname des Rechners → Namen der installierten Programme.</param>
    public sealed record Result(Dictionary<string, List<string>> Software, DateTime? LastScanUtc, string? Warning);

    public static Result Read(string path, IStringLocalizer L)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        db.Open();
        string? version;
        try
        {
            using var check = db.CreateCommand();
            // Die Programmtabelle gibt es nur in PDQ Inventory; eine PDQ-Deploy-Datenbank fällt hier durch.
            check.CommandText = "SELECT Version FROM DatabaseInfo LIMIT 1; SELECT 1 FROM Applications LIMIT 1;";
            version = check.ExecuteScalar() as string;
        }
        catch (SqliteException)
        {
            throw new InvalidDataException(L["Not a PDQ Inventory database."]);
        }
        var warning = version?.StartsWith(PdqDatabaseReader.TestedVersion + ".", StringComparison.Ordinal) == true
            ? null
            : L["PDQ Inventory database version {0}; tested is {1}. Please check the preview closely.", version ?? "?", PdqDatabaseReader.TestedVersion].Value;

        var software = new Dictionary<string, List<string>>();
        using (var command = db.CreateCommand())
        {
            command.CommandText = "SELECT c.Name, a.Name FROM Applications a JOIN Computers c ON c.ComputerId = a.ComputerId WHERE a.Name IS NOT NULL AND c.Name IS NOT NULL";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var key = PdqSoftware.ComputerKey(reader.GetString(0));
                if (!software.TryGetValue(key, out var list))
                    software[key] = list = [];
                list.Add(reader.GetString(1));
            }
        }
        DateTime? lastScan = null;
        using (var command = db.CreateCommand())
        {
            command.CommandText = "SELECT MAX(SuccessfulScanDate) FROM Computers";
            if (command.ExecuteScalar() is string text && DateTime.TryParse(text, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeLocal, out var parsed))
                lastScan = parsed.ToUniversalTime();
        }
        return new Result(software, lastScan, warning);
    }
}
