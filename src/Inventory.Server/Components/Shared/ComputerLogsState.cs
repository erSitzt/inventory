using Inventory.Contracts;
using Inventory.Core.Model;
using Inventory.Data.Services;

namespace Inventory.Server.Components.Shared;

/// <summary>Dateibaum und gewählte Datei des Reiters Protokolldateien; lebt so lange wie die Rechnerseite.</summary>
public sealed class ComputerLogsState
{
    public bool Listing { get; set; }
    public List<LogSource> Sources { get; set; } = [];
    public LogFilesOutcome? List { get; set; }
    /// <summary>Dateien eines freien Pfads (nur Administratoren).</summary>
    public LogFilesOutcome? AdHocList { get; set; }
    public string? AdHocPath { get; set; }

    /// <summary>Gewählte Datei: Quelle (null = freier Pfad) und voller Pfad.</summary>
    public LogSource? Source { get; set; }
    public string? File { get; set; }
    public LogPart Part { get; set; } = LogPart.Tail;
    public bool Reading { get; set; }
    public LogFilesOutcome? Read { get; set; }
    public DateTime ReadUtc { get; set; }

    public string? Filter { get; set; }
    /// <summary>"" = alle Zeilen, "e" = Fehler, "w" = Fehler und Warnungen.</summary>
    public string Level { get; set; } = "";
    public bool Context { get; set; } = true;
    public bool Wrap { get; set; }
    public bool Follow { get; set; }
}
