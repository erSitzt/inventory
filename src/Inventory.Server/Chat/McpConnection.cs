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
/// bevorzugt); bei HTTPS zählt das eigene Zertifikat, nicht der Name. Das Token des Benutzers geht nur an Adressen dieses
/// Rechners: eine vertippte oder fremde Adresse in der Einstellung bekommt es nie.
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
        var handler = new SocketsHttpHandler
        {
            // Ein Proxy bekäme das Token; der eigene Server braucht keinen.
            UseProxy = false,
            // Verbunden wird nur mit Adressen dieses Rechners, und zwar mit genau denen, die geprüft wurden (kein zweites DNS).
            ConnectCallback = async (context, token) =>
            {
                var local = await ThisMachineAsync(context.DnsEndPoint.Host, token);
                if (local.Length == 0)
                    throw new HttpRequestException(L["{0} is not an address of this server; the chat sends its token only to its own MCP server.", context.DnsEndPoint.Host]);
                var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                try
                {
                    await socket.ConnectAsync(local, context.DnsEndPoint.Port, token);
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

    /// <summary>Die erste HTTP-Adresse des Servers (sonst HTTPS), mit localhost statt einer Wildcard.</summary>
    private Uri? Local()
    {
        var addresses = server.Features.Get<IServerAddressesFeature>()?.Addresses ?? [];
        return addresses.Select(Loopback).OfType<Uri>().OrderBy(u => u.Scheme == Uri.UriSchemeHttp ? 0 : 1).FirstOrDefault();
    }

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
