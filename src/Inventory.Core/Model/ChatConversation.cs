namespace Inventory.Core.Model;

/// <summary>Eine Unterhaltung im KI-Chat. Gehört genau einem Benutzer; nur er sieht sie.</summary>
public class ChatConversation
{
    public int Id { get; set; }
    /// <summary>Anmeldename des Besitzers, wie im Protokoll.</summary>
    public required string Owner { get; set; }
    /// <summary>Die erste Frage, gekürzt.</summary>
    public required string Title { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;
    public List<ChatConversationMessage> Messages { get; set; } = [];
}

/// <summary>Eine Nachricht der Unterhaltung, wie das Modell sie gesehen hat (auch Werkzeugaufrufe und -ergebnisse).</summary>
public class ChatConversationMessage
{
    public long Id { get; set; }
    public int ConversationId { get; set; }
    /// <summary>Reihenfolge innerhalb der Unterhaltung.</summary>
    public int Seq { get; set; }
    /// <summary>user, assistant, tool oder system.</summary>
    public required string Role { get; set; }
    /// <summary>Die Nachricht als JSON (Inhalte samt Werkzeugaufrufen).</summary>
    public required string Content { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
}
