using System.Globalization;
using System.Text.RegularExpressions;
using Inventory.Core.Model;

namespace Inventory.Core;

/// <summary>Bei Dual-Personality-Ports: welche Hälfte die Kachel zeigt.</summary>
public enum ComboHalf
{
    None = 0,
    /// <summary>Die RJ45-Buchse.</summary>
    Jack = 1,
    /// <summary>Der SFP-Käfig daneben.</summary>
    Cage = 2,
}

/// <summary>Abstand vor einer Gruppe.</summary>
public enum SwitchGap
{
    Normal = 0,
    /// <summary>Ohne eigenen Abstand: die Gruppe davor läuft weiter.</summary>
    Join = 1,
    /// <summary>Abgesetzt.</summary>
    Apart = 2,
}

public enum SwitchItemType
{
    Ports = 0,
    Bay = 1,
    Part = 2,
}

/// <summary>Ein Platz an der Front: Buchse oder Käfig mit der aufgedruckten Nummer.</summary>
/// <param name="Port">Der Port, wie der Switch ihn nennt; null = er meldet ihn nicht (leerer Modulschacht, abgeschaltete Hälfte …).</param>
/// <param name="Kind"><see cref="SwitchLayoutKind"/> ohne combo.</param>
/// <param name="Lanes">
/// Bei einem QSFP-Käfig die Lanes, die der Switch meldet, wenn er aufgeteilt werden kann oder aufgeteilt ist (Breakout:
/// 1/1/49:1 bis :4, Ten-GigabitEthernet1/0/50:1 …); leer = keine.
/// </param>
public sealed record SwitchSlot(string Number, string? Port, string Kind, ComboHalf Half = ComboHalf.None, IReadOnlyList<string>? Lanes = null)
{
    public IReadOnlyList<string> Lanes { get; init; } = Lanes ?? [];
}

/// <summary>
/// Nebeneinanderliegende Plätze, je Spalte von oben gezählt (in zwei Reihen die ungeraden oben); <paramref name="ByRow"/>:
/// zeilenweise gezählt. <paramref name="Bottom"/>: eine Reihe auf Höhe der unteren.
/// </summary>
public sealed record SwitchSlotGroup(int Rows, IReadOnlyList<SwitchSlot> Slots, SwitchGap Gap, bool ByRow = false, bool Bottom = false)
{
    public int Columns => (Slots.Count + Rows - 1) / Rows;
}

/// <summary>Ein Element einer Seite: Ports, ein Modulschacht mit seinen Ports oder ein Teil wie ein Netzteil.</summary>
/// <param name="Name">Beim Schacht seine Bezeichnung, beim Teil <see cref="SwitchLayoutPart"/>.</param>
/// <param name="State">Zustand laut Teileliste; null = unbekannt (nicht gelesen oder nicht gemeldet).</param>
/// <param name="Model">Modell des Moduls oder Netzteils, soweit gemeldet.</param>
/// <param name="Count">Bei zusammengefassten Teilen (alle Lüfter) ihre Zahl.</param>
public sealed record SwitchFaceItem(SwitchItemType Type, SwitchGap Gap, IReadOnlyList<SwitchSlotGroup> Groups, string? Name = null, int? Number = null,
    DevicePartState? State = null, string? Model = null, int Count = 0);

/// <summary>Ein Switch bzw. ein Stack-Mitglied mit Vorder- und Rückseite nach seiner Vorlage.</summary>
/// <param name="Member">Mitglied im Stack; null = einzelner Switch.</param>
public sealed record SwitchPanel(int? Member, string? Model, SwitchLayout Layout, IReadOnlyList<SwitchFaceItem> Front, IReadOnlyList<SwitchFaceItem> Rear)
{
    /// <summary>Breite der Vorderseite in Kacheln (QSFP-Käfige sind breiter), danach richtet sich die Kachelgröße.</summary>
    public double Columns => Front.SelectMany(i => i.Groups).Sum(g => g.Columns * (g.Slots.FirstOrDefault()?.Kind is SwitchLayoutKind.Qsfp or SwitchLayoutKind.Qsfp28 ? 1.5 : 1));

    /// <summary>Abstände zwischen den Gruppen der Vorderseite.</summary>
    public int Gaps => Front.SelectMany(i => i.Groups).Count(g => g.Gap != SwitchGap.Join) + Front.Count(i => i.Type != SwitchItemType.Ports);
}

/// <param name="Placed">Die Ports, die eine Vorlage verortet; die übrigen zeigt die Oberfläche wie bisher geschätzt.</param>
public sealed record SwitchFront(IReadOnlyList<SwitchPanel> Panels, IReadOnlySet<string> Placed)
{
    public static SwitchFront None { get; } = new([], new HashSet<string>());
}

/// <summary>Ein Teil des Switches, wie die Teileliste ihn meldet (Netzteil, Lüfter, Modul).</summary>
public sealed record SwitchPartInfo(int? Member, DevicePartKind Kind, string Name, string? Model, DevicePartState State);

/// <summary>Legt die gemeldeten Ports und Teile eines Switches bzw. jedes Stack-Mitglieds auf die Vorlage seines Modells.</summary>
public static partial class SwitchFaces
{
    /// <param name="model">Modell des Switches; bei Stacks gilt das des Mitglieds, sonst dieses.</param>
    /// <param name="members">Die Mitglieder eines Stacks in der Reihenfolge der Zeichnung; leer = einzelner Switch.</param>
    /// <param name="ports">Die Ports, die der Switch meldet (Portliste, MAC-Tabelle, LLDP).</param>
    public static SwitchFront Build(string? model, IReadOnlyList<(int Number, string? Model)> members, IEnumerable<string> ports,
        IReadOnlyList<SwitchPartInfo> parts, IReadOnlyList<SwitchLayout>? layouts = null)
    {
        var known = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var port in ports)
            known.TryAdd(Key(port), port);
        var placed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var panels = new List<SwitchPanel>();
        var units = members.Count > 0
            ? members.Select(m => ((int?)m.Number, m.Model ?? model))
            : [((int?)null, model)];
        foreach (var (member, unitModel) in units)
        {
            if (SwitchLayouts.Find(unitModel, layouts) is not { } layout)
                continue;
            var own = parts.Where(p => member is null || p.Member == member).ToList();
            var context = new Unit(layout, member ?? 1, known, placed, own);
            panels.Add(new SwitchPanel(member, unitModel, layout, Side(layout.Front, context), Side(layout.Rear, context)));
        }
        return panels.Count == 0 ? SwitchFront.None : new SwitchFront(panels, placed);
    }

    /// <summary>Die Elemente einer Seite; ein Block unter dem vorigen wird mit ihm eine Gruppe, zeilenweise gezählt.</summary>
    private static List<SwitchFaceItem> Side(IReadOnlyList<SwitchLayoutItem> items, Unit unit)
    {
        var side = new List<SwitchFaceItem>();
        foreach (var item in items)
        {
            var face = unit.Item(item);
            if (item.Below && side.Count > 0 && side[^1].Groups is [var above] && face.Groups is [var below])
                side[^1] = side[^1] with { Groups = [new SwitchSlotGroup(2, [.. above.Slots, .. below.Slots], above.Gap, ByRow: true)] };
            else
                side.Add(face);
        }
        return side;
    }

    private sealed class Unit(SwitchLayout layout, int member, Dictionary<string, string> known, HashSet<string> placed, List<SwitchPartInfo> parts)
    {
        public SwitchFaceItem Item(SwitchLayoutItem item)
        {
            var gap = item.Join ? SwitchGap.Join : item.Apart ? SwitchGap.Apart : SwitchGap.Normal;
            if (item.Part == SwitchLayoutPart.Management)
                return Management(gap);
            if (item.Part is { } part)
                return Part(item, part, gap);
            var groups = item.Ports is null ? [] : Groups(item, gap);
            if (item.Bay is not { } bay)
                return new SwitchFaceItem(SwitchItemType.Ports, gap, groups);
            // Das Modul im Schacht: ein Teil, dessen Name die Bezeichnung als eigenes Wort trägt ("A", "Expansion Module A Bay").
            var module = parts.FirstOrDefault(p => p.Kind == DevicePartKind.Module && !Stacking(p)
                && Words().Split(p.Name).Contains(bay, StringComparer.OrdinalIgnoreCase));
            return new SwitchFaceItem(SwitchItemType.Bay, gap, groups, bay, State: module?.State, Model: module?.Model);
        }

        private List<SwitchSlotGroup> Groups(SwitchLayoutItem item, SwitchGap gap)
        {
            var numbers = SwitchLayouts.Numbers(item.Ports!);
            var patterns = item.Names ?? layout.Names;
            var size = item.Columns > 0 ? item.Columns * item.Rows : numbers.Count;
            var groups = new List<SwitchSlotGroup>();
            for (var start = 0; start < numbers.Count; start += size)
            {
                var chunk = numbers.Skip(start).Take(size).Select(n => (Number: n, Port: Resolve(patterns, n))).ToList();
                var first = start == 0 ? gap : SwitchGap.Normal;
                if (item.Kind == SwitchLayoutKind.Combo)
                {
                    // Dual-Personality: die Buchsen, direkt daneben die SFP-Käfige derselben Nummern.
                    groups.Add(new SwitchSlotGroup(item.Rows, [.. chunk.Select(c => new SwitchSlot(c.Number, c.Port, SwitchLayoutKind.Rj45, ComboHalf.Jack))], first));
                    groups.Add(new SwitchSlotGroup(item.Rows, [.. chunk.Select(c => new SwitchSlot(c.Number, c.Port, SwitchLayoutKind.Sfp, ComboHalf.Cage))], SwitchGap.Normal));
                }
                else
                {
                    var cage = item.Kind is SwitchLayoutKind.Qsfp or SwitchLayoutKind.Qsfp28;
                    groups.Add(new SwitchSlotGroup(item.Rows, [.. chunk.Select(c => new SwitchSlot(c.Number, c.Port, item.Kind!, Lanes: cage ? Lanes(patterns, c.Number) : null))],
                        first, Bottom: item.Bottom));
                }
            }
            return groups;
        }

        private string Apply(string pattern, string number) =>
            pattern.Replace("{m}", member.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal).Replace("{n}", number, StringComparison.Ordinal);

        /// <summary>
        /// Die Lanes eines Käfigs: der Name nach einem der Muster mit ":1" bis ":8". Comware benennt die Lanes eines aufgeteilten
        /// FortyGigE-Ports nach den Einzelports (Ten-GigabitEthernet1/0/50:1), daher zählen auch die Muster der Vorlage.
        /// </summary>
        private List<string> Lanes(IReadOnlyList<string> patterns, string number)
        {
            var lanes = new List<string>();
            foreach (var pattern in patterns.Concat(layout.Names).Distinct(StringComparer.Ordinal))
            {
                var name = Apply(pattern, number);
                for (var lane = 1; lane <= 8; lane++)
                    if (known.TryGetValue(Key($"{name}:{lane}"), out var port) && !lanes.Contains(port, StringComparer.OrdinalIgnoreCase))
                        lanes.Add(port);
                if (lanes.Count > 0)
                    break;
            }
            placed.UnionWith(lanes);
            return lanes;
        }

        private string? Resolve(IReadOnlyList<string> patterns, string number)
        {
            foreach (var pattern in patterns)
            {
                var name = Apply(pattern, number);
                if (known.TryGetValue(Key(name), out var port))
                {
                    placed.Add(port);
                    return port;
                }
            }
            return null;
        }

        /// <summary>
        /// Die Verwaltungsbuchse als Port. Ein Stack meldet nur einen Verwaltungsport: Er liegt beim ersten Mitglied, bei den übrigen
        /// bleibt die Buchse leer.
        /// </summary>
        private SwitchFaceItem Management(SwitchGap gap)
        {
            var port = known.Values.Where(CablingFront.IsManagement).Where(p => !placed.Contains(p)).Order(StringComparer.OrdinalIgnoreCase).FirstOrDefault();
            if (port is not null)
                placed.Add(port);
            return new SwitchFaceItem(SwitchItemType.Ports, gap, [new SwitchSlotGroup(1, [new SwitchSlot("Mgmt", port, SwitchLayoutKind.Rj45)], gap)],
                SwitchLayoutPart.Management);
        }

        private SwitchFaceItem Part(SwitchLayoutItem item, string part, SwitchGap gap)
        {
            var kind = part switch
            {
                SwitchLayoutPart.PowerSupply => DevicePartKind.PowerSupply,
                SwitchLayoutPart.Fans => DevicePartKind.Fan,
                _ => (DevicePartKind?)null,
            };
            List<SwitchPartInfo> matching = part == SwitchLayoutPart.Stacking ? [.. parts.Where(Stacking).Take(1)]
                : kind is { } k ? [.. parts.Where(p => p.Kind == k).OrderBy(p => Trailing(p.Name) ?? int.MaxValue).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)]
                : [];
            if (kind is not null)
            {
                // Mehrere gleiche Teile der Vorlage (Netzteil 1 und 2): je eins, nach der Nummer im Namen oder der Reihenfolge.
                var same = layout.Front.Concat(layout.Rear).Where(i => i.Part == part).ToList();
                if (same.Count > 1)
                {
                    var index = same.IndexOf(item);
                    var numbered = item.Number is { } n ? matching.FirstOrDefault(p => Trailing(p.Name) == n) : null;
                    matching = numbered is not null ? [numbered] : matching.Count == same.Count ? [matching[index]] : [];
                }
            }
            return new SwitchFaceItem(SwitchItemType.Part, gap, [], part, item.Number, State(matching), matching.Count == 1 ? matching[0].Model : null, matching.Count);
        }

        /// <summary>Zusammengefasst: ein Fehler zählt, sonst OK, wenn eins läuft; leer nur, wenn alle fehlen.</summary>
        private static DevicePartState? State(List<SwitchPartInfo> matching) =>
            matching.Count == 0 ? null
            : matching.Any(p => p.State == DevicePartState.Faulty) ? DevicePartState.Faulty
            : matching.Any(p => p.State == DevicePartState.Ok) ? DevicePartState.Ok
            : matching.All(p => p.State == DevicePartState.Missing) ? DevicePartState.Missing
            : DevicePartState.Unknown;
    }

    private static bool Stacking(SwitchPartInfo part) =>
        part.Kind == DevicePartKind.Module && Words().Split(part.Name).Any(w => w.Equals("STK", StringComparison.OrdinalIgnoreCase)
            || w.StartsWith("Stack", StringComparison.OrdinalIgnoreCase));

    private static int? Trailing(string name) =>
        TrailingNumber().Match(name) is { Success: true } match ? int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) : null;

    [GeneratedRegex(@"[\s,;()/]+")]
    private static partial Regex Words();

    [GeneratedRegex(@"(\d+)\s*$")]
    private static partial Regex TrailingNumber();

    /// <summary>Portname zum Vergleich: Leerzeichen zählen einfach, der HP 1810 meldet "Port  1" (aufgefüllt) bis "Port 26".</summary>
    private static string Key(string name) => Spaces().Replace(name.Trim(), " ");

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
