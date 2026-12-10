using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Xml;
using System.Xml.Linq;

namespace Inventory.Runner
{
    /// <summary>
    /// Was die Integrationsdienste eines Hyper-V-Gasts dem Host melden (Austausch von Schlüssel-Wert-Paaren, KVP): Rechnername,
    /// Betriebssystem und IP-Adressen. Ohne WMI, damit es sich prüfen lässt; gelesen wird in <see cref="LicensingCollector"/>.
    /// Ausgeschaltete Gäste und Gäste ohne Integrationsdienste melden nichts.
    /// </summary>
    internal static class HyperVGuestDetails
    {
        /// <summary>
        /// Die Einträge aus Msvm_KvpExchangeComponent.GuestIntrinsicExchangeItems: je ein eingebettetes Msvm_KvpExchangeDataItem als
        /// CIM-XML mit den Eigenschaften Name und Data. Unlesbare Einträge fallen weg.
        /// </summary>
        internal static Dictionary<string, string> Items(IEnumerable<string>? xml)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in xml ?? Enumerable.Empty<string>())
            {
                XElement instance;
                try
                {
                    instance = XElement.Parse(item);
                }
                catch (XmlException)
                {
                    continue;
                }
                var name = Property(instance, "Name");
                var data = Property(instance, "Data");
                if (!string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(data))
                    result[name!] = data!;
            }
            return result;
        }

        private static string? Property(XElement instance, string name) =>
            instance.Elements("PROPERTY")
                .FirstOrDefault(p => string.Equals((string?)p.Attribute("NAME"), name, StringComparison.OrdinalIgnoreCase))
                ?.Element("VALUE")?.Value.Trim();

        /// <summary>Rechnername des Gasts, bei Mitgliedern einer Domäne voll qualifiziert.</summary>
        internal static string? HostName(IReadOnlyDictionary<string, string> items) =>
            items.TryGetValue("FullyQualifiedDomainName", out var name) ? name : null;

        /// <summary>
        /// Betriebssystem des Gasts. Windows meldet den vollen Namen ("Windows Server 2022 Datacenter"); der Linux-Dienst den Namen
        /// der Distribution ("Ubuntu") und ihre Version (VERSION_ID aus /etc/os-release) getrennt, die dann angehängt wird ("Ubuntu 24.04").
        /// </summary>
        internal static string? OperatingSystem(IReadOnlyDictionary<string, string> items)
        {
            if (!items.TryGetValue("OSName", out var name))
                return null;
            if (name.IndexOf("Windows", StringComparison.OrdinalIgnoreCase) < 0 && items.TryGetValue("OSMajorVersion", out var version)
                && name.IndexOf(version, StringComparison.OrdinalIgnoreCase) < 0)
                return name + " " + version;
            return name;
        }

        /// <summary>
        /// IPv4-Adressen des Gasts, jede einmal: aus seiner Netzwerkkonfiguration (Msvm_GuestNetworkAdapterConfiguration) mit Präfix
        /// ("10.0.1.5/24"), dazu die aus dem KVP-Eintrag NetworkAddressIPv4 ("10.0.1.5;10.0.2.5"), dort ohne Präfix.
        /// </summary>
        internal static List<string> Addresses(string? kvpAddresses, IEnumerable<(string? Address, string? Subnet)> configured)
        {
            var ordered = new List<string>();
            var prefixes = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var (address, subnet) in configured)
            {
                if (IPv4(address) is not { } ip)
                    continue;
                if (!ordered.Contains(ip))
                    ordered.Add(ip);
                if (Prefix(subnet) is { } prefix)
                    prefixes[ip] = prefix;
            }
            foreach (var part in (kvpAddresses ?? "").Split(new[] { ';', ',', ' ' }, StringSplitOptions.RemoveEmptyEntries))
                if (IPv4(part) is { } ip && !ordered.Contains(ip))
                    ordered.Add(ip);
            return ordered.Select(ip => prefixes.TryGetValue(ip, out var prefix) ? ip + "/" + prefix : ip).ToList();
        }

        /// <summary>Die Kennung der VM in der InstanceID einer Gastkonfiguration ("Microsoft:GuestNetwork\&lt;VM&gt;\&lt;Adapter&gt;").</summary>
        internal static string? VmId(string? instanceId) =>
            (instanceId ?? "").Split('\\').Skip(1).FirstOrDefault(p => Guid.TryParse(p, out _));

        /// <summary>Präfixlänge einer IPv4-Netzmaske ("255.255.255.0" → 24) oder einer Angabe wie "24" bzw. "/24"; null, wenn ungültig.</summary>
        internal static int? Prefix(string? subnet)
        {
            var text = (subnet ?? "").Trim().TrimStart('/');
            if (int.TryParse(text, out var bits))
                return bits >= 1 && bits <= 32 ? bits : (int?)null;
            if (!IPAddress.TryParse(text, out var mask) || mask.AddressFamily != AddressFamily.InterNetwork)
                return null;
            var bytes = mask.GetAddressBytes();
            var value = (uint)bytes[0] << 24 | (uint)bytes[1] << 16 | (uint)bytes[2] << 8 | bytes[3];
            var count = 0;
            while (count < 32 && (value & (0x80000000u >> count)) != 0)
                count++;
            // Nur zusammenhängende Masken; 0.0.0.0 ist keine. (Ein Schieben um 32 Stellen schiebt in C# gar nicht.)
            return count > 0 && (count == 32 || value << count == 0) ? count : (int?)null;
        }

        private static string? IPv4(string? text) =>
            IPAddress.TryParse((text ?? "").Trim(), out var address) && address.AddressFamily == AddressFamily.InterNetwork
                ? address.ToString()
                : null;
    }
}
