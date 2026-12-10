using System.Xml.Linq;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Localization;

namespace Inventory.Data.Services;

/// <summary>
/// Liest die Pakete aus einer Kopie der PDQ-Deploy-Datenbank (Database.db) und baut daraus denselben Aufbau wie der
/// XML-Export, damit <see cref="Inventory.Core.Pdq.PdqImporter"/> beide Quellen gleich behandelt. Öffnet nur lesend
/// und liest nur Paket-, Schritt-, Bedingungs- und Variablentabellen, nie Zugangsdaten.
/// </summary>
public static class PdqDatabaseReader
{
    /// <summary>Mit dieser Version geprüft; bei anderen steht ein Hinweis im Ergebnis.</summary>
    public const string TestedVersion = "20.2";

    public sealed record Result(List<XElement> Packages, string? Repository, string? Warning);

    public static Result Read(string path, IStringLocalizer L)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        db.Open();

        string? version;
        try
        {
            version = Scalar(db, "SELECT Version FROM DatabaseInfo LIMIT 1");
        }
        catch (SqliteException)
        {
            throw new InvalidDataException(L["Not a PDQ Deploy database."]);
        }
        var warning = version?.StartsWith(TestedVersion + ".", StringComparison.Ordinal) == true
            ? null
            : L["PDQ Deploy database version {0}; tested is {1}. Please check the preview closely.", version ?? "?", TestedVersion].Value;
        var repository = Scalar(db, "SELECT Value FROM SystemVariables WHERE Name = 'Repository'");

        var definitions = Rows(db, "SELECT * FROM PackageDefinitions").ToDictionary(r => Id(r, "PackageDefinitionId"));
        var steps = Rows(db, "SELECT * FROM PackageSteps ORDER BY PackageDefinitionId, Sequence").ToList();
        var details = new Dictionary<string, Dictionary<long, XElement>>();
        foreach (var type in steps.Select(s => Text(s, "StepType")).Distinct())
            details[type] = Rows(db, $"SELECT * FROM \"{Sanitize(type)}Steps\"").ToDictionary(r => Id(r, "PackageStepId"));

        var conditions = Rows(db, "SELECT * FROM PackageStepConditions ORDER BY Sequence").ToList();
        var conditionDetails = new Dictionary<string, Dictionary<long, XElement>>();
        foreach (var type in conditions.Select(c => Text(c, "TypeName")).Distinct())
            conditionDetails[type] = Rows(db, $"SELECT * FROM \"PackageStepCondition{Sanitize(type)}\"").ToDictionary(r => Id(r, "PackageStepConditionId"));
        XElement ConditionList(IEnumerable<XElement> rows) => new("Conditions", rows.Select(c =>
        {
            var type = Text(c, "TypeName");
            var element = new XElement("PackageStepCondition", new XElement("TypeName", type));
            if (conditionDetails[type].TryGetValue(Id(c, "PackageStepConditionId"), out var detail))
                element.Add(detail.Elements());
            return element;
        }));
        var stepConditions = conditions.Where(c => Text(c, "PackageStepId") != "").ToLookup(c => Id(c, "PackageStepId"));
        var packageConditions = conditions.Where(c => Text(c, "PackageStepId") == "").ToLookup(c => Id(c, "PackageDefinitionId"));
        var stepsByDefinition = steps.ToLookup(s => Id(s, "PackageDefinitionId"));

        // Das Auto Download Archive enthält nur ältere Bibliotheksversionen.
        var packages = new List<XElement>();
        foreach (var package in Rows(db, @"SELECT * FROM Packages WHERE Path LIKE 'Packages\%' OR Path LIKE 'Private Packages\%' ORDER BY Path"))
        {
            var definitionId = Id(package, "PackageDefinitionId");
            var definition = definitions.TryGetValue(definitionId, out var d) ? new XElement("PackageDefinition", d.Elements()) : new XElement("PackageDefinition");
            definition.Add(ConditionList(packageConditions[definitionId]));
            definition.Add(new XElement("Steps", stepsByDefinition[definitionId].Select(s =>
            {
                var type = Text(s, "StepType");
                var id = Id(s, "PackageStepId");
                // Zuerst die gemeinsamen Spalten: bei doppelten Namen (RunAs) gilt die aus PackageSteps.
                var element = new XElement(type + "Step", s.Elements(), new XElement("TypeName", type), ConditionList(stepConditions[id]));
                if (details[type].TryGetValue(id, out var detail))
                    element.Add(detail.Elements());
                return element;
            })));
            package.Add(definition);
            packages.Add(package);
        }
        return new Result(packages, repository, warning);
    }

    /// <summary>Löscht eine temporäre Kopie samt der Nebendateien, die SQLite beim Lesen einer WAL-Datenbank anlegt.</summary>
    public static void DeleteCopy(string path)
    {
        SqliteConnection.ClearAllPools();
        foreach (var file in new[] { path, path + "-wal", path + "-shm" })
            File.Delete(file);
    }

    private static string Sanitize(string name) =>
        name.All(char.IsLetterOrDigit) ? name : throw new InvalidDataException($"Unexpected type name \"{name}\".");

    private static string? Scalar(SqliteConnection db, string sql)
    {
        using var command = db.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar() is { } value and not DBNull ? Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) : null;
    }

    /// <summary>Jede Zeile als Element mit einem Kindelement je Spalte; NULL wird wie im Export zu value="null".</summary>
    private static IEnumerable<XElement> Rows(SqliteConnection db, string sql)
    {
        using var command = db.CreateCommand();
        command.CommandText = sql;
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var row = new XElement("Row");
            for (var i = 0; i < reader.FieldCount; i++)
                row.Add(reader.IsDBNull(i)
                    ? new XElement(reader.GetName(i), new XAttribute("value", "null"))
                    : new XElement(reader.GetName(i), Convert.ToString(reader.GetValue(i), System.Globalization.CultureInfo.InvariantCulture)));
            yield return row;
        }
    }

    private static string Text(XElement row, string name) => row.Element(name) is { } e && e.Attribute("value") is null ? e.Value : "";

    private static long Id(XElement row, string name) => long.TryParse(Text(row, name), out var id) ? id : 0;
}
