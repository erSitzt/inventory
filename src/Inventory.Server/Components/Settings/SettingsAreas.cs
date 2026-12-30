namespace Inventory.Server.Components.Settings;

/// <summary>Die Bereiche der Einstellungsseite in ihrer Reihenfolge; Titel und Gruppen sind Schlüssel für die Übersetzung.</summary>
public static class SettingsAreas
{
    public sealed record Area(string Id, string Group, string Title);

    public const string Scanning = "scanning";
    public const string Deployment = "deployment";
    public const string Agents = "agents";
    public const string Locations = "locations";
    public const string DeviceModels = "device-models";
    public const string EndpointProtection = "endpoint-protection";
    public const string SignIn = "sign-in";
    public const string Https = "https";
    public const string ActiveDirectory = "active-directory";
    public const string Virtualization = "virtualization";
    public const string AiAssistants = "ai-assistants";
    /// <summary>Nur sichtbar, wenn der KI-Chat in der Konfiguration eingeschaltet ist.</summary>
    public const string AiChat = "ai-chat";
    public const string AiPhotos = "ai-photos";
    public const string Plugins = "plugins";
    public const string Updates = "updates";
    public const string Reports = "reports";
    public const string Data = "data";
    public const string Export = "export";

    public const string Operation = "Operation";
    public const string Security = "Security";
    public const string Integrations = "Integrations";
    public const string ServerAndData = "Server and data";

    public static readonly IReadOnlyList<Area> All =
    [
        new(Scanning, Operation, "Scanning and reachability"),
        new(Deployment, Operation, "Software deployment"),
        new(Agents, Operation, "Agents"),
        new(Locations, Operation, "Locations of switches"),
        new(DeviceModels, Operation, "Device models"),
        new(EndpointProtection, Security, "Endpoint protection"),
        new(SignIn, Security, "Sign-in and roles"),
        new(Https, Security, "HTTPS"),
        new(ActiveDirectory, Integrations, "Active Directory"),
        new(Virtualization, Integrations, "Virtualization"),
        new(AiAssistants, Integrations, "AI assistants (MCP)"),
        new(AiChat, Integrations, "AI chat"),
        new(AiPhotos, Integrations, "Reading photos (AI)"),
        new(Plugins, Integrations, "Plugins"),
        new(Updates, ServerAndData, "Updates"),
        new(Reports, ServerAndData, "Reports"),
        new(Data, ServerAndData, "Data and retention"),
        new(Export, ServerAndData, "Export and import"),
    ];

    public static Area? Find(string? id) => All.FirstOrDefault(a => string.Equals(a.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>Adresse eines Bereichs, relativ zur Basisadresse (für Links und Hinweise).</summary>
    public static string Link(string id) => "settings/" + id;

    /// <summary>
    /// Sprungmarken der früheren, langen Seite (settings#updates). Gespeicherte Hinweise und Lesezeichen nutzen sie noch.
    /// </summary>
    public static string? FromFragment(string? fragment) => fragment?.TrimStart('#').ToLowerInvariant() switch
    {
        "updates" => Updates,
        "reports" => Reports,
        "defender" => EndpointProtection,
        "virtualization" => Virtualization,
        "https" => Https,
        "mcp" => AiAssistants,
        "transfer" => Export,
        _ => null,
    };
}
