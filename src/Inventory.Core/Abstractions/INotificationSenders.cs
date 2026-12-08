using System.Net;
using Inventory.Core.Model;

namespace Inventory.Core.Abstractions;

public sealed record MailServer(string Host, int Port, SmtpSecurity Security, NetworkCredential? Credential);

public sealed record MailAttachment(string FileName, string ContentType, byte[] Content);

/// <summary>Ein Bild, auf das der HTML-Teil mit <c>cid:</c> und <paramref name="ContentId"/> verweist.</summary>
public sealed record MailInlineImage(string ContentId, string ContentType, byte[] Content);

/// <param name="Body">Der Textteil; mit <paramref name="HtmlBody"/> die Fassung für Programme ohne HTML.</param>
public sealed record MailMessage(string Sender, IReadOnlyList<string> Recipients, string Subject, string Body, MailAttachment? Attachment = null,
    string? HtmlBody = null, IReadOnlyList<MailInlineImage>? InlineImages = null);

/// <summary>Verschickt eine E-Mail; Zustellfehler kommen als <see cref="RemoteException"/>.</summary>
public interface IMailSender
{
    Task SendAsync(MailServer server, MailMessage message, CancellationToken ct = default);
}

/// <summary>Schickt JSON an einen Webhook; Zustellfehler kommen als <see cref="RemoteException"/>.</summary>
public interface IWebhookSender
{
    Task PostAsync(string url, string json, CancellationToken ct = default);
}
