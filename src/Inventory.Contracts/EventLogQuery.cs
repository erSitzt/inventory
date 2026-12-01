using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Inventory.Contracts
{
    /// <summary>Ebenen wie in der Ereignisanzeige. Ereignisse mit Ebene 0 (LogAlways) zählen dort als Information, hier auch.</summary>
    public enum EventLevel
    {
        Critical = 1,
        Error = 2,
        Warning = 3,
        Information = 4,
        Verbose = 5,
    }

    /// <summary>Was der Runner aus den Ereignisprotokollen des Zielrechners liest (<see cref="StepType.EventLog"/>).</summary>
    public sealed class EventQuery
    {
        /// <summary>Namen der Protokolle oder Kanäle, z. B. System oder Microsoft-Windows-PowerShell/Operational; leer = System und Application.</summary>
        public List<string> Logs { get; set; } = new List<string>();
        /// <summary>Leer = alle Ebenen.</summary>
        public List<EventLevel> Levels { get; set; } = new List<EventLevel>();
        public DateTime? FromUtc { get; set; }
        public DateTime? ToUtc { get; set; }
        /// <summary>Quellen (Anbieter) mit genauem Namen, z. B. MsiInstaller; leer = alle.</summary>
        public List<string> Sources { get; set; } = new List<string>();
        public List<int> EventIds { get; set; } = new List<int>();
        /// <summary>Muss in Meldung oder Quelle vorkommen, Groß- und Kleinschreibung egal. Prüft der Runner nach dem Lesen.</summary>
        public string? Text { get; set; }
        /// <summary>Höchstens so viele Ereignisse insgesamt, die neuesten zuerst.</summary>
        public int MaxEvents { get; set; } = EventQueries.DefaultMaxEvents;
    }

    /// <summary>Ergebnis eines <see cref="StepType.EventLog"/>-Schritts.</summary>
    public sealed class EventLogData
    {
        /// <summary>Neueste zuerst, über alle Protokolle gemischt.</summary>
        public List<EventEntry> Entries { get; set; } = new List<EventEntry>();
        /// <summary>Es gab mehr passende Ereignisse als <see cref="EventQuery.MaxEvents"/>, oder die Suche wurde vorher beendet.</summary>
        public bool Truncated { get; set; }
        /// <summary>Etwa ein Protokoll, das es auf dem Rechner nicht gibt. Die übrigen Protokolle sind trotzdem gelesen.</summary>
        public List<string> Warnings { get; set; } = new List<string>();
    }

    public sealed class EventEntry
    {
        public string Log { get; set; } = "";
        public DateTime TimeUtc { get; set; }
        public EventLevel Level { get; set; }
        public string Source { get; set; } = "";
        public int EventId { get; set; }
        public long? RecordId { get; set; }
        /// <summary>Text wie in der Ereignisanzeige, in der Sprache des Zielrechners; gekürzt auf <see cref="EventQueries.MaxMessageLength"/> Zeichen.</summary>
        public string? Message { get; set; }
    }

    /// <summary>Gemeinsame Regeln für Server und Runner: Grenzen, Prüfung der Eingaben und die XPath-Abfrage.</summary>
    public static class EventQueries
    {
        public const int DefaultMaxEvents = 200;
        public const int MaxEvents = 2000;
        public const int MaxMessageLength = 8000;
        public const int MaxLogs = 10;
        /// <summary>Die Ereignisanzeige lehnt XPath-Abfragen mit zu vielen Ausdrücken ab; so bleibt die Abfrage sicher darunter.</summary>
        public const int MaxSources = 10;
        public const int MaxEventIds = 20;
        public const int MaxNameLength = 200;
        public const string SecurityLog = "Security";

        public static readonly IReadOnlyList<string> DefaultLogs = new[] { "System", "Application" };

        // Protokoll- und Kanalnamen: Buchstaben, Ziffern, Leerzeichen und - . _ /, z. B. "Microsoft-Windows-PowerShell/Operational".
        private static readonly Regex LogName = new Regex(@"^[\p{L}\p{N}][\p{L}\p{N} ._\-/]*$", RegexOptions.CultureInvariant);

        public static bool IsValidLogName(string? name) =>
            !string.IsNullOrWhiteSpace(name) && name!.Trim().Length <= MaxNameLength && LogName.IsMatch(name.Trim());

        /// <summary>
        /// Quellen stehen in der Abfrage in Anführungszeichen, und XPath 1.0 kennt kein Maskieren. Deshalb sind Anführungszeichen
        /// und Steuerzeichen nicht erlaubt; alles andere (auch $ wie bei MSSQL$SQLEXPRESS) schon.
        /// </summary>
        public static bool IsValidSource(string? name) =>
            !string.IsNullOrWhiteSpace(name) && name!.Trim().Length <= MaxNameLength && name.IndexOfAny(new[] { '\'', '"' }) < 0 && !name.Any(char.IsControl);

        /// <summary>Die Protokolle ohne Doppelte; ohne Angabe System und Application.</summary>
        public static IReadOnlyList<string> LogsOf(EventQuery query)
        {
            var logs = query.Logs.Where(l => !string.IsNullOrWhiteSpace(l)).Select(l => l.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            return logs.Count == 0 ? DefaultLogs : logs;
        }

        public static int Limit(int maxEvents) => maxEvents <= 0 ? DefaultMaxEvents : Math.Min(maxEvents, MaxEvents);

        /// <summary>
        /// Ebene des Ereignisses wie in der Ereignisanzeige: 0 (LogAlways) und unbekannte Werte gelten als Information.
        /// </summary>
        public static EventLevel LevelOf(byte? raw) => raw switch
        {
            1 => EventLevel.Critical,
            2 => EventLevel.Error,
            3 => EventLevel.Warning,
            5 => EventLevel.Verbose,
            _ => EventLevel.Information,
        };

        /// <summary>
        /// Filter für den <c>EventLogReader</c>: Ebenen, Zeitraum, Quellen und IDs. Der Text wird erst nach dem Lesen geprüft,
        /// weil die Meldung erst dann formatiert vorliegt. Ohne Bedingungen <c>*</c> (alles).
        /// </summary>
        /// <exception cref="ArgumentException">Eine Quelle enthält ein Anführungszeichen (<see cref="IsValidSource"/>).</exception>
        public static string XPath(EventQuery query)
        {
            var parts = new List<string>();
            var levels = query.Levels.Distinct().OrderBy(l => l).ToList();
            if (levels.Count > 0 && levels.Count < 5)
            {
                // Information schließt Ebene 0 ein, wie in der Ereignisanzeige.
                var codes = levels.SelectMany(l => l == EventLevel.Information ? new[] { 0, 4 } : new[] { (int)l });
                parts.Add("(" + string.Join(" or ", codes.Select(c => "Level=" + c.ToString(CultureInfo.InvariantCulture))) + ")");
            }
            var time = new List<string>();
            if (query.FromUtc is DateTime from)
                time.Add("@SystemTime>='" + Format(from) + "'");
            if (query.ToUtc is DateTime to)
                time.Add("@SystemTime<='" + Format(to) + "'");
            if (time.Count > 0)
                parts.Add("TimeCreated[" + string.Join(" and ", time) + "]");
            var sources = query.Sources.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (sources.Count > 0)
            {
                if (sources.FirstOrDefault(s => !IsValidSource(s)) is string invalid)
                    throw new ArgumentException("Invalid source: " + invalid);
                parts.Add("Provider[" + string.Join(" or ", sources.Select(s => "@Name='" + s + "'")) + "]");
            }
            var ids = query.EventIds.Distinct().OrderBy(i => i).ToList();
            if (ids.Count > 0)
                parts.Add("(" + string.Join(" or ", ids.Select(i => "EventID=" + i.ToString(CultureInfo.InvariantCulture))) + ")");
            return parts.Count == 0 ? "*" : "*[System[" + string.Join(" and ", parts) + "]]";
        }

        /// <summary>Text in Meldung oder Quelle, ohne Rücksicht auf Groß- und Kleinschreibung; leer = alles.</summary>
        public static bool TextMatches(EventEntry entry, string? text) =>
            string.IsNullOrWhiteSpace(text)
            || (entry.Message?.IndexOf(text!.Trim(), StringComparison.OrdinalIgnoreCase) ?? -1) >= 0
            || entry.Source.IndexOf(text!.Trim(), StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>Kürzt auf <see cref="MaxMessageLength"/> Zeichen und vereinheitlicht die Zeilenenden.</summary>
        public static string? Clip(string? message)
        {
            if (message is null)
                return null;
            var text = message.Replace("\r\n", "\n").TrimEnd();
            return text.Length <= MaxMessageLength ? text : text.Substring(0, MaxMessageLength) + " …";
        }

        private static string Format(DateTime time) =>
            (time.Kind == DateTimeKind.Local ? time.ToUniversalTime() : DateTime.SpecifyKind(time, DateTimeKind.Utc))
                .ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
    }
}
