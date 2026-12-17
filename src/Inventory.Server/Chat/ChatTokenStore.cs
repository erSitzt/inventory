using System.Collections.Concurrent;
using System.Security.Claims;
using System.Security.Cryptography;
using Inventory.Server.Services;
using Microsoft.AspNetCore.WebUtilities;

namespace Inventory.Server.Chat;

/// <summary>
/// Kurzlebige Tokens, mit denen der Chat den eigenen MCP-Server im Namen des angemeldeten Benutzers aufruft. Sie liegen nur
/// im Speicher, gelten für eine Frage (höchstens <see cref="Lifetime"/>) und tragen eine Kopie der Anmeldung: Name, Rolle
/// und Operator-Bereich. Damit gelten für den Chat dieselben Werkzeuge und Prüfungen wie für den Benutzer.
/// </summary>
public sealed class ChatTokenStore(TimeProvider time)
{
    public const string Prefix = "chat_";
    /// <summary>Wert von <see cref="AccessControl.AccessClaim"/> für Anfragen aus dem Chat.</summary>
    public const string AccessMethod = "chat";
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(15);

    private readonly ConcurrentDictionary<string, (ClaimsPrincipal User, DateTimeOffset Expires)> _tokens = new(StringComparer.Ordinal);

    public string Issue(ClaimsPrincipal user)
    {
        var now = time.GetUtcNow();
        foreach (var expired in _tokens.Where(t => t.Value.Expires <= now).Select(t => t.Key).ToList())
            _tokens.TryRemove(expired, out _);
        var token = Prefix + WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        _tokens[token] = (Copy(user), now + Lifetime);
        return token;
    }

    public void Revoke(string token) => _tokens.TryRemove(token, out _);

    /// <summary>Die Anmeldung zum Token; null, wenn es unbekannt oder abgelaufen ist.</summary>
    public ClaimsPrincipal? Validate(string token)
    {
        if (!_tokens.TryGetValue(token, out var entry))
            return null;
        if (entry.Expires > time.GetUtcNow())
            return entry.User;
        _tokens.TryRemove(token, out _);
        return null;
    }

    /// <summary>Das Chat-Token aus dem Kopf "Authorization: Bearer chat_…"; null, wenn die Anfrage keines trägt.</summary>
    public static string? FromRequest(HttpRequest request)
    {
        var header = request.Headers.Authorization.ToString();
        const string bearer = "Bearer ";
        return header.StartsWith(bearer, StringComparison.OrdinalIgnoreCase) && header[bearer.Length..].Trim() is { } token
            && token.StartsWith(Prefix, StringComparison.Ordinal) ? token : null;
    }

    /// <summary>Nur was die Prüfungen brauchen; Gruppen und andere Claims der Anmeldung bleiben draußen.</summary>
    public static ClaimsPrincipal Copy(ClaimsPrincipal user)
    {
        List<Claim> claims = [new(AccessControl.AccessClaim, AccessMethod)];
        if (user.Identity is { IsAuthenticated: true, Name: { Length: > 0 } name })
            claims.Add(new Claim(ClaimTypes.Name, name));
        foreach (var type in (string[])[AccessControl.RoleClaim, AccessControl.ScopedClaim, AccessControl.ScopeClaim])
            claims.AddRange(user.FindAll(type).Select(c => new Claim(c.Type, c.Value)));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "Chat", ClaimTypes.Name, ClaimTypes.Role));
    }
}
