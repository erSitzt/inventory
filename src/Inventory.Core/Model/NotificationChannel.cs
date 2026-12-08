namespace Inventory.Core.Model;

public enum NotificationKind
{
    Email = 0,
    Webhook = 1,
}

/// <summary>Aufbau der Nachricht an einen Webhook.</summary>
public enum WebhookFormat
{
    /// <summary>Schlichtes JSON mit Titel, Text, Dringlichkeit und Link.</summary>
    Generic = 0,
    /// <summary>Adaptive Card für Microsoft Teams (Workflows-Webhook).</summary>
    Teams = 1,
    /// <summary>Blöcke für Slack und dazu kompatible Dienste.</summary>
    Slack = 2,
}

public enum SmtpSecurity
{
    /// <summary>Unverschlüsselt verbinden, dann STARTTLS (üblich auf Port 587).</summary>
    StartTls = 0,
    /// <summary>TLS von Beginn an (üblich auf Port 465).</summary>
    Ssl = 1,
    /// <summary>Unverschlüsselt, etwa für ein Relay im eigenen Netz (Port 25).</summary>
    None = 2,
}

/// <summary>Wie eine E-Mail aussieht.</summary>
public enum MailFormat
{
    /// <summary>Gestaltet (Kopfleiste, Tabelle, Knöpfe) mit einem Textteil für Programme ohne HTML.</summary>
    Html = 0,
    /// <summary>Nur Text, etwa für Ticketsysteme.</summary>
    Text = 1,
}

public enum NotificationSeverity
{
    Info = 0,
    Warning = 1,
    Error = 2,
    /// <summary>Ein gemeldetes Problem ist behoben (Entwarnung).</summary>
    Resolved = 3,
}

/// <summary>Eine Angabe neben der Nachricht, etwa „Paket: 7-Zip“.</summary>
public sealed record NotificationFact(string Label, string Value);

/// <summary>Eine Zeile der Aufzählung: <paramref name="Level"/> färbt den Wert, <paramref name="UsedPercent"/> (0–100) zeichnet einen Balken.</summary>
public sealed record NotificationRow(string Name, string? Link = null, string? Detail = null, string? Value = null,
    NotificationSeverity Level = NotificationSeverity.Info, double? UsedPercent = null);

/// <summary>Betroffene Rechner oder Dinge; <paramref name="More"/> zählt, was nicht mehr in die Nachricht passte.</summary>
public sealed record NotificationTable(string NameHeader, string? DetailHeader, string? ValueHeader, IReadOnlyList<NotificationRow> Rows, int More = 0);

/// <summary>Ein weiterer Knopf unter der Nachricht.</summary>
public sealed record NotificationAction(string Title, string Url);

/// <summary>
/// Eine Nachricht, wie sie an alle Kanäle geht; jeder Kanal bringt sie in seine Form. Titel, Text, Dringlichkeit und Link
/// tragen jede Nachricht; die übrigen Angaben machen E-Mail und Karten übersichtlicher und stehen in Textform ebenfalls drin.
/// </summary>
public sealed record Notification(string Title, string Text, NotificationSeverity Severity = NotificationSeverity.Info, string? Link = null)
{
    /// <summary>Name der Alarmregel, die meldet; steht unter dem Titel und im Betreff davor.</summary>
    public string? Rule { get; init; }
    /// <summary>Wo sich die Regel ansehen lässt.</summary>
    public string? RuleLink { get; init; }
    public IReadOnlyList<NotificationFact> Facts { get; init; } = [];
    public NotificationTable? Table { get; init; }
    /// <summary>Kleingedrucktes unter der Aufzählung, etwa woher die Werte stammen.</summary>
    public string? Note { get; init; }
    public IReadOnlyList<NotificationAction> Actions { get; init; } = [];

    /// <summary>Der Titel mit dem Namen der Regel davor, wie ihn Betreff und schlichte Formate zeigen.</summary>
    public string FullTitle => Rule is null ? Title : $"{Rule}: {Title}";
}

/// <summary>Ein Weg, auf dem der Server Nachrichten verschickt: ein Postfach-Verteiler oder ein Webhook.</summary>
public class NotificationChannel
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public NotificationKind Kind { get; set; }
    public bool Enabled { get; set; } = true;

    public string? SmtpHost { get; set; }
    public int SmtpPort { get; set; } = 587;
    public SmtpSecurity SmtpSecurity { get; set; }
    /// <summary>Anmeldung am Mailserver; null = ohne Anmeldung (Relay).</summary>
    public int? CredentialId { get; set; }
    public Credential? Credential { get; set; }
    public string? Sender { get; set; }
    /// <summary>Empfängeradressen, durch Komma, Semikolon oder Zeilenumbruch getrennt.</summary>
    public string? Recipients { get; set; }

    /// <summary>Über <see cref="Abstractions.ISecretProtector"/> verschlüsselte Adresse: sie enthält bei den meisten Diensten das Zugriffsgeheimnis.</summary>
    public string? ProtectedUrl { get; set; }
    public WebhookFormat WebhookFormat { get; set; }
    public MailFormat MailFormat { get; set; }

    public DateTime? LastSentUtc { get; set; }
    /// <summary>Fehler des letzten Versands; null nach einem erfolgreichen.</summary>
    public string? LastError { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;

    public static IReadOnlyList<string> ParseRecipients(string? recipients) =>
        (recipients ?? "").Split([',', ';', '\n', '\r', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
}
