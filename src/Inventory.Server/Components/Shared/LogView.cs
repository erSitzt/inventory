using System.Text.RegularExpressions;
using Inventory.Contracts;
using Inventory.Core.Model;

namespace Inventory.Server.Components.Shared;

/// <summary>Eine Zeile im Viewer: Art (Fehler, Warnung), ob nur Kontext, und wie viele Zeilen davor ausgelassen sind.</summary>
public sealed record LogViewLine(LogLine Line, LogLineKind Kind, bool IsContext, int SkippedBefore);

public enum LogLineKind
{
    Normal,
    Warning,
    Error,
}

/// <summary>Filtert die gelesenen Zeilen im Browser: Text oder /Regex/, nur Fehler bzw. Fehler und Warnungen, mit Kontext.</summary>
public static class LogView
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMilliseconds(250);

    /// <summary>"/…/" ist ein Regex, alles andere Text; ohne Rücksicht auf Groß- und Kleinschreibung. Ungültig = null und <paramref name="invalid"/>.</summary>
    public static Regex? Filter(string? text, out bool invalid)
    {
        invalid = false;
        if (string.IsNullOrWhiteSpace(text))
            return null;
        var value = text.Trim();
        var isRegex = value.Length > 2 && value.StartsWith('/') && value.EndsWith('/');
        try
        {
            return new Regex(isRegex ? value[1..^1] : Regex.Escape(value), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, Timeout);
        }
        catch (ArgumentException)
        {
            invalid = true;
            return null;
        }
    }

    /// <summary>Fehler- und Warnmuster einer Quelle (oder die Vorgaben); ungültige fallen auf die Vorgabe zurück.</summary>
    public static (Regex Error, Regex Warning) Patterns(LogSource? source) =>
        (Safe(source?.ErrorPattern, LogQueries.DefaultErrorPattern), Safe(source?.WarningPattern, LogQueries.DefaultWarningPattern));

    public static LogLineKind Kind(string text, Regex error, Regex warning) =>
        Is(error, text) ? LogLineKind.Error : Is(warning, text) ? LogLineKind.Warning : LogLineKind.Normal;

    /// <summary>
    /// Die Zeilen, die zu Filter und Ebene passen, mit <paramref name="context"/> Zeilen davor und danach. Ohne Filter und Ebene alle.
    /// Lücken zwischen den gezeigten Zeilen stehen in <see cref="LogViewLine.SkippedBefore"/>.
    /// </summary>
    public static List<LogViewLine> Visible(IReadOnlyList<LogLine> lines, Regex? filter, LogLineKind minimum, int context, Regex error, Regex warning)
    {
        var kinds = lines.Select(l => Kind(l.Text, error, warning)).ToList();
        var filtering = filter is not null || minimum != LogLineKind.Normal;
        if (!filtering)
            return [.. lines.Select((l, i) => new LogViewLine(l, kinds[i], false, 0))];
        var keep = new Dictionary<int, bool>();
        for (var i = 0; i < lines.Count; i++)
        {
            if ((filter is null || Is(filter, lines[i].Text)) && kinds[i] >= minimum)
            {
                keep[i] = true;
                for (var d = 1; d <= context; d++)
                {
                    keep.TryAdd(i - d, false);
                    keep.TryAdd(i + d, false);
                }
            }
        }
        var result = new List<LogViewLine>();
        var last = -1;
        foreach (var i in keep.Keys.Where(k => k >= 0 && k < lines.Count).Order())
        {
            result.Add(new LogViewLine(lines[i], kinds[i], !keep[i], last < 0 ? 0 : i - last - 1));
            last = i;
        }
        return result;
    }

    private static bool Is(Regex regex, string text)
    {
        try
        {
            return regex.IsMatch(text);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }

    private static Regex Safe(string? pattern, string fallback)
    {
        try
        {
            return new Regex(string.IsNullOrWhiteSpace(pattern) ? fallback : pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, Timeout);
        }
        catch (ArgumentException)
        {
            return new Regex(fallback, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, Timeout);
        }
    }
}
