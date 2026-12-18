using System.Text.RegularExpressions;

namespace Inventory.Core.Pdq;

/// <summary>Ordnet PDQ-Pakete der installierten Software zu ("Programme und Features"), über die Wörter des Namens.</summary>
public static class PdqSoftware
{
    // Wörter, die über das Programm nichts sagen: Architektur, Edition, Paket-Vokabular.
    private static readonly HashSet<string> Noise = new(
        ["x64", "x86", "64bit", "32bit", "64-bit", "32-bit", "enterprise", "for", "business", "app", "client", "install", "installation", "setup",
         "silent", "the", "and", "with", "mit", "ohne", "neu", "new", "msi", "exe"], StringComparer.OrdinalIgnoreCase);

    private static readonly Regex Separators = new(@"[^\p{L}\p{N}+#.]+");
    private static readonly Regex VersionNumber = new(@"^v?\d+(\.\d+)+$");
    private static readonly Regex Remover = new(@"\b(uninstall|deinstall|deinstallieren|remove|entfernen|delete)\b", RegexOptions.IgnoreCase);

    /// <summary>Kennzeichnende Wörter in Kleinbuchstaben: ohne Klammerzusätze, Versionsnummern und Füllwörter.</summary>
    public static HashSet<string> Words(string name) =>
        // "64-bit" würde am Bindestrich zerfallen; als "64bit" ist es ein Füllwort.
        [.. Separators.Split(Regex.Replace(Regex.Replace(name.ToLowerInvariant(), @"\b(32|64)-bit\b", "$1bit"), @"\(.*?\)", " "))
            .Select(w => w.Trim('.'))
            .Where(w => w.Length > 0 && !VersionNumber.IsMatch(w) && !Noise.Contains(w))];

    /// <summary>Deinstallations-Pakete sind nie "installiert"; an ihnen lässt sich nichts prüfen. Das Wort darf auch hinten stehen ("Firefox (Uninstall)").</summary>
    public static bool IsRemover(string packageName) => Remover.IsMatch(packageName.Trim());

    /// <summary>Alle kennzeichnenden Wörter des Pakets kommen im Programmnamen vor ("Greenshot 1.3" ↔ "Greenshot 1.2.10.6").</summary>
    public static bool Matches(IReadOnlySet<string> packageWords, IReadOnlySet<string> programWords) =>
        packageWords.Count > 0 && packageWords.IsSubsetOf(programWords);

    /// <summary>Kurzname eines Rechners (ohne Domäne), für den Abgleich zwischen PDQ und Inventory; eine IP-Adresse bleibt ganz.</summary>
    public static string ComputerKey(string name)
    {
        name = name.Trim();
        return (System.Net.IPAddress.TryParse(name, out _) ? name : name.Split('.')[0].Trim()).ToUpperInvariant();
    }
}
