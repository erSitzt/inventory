using System.Text.RegularExpressions;
using Inventory.Contracts;
using Inventory.Core;
using Inventory.Core.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;

namespace Inventory.Data.Services;

/// <summary>Eine Standardquelle, wie Inventory sie mitbringt.</summary>
/// <param name="ErrorPattern">Eigene Erkennung von Fehlerzeilen, wenn die Vorgabe (ERROR, FATAL …) für dieses Format nicht passt.</param>
public sealed record LogSourceDefault(string Key, string Name, string Description, IReadOnlyList<string> Paths, IReadOnlyList<CollectionRule> Rules, bool MatchAll = true,
    string? ErrorPattern = null);

/// <summary>Was ein Administrator an einer Quelle einstellt.</summary>
public sealed record LogSourceInput(string Name, string? Description, IReadOnlyList<string> Paths, IReadOnlyList<CollectionRule> Rules, bool MatchAll,
    string? ErrorPattern, string? WarningPattern, int MaxReadMb, bool Enabled);

/// <summary>
/// Protokollquellen: welche Logdateien es gibt und für welche Rechner. Viewer und Operatoren lesen nur Dateien daraus; die
/// Standardquellen gelten von selbst, sobald der Scan das Passende auf einem Rechner findet (Dienst, Agent …).
/// </summary>
public sealed class LogSourceService(IDbContextFactory<InventoryDbContext> dbFactory, CollectionService collections, IStringLocalizer<SharedResource>? localizer = null,
    TimeProvider? time = null)
{
    private readonly IStringLocalizer<SharedResource> L = localizer ?? PassthroughLocalizer.Instance;
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public const int MaxPaths = 20;
    public const int MaxPathLength = 400;
    public const int MaxReadMbLimit = 50;

    private static CollectionRule ServiceRule(string name) => new() { Field = RuleField.Service, Operator = RuleOperator.Equals, Value = name };

    /// <summary>Nur Pfade, deren Ort sicher bekannt ist. Neue Einträge legt der Server beim nächsten Start an.</summary>
    public static readonly IReadOnlyList<LogSourceDefault> Defaults =
    [
        new("iis", "IIS", "Website logs (W3C) and HTTP.sys errors; moved log folders are read from applicationHost.config.",
            [LogQueries.IisToken, @"%SystemDrive%\inetpub\logs\LogFiles\W3SVC*\*.log", @"%SystemRoot%\System32\LogFiles\HTTPERR\httperr*.log"], [ServiceRule("W3SVC")]),
        new("sql-server", "SQL Server", "Error logs of the instances and of SQL Server Agent (default folder).",
            [@"%ProgramFiles%\Microsoft SQL Server\MSSQL*.*\MSSQL\Log\ERRORLOG*", @"%ProgramFiles%\Microsoft SQL Server\MSSQL*.*\MSSQL\Log\SQLAGENT.OUT"], [ServiceRule("MSSQL*")]),
        new("dhcp-server", "DHCP Server", "Daily logs of the DHCP server.", [@"%SystemRoot%\System32\dhcp\DhcpSrvLog-*.log"], [ServiceRule("DHCPServer")]),
        // NPS schreibt Accounting und Authentifizierung nur in Textdateien, wenn das unter "Accounting" eingeschaltet ist. Eine
        // Ablehnung (Access-Reject, Packet-Type 3) gilt als Fehlerzeile: im DTS-Format als XML-Element, im IAS-Format als
        // Attribut 4136 mit dem Wert 3.
        new("nps", "NPS", "Accounting and authentication logs of the Network Policy Server (IAS or DTS format), when logging to text files is switched on; rejected requests count as errors.",
            [@"%SystemRoot%\System32\LogFiles\IN*.log"], [ServiceRule("IAS")], ErrorPattern: @"<Packet-Type[^>]*>3</Packet-Type>|,4136,3(,|$)"),
        new("intune-ime", "Intune Management Extension", "Win32 apps, scripts and policies from Intune.",
            [@"%ProgramData%\Microsoft\IntuneManagementExtension\Logs\*.log"], [ServiceRule("IntuneManagementExtension")]),
        new("configmgr", "ConfigMgr client", "Logs of the Configuration Manager client.", [@"%SystemRoot%\CCM\Logs\*.log"], [ServiceRule("CcmExec")]),
        new("defender", "Microsoft Defender", "Support logs of the Defender service (updates, scans, detections).",
            [@"%ProgramData%\Microsoft\Windows Defender\Support\MPLog-*.log"], [ServiceRule("WinDefend")]),
        new("inventory-agent", "Inventory Agent", "Log of the Inventory agent.", [@"%ProgramFiles%\Inventory Agent\agent.log*"],
            [new CollectionRule { Field = RuleField.AgentPresent, Operator = RuleOperator.Equals, Value = "true" }]),
        new("msi", "Windows Installer (MSI)", "Installation logs, e.g. from packages with /l*v to C:\\Windows\\Temp.",
            [@"%SystemRoot%\Temp\*.log", @"{User}\AppData\Local\Temp\MSI*.log"], []),
        new("servicing", "Windows servicing", "Updates and Windows features (CBS, DISM).", [@"%SystemRoot%\Logs\CBS\CBS.log", @"%SystemRoot%\Logs\DISM\dism.log"], []),
        new("setupapi", "Device installation", "Driver and device installations (SetupAPI).", [@"%SystemRoot%\INF\setupapi.dev.log"], []),
    ];

    /// <summary>Legt fehlende Standardquellen an; vorhandene (auch geänderte oder abgeschaltete) bleiben, wie sie sind.</summary>
    public async Task EnsureDefaultsAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var existing = await db.LogSources.AsNoTracking().Select(s => new { s.BuiltInKey, s.Name }).ToListAsync(ct);
        var keys = existing.Where(e => e.BuiltInKey is not null).Select(e => e.BuiltInKey!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var names = existing.Select(e => e.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var source in Defaults.Where(d => !keys.Contains(d.Key)))
        {
            // Hat jemand eine eigene Quelle schon so genannt, bekommt der Standard einen Zusatz statt eines Fehlers (auch der
            // Zusatz kann vergeben sein, dann mit Nummer).
            var name = source.Name;
            for (var n = 1; names.Contains(name); n++)
                name = n == 1 ? $"{source.Name} (default)" : $"{source.Name} (default {n})";
            db.LogSources.Add(FromDefault(source, name));
            names.Add(name);
        }
        await db.SaveChangesAsync(ct);
    }

    public async Task<List<LogSource>> ListAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.LogSources.AsNoTracking().OrderBy(s => s.Name).ToListAsync(ct);
    }

    public async Task<LogSource?> GetAsync(int id, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.LogSources.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id, ct);
    }

    /// <summary>Prüft die Eingaben; null = in Ordnung, sonst die Meldung.</summary>
    public string? Validate(LogSourceInput input)
    {
        if (string.IsNullOrWhiteSpace(input.Name) || input.Name.Trim().Length > 200)
            return L["The name is required and may have at most 200 characters."];
        var paths = input.Paths.Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
        if (paths.Count == 0)
            return L["Enter at least one path."];
        if (paths.Count > MaxPaths)
            return L["At most {0} paths per source.", MaxPaths];
        if (paths.FirstOrDefault(p => !IsValidPattern(p)) is { } invalid)
            return L["\"{0}\" is not a valid path. It must start with a drive, \\\\server, an environment variable such as %ProgramData%, {{User}} or {{IisLogDirs}}, and may not contain \"..\".", invalid];
        foreach (var pattern in new[] { input.ErrorPattern, input.WarningPattern }.Where(p => !string.IsNullOrWhiteSpace(p)))
        {
            if (!IsValidRegex(pattern!))
                return L["\"{0}\" is not a valid regular expression.", pattern!];
        }
        if (input.MaxReadMb is < 1 or > MaxReadMbLimit)
            return L["At most read between 1 and {0} MB.", MaxReadMbLimit];
        return null;
    }

    /// <exception cref="ArgumentException">Ungültige Eingaben (<see cref="Validate"/>) oder der Name ist schon vergeben.</exception>
    /// <exception cref="KeyNotFoundException">Die Quelle gibt es nicht.</exception>
    public async Task<LogSource> SaveAsync(int? id, LogSourceInput input, string? user, CancellationToken ct = default)
    {
        if (Validate(input) is { } invalid)
            throw new ArgumentException(invalid);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var name = input.Name.Trim();
        if (await db.LogSources.AnyAsync(s => s.Name == name && s.Id != (id ?? 0), ct))
            throw new ArgumentException(L["A log source named \"{0}\" already exists.", name]);
        var source = id is null ? new LogSource { Name = name } : await db.LogSources.FirstOrDefaultAsync(s => s.Id == id, ct) ?? throw new KeyNotFoundException(L["Log source {0} not found.", id]);
        if (id is null)
            db.LogSources.Add(source);
        source.Name = name;
        source.Description = string.IsNullOrWhiteSpace(input.Description) ? null : input.Description.Trim();
        source.Paths = [.. input.Paths.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Trim()).Distinct(StringComparer.OrdinalIgnoreCase)];
        source.Rules = [.. input.Rules];
        source.MatchAll = input.MatchAll;
        source.ErrorPattern = string.IsNullOrWhiteSpace(input.ErrorPattern) ? null : input.ErrorPattern.Trim();
        source.WarningPattern = string.IsNullOrWhiteSpace(input.WarningPattern) ? null : input.WarningPattern.Trim();
        source.MaxReadMb = input.MaxReadMb;
        source.Enabled = input.Enabled;
        source.ModifiedUtc = _time.GetUtcNow().UtcDateTime;
        source.ModifiedBy = user;
        await db.SaveChangesAsync(ct);
        return source;
    }

    /// <exception cref="InvalidOperationException">Eine Standardquelle: die wird abgeschaltet, nicht gelöscht.</exception>
    public async Task DeleteAsync(int id, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var source = await db.LogSources.FirstOrDefaultAsync(s => s.Id == id, ct) ?? throw new KeyNotFoundException(L["Log source {0} not found.", id]);
        if (source.BuiltInKey is not null)
            throw new InvalidOperationException(L["Standard log sources are switched off, not deleted; otherwise the server would create them again."]);
        db.LogSources.Remove(source);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Eine Standardquelle wieder so, wie Inventory sie mitbringt, und eingeschaltet.</summary>
    public async Task<LogSource> ResetAsync(int id, string? user, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var source = await db.LogSources.FirstOrDefaultAsync(s => s.Id == id, ct) ?? throw new KeyNotFoundException(L["Log source {0} not found.", id]);
        var original = Defaults.FirstOrDefault(d => string.Equals(d.Key, source.BuiltInKey, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException(L["Only standard log sources can be reset."]);
        var fresh = FromDefault(original, source.Name);
        source.Description = fresh.Description;
        source.Paths = fresh.Paths;
        source.Rules = fresh.Rules;
        source.MatchAll = fresh.MatchAll;
        source.ErrorPattern = fresh.ErrorPattern;
        source.WarningPattern = null;
        source.MaxReadMb = fresh.MaxReadMb;
        source.Enabled = true;
        source.ModifiedUtc = _time.GetUtcNow().UtcDateTime;
        source.ModifiedBy = user;
        await db.SaveChangesAsync(ct);
        return source;
    }

    /// <summary>Die eingeschalteten Quellen, die für diesen Rechner gelten; für einen Mac keine (Protokolldateien liest nur der Windows-Runner).</summary>
    public async Task<List<LogSource>> ForComputerAsync(int computerId, CancellationToken ct = default)
    {
        await using (var db = await dbFactory.CreateDbContextAsync(ct))
        {
            if (await db.Computers.AnyAsync(c => c.Id == computerId && c.Platform == OsPlatform.MacOS, ct))
                return [];
        }
        var sources = (await ListAsync(ct)).Where(s => s.Enabled).ToList();
        var matches = await collections.MatchComputerAsync(computerId, [.. sources.Select(s => (s.MatchAll, s.Rules))], ct);
        return [.. sources.Where((_, i) => matches[i])];
    }

    /// <summary>Die Windows-Rechner, für die eine Quelle gilt.</summary>
    public async Task<HashSet<int>> ComputersAsync(LogSource source, CancellationToken ct = default)
    {
        var ids = await collections.MatchingIdsAsync(source.MatchAll, source.Rules, ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        ids.ExceptWith(await db.Computers.Where(c => c.Platform == OsPlatform.MacOS).Select(c => c.Id).ToListAsync(ct));
        return ids;
    }

    /// <summary>
    /// Ein Muster beginnt mit einem Laufwerk, \\Server, einer Umgebungsvariablen oder einem Platzhalter und enthält kein "..".
    /// Ob es auf dem Rechner etwas findet, zeigt "Auf Rechner testen".
    /// </summary>
    public static bool IsValidPattern(string pattern)
    {
        var p = pattern.Trim();
        if (p.Length == 0 || p.Length > MaxPathLength || p.Split('\\', '/').Any(s => s == "..") || p.Any(char.IsControl) || p.IndexOfAny(['"', '<', '>', '|']) >= 0)
            return false;
        return Regex.IsMatch(p, @"^([A-Za-z]:[\\/]|\\\\[^\\]+\\|%[A-Za-z0-9_()]+%|\{User\}|\{IisLogDirs\})", RegexOptions.IgnoreCase);
    }

    public static bool IsValidRegex(string pattern)
    {
        try
        {
            _ = LogReader.Pattern(pattern, isRegex: true);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private LogSource FromDefault(LogSourceDefault source, string name) => new()
    {
        Name = name,
        Description = source.Description,
        Paths = [.. source.Paths],
        Rules = [.. source.Rules.Select(r => new CollectionRule { Field = r.Field, Operator = r.Operator, Value = r.Value, Value2 = r.Value2 })],
        MatchAll = source.MatchAll,
        ErrorPattern = source.ErrorPattern,
        BuiltInKey = source.Key,
        Enabled = true,
        ModifiedUtc = _time.GetUtcNow().UtcDateTime,
        ModifiedBy = "Inventory",
    };
}
