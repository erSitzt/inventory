using System.Globalization;
using System.Text.RegularExpressions;
using Inventory.Contracts;

namespace Inventory.Remoting;

/// <summary>Glaubwürdige Protokolldateien für die Simulation: Dateien zu den Mustern, Zeilen je nach Art der Datei, gefiltert wie beim Runner.</summary>
public static class SimulatedLogs
{
    private static readonly (string Token, string Value)[] Variables =
    [
        ("%SystemRoot%", @"C:\Windows"), ("%windir%", @"C:\Windows"), ("%ProgramData%", @"C:\ProgramData"), ("%ProgramFiles%", @"C:\Program Files"),
        ("%ProgramFiles(x86)%", @"C:\Program Files (x86)"), ("%SystemDrive%", "C:"), (LogQueries.UserToken, @"C:\Users\a.berg"),
        (LogQueries.IisToken, @"C:\inetpub\logs\LogFiles\W3SVC1\*.log"),
    ];

    public static LogData Create(LogQuery query, string host, DateTime nowUtc)
    {
        var data = new LogData();
        switch (query.Action)
        {
            case LogAction.List:
                var sources = query.Sources.Count > 0 ? query.Sources : [new LogSourcePaths { Paths = query.Paths }];
                foreach (var source in sources)
                {
                    foreach (var (path, age) in Files(source.Paths).Take(LogQueries.MaxListedFiles))
                    {
                        var lines = Lines(path, host, nowUtc);
                        data.Files.Add(new LogFileInfo
                        {
                            Source = query.Sources.Count > 0 ? source.Key : null, Path = path, Size = 4_096 + lines.Sum(l => l.Length) * (path.EndsWith("ERRORLOG", StringComparison.OrdinalIgnoreCase) ? 2 : 1) * 40,
                            ModifiedUtc = nowUtc.AddMinutes(-age), Encoding = path.Contains("MSI", StringComparison.OrdinalIgnoreCase) || path.Contains("ERRORLOG") ? "UTF-16 LE" : "UTF-8",
                            Errors = Count(lines, source.ErrorPattern ?? LogQueries.DefaultErrorPattern),
                            WarningLines = Count(lines, source.WarningPattern ?? LogQueries.DefaultWarningPattern),
                        });
                    }
                }
                break;
            case LogAction.Read:
                var file = query.File ?? "";
                RequireInSource(query, file);
                var all = Lines(file, host, nowUtc);
                var count = LogQueries.LimitLines(query.Lines);
                var skip = query.Part == LogPart.Tail ? Math.Max(0, all.Count - count) : 0;
                var take = query.Part == LogPart.All ? all.Count : count;
                data.Lines = [.. all.Skip(skip).Take(take).Select((text, i) => new LogLine { File = file, Number = skip + i + 1 + (query.Part == LogPart.Tail ? 2_800 : 0), Text = text })];
                data.Truncated = all.Count > take;
                data.Files.Add(new LogFileInfo { Path = file, Size = all.Sum(l => l.Length + 2), ModifiedUtc = nowUtc.AddMinutes(-3), Encoding = "UTF-8" });
                break;
            default:
                var pattern = LogReader.Pattern(query.Pattern ?? "", query.IsRegex);
                if (query.File is { } requested)
                    RequireInSource(query, requested);
                List<(string Path, int AgeMinutes)> files = query.File is { } only
                    ? [(only, 3)]
                    : [.. Files(query.Paths).Where(f => query.ModifiedSinceUtc is null || nowUtc.AddMinutes(-f.AgeMinutes) >= query.ModifiedSinceUtc)];
                var hits = 0;
                foreach (var (path, _) in files)
                {
                    var lines = Lines(path, host, nowUtc);
                    var found = 0;
                    var emitted = new HashSet<int>();
                    for (var i = 0; i < lines.Count && hits < LogQueries.LimitHits(query.MaxHits); i++)
                    {
                        if (!Matches(pattern, lines[i], data, path))
                            continue;
                        for (var j = Math.Max(0, i - query.Context); j <= Math.Min(lines.Count - 1, i + query.Context); j++)
                        {
                            if (emitted.Add(j))
                                data.Lines.Add(new LogLine { File = path, Number = j + 1, Text = lines[j], Hit = j == i });
                            else if (j == i)
                                data.Lines.First(l => l.File == path && l.Number == j + 1).Hit = true;
                        }
                        found++;
                        hits++;
                    }
                    data.Files.Add(new LogFileInfo { Path = path, Size = lines.Sum(l => l.Length + 2), ModifiedUtc = nowUtc, Encoding = "UTF-8", Hits = found });
                }
                data.Truncated = hits >= LogQueries.LimitHits(query.MaxHits);
                break;
        }
        return data;
    }

    /// <summary>Wie beim Runner: eine zu aufwendige Zeile gilt als kein Treffer und wird einmal je Datei gemeldet.</summary>
    private static bool Matches(Regex pattern, string line, LogData data, string file)
    {
        try
        {
            return pattern.IsMatch(line);
        }
        catch (RegexMatchTimeoutException)
        {
            var warning = $"{file}: search pattern too expensive for some lines, these were skipped";
            if (!data.Warnings.Contains(warning))
                data.Warnings.Add(warning);
            return false;
        }
    }

    /// <summary>Wie beim Runner: Zeilen, auf die ein Muster passt, mit Zeitgrenze; ein zu aufwendiges oder ungültiges Muster zählt nichts.</summary>
    private static int Count(List<string> lines, string pattern)
    {
        try
        {
            var regex = LogReader.Pattern(pattern, isRegex: true);
            return lines.Count(l => regex.IsMatch(l));
        }
        catch (Exception ex) when (ex is ArgumentException or RegexMatchTimeoutException)
        {
            return 0;
        }
    }

    /// <summary>Wie beim Runner: eine Datei nur, wenn sie zu den Pfaden der Quelle gehört.</summary>
    private static void RequireInSource(LogQuery query, string file)
    {
        if (!Files(query.Paths).Any(f => string.Equals(f.Path, file, StringComparison.OrdinalIgnoreCase)) && !query.Paths.Any(p => string.Equals(p, file, StringComparison.OrdinalIgnoreCase)))
            throw new UnauthorizedAccessException($"The file belongs to no path of the source: {file}");
    }

    /// <summary>Aus jedem Muster ein bis zwei Dateien: Variablen eingesetzt, Platzhalter durch passende Namen ersetzt.</summary>
    private static List<(string Path, int AgeMinutes)> Files(IEnumerable<string> patterns)
    {
        var result = new List<(string Path, int AgeMinutes)>();
        foreach (var raw in patterns)
        {
            var path = Variables.Aggregate(raw, (p, v) => p.Replace(v.Token, v.Value, StringComparison.OrdinalIgnoreCase));
            if (path.Contains('%'))
                continue;
            if (!path.Contains('*') && !path.Contains('?'))
            {
                result.Add((path, 3));
                continue;
            }
            path = Regex.Replace(path, @"W3SVC\*", "W3SVC1").Replace("MSSQL*.*", "MSSQL16.MSSQLSERVER").Replace("DhcpSrvLog-*", "DhcpSrvLog-Tue");
            var last = path.LastIndexOf('\\');
            var name = last < 0 ? path : path[(last + 1)..];
            var folder = last < 0 ? "" : path[..(last + 1)];
            string[] names = name switch
            {
                _ when name.StartsWith("MSI", StringComparison.OrdinalIgnoreCase) => ["MSI3f2a1.LOG"],
                _ when folder.Contains("W3SVC", StringComparison.OrdinalIgnoreCase) => ["u_ex261201.log", "u_ex261130.log"],
                _ when folder.EndsWith(@"\Temp\", StringComparison.OrdinalIgnoreCase) => ["Example-Client-7.5.log", "Example-Tool-2.1.log"],
                "ERRORLOG*" => ["ERRORLOG", "ERRORLOG.1"],
                "agent.log*" => ["agent.log", "agent.log.1"],
                _ => [name.Replace("*", "2026-12-01").Replace("?", "1"), name.Replace("*", "2026-11-30").Replace("?", "2")],
            };
            result.AddRange(names.Select((n, i) => (folder + n, i == 0 ? 3 : 60 * 24 + i)));
        }
        return [.. result.Distinct()];
    }

    /// <summary>Zeilen je nach Art der Datei; dieselbe Datei auf demselben Rechner sieht immer gleich aus.</summary>
    private static List<string> Lines(string path, string host, DateTime nowUtc)
    {
        var random = new Random((host + "|" + path).ToUpperInvariant().Aggregate(17, (h, c) => unchecked(h * 31 + c)));
        var start = nowUtc.Date.AddHours(7);
        string Time(int i) => start.AddSeconds(i * 37 + random.Next(30)).ToString("yyyy-MM-dd HH:mm:ss,fff", CultureInfo.InvariantCulture);
        var lines = new List<string>();
        if (path.Contains("W3SVC", StringComparison.OrdinalIgnoreCase))
        {
            lines.Add("#Software: Microsoft Internet Information Services 10.0");
            lines.Add("#Fields: date time s-ip cs-method cs-uri-stem cs-uri-query s-port cs-username c-ip cs(User-Agent) sc-status sc-substatus sc-win32-status time-taken");
            for (var i = 0; i < 120; i++)
            {
                var status = random.Next(20) switch { 0 => 500, 1 => 404, 2 => 401, _ => 200 };
                lines.Add($"{start.AddSeconds(i * 21):yyyy-MM-dd HH:mm:ss} 10.0.0.5 GET /api/{(i % 3 == 0 ? "orders" : "status")} - 443 - 10.0.4.{random.Next(2, 250)} Mozilla/5.0 {status} 0 {(status == 500 ? 64 : 0)} {random.Next(3, 900)}");
            }
            return lines;
        }
        if (path.Contains("MSI", StringComparison.OrdinalIgnoreCase) || path.EndsWith("Client-7.5.log", StringComparison.OrdinalIgnoreCase))
        {
            lines.Add($"=== Logging started: {start:dd.MM.yyyy  HH:mm:ss} ===");
            for (var i = 0; i < 60; i++)
                lines.Add($"MSI (s) (A4:2C) [{start.AddSeconds(i):HH:mm:ss}:{random.Next(1000):000}]: Executing op: FileCopy(Name=file{i}.dll,FileSize={random.Next(10_000, 900_000)})");
            lines.Add("CustomAction WriteConfig returned actual error code 1603 (note this may not be 100% accurate if translation happened inside sandbox)");
            lines.Add($"Action ended {start.AddSeconds(61):HH:mm:ss}: WriteConfig. Return value 3.");
            lines.Add("MSI (s) (A4:2C): Product: Example Client -- Installation failed.");
            lines.Add($"=== Logging stopped: {start.AddSeconds(62):dd.MM.yyyy  HH:mm:ss} ===");
            return lines;
        }
        string[] components = ["main", "net", "sync", "login", "report"];
        for (var i = 0; i < 200; i++)
        {
            var roll = random.Next(40);
            var level = roll == 0 ? "ERROR" : roll < 3 ? "WARN " : "INFO ";
            var message = roll == 0 ? random.Next(2) == 0 ? "Connection to app.example.local:7071 failed: timeout after 10 s" : "Template \"Monthly.tpl\" not found: C:\\Templates\\Monthly.tpl"
                : roll < 3 ? $"Retry {random.Next(1, 4)}/3 in 5 s" : $"Synchronised {random.Next(50, 400)} items, {random.Next(3)} conflicts";
            lines.Add($"{Time(i)} {level} [{components[random.Next(components.Length)]}] {message}");
        }
        return lines;
    }
}
