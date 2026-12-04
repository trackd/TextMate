using System.Text;
using Xunit;

namespace PSTextMate.Tests;

public sealed class OutputContractTests {
    [Theory]
    [InlineData(0)]
    [InlineData(255)]
    [InlineData(256)]
    [InlineData(257)]
    public void PanelTitles_NormalizeControlsWithStackOrPooledStorage(int length) {
        string title = new string('a', length) + "\u001b\n\t🦊";
        string expected = new string('a', length) + "␛␊␉🦊";
        using var normalized = new TerminalTitle(title, stackalloc char[256]);
        Assert.Equal(expected, normalized.Text.ToString());
        using var writer = new StringWriter();
        PanelFrame.WriteBorder(writer, length + 12, title);
        Assert.Contains(expected, writer.ToString());
        Assert.DoesNotContain('\u001b', writer.ToString());
    }

    [Fact]
    public void PlainText_RetainsSourceWithoutEmittingStylesOrLinks() {
        HighlightedDocument source = VT.Parse("\u001b[31mred\u001b[0m \u001b]8;;https://example.com\u001b\\link\u001b]8;;\u001b\\");
        var plain = Assert.IsType<HighlightedDocument>(source.ConvertTo(OutputFormat.PlainText));
        Assert.Equal("red link", plain.ToString());
        Assert.Equal(source.Source, plain.Source);
        Assert.Equal(plain.ToString(), OutputRenderer.Format(plain, 80));
        Assert.DoesNotContain('\u001b', plain.ToString());
    }

    [Fact]
    public void Document_ToStringExportsAnsiAndFalseReturnsOriginalSource() {
        HighlightedDocument document = SyntaxHighlighter.Highlight("Write-Output 42");
        Assert.Equal(document.ToAnsi(), document.ToString());
        Assert.Contains('\u001b', document.ToString());
        Assert.Equal(document.Source, document.ToString(false));
    }

    [Fact]
    public void Html_RetainsDocumentAndUsesExplicitExportWidth() {
        HighlightedDocument document = SyntaxHighlighter.Highlight("abcdefghijklmnopqrstuvwxyz", "plaintext");
        var output = Assert.IsType<HighlightedDocument>(document.ConvertTo(OutputFormat.Html, 7));
        Assert.Equal(document.Source, output.Source);
        Assert.Equal(document.ToHtml(7), output.ToString());
        Assert.Equal(output.ToString(), OutputRenderer.Format(output));
        Assert.Equal(output.ToString(), OutputRenderer.Format(output, 1));
        Assert.Contains("abcdefg\n", output.Text);
        Assert.StartsWith("<!doctype html>", document.ToHtmlDocument(7));
        Assert.Throws<ArgumentOutOfRangeException>(() => document.ToHtml(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => document.ConvertTo(OutputFormat.Native, 0));
    }

    [Theory]
    [InlineData("")]
    [InlineData("🦊é\u001b_Ga=T,m=1;AAAA\u001b\\\u001b_Gm=0;BBBB\u001b\\")]
    public void PagerTransport_EncodesTheCompleteFrameInOneStreamWrite(string frame) {
        using var output = new CountingStream();
        PagerTerminal.WriteFrame(output, Encoding.UTF8, frame);
        Assert.Equal(Encoding.UTF8.GetBytes(frame), output.ToArray());
        Assert.Equal(1, output.Writes);
    }

    private sealed class CountingStream : MemoryStream {
        internal int Writes;
        public override void Write(ReadOnlySpan<byte> buffer) {
            Writes++;
            base.Write(buffer);
        }
    }

    [Fact]
    public void PagerTransport_ReusesEncodingStorageForLargeWarmFrames() {
        string frame = "\u001b_Ga=T,m=0;" + new string('A', 32768) + "\u001b\\";
        for (int index = 0; index < 100; index++)
            PagerTerminal.WriteFrame(Stream.Null, Encoding.UTF8, frame);
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int index = 0; index < 100; index++)
            PagerTerminal.WriteFrame(Stream.Null, Encoding.UTF8, frame);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - start);
        using var output = new CountingStream();
        PagerTerminal.WriteFrame(output, Encoding.UTF8, frame);
        Assert.Equal(1, output.Writes);
        Assert.Equal(frame, Encoding.UTF8.GetString(output.ToArray()));
    }
}
