using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace Inventory.Server.Chat;

/// <summary>
/// Antworten des Modells als HTML. Das Modell schreibt, was ihm Werkzeuge und Benutzer vorgeben; darum kein HTML aus dem
/// Text und nur Links auf http(s), mailto oder Seiten dieser Anwendung.
/// </summary>
public static class ChatMarkdown
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UsePipeTables()
        .UseEmphasisExtras()
        .UseAutoLinks()
        .UseTaskLists()
        .DisableHtml()
        .Build();

    public static string ToHtml(string? markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown))
            return "";
        var document = Markdown.Parse(markdown, Pipeline);
        foreach (var link in document.Descendants<LinkInline>())
        {
            if (!Safe(link.Url))
                link.Url = "";
            // Bilder würden fremde Adressen beim Anzeigen laden.
            link.IsImage = false;
        }
        return document.ToHtml(Pipeline);
    }

    public static bool Safe(string? url) =>
        string.IsNullOrEmpty(url)
        || url.StartsWith('/') && !url.StartsWith("//", StringComparison.Ordinal)
        || url.StartsWith('#')
        || Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" or "mailto"
        || !url.Contains(':') && !url.StartsWith("//", StringComparison.Ordinal) && !url.StartsWith('\\') && Uri.TryCreate(url, UriKind.Relative, out _);
}
