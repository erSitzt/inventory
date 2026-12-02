namespace Inventory.Core.Model;

/// <summary>
/// Das Wichtigste zu einem Rechner auf einen Blick: für die Infokarte hinter dem ⓘ an Rechnernamen und die zweite Zeile
/// in Auswahllisten. Nicht sprechende Namen werden so mit IP, Benutzer und OU erkennbar.
/// </summary>
public sealed record ComputerInfo(
    int Id,
    string Name,
    string? DnsName,
    string? IpAddress,
    string? LoggedOnUser,
    string? PrimaryUser,
    string? DirectoryOu,
    string? OsName,
    string? OsRelease,
    string? Model,
    bool IsOnline,
    bool HasAgent,
    DateTime? LastSeenUtc)
{
    public static ComputerInfo From(Computer c) => new(c.Id, c.Name, c.DnsName, c.IpAddress, c.LoggedOnUser, c.PrimaryUser, c.DirectoryOu,
        c.OsName, c.OsRelease, c.Model, c.IsOnline, c.AgentKeyHash is not null, c.LastInventorySightingUtc);

    /// <summary>Betriebssystem wie in der Rechnerliste, ohne "Microsoft".</summary>
    public string? Os => OsName is null ? null : $"{OsName.Replace("Microsoft ", "")} {OsRelease}".Trim();
}
