using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.Linq;
using Inventory.Contracts;

namespace Inventory.Runner
{
    /// <summary>Liest Ereignisse aus den Protokollen dieses Rechners, neueste zuerst (<see cref="StepType.EventLog"/>).</summary>
    internal static class EventLogCollector
    {
        /// <summary>
        /// So viele Ereignisse prüft der Runner je Protokoll höchstens gegen den Text. Ohne Grenze könnte eine seltene
        /// Suche über einen langen Zeitraum minutenlang Meldungen formatieren.
        /// </summary>
        internal const int MaxScannedPerLog = 20000;

        public static EventLogData Collect(EventQuery query)
        {
            var data = new EventLogData();
            var max = EventQueries.Limit(query.MaxEvents);
            var xpath = EventQueries.XPath(query);
            var found = new List<EventEntry>();
            foreach (var log in EventQueries.LogsOf(query))
            {
                try
                {
                    // Eines mehr als verlangt: erst dann ist sicher, dass es weitere gibt.
                    var entries = Read(log, xpath, query.Text, max + 1, out var stopped);
                    if (stopped)
                    {
                        data.Truncated = true;
                        data.Warnings.Add($"{log}: Suche nach {MaxScannedPerLog} Ereignissen beendet, ohne genug Treffer. Zeitraum oder Ebenen eingrenzen.");
                    }
                    found.AddRange(entries);
                }
                catch (EventLogNotFoundException)
                {
                    data.Warnings.Add($"{log}: Dieses Protokoll gibt es auf dem Rechner nicht.");
                }
                catch (UnauthorizedAccessException)
                {
                    data.Warnings.Add($"{log}: Kein Zugriff auf dieses Protokoll.");
                }
                catch (EventLogException ex)
                {
                    data.Warnings.Add($"{log}: {ex.Message}");
                }
            }
            if (found.Count > max)
                data.Truncated = true;
            data.Entries = found.OrderByDescending(e => e.TimeUtc).ThenByDescending(e => e.RecordId).Take(max).ToList();
            return data;
        }

        /// <summary>Ausgabe des Schritts: wie viele Ereignisse, dazu die Warnungen.</summary>
        public static string Describe(EventLogData data) =>
            string.Join(Environment.NewLine, new[] { $"{data.Entries.Count} Ereignisse gelesen{(data.Truncated ? " (gekürzt)" : "")}" }.Concat(data.Warnings));

        private static List<EventEntry> Read(string log, string xpath, string? text, int limit, out bool stopped)
        {
            stopped = false;
            var entries = new List<EventEntry>();
            var query = new EventLogQuery(log, PathType.LogName, xpath) { ReverseDirection = true };
            using (var reader = new EventLogReader(query))
            {
                var scanned = 0;
                for (var record = reader.ReadEvent(); record != null; record = reader.ReadEvent())
                {
                    using (record)
                    {
                        // Ohne Text zählt jeder Treffer der XPath-Abfrage, also gibt es dann auch nichts abzubrechen.
                        if (!string.IsNullOrWhiteSpace(text) && ++scanned > MaxScannedPerLog)
                        {
                            stopped = true;
                            break;
                        }
                        var entry = new EventEntry
                        {
                            Log = log,
                            TimeUtc = record.TimeCreated?.ToUniversalTime() ?? DateTime.MinValue,
                            Level = EventQueries.LevelOf(record.Level),
                            Source = record.ProviderName ?? "",
                            EventId = record.Id,
                            RecordId = record.RecordId,
                            Message = Message(record),
                        };
                        // Erst mit dem ganzen Text suchen, dann kürzen: ein Treffer hinter der Grenze zählt auch.
                        if (!EventQueries.TextMatches(entry, text))
                            continue;
                        entry.Message = EventQueries.Clip(entry.Message);
                        entries.Add(entry);
                        if (entries.Count >= limit)
                            break;
                    }
                }
            }
            return entries;
        }

        /// <summary>
        /// Der Text wie in der Ereignisanzeige. Fehlt die Meldungsdatei der Quelle (z. B. nach einer Deinstallation), stehen
        /// dort nur die Daten des Ereignisses; dann eben diese.
        /// </summary>
        private static string? Message(EventRecord record)
        {
            try
            {
                var text = record.FormatDescription();
                if (!string.IsNullOrWhiteSpace(text))
                    return text;
            }
            catch (EventLogException)
            {
            }
            var values = record.Properties?.Select(p => Convert.ToString(p.Value, System.Globalization.CultureInfo.InvariantCulture)).Where(v => !string.IsNullOrWhiteSpace(v)).ToList();
            return values is null || values.Count == 0 ? null : "Keine Beschreibung gefunden. Daten: " + string.Join("; ", values);
        }
    }
}
