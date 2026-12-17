using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Inventory.Core;
using Inventory.Server.Https;
using Inventory.Server.Mcp;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Localization;
using ModelContextProtocol.Client;

namespace Inventory.Server.Chat;

/// <summary>Verbindet den Chat mit dem eigenen MCP-Server; in Tests über den Client der Test-Anwendung.</summary>
public interface IMcpConnection
{
    Task<McpClient> ConnectAsync(string bearerToken, CancellationToken ct);
}

/// <summary>
/// Über Loopback zum eigenen /mcp: Dieselben Filter, Berechtigungen, Plugin-Werkzeuge und Protokolleinträge wie für einen
/// externen Assistenten. Die Adresse kommt aus der Einstellung oder aus den Adressen, auf denen der Server lauscht (HTTP
/// bevorzugt); bei HTTPS zählt das eigene Zertifikat, nicht der Name. Das Token des Benutzers geht nur an einen Endpunkt,
/// auf dem dieser Server lauscht: eine vertippte Adresse, ein anderer Rechner oder ein anderer Dienst hier bekommt es nie.
/// </summary>
public sealed class LoopbackMcpConnection(IServer server, ChatSettingsStore settings, ServerCertificateService certificates, ILoggerFactory loggers,
    IStringLocalizer<SharedResource> L)
    : IMcpConnection
{
    /// <summary>
    /// Ein gültiges Zertifikat oder genau das eigene des Servers (per Fingerabdruck): selbstsigniert oder auf einen anderen
    /// Namen ausgestellt ist es auf der Loopback-Adresse trotzdem der eigene Server. Ein fremdes, ungültiges nie.
    /// </summary>
    public static bool Trusted(X509Certificate? certificate, SslPolicyErrors errors, X509Certificate2? own) =>
        errors == SslPolicyErrors.None
        || certificate is not null && own is not null && certificate.GetCertHashString(HashAlgorithmName.SHA256) == own.GetCertHashString(HashAlgorithmName.SHA256);

    public async Task<McpClient> ConnectAsync(string bearerToken, CancellationToken ct)
    {
        var configured = (await settings.LoadAsync(ct)).McpUrl;
        var endpoint = (configured is not null ? ChatSettingsStore.ParseEndpoint(configured) : null) ?? Local()
            ?? throw new InvalidOperationException(L["The server address for the chat is unknown; set it under Settings > AI chat."]);
        if (configured is null)
            endpoint = new Uri(endpoint, McpSetup.Path);
        var targets = await TargetsAsync(endpoint, Listening(), ct);
        if (targets.Length == 0)
            throw new HttpRequestException(L["{0} is not an MCP address of this server; the chat sends its token only to its own MCP server.", endpoint.GetLeftPart(UriPartial.Authority)]);
        var handler = new SocketsHttpHandler
        {
            // Ein Proxy bekäme das Token, eine Weiterleitung schickte es woandershin; der eigene Server braucht beides nicht.
            UseProxy = false,
            AllowAutoRedirect = false,
            // Verbunden wird nur mit den geprüften Adressen (kein zweites DNS, das inzwischen woandershin zeigt).
            ConnectCallback = async (context, token) =>
            {
                if (!string.Equals(context.DnsEndPoint.Host, endpoint.IdnHost, StringComparison.OrdinalIgnoreCase) || context.DnsEndPoint.Port != endpoint.Port)
                    throw new HttpRequestException(L["{0} is not an MCP address of this server; the chat sends its token only to its own MCP server.", $"{context.DnsEndPoint.Host}:{context.DnsEndPoint.Port}"]);
                var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                try
                {
                    await socket.ConnectAsync(targets, endpoint.Port, token);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            },
            // Der eigene Server: sein Zertifikat ist bekannt, auch wenn es selbstsigniert ist oder auf einen anderen Namen lautet.
            SslOptions = new SslClientAuthenticationOptions
            {
                RemoteCertificateValidationCallback = (_, certificate, _, errors) => Trusted(certificate, errors, certificates.Certificate),
            },
        };
        var transport = new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = endpoint,
            Name = "Inventory chat",
            AdditionalHeaders = new Dictionary<string, string> { ["Authorization"] = $"Bearer {bearerToken}" },
        }, new HttpClient(handler), loggers, ownsHttpClient: true);
        return await McpClient.CreateAsync(transport, loggerFactory: loggers, cancellationToken: ct);
    }

    /// <summary>
    /// Die Adressen, unter denen <paramref name="host"/> dieser Rechner ist: Loopback oder eine Adresse seiner Netzwerkkarten.
    /// Leer, wenn der Name nicht aufgelöst wird oder auf einen anderen Rechner zeigt.
    /// </summary>
    public static async Task<IPAddress[]> ThisMachineAsync(string host, CancellationToken ct)
    {
        IPAddress[] addresses;
        try
        {
            addresses = IPAddress.TryParse(host.Trim('[', ']'), out var literal) ? [literal] : await Dns.GetHostAddressesAsync(host, ct);
        }
        catch (SocketException)
        {
            return [];
        }
        var own = NetworkInterface.GetAllNetworkInterfaces()
            .SelectMany(n => n.GetIPProperties().UnicastAddresses).Select(a => Normalized(a.Address)).ToHashSet();
        return [.. addresses.Select(Normalized).Where(a => IPAddress.IsLoopback(a) || own.Contains(a))];

        static IPAddress Normalized(IPAddress a) => a.IsIPv4MappedToIPv6 ? a.MapToIPv4() : a;
    }

    /// <summary>
    /// Wohin das Token gehen darf: die Adressen dieses Rechners, unter denen <paramref name="endpoint"/> genau einen der
    /// Endpunkte erreicht, auf denen der Server lauscht (Schema, Adresse und Port), mit dem Pfad /mcp. Leer heißt: nicht der
    /// eigene MCP-Server, etwa ein anderer Dienst auf diesem Rechner oder ein anderer Port.
    /// </summary>
    public static async Task<IPAddress[]> TargetsAsync(Uri endpoint, IEnumerable<string> listening, CancellationToken ct)
    {
        if (!string.Equals(endpoint.AbsolutePath.TrimEnd('/'), McpSetup.Path, StringComparison.OrdinalIgnoreCase)
            || endpoint.UserInfo.Length > 0 || endpoint.Query.Length > 0 || endpoint.Fragment.Length > 0)
            return [];
        var local = await ThisMachineAsync(endpoint.IdnHost, ct);
        var allowed = new List<IPAddress>();
        foreach (var address in listening)
        {
            var normalized = address.Replace("://+:", "://[::]:").Replace("://*:", "://[::]:");
            if (!Uri.TryCreate(normalized, UriKind.Absolute, out var bound) || bound.Scheme != endpoint.Scheme || bound.Port != endpoint.Port)
                continue;
            var host = bound.Host.Trim('[', ']');
            if (IPAddress.TryParse(host, out var ip))
                allowed.AddRange(ip.Equals(IPAddress.IPv6Any) ? local
                    : ip.Equals(IPAddress.Any) ? local.Where(a => a.AddressFamily == AddressFamily.InterNetwork)
                    : local.Where(a => a.Equals(ip)));
            else if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase))
                allowed.AddRange(local.Where(IPAddress.IsLoopback));
            else
                // Einen anderen Namen bindet Kestrel an alle Adressen.
                allowed.AddRange(local);
        }
        return [.. allowed.Distinct()];
    }

    /// <summary>Die Endpunkte, auf denen der Server lauscht, wie Kestrel sie meldet.</summary>
    public static IReadOnlyCollection<string> Listening(IServer server) => [.. server.Features.Get<IServerAddressesFeature>()?.Addresses ?? []];

    private IReadOnlyCollection<string> Listening() => Listening(server);

    /// <summary>Die erste HTTP-Adresse des Servers (sonst HTTPS), mit localhost statt einer Wildcard.</summary>
    private Uri? Local() =>
        Listening().Select(Loopback).OfType<Uri>().OrderBy(u => u.Scheme == Uri.UriSchemeHttp ? 0 : 1).FirstOrDefault();

    public static Uri? Loopback(string address)
    {
        // Kestrel meldet Wildcards als http://[::]:5100, http://0.0.0.0:5100 oder http://+:5100.
        var normalized = address.Replace("://+:", "://localhost:").Replace("://*:", "://localhost:");
        if (!Uri.TryCreate(normalized, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            return null;
        if (IPAddress.TryParse(uri.Host.Trim('[', ']'), out var ip) && (ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any)))
            uri = new UriBuilder(uri) { Host = "localhost" }.Uri;
        return new Uri(uri.GetLeftPart(UriPartial.Authority) + "/");
    }
}
