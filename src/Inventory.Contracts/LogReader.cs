using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Inventory.Contracts
{
    /// <summary>Kodierung einer Protokolldatei: wie sie zu lesen ist und ab welchem Byte der Text beginnt.</summary>
    public sealed class LogEncoding
    {
        public LogEncoding(Encoding encoding, int preamble, string name, int charSize)
        {
            Encoding = encoding;
            Preamble = preamble;
            Name = name;
            CharSize = charSize;
        }

        public Encoding Encoding { get; }
        /// <summary>Länge der BOM in Bytes; der Text beginnt dahinter.</summary>
        public int Preamble { get; }
        public string Name { get; }
        /// <summary>2 bei UTF-16: Lesen beginnt dann immer an einer geraden Stelle.</summary>
        public int CharSize { get; }
    }

    /// <summary>Liest Protokolldateien: Kodierung erkennen, Ende, Anfang oder ganz lesen, Zeilen mit Kontext suchen.</summary>
    public static class LogReader
    {
        /// <summary>Bis zu dieser Größe zählt das Lesen des Endes die Zeilen davor, damit die Zeilennummern stimmen.</summary>
        public const long MaxCountedPrefix = 64L * 1024 * 1024;
        public static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(1);

        /// <summary>Öffnet auch Dateien, in die ein Programm gerade schreibt oder die es löschen will.</summary>
        public static FileStream Open(string path) =>
            new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 65536, FileOptions.SequentialScan);

        /// <summary>
        /// BOM für UTF-8 und UTF-16; ohne BOM UTF-16, wenn in den ersten 4 KB viele Nullbytes an ungeraden (LE) bzw. geraden
        /// (BE) Stellen stehen, sonst UTF-8, und wenn das nicht passt Windows-1252.
        /// </summary>
        public static LogEncoding Detect(Stream stream)
        {
            var sample = new byte[4096];
            stream.Position = 0;
            var count = ReadFully(stream, sample, sample.Length);
            stream.Position = 0;
            if (count >= 3 && sample[0] == 0xEF && sample[1] == 0xBB && sample[2] == 0xBF)
                return new LogEncoding(new UTF8Encoding(false), 3, "UTF-8", 1);
            if (count >= 2 && sample[0] == 0xFF && sample[1] == 0xFE)
                return new LogEncoding(new UnicodeEncoding(false, false), 2, "UTF-16 LE", 2);
            if (count >= 2 && sample[0] == 0xFE && sample[1] == 0xFF)
                return new LogEncoding(new UnicodeEncoding(true, false), 2, "UTF-16 BE", 2);
            int oddZeros = 0, evenZeros = 0;
            for (var i = 0; i + 1 < count; i += 2)
            {
                if (sample[i] == 0)
                    evenZeros++;
                if (sample[i + 1] == 0)
                    oddZeros++;
            }
            var pairs = Math.Max(1, count / 2);
            if (oddZeros > pairs * 0.3 && evenZeros < pairs * 0.05)
                return new LogEncoding(new UnicodeEncoding(false, false), 0, "UTF-16 LE", 2);
            if (evenZeros > pairs * 0.3 && oddZeros < pairs * 0.05)
                return new LogEncoding(new UnicodeEncoding(true, false), 0, "UTF-16 BE", 2);
            return IsUtf8(sample, count) ? new LogEncoding(new UTF8Encoding(false), 0, "UTF-8", 1) : new LogEncoding(Windows1252(), 0, "Windows-1252", 1);
        }

        /// <summary>Die letzten <paramref name="lines"/> Zeilen, höchstens <paramref name="maxBytes"/> vom Ende her.</summary>
        public static List<LogLine> Tail(Stream stream, LogEncoding encoding, string file, int lines, long maxBytes, out bool truncated)
        {
            long dataStart = encoding.Preamble, size = stream.Length, chunk = 64 * 1024;
            long start;
            string text;
            while (true)
            {
                var want = Math.Min(Math.Min(chunk, maxBytes), size - dataStart);
                start = Align(size - want, dataStart, encoding.CharSize, up: true);
                text = Decode(stream, encoding, start, size - start);
                if (CountNewlines(text) > lines || start <= dataStart || want >= maxBytes || want >= size - dataStart)
                    break;
                chunk *= 4;
            }
            var all = Split(text);
            // Mitten in einer Zeile begonnen: die angeschnittene Zeile fällt weg. Beginnt das Fenster genau nach einem
            // Zeilenumbruch, ist die erste Zeile vollständig und bleibt.
            var cut = start > dataStart && all.Count > 0 && !AfterNewline(stream, encoding, start) ? 1 : 0;
            // Nummer der ersten dekodierten Zeile: die Umbrüche davor plus eins.
            long? firstNumber = start <= dataStart ? 1 : start - dataStart <= MaxCountedPrefix ? CountNewlines(stream, encoding, dataStart, start) + 1 : (long?)null;
            var skip = Math.Max(cut, all.Count - lines);
            truncated = skip > 0 || start > dataStart;
            return all.Skip(skip).Select((line, i) => new LogLine { File = file, Number = firstNumber + skip + i, Text = Clip(line) }).ToList();
        }

        /// <summary>Die ersten <paramref name="lines"/> Zeilen, höchstens <paramref name="maxBytes"/>.</summary>
        public static List<LogLine> Head(Stream stream, LogEncoding encoding, string file, int lines, long maxBytes, out bool truncated)
        {
            long dataStart = encoding.Preamble, available = stream.Length - dataStart;
            var length = Align(Math.Min(available, maxBytes) + dataStart, dataStart, encoding.CharSize, up: false) - dataStart;
            var all = Split(Decode(stream, encoding, dataStart, length));
            // Abgeschnitten mitten in einer Zeile: die letzte Zeile ist unvollständig. Ist es die einzige (eine riesige Zeile),
            // bleibt ihr Anfang stehen, als abgeschnitten gekennzeichnet.
            if (length < available && !EndsWithNewline(stream, encoding, dataStart + length))
            {
                if (all.Count > 1)
                    all.RemoveAt(all.Count - 1);
                else if (all.Count == 1)
                    all[0] += " …";
            }
            truncated = length < available || all.Count > lines;
            return all.Take(lines).Select((line, i) => new LogLine { File = file, Number = i + 1, Text = Clip(line) }).ToList();
        }

        /// <summary>
        /// Zeilen, auf die <paramref name="pattern"/> passt, mit Kontext davor und danach; durchsucht höchstens die letzten
        /// <paramref name="maxBytes"/>. Gibt die Zahl der Treffer zurück.
        /// </summary>
        public static int Search(Stream stream, LogEncoding encoding, string file, Regex pattern, int context, int maxHits, long maxBytes,
            List<LogLine> output, out bool truncated, ICollection<string>? warnings = null)
        {
            long dataStart = encoding.Preamble, size = stream.Length;
            var start = Align(Math.Max(dataStart, size - maxBytes), dataStart, encoding.CharSize, up: true);
            long? number = start <= dataStart ? 0 : start - dataStart <= MaxCountedPrefix ? CountNewlines(stream, encoding, dataStart, start) : (long?)null;
            truncated = start > dataStart;
            stream.Position = start;
            var before = new Queue<LogLine>();
            int hits = 0, after = 0;
            var timedOut = false;
            using (var reader = new StreamReader(stream, encoding.Encoding, false, 65536, leaveOpen: true))
            {
                // Mitten in einer Zeile begonnen: die angeschnittene Zeile überspringen.
                if (start > dataStart && !AfterNewline(stream, encoding, start))
                {
                    stream.Position = start;
                    reader.DiscardBufferedData();
                    reader.ReadLine();
                    number++;
                }
                else
                {
                    stream.Position = start;
                    reader.DiscardBufferedData();
                }
                string? line;
                while ((line = reader.ReadLine()) != null)
                {
                    number++;
                    var current = new LogLine { File = file, Number = number, Text = Clip(line) };
                    bool match;
                    try
                    {
                        match = pattern.IsMatch(line);
                    }
                    catch (RegexMatchTimeoutException)
                    {
                        match = false;
                        timedOut = true;
                    }
                    if (match)
                    {
                        if (hits >= maxHits)
                        {
                            truncated = true;
                            break;
                        }
                        output.AddRange(before);
                        before.Clear();
                        current.Hit = true;
                        output.Add(current);
                        hits++;
                        after = context;
                    }
                    else if (after > 0)
                    {
                        output.Add(current);
                        after--;
                    }
                    else if (context > 0)
                    {
                        before.Enqueue(current);
                        if (before.Count > context)
                            before.Dequeue();
                    }
                }
            }
            if (timedOut)
                warnings?.Add($"{file}: Suchmuster bei einigen Zeilen zu aufwendig, diese übersprungen");
            return hits;
        }

        /// <summary>Text oder Regex, ohne Rücksicht auf Groß- und Kleinschreibung, mit Zeitgrenze je Zeile.</summary>
        /// <exception cref="ArgumentException">Ungültiger Regex.</exception>
        public static Regex Pattern(string pattern, bool isRegex) =>
            new Regex(isRegex ? pattern : Regex.Escape(pattern), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeout);

        public static string Clip(string line) =>
            line.Length <= LogQueries.MaxLineLength ? line : line.Substring(0, LogQueries.MaxLineLength) + " …";

        private static string Decode(Stream stream, LogEncoding encoding, long start, long length)
        {
            if (length <= 0)
                return "";
            var buffer = new byte[(int)Math.Min(length, int.MaxValue)];
            stream.Position = start;
            var read = ReadFully(stream, buffer, buffer.Length);
            return encoding.Encoding.GetString(buffer, 0, read);
        }

        private static List<string> Split(string text)
        {
            var lines = text.Replace("\r\n", "\n").Split('\n').Select(l => l.TrimEnd('\r')).ToList();
            if (lines.Count > 0 && lines[lines.Count - 1].Length == 0)
                lines.RemoveAt(lines.Count - 1);
            return lines;
        }

        private static int CountNewlines(string text)
        {
            var count = 0;
            foreach (var c in text)
                if (c == '\n')
                    count++;
            return count;
        }

        /// <summary>Zeilenumbrüche zwischen zwei Stellen, ohne zu dekodieren.</summary>
        private static long CountNewlines(Stream stream, LogEncoding encoding, long from, long to)
        {
            var buffer = new byte[1 << 16];
            long count = 0;
            stream.Position = from;
            var remaining = to - from;
            var bigEndian = encoding.Name.EndsWith("BE", StringComparison.Ordinal);
            while (remaining > 0)
            {
                var read = stream.Read(buffer, 0, (int)Math.Min(buffer.Length, remaining));
                if (read <= 0)
                    break;
                if (encoding.CharSize == 2)
                {
                    for (var i = 0; i + 1 < read; i += 2)
                        if (bigEndian ? buffer[i] == 0 && buffer[i + 1] == 0x0A : buffer[i] == 0x0A && buffer[i + 1] == 0)
                            count++;
                }
                else
                {
                    for (var i = 0; i < read; i++)
                        if (buffer[i] == 0x0A)
                            count++;
                }
                remaining -= read;
            }
            return count;
        }

        private static bool EndsWithNewline(Stream stream, LogEncoding encoding, long position) => AfterNewline(stream, encoding, position);

        /// <summary>Steht direkt vor dieser Stelle ein Zeilenumbruch? Dann beginnt dort eine ganze Zeile.</summary>
        private static bool AfterNewline(Stream stream, LogEncoding encoding, long position)
        {
            if (position - encoding.CharSize < encoding.Preamble)
                return true;
            var before = new byte[encoding.CharSize];
            stream.Position = position - encoding.CharSize;
            var read = ReadFully(stream, before, before.Length);
            stream.Position = position;
            if (read < before.Length)
                return false;
            return encoding.CharSize == 1 ? before[0] == 0x0A
                : encoding.Name.EndsWith("BE", StringComparison.Ordinal) ? before[0] == 0 && before[1] == 0x0A : before[0] == 0x0A && before[1] == 0;
        }

        /// <summary>Bei UTF-16 auf eine gerade Stelle ab dem Textbeginn runden.</summary>
        private static long Align(long position, long dataStart, int charSize, bool up)
        {
            if (position <= dataStart)
                return dataStart;
            var offset = position - dataStart;
            if (charSize == 2 && offset % 2 != 0)
                offset += up ? 1 : -1;
            return dataStart + offset;
        }

        private static int ReadFully(Stream stream, byte[] buffer, int count)
        {
            var total = 0;
            int read;
            while (total < count && (read = stream.Read(buffer, total, count - total)) > 0)
                total += read;
            return total;
        }

        private static bool IsUtf8(byte[] sample, int count)
        {
            // Am Ende der Probe kann ein Zeichen angeschnitten sein; das zählt nicht als Fehler.
            var length = count;
            for (var back = 1; back <= 3 && back <= count; back++)
            {
                var b = sample[count - back];
                if ((b & 0xC0) == 0xC0)
                {
                    length = count - back;
                    break;
                }
                if ((b & 0x80) == 0)
                    break;
            }
            try
            {
                new UTF8Encoding(false, true).GetString(sample, 0, length);
                return true;
            }
            catch (DecoderFallbackException)
            {
                return false;
            }
        }

        private static Encoding Windows1252()
        {
            try
            {
                return Encoding.GetEncoding(1252);
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException)
            {
                // Ohne Codepage-Anbieter (.NET ohne System.Text.Encoding.CodePages): Latin-1 trifft die meisten Zeichen.
                return Encoding.GetEncoding(28591);
            }
        }
    }

    /// <summary>Führt eine <see cref="LogQuery"/> auf diesem Rechner aus; der Runner liefert nur den <see cref="LogPathContext"/>.</summary>
    public static class LogFileReader
    {
        /// <summary>So viele Zeilen vom Ende zählt eine Liste nach Fehlern und Warnungen.</summary>
        public const int CountedLines = 500;

        /// <exception cref="UnauthorizedAccessException">Die verlangte Datei gehört zu keinem Muster der Quelle.</exception>
        /// <exception cref="ArgumentException">Ungültiger Regex.</exception>
        public static LogData Execute(LogQuery query, LogPathContext context)
        {
            var data = new LogData();
            if (query.Action == LogAction.List && query.Sources.Count > 0)
            {
                foreach (var source in query.Sources)
                    List(query, LogPaths.Expand(source.Paths, context, data.Warnings), data, source);
                return data;
            }
            var patterns = LogPaths.Expand(query.Paths, context, data.Warnings);
            switch (query.Action)
            {
                case LogAction.List:
                    List(query, patterns, data, null);
                    break;
                case LogAction.Read:
                    Read(query, patterns, data);
                    break;
                default:
                    SearchFiles(query, patterns, data);
                    break;
            }
            return data;
        }

        private static void List(LogQuery query, List<string> patterns, LogData data, LogSourcePaths? source)
        {
            var files = Files(patterns, query.ModifiedSinceUtc);
            data.Truncated |= files.Count > LogQueries.MaxListedFiles;
            var error = Optional(source?.ErrorPattern ?? query.ErrorPattern ?? LogQueries.DefaultErrorPattern);
            var warning = Optional(source?.WarningPattern ?? query.WarningPattern ?? LogQueries.DefaultWarningPattern);
            foreach (var (info, index) in files.Take(LogQueries.MaxListedFiles).Select((f, i) => (f, i)))
            {
                var entry = Info(info);
                entry.Source = source?.Key;
                if (index < LogQueries.CountedFiles)
                {
                    try
                    {
                        using (var stream = LogReader.Open(info.FullName))
                        {
                            var encoding = LogReader.Detect(stream);
                            entry.Encoding = encoding.Name;
                            var tail = LogReader.Tail(stream, encoding, info.FullName, CountedLines, 1024 * 1024, out _);
                            entry.Errors = Count(tail, error);
                            entry.WarningLines = Count(tail, warning, except: error);
                        }
                    }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                    {
                        data.Warnings.Add($"{info.FullName}: {ex.Message}");
                    }
                }
                data.Files.Add(entry);
            }
        }

        private static void Read(LogQuery query, List<string> patterns, LogData data)
        {
            var file = Allowed(query.File, patterns);
            var info = new FileInfo(file);
            using (var stream = LogReader.Open(file))
            {
                var encoding = LogReader.Detect(stream);
                var lines = LogQueries.LimitLines(query.Lines);
                var bytes = LogQueries.LimitBytes(query.MaxBytes);
                bool truncated;
                data.Lines = query.Part switch
                {
                    LogPart.Head => LogReader.Head(stream, encoding, file, lines, bytes, out truncated),
                    LogPart.All => LogReader.Head(stream, encoding, file, int.MaxValue, bytes, out truncated),
                    _ => LogReader.Tail(stream, encoding, file, lines, bytes, out truncated),
                };
                data.Truncated = truncated;
                var entry = Info(info);
                entry.Encoding = encoding.Name;
                data.Files.Add(entry);
            }
        }

        private static void SearchFiles(LogQuery query, List<string> patterns, LogData data)
        {
            if (string.IsNullOrEmpty(query.Pattern))
                throw new ArgumentException("Kein Suchbegriff");
            var regex = LogReader.Pattern(query.Pattern!, query.IsRegex);
            var files = query.File is null ? Files(patterns, query.ModifiedSinceUtc) : new List<FileInfo> { new FileInfo(Allowed(query.File, patterns)) };
            var maxHits = LogQueries.LimitHits(query.MaxHits);
            var context = LogQueries.LimitContext(query.Context);
            var total = 0;
            foreach (var info in files)
            {
                if (total >= maxHits)
                {
                    data.Truncated = true;
                    break;
                }
                try
                {
                    using (var stream = LogReader.Open(info.FullName))
                    {
                        var encoding = LogReader.Detect(stream);
                        var hits = LogReader.Search(stream, encoding, info.FullName, regex, context, maxHits - total, LogQueries.MaxSearchBytes, data.Lines, out var truncated, data.Warnings);
                        total += hits;
                        // Nur das Ende einer sehr großen Datei durchsucht, oder die Höchstzahl erreicht.
                        data.Truncated |= truncated;
                        var entry = Info(info);
                        entry.Encoding = encoding.Name;
                        entry.Hits = hits;
                        data.Files.Add(entry);
                    }
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    data.Warnings.Add($"{info.FullName}: {ex.Message}");
                }
            }
        }

        private static string Allowed(string? file, List<string> patterns)
        {
            if (file is null || !LogPaths.IsAllowed(file, patterns))
                throw new UnauthorizedAccessException($"Die Datei gehört zu keinem Pfad der Quelle: {file}");
            if (!File.Exists(file))
                throw new FileNotFoundException("Die Datei gibt es nicht (mehr)", file);
            var full = Path.GetFullPath(file);
            // Wie beim Auflisten: keine Verknüpfung (symbolischer Link, Junction) in der Datei oder einem Ordner darüber.
            if (LogPaths.HasReparsePoint(full))
                throw new UnauthorizedAccessException($"Die Datei liegt hinter einer Verknüpfung und wird nicht gelesen: {file}");
            return full;
        }

        private static List<FileInfo> Files(List<string> patterns, DateTime? modifiedSinceUtc) =>
            patterns.SelectMany(LogPaths.Find)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(f => new FileInfo(f))
                .Where(f => modifiedSinceUtc is null || f.LastWriteTimeUtc >= modifiedSinceUtc)
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .ToList();

        private static LogFileInfo Info(FileInfo file) => new LogFileInfo { Path = file.FullName, Size = file.Length, ModifiedUtc = file.LastWriteTimeUtc };

        private static Regex? Optional(string? pattern)
        {
            if (string.IsNullOrWhiteSpace(pattern))
                return null;
            try
            {
                return LogReader.Pattern(pattern!, isRegex: true);
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        private static int? Count(List<LogLine> lines, Regex? pattern, Regex? except = null)
        {
            if (pattern is null)
                return null;
            var count = 0;
            foreach (var line in lines)
            {
                try
                {
                    if (pattern.IsMatch(line.Text) && (except is null || !except.IsMatch(line.Text)))
                        count++;
                }
                catch (RegexMatchTimeoutException)
                {
                }
            }
            return count;
        }
    }
}
