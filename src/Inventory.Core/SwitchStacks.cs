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
