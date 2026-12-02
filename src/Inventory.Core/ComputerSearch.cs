using Inventory.Core.Model;

namespace Inventory.Core;

/// <summary>
/// Die Rechnersuche, überall gleich: Rechnerliste, Auswahllisten, Updates nach Rechnern, globale Suche, REST-API und
/// MCP. Durchsucht Name, Adressen, Benutzer, OU, Beschreibungen, Hardware, Bestandsdaten und die eigenen Felder der
/// Plugins; mehrere Begriffe müssen alle passen (<see cref="SearchTerms"/>).
/// </summary>
public static class ComputerSearch
{
    /// <summary>Ein durchsuchtes Feld; <see cref="Label"/> ist der englische Quelltext für die Anzeige des Treffers.</summary>
    public sealed record Field(string Label, Func<Computer, string?> Value);

    /// <summary>Wo ein Begriff außerhalb des Namens traf: Feld (bei Plugin-Feldern der Schlüssel) und Wert.</summary>
    public sealed record Hit(string Label, string Value, bool Custom = false);

    public static IReadOnlyList<Field> Fields { get; } =
    [
        new("Name", c => c.Name),
        new("Reported name", c => c.ReportedName),
        new("DNS name", c => c.DnsName),
        new("IP address", c => c.IpAddress),
        new("Connection address", c => c.ConnectAddress),
        new("Reverse DNS", c => c.ReverseDnsName),
        new("Logged-on user", c => c.LoggedOnUser),
        new("Primary user", c => c.PrimaryUser),
        new("AD organizational unit", c => c.DirectoryOu),
        // Auch der Distinguished Name, damit "OU=Laptops" passt.
        new("AD organizational unit", c => c.DirectoryPath),
        new("Description", c => c.Description),
        new("AD description", c => c.DirectoryDescription),
        new("Operating system", c => c.OsName),
        new("Version", c => c.OsVersion),
        new("Domain", c => c.Domain),
        new("Model", c => c.Model),
        new("Manufacturer", c => c.Manufacturer),
        new("Serial number", c => c.SerialNumber),
        new("Owner", c => c.Owner),
        new("Location", c => c.Location),
        new("Cost center", c => c.CostCenter),
        new("Inventory number", c => c.InventoryNumber),
        new("Tags", c => c.Tags),
        new("Notes", c => c.Notes),
        new("Purchase date", c => c.PurchaseDate?.ToString("yyyy-MM-dd")),
        new("Warranty until", c => c.WarrantyUntil?.ToString("yyyy-MM-dd")),
    ];

    /// <summary>Passt der Rechner auf die Suche? Ohne Suchbegriff passt jeder.</summary>
    /// <param name="custom">Die Werte der Plugin-Felder des Rechners nach Schlüssel, falls bekannt.</param>
    /// <param name="hit">
    /// Das erste Feld außer dem Namen, in dem ein Begriff traf, damit die Oberfläche zeigen kann, warum ein Rechner
    /// passt ("Benutzer: …"); null, wenn alles im Namen traf.
    /// </param>
    /// <param name="addresses">Weitere IP-Adressen des Rechners, z. B. die aller Netzwerkkarten.</param>
    public static bool Matches(Computer computer, SearchTerms? terms, IReadOnlyDictionary<string, string>? custom, out Hit? hit,
        IEnumerable<string>? addresses = null)
    {
        hit = null;
        if (terms is null)
            return true;
        for (var i = 0; i < terms.Count; i++)
        {
            var inName = terms.Matches(i, computer.Name);
            // Passt der Begriff schon im Namen und ist der Grund bekannt, muss nichts weiter geprüft werden.
            if (inName && hit is not null)
                continue;
            var reason = Reason(computer, terms, i, custom, addresses, afterName: inName);
            if (!inName && reason is null)
            {
                hit = null;
                return false;
            }
            hit ??= reason;
        }
        return true;
    }

    /// <summary>Felder, die meist nur den Namen wiederholen: als Grund nichtssagend, wenn der Begriff schon im Namen traf.</summary>
    private static readonly HashSet<string> NameLike = ["Reported name", "DNS name", "Connection address", "Reverse DNS"];

    /// <summary>Das erste Feld außer dem Namen, auf das der Begriff passt.</summary>
    private static Hit? Reason(Computer computer, SearchTerms terms, int index, IReadOnlyDictionary<string, string>? custom, IEnumerable<string>? addresses, bool afterName)
    {
        foreach (var field in Fields)
        {
            if (field.Label == "Name" || afterName && NameLike.Contains(field.Label))
                continue;
            var value = field.Value(computer);
            if (terms.Matches(index, value))
                return new Hit(field.Label, value!);
        }
        foreach (var address in addresses ?? [])
            if (terms.Matches(index, address))
                return new Hit("IP address", address);
        foreach (var (key, value) in custom ?? new Dictionary<string, string>())
            if (terms.Matches(index, value))
                return new Hit(key, value, Custom: true);
        return null;
    }

    public static bool Matches(Computer computer, SearchTerms? terms, IReadOnlyDictionary<string, string>? custom = null) =>
        Matches(computer, terms, custom, out _);
}
