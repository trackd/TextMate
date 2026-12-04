using System.Buffers.Binary;
using System.Text;
using PSTextMate.Images;
using Xunit;

namespace PSTextMate.Tests;

[Collection(nameof(TerminalCapabilitiesTests))]
public sealed class RenderingPerformanceTests {
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(3071)]
    [InlineData(3072)]
    [InlineData(3073)]
    [InlineData(6144)]
    [InlineData(10000)]
    public void ImageEncoding_RoundTripsEveryByteAcrossPacketBoundaries(int length) {
        byte[] source = new byte[length];
        new Random(42).NextBytes(source);
        string payload = TerminalImageWriter.Kitty(source, 10, 5);
        var data = new StringBuilder();
        string[] packets = payload.Split(VT.StringTerminator, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(Math.Max(1, (length + 3071) / 3072), packets.Length);
        for (int index = 0; index < packets.Length; index++) {
            string packet = packets[index];
            int separator = packet.IndexOf(';');
            Assert.StartsWith("\u001b_G", packet);
            Assert.Contains(index + 1 == packets.Length ? "m=0" : "m=1", packet[..separator]);
            Assert.InRange(packet.Length - separator - 1, 0, 4096);
            if (index > 0)
                Assert.DoesNotContain("f=100", packet);
            data.Append(packet.AsSpan(separator + 1));
        }
        Assert.Equal(source, Convert.FromBase64String(data.ToString()));
        string inline = TerminalImageWriter.InlineImage(source, 10, 5);
        Assert.EndsWith("\a", inline);
        Assert.Equal(source, Convert.FromBase64String(inline[(inline.IndexOf(':') + 1)..^1]));
    }

    [Fact]
    public void ImageEncoding_AllocatesOnlyTheFinalPayload() {
        byte[] source = new byte[10000];
        for (int index = 0; index < 100; index++) {
            TerminalImageWriter.Kitty(source, 20, 10);
            TerminalImageWriter.InlineImage(source, 20, 10);
        }
        long before = GC.GetAllocatedBytesForCurrentThread();
        string kitty = TerminalImageWriter.Kitty(source, 20, 10);
        long kittyBytes = GC.GetAllocatedBytesForCurrentThread() - before;
        before = GC.GetAllocatedBytesForCurrentThread();
        string inline = TerminalImageWriter.InlineImage(source, 20, 10);
        long inlineBytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.InRange(kittyBytes, kitty.Length * 2L, kitty.Length * 2L + 64);
        Assert.InRange(inlineBytes, inline.Length * 2L, inline.Length * 2L + 64);
    }

    [Fact]
    public void CapturedInlineImage_ProbesABoundedPrefixWithoutCopyingTheBase64Body() {
        byte[] source = new byte[1024 * 1024];
        Png(640, 480).CopyTo(source, 0);
        string payload = TerminalImageWriter.InlineImage(source, 64, 24);
        var cells = new TerminalImageParser.CellMetrics(10, 20, 80, 30);
        for (int index = 0; index < 8; index++)
            Assert.True(TerminalImageParser.TryRead(payload, cells, out _, out _));
        // A sample may include runtime/pool initialization following a GC on the large-object heap.
        // Use the minimum steady-state sample, while checking the result of every parse. An extra
        // payload-sized copy or decode is paid on every call and still exceeds this fixed budget.
        long allocated = long.MaxValue;
        for (int sample = 0; sample < 5; sample++) {
            long before = GC.GetAllocatedBytesForCurrentThread();
            bool valid = TerminalImageParser.TryRead(payload, cells, out int consumed, out TerminalImage? image);
            allocated = Math.Min(allocated, GC.GetAllocatedBytesForCurrentThread() - before);
            Assert.True(valid);
            Assert.NotNull(image);
            Assert.Equal(payload.Length, consumed);
            Assert.Equal(payload, image.Payload.ToString());
            Assert.Equal((64, 24), (image.Width, image.Height));
        }
        Assert.InRange(allocated, payload.Length * 2L, payload.Length * 2L + 4096);
    }

    [Theory]
    [InlineData(7, 9, 20, 10, false, false)]
    [InlineData(300, 100, 10, 10, true, false)]
    [InlineData(100, 1000, 10, 10, false, true)]
    public void DirectImages_KeepNativeSizeOrConstrainOneAxis(int width, int height, int columns, int rows, bool hasColumns, bool hasRows) {
        using var stream = new MemoryStream(Png(width, height));
        var cells = new TerminalGraphics(false, 10, 20, Kitty: true);
        HighlightedDocument result = Assert.IsType<HighlightedDocument>(ImagePresentation.RenderBuiltIn(
            SyntaxHighlighter.PlainText("image"), stream, cells, columns, rows));
        TerminalImage image = Assert.Single(result.Images.ToArray()).Image;
        string header = image.Payload.ToString().Split(';')[0];
        Assert.Equal(hasColumns, header.Contains(",c=", StringComparison.Ordinal));
        Assert.Equal(hasRows, header.Contains(",r=", StringComparison.Ordinal));
        Assert.InRange(image.Width, 1, columns);
        Assert.InRange(image.Height, 1, rows);

        stream.Position = 0;
        result = Assert.IsType<HighlightedDocument>(ImagePresentation.RenderBuiltIn(
            SyntaxHighlighter.PlainText("image"), stream, cells with { Kitty = false, InlineImage = true }, columns, rows));
        image = Assert.Single(result.Images.ToArray()).Image;
        var pixels = ImageSizing.FitPixels(new(width, height), cells, columns, rows);
        Assert.Contains($"width={pixels.Width}px;height={pixels.Height}px;", image.Payload.ToString());
        Assert.InRange(pixels.Width, 1, Math.Min(width, columns * 10));
        Assert.InRange(pixels.Height, 1, Math.Min(height, rows * 20));
    }

    [Fact]
    public void Images_RejectExcessivePixelCountsBeforeTransport() {
        using var stream = new MemoryStream(Png(100000, 100000));
        Assert.Null(ImagePresentation.RenderBuiltIn(SyntaxHighlighter.PlainText("image"), stream,
            new(false, 10, 20, Kitty: true), 80, 20));
    }

    [Fact]
    public void ImageSources_AreRetainedPerDocumentAndBaseDirectory() {
        string directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string path = System.IO.Path.Combine(directory, "image.png");
        File.WriteAllBytes(path, Png(7, 9));
        var original = SyntaxHighlighter.PlainText("image");
        var provider = new ImagePresentation();
        TerminalCapabilities.Set(new TerminalCapabilities("kitty", false, true, false, false, 10, 20, false));
        try {
            var first = provider.Render(original, "image.png", directory, 80, 20);
            Assert.NotNull(first);
            File.Delete(path);
            var resized = provider.Render(original, "image.png", directory, 40, 10);
            Assert.NotNull(resized);
            Assert.Equal(first.Images.Span[0].Image.Payload.ToString(), resized.Images.Span[0].Image.Payload.ToString());
            Assert.Null(provider.Render(SyntaxHighlighter.PlainText("another document"), "image.png", directory, 40, 10));
            Assert.Null(provider.Render(original, "image.png", System.IO.Path.Combine(directory, "missing"), 40, 10));
        }
        finally {
            TerminalCapabilities.Reset();
            Directory.Delete(directory);
        }
    }

    [Fact]
    public void Markdown_ReusesWarmLayoutWithoutAllocationsAndReflowsCodeLiterally() {
        var source = SyntaxHighlighter.Highlight("# Title\n\nA paragraph with **bold** words to wrap.\n\n```markdown\n# literal heading\n\nlast\n```", "markdown");
        var options = new RendererOptions(Width: 80);
        HighlightedDocument wide = DocumentPresentation.Prepare(source, options);
        for (int index = 0; index < 100; index++)
            DocumentPresentation.Prepare(source, options);
        long before = GC.GetAllocatedBytesForCurrentThread();
        HighlightedDocument retained = DocumentPresentation.Prepare(source, options);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Same(wide, retained);
        Assert.Equal(0, allocated);
        HighlightedDocument narrow = DocumentPresentation.Prepare(source, options with { Width = 24 });
        Assert.NotSame(wide, narrow);
        Assert.Contains("# literal heading", narrow.Text);
        Assert.DoesNotContain("```", narrow.Text);
        Assert.True(narrow.LineCount > wide.LineCount);
        HighlightedDocument restored = DocumentPresentation.Prepare(source, options);
        Assert.Equal(wide.Text, restored.Text);
        Assert.Equal(wide.Ranges.ToArray(), restored.Ranges.ToArray());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CodeLayout_ReusesWarmWrappedLayoutWithoutAllocations(bool lineNumbers) {
        var source = SyntaxHighlighter.Highlight("$items = Get-Process | Where-Object CPU -gt 1\r\n\t'🦊'", "powershell", "DarkPlus", lineNumbers: lineNumbers);
        var options = new RendererOptions(Width: 24);
        HighlightedDocument expected = DocumentPresentation.Prepare(source, options);
        Assert.True(expected.LineCount > source.LineCount);
        for (int index = 0; index < 100; index++)
            DocumentPresentation.Prepare(source, options);
        long before = GC.GetAllocatedBytesForCurrentThread();
        HighlightedDocument actual = DocumentPresentation.Prepare(source, options);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Same(expected, actual);
        Assert.Equal(0, allocated);
        Assert.Equal(source.Source, actual.Source);
        HighlightedDocument wide = DocumentPresentation.Prepare(source, options with { Width = 120 });
        Assert.NotSame(actual, wide);
        Assert.Equal(source.LineCount, wide.LineCount);
        HighlightedDocument restored = DocumentPresentation.Prepare(source, options);
        Assert.Equal(expected.Text, restored.Text);
        Assert.Equal(expected.Ranges.ToArray(), restored.Ranges.ToArray());
    }

    [Theory]
    [InlineData("")]
    [InlineData("\n")]
    [InlineData("\r")]
    [InlineData("\r\n")]
    [InlineData("a\r\nb\nc\rd\r\n")]
    [InlineData("\r\r\n\n\r")]
    public void PlainDocuments_PreserveMixedLineEndingsAndFinalEmptyLines(string source) {
        HighlightedDocument document = SyntaxHighlighter.Highlight(source, "plaintext", "DarkPlus", lineNumbers: true);
        string[] expected = source.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        Assert.Equal(source, document.Source);
        Assert.Equal(source, document.Text);
        Assert.Equal(expected.Length, document.LineCount);
        for (int index = 0; index < expected.Length; index++) {
            HighlightedLine line = document.Lines.Span[index];
            Assert.Equal(expected[index], document.Text.Substring(line.Start, line.Length));
        }
        using var streamed = new TextBufferWriter();
        SyntaxHighlighter.WriteTo(source, streamed, "plaintext", "DarkPlus", lineNumbers: true, ansi: false);
        using var retained = new TextBufferWriter();
        document.WriteTo(retained, ansi: false);
        Assert.Equal(retained.ToString(), streamed.ToString());
    }

    [Fact]
    public void PlainDocuments_AllocateOnlyTheirExactLineArrayAndDocument() {
        string source = string.Concat(Enumerable.Repeat("plain ASCII line\r\n", 1000));
        for (int index = 0; index < 100; index++)
            SyntaxHighlighter.Highlight(source, "plaintext", "DarkPlus");
        long before = GC.GetAllocatedBytesForCurrentThread();
        HighlightedDocument document = SyntaxHighlighter.Highlight(source, "plaintext", "DarkPlus");
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(1001, document.LineCount);
        Assert.InRange(allocated, document.LineCount * 16L, document.LineCount * 16L + 512);
    }

    [Fact]
    public void CapturedKittyImage_AllocatesOnlyTheRetainedPayloadAndFirstPacketMetadata() {
        byte[] source = new byte[128 * 1024];
        Png(640, 480).CopyTo(source, 0);
        string payload = TerminalImageWriter.Kitty(source, 64, 24);
        var cells = new TerminalImageParser.CellMetrics(10, 20, 80, 30);
        for (int index = 0; index < 8; index++)
            Assert.True(TerminalImageParser.TryRead(payload, cells, out _, out _));
        long before = GC.GetAllocatedBytesForCurrentThread();
        bool valid = TerminalImageParser.TryRead(payload, cells, out int consumed, out TerminalImage? image);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(valid);
        Assert.NotNull(image);
        Assert.Equal(payload.Length, consumed);
        Assert.Equal(payload, image.Payload.ToString());
        Assert.InRange(allocated, payload.Length * 2L, payload.Length * 2L + 4096);
    }

    [Theory]
    [InlineData("q=12345,m=0", "q=2,m=0")]
    [InlineData("m=0,q=0", "m=0,q=2")]
    [InlineData("m=0", "m=0,q=2")]
    public void KittyContinuations_NormalizeQuietFlagsWithoutChangingPacketData(string controls, string normalized) {
        string prefix = "\u001b_Ga=T,f=100,c=2,r=1,m=1,q=12345;AAAA" + VT.StringTerminator;
        string source = prefix + "\u001b_G" + controls + ";BBBB" + VT.StringTerminator;
        Assert.True(TerminalImageParser.TryRead(source, new(10, 20), out int consumed, out TerminalImage? image));
        Assert.NotNull(image);
        Assert.Equal(source.Length, consumed);
        Assert.Equal("\u001b_Ga=T,f=100,c=2,r=1,m=1,q=2;AAAA" + VT.StringTerminator + "\u001b_G" + normalized + ";BBBB" + VT.StringTerminator,
            image.Payload.ToString());
    }

    [Theory]
    [InlineData("m=0,m=1")]
    [InlineData("q=2,q=2,m=0")]
    [InlineData("a=T,m=0")]
    [InlineData("m=0,q=")]
    [InlineData("m=0,q=2\n")]
    public void KittyContinuations_RejectDuplicateUnknownOrMalformedControls(string controls) {
        string source = "\u001b_Ga=T,c=2,r=1,m=1;AAAA" + VT.StringTerminator + "\u001b_G" + controls + ";BBBB" + VT.StringTerminator;
        Assert.False(TerminalImageParser.TryRead(source, new(10, 20), out int consumed, out TerminalImage? image));
        Assert.Equal(0, consumed);
        Assert.Null(image);
    }

    [Theory]
    [InlineData("| A | B |\n|:--|--:|\n| one | 1 |\n| two | 2 |", "╭─────┬───╮")]
    [InlineData("| A | B | |\n|:--|--:|--|\n| one | 1 | |", "╭─────┬───┬──╮")]
    public void HostMarkdownTables_KeepRealEmptyCellsWithoutPhantomTrailingColumns(string source, string topBorder) {
        HighlightedDocument document = DocumentPresentation.Prepare(SyntaxHighlighter.Highlight(source, "markdown"), new RendererOptions(Width: 80));
        Assert.Equal(topBorder, document.Text.Split('\n')[0]);
        Assert.Contains("│ one │ 1 │", document.Text);
    }

    [Fact]
    public void FailedImageLayout_RetriesWhenTheSourceBecomesAvailable() {
        string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".png");
        var source = SyntaxHighlighter.Highlight($"![picture]({path.Replace('\\', '/')})", "markdown");
        var options = new RendererOptions(Width: 80, Height: 20);
        TerminalCapabilities.Set(new TerminalCapabilities("kitty", false, true, false, false, 10, 20, false));
        try {
            Assert.Empty(DocumentPresentation.Prepare(source, options).Images.ToArray());
            File.WriteAllBytes(path, Png(7, 9));
            Assert.Single(DocumentPresentation.Prepare(source, options).Images.ToArray());
        }
        finally {
            File.Delete(path);
            TerminalCapabilities.Reset();
        }
    }

    [Theory]
    [InlineData("abcdefghijklmnopqrstuvwxyz e\u0301x", 28, 29)]
    [InlineData("abcdefghijklmnopqrstuvwxyz 1\ufe0f\u20e3x", 29, 30)]
    [InlineData("abcdefghijklmnopqrstuvwxyz 漢x", 29, 28)]
    [InlineData("abcdefghijklmnopqrstuvwxyz 漢x", 27, 27)]
    [InlineData("abcdefghijklmnopqrstuvwxyz 漢x", -1, 0)]
    public void VectorizedAsciiPrefix_DoesNotSplitTheFollowingGrapheme(string text, int columns, int expected) =>
        Assert.Equal(expected, TerminalCells.Fit(text, columns));

    [Fact]
    public void Sanitization_StreamsSafeTextAndReplacesOnlyControlCharacters() {
        const string safe = "hello\tworld\r\n🦊";
        using var writer = new StringWriter();
        TerminalText.WriteSafe(writer, safe);
        Assert.Equal(safe, writer.ToString());
        writer.GetStringBuilder().Clear();
        TerminalText.WriteSafe(writer, "hello\u001bworld\a\u0085\n🦊");
        Assert.Equal("hello␛world␇�\n🦊", writer.ToString());
    }

    [Fact]
    public void KittyPager_RetainsWarmFramesAndDeletesOnlyMovedOrHiddenImages() {
        using var spool = new PagerSpool();
        spool.Append("before", TextStyle.Plain);
        spool.Append(VT.Parse("\u001b_Ga=T,f=100,c=2,r=1;" + Convert.ToBase64String(Png(7, 9)) + VT.StringTerminator));
        for (int index = 0; index < 20; index++)
            spool.Append("after", TextStyle.Plain);
        spool.Complete();
        var state = new PagerState(spool) { KeepImagesWhole = true };
        state.Resize(20, 7);
        using var frame = new PagerFrame();
        var terminal = new GraphicsTerminal();
        frame.Draw(state, terminal);
        Assert.Contains("i=1,", terminal.Output.ToString());
        for (int index = 0; index < 100; index++) {
            terminal.Output.Clear();
            frame.Draw(state, terminal);
        }
        long before = GC.GetAllocatedBytesForCurrentThread();
        frame.Draw(state, terminal);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, allocated);
        Assert.Equal(0, terminal.Output.Length);

        state.Handle(new ConsoleKeyInfo('\0', ConsoleKey.DownArrow, false, false, false));
        frame.Draw(state, terminal);
        string moved = terminal.Output.ToString();
        Assert.Contains("a=d,d=I,i=1,", moved);
        Assert.Contains("i=2,a=T", moved);
        Assert.DoesNotContain(VT.DeleteKittyPlacements, moved);
        terminal.Output.Clear();
        state.Resize(2, 7);
        frame.Draw(state, terminal);
        Assert.Contains("a=d,d=I,i=2,", terminal.Output.ToString());
        Assert.DoesNotContain("a=T", terminal.Output.ToString());
        Assert.False(frame.HasKittyPlacements);
        terminal.Output.Clear();
        state.Resize(20, 7);
        frame.Draw(state, terminal);
        Assert.Contains("a=T", terminal.Output.ToString());
        Assert.True(frame.HasKittyPlacements);
        terminal.Output.Clear();
        state.Handle(new ConsoleKeyInfo('?', ConsoleKey.Oem2, false, false, false));
        frame.Draw(state, terminal);
        Assert.Contains("a=d,d=I,", terminal.Output.ToString());
        Assert.DoesNotContain("a=T", terminal.Output.ToString());
        Assert.False(frame.HasKittyPlacements);
    }

    [Fact]
    public void KittyPager_ReplacesCapturedIdsWithoutCopyingThePayload() {
        const string payload = "\u001b_Ga=T,i=123,I=99,p=456,f=100,m=1;AAAA\u001b\\\u001b_Gm=0;BBBB\u001b\\";
        var image = new TerminalImage(2, 1, payload.AsMemory(), TerminalImageProtocol.Kitty);
        using var writer = new TextBufferWriter();
        VT.WriteKittyImage(writer, image, 42);
        Assert.Equal("\u001b_Gi=42,a=T,f=100,m=1;AAAA\u001b\\\u001b_Gm=0;BBBB\u001b\\", writer.ToString());
    }

    private sealed class GraphicsTerminal : IPagerTerminal {
        internal readonly StringBuilder Output = new();
        public TerminalGraphics Graphics => new(false, 10, 20, Kitty: true);
        public int Width => 20;
        public int Height => 7;
        public void Begin() { }
        public void End() { }
        public void Flush() { }
        public void Idle() { }
        public void Write(ReadOnlySpan<char> text) => Output.Append(text);
        public bool TryReadKey(out ConsoleKeyInfo key) {
            key = default;
            return false;
        }
    }

    private static byte[] Png(int width, int height) {
        byte[] bytes = new byte[32];
        BinaryPrimitives.WriteUInt64BigEndian(bytes, 0x89504e470d0a1a0aUL);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(8), 13);
        "IHDR"u8.CopyTo(bytes.AsSpan(12));
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(16), width);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(20), height);
        return bytes;
    }
}
