using System.Text;
using Inventory.Contracts;

namespace Inventory.Tests;

/// <summary>Protokolldateien lesen: Muster, Pfadsicherheit, Kodierung, Ende/Anfang, Suche, IIS-Konfiguration. Mit echten Dateien.</summary>
public sealed class LogFileTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("inventory-logs-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    /// <summary>
    /// Schreibt die Datei und gibt ihren vollen Pfad zurück, wie der Runner ihn meldet: unter Windows ließe Path.Combine die "/"
    /// aus <paramref name="relative"/> stehen, der Runner normalisiert sie zu "\".
    /// </summary>
    private string Write(string relative, string text, Encoding encoding)
    {
        var path = Path.GetFullPath(Path.Combine(_root, relative));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text, encoding);
        return path;
    }

    private LogPathContext Context(params string[] profiles) => new()
    {
        ExpandEnvironment = s => s.Replace("%LOGROOT%", _root),
        UserProfiles = () => profiles.Select(p => Path.Combine(_root, "Users", p)),
        IisLogDirectories = () => [Path.Combine(_root, "iis", "W3SVC1"), Path.Combine(_root, "D-logs", "W3SVC2")],
    };

    private static string Lines(int count, string prefix = "line") => string.Join("\n", Enumerable.Range(1, count).Select(i => $"{prefix} {i}")) + "\n";

    [Fact]
    public void Patterns_expand_variables_users_and_iis_directories()
    {
        var warnings = new List<string>();
        var expanded = LogPaths.Expand(["%LOGROOT%/Acme/*.log", "{User}/AppData/client.log", LogQueries.IisToken, "relative/x.log", "%LOGROOT%/../etc/passwd", "%UNKNOWN%/x.log"],
            Context("anna", "ben"), warnings);

        Assert.Contains($"{_root}/Acme/*.log", expanded);
        Assert.Contains(Path.Combine(_root, "Users", "anna") + "/AppData/client.log", expanded);
        Assert.Contains(Path.Combine(_root, "Users", "ben") + "/AppData/client.log", expanded);
        // {IisLogDirs} allein meint die Protokolle in jedem Site-Ordner.
        Assert.Contains(Path.Combine(_root, "iis", "W3SVC1") + "\\*.log", expanded);
        Assert.Equal(3, warnings.Count);
        Assert.Contains(warnings, w => w.Contains("kein vollständiger Pfad"));
        Assert.Contains(warnings, w => w.Contains(".."));
        Assert.Contains(warnings, w => w.Contains("Umgebungsvariable"));
    }

    [Fact]
    public void Files_are_found_with_wildcards_in_folders_and_names()
    {
        Write("inetpub/W3SVC1/u_ex261201.log", "a", Encoding.UTF8);
        Write("inetpub/W3SVC2/u_ex261201.log", "b", Encoding.UTF8);
        Write("inetpub/W3SVC2/u_ex261201.log.bak", "c", Encoding.UTF8);
        Write("inetpub/other/u_ex261201.log", "d", Encoding.UTF8);

        var found = LogPaths.Find($"{_root}/inetpub/W3SVC*/*.log").Select(f => Path.GetRelativePath(_root, f).Replace('\\', '/')).Order().ToList();

        Assert.Equal(["inetpub/W3SVC1/u_ex261201.log", "inetpub/W3SVC2/u_ex261201.log"], found);
        Assert.Single(LogPaths.Find($"{_root}/inetpub/other/u_ex261201.log"));
        Assert.Empty(LogPaths.Find($"{_root}/missing/*.log"));
    }

    [Fact]
    public void Only_files_of_the_patterns_may_be_read()
    {
        var patterns = new[] { $"{_root}/Acme/Logs/*.log" };

        Assert.True(LogPaths.IsAllowed($"{_root}/Acme/Logs/client.log", patterns));
        Assert.True(LogPaths.IsAllowed($"{_root}/ACME/logs/CLIENT.LOG", patterns));
        Assert.False(LogPaths.IsAllowed($"{_root}/Acme/Logs/../../secret.log", patterns));
        Assert.False(LogPaths.IsAllowed($"{_root}/Acme/Logs/sub/client.log", patterns));
        Assert.False(LogPaths.IsAllowed($"{_root}/Acme/Logs/client.config", patterns));
        Assert.False(LogPaths.IsAllowed("Acme/Logs/client.log", patterns));
        Assert.False(LogPaths.IsAllowed("", patterns));
    }

    [Theory]
    [InlineData("utf8bom")]
    [InlineData("utf16le")]
    [InlineData("utf16le-nobom")]
    [InlineData("utf16be")]
    [InlineData("utf8")]
    [InlineData("latin")]
    public void Encodings_are_recognised(string kind)
    {
        var text = "Größe: 5 MB – Fehler 1603\r\nzweite Zeile\r\n";
        var (bytes, name) = kind switch
        {
            "utf8bom" => (Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(text)).ToArray(), "UTF-8"),
            "utf16le" => (Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(text)).ToArray(), "UTF-16 LE"),
            "utf16le-nobom" => (Encoding.Unicode.GetBytes(text), "UTF-16 LE"),
            "utf16be" => (Encoding.BigEndianUnicode.GetPreamble().Concat(Encoding.BigEndianUnicode.GetBytes(text)).ToArray(), "UTF-16 BE"),
            "utf8" => (Encoding.UTF8.GetBytes(text), "UTF-8"),
            _ => (Encoding.Latin1.GetBytes(text.Replace("–", "-")), "Windows-1252"),
        };
        var path = Path.Combine(_root, kind + ".log");
        File.WriteAllBytes(path, bytes);

        using var stream = LogReader.Open(path);
        var encoding = LogReader.Detect(stream);
        var lines = LogReader.Head(stream, encoding, path, 10, LogQueries.DefaultMaxBytes, out var truncated);

        Assert.Equal(name, encoding.Name);
        Assert.False(truncated);
        Assert.Equal(2, lines.Count);
        Assert.StartsWith("Größe: 5 MB", lines[0].Text);
        Assert.Equal("zweite Zeile", lines[1].Text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_end_of_a_large_file_comes_with_its_line_numbers(bool utf16)
    {
        var encoding = utf16 ? Encoding.Unicode : new UTF8Encoding(false);
        var path = Write("big.log", Lines(200_000), encoding);
        using var stream = LogReader.Open(path);
        var detected = LogReader.Detect(stream);

        var tail = LogReader.Tail(stream, detected, path, 5, LogQueries.DefaultMaxBytes, out var truncated);

        Assert.True(truncated);
        Assert.Equal(["line 199996", "line 199997", "line 199998", "line 199999", "line 200000"], tail.Select(l => l.Text));
        Assert.Equal([199996L, 199997, 199998, 199999, 200000], tail.Select(l => l.Number!.Value));

        // Kleiner als die Höchstgröße: das Ende hört an der Grenze auf und sagt, dass davor mehr steht.
        var limited = LogReader.Tail(stream, detected, path, 100_000, 64 * 1024, out var cut);
        Assert.True(cut);
        Assert.InRange(limited.Count, 1, 10_000);
        Assert.Equal("line 200000", limited[^1].Text);
        Assert.Equal(200000, limited[^1].Number);
    }

    [Fact]
    public void A_tail_window_that_starts_on_a_line_boundary_keeps_its_first_line()
    {
        // Zeilen zu genau 10 Bytes: das Fenster von 50 Bytes beginnt genau nach einem Zeilenumbruch.
        var path = Write("aligned.log", string.Concat(Enumerable.Range(1, 20).Select(i => $"line {i:D4}\n")), new UTF8Encoding(false));
        using var stream = LogReader.Open(path);
        var encoding = LogReader.Detect(stream);

        var tail = LogReader.Tail(stream, encoding, path, 100, 50, out var truncated);

        Assert.True(truncated);
        Assert.Equal(["line 0016", "line 0017", "line 0018", "line 0019", "line 0020"], tail.Select(l => l.Text));
        Assert.Equal([16L, 17, 18, 19, 20], tail.Select(l => l.Number!.Value));

        var output = new List<LogLine>();
        LogReader.Search(stream, encoding, path, LogReader.Pattern("line 0016", false), 0, 10, 50, output, out _);
        Assert.Equal(16, Assert.Single(output).Number);
    }

    [Fact]
    public void Files_behind_a_symbolic_link_are_neither_listed_nor_read()
    {
        var real = Write("real/app.log", "secret\n", Encoding.UTF8);
        Directory.CreateDirectory(Path.Combine(_root, "Acme"));
        Directory.CreateSymbolicLink(Path.Combine(_root, "Acme", "Logs"), Path.Combine(_root, "real"));
        var source = new List<string> { "%LOGROOT%/Acme/Logs/*.log" };
        var linked = Path.Combine(_root, "Acme", "Logs", "app.log");

        Assert.Empty(LogFileReader.Execute(new LogQuery { Action = LogAction.List, Paths = source }, Context()).Files);
        // Auch ein exakter Pfad ohne Platzhalter findet die Datei hinter der Verknüpfung nicht.
        Assert.Empty(LogPaths.Find(linked));
        Assert.True(LogPaths.HasReparsePoint(linked));
        Assert.False(LogPaths.HasReparsePoint(real));
        Assert.Throws<UnauthorizedAccessException>(() => LogFileReader.Execute(new LogQuery { Action = LogAction.Read, Paths = source, File = linked }, Context()));
    }

    [Fact]
    public void A_single_huge_line_cut_at_the_limit_is_marked()
    {
        var path = Write("oneline.log", new string('x', 100), new UTF8Encoding(false));
        using var stream = LogReader.Open(path);

        var head = LogReader.Head(stream, LogReader.Detect(stream), path, 10, 20, out var truncated);

        Assert.True(truncated);
        Assert.Equal(new string('x', 20) + " …", Assert.Single(head).Text);
    }

    [Fact]
    public void A_small_file_is_read_whole_from_head_or_tail()
    {
        var path = Write("small.log", Lines(3), Encoding.UTF8);
        using var stream = LogReader.Open(path);
        var encoding = LogReader.Detect(stream);

        Assert.Equal(["line 1", "line 2", "line 3"], LogReader.Tail(stream, encoding, path, 10, LogQueries.DefaultMaxBytes, out var tailCut).Select(l => l.Text));
        Assert.False(tailCut);
        var head = LogReader.Head(stream, encoding, path, 2, LogQueries.DefaultMaxBytes, out var headCut);
        Assert.Equal(["line 1", "line 2"], head.Select(l => l.Text));
        Assert.Equal([1L, 2], head.Select(l => l.Number!.Value));
        Assert.True(headCut);
    }

    [Fact]
    public void Search_returns_hits_with_context_and_stops_at_the_limit()
    {
        var text = string.Join("\n", Enumerable.Range(1, 50).Select(i => i % 10 == 0 ? $"{i} ERROR boom" : $"{i} INFO ok")) + "\n";
        var path = Write("search.log", text, Encoding.UTF8);
        using var stream = LogReader.Open(path);
        var encoding = LogReader.Detect(stream);
        var output = new List<LogLine>();

        var hits = LogReader.Search(stream, encoding, path, LogReader.Pattern("error", isRegex: false), context: 1, maxHits: 3, LogQueries.MaxSearchBytes, output, out var truncated);

        Assert.Equal(3, hits);
        Assert.True(truncated);
        Assert.Equal(["9 INFO ok", "10 ERROR boom", "11 INFO ok", "19 INFO ok", "20 ERROR boom", "21 INFO ok", "29 INFO ok", "30 ERROR boom", "31 INFO ok"], output.Select(l => l.Text));
        Assert.Equal([10L, 20, 30], output.Where(l => l.Hit).Select(l => l.Number!.Value));
    }

    [Fact]
    public void A_query_lists_reads_and_searches_only_within_its_source()
    {
        var newest = Write("Acme/Logs/client-2.log", "INFO start\nERROR [net] Zeitüberschreitung\nWARN retry\nINFO ok\n", Encoding.UTF8);
        File.SetLastWriteTimeUtc(newest, DateTime.UtcNow);
        var older = Write("Acme/Logs/client-1.log", "INFO alt\n", Encoding.Unicode);
        File.SetLastWriteTimeUtc(older, DateTime.UtcNow.AddDays(-2));
        var secret = Write("secret.log", "password=hunter2\n", Encoding.UTF8);
        var source = new List<string> { "%LOGROOT%/Acme/Logs/*.log" };

        var list = LogFileReader.Execute(new LogQuery { Action = LogAction.List, Paths = source }, Context());
        Assert.Equal([newest, older], list.Files.Select(f => f.Path));
        Assert.Equal((1, 1), (list.Files[0].Errors, list.Files[0].WarningLines));
        Assert.Equal("UTF-16 LE", list.Files[1].Encoding);

        var read = LogFileReader.Execute(new LogQuery { Action = LogAction.Read, Paths = source, File = newest, Part = LogPart.Tail, Lines = 2 }, Context());
        Assert.Equal(["WARN retry", "INFO ok"], read.Lines.Select(l => l.Text));

        var search = LogFileReader.Execute(new LogQuery { Action = LogAction.Search, Paths = source, Pattern = "zeitüberschreitung|alt", IsRegex = true, Context = 0 }, Context());
        Assert.Equal(["ERROR [net] Zeitüberschreitung", "INFO alt"], search.Lines.Select(l => l.Text));
        Assert.Equal([1, 1], search.Files.Select(f => f.Hits ?? 0));

        var recent = LogFileReader.Execute(new LogQuery { Action = LogAction.List, Paths = source, ModifiedSinceUtc = DateTime.UtcNow.AddDays(-1) }, Context());
        Assert.Equal([newest], recent.Files.Select(f => f.Path));

        // Eine Datei außerhalb der Quelle liest der Runner nie, auch nicht über "..".
        Assert.Throws<UnauthorizedAccessException>(() => LogFileReader.Execute(new LogQuery { Action = LogAction.Read, Paths = source, File = secret }, Context()));
        Assert.Throws<UnauthorizedAccessException>(() => LogFileReader.Execute(new LogQuery { Action = LogAction.Search, Paths = source, File = $"{_root}/Acme/Logs/../../secret.log", Pattern = "password" }, Context()));
        Assert.ThrowsAny<ArgumentException>(() => LogFileReader.Execute(new LogQuery { Action = LogAction.Search, Paths = source, Pattern = "(", IsRegex = true }, Context()));
    }

    [Fact]
    public void Iis_log_directories_come_from_the_site_configuration()
    {
        const string xml = """
            <configuration>
              <system.applicationHost>
                <sites>
                  <site name="Default Web Site" id="1"><bindings /></site>
                  <site name="Intranet" id="7"><logFile directory="D:\Logs\IIS" /></site>
                  <siteDefaults><logFile directory="%SystemDrive%\inetpub\logs\LogFiles" /></siteDefaults>
                </sites>
              </system.applicationHost>
            </configuration>
            """;
        Assert.Equal([@"%SystemDrive%\inetpub\logs\LogFiles\W3SVC1", @"D:\Logs\IIS\W3SVC7"], IisConfig.LogDirectories(xml));

        const string central = """
            <configuration><system.applicationHost>
              <log centralLogFileMode="CentralW3C"><centralW3CLogFile directory="E:\W3C" /></log>
              <sites><site name="a" id="1" /></sites>
            </system.applicationHost></configuration>
            """;
        Assert.Equal([@"E:\W3C"], IisConfig.LogDirectories(central));
        Assert.Equal([@"%SystemDrive%\inetpub\logs\LogFiles\W3SVC3"],
            IisConfig.LogDirectories("<configuration><system.applicationHost><sites><site id=\"3\" /></sites></system.applicationHost></configuration>"));
    }
}
