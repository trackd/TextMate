using Xunit;

namespace PSTextMate.Tests;

public sealed class TerminalImageOutputTests {
    private const string Payload = "\u001bP0;1q\"1;1;6;8#1;2;100;0;0!6~\u001b\\";

    private static HighlightedDocument ImageDocument(bool trailingNewline = true) {
        using var builder = new PresentedTextBuilder();
        builder.Append("before\n", TextStyle.Plain);
        builder.AddImage(builder.Length, new TerminalImage(3, 2, Payload.AsMemory()));
        builder.Append("▀▀▀\n▀▀▀" + (trailingNewline ? "\nafter" : ""), TextStyle.Plain);
        return builder.Build(SyntaxHighlighter.PlainText("image source"));
    }

    [Fact]
    public void ConsoleFormatter_WritesGraphicsToRawSinkInsteadOfWrappedFormatText() {
        string packet = "\u001b_Ga=T,f=100,c=2,r=2;" + new string('A', 8192) + "\u001b\\";
        HighlightedDocument document = VT.Parse(packet);
        using var output = new TextBufferWriter();
        string formatted = TextRenderer.Format(document, output, graphics: true);
        Assert.Equal(string.Empty, formatted);
        Assert.Contains(document.Images.Span[0].Image.Payload.ToString(), output.ToString());
        Assert.DoesNotContain("\r\n", output.ToString());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PlainText_OmitsImageFootprintsWithoutRemovingSurroundingText(bool newline) {
        Assert.Equal(newline ? "before\nafter" : "before\n", ImageDocument(newline).ToPlainText());
    }

    [Fact]
    public void PlainText_PreservesInlineTextAcrossMultirowImagePadding() {
        var document = VT.Parse("left\u001b_Ga=T,f=100,c=2,r=3;AAAA\u001b\\right\nnext");
        Assert.Equal("leftright\nnext", document.ToPlainText());
    }

    [Theory]
    [InlineData("\n", 1)]
    [InlineData("\n", 3)]
    [InlineData("\r\n", 2)]
    [InlineData("\r\n", 3)]
    public void PlainText_PreservesAuthoredSeparatorAfterInlineImage(string newline, int height) {
        var document = VT.Parse($"left\u001b_Ga=T,f=100,c=2,r={height};AAAA\u001b\\" + newline + "next");
        // Captured terminal documents normalize both LF and CR LF to LF.
        Assert.Equal("left\nnext", document.ToPlainText());
    }

    [Fact]
    public void PlainText_PreservesRealBlankLinesOutsideImageFootprints() {
        var document = VT.Parse("before\n\n\u001b_Ga=T,f=100,c=2,r=3;AAAA\u001b\\\n\nafter");
        Assert.Equal("before\n\n\nafter", document.ToPlainText());
    }

    [Fact]
    public void PlainTextMarkdown_KeepsCaptionsWithoutLoadingImageSources() {
        HighlightedDocument source = SyntaxHighlighter.Highlight("before\n\n![caption](missing-image.png)\n\nafter", "markdown");
        string plain = Assert.IsType<string>(source.ConvertTo(OutputFormat.PlainText));
        Assert.Equal("before\n\n🖼️ Image: caption\n\nafter", plain);
        Assert.False(PSTextMate.Images.ImagePresentation.HasFailures(source));
        // A subsequent image-enabled layout still attempts the source and does not reuse the plain layout.
        _ = source.ConvertTo(OutputFormat.Native);
        Assert.True(PSTextMate.Images.ImagePresentation.HasFailures(source));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void PlainTextWidthExports_SuppressImagesBeforeDocumentAndCompositionLayout(int mode) {
        var source = SyntaxHighlighter.Highlight("![caption](missing-image.png)", "markdown");
        var content = source.AsContent();
        string plain = mode switch {
            0 => (string)source.ConvertTo(OutputFormat.PlainText, 40),
            1 => source.ToPlainText(40),
            2 => content.ToPlainText(40),
            3 => (string)content.ConvertTo(OutputFormat.PlainText, 40),
            _ => content.Panel().Pad(1).LineNumbers().ToPlainText(40)
        };
        Assert.Contains("caption", plain);
        Assert.False(PSTextMate.Images.ImagePresentation.HasFailures(source));
        _ = content.ToDocument(40);
        Assert.True(PSTextMate.Images.ImagePresentation.HasFailures(source));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void PlainText_PreservesAuthoredWhitespaceOutsideImage(int height) {
        var document = VT.Parse($"  \u001b_Ga=T,f=100,c=2,r={height};AAAA\u001b\\\nnext");
        Assert.Equal("  \nnext", document.ToPlainText());
    }

    [Fact]
    public void PlainText_PreservesIndependentRowsBesideComposedImage() {
        var image = TextContent.FromAnsi("\u001b_Ga=T,f=100,c=2,r=2;AAAA\u001b\\");
        var columns = TextContent.Columns(0, new(TextContent.Text("alpha\nbeta"), 5), new(image, 2));
        Assert.Equal("alpha\nbeta ", columns.ToPlainText(7));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GraphicsOutput_WritesOriginalPixelsReservesRowsAndRestoresCursorAndModes(bool newline) {
        HighlightedDocument document = ImageDocument(newline);
        using var writer = new TextBufferWriter();
        TextRenderer.Write(document, writer, graphics: true);
        string output = writer.ToString();
        Assert.Contains(Payload, output);
        Assert.DoesNotContain('▀', output);
        Assert.Contains("before", output);
        Assert.Equal(2, output.Split(Payload, StringSplitOptions.None).Length);
        Assert.True(output.IndexOf('\n', output.IndexOf("before", StringComparison.Ordinal)) < output.IndexOf(Payload, StringComparison.Ordinal));
        Assert.Contains(VT.SaveSixelModes, output);
        Assert.Contains(VT.RestoreSixelModes + VT.RestoreCursor, output);
        Assert.Contains(newline ? "\u001b[2A" : "\u001b[1A", output);
        Assert.Equal("image source", document.Source);
    }

    [Fact]
    public void PortableAnsiOutput_RetainsCellFallbackWithoutTerminalGraphics() {
        using var writer = new TextBufferWriter();
        TextRenderer.Write(ImageDocument(), writer, ansi: true, graphics: false);
        Assert.DoesNotContain(Payload, writer.ToString());
        Assert.Contains('▀', writer.ToString());
    }

    [Fact]
    public void PartialImageRange_UsesCellsWithoutEmittingAnIncompleteImage() {
        using var writer = new TextBufferWriter();
        TextRenderer.Write(ImageDocument(), writer, startLine: 2, count: 1, graphics: true);
        Assert.DoesNotContain(Payload, writer.ToString());
        Assert.Contains('▀', writer.ToString());
    }
}
