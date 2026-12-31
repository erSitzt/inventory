using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

namespace Inventory.Contracts
{
    /// <summary>Wie eine Druckerverbindung auf den Rechner kam.</summary>
    public enum PrinterOrigin
    {
        /// <summary>In keiner Gruppenrichtlinie gefunden: vom Benutzer, per Anmeldeskript oder durch ein Programm verbunden.</summary>
        Other = 0,
        /// <summary>Gruppenrichtlinie, "Bereitgestellte Drucker" der Druckverwaltung.</summary>
        DeployedPrinters = 1,
        /// <summary>Gruppenrichtlinieneinstellungen (Preferences), Bereich Drucker.</summary>
        Preferences = 2,
    }

    /// <summary>Netzwerkdrucker, mit dem ein Benutzer verbunden ist.</summary>
    public sealed class PrinterConnectionItem
    {
        /// <summary>\\server\freigabe.</summary>
        public string Path { get; set; } = "";
        public string? UserSid { get; set; }
        public string? UserName { get; set; }
        /// <summary>Standarddrucker des Benutzers.</summary>
        public bool Default { get; set; }
        public PrinterOrigin Origin { get; set; }
        /// <summary>Name der Richtlinie, ersatzweise ihre GUID. Mit <see cref="FormerGpo"/> die, aus der die Verbindung früher kam.</summary>
        public string? GpoName { get; set; }
        /// <summary>Kam früher aus einer Gruppenrichtlinie, die sie nicht mehr zuweist; setzt der Server aus dem vorigen Scan.</summary>
        public bool FormerGpo { get; set; }
        /// <summary>Aus einem früheren Scan übernommen, weil der Benutzer nicht angemeldet war; setzt der Server.</summary>
        public bool CarriedOver { get; set; }
    }

    /// <summary>Wie Windows Druckerverbindungen in Registry und Richtliniendateien schreibt.</summary>
    public static class PrinterConnections
    {
        /// <summary>",,server,freigabe" (Schlüssel unter Printers\Connections) als \\server\freigabe; null = etwas anderes.</summary>
        public static string? PathOf(string keyName)
        {
            if (!keyName.StartsWith(",,", StringComparison.Ordinal))
                return null;
            var parts = keyName.Substring(2).Split(new[] { ',' }, 2);
            return parts.Length == 2 && parts[0].Length > 0 && parts[1].Length > 0 ? $@"\\{parts[0]}\{parts[1]}" : null;
        }

        /// <summary>Drucker aus dem Wert Device ("\\server\freigabe,winspool,Ne01:").</summary>
        public static string? DefaultOf(string? device)
        {
            var end = device == null ? -1 : device.IndexOf(",winspool", StringComparison.OrdinalIgnoreCase);
            return end > 0 ? device!.Substring(0, end) : null;
        }

        /// <summary>Dieselbe Freigabe, auch wenn der Server einmal mit und einmal ohne Domäne geschrieben ist.</summary>
        public static bool Same(string? a, string? b)
        {
            if (Split(a) is not { } first || Split(b) is not { } second || !string.Equals(first.Share, second.Share, StringComparison.OrdinalIgnoreCase))
                return false;
            return string.Equals(first.Server, second.Server, StringComparison.OrdinalIgnoreCase)
                   || IsShortFor(first.Server, second.Server) || IsShortFor(second.Server, first.Server);
        }

        /// <summary>
        /// Der zugewiesene Drucker zu einer Verbindung: zuerst genau gleich geschrieben, sonst mit und ohne Domäne. Passen dann
        /// Server aus verschiedenen Domänen, ist nicht zu sagen, welcher gemeint ist: null.
        /// </summary>
        public static string? Match(string path, IEnumerable<string> assigned)
        {
            var same = assigned.Where(a => Same(a, path)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            return same.FirstOrDefault(a => string.Equals(a, path, StringComparison.OrdinalIgnoreCase)) ?? (same.Count == 1 ? same[0] : null);
        }

        /// <summary>
        /// Freigegebene Drucker aus einer Printers.xml der Gruppenrichtlinieneinstellungen, ohne abgeschaltete Einträge und solche,
        /// die einen Drucker entfernen.
        /// </summary>
        public static List<string> PreferencePaths(TextReader xml)
        {
            using (var reader = XmlReader.Create(xml, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }))
            {
                return XDocument.Load(reader).Descendants("SharedPrinter")
                    .Where(p => (string?)p.Attribute("disabled") != "1")
                    .Select(p => p.Element("Properties"))
                    .Where(p => p != null && !string.Equals((string?)p.Attribute("action"), "D", StringComparison.OrdinalIgnoreCase))
                    .Select(p => (string?)p!.Attribute("path"))
                    .Where(p => Split(p) != null).Select(p => p!).ToList();
            }
        }

        private static (string Server, string Share)? Split(string? path)
        {
            if (path == null || !path.StartsWith(@"\\", StringComparison.Ordinal))
                return null;
            var parts = path.Substring(2).Split(new[] { '\\' }, 2);
            return parts.Length == 2 && parts[0].Length > 0 && parts[1].Length > 0 ? (parts[0], parts[1]) : ((string, string)?)null;
        }

        private static bool IsShortFor(string name, string full) =>
            name.IndexOf('.') < 0 && full.StartsWith(name + ".", StringComparison.OrdinalIgnoreCase);
    }
}
