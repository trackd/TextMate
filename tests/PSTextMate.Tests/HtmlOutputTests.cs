using System.Net;
using System.Text.RegularExpressions;
using Xunit;

namespace PSTextMate.Tests;

public sealed partial class HtmlOutputTests {
    [Theory]
    [InlineData("漢", 2)]
    [InlineData("🦊", 2)]
    [InlineData("👍🏽", 2)]
    [InlineData("é", 1)]
    [InlineData("⬜", 2)]
    [InlineData("👩‍💻", 2)]
    [InlineData("🇸🇪", 2)]
    [InlineData("1️⃣", 2)]
    public void Html_ConstrainsUnicodeClustersToTerminalCellWidths(string text, int cells) {
        string html = SyntaxHighlighter.Highlight(text, "plaintext").ToHtml();
        Assert.Contains($"display:inline-block;width:{cells}ch;", html);
        Assert.Contains("font-variant-emoji:unicode;", html);
        Assert.Equal(text, WebUtility.HtmlDecode(Tags().Replace(html, string.Empty)));
    }

    [GeneratedRegex("<[^>]*>")]
    private static partial Regex Tags();
    [Theory]
    [InlineData("")]
    [InlineData("\nleading newline")]
    [InlineData("<script>alert(\"&'🦊\")</script>\r\n\n")]
    public void Html_EscapesSourceAndPreservesVisibleText(string source) {
        HighlightedDocument document = SyntaxHighlighter.Highlight(source, "plaintext");
        HighlightedDocument output = Assert.IsType<HighlightedDocument>(document.ConvertTo(OutputFormat.Html));
        string html = output.ToString();
        Assert.DoesNotContain("<script>", html);
        Assert.Equal(OutputRenderer.GetDocument(output).Text, WebUtility.HtmlDecode(Tags().Replace(html, string.Empty)));
        Assert.Equal(source, OutputRenderer.GetDocument(output).Source);
    }

    [Fact]
    public void Html_PreservesStylesGutterAndTerminators() {
        HighlightedDocument document = SyntaxHighlighter.Highlight("Write-Output '<&>'\r\n\r\n", lineNumbers: true);
        string html = document.ToHtml();
        Assert.Contains("color:#", html);
        Assert.Contains("&lt;&amp;&gt;", html);
        using var plain = new StringWriter();
        ((HighlightedDocument)document.ConvertTo(OutputFormat.Native)).WriteTo(plain, false);
        Assert.Equal(plain.ToString(), WebUtility.HtmlDecode(Tags().Replace(html, string.Empty)));
    }

    [Fact]
    public void Html_FullDocumentAndStreamingProduceIdenticalOutput() {
        HighlightedDocument document = SyntaxHighlighter.Highlight("42", "plaintext");
        using var writer = new StringWriter();
        document.WriteHtml(writer, true);
        Assert.Equal(document.ToHtmlDocument(), writer.ToString());
        Assert.StartsWith("<!doctype html>", writer.ToString());
        Assert.EndsWith("</body></html>", writer.ToString());
    }

    [Fact]
    public void Text_ConversionRetainsPreparedObjectAndRejectsInvalidFormat() {
        HighlightedDocument document = Assert.IsType<HighlightedDocument>(SyntaxHighlighter.Highlight("42").ConvertTo(OutputFormat.Native));
        Assert.Same(document, document.ConvertTo(OutputFormat.Native));
        Assert.Throws<ArgumentOutOfRangeException>(() => document.ConvertTo((OutputFormat)999));
        Assert.Equal((string[])["Native", "Spectre", "Fullscreen", "Html", "PlainText"], Enum.GetNames<OutputFormat>());
        Assert.Equal(15, Enum.GetValues<ThemeName>().Length);
    }
}
