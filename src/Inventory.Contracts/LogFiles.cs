using System;
using System.Collections.Generic;

namespace Inventory.Contracts
{
    public enum LogAction
    {
        /// <summary>Dateien zu den Mustern auflisten, mit Fehlern und Warnungen im Ende der neuesten.</summary>
        List,
        /// <summary>Eine Datei lesen: Ende, Anfang oder ganz.</summary>
        Read,
        /// <summary>Zeilen suchen, mit Kontext; in allen Dateien der Muster oder nur in <see cref="LogQuery.File"/>.</summary>
        Search,
    }

    public enum LogPart
    {
        Tail,
        Head,
        All,
    }

    /// <summary>Was der Runner aus Protokolldateien liest (<see cref="StepType.LogFiles"/>).</summary>
    public sealed class LogQuery
    {
        public LogAction Action { get; set; }
        /// <summary>
        /// Muster der Quelle: Umgebungsvariablen, * und ? in jedem Abschnitt, {User} für jedes Benutzerprofil, {IisLogDirs}
        /// für die Logordner der IIS-Sites. Nur Dateien, die zu einem davon passen, liest der Runner.
        /// </summary>
        public List<string> Paths { get; set; } = new List<string>();
        /// <summary>List: mehrere Quellen in einem Job, jede mit eigenen Mustern; die Dateien tragen dann deren Schlüssel.</summary>
        public List<LogSourcePaths> Sources { get; set; } = new List<LogSourcePaths>();
        /// <summary>Read: diese Datei (voller Pfad aus einer Liste). Search: nur in dieser Datei suchen.</summary>
        public string? File { get; set; }
        public LogPart Part { get; set; } = LogPart.Tail;
        public int Lines { get; set; } = LogQueries.DefaultLines;
        /// <summary>Höchstens so viele Bytes je Datei lesen (Read) bzw. durchsuchen (Search: das Ende der Datei).</summary>
        public long MaxBytes { get; set; } = LogQueries.DefaultMaxBytes;
        public string? Pattern { get; set; }
        /// <summary>false = <see cref="Pattern"/> ist Text (ohne Rücksicht auf Groß- und Kleinschreibung), true = Regex.</summary>
        public bool IsRegex { get; set; }
        public int Context { get; set; } = 2;
        public int MaxHits { get; set; } = LogQueries.DefaultMaxHits;
        /// <summary>Search und List: nur Dateien, die seitdem geändert wurden.</summary>
        public DateTime? ModifiedSinceUtc { get; set; }
        /// <summary>Regex für Fehlerzeilen; List zählt damit im Ende der neuesten Dateien.</summary>
        public string? ErrorPattern { get; set; }
        public string? WarningPattern { get; set; }
    }

    /// <summary>Eine Quelle in einer Liste über mehrere Quellen.</summary>
    public sealed class LogSourcePaths
    {
        public string Key { get; set; } = "";
        public List<string> Paths { get; set; } = new List<string>();
        public string? ErrorPattern { get; set; }
        public string? WarningPattern { get; set; }
    }

    /// <summary>Ergebnis eines <see cref="StepType.LogFiles"/>-Schritts.</summary>
    public sealed class LogData
    {
        /// <summary>List: alle gefundenen Dateien, neueste zuerst. Read: die gelesene. Search: die durchsuchten.</summary>
        public List<LogFileInfo> Files { get; set; } = new List<LogFileInfo>();
        public List<LogLine> Lines { get; set; } = new List<LogLine>();
        /// <summary>Es gibt mehr: frühere Zeilen (Ende), weitere Dateien oder Treffer über der Höchstzahl.</summary>
        public bool Truncated { get; set; }
        public List<string> Warnings { get; set; } = new List<string>();
    }

    public sealed class LogFileInfo
    {
        /// <summary>Schlüssel der Quelle (<see cref="LogSourcePaths.Key"/>), wenn die Liste mehrere hatte.</summary>
        public string? Source { get; set; }
        public string Path { get; set; } = "";
        public long Size { get; set; }
        public DateTime ModifiedUtc { get; set; }
        /// <summary>Erkannte Kodierung, z. B. "UTF-8" oder "UTF-16 LE"; nur wenn die Datei gelesen wurde.</summary>
        public string? Encoding { get; set; }
        /// <summary>Fehlerzeilen im Ende der Datei; nur bei den neuesten Dateien einer Liste.</summary>
        public int? Errors { get; set; }
        public int? WarningLines { get; set; }
        /// <summary>Search: Treffer in dieser Datei.</summary>
        public int? Hits { get; set; }
    }

    public sealed class LogLine
    {
        public string File { get; set; } = "";
        /// <summary>Zeilennummer ab 1; null, wenn sie beim Lesen des Endes einer sehr großen Datei unbekannt bleibt.</summary>
        public long? Number { get; set; }
        public string Text { get; set; } = "";
        /// <summary>Search: die Zeile passt; false = Kontext davor oder danach.</summary>
        public bool Hit { get; set; }
    }

    /// <summary>Grenzen für Server und Runner.</summary>
    public static class LogQueries
    {
        public const int DefaultLines = 500;
        public const int MaxLines = 5000;
        public const long DefaultMaxBytes = 5L * 1024 * 1024;
        public const long MaxBytes = 50L * 1024 * 1024;
        /// <summary>So viel einer Datei durchsucht eine Suche höchstens, vom Ende her.</summary>
        public const long MaxSearchBytes = 200L * 1024 * 1024;
        public const int DefaultMaxHits = 200;
        public const int MaxHits = 1000;
        public const int MaxContext = 10;
        /// <summary>Längere Zeilen werden gekürzt; manche Programme schreiben ganze Datenblöcke in eine Zeile.</summary>
        public const int MaxLineLength = 4000;
        public const int MaxListedFiles = 200;
        /// <summary>Für so viele der neuesten Dateien zählt eine Liste Fehler und Warnungen.</summary>
        public const int CountedFiles = 20;
        public const string DefaultErrorPattern = @"\b(ERROR|FATAL|CRITICAL)\b";
        public const string DefaultWarningPattern = @"\bWARN(ING)?\b";
        public const string UserToken = "{User}";
        public const string IisToken = "{IisLogDirs}";

        public static int LimitLines(int lines) => lines <= 0 ? DefaultLines : Math.Min(lines, MaxLines);
        public static long LimitBytes(long bytes) => bytes <= 0 ? DefaultMaxBytes : Math.Min(bytes, MaxBytes);
        public static int LimitHits(int hits) => hits <= 0 ? DefaultMaxHits : Math.Min(hits, MaxHits);
        public static int LimitContext(int context) => Math.Max(0, Math.Min(context, MaxContext));
    }
}
