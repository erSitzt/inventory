using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Inventory.Core.Abstractions;
using Inventory.Core.Model;
using Microsoft.Extensions.Localization;

namespace Inventory.Data.Services;

/// <summary>Firmenlogo und -name für den Kopf der E-Mails (aus den Einstellungen für Berichte).</summary>
public sealed record MailBranding(string? Organization, byte[]? Logo, string? LogoContentType);

/// <summary>Der HTML-Teil einer E-Mail und die Bilder, auf die er verweist.</summary>
public sealed record MailHtml(string Html, IReadOnlyList<MailInlineImage> Images);

/// <summary>
/// Bringt eine <see cref="Notification"/> in die Form der Kanäle: E-Mail (HTML und Text), Teams-Karte, Slack-Blöcke und
/// schlichtes JSON. Alles, was aus dem Datenbestand stammt (Rechnernamen, Fehlertexte), wird für das Ziel maskiert.
/// </summary>
public static class NotificationFormat
{
    /// <summary>So viele Zeilen zeigen Karte und Slack höchstens; die E-Mail zeigt alle, die die Nachricht trägt.</summary>
    public const int MaxCardRows = 10;
    public const string LogoContentId = "inventory-logo";
    private const string Font = "'Segoe UI',Roboto,Helvetica,Arial,sans-serif";
    private const string Navy = "#01244f";
    private const string Blue = "#0664aa";
    private const string Muted = "#6b7280";

    private static readonly Lazy<byte[]> InventoryLogo = new(() =>
    {
        using var stream = typeof(NotificationFormat).Assembly.GetManifestResourceStream("Inventory.Data.mail-logo.png")
                           ?? throw new InvalidOperationException("mail-logo.png fehlt als Ressource");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    });

    private static readonly JsonSerializerOptions Json = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    public static string Color(NotificationSeverity severity) => severity switch
    {
        NotificationSeverity.Error => "#dc2626",
        NotificationSeverity.Warning => "#d97706",
        NotificationSeverity.Resolved => "#059669",
        _ => "#0284c7",
    };

    public static string Badge(NotificationSeverity severity, IStringLocalizer L) => severity switch
    {
        NotificationSeverity.Error => L["Error"],
        NotificationSeverity.Warning => L["Warning"],
        NotificationSeverity.Resolved => L["Resolved"],
        _ => L["Information"],
    };

    public static string Subject(Notification notification) => notification.Severity switch
    {
        NotificationSeverity.Error => "[Inventory] ✖ ",
        NotificationSeverity.Warning => "[Inventory] ⚠ ",
        NotificationSeverity.Resolved => "[Inventory] ✔ ",
        _ => "[Inventory] ",
    } + OneLine(notification.FullTitle);

    /// <summary>Betreffzeilen und Überschriften dürfen keinen Zeilenumbruch tragen (sonst ließen sich Kopfzeilen einschleusen).</summary>
    public static string OneLine(string text) => string.Join(' ', text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    /// <summary>Der Textteil: der Text, darunter Angaben, Aufzählung, Hinweis und zuletzt der Link.</summary>
    public static string MailText(Notification notification, IStringLocalizer L)
    {
        var text = new StringBuilder(notification.Text.ReplaceLineEndings("\r\n"));
        void Block(IEnumerable<string> lines)
        {
            var list = lines.ToList();
            if (list.Count == 0)
                return;
            if (text.Length > 0)
                text.Append("\r\n\r\n");
            text.AppendJoin("\r\n", list);
        }
        Block(notification.Facts.Select(f => $"{OneLine(f.Label)}: {OneLine(f.Value)}"));
        if (notification.Table is { } table)
            Block(table.Rows.Select(r => "- " + RowText(r)).Concat(table.More > 0 ? [L["and {0} more", table.More].Value] : []));
        if (notification.Note is not null)
            Block([notification.Note.ReplaceLineEndings("\r\n")]);
        if (notification.Link is not null)
            Block([notification.Link]);
        return text.ToString();
    }

    private static string RowText(NotificationRow row) =>
        OneLine(row.Name) + (row.Detail is null ? "" : $" ({OneLine(row.Detail)})") + (row.Value is null ? "" : $": {OneLine(row.Value)}");

    /// <summary>
    /// Die gestaltete E-Mail: Kopfleiste mit Logo und Dringlichkeit, Titel, Text, Angaben, Tabelle, Knöpfe. Tabellen statt
    /// Flexbox und Stile direkt an den Elementen, weil Outlook kaum anderes versteht.
    /// </summary>
    /// <param name="when">Zeitpunkt in Ortszeit, wie er unter dem Titel steht.</param>
    public static MailHtml MailHtml(Notification notification, string when, MailBranding? branding, IStringLocalizer L)
    {
        var color = Color(notification.Severity);
        var html = new StringBuilder();
        var images = new List<MailInlineImage>();

        // Mit Firmenlogo bleibt die Kopfleiste hell: ein dunkles Logo verschwände sonst auf Dunkelblau.
        var ownLogo = branding?.Logo is { Length: > 0 } && branding.LogoContentType is not null;
        images.Add(ownLogo ? new MailInlineImage(LogoContentId, branding!.LogoContentType!, branding.Logo!) : new MailInlineImage(LogoContentId, "image/png", InventoryLogo.Value));
        var headerBackground = ownLogo ? "#ffffff" : Navy;
        var headerBorder = ownLogo ? "border-bottom:1px solid #e5e7eb;" : "";
        var logoAlt = ownLogo ? branding!.Organization ?? "Logo" : "Inventory";
        var logoHeight = ownLogo ? 32 : 24;

        html.Append($"""<!DOCTYPE html><html><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1"><meta name="color-scheme" content="light only"><title>{E(notification.Title)}</title></head>""");
        html.Append($"""<body style="margin:0;padding:0;background:#f3f4f6;-webkit-text-size-adjust:100%">""");
        // Vorschauzeile im Posteingang: sonst zeigten manche Programme die Alt-Texte der Bilder.
        html.Append($"""<div style="display:none;max-height:0;overflow:hidden;mso-hide:all">{E(Preview(notification))}</div>""");
        html.Append("""<table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0" style="background:#f3f4f6"><tr><td align="center" style="padding:24px 12px">""");
        html.Append($"""<table role="presentation" width="600" cellpadding="0" cellspacing="0" border="0" style="width:100%;max-width:600px;background:#ffffff;border:1px solid #e5e7eb;border-radius:10px;border-collapse:separate;font-family:{Font};color:#111827">""");

        // Kopf
        html.Append($"""<tr><td style="background:{headerBackground};{headerBorder}padding:14px 22px;border-radius:10px 10px 0 0">""");
        html.Append("""<table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0"><tr>""");
        html.Append($"""<td style="vertical-align:middle"><img src="cid:{LogoContentId}" alt="{E(logoAlt)}" height="{logoHeight}" style="display:block;height:{logoHeight}px;width:auto;max-width:220px;border:0;color:{(ownLogo ? Navy : "#ffffff")};font-family:{Font};font-size:16px;font-weight:600"></td>""");
        html.Append($"""<td align="right" style="vertical-align:middle"><span style="display:inline-block;background:{color};color:#ffffff;border-radius:999px;padding:3px 11px;font-size:12px;font-weight:700;font-family:{Font};white-space:nowrap">{E(Badge(notification.Severity, L))}</span></td>""");
        html.Append("</tr></table></td></tr>");
        html.Append($"""<tr><td style="background:{color};height:4px;line-height:4px;font-size:4px">&nbsp;</td></tr>""");

        // Inhalt
        html.Append("""<tr><td style="padding:22px 26px 8px">""");
        html.Append($"""<h1 style="margin:0 0 4px;font-size:20px;line-height:1.3;font-weight:600;color:#111827;font-family:{Font}">{E(notification.Title)}</h1>""");
        var subtitle = string.Join(" · ", new[] { notification.Rule is null ? null : L["Rule \"{0}\"", notification.Rule].Value, when }.Where(s => !string.IsNullOrEmpty(s)));
        html.Append($"""<div style="color:{Muted};font-size:13px;line-height:1.4;margin:0 0 16px;font-family:{Font}">{E(subtitle)}</div>""");
        if (!string.IsNullOrWhiteSpace(notification.Text))
            html.Append($"""<p style="margin:0 0 14px;font-size:14px;line-height:1.5;color:#1f2937;font-family:{Font}">{Lines(notification.Text)}</p>""");
        if (notification.Facts.Count > 0)
        {
            html.Append("""<table role="presentation" cellpadding="0" cellspacing="0" border="0" style="margin:0 0 14px;font-size:14px;line-height:1.5">""");
            foreach (var fact in notification.Facts)
                html.Append($"""<tr><td style="padding:2px 16px 2px 0;color:{Muted};vertical-align:top;white-space:nowrap;font-family:{Font}">{E(fact.Label)}</td><td style="padding:2px 0;color:#111827;font-family:{Font}">{Lines(fact.Value)}</td></tr>""");
            html.Append("</table>");
        }
        if (notification.Table is { Rows.Count: > 0 } table)
            AppendTable(html, table, L);
        if (notification.Note is not null)
            html.Append($"""<div style="font-size:12.5px;line-height:1.5;color:{Muted};margin:12px 0 4px;font-family:{Font}">{Lines(notification.Note)}</div>""");
        html.Append("</td></tr>");

        // Knöpfe: der erste gefüllt, die übrigen umrandet. Eine Zeile mit einer Zelle je Knopf hält auch in Outlook nebeneinander.
        var buttons = Buttons(notification, L).ToList();
        if (buttons.Count > 0)
        {
            html.Append("""<tr><td style="padding:8px 26px 22px"><table role="presentation" cellpadding="0" cellspacing="0" border="0"><tr>""");
            for (var i = 0; i < buttons.Count; i++)
            {
                var (background, foreground, border) = i == 0 ? (Blue, "#ffffff", Blue) : ("#ffffff", Blue, "#b9d3ec");
                if (i > 0)
                    html.Append("""<td width="10" style="font-size:0;line-height:0">&nbsp;</td>""");
                html.Append($"""<td style="background:{background};border:1px solid {border};border-radius:8px"><a href="{E(buttons[i].Url)}" style="display:inline-block;padding:10px 18px;font-size:14px;font-weight:600;color:{foreground};text-decoration:none;font-family:{Font};white-space:nowrap">{E(buttons[i].Title)}</a></td>""");
            }
            html.Append("</tr></table></td></tr>");
        }

        // Fuß
        var footer = branding?.Organization is { } organization ? L["Sent by Inventory for {0}", organization] : L["Sent by Inventory"];
        html.Append($"""<tr><td style="background:#f8f9fb;border-top:1px solid #e5e7eb;padding:12px 26px;font-size:12px;line-height:1.5;color:{Muted};border-radius:0 0 10px 10px;font-family:{Font}">{E(footer)}</td></tr>""");
        html.Append("</table></td></tr></table></body></html>");
        return new MailHtml(html.ToString(), images);
    }

    private static void AppendTable(StringBuilder html, NotificationTable table, IStringLocalizer L)
    {
        var hasDetail = table.Rows.Any(r => r.Detail is not null);
        var hasValue = table.Rows.Any(r => r.Value is not null);
        var hasBar = table.Rows.Any(r => r.UsedPercent is not null);
        var columns = 1 + (hasDetail ? 1 : 0) + (hasValue ? 1 : 0) + (hasBar ? 1 : 0);
        const string head = "text-align:left;font-size:12px;color:" + Muted + ";font-weight:600;border-bottom:1px solid #e5e7eb;padding:6px 8px 6px 0;font-family:" + Font;
        const string cell = "border-bottom:1px solid #f0f1f4;padding:8px 8px 8px 0;vertical-align:middle;font-family:" + Font;

        // Anders als die Layout-Tabellen ringsum eine echte Datentabelle: Screenreader ordnen die Zellen den Spaltenköpfen zu.
        html.Append("""<table width="100%" cellpadding="0" cellspacing="0" border="0" style="border-collapse:collapse;font-size:13.5px;line-height:1.4;margin:0 0 6px">""");
        html.Append($"""<tr><th scope="col" style="{head}">{E(table.NameHeader)}</th>""");
        if (hasDetail)
            html.Append($"""<th scope="col" style="{head}">{E(table.DetailHeader ?? "")}</th>""");
        if (hasValue)
            html.Append($"""<th scope="col" style="{head}">{E(table.ValueHeader ?? "")}</th>""");
        if (hasBar)
            html.Append($"""<th scope="col" style="{head}"></th>""");
        html.Append("</tr>");
        foreach (var row in table.Rows)
        {
            var name = SafeLink(row.Link) is { } link
                ? $"""<a href="{E(link)}" style="color:{Blue};text-decoration:none;font-weight:600">{E(row.Name)}</a>"""
                : $"""<span style="font-weight:600">{E(row.Name)}</span>""";
            html.Append($"""<tr><td style="{cell}">{name}</td>""");
            if (hasDetail)
                html.Append($"""<td style="{cell};color:#374151">{E(row.Detail ?? "")}</td>""");
            if (hasValue)
                html.Append($"""<td style="{cell};color:{ValueColor(row.Level)};font-weight:{(row.Level is NotificationSeverity.Info ? 400 : 600)}">{E(row.Value ?? "")}</td>""");
            if (hasBar)
            {
                html.Append($"""<td style="{cell};white-space:nowrap">""");
                if (row.UsedPercent is { } used)
                {
                    // Ein Rest bleibt sichtbar, damit 100 % und 0 % nicht wie ein leerer oder fehlender Balken aussehen.
                    var filled = (int)Math.Round(Math.Clamp(used, 2, 98));
                    var barColor = row.Level is NotificationSeverity.Error or NotificationSeverity.Warning ? Color(row.Level) : Blue;
                    html.Append($"""<table role="presentation" width="92" cellpadding="0" cellspacing="0" border="0" style="width:92px;border-collapse:collapse"><tr><td width="{filled}%" style="background:{barColor};height:7px;font-size:0;line-height:0">&nbsp;</td><td style="background:#eceff3;height:7px;font-size:0;line-height:0">&nbsp;</td></tr></table>""");
                }
                html.Append("</td>");
            }
            html.Append("</tr>");
        }
        if (table.More > 0)
            html.Append($"""<tr><td colspan="{columns}" style="padding:8px 0 0;color:{Muted};font-size:13px;font-family:{Font}">{E(L["and {0} more", table.More])}</td></tr>""");
        html.Append("</table>");
    }

    private static string ValueColor(NotificationSeverity level) => level switch
    {
        NotificationSeverity.Error or NotificationSeverity.Warning or NotificationSeverity.Resolved => Color(level),
        _ => "#111827",
    };

    /// <summary>Knöpfe unter der Nachricht: Link, Regel, weitere – nur http(s).</summary>
    private static IEnumerable<NotificationAction> Buttons(Notification notification, IStringLocalizer L)
    {
        if (SafeLink(notification.Link) is { } link)
            yield return new NotificationAction(L["Open in Inventory"], link);
        if (SafeLink(notification.RuleLink) is { } rule)
            yield return new NotificationAction(L["View rule"], rule);
        foreach (var action in notification.Actions)
            if (SafeLink(action.Url) is { } url)
                yield return action with { Url = url };
    }

    private static string? SafeLink(string? url) =>
        url is not null && Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http" ? uri.AbsoluteUri : null;

    private static string Preview(Notification notification)
    {
        var line = OneLine(string.IsNullOrWhiteSpace(notification.Text) ? notification.Title : notification.Text);
        return line.Length > 140 ? line[..140] : line;
    }

    /// <summary>Maskiert nur, was HTML bedeutet; Umlaute bleiben lesbar statt als Zahlen-Entität (die Mail ist UTF-8).</summary>
    private static string E(string text) => text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;").Replace("'", "&#39;");

    private static string Lines(string text) => string.Join("<br>", text.ReplaceLineEndings("\n").Split('\n').Select(E));

    /// <summary>Die Nachricht in der Form, die der Dienst hinter dem Webhook erwartet.</summary>
    public static string Payload(WebhookFormat format, Notification notification, DateTime timeUtc, IStringLocalizer L) => format switch
    {
        WebhookFormat.Teams => JsonSerializer.Serialize(TeamsMessage(notification, L), Json),
        WebhookFormat.Slack => JsonSerializer.Serialize(SlackMessage(notification, L), Json),
        _ => JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            // Die ersten Felder gab es schon immer; Abnehmer, die nur sie kennen, bleiben heil.
            ["source"] = "Inventory",
            ["title"] = OneLine(notification.FullTitle),
            ["text"] = notification.Text,
            ["severity"] = notification.Severity.ToString().ToLowerInvariant(),
            ["link"] = notification.Link,
            ["timeUtc"] = timeUtc.ToString("O"),
            ["rule"] = notification.Rule,
            ["facts"] = notification.Facts.Select(f => new { label = f.Label, value = f.Value }),
            ["items"] = (notification.Table?.Rows ?? []).Select(r => new { name = r.Name, link = r.Link, detail = r.Detail, value = r.Value, level = r.Level.ToString().ToLowerInvariant() }),
            ["more"] = notification.Table?.More ?? 0,
            ["note"] = notification.Note,
        }),
    };

    /// <summary>
    /// Adaptive Card 1.4 für einen Teams-Workflow: farbiger Kopf, Angaben, eine Zeile je Rechner, Knöpfe. Ohne Bilder: Teams
    /// lädt sie aus der Cloud und erreicht einen internen Server nicht.
    /// </summary>
    private static object TeamsMessage(Notification notification, IStringLocalizer L)
    {
        var icon = notification.Severity switch
        {
            NotificationSeverity.Error => "❗ ",
            NotificationSeverity.Warning => "⚠️ ",
            NotificationSeverity.Resolved => "✅ ",
            _ => "",
        };
        var body = new List<object>
        {
            new Dictionary<string, object?>
            {
                ["type"] = "Container",
                ["style"] = notification.Severity switch
                {
                    NotificationSeverity.Error => "attention",
                    NotificationSeverity.Warning => "warning",
                    NotificationSeverity.Resolved => "good",
                    _ => "emphasis",
                },
                ["bleed"] = true,
                ["items"] = new object[]
                {
                    new { type = "TextBlock", text = icon + OneLine(notification.Title), weight = "Bolder", size = "Medium", wrap = true },
                    new { type = "TextBlock", text = string.Join(" · ", new[] { notification.Rule, Badge(notification.Severity, L) }.Where(s => s is not null)), isSubtle = true, spacing = "None", size = "Small", wrap = true },
                },
            },
        };
        if (!string.IsNullOrWhiteSpace(notification.Text))
            body.Add(new { type = "TextBlock", text = notification.Text, wrap = true });
        if (notification.Facts.Count > 0)
            body.Add(new { type = "FactSet", facts = notification.Facts.Select(f => new { title = f.Label, value = f.Value }) });
        if (notification.Table is { Rows.Count: > 0 } table)
        {
            foreach (var row in table.Rows.Take(MaxCardRows))
            {
                var columns = new List<object>();
                var link = SafeLink(row.Link);
                var name = new Dictionary<string, object?>
                {
                    ["type"] = "Column", ["width"] = "auto",
                    ["items"] = new object[] { new Dictionary<string, object?> { ["type"] = "TextBlock", ["text"] = row.Name, ["weight"] = "Bolder", ["color"] = link is null ? null : "Accent", ["wrap"] = true } },
                    // Ein Klick auf die Spalte statt eines Markdown-Links: Rechnernamen mit _ oder * würden sonst zu Formatierung.
                    ["selectAction"] = link is null ? null : new Dictionary<string, object?> { ["type"] = "Action.OpenUrl", ["url"] = link },
                };
                columns.Add(name);
                if (row.Detail is not null)
                    columns.Add(new { type = "Column", width = "auto", items = new object[] { new { type = "TextBlock", text = row.Detail, isSubtle = true, wrap = true } } });
                if (row.Value is not null)
                    columns.Add(new { type = "Column", width = "stretch", items = new object[] { new Dictionary<string, object?>
                    {
                        ["type"] = "TextBlock", ["text"] = row.Value, ["wrap"] = true,
                        ["weight"] = row.Level is NotificationSeverity.Info ? null : "Bolder",
                        ["color"] = row.Level switch
                        {
                            NotificationSeverity.Error => "Attention",
                            NotificationSeverity.Warning => "Warning",
                            NotificationSeverity.Resolved => "Good",
                            _ => null,
                        },
                    } } });
                body.Add(new { type = "ColumnSet", spacing = "Small", columns });
            }
            var more = table.More + Math.Max(0, table.Rows.Count - MaxCardRows);
            if (more > 0)
                body.Add(new { type = "TextBlock", text = L["and {0} more", more].Value, isSubtle = true, spacing = "Small", wrap = true });
        }
        if (notification.Note is not null)
            body.Add(new { type = "TextBlock", text = notification.Note, isSubtle = true, size = "Small", wrap = true });

        return new
        {
            type = "message",
            attachments = new[]
            {
                new
                {
                    contentType = "application/vnd.microsoft.card.adaptive",
                    content = new Dictionary<string, object>
                    {
                        ["$schema"] = "http://adaptivecards.io/schemas/adaptive-card.json",
                        ["type"] = "AdaptiveCard",
                        ["version"] = "1.4",
                        ["body"] = body,
                        ["actions"] = Buttons(notification, L).Select(b => new Dictionary<string, object> { ["type"] = "Action.OpenUrl", ["title"] = b.Title, ["url"] = b.Url }).ToList(),
                    },
                },
            },
        };
    }

    private static object SlackMessage(Notification notification, IStringLocalizer L)
    {
        var title = OneLine(notification.Title);
        var blocks = new List<object> { new { type = "header", text = new { type = "plain_text", text = title.Length <= 150 ? title : title[..150] } } };
        blocks.Add(new { type = "context", elements = new object[] { new { type = "mrkdwn", text = SlackEscape(string.Join(" · ", new[] { notification.Rule, Badge(notification.Severity, L) }.Where(s => s is not null))) } } });
        if (!string.IsNullOrWhiteSpace(notification.Text))
            blocks.Add(new { type = "section", text = new { type = "mrkdwn", text = SlackEscape(notification.Text) } });
        if (notification.Facts.Count > 0)
            blocks.Add(new { type = "section", fields = notification.Facts.Take(10).Select(f => new { type = "mrkdwn", text = $"*{SlackEscape(OneLine(f.Label))}*\n{SlackEscape(f.Value)}" }) });
        if (notification.Table is { Rows.Count: > 0 } table)
        {
            var lines = table.Rows.Take(MaxCardRows).Select(r =>
                "• " + (SafeLink(r.Link) is { } link ? $"<{link}|{SlackEscape(OneLine(r.Name))}>" : SlackEscape(OneLine(r.Name)))
                     + (r.Detail is null ? "" : $" ({SlackEscape(OneLine(r.Detail))})") + (r.Value is null ? "" : $": *{SlackEscape(OneLine(r.Value))}*")).ToList();
            var more = table.More + Math.Max(0, table.Rows.Count - MaxCardRows);
            if (more > 0)
                lines.Add(SlackEscape(L["and {0} more", more]));
            blocks.Add(new { type = "section", text = new { type = "mrkdwn", text = string.Join("\n", lines) } });
        }
        if (notification.Note is not null)
            blocks.Add(new { type = "context", elements = new object[] { new { type = "mrkdwn", text = SlackEscape(notification.Note) } } });
        var links = Buttons(notification, L).Select(b => $"<{b.Url}|{SlackEscape(b.Title)}>").ToList();
        if (links.Count > 0)
            blocks.Add(new { type = "section", text = new { type = "mrkdwn", text = string.Join(" · ", links) } });
        return new { text = OneLine(notification.FullTitle), blocks };
    }

    private static string SlackEscape(string text) => text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
}
