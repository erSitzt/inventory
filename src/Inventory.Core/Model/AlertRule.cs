namespace Inventory.Core.Model;

/// <summary>Worauf eine Alarmregel reagiert. Die Zahlen stehen in der Datenbank: nur anhängen, nie umsortieren.</summary>
public enum AlertKind
{
    /// <summary>Ein Rechner kommt neu in eine Sammlung.</summary>
    CollectionEntered = 0,
    /// <summary>Eine Sammlung hat mindestens so viele Mitglieder wie die Schwelle.</summary>
    CollectionCount = 1,
    /// <summary>Ein Deployment ist abgeschlossen und hatte fehlgeschlagene Rechner.</summary>
    DeploymentFailed = 2,
    /// <summary>Ein Zeitplan konnte nicht laufen oder wurde verpasst.</summary>
    ScheduleFailed = 3,
    AdSyncFailed = 4,
    BackupFailed = 5,
    /// <summary>Die Selbstaktualisierung des Servers ist gescheitert.</summary>
    UpdateFailed = 6,
    /// <summary>Ein Rechner wurde neu angelegt (von Hand, per Import, AD-Abgleich oder Agent).</summary>
    NewComputer = 7,
    /// <summary>Mindestens so viele Rechner wie die Schwelle haben einen Fehler beim letzten Scan.</summary>
    ScanErrors = 8,
    /// <summary>Für eine Lizenz sind mehr Installationen gefunden als Lizenzen vorhanden.</summary>
    LicenseExceeded = 9,
    /// <summary>Der Gerätescan hat eine Adresse gefunden, die vorher nicht bekannt war.</summary>
    NewDevice = 10,
    /// <summary>Ein regelmäßiger Auftrag eines Plugins ist fehlgeschlagen.</summary>
    PluginFailed = 11,
    /// <summary>Ein KI-Assistent möchte ein noch nicht freigegebenes Paket verteilen.</summary>
    ApprovalRequested = 12,
    /// <summary>Das HTTPS-Zertifikat des Servers läuft bald ab oder lässt sich nicht laden.</summary>
    ServerCertificate = 13,

    // Prüfungen: lesen den Datenbestand je Rechner ab und führen offene Probleme (AlertProblem)
    /// <summary>Auf einem festen Laufwerk ist wenig Platz frei.</summary>
    DiskFull = 14,
    /// <summary>Ein physischer Datenträger meldet "Warning" oder "Unhealthy".</summary>
    DiskHealth = 15,
    /// <summary>Kein Echtzeitschutz oder veraltete Definitionen.</summary>
    AntivirusProblem = 16,
    FirewallOff = 17,
    /// <summary>Das Systemlaufwerk ist nicht verschlüsselt (BitLocker, FileVault).</summary>
    EncryptionOff = 18,
    /// <summary>Sicherheitsupdates stehen aus, und seit Tagen wurde nichts installiert.</summary>
    SecurityUpdatesPending = 19,
    /// <summary>Ein Neustart steht aus, und der Rechner läuft seit Tagen.</summary>
    RebootPending = 20,
    /// <summary>Seit Tagen weder an der Domäne angemeldet noch vom Inventory gesehen.</summary>
    NotSeen = 21,
    /// <summary>Der letzte Scan ist zu alt oder fehlt.</summary>
    ScanOutdated = 22,
    BatteryWorn = 23,
    /// <summary>Die Garantie läuft bald ab oder ist abgelaufen.</summary>
    WarrantyEnding = 24,

    // Prüfungen über Netzwerkgeräte, Subnetze und Hosts der Virtualisierung
    /// <summary>Der letzte Scan seines Bereichs hat das Gerät nicht mehr gefunden.</summary>
    DeviceUnreachable = 25,
    /// <summary>Toner, Tinte oder anderes Verbrauchsmaterial eines Druckers geht zur Neige.</summary>
    SupplyLow = 26,
    /// <summary>In einem Subnetz sind kaum noch Adressen frei.</summary>
    SubnetFull = 27,
    /// <summary>Die Verwaltung (vCenter, Hyper-V) meldet einen Host als nicht verbunden.</summary>
    HostDisconnected = 28,
    /// <summary>Ein automatisch startender Dienst läuft nicht (Prüfung je Rechner, nur angehängt).</summary>
    ServiceStopped = 29,
}

/// <summary>Grenzwerte einer Prüfung; welche gelten, hängt von der Art ab (<see cref="AlertRule.UsesPercent"/> usw.).</summary>
public sealed record AlertCheckSettings
{
    /// <summary>Platte: frei unter so viel Prozent; Akku: Zustand unter so viel Prozent. 0 = Teil der Bedingung entfällt.</summary>
    public int Percent { get; init; }
    /// <summary>Platte: frei unter so viel GB; 0 = Teil der Bedingung entfällt.</summary>
    public int Gigabytes { get; init; }
    public int Days { get; init; }
    /// <summary>Platte: nur das Systemlaufwerk (C:, beim Mac /) statt aller festen Laufwerke.</summary>
    public bool SystemDriveOnly { get; init; }
    /// <summary>Nur die Rechner der Sammlung <see cref="AlertRule.CollectionId"/>; ist die Sammlung gelöscht, ruht die Regel.</summary>
    public bool InCollection { get; init; }
    /// <summary>Gerät nicht erreichbar: erst nach so vielen Stunden ohne Sichtung.</summary>
    public int Hours { get; init; }
    /// <summary>Subnetz: frei weniger als so viele Adressen; 0 = Teil der Bedingung entfällt.</summary>
    public int Addresses { get; init; }
    /// <summary>Gerät nicht erreichbar: die Gerätearten als Bitmaske (1 &lt;&lt; DeviceKind); eine Zahl, damit der Vergleich der Einstellungen einfach bleibt.</summary>
    public int DeviceKinds { get; init; }

    public bool Includes(DeviceKind kind) => (DeviceKinds & (1 << (int)kind)) != 0;
    public static int Mask(IEnumerable<DeviceKind> kinds) => kinds.Aggregate(0, (mask, kind) => mask | 1 << (int)kind);

    /// <summary>Dienst läuft nicht: nur diese Dienste (Namen oder Anzeigenamen, durch Komma getrennt, * als Platzhalter); leer = alle automatischen.</summary>
    public string? Services { get; init; }
    /// <summary>Dienst läuft nicht: diese Dienste nie melden.</summary>
    public string? Exclude { get; init; }

    /// <summary>Dienste, die von selbst wieder enden oder nur bei Bedarf laufen, obwohl sie auf "Automatisch" stehen.</summary>
    public const string DefaultServiceExclusions = "gupdate, gupdatem, edgeupdate, edgeupdatem, sppsvc, MapsBroker, RemoteRegistry, tiledatamodelsvc, WbioSrvc";

    public static AlertCheckSettings Default(AlertKind kind) => kind switch
    {
        AlertKind.DiskFull => new() { Percent = 10, Gigabytes = 20 },
        AlertKind.SecurityUpdatesPending => new() { Days = 14 },
        AlertKind.RebootPending => new() { Days = 7 },
        AlertKind.NotSeen => new() { Days = 14 },
        AlertKind.ScanOutdated => new() { Days = 7 },
        AlertKind.BatteryWorn => new() { Percent = 60 },
        AlertKind.WarrantyEnding => new() { Days = 30 },
        AlertKind.DeviceUnreachable => new()
        {
            Hours = 2, DeviceKinds = Mask([DeviceKind.Switch, DeviceKind.Router, DeviceKind.Firewall, DeviceKind.AccessPoint, DeviceKind.Storage,
                DeviceKind.Printer, DeviceKind.Hypervisor, DeviceKind.Ups]),
        },
        AlertKind.SupplyLow => new() { Percent = 10 },
        AlertKind.SubnetFull => new() { Percent = 10, Addresses = 10 },
        AlertKind.ServiceStopped => new() { Exclude = DefaultServiceExclusions },
        _ => new(),
    };
}

/// <summary>Eine Regel, die bei einem Ereignis oder Zustand eine Nachricht über die Benachrichtigungskanäle schickt.</summary>
public class AlertRule
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public AlertKind Kind { get; set; }
    public bool Enabled { get; set; } = true;
    /// <summary>Für die Sammlungs-Regeln; wird die Sammlung gelöscht, ruht die Regel.</summary>
    public int? CollectionId { get; set; }
    public Collection? Collection { get; set; }
    /// <summary>Für <see cref="AlertKind.CollectionCount"/> und <see cref="AlertKind.ScanErrors"/>.</summary>
    public int? Threshold { get; set; }
    /// <summary>So lange nach einer Nachricht schickt die Regel keine weitere; 0 = jede.</summary>
    public int CooldownMinutes { get; set; }
    /// <summary>Leer = alle eingeschalteten Kanäle.</summary>
    public List<NotificationChannel> Channels { get; set; } = [];

    /// <summary>Für Prüfungen (<see cref="IsCheck"/>): Grenzwerte und Geltungsbereich.</summary>
    public AlertCheckSettings? Check { get; set; }
    /// <summary>Prüfungen melden auch, wenn ein Problem nicht mehr gefunden wird.</summary>
    public bool SendResolved { get; set; } = true;
    /// <summary>Prüfungen erinnern in diesem Abstand an Probleme, die noch offen sind; 0 = nie.</summary>
    public int ReminderHours { get; set; }
    /// <summary>
    /// Prüfungen melden beim ersten Durchlauf, was schon zutrifft. Sonst gilt der Ist-Zustand als gemeldet, und nur Neues
    /// kommt.
    /// </summary>
    public bool ReportExisting { get; set; } = true;
    /// <summary>Prüfungen: statt sofort einmal täglich zu dieser Uhrzeit (Minuten nach Mitternacht, Serverzeit) als Sammelmail; null = sofort.</summary>
    public int? DigestMinutes { get; set; }
    /// <summary>Wann die Regel zuletzt in einer Sammelmail stand.</summary>
    public DateTime? LastDigestUtc { get; set; }

    /// <summary>Was die Regel beim letzten Durchlauf gesehen hat (Mitglieder, Zeitpunkt, über der Schwelle): gemeldet wird nur die Veränderung.</summary>
    public string? State { get; set; }
    public DateTime? LastCheckedUtc { get; set; }
    public DateTime? LastFiredUtc { get; set; }
    public string? LastMessage { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;

    public static bool NeedsCollection(AlertKind kind) => kind is AlertKind.CollectionEntered or AlertKind.CollectionCount;
    public static bool NeedsThreshold(AlertKind kind) => kind is AlertKind.CollectionCount or AlertKind.ScanErrors;
    /// <summary>Liest den Bestand je Rechner ab und führt die Funde als offene Probleme bis sie behoben sind.</summary>
    public static bool IsCheck(AlertKind kind) => kind is >= AlertKind.DiskFull and <= AlertKind.ServiceStopped;
    /// <summary>Prüft Rechner und kann deshalb auf eine Sammlung beschränkt werden.</summary>
    public static bool IsComputerCheck(AlertKind kind) => kind is >= AlertKind.DiskFull and <= AlertKind.WarrantyEnding or AlertKind.ServiceStopped;
    public static bool UsesPercent(AlertKind kind) => kind is AlertKind.DiskFull or AlertKind.BatteryWorn or AlertKind.SupplyLow or AlertKind.SubnetFull;
    public static bool UsesDays(AlertKind kind) => kind is AlertKind.SecurityUpdatesPending or AlertKind.RebootPending or AlertKind.NotSeen
        or AlertKind.ScanOutdated or AlertKind.WarrantyEnding;

    /// <summary>Die Regel braucht eine Sammlung, die es nicht mehr gibt: Sie ruht.</summary>
    public bool CollectionMissing => (NeedsCollection(Kind) || IsComputerCheck(Kind) && Check?.InCollection == true) && CollectionId is null;
    /// <summary>Wird von einem Dienst gemeldet, statt aus dem Datenbestand abgelesen zu werden.</summary>
    public static bool IsEvent(AlertKind kind) => kind is AlertKind.ScheduleFailed or AlertKind.AdSyncFailed or AlertKind.BackupFailed or AlertKind.UpdateFailed
        or AlertKind.PluginFailed or AlertKind.ApprovalRequested or AlertKind.ServerCertificate;
}
