using Inventory.Core.Model;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Data.Services;

/// <summary>Eine Unterhaltung in der Liste, ohne ihre Nachrichten.</summary>
public sealed record ChatConversationSummary(int Id, string Title, DateTime CreatedUtc, DateTime UpdatedUtc);

/// <summary>Eine gespeicherte Nachricht: Rolle und Inhalt als JSON, wie der Chat sie geschrieben hat.</summary>
public sealed record ChatStoredMessage(string Role, string Content);

/// <summary>
/// Die Unterhaltungen des KI-Chats. Jede Methode nimmt den Besitzer mit: Was einem anderen Benutzer gehört, gibt es für
/// den Aufrufer nicht (auch nicht für Administratoren).
/// </summary>
public sealed class ChatHistoryService(IDbContextFactory<InventoryDbContext> dbFactory, TimeProvider time)
{
    public const int MaxTitleLength = 80;

    public async Task<List<ChatConversationSummary>> ListAsync(string owner, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.ChatConversations.AsNoTracking()
            .Where(c => c.Owner == owner)
            .OrderByDescending(c => c.UpdatedUtc)
            .Select(c => new ChatConversationSummary(c.Id, c.Title, c.CreatedUtc, c.UpdatedUtc))
            .ToListAsync(ct);
    }

    /// <summary>Die Nachrichten einer Unterhaltung in ihrer Reihenfolge; null, wenn es sie für diesen Besitzer nicht gibt.</summary>
    public async Task<List<ChatStoredMessage>?> MessagesAsync(string owner, int id, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        if (!await db.ChatConversations.AnyAsync(c => c.Id == id && c.Owner == owner, ct))
            return null;
        return await db.ChatConversationMessages.AsNoTracking()
            .Where(m => m.ConversationId == id)
            .OrderBy(m => m.Seq)
            .Select(m => new ChatStoredMessage(m.Role, m.Content))
            .ToListAsync(ct);
    }

    /// <summary>Legt eine Unterhaltung an; der Titel ist die erste Frage, gekürzt.</summary>
    public async Task<int> CreateAsync(string owner, string firstQuestion, CancellationToken ct = default)
    {
        var now = time.GetUtcNow().UtcDateTime;
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var conversation = new ChatConversation { Owner = owner, Title = Title(firstQuestion), CreatedUtc = now, UpdatedUtc = now };
        db.ChatConversations.Add(conversation);
        await db.SaveChangesAsync(ct);
        return conversation.Id;
    }

    /// <summary>Hängt Nachrichten an; false, wenn es die Unterhaltung für diesen Besitzer nicht (mehr) gibt.</summary>
    public async Task<bool> AppendAsync(string owner, int id, IEnumerable<ChatStoredMessage> messages, CancellationToken ct = default)
    {
        // Die Nummern kommen aus dem höchsten gespeicherten Wert: zwei gleichzeitige Antworten (zwei Tabs) bekämen sonst
        // dieselbe und eine ginge am eindeutigen Index verloren. Ein Server, ein Dienst: die Sperre reicht.
        await _append.WaitAsync(ct);
        try
        {
            return await AppendLockedAsync(owner, id, messages, ct);
        }
        finally
        {
            _append.Release();
        }
    }

    private readonly SemaphoreSlim _append = new(1, 1);

    private async Task<bool> AppendLockedAsync(string owner, int id, IEnumerable<ChatStoredMessage> messages, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var conversation = await db.ChatConversations.FirstOrDefaultAsync(c => c.Id == id && c.Owner == owner, ct);
        if (conversation is null)
            return false;
        var now = time.GetUtcNow().UtcDateTime;
        var seq = await db.ChatConversationMessages.Where(m => m.ConversationId == id).Select(m => (int?)m.Seq).MaxAsync(ct) ?? -1;
        foreach (var message in messages)
            db.ChatConversationMessages.Add(new ChatConversationMessage { ConversationId = id, Seq = ++seq, Role = message.Role, Content = message.Content, CreatedUtc = now });
        conversation.UpdatedUtc = now;
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> DeleteAsync(string owner, int id, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.ChatConversations.Where(c => c.Id == id && c.Owner == owner).ExecuteDeleteAsync(ct) > 0;
    }

    public async Task<int> DeleteAllAsync(string owner, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.ChatConversations.Where(c => c.Owner == owner).ExecuteDeleteAsync(ct);
    }

    /// <summary>Löscht Unterhaltungen, die länger als <paramref name="days"/> Tage unverändert sind; 0 = nichts.</summary>
    public async Task<int> CleanupAsync(int days, CancellationToken ct = default)
    {
        if (days <= 0)
            return 0;
        var limit = time.GetUtcNow().UtcDateTime.AddDays(-days);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.ChatConversations.Where(c => c.UpdatedUtc < limit).ExecuteDeleteAsync(ct);
    }

    public static string Title(string question)
    {
        var line = string.Join(' ', question.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return line.Length <= MaxTitleLength ? line : line[..(MaxTitleLength - 1)].TrimEnd() + "…";
    }
}
