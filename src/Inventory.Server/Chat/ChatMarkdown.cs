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
        // Links in spitzen Klammern (<javascript:…>) sind ein eigener Typ; unsichere bleiben als Text stehen.
        foreach (var autolink in document.Descendants<AutolinkInline>().Where(a => !a.IsEmail && !Safe(a.Url)).ToList())
            autolink.ReplaceBy(new LiteralInline(autolink.Url));
        return document.ToHtml(Pipeline);
    }

    /// <summary>
    /// Nur http(s), mailto und Adressen dieser Anwendung. Backslashes und Steuer- oder Leerzeichen fallen ganz weg: Browser
    /// machen aus <c>/\evil.example</c> oder <c>/&#9;/evil.example</c> sonst <c>//evil.example</c>, also eine fremde Seite.
    /// </summary>
    public static bool Safe(string? url) =>
        string.IsNullOrEmpty(url)
        || !url.Any(c => c == '\\' || char.IsControl(c) || char.IsWhiteSpace(c))
            && (url.StartsWith('/') && !url.StartsWith("//", StringComparison.Ordinal)
                || url.StartsWith('#')
                || Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" or "mailto"
                || !url.Contains(':') && !url.StartsWith("//", StringComparison.Ordinal) && Uri.TryCreate(url, UriKind.Relative, out _));
}
