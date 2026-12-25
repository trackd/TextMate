using System.Net;
using System.Text.RegularExpressions;
using Xunit;

namespace PSTextMate.Tests;

public sealed partial class HtmlOutputTests {
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Html_ThemeBackgroundIsOptionalAndExplicitBackgroundSurvives(bool background) {
        HighlightedDocument document = VT.Parse("plain\u001b[48;2;1;2;3mexplicit\u001b[0m");
        string html = Assert.IsType<string>(OutputRenderer.Render(document, OutputFormat.Html, new RendererOptions { Background = background }));
        Assert.Equal(background, html.Contains("background-color:#1e1e1e", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("background-color:#010203", html, StringComparison.OrdinalIgnoreCase);
    }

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

    [GeneratedRegex("<head>.*?</head>|<[^>]*>")]
    private static partial Regex Tags();
    [Theory]
    [InlineData("")]
    [InlineData("\nleading newline")]
    [InlineData("<script>alert(\"&'🦊\")</script>\r\n\n")]
    public void Html_EscapesSourceAndPreservesVisibleText(string source) {
        HighlightedDocument document = SyntaxHighlighter.Highlight(source, "plaintext");
        string html = Assert.IsType<string>(document.ConvertTo(OutputFormat.Html));
        Assert.DoesNotContain("<script>", html);
        Assert.Equal(document.ToDocument().Text, WebUtility.HtmlDecode(Tags().Replace(html, string.Empty)));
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
        document.WriteHtml(writer);
        Assert.Equal(document.ToHtml(), writer.ToString());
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
