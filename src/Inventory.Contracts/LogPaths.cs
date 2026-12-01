using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Inventory.Contracts
{
    /// <summary>Was der Runner für die Muster einer Quelle vom Rechner braucht; in Tests frei vorzugeben.</summary>
    public sealed class LogPathContext
    {
        public Func<string, string> ExpandEnvironment { get; set; } = Environment.ExpandEnvironmentVariables;
        /// <summary>Profilordner der Benutzer für {User}.</summary>
        public Func<IEnumerable<string>> UserProfiles { get; set; } = () => Array.Empty<string>();
        /// <summary>Logordner der IIS-Sites für {IisLogDirs} (siehe <see cref="IisConfig.LogDirectories"/>).</summary>
        public Func<IEnumerable<string>> IisLogDirectories { get; set; } = () => Array.Empty<string>();
    }

    /// <summary>
    /// Muster der Protokollquellen: auflösen, Dateien finden und prüfen, ob eine Datei dazu gehört. Der Runner liest nur Dateien,
    /// die nach dem Auflösen zu einem Muster passen; so kann niemand über den Dateinamen woanders hin lesen.
    /// </summary>
    public static class LogPaths
    {
        private static readonly char[] Separators = { '\\', '/' };
        private static readonly char[] Wildcards = { '*', '?' };

        /// <summary>
        /// Platzhalter und Umgebungsvariablen auflösen. Relative Muster und solche mit ".." fallen weg; der Grund steht in
        /// <paramref name="warnings"/>.
        /// </summary>
        public static List<string> Expand(IEnumerable<string> patterns, LogPathContext context, ICollection<string>? warnings = null)
        {
            var result = new List<string>();
            foreach (var raw in patterns.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Trim()))
            {
                IEnumerable<string> variants = new[] { raw };
                if (raw.IndexOf(LogQueries.IisToken, StringComparison.OrdinalIgnoreCase) >= 0)
                    variants = variants.SelectMany(v => context.IisLogDirectories().Select(dir => Replace(v, LogQueries.IisToken, dir)))
                        // "{IisLogDirs}" allein meint die Protokolle darin.
                        .Select(v => v.TrimEnd(Separators).Length == v.Length && !HasWildcard(LastSegment(v)) && !LastSegment(v).Contains(".") ? v + "\\*.log" : v);
                if (raw.IndexOf(LogQueries.UserToken, StringComparison.OrdinalIgnoreCase) >= 0)
                    variants = variants.SelectMany(v => context.UserProfiles().Select(profile => Replace(v, LogQueries.UserToken, profile.TrimEnd(Separators))));
                foreach (var variant in variants)
                {
                    var expanded = context.ExpandEnvironment(variant);
                    if (expanded.IndexOf('%') >= 0 && Regex.IsMatch(expanded, @"%[^%\\/]+%"))
                        warnings?.Add($"{raw}: Umgebungsvariable unbekannt");
                    else if (!IsRooted(expanded))
                        warnings?.Add($"{raw}: kein vollständiger Pfad");
                    else if (HasParentSegment(expanded))
                        warnings?.Add($"{raw}: \"..\" ist nicht erlaubt");
                    else
                        result.Add(expanded);
                }
            }
            return result.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>
        /// Dateien zu einem aufgelösten Muster, * und ? in jedem Abschnitt. Verknüpfungen (Junctions, symbolische Links) werden
        /// nicht verfolgt; Ordner ohne Zugriff übersprungen.
        /// </summary>
        public static IEnumerable<string> Find(string pattern)
        {
            var segments = pattern.Split(Separators, StringSplitOptions.RemoveEmptyEntries);
            if (segments.Length == 0)
                return Enumerable.Empty<string>();
            // Der feste Anfang bis zum ersten Abschnitt mit Platzhalter.
            var fixedCount = 0;
            while (fixedCount < segments.Length - 1 && !HasWildcard(segments[fixedCount]))
                fixedCount++;
            var root = Root(pattern, segments, fixedCount);
            if (!HasWildcard(segments[segments.Length - 1]) && fixedCount == segments.Length - 1)
                return SafeFile(Path.Combine(root, segments[segments.Length - 1])) is string single ? new[] { single } : Enumerable.Empty<string>();
            return Walk(root, segments, fixedCount).Where(f => Matches(f, pattern));
        }

        /// <summary>Ist die Datei selbst oder ein Ordner darüber eine Verknüpfung (symbolischer Link, Junction)?</summary>
        public static bool HasReparsePoint(string fullPath)
        {
            try
            {
                if ((File.GetAttributes(fullPath) & FileAttributes.ReparsePoint) != 0)
                    return true;
                for (var directory = new DirectoryInfo(Path.GetDirectoryName(fullPath) ?? ""); directory is not null; directory = directory.Parent)
                {
                    if (directory.Exists && (directory.Attributes & FileAttributes.ReparsePoint) != 0)
                        return true;
                }
                return false;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
            {
                return true;
            }
        }

        /// <summary>Gehört die Datei zu einem der aufgelösten Muster? Pfade mit ".." oder relative Pfade nie.</summary>
        public static bool IsAllowed(string file, IEnumerable<string> expandedPatterns)
        {
            if (string.IsNullOrWhiteSpace(file) || !IsRooted(file) || HasParentSegment(file))
                return false;
            string full;
            try
            {
                full = Path.GetFullPath(file);
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
            {
                return false;
            }
            return expandedPatterns.Any(p => Matches(full, p));
        }

        /// <summary>Glob-Vergleich des ganzen Pfads ohne Rücksicht auf Groß- und Kleinschreibung; * und ? nie über einen Trenner hinweg.</summary>
        public static bool Matches(string path, string pattern)
        {
            var regex = "^" + string.Concat(Normalize(pattern).Select(c => c == '*' ? "[^/]*" : c == '?' ? "[^/]" : Regex.Escape(c.ToString()))) + "$";
            return Regex.IsMatch(Normalize(path), regex, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        private static IEnumerable<string> Walk(string directory, string[] segments, int index)
        {
            var last = index == segments.Length - 1;
            foreach (var entry in Entries(directory, segments[index], last))
            {
                if (last)
                {
                    if (SafeFile(entry) is string file)
                        yield return file;
                }
                else
                {
                    foreach (var file in Walk(entry, segments, index + 1))
                        yield return file;
                }
            }
        }

        /// <summary>Einträge eines Ordners zu einem Abschnitt; leer, wenn der Ordner fehlt, eine Verknüpfung ist oder nicht lesbar.</summary>
        private static List<string> Entries(string directory, string segment, bool files)
        {
            try
            {
                if (!Directory.Exists(directory) || IsReparsePoint(directory))
                    return new List<string>();
                if (files)
                    return Directory.EnumerateFiles(directory, segment).ToList();
                return HasWildcard(segment) ? Directory.EnumerateDirectories(directory, segment).ToList() : new List<string> { Path.Combine(directory, segment) };
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException || ex is System.Security.SecurityException)
            {
                return new List<string>();
            }
        }

        /// <summary>Die Datei, wenn es sie gibt und weder sie noch ein Ordner darüber eine Verknüpfung ist.</summary>
        private static string? SafeFile(string path)
        {
            try
            {
                var info = new FileInfo(path);
                return info.Exists && !HasReparsePoint(info.FullName) ? info.FullName : null;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException || ex is ArgumentException || ex is NotSupportedException)
            {
                return null;
            }
        }

        private static bool IsReparsePoint(string directory)
        {
            try
            {
                return (new DirectoryInfo(directory).Attributes & FileAttributes.ReparsePoint) != 0;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException)
            {
                return true;
            }
        }

        private static string Root(string pattern, string[] segments, int count)
        {
            // Laufwerk (C:), UNC (\\server\share) oder Unix-Wurzel (Tests) bleiben erhalten.
            var prefix = pattern.StartsWith("\\\\", StringComparison.Ordinal) ? "\\\\" : pattern.StartsWith("/", StringComparison.Ordinal) ? "/" : "";
            var joined = string.Join(Path.DirectorySeparatorChar.ToString(), segments.Take(count));
            if (prefix.Length == 0 && joined.Length == 2 && joined[1] == ':')
                joined += Path.DirectorySeparatorChar;
            return prefix + joined;
        }

        private static string Normalize(string path) => path.Replace('\\', '/').TrimEnd('/');

        private static bool HasWildcard(string segment) => segment.IndexOfAny(Wildcards) >= 0;

        private static string LastSegment(string path) => path.Split(Separators, StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? "";

        private static bool HasParentSegment(string path) => path.Split(Separators).Any(s => s == "..");

        private static bool IsRooted(string path) =>
            path.StartsWith("\\\\", StringComparison.Ordinal) || path.StartsWith("/", StringComparison.Ordinal)
            || (path.Length >= 3 && char.IsLetter(path[0]) && path[1] == ':' && (path[2] == '\\' || path[2] == '/'));

        private static string Replace(string text, string token, string value)
        {
            var index = text.IndexOf(token, StringComparison.OrdinalIgnoreCase);
            return index < 0 ? text : text.Substring(0, index) + value + text.Substring(index + token.Length);
        }
    }

    /// <summary>Logordner der IIS-Sites aus applicationHost.config.</summary>
    public static class IisConfig
    {
        public const string DefaultDirectory = @"%SystemDrive%\inetpub\logs\LogFiles";

        /// <summary>
        /// Je Site der Ordner &lt;logFile directory&gt;\W3SVC&lt;id&gt; (eigener Ordner der Site, sonst der aus siteDefaults, sonst
        /// der Standard). Bei zentralem W3C-Protokoll stattdessen dessen Ordner. Umgebungsvariablen bleiben stehen.
        /// </summary>
        public static List<string> LogDirectories(string applicationHostXml)
        {
            var root = XDocument.Parse(applicationHostXml).Root;
            var host = root?.Element("system.applicationHost");
            if (host is null)
                return new List<string>();
            var log = host.Element("log");
            if (string.Equals((string?)log?.Attribute("centralLogFileMode"), "CentralW3C", StringComparison.OrdinalIgnoreCase))
                return new List<string> { (string?)log!.Element("centralW3CLogFile")?.Attribute("directory") ?? DefaultDirectory };
            var sites = host.Element("sites");
            var defaults = (string?)sites?.Element("siteDefaults")?.Element("logFile")?.Attribute("directory") ?? DefaultDirectory;
            return (sites?.Elements("site") ?? Enumerable.Empty<XElement>())
                .Where(site => (string?)site.Attribute("id") is string id && id.All(char.IsDigit))
                .Select(site => ((string?)site.Element("logFile")?.Attribute("directory") ?? defaults).TrimEnd('\\', '/') + "\\W3SVC" + (string)site.Attribute("id")!)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }
}
