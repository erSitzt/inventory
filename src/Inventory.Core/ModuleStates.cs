using System.Globalization;
using System.Text.RegularExpressions;
using Inventory.Core.Abstractions;
using Inventory.Core.Model;

namespace Inventory.Core;

/// <summary>
/// Der Zustand eines Moduls, den der Switch nicht meldet: Die 2930M meldet über die ENTITY-STATE-MIB nur die Module ihres Masters,
/// für die übrigen Mitglieder nur Gehäuse, Netzteile und Lüfter. Hat ein Port des Moduls Link (beim Stacking-Modul ein Stacking-Port),
/// läuft es; sonst bleibt der Zustand unbekannt (ein Modul ohne Kabel kann auch defekt sein).
/// </summary>
public static partial class ModuleStates
{
    public static List<DevicePartFacts> Infer(IReadOnlyList<DevicePartFacts> parts, IReadOnlyList<SwitchPortFacts> ports, StackFacts? stack)
    {
        var up = ports.Where(p => p.Up == true && !p.Aggregate).Select(p => p.Name).ToList();
        return [.. parts.Select(p => p.Kind == DevicePartKind.Module && p.State == DevicePartState.Unknown && Works(p, up, stack) ? p with { State = DevicePartState.Ok } : p)];
    }

    private static bool Works(DevicePartFacts module, List<string> up, StackFacts? stack)
    {
        if (IsStacking(module.Name))
            return stack?.Ports.Any(p => p.Member == (module.Member ?? 1) && p.Up == true) == true;
        // Ein Schacht-Modul heißt wie sein Schacht ("A"), seine Ports "2/A1" (im Stack) bzw. "A1".
        if (BayLetter().IsMatch(module.Name))
            return up.Any(name => OnBay(name, module.Member, module.Name));
        // Der feste Port-Block "2/1-48,A": die Ports 1 bis 48 des Mitglieds, mit dem Buchstaben auch die des Schachts.
        if (Block().Match(module.Name) is { Success: true } block)
        {
            var member = block.Groups[1].Success ? int.Parse(block.Groups[1].Value, CultureInfo.InvariantCulture) : module.Member;
            var (first, last) = (int.Parse(block.Groups[2].Value, CultureInfo.InvariantCulture), int.Parse(block.Groups[3].Value, CultureInfo.InvariantCulture));
            var bay = block.Groups[4].Success ? block.Groups[4].Value : null;
            return up.Any(name => Number(name, member) is { } n && n >= first && n <= last || bay is not null && OnBay(name, member, bay));
        }
        return false;
    }

    private static bool IsStacking(string name) =>
        name.Equals("STK", StringComparison.OrdinalIgnoreCase) || name.StartsWith("Stack", StringComparison.OrdinalIgnoreCase);

    /// <summary>Der Port liegt im Schacht: "2/A1" für Mitglied 2, Schacht A; ohne Mitglied "A1".</summary>
    private static bool OnBay(string port, int? member, string bay)
    {
        var prefix = member is { } m ? $"{m.ToString(CultureInfo.InvariantCulture)}/{bay}" : bay;
        return port.Length > prefix.Length && port.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && port[prefix.Length..].All(char.IsAsciiDigit);
    }

    /// <summary>Die Nummer eines festen Ports: "2/17" für Mitglied 2 ergibt 17, ohne Mitglied "17"; sonst null.</summary>
    private static int? Number(string port, int? member)
    {
        var rest = member is { } m ? port.StartsWith($"{m.ToString(CultureInfo.InvariantCulture)}/", StringComparison.Ordinal) ? port[(port.IndexOf('/') + 1)..] : null : port;
        return rest is { Length: > 0 } && rest.All(char.IsAsciiDigit) ? int.Parse(rest, CultureInfo.InvariantCulture) : null;
    }

    [GeneratedRegex("^[A-Z]$")]
    private static partial Regex BayLetter();

    [GeneratedRegex(@"^(?:(\d+)/)?(\d+)-(\d+)(?:,([A-Z]))?$")]
    private static partial Regex Block();
}
