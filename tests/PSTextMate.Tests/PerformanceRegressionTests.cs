using Xunit;

namespace PSTextMate.Tests;

public sealed class PerformanceRegressionTests {
    [Theory]
    [InlineData("\n\n", new int[] { 0, 0, 0 })]
    [InlineData("a\n\nbc\n", new int[] { 1, 0, 1, 0 })]
    [InlineData("\r\na\r\nb", new int[] { 0, 1, 1 })]
    public void Builder_SplitsStyledRangesAtNonemptyLines(string text, int[] counts) {
        using var builder = new PresentedTextBuilder();
        var style = new TextStyle(0x123456, -1, TextDecoration.Bold);
        builder.Append(text, style);
        HighlightedDocument document = builder.Build(SyntaxHighlighter.PlainText(text));
        Assert.Equal(counts.Length, document.LineCount);
        Assert.Equal(counts.Sum(), document.Ranges.Length);
        int nextRange = 0;
        for (int index = 0; index < counts.Length; index++) {
            HighlightedLine line = document.Lines.Span[index];
            Assert.Equal(nextRange, line.FirstRange);
            Assert.Equal(counts[index], line.RangeCount);
            if (line.RangeCount != 0) {
                StyledRange range = document.Ranges.Span[nextRange++];
                Assert.Equal(line.Start, range.Start);
                Assert.Equal(line.Length, range.Length);
                Assert.Equal(style, range.Style);
            }
        }
    }

    [Fact]
    public void CapturingStyledText_DoesNotAllocateACopyOfTheFinalRangeArray() {
        string source = string.Join('\n', Enumerable.Repeat("public static int Square(int value) => value * value; // comment", 1000));
        string ansi = SyntaxHighlighter.Highlight(source, "csharp").ToAnsi();
        for (int index = 0; index < 8; index++)
            VT.Parse(ansi);
        long before = GC.GetAllocatedBytesForCurrentThread();
        HighlightedDocument result = VT.Parse(ansi);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.InRange(allocated, 1, 700_000);
        Assert.Equal(source, result.Text);
        Assert.Equal(ansi, result.Source);
        Assert.Equal("plaintext", result.Language);
        Assert.Equal("DarkPlus", result.Theme);
        Assert.False(result.ShowLineNumbers);
        Assert.NotEmpty(result.Ranges.ToArray());
    }

    [Fact]
    public void ControlScan_MatchesScalarSemanticsAcrossUtf16AndVectorBoundaries() {
        for (int value = 0; value <= char.MaxValue; value++) {
            string text = new((char)value, 1);
            Assert.Equal(char.IsControl((char)value) ? 0 : -1, TerminalText.IndexOfControl(text));
        }
        for (int length = 0; length <= 129; length++) {
            char[] text = Enumerable.Repeat('x', length).ToArray();
            Assert.Equal(-1, TerminalText.IndexOfControl(text));
            for (int offset = 0; offset < length; offset++) {
                foreach (char control in new[] { '\0', '\t', '\n', '\r', '\u001b', '\u007f', '\u009f' }) {
                    text[offset] = control;
                    Assert.Equal(offset, TerminalText.IndexOfControl(text));
                }
                text[offset] = 'x';
            }
        }
    }

    [Theory]
    [InlineData(80)]
    [InlineData(12)]
    public void Search_MapsHitsWithoutSearchingTheWholeHistory(int width) {
        using var spool = new PagerSpool();
        spool.Append(VT.Parse(string.Join('\n', Enumerable.Repeat("before needle after needle", 100))));
        var source = new CountingSource(spool);
        var state = new PagerState(source);
        state.Resize(width, 10);
        source.Lookups = 0;
        state.SetQuery("needle");
        Assert.Equal(200, state.Hits.Count);
        Assert.Equal(0, source.Lookups);
        for (int index = 0; index < state.Hits.Count; index++) {
            PagerHit hit = state.Hits[index];
            Assert.Equal(spool.LineAt(hit.Start), hit.Line);
            Assert.Equal(6, hit.Length);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MarkdownPresentation_PreservesRenderedOutputWithoutOuterTokens(bool numbered) {
        const string source = "# Heading\n\n**bold** and [link](https://example.com)\n\n- first\n- second\n\n```csharp\npublic int Value => 42;\n```\n";
        HighlightedDocument lexical = SyntaxHighlighter.Highlight(source, "markdown", "DarkPlus", lineNumbers: numbered);
        HighlightedDocument input = SyntaxHighlighter.HighlightForPresentation(source, ".md", "DarkPlus", isExtension: true, lineNumbers: numbered);
        Assert.Empty(input.Ranges.ToArray());
        Assert.Equal("markdown", input.Language);
        Assert.Equal(source, input.Source);
        Assert.Equal(numbered, input.ShowLineNumbers);
        foreach (int width in new[] { 20, 80 }) {
            var options = new RendererOptions(Width: width);
            HighlightedDocument expected = DocumentPresentation.Prepare(lexical, options);
            HighlightedDocument actual = DocumentPresentation.Prepare(input, options);
            Assert.Equal(expected.ToAnsi(), actual.ToAnsi());
            Assert.Equal(expected.ToHtml(), actual.ToHtml());
            Assert.Equal(expected.Lines.ToArray(), actual.Lines.ToArray());
            Assert.Equal(expected.Ranges.ToArray(), actual.Ranges.ToArray());
        }
        Assert.NotEmpty(SyntaxHighlighter.HighlightForPresentation(source, "markdown", "DarkPlus", alternate: true).Ranges.ToArray());
        Assert.Throws<ArgumentException>(() => SyntaxHighlighter.HighlightForPresentation(source, "markdown", "missing-theme"));
        Assert.Throws<OperationCanceledException>(() => SyntaxHighlighter.HighlightForPresentation(source, "markdown", "DarkPlus",
            cancellationToken: new CancellationToken(true)));
    }

    [Fact]
    public void WrappingPrintableText_DoesNotAllocateAnIntermediateDocument() {
        string source = string.Join('\n', Enumerable.Repeat("public static int Square(int value) => value * value; // comment", 1000));
        HighlightedDocument document = SyntaxHighlighter.Highlight(source, "csharp");
        for (int index = 0; index < 8; index++)
            DocumentPresentation.Prepare(document, new RendererOptions(Width: 40 + index % 2));
        long before = GC.GetAllocatedBytesForCurrentThread();
        HighlightedDocument result = DocumentPresentation.Prepare(document, new RendererOptions(Width: 40));
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.InRange(allocated, 1, 800_000);
        Assert.Equal(source, result.Source);
        Assert.Equal(document.ToPlainText().Replace("\n", ""), result.ToPlainText().Replace("\n", ""));
        Assert.True(result.LineCount > document.LineCount);
    }

    private sealed class CountingSource(PagerSpool spool) : IPagerSource {
        internal int Lookups;
        public int LineCount => spool.LineCount;
        public int Version => spool.Version;
        public bool IsComplete => spool.IsComplete;
        public int ImageCount => spool.ImageCount;
        public TextBounds GetImageBounds(int index) => spool.GetImageBounds(index);
        public TerminalImage ReadImage(int index) => spool.ReadImage(index);
        public void SetWidth(int width) => spool.SetWidth(width);
        public PagerLine ReadLine(int index) => spool.ReadLine(index);
        public int LineAt(long offset) {
            Lookups++;
            return spool.LineAt(offset);
        }
    }
}
