using System.Text.RegularExpressions;

namespace Inventory.Core;

/// <summary>
/// Ein Suchtext, wie ihn die Suchfelder verstehen: Leerzeichen trennt Begriffe, die alle passen müssen (und), jeder in
/// irgendeinem der durchsuchten Werte. Ohne * passt ein Begriff, wenn er im Wert vorkommt; mit * muss der ganze Wert
/// passen, * steht für beliebig viele Zeichen ("10.0.1.*", "*laptop*"). Groß- und Kleinschreibung zählt nicht.
/// </summary>
public sealed class SearchTerms
{
    private readonly (string Text, Regex? Pattern)[] _terms;

    private SearchTerms((string, Regex?)[] terms) => _terms = terms;

    public IReadOnlyList<string> Terms => [.. _terms.Select(t => t.Text)];

    /// <summary>Null, wenn der Text keinen Begriff enthält (leer oder nur Leerzeichen).</summary>
    public static SearchTerms? Parse(string? query)
    {
        var terms = (query ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Where(t => t.Trim('*').Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(t => (t, t.Contains('*') ? Wildcard(t) : null))
            .ToArray();
        return terms.Length == 0 ? null : new SearchTerms(terms);
    }

    /// <summary>Ein * steht für beliebig viele Zeichen, der Rest gilt wörtlich; der ganze Wert muss passen.</summary>
    public static string WildcardPattern(string pattern) => "^" + string.Join(".*", pattern.Split('*').Select(Regex.Escape)) + "$";

    public const RegexOptions WildcardOptions = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    private static Regex Wildcard(string pattern) => new(WildcardPattern(pattern), WildcardOptions, TimeSpan.FromMilliseconds(200));

    public int Count => _terms.Length;

    /// <summary>Passt der Begriff Nummer <paramref name="index"/> auf den Wert?</summary>
    public bool Matches(int index, string? value)
    {
        if (string.IsNullOrEmpty(value))
            return false;
        var (text, pattern) = _terms[index];
        if (pattern is null)
            return value.Contains(text, StringComparison.OrdinalIgnoreCase);
        try
        {
            return pattern.IsMatch(value);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }

    /// <summary>Jeder Begriff passt auf mindestens einen der Werte.</summary>
    public bool MatchesAll(params string?[] values) => MatchesAll((IEnumerable<string?>)values);

    public bool MatchesAll(IEnumerable<string?> values)
    {
        var list = values as IReadOnlyList<string?> ?? [.. values];
        for (var i = 0; i < _terms.Length; i++)
        {
            var found = false;
            foreach (var value in list)
                if (Matches(i, value))
                {
                    found = true;
                    break;
                }
            if (!found)
                return false;
        }
        return true;
    }
}
