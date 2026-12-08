using System.Net;
using System.Text.Json;
using Inventory.Core.Abstractions;
using Inventory.Core.Model;
using Inventory.Data.Services;

namespace Inventory.Tests;

public class NotificationTests
{
    private sealed class Rig : IDisposable
    {
        public TestDb Db { get; } = new();
        public RecordingMail Mail { get; } = new();
        public RecordingWebhook Webhook { get; } = new();
        public CredentialService Credentials { get; }
        public NotificationService Service { get; }

        public Rig()
        {
            Credentials = new CredentialService(Db, new ReversingProtector());
            Service = new NotificationService(Db, new ReversingProtector(), Credentials, Mail, Webhook, TimeProvider.System);
        }

        public Task<NotificationChannel> MailChannelAsync(string name = "IT", int? credentialId = null, bool enabled = true) =>
            Service.SaveAsync(new NotificationChannel
            {
                Name = name, Kind = NotificationKind.Email, Enabled = enabled, SmtpHost = "mail.example.local", SmtpPort = 587,
                CredentialId = credentialId, Sender = "inventory@example.local", Recipients = "anna@example.local; bernd@example.local\nanna@example.local",
            }, null);

        public void Dispose() => Db.Dispose();
    }

    [Fact]
    public async Task Mail_goes_to_all_recipients_with_the_stored_sign_in()
    {
        using var rig = new Rig();
        var login = await rig.Credentials.SaveAsync(null, "Mail", "mailer", "geheim", null);
        var channel = await rig.MailChannelAsync(credentialId: login.Id);
        Assert.Equal("anna@example.local, bernd@example.local", channel.Recipients);

        var results = await rig.Service.SendAsync(new Notification("Deployment failed\r\nBcc: x@example.org", "3 of 10 computers failed.", NotificationSeverity.Error, "https://inventory.example.local/deployments/7"));

        Assert.Equal([new NotificationResult("IT", null)], results);
        var (server, message) = rig.Mail.Sent.Single();
        Assert.Equal(("mail.example.local", 587, SmtpSecurity.StartTls, "mailer", "geheim"), (server.Host, server.Port, server.Security, server.Credential!.UserName, server.Credential.Password));
        Assert.Equal(["anna@example.local", "bernd@example.local"], message.Recipients);
        // Ein Zeilenumbruch im Titel darf keine weitere Kopfzeile ergeben.
        Assert.Equal("[Inventory] ✖ Deployment failed Bcc: x@example.org", message.Subject);
        Assert.EndsWith("https://inventory.example.local/deployments/7", message.Body);
        Assert.NotNull((await rig.Service.ListAsync()).Single().LastSentUtc);
    }

    [Fact]
    public async Task Without_sign_in_no_credentials_are_used_even_if_a_default_exists()
    {
        using var rig = new Rig();
        await rig.Credentials.SaveAsync(null, "Standard", @"CORP\deploy", "pw", null);
        await rig.MailChannelAsync();

        await rig.Service.SendAsync(new Notification("Titel", "Text"));

        Assert.Null(rig.Mail.Sent.Single().Server.Credential);
    }

    [Fact]
    public async Task Failures_are_recorded_per_channel_and_do_not_stop_the_others()
    {
        using var rig = new Rig();
        await rig.MailChannelAsync("A Mail");
        await rig.Service.SaveAsync(new NotificationChannel { Name = "B Chat", Kind = NotificationKind.Webhook, WebhookFormat = WebhookFormat.Slack }, "https://hooks.example.test/T000/secret");
        await rig.MailChannelAsync("C Aus", enabled: false);
        rig.Mail.Fail = "Relay access denied";

        var results = await rig.Service.SendAsync(new Notification("Titel", "Text"));

        Assert.Equal([new NotificationResult("A Mail", "Relay access denied"), new NotificationResult("B Chat", null)], results);
        var stored = await rig.Service.ListAsync();
        Assert.Equal(("Relay access denied", (DateTime?)null), (stored[0].LastError, stored[0].LastSentUtc));
        Assert.Null(stored[1].LastError);
        Assert.Equal("https://hooks.example.test/T000/secret", rig.Webhook.Sent.Single().Url);
        // In der Datenbank liegt die Adresse nicht im Klartext.
        Assert.DoesNotContain("hooks.example.test", stored[1].ProtectedUrl);

        // Der Test eines Kanals erreicht auch einen abgeschalteten, ein erneuter Erfolg löscht den Fehler.
        rig.Mail.Fail = null;
        Assert.Null((await rig.Service.TestAsync(stored[2].Id)).Error);
        Assert.Null((await rig.Service.TestAsync(stored[0].Id)).Error);
        Assert.Null((await rig.Service.ListAsync())[0].LastError);
    }

    [Fact]
    public async Task Invalid_channels_are_rejected_and_an_empty_address_keeps_the_stored_one()
    {
        using var rig = new Rig();
        NotificationChannel Mail(string? host = "mail", string? sender = "a@b.example", string? recipients = "c@d.example") =>
            new() { Name = "X", Kind = NotificationKind.Email, SmtpHost = host, Sender = sender, Recipients = recipients };

        await Assert.ThrowsAsync<ArgumentException>(() => rig.Service.SaveAsync(Mail(host: " "), null));
        await Assert.ThrowsAsync<ArgumentException>(() => rig.Service.SaveAsync(Mail(sender: "kein-absender"), null));
        await Assert.ThrowsAsync<ArgumentException>(() => rig.Service.SaveAsync(Mail(recipients: ""), null));
        Assert.Contains("x@", (await Assert.ThrowsAsync<ArgumentException>(() => rig.Service.SaveAsync(Mail(recipients: "c@d.example, x@"), null))).Message);
        var hook = new NotificationChannel { Name = "Hook", Kind = NotificationKind.Webhook };
        await Assert.ThrowsAsync<ArgumentException>(() => rig.Service.SaveAsync(hook, null));
        await Assert.ThrowsAsync<ArgumentException>(() => rig.Service.SaveAsync(hook, "file:///etc/passwd"));
        Assert.Empty(await rig.Service.ListAsync());

        var saved = await rig.Service.SaveAsync(hook, "https://hooks.example.test/a");
        await rig.Service.SaveAsync(new NotificationChannel { Id = saved.Id, Name = "Hook neu", Kind = NotificationKind.Webhook, WebhookFormat = WebhookFormat.Teams }, "");
        await rig.Service.SendAsync(new Notification("Titel", "Text"));

        Assert.Equal("https://hooks.example.test/a", rig.Webhook.Sent.Single().Url);
        Assert.Equal(("Hook neu", WebhookFormat.Teams), ((await rig.Service.ListAsync()).Single().Name, (await rig.Service.ListAsync()).Single().WebhookFormat));
    }

    [Fact]
    public void Webhook_payloads_match_the_service()
    {
        var notification = new Notification("Scan <failed>", "5 & more\nsecond line", NotificationSeverity.Warning, "https://inventory.example.local/x");
        var time = new DateTime(2026, 10, 12, 8, 0, 0, DateTimeKind.Utc);

        var generic = JsonDocument.Parse(NotificationService.Payload(WebhookFormat.Generic, notification, time)).RootElement;
        Assert.Equal(("Inventory", "Scan <failed>", "warning", "https://inventory.example.local/x", "2026-10-12T08:00:00.0000000Z"),
            (generic.GetProperty("source").GetString(), generic.GetProperty("title").GetString(), generic.GetProperty("severity").GetString(),
                generic.GetProperty("link").GetString(), generic.GetProperty("timeUtc").GetString()));
        Assert.Equal((JsonValueKind.Null, 0, 0), (generic.GetProperty("rule").ValueKind, generic.GetProperty("items").GetArrayLength(), generic.GetProperty("more").GetInt32()));

        var card = JsonDocument.Parse(NotificationService.Payload(WebhookFormat.Teams, notification, time)).RootElement.GetProperty("attachments")[0];
        Assert.Equal("application/vnd.microsoft.card.adaptive", card.GetProperty("contentType").GetString());
        var content = card.GetProperty("content");
        var head = content.GetProperty("body")[0];
        Assert.Equal(("AdaptiveCard", "1.4", "Container", "warning"), (content.GetProperty("type").GetString(), content.GetProperty("version").GetString(),
            head.GetProperty("type").GetString(), head.GetProperty("style").GetString()));
        Assert.Equal(("⚠️ Scan <failed>", "Warning"), (head.GetProperty("items")[0].GetProperty("text").GetString(), head.GetProperty("items")[1].GetProperty("text").GetString()));
        Assert.Equal("5 & more\nsecond line", content.GetProperty("body")[1].GetProperty("text").GetString());
        Assert.Equal(("Open in Inventory", "https://inventory.example.local/x"), (content.GetProperty("actions")[0].GetProperty("title").GetString(), content.GetProperty("actions")[0].GetProperty("url").GetString()));
        Assert.Equal(0, JsonDocument.Parse(NotificationService.Payload(WebhookFormat.Teams, notification with { Link = null }, time)).RootElement
            .GetProperty("attachments")[0].GetProperty("content").GetProperty("actions").GetArrayLength());

        var slack = JsonDocument.Parse(NotificationService.Payload(WebhookFormat.Slack, notification, time)).RootElement;
        Assert.Equal("Scan <failed>", slack.GetProperty("text").GetString());
        var blocks = slack.GetProperty("blocks");
        Assert.Equal("5 &amp; more\nsecond line", blocks[2].GetProperty("text").GetProperty("text").GetString());
        Assert.Equal("<https://inventory.example.local/x|Open in Inventory>", blocks[blocks.GetArrayLength() - 1].GetProperty("text").GetProperty("text").GetString());
    }

    [Fact]
    public void Cards_list_the_rows_name_the_rule_and_count_what_did_not_fit()
    {
        var rows = Enumerable.Range(1, 12).Select(i => new NotificationRow($"pc_{i:00}", $"https://inv.example.local/computers/{i}", "D:", $"{i} GB", NotificationSeverity.Error, 95)).ToList();
        var notification = new Notification("Disk almost full", "", NotificationSeverity.Error, "https://inv.example.local/computers")
        {
            Rule = "Disks", RuleLink = "https://inv.example.local/notifications", Facts = [new NotificationFact("Condition", "below 10 %")],
            Table = new NotificationTable("Computer", "Drive", "Free", rows, More: 3), Note = "As of the last scan",
        };
        var time = new DateTime(2026, 12, 8, 7, 42, 0, DateTimeKind.Utc);

        var content = JsonDocument.Parse(NotificationService.Payload(WebhookFormat.Teams, notification, time)).RootElement.GetProperty("attachments")[0].GetProperty("content");
        var body = content.GetProperty("body").EnumerateArray().ToList();
        Assert.Equal(("attention", "Disks · Error"), (body[0].GetProperty("style").GetString(), body[0].GetProperty("items")[1].GetProperty("text").GetString()));
        Assert.Equal("FactSet", body[1].GetProperty("type").GetString());
        // Höchstens zehn Zeilen; was nicht passt, wird gezählt (zwei abgeschnittene und drei, die schon nicht in der Nachricht standen).
        Assert.Equal(NotificationFormat.MaxCardRows, body.Count(b => b.GetProperty("type").GetString() == "ColumnSet"));
        var first = body[2].GetProperty("columns")[0];
        Assert.Equal(("pc_01", "https://inv.example.local/computers/1"), (first.GetProperty("items")[0].GetProperty("text").GetString(), first.GetProperty("selectAction").GetProperty("url").GetString()));
        Assert.Equal("Attention", body[2].GetProperty("columns")[2].GetProperty("items")[0].GetProperty("color").GetString());
        Assert.Equal(["and 5 more", "As of the last scan"], body.TakeLast(2).Select(b => b.GetProperty("text").GetString()).ToArray());
        Assert.Equal(["Open in Inventory", "View rule"], content.GetProperty("actions").EnumerateArray().Select(a => a.GetProperty("title").GetString()).ToArray());

        var generic = JsonDocument.Parse(NotificationService.Payload(WebhookFormat.Generic, notification, time)).RootElement;
        Assert.Equal(("Disks: Disk almost full", "Disks", 12, 3, "error"), (generic.GetProperty("title").GetString(), generic.GetProperty("rule").GetString(),
            generic.GetProperty("items").GetArrayLength(), generic.GetProperty("more").GetInt32(), generic.GetProperty("items")[0].GetProperty("level").GetString()));

        Assert.Equal("[Inventory] ✖ Disks: Disk almost full", NotificationService.Subject(notification));
        Assert.Equal("[Inventory] ✔ Disks: Disk almost full", NotificationService.Subject(notification with { Severity = NotificationSeverity.Resolved }));
        var text = NotificationService.Body(notification);
        Assert.Contains("Condition: below 10 %\r\n\r\n- pc_01 (D:): 1 GB\r\n", text);
        Assert.Contains("- pc_12 (D:): 12 GB\r\nand 3 more\r\n\r\nAs of the last scan", text);
        Assert.EndsWith("https://inv.example.local/computers", text);
    }

    [Fact]
    public void Html_mail_escapes_inventory_data_and_shows_severity_and_logo()
    {
        var notification = new Notification("Disk <b>full</b>", "Line 1\nLine <2>", NotificationSeverity.Warning, "https://inv.example.local/x")
        {
            Rule = "R&D",
            Table = new NotificationTable("Computer", null, "Free", [new NotificationRow("<script>alert(1)</script>", "javascript:alert(1)", Value: "5 GB", Level: NotificationSeverity.Warning, UsedPercent: 97)]),
        };
        var mail = NotificationFormat.MailHtml(notification, "08.12.2026 07:42", null, Inventory.Core.PassthroughLocalizer.Instance);
        Assert.DoesNotContain("<script>", mail.Html);
        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", mail.Html);
        Assert.DoesNotContain("javascript:", mail.Html);
        Assert.Contains("Disk &lt;b&gt;full&lt;/b&gt;", mail.Html);
        Assert.Contains("Line 1<br>Line &lt;2&gt;", mail.Html);
        Assert.Contains("Rule &quot;R&amp;D&quot; · 08.12.2026 07:42", mail.Html);
        Assert.Contains(NotificationFormat.Color(NotificationSeverity.Warning), mail.Html);
        Assert.Contains("href=\"https://inv.example.local/x\"", mail.Html);
        Assert.Contains($"src=\"cid:{NotificationFormat.LogoContentId}\"", mail.Html);
        var logo = mail.Images.Single();
        Assert.Equal((NotificationFormat.LogoContentId, "image/png"), (logo.ContentId, logo.ContentType));
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, logo.Content[..4]);

        // Ein Firmenlogo ersetzt das von Inventory.
        var branded = NotificationFormat.MailHtml(notification, "", new MailBranding("Firma", [0xFF, 0xD8, 0xFF], "image/jpeg"), Inventory.Core.PassthroughLocalizer.Instance);
        Assert.Equal("image/jpeg", branded.Images.Single().ContentType);
        Assert.Contains("alt=\"Firma\"", branded.Html);
        Assert.Contains("Sent by Inventory for Firma", branded.Html);
    }

    [Fact]
    public async Task Mail_channels_send_html_unless_set_to_text_only()
    {
        using var rig = new Rig();
        await rig.MailChannelAsync("A designed");
        var ticket = await rig.Service.SaveAsync(new NotificationChannel
        {
            Name = "B tickets", Kind = NotificationKind.Email, SmtpHost = "mail.example.local", Sender = "inventory@example.local", Recipients = "tickets@example.local", MailFormat = MailFormat.Text,
        }, null);
        Assert.Equal(MailFormat.Text, (await rig.Service.ListAsync()).Single(c => c.Id == ticket.Id).MailFormat);

        await rig.Service.SendAsync(new Notification("Title", "Text", NotificationSeverity.Info, "https://inv.example.local/x"));

        var (designed, plain) = (rig.Mail.Sent[0].Message, rig.Mail.Sent[1].Message);
        Assert.Contains("<h1", designed.HtmlBody);
        Assert.Single(designed.InlineImages!);
        Assert.Equal("Text\r\n\r\nhttps://inv.example.local/x", designed.Body);
        Assert.Null(plain.HtmlBody);
        Assert.Null(plain.InlineImages);
        Assert.Equal(designed.Body, plain.Body);
    }

    [Fact]
    public async Task Mail_sender_speaks_smtp_and_reports_refusals()
    {
        using var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var transcript = new List<string>();
        async Task ServeAsync(bool acceptRecipient)
        {
            using var client = await listener.AcceptTcpClientAsync();
            using var stream = client.GetStream();
            using var reader = new StreamReader(stream);
            await using var writer = new StreamWriter(stream) { NewLine = "\r\n", AutoFlush = true };
            await writer.WriteLineAsync("220 test ESMTP");
            var data = false;
            while (await reader.ReadLineAsync() is { } line)
            {
                transcript.Add(line);
                if (data)
                {
                    if (line != ".")
                        continue;
                    data = false;
                    await writer.WriteLineAsync("250 queued");
                }
                else if (line.StartsWith("EHLO", StringComparison.OrdinalIgnoreCase))
                    await writer.WriteLineAsync("250 test");
                else if (line.StartsWith("RCPT", StringComparison.OrdinalIgnoreCase) && !acceptRecipient)
                    await writer.WriteLineAsync("550 Relay access denied");
                else if (line.StartsWith("DATA", StringComparison.OrdinalIgnoreCase))
                {
                    data = true;
                    await writer.WriteLineAsync("354 go ahead");
                }
                else if (line.StartsWith("QUIT", StringComparison.OrdinalIgnoreCase))
                {
                    await writer.WriteLineAsync("221 bye");
                    return;
                }
                else
                    await writer.WriteLineAsync("250 ok");
            }
        }
        var sender = new Inventory.Remoting.MailKitSender();
        var server = new MailServer("127.0.0.1", port, SmtpSecurity.None, null);
        var message = new MailMessage("inventory@example.local", ["anna@example.local"], "[Inventory] Test", "Zeile 1\r\nZeile 2");

        var serving = ServeAsync(acceptRecipient: true);
        await sender.SendAsync(server, message);
        await serving;
        Assert.Contains(transcript, l => l.StartsWith("MAIL FROM:<inventory@example.local>", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(transcript, l => l.StartsWith("RCPT TO:<anna@example.local>", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("Subject: [Inventory] Test", transcript);

        // Ein Anhang reist als eigener Teil der Nachricht mit.
        transcript.Clear();
        serving = ServeAsync(acceptRecipient: true);
        await sender.SendAsync(server, message with { Attachment = new MailAttachment("Bericht 2026-10-12.xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", [1, 2, 3]) });
        await serving;
        Assert.Contains(transcript, l => l.StartsWith("Content-Type: multipart/mixed", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(transcript, l => l.Contains("Bericht 2026-10-12.xlsx"));

        // HTML und Text als Alternativen, das Logo hängt am HTML-Teil.
        transcript.Clear();
        serving = ServeAsync(acceptRecipient: true);
        await sender.SendAsync(server, message with { HtmlBody = "<p><img src=\"cid:logo\"></p>", InlineImages = [new MailInlineImage("logo", "image/png", [0x89, 0x50, 0x4E, 0x47])] });
        await serving;
        Assert.Contains(transcript, l => l.StartsWith("Content-Type: multipart/alternative", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(transcript, l => l.StartsWith("Content-Type: multipart/related", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(transcript, l => l.StartsWith("Content-Id: <logo>", StringComparison.OrdinalIgnoreCase));

        serving = ServeAsync(acceptRecipient: false);
        var refused = await Assert.ThrowsAsync<RemoteException>(() => sender.SendAsync(server, message));
        Assert.Contains("Relay access denied", refused.Message);

        // STARTTLS verlangt, der Server bietet es nicht an: ein Fehler des Kanals, keine Ausnahme, die den Alarmlauf abbricht.
        serving = ServeAsync(acceptRecipient: true);
        var noTls = await Assert.ThrowsAsync<RemoteException>(() => sender.SendAsync(server with { Security = SmtpSecurity.StartTls }, message));
        Assert.Contains("STARTTLS", noTls.Message);
        await serving;

        listener.Stop();
        await Assert.ThrowsAsync<RemoteException>(() => sender.SendAsync(server, message));
    }

    [Fact]
    public async Task Webhook_errors_never_contain_the_address()
    {
        var handler = new StubHandler(HttpStatusCode.Forbidden, "invalid token");
        var sender = new Inventory.Remoting.HttpWebhookSender(new HttpClient(handler));

        var error = await Assert.ThrowsAsync<RemoteException>(() => sender.PostAsync("https://hooks.example.test/T000/secret", "{}"));

        Assert.Equal("HTTP 403: invalid token", error.Message);
        Assert.Equal(("https://hooks.example.test/T000/secret", "{}", "application/json"), (handler.Url, handler.Body, handler.ContentType));
        // Dienst oder Proxy wiederholen die Adresse in ihrer Antwort: nichts davon darf am Kanal landen.
        foreach (var echo in new[] { "No route for POST https://hooks.example.test/T000/secret", "unknown path /T000/secret", "token secret rejected" })
        {
            var echoed = await Assert.ThrowsAsync<RemoteException>(() =>
                new Inventory.Remoting.HttpWebhookSender(new HttpClient(new StubHandler(HttpStatusCode.NotFound, echo))).PostAsync("https://hooks.example.test/T000/secret", "{}"));
            Assert.StartsWith("HTTP 404", echoed.Message);
            Assert.DoesNotContain("secret", echoed.Message);
        }
        var unreachable = new Inventory.Remoting.HttpWebhookSender(new HttpClient(new StubHandler(null, "")));
        Assert.DoesNotContain("secret", (await Assert.ThrowsAsync<RemoteException>(() => unreachable.PostAsync("https://hooks.example.test/T000/secret", "{}"))).Message);
    }

    private sealed class StubHandler(HttpStatusCode? status, string body) : HttpMessageHandler
    {
        public string? Url, Body, ContentType;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            (Url, Body, ContentType) = (request.RequestUri!.ToString(), await request.Content!.ReadAsStringAsync(ct), request.Content.Headers.ContentType?.MediaType);
            if (status is null)
                throw new HttpRequestException("Name or service not known");
            return new HttpResponseMessage(status.Value) { Content = new StringContent(body) };
        }
    }

    private sealed class RecordingMail : IMailSender
    {
        public List<(MailServer Server, MailMessage Message)> Sent { get; } = [];
        public string? Fail { get; set; }

        public Task SendAsync(MailServer server, MailMessage message, CancellationToken ct = default)
        {
            if (Fail is not null)
                throw new RemoteException(Fail);
            Sent.Add((server, message));
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingWebhook : IWebhookSender
    {
        public List<(string Url, string Json)> Sent { get; } = [];

        public Task PostAsync(string url, string json, CancellationToken ct = default)
        {
            Sent.Add((url, json));
            return Task.CompletedTask;
        }
    }
}
