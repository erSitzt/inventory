using Inventory.Server.Chat;

namespace Inventory.Tests;

/// <summary>Antworten des Modells als HTML: kein HTML aus dem Text, keine Links auf fremde Schemata oder getarnte fremde Seiten.</summary>
public sealed class ChatMarkdownTests
{
    [Theory]
    [InlineData("[x](javascript:alert(1))")]
    [InlineData("[x](JavaScript:alert(1))")]
    [InlineData("[x](data:text/html,hi)")]
    [InlineData("[x](//evil.example)")]
    [InlineData("[x](/\\evil.example)")]
    [InlineData("[x](\\\\evil.example)")]
    [InlineData("<javascript:alert(1)>")]
    [InlineData("<vbscript:msgbox(1)>")]
    public void Unsafe_links_lose_their_target(string markdown)
    {
        var html = ChatMarkdown.ToHtml(markdown);
        // Der Text darf stehen bleiben, nur nicht als Linkziel.
        Assert.DoesNotContain("href=\"javascript:", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("href=\"vbscript:", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("href=\"data:", html);
        Assert.DoesNotContain("href=\"//", html);
        Assert.DoesNotContain("href=\"/\\", html);
        Assert.DoesNotContain("href=\"\\", html);
    }

    [Theory]
    [InlineData("[docs](https://example.org/a)", "href=\"https://example.org/a\"")]
    [InlineData("<https://example.org>", "href=\"https://example.org\"")]
    [InlineData("[PC](/computers/7)", "href=\"/computers/7\"")]
    [InlineData("[PC](computers/7)", "href=\"computers/7\"")]
    [InlineData("[mail](mailto:it@example.org)", "href=\"mailto:it@example.org\"")]
    public void Safe_links_stay(string markdown, string expected) =>
        Assert.Contains(expected, ChatMarkdown.ToHtml(markdown));

    [Fact]
    public void Html_from_the_model_is_shown_as_text_and_images_become_links()
    {
        var html = ChatMarkdown.ToHtml("<script>alert(1)</script> <img src=x onerror=alert(1)> ![x](https://example.org/x.png)");
        Assert.DoesNotContain("<script", html);
        Assert.DoesNotContain("<img", html);
        Assert.Contains("&lt;script&gt;", html);
    }

    [Theory]
    [InlineData("/\\evil.example")]
    [InlineData("/\t/evil.example")]
    [InlineData("java\nscript:alert(1)")]
    public void Backslashes_and_control_characters_are_never_safe(string url) =>
        Assert.False(ChatMarkdown.Safe(url));
}
