using System.Security.Claims;
using System.Text.Encodings.Web;
using Inventory.Data.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace Inventory.Server.Services;

/// <summary>Anmeldung per API-Token im Kopf "Authorization: Bearer inv_…".</summary>
public sealed class ApiTokenHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder, ApiTokenService tokens)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "ApiToken";
    private const string HeaderPrefix = "Bearer ";

    /// <summary>true, wenn die Anfrage ein Bearer-Token mitbringt (gleich ob gültig).</summary>
    public static bool HasBearer(HttpRequest request) =>
        request.Headers.Authorization.ToString().StartsWith(HeaderPrefix, StringComparison.OrdinalIgnoreCase);

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization.ToString();
        if (!header.StartsWith(HeaderPrefix, StringComparison.OrdinalIgnoreCase))
            return AuthenticateResult.NoResult();

        // Tokens des KI-Chats prüft der Zugang zum MCP-Server selbst (McpSetup.UseInventoryMcpGate).
        if (header[HeaderPrefix.Length..].Trim().StartsWith(Chat.ChatTokenStore.Prefix, StringComparison.Ordinal))
            return AuthenticateResult.NoResult();
        var token = await tokens.ValidateAsync(header[HeaderPrefix.Length..].Trim(), Context.RequestAborted);
        if (token is null)
            return AuthenticateResult.Fail("Unknown or expired API token");

        var identity = new ClaimsIdentity(
        [
            new Claim(ClaimTypes.Name, $"API token \"{token.Name}\" ({token.CreatedBy})"),
            new Claim(AccessControl.AccessClaim, "api-token"),
            new Claim(AccessControl.RoleClaim, token.Role.ToString()),
        ], SchemeName);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName));
    }
}
