using System.Globalization;
using Inventory.Core;
using Inventory.Core.Abstractions;
using Inventory.Core.Model;

namespace Inventory.Remoting.Devices;

/// <summary>Liest LLDP-Nachbarn und MAC-Tabellen aus den Werten, die ein Walk geliefert hat.</summary>
internal static class Lldp
{
    private const string RemTable = "1.0.8802.1.1.2.1.4.1.1";
    private const string LocPortTable = "1.0.8802.1.1.2.1.3.7.1";
    private const string ManAddrIfSubtype = "1.0.8802.1.1.2.1.4.2.1.3";

    /// <param name="remote">lldpRemTable: Spalte.timeMark.lokalerPort.index.</param>
    /// <param name="local">lldpLocPortTable: Spalte.lokalerPort.</param>
    /// <param name="addresses">lldpRemManAddrIfSubtype: timeMark.lokalerPort.index.Typ.Länge.Adresse.</param>
    /// <param name="portName">Name eines eigenen Ports aus der IF-MIB, wenn bekannt.</param>
    public static List<LldpNeighborFacts> Neighbors(List<SnmpValue> remote, List<SnmpValue> local, List<SnmpValue> addresses, Func<int, string?> portName)
    {
        var rows = new SortedDictionary<(int Port, int Index), Dictionary<int, SnmpValue>>();
        foreach (var value in remote)
        {
            // Die Zeitmarke (TimeTicks) kann über int hinausgehen; Spalte, Port und Index nicht.
            if (Suffix(value.Oid, RemTable) is not [var column, _, var port, var index] || column > 64 || port > int.MaxValue || index > int.MaxValue)
                continue;
            if (!rows.TryGetValue(((int)port, (int)index), out var row))
                rows[((int)port, (int)index)] = row = [];
            row[(int)column] = value;
        }

        var localPorts = new Dictionary<int, Dictionary<int, SnmpValue>>();
        foreach (var value in local)
        {
            if (Suffix(value.Oid, LocPortTable) is not [var column, var port] || column > 64 || port > int.MaxValue)
                continue;
            if (!localPorts.TryGetValue((int)port, out var row))
                localPorts[(int)port] = row = [];
            row[(int)column] = value;
        }
        string LocalName(int port)
        {
            if (portName(port) is { } name)
                return name;
            if (localPorts.TryGetValue(port, out var row))
            {
                // Untertyp 1 (Alias), 5 (Name) und 7 (lokal) sind lesbare Namen; sonst die Beschreibung.
                var subtype = row.GetValueOrDefault(2)?.AsNumber();
                var id = row.GetValueOrDefault(3) is { } idValue ? SnmpCollector.Identifier(subtype, idValue, port: true) : null;
                var description = row.GetValueOrDefault(4)?.AsText();
                if (id is not null && subtype is 1 or 5 or 7)
                    return id;
                if (!string.IsNullOrWhiteSpace(description))
                    return description;
                if (id is not null)
                    return id;
            }
            return port.ToString(CultureInfo.InvariantCulture);
        }

        var management = new Dictionary<(int Port, int Index), string>();
        foreach (var value in addresses)
        {
            // Index: timeMark.port.index.subtype.länge.a.b.c.d (manche Geräte lassen die Länge weg).
            var parts = Suffix(value.Oid, ManAddrIfSubtype);
            if (parts is null || parts.Length < 8 || parts[3] != 1)
                continue;
            var octets = parts.Length == 9 && parts[4] == 4 ? parts[5..9] : parts.Length == 8 ? parts[4..8] : null;
            if (octets is not null && octets.All(o => o is >= 0 and <= 255) && parts[1] <= int.MaxValue && parts[2] <= int.MaxValue)
                management.TryAdd(((int)parts[1], (int)parts[2]), string.Join(".", octets));
        }

        var result = new List<LldpNeighborFacts>();
        foreach (var ((port, index), row) in rows)
        {
            string? Text(int column) => row.GetValueOrDefault(column)?.AsText() is { Length: > 0 } text ? text : null;
            var chassis = row.GetValueOrDefault(5) is { } chassisValue ? SnmpCollector.Identifier(row.GetValueOrDefault(4)?.AsNumber(), chassisValue) : null;
            var portId = row.GetValueOrDefault(7) is { } portValue ? SnmpCollector.Identifier(row.GetValueOrDefault(6)?.AsNumber(), portValue, port: true) : null;
            var capabilities = Capabilities(row.GetValueOrDefault(12)) is var enabled && enabled != LldpCapabilities.None
                ? enabled : Capabilities(row.GetValueOrDefault(11));
            if (chassis is null && Text(9) is null)
                continue;
            result.Add(new LldpNeighborFacts(LocalName(port), chassis, portId, Text(8), Text(9), Text(10), management.GetValueOrDefault((port, index)), capabilities));
        }
        return result;
    }

    /// <summary>LldpSystemCapabilitiesMap: BITS, das höchste Bit des ersten Bytes ist "other".</summary>
    private static LldpCapabilities Capabilities(SnmpValue? value)
    {
        if (value?.AsBytes() is not [var bits, ..])
            return LldpCapabilities.None;
        var result = LldpCapabilities.None;
        for (var bit = 0; bit < 8; bit++)
            if ((bits & (0x80 >> bit)) != 0)
                result |= (LldpCapabilities)(1 << bit);
        return result;
    }

    /// <summary>
    /// Einträge der MAC-Tabelle: Index VLAN.m1…m6 (Q-BRIDGE) oder m1…m6 (BRIDGE), Wert der Bridge-Port. Eigene (4) und ungültige (2)
    /// Einträge, Port 0 und Multicast-Adressen fallen weg.
    /// </summary>
    /// <param name="keepUnnamed">
    /// Einträge an Bridge-Ports ohne Namen mit ihrer Nummer behalten. Nur, wenn der Switch keine Zuordnung zu Schnittstellen meldet;
    /// sonst ist ein Port ohne Namen keine Buchse (die CPU-Schnittstelle von FASTPATH an Bridge-Port 65 mit der eigenen MAC).
    /// </param>
    public static List<MacTableEntry> MacTable(IEnumerable<(string Index, long? Port, long? Status)> entries, bool withVlan, Func<int, string?> portName,
        bool keepUnnamed = true)
    {
        var result = new List<MacTableEntry>();
        var seen = new HashSet<(string, string, int?)>();
        foreach (var (index, port, status) in entries)
        {
            if (port is not (> 0 and <= int.MaxValue) || status is 2 or 4)
                continue;
            var parts = index.Split('.');
            if (parts.Length != (withVlan ? 7 : 6) || !parts.All(p => int.TryParse(p, CultureInfo.InvariantCulture, out var n) && n >= 0))
                continue;
            var bytes = parts[(withVlan ? 1 : 0)..].Select(p => int.Parse(p, CultureInfo.InvariantCulture)).ToArray();
            if (bytes.Any(b => b > 255) || (bytes[0] & 0x01) != 0)
                continue;
            var mac = WakeOnLan.Format([.. bytes.Select(b => (byte)b)]);
            int? vlan = withVlan ? int.Parse(parts[0], CultureInfo.InvariantCulture) : null;
            var name = portName((int)port.Value) ?? (keepUnnamed ? port.Value.ToString(CultureInfo.InvariantCulture) : null);
            if (name is not null && seen.Add((name, mac, vlan)))
                result.Add(new MacTableEntry(name, mac, vlan));
        }
        return result;
    }

    /// <summary>Die Zahlen nach der Wurzel; null, wenn eine keine Zahl ist.</summary>
    private static long[]? Suffix(string oid, string root)
    {
        if (!oid.StartsWith(root + ".", StringComparison.Ordinal))
            return null;
        var parts = oid[(root.Length + 1)..].Split('.');
        var numbers = new long[parts.Length];
        for (var i = 0; i < parts.Length; i++)
            if (!long.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out numbers[i]) || numbers[i] > uint.MaxValue)
                return null;
        return numbers;
    }
}
