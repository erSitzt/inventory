using System.Collections.Concurrent;
using Inventory.Contracts;
using Inventory.Core;
using Inventory.Core.Model;
using Inventory.Data.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;

namespace Inventory.Server.Services;

/// <summary>
/// Richtlinien je Funktion und Weg, benannt <c>perm:&lt;weg&gt;:&lt;funktion&gt;</c> (z. B. <c>perm:mcp:events.read</c>). Die
/// Mindestrolle kommt zur Laufzeit aus <see cref="PermissionService"/>, darum wirkt eine Änderung auf der Seite
/// „Berechtigungen“ ohne Neustart.
/// </summary>
public static class PermissionPolicies
{
    private const string Prefix = "perm:";

    public static string Name(PermissionChannel channel, string key) => $"{Prefix}{channel.ToString().ToLowerInvariant()}:{key}";

    public static string Ui(string key) => Name(PermissionChannel.Ui, key);

    public static string Api(string key) => Name(PermissionChannel.Api, key);

    public static string Mcp(string key) => Name(PermissionChannel.Mcp, key);

    /// <summary>Darf der Aufrufer diese Funktion über den Weg nutzen? Für Sonderfälle innerhalb eines Endpunkts.</summary>
    public static async Task<bool> AllowsAsync(this HttpContext http, string key, PermissionChannel channel = PermissionChannel.Api) =>
        (await http.RequestServices.GetRequiredService<IAuthorizationService>().AuthorizeAsync(http.User, Name(channel, key))).Succeeded;

    public static bool TryParse(string? policy, out PermissionChannel channel, out string key)
    {
        channel = default;
        key = "";
        if (policy is null || !policy.StartsWith(Prefix, StringComparison.Ordinal))
            return false;
        var parts = policy[Prefix.Length..].Split(':', 2);
        if (parts.Length != 2 || !Enum.TryParse(parts[0], ignoreCase: true, out channel) || !Enum.IsDefined(channel) || Permissions.Find(parts[1]) is null)
            return false;
        key = parts[1];
        return true;
    }
}

public sealed class PermissionRequirement(PermissionChannel channel, string key) : IAuthorizationRequirement
{
    public PermissionChannel Channel { get; } = channel;
    public string Key { get; } = key;
}

/// <summary>Baut die <c>perm:</c>-Richtlinien bei Bedarf; alle anderen Namen gehen an die üblichen Richtlinien.</summary>
public sealed class PermissionPolicyProvider(IOptions<AuthorizationOptions> options, bool authenticationEnabled) : DefaultAuthorizationPolicyProvider(options)
{
    private readonly ConcurrentDictionary<string, AuthorizationPolicy> _policies = new(StringComparer.Ordinal);

    public override Task<AuthorizationPolicy?> GetPolicyAsync(string policyName)
    {
        if (!PermissionPolicies.TryParse(policyName, out var channel, out var key))
            return base.GetPolicyAsync(policyName);
        return Task.FromResult<AuthorizationPolicy?>(_policies.GetOrAdd(policyName, _ =>
        {
            var builder = new AuthorizationPolicyBuilder();
            if (authenticationEnabled)
                builder.RequireAuthenticatedUser();
            return builder.AddRequirements(new PermissionRequirement(channel, key)).Build();
        }));
    }
}

/// <summary>
/// Erlaubt, wenn der Weg nicht abgeschaltet ist und die Rolle mindestens die eingestellte ist. Ohne Anmeldung (weder
/// Windows noch OIDC) darf jeder alles wie bisher, ein abgeschalteter Weg bleibt aber auch dann zu. Funktionen aus
/// <see cref="Permissions.NotWithOperatorArea"/> bekommt ein Benutzer mit Operator-Bereich nie.
/// </summary>
public sealed class PermissionHandler(PermissionService permissions, bool authenticationEnabled) : AuthorizationHandler<PermissionRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement requirement)
    {
        var role = authenticationEnabled ? AccessControl.RoleOf(context.User) : AccessRole.Admin;
        if (Permissions.NotWithOperatorArea.Contains(requirement.Key) && AccessControl.ScopeOf(context.User) is not null)
            return;
        if ((await permissions.CurrentAsync()).Allows(requirement.Key, requirement.Channel, role))
            context.Succeed(requirement);
    }
}

/// <summary>MCP-Werkzeug: sichtbar und aufrufbar nach der Mindestrolle für den Weg MCP.</summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class McpPermissionAttribute(string key) : AuthorizeAttribute(PermissionPolicies.Mcp(key))
{
    public string Key { get; } = key;
}

/// <summary>Seite der Oberfläche: erreichbar nach der Mindestrolle für den Weg Oberfläche.</summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false)]
public sealed class UiPermissionAttribute(string key) : AuthorizeAttribute(PermissionPolicies.Ui(key))
{
    public string Key { get; } = key;
}

/// <summary>
/// Gespeicherte Zugangsdaten auswählen oder etwas als deren Benutzer ausführen bleibt fest bei den Administratoren, auch
/// wenn Remote-Befehle, Pakete bearbeiten oder Rechner warten heruntergestuft sind: sonst könnte eine niedrigere Rolle
/// unter dem Konto eines Administrators handeln.
/// </summary>
public static class StoredCredentials
{
    public const string Refused = "Only administrators choose stored credentials or run steps and commands as them.";

    /// <summary>Läuft der Schritt als Benutzer gespeicherter Zugangsdaten (auch „wie am Rechner eingestellt“)?</summary>
    public static bool Uses(JobStep? step) => step is not null && (step.RunAs == StepRunAs.CredentialsUser || step.CredentialId is not null);

    public static async Task<bool> MayUseAsync(this HttpContext http) =>
        (await http.RequestServices.GetRequiredService<IAuthorizationService>().AuthorizeAsync(http.User, AccessControl.AdminPolicy)).Succeeded;
}

/// <summary>Markiert einen API-Endpunkt mit seiner Funktion; die Gruppenregel lässt solche Endpunkte unverändert.</summary>
public sealed record PermissionMetadata(string Key, bool CheckedInHandler = false);
