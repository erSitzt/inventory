using Inventory.Core;

namespace Inventory.Data.Services;

/// <summary>Wie ein Programm installiert ist: für alle Benutzer des Rechners oder im Profil eines Benutzers.</summary>
public enum InstallScope
{
    Machine,
    User,
}

/// <summary>Welche Installationen die Softwareübersicht und ihre Exporte zählen; die Angaben gelten zusammen (und).</summary>
/// <param name="Types">Geräteklassen (<see cref="Chassis.Role"/>), eine davon genügt; null oder leer = alle.</param>
/// <param name="CollectionId">Nur Rechner dieser Sammlung.</param>
/// <param name="Scope">Nur für alle Benutzer oder nur pro Benutzer installierte Programme.</param>
public sealed record SoftwareFilter(IReadOnlyCollection<ChassisKind>? Types = null, int? CollectionId = null, InstallScope? Scope = null)
{
    public static readonly SoftwareFilter None = new();

    /// <summary>Schränkt der Filter die Rechner ein (und nicht nur die Art der Installation)?</summary>
    public bool LimitsComputers => Types is { Count: > 0 } || CollectionId is not null;

    /// <summary>Liest den Filter aus Query-Parametern, z. B. type=desktop,laptop und install=user.</summary>
    /// <param name="strict">true = Unbekanntes ist ein Fehler (Schnittstelle: sonst käme still die ungefilterte Liste); false = es fällt weg (Adresse einer Seite).</param>
    /// <exception cref="ArgumentException">Unbekannter Wert bei <paramref name="strict"/>.</exception>
    public static SoftwareFilter Parse(string? types, int? collectionId, string? install, bool strict)
    {
        var kinds = new HashSet<ChassisKind>();
        foreach (var text in (types ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (Named<ChassisKind>(text) is { } kind)
                kinds.Add(kind);
            else if (strict)
                throw new ArgumentException($"Unknown device type '{text}'. Known: {Names<ChassisKind>()}.");
        }
        var scope = Named<InstallScope>(install);
        if (strict && scope is null && !string.IsNullOrWhiteSpace(install))
            throw new ArgumentException($"Unknown value '{install}' for install. Known: {Names<InstallScope>()}.");
        return new SoftwareFilter(kinds, collectionId, scope);
    }

    /// <summary>Der Filter als Query-Parameter; Gegenstück zu <see cref="Parse"/>. Nicht gesetzte Teile sind null.</summary>
    public (string? Types, int? CollectionId, string? Install) ToQuery() =>
        (Types is { Count: > 0 } ? string.Join(",", Types.Order().Select(k => k.ToString().ToLowerInvariant())) : null, CollectionId, Scope?.ToString().ToLowerInvariant());

    // Nur Namen: Enum.TryParse nähme auch Zahlen.
    private static T? Named<T>(string? text) where T : struct, Enum =>
        Enum.GetValues<T>().Where(v => v.ToString().Equals(text?.Trim(), StringComparison.OrdinalIgnoreCase)).Select(v => (T?)v).FirstOrDefault();

    private static string Names<T>() where T : struct, Enum => string.Join(", ", Enum.GetNames<T>().Select(n => n.ToLowerInvariant()));
}
