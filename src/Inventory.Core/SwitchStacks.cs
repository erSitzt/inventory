using Inventory.Core.Model;

namespace Inventory.Core;

/// <summary>Ein Stack mit Mitgliedern, Stacking-Kabeln und der Form, die sich aus den Kabeln ergibt.</summary>
public sealed record SwitchStack(StackKind Kind, IReadOnlyList<StackMember> Members, IReadOnlyList<StackCable> Cables, StackShape Shape);

/// <summary>
/// Ein Stacking-Kabel von <paramref name="From"/> zum Mitglied <paramref name="ToMember"/>; <paramref name="To"/> ist dessen Port, wenn er
/// sich bestimmen ließ. Ohne <paramref name="ToMember"/> ein Port, an dem nichts angeschlossen ist. <paramref name="Disputed"/>: das
/// andere Ende meldet einen anderen Nachbarn (veraltete oder widersprüchliche Tabelle); dann zählt das Kabel nicht als verbunden.
/// </summary>
public sealed record StackCable(StackPort From, int? ToMember, StackPort? To, bool Disputed = false)
{
    /// <summary>Port am anderen Ende: gemeldet (HPE) oder gefunden (IRF).</summary>
    public int? ToPort => To?.Port ?? From.NeighborPort;

    /// <summary>Beide Enden melden Link (oder sagen nichts dazu), und das andere Ende widerspricht nicht.</summary>
    public bool Up => ToMember is not null && !Disputed && From.Up != false && To?.Up != false;
}

/// <summary>
/// Ein Stacking-Kabel als Linie in der Port-Ansicht, von Anschluss zu Anschluss: bei IRF zwischen den Front-Ports, die zu IRF-Ports gebunden
/// sind, sonst hinten zwischen den Ports der Stacking-Module.
/// </summary>
/// <param name="From">Anschluss, siehe <see cref="SwitchStacks.PortEnd"/> und <see cref="SwitchStacks.ModuleEnd"/>.</param>
public sealed record StackLine(bool Rear, string From, string To, StackCable Cable);

/// <summary>Wie die Mitglieder verkabelt sind. Entscheidend: ob der Ausfall eines Kabels den Stack teilt.</summary>
public enum StackShape
{
    /// <summary>Jedes Mitglied hat genau zwei Kabel, im Kreis: ein Kabel darf ausfallen.</summary>
    Ring,
    /// <summary>Mehr Kabel als ein Ring, ohne ein einzelnes, an dem alles hängt: ein Kabel darf ausfallen.</summary>
    Mesh,
    /// <summary>Mindestens ein Kabel teilt den Stack, wenn es ausfällt.</summary>
    Chain,
    /// <summary>Nicht alle vorhandenen Mitglieder sind verbunden: der Stack ist schon geteilt.</summary>
    Split,
}

public static class SwitchStacks
{
    public static SwitchStack Build(StackKind kind, IReadOnlyList<StackMember> members, IReadOnlyList<StackPort> ports)
    {
        var cables = Cables(ports);
        return new SwitchStack(kind, [.. members.OrderBy(m => m.Number)], cables, ShapeOf(members, cables));
    }

    /// <summary>Anschluss an einem Front-Port (IRF), wie der Switch ihn nennt.</summary>
    public static string PortEnd(string port) => "port:" + port;

    /// <summary>Anschluss am Stacking-Modul: Port <paramref name="port"/> des Mitglieds <paramref name="member"/>.</summary>
    public static string ModuleEnd(int member, int port) => FormattableString.Invariant($"stk:{member}.{port}");

    /// <summary>
    /// Reihenfolge zum Zeichnen: dem Ring folgen, damit verbundene Mitglieder untereinander liegen und ihre Kabel gerade nach unten gehen; nur
    /// das Kabel, das den Ring schließt, läuft außen herum. Begonnen wird beim kleinsten Mitglied, bei einer Kette an ihrem Ende, und zuerst
    /// über Port 1. Kabel ohne Link zählen mit: Sie liegen ja noch. Mitglieder ohne Kabel folgen nach Nummer.
    /// </summary>
    public static IReadOnlyList<int> Order(SwitchStack stack)
    {
        var numbers = stack.Members.Select(m => m.Number).Distinct().Order().ToList();
        var known = numbers.ToHashSet();
        var ends = new List<(int Member, int Port, int Other)>();
        foreach (var cable in stack.Cables)
            if (cable.ToMember is { } to && to != cable.From.Member && !cable.Disputed && known.Contains(cable.From.Member) && known.Contains(to))
            {
                ends.Add((cable.From.Member, cable.From.Port, to));
                ends.Add((to, cable.ToPort ?? int.MaxValue, cable.From.Member));
            }
        var neighbors = numbers.ToDictionary(n => n, n => ends.Where(e => e.Member == n).OrderBy(e => e.Port).Select(e => e.Other).Distinct().ToList());
        var order = new List<int>();
        var seen = new HashSet<int>();
        while (order.Count < numbers.Count)
        {
            var rest = numbers.Where(n => !seen.Contains(n)).ToList();
            // Eine Kette beginnt an einem Ende (nur ein Nachbar unter den übrigen), ein Ring beim kleinsten verkabelten Mitglied;
            // Mitglieder ohne Kabel kommen erst, wenn kein verkabeltes mehr übrig ist.
            var current = rest.FirstOrDefault(n => neighbors[n].Count(o => !seen.Contains(o)) == 1,
                rest.FirstOrDefault(n => neighbors[n].Count > 0, rest[0]));
            while (seen.Add(current))
            {
                order.Add(current);
                current = neighbors[current].FirstOrDefault(o => !seen.Contains(o), current);
            }
        }
        return order;
    }

    /// <summary>
    /// Ordnet die Mitglieder eines Standorts nach ihrer Höheneinheit, die oberste zuerst, wie sie im Schrank hängen. Sie tauschen dabei nur
    /// untereinander die Plätze, die sie in <paramref name="order"/> haben; Mitglieder ohne Standort oder ohne Höheneinheit bleiben, wo sie sind.
    /// </summary>
    public static IReadOnlyList<int> Arrange(IReadOnlyList<int> order, IReadOnlyDictionary<int, (string Location, int? RackUnit)> places)
    {
        var result = order.ToArray();
        var placed = order.Select((member, index) => (member, index))
            .Where(x => places.TryGetValue(x.member, out var place) && place.RackUnit is not null)
            .GroupBy(x => places[x.member].Location.Trim(), StringComparer.OrdinalIgnoreCase);
        foreach (var location in placed)
        {
            var slots = location.Select(x => x.index).ToList();
            var members = location.Select(x => x.member).OrderByDescending(m => places[m].RackUnit).ToList();
            for (var i = 0; i < slots.Count; i++)
                result[slots[i]] = members[i];
        }
        return result;
    }

    /// <summary>
    /// Die Linien der Kabel mit einem Mitglied am anderen Ende. Bei IRF verbinden sie die gebundenen Front-Ports; sind einem IRF-Port mehrere
    /// gebunden, werden sie der Reihe nach gepaart (welches Kabel genau welche zwei verbindet, meldet der Switch nicht). Ohne bekannte Ports am
    /// anderen Ende bleibt das Kabel ohne Linie; es steht weiter in der Tabelle der Geräteseite.
    /// </summary>
    public static IReadOnlyList<StackLine> Lines(SwitchStack stack)
    {
        var lines = new List<StackLine>();
        foreach (var cable in stack.Cables)
        {
            if (cable.ToMember is not { } to)
                continue;
            if (stack.Kind == StackKind.Irf)
            {
                var from = Bound(cable.From.Interfaces);
                var other = Bound(cable.To?.Interfaces);
                for (var i = 0; i < Math.Min(from.Length, other.Length); i++)
                    lines.Add(new StackLine(false, PortEnd(from[i]), PortEnd(other[i]), cable));
            }
            else if (cable.ToPort is { } port)
                lines.Add(new StackLine(true, ModuleEnd(cable.From.Member, cable.From.Port), ModuleEnd(to, port), cable));
        }
        return lines;
    }

    private static string[] Bound(string? interfaces) =>
        interfaces is { Length: > 0 } ? interfaces.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries) : [];

    /// <summary>
    /// Fasst die Ports zu Kabeln zusammen: zwei Ports, die einander als Nachbarn nennen, sind ein Kabel. HPE nennt Mitglied und Port am
    /// anderen Ende, IRF nur das Mitglied; dort verbindet ein Kabel IRF-Port 1 des einen mit IRF-Port 2 des anderen.
    /// </summary>
    public static List<StackCable> Cables(IReadOnlyList<StackPort> ports)
    {
        var byKey = ports.GroupBy(p => (p.Member, p.Port)).ToDictionary(g => g.Key, g => g.First());
        var used = new HashSet<(int, int)>();
        var cables = new List<StackCable>();
        foreach (var port in byKey.Values.OrderBy(p => p.Member).ThenBy(p => p.Port))
        {
            if (!used.Add((port.Member, port.Port)))
                continue;
            if (port.NeighborMember is not { } other)
            {
                cables.Add(new StackCable(port, null, null));
                continue;
            }
            StackPort? peer;
            if (port.NeighborPort is { } peerPort)
            {
                // Gepaart wird nur, wenn der genannte Port zurückzeigt.
                peer = byKey.GetValueOrDefault((other, peerPort)) is { } remote && remote.NeighborMember == port.Member && remote.NeighborPort == port.Port
                    && !used.Contains((remote.Member, remote.Port)) ? remote : null;
            }
            else
            {
                // IRF verbindet immer IRF-Port 1 mit IRF-Port 2 des Nachbarn; ein gleichnamiger Port am anderen Ende passt nicht.
                peer = byKey.GetValueOrDefault((other, 3 - port.Port)) is { } remote && remote.NeighborMember == port.Member
                    && !used.Contains((remote.Member, remote.Port)) ? remote : null;
            }
            if (peer is not null)
                used.Add((peer.Member, peer.Port));
            // Meldet das andere Mitglied Ports, aber keiner passt, widerspricht es; meldet es keine (fehlt), bleibt es offen.
            var disputed = peer is null && (port.NeighborPort is { } named ? byKey.ContainsKey((other, named)) : byKey.Keys.Any(k => k.Member == other));
            cables.Add(new StackCable(port, other, peer, disputed));
        }
        return cables;
    }

    /// <summary>Form des Stacks aus den Kabeln mit Link zwischen vorhandenen Mitgliedern.</summary>
    public static StackShape ShapeOf(IReadOnlyList<StackMember> members, IReadOnlyList<StackCable> cables)
    {
        var present = members.Where(m => m.Role != StackRole.Missing).Select(m => m.Number).ToHashSet();
        var edges = cables.Where(c => c.Up && c.ToMember is { } to && to != c.From.Member && present.Contains(c.From.Member) && present.Contains(to))
            .Select(c => (A: c.From.Member, B: c.ToMember!.Value)).ToList();
        if (present.Count < 2 || !Connected(present, edges))
            return StackShape.Split;
        var degree = present.ToDictionary(m => m, m => edges.Count(e => e.A == m || e.B == m));
        if (edges.Count == present.Count && degree.Values.All(d => d == 2))
            return StackShape.Ring;
        // Ein Kabel, ohne das der Rest nicht mehr zusammenhängt, ist ein Einzelpunkt: dann eine Kette, auch bei vielen Kabeln.
        for (var i = 0; i < edges.Count; i++)
            if (!Connected(present, [.. edges.Where((_, j) => j != i)]))
                return StackShape.Chain;
        return StackShape.Mesh;
    }

    private static bool Connected(HashSet<int> members, List<(int A, int B)> edges)
    {
        var seen = new HashSet<int> { members.First() };
        var queue = new Queue<int>(seen);
        while (queue.TryDequeue(out var member))
            foreach (var (a, b) in edges)
            {
                var next = a == member ? b : b == member ? a : -1;
                if (next >= 0 && seen.Add(next))
                    queue.Enqueue(next);
            }
        return members.IsSubsetOf(seen);
    }
}
