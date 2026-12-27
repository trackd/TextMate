using System.Collections.Concurrent;
using System.Text;
using Xunit;

namespace PSTextMate.Tests;

public sealed class StreamingPagerTests {
    [Fact]
    public void Spool_AnsiResetReturnsToTheSameDefaultsAsPlainInput() {
        using var spool = new PagerSpool();
        spool.Append("plain");
        spool.Append("\u001b[31mred\u001b[0mplain");
        var state = new PagerState(spool);
        state.Resize(40, 6);
        using var output = new TextBufferWriter();
        PagerFrame.RenderLine(state, 0, output);
        string plain = output.ToString();
        output.Clear();
        PagerFrame.RenderLine(state, 1, output);
        Assert.EndsWith(plain, output.ToString());
    }

    [Fact]
    public void Preview_PreservesOpenStyleAcrossPromotionToStreaming() {
        using var spool = new PagerSpool();
        spool.Append("\u001b[31m\u001b]8;;https://example.com\u001b\\before");
        var terminal = new ControlledTerminal();
        using var session = new StreamingPager(CancellationToken.None, terminal, history: spool);
        session.Append("after");
        TextStyle style = Assert.Single(spool.ReadLine(1).Document.Ranges.ToArray()).Style;
        Assert.Equal(TextColor.FromPalette(1), style.ForegroundColor);
        Assert.Equal("https://example.com", style.Hyperlink);
        terminal.Keys.Enqueue(new ConsoleKeyInfo('q', ConsoleKey.Q, false, false, false));
        session.Complete();
    }

    [Fact]
    public void Preview_RetainsInlineImagesForTheLivePager() {
        using var spool = new PagerSpool();
        string payload = VT.SixelStart + "\"1;1;6;8#1;2;100;0;0!6~" + VT.StringTerminator;
        spool.Append(payload);
        Assert.Equal(1, spool.ImageCount);
        Assert.Equal(payload, spool.ReadImage(0).Payload.ToString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Options_SelectFirstArrivingMatchUnlessTheUserHasNavigated(bool navigated) {
        using var spool = new PagerSpool();
        var state = new PagerState(spool, new PagingOptions { Search = "needle" });
        state.Resize(40, 4);
        spool.Append("one\ntwo\nthree\nfour\nfive", TextStyle.Plain);
        state.RefreshSource();
        if (navigated)
            state.Handle(new ConsoleKeyInfo('j', ConsoleKey.J, false, false, false));
        spool.Append("NEEDLE\nnext\nlast", TextStyle.Plain);
        state.RefreshSource();
        Assert.Equal(navigated ? 1 : 5, state.Top);
        Assert.Equal(navigated ? -1 : 0, state.SelectedHit);
        spool.Append("another needle", TextStyle.Plain);
        state.RefreshSource();
        Assert.Equal(2, state.Hits.Count);
        Assert.Equal(navigated ? 1 : 5, state.Top);
    }

    [Fact]
    public void Options_FollowKeepsTheLatestRowsAndSearchHighlightsIncomingMatches() {
        using var spool = new PagerSpool();
        var options = new PagingOptions { Follow = true, Search = "error", PinHeader = true, Wrap = false };
        var state = new PagerState(spool, options);
        state.Resize(12, 4);
        spool.Append("header\nerror\nlong row of text\nthree\nfour", TextStyle.Plain);
        state.RefreshSource();
        Assert.Equal(5, state.LineCount);
        Assert.Equal(3, state.Top);
        Assert.Equal(1, state.HeaderRows);
        Assert.Single(state.Hits);
        spool.Append("new ERROR", TextStyle.Plain);
        state.RefreshSource();
        Assert.Equal(4, state.Top);
        Assert.Equal(2, state.Hits.Count);
        state.Handle(new ConsoleKeyInfo('k', ConsoleKey.K, false, false, false));
        spool.Append("last", TextStyle.Plain);
        state.RefreshSource();
        Assert.False(state.Follow);
        Assert.Equal(3, state.Top);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Search_MarkdownWrappedLinkHasOneTargetHitAndCrossWrapLabelHit(bool streaming) {
        HighlightedDocument source = SyntaxHighlighter.Highlight("[abcdefneedle](https://example.org/target)\n\nneed  \nle", "markdown");
        HighlightedDocument presented = new TextMateView(source).Layout(8);
        Assert.Equal(0, presented.GetLineNumber(1));
        using var spool = new PagerSpool();
        spool.Append(presented);
        var state = streaming ? new PagerState(spool) : new PagerState(new TextMateView(source));
        state.Resize(9, 8);
        state.SetQuery("target");
        Assert.Single(state.Hits);
        state.SetQuery("needle");
        Assert.Single(state.Hits);
        Assert.Equal(0, state.Hits[0].Line);
        state.Resize(80, 8);
        Assert.Single(state.Hits);
        state.Resize(9, 8);
        Assert.Single(state.Hits);
    }

    [Fact]
    public async Task Spool_LineCountWaitsForAppendLockBeforePublishingWrappedRows() {
        using var spool = new PagerSpool();
        spool.SetWidth(8);
        var gate = (System.Threading.Lock)typeof(PagerSpool)
            .GetField("_gate", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(spool)!;
        using var started = new ManualResetEventSlim();
        using var completed = new ManualResetEventSlim();
        Task<int> read;
        lock (gate) {
            spool.Append("abcdefneedle", TextStyle.Plain);
            read = Task.Run(() => {
                started.Set();
                int count = spool.LineCount;
                completed.Set();
                return count;
            });
            Assert.True(started.Wait(TimeSpan.FromSeconds(5)));
            Assert.False(completed.Wait(TimeSpan.FromMilliseconds(100)));
        }
        Assert.Equal(2, await read.WaitAsync(TimeSpan.FromSeconds(5)));
        var state = new PagerState(spool);
        state.Resize(9, 8);
        state.SetQuery("needle");
        Assert.Single(state.Hits);
        spool.Append("abcdefneedle", TextStyle.Plain);
        state.RefreshSource();
        Assert.Equal(2, state.Hits.Count);
    }

    [Fact]
    public void Spool_ColdReadsPreserveUnicodeLinksWhileAppendingAndEvictingCachedRows() {
        using var spool = new PagerSpool();
        string prefix = "https://example.org/" + new string('x', 43) + "🦊/";
        for (int index = 0; index < 130; index++) {
            string link = index % 2 == 0 ? prefix + index : string.Empty;
            spool.Append(VT.Parse($"\u001b]8;;{link}\u001b\\row {index}\u001b]8;;\u001b\\"));
            if (index > 0)
                Assert.Equal("row 0", spool.ReadLine(0).Document.Text);
        }
        for (int pass = 0; pass < 2; pass++) {
            for (int index = 0; index < 130; index++) {
                HighlightedDocument row = spool.ReadLine(index).Document;
                Assert.Equal($"row {index}", row.Text);
                Assert.Equal(index % 2 == 0 ? prefix + index : null, row.Ranges.Span[0].Style.Hyperlink);
            }
        }
    }

    [Fact]
    public void Frame_HandlesHistoryGrowingPastADigitBoundaryBetweenRefreshAndDraw() {
        using var spool = new PagerSpool();
        spool.Append("first", TextStyle.Plain);
        var state = new PagerState(spool);
        state.Resize(80, 8);
        for (int index = 0; index < 11; index++)
            spool.Append("arriving", TextStyle.Plain);
        var terminal = new ControlledTerminal();
        using var frame = new PagerFrame();
        frame.Draw(state, terminal);
        Assert.True(terminal.Contains("12"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Search_FindsWrappedTextAcrossResizeButNotAcrossHardNewlines(bool streaming) {
        using var spool = new PagerSpool();
        HighlightedDocument document = VT.Parse("\u001b[38;2;12;34;56mabcdefneedle\u001b[0m\nneed\nle");
        spool.Append(document);
        var state = streaming ? new PagerState(spool) : new PagerState(new TextMateView(document));
        state.Resize(9, 8);
        state.SetQuery("needle");
        Assert.Single(state.Hits);
        Assert.Equal(0, state.Hits[0].Line);
        var terminal = new ControlledTerminal();
        using var frame = new PagerFrame();
        frame.Draw(state, terminal);
        Assert.True(terminal.Contains("\u001b[0;38;2;12;34;56mabcdef"));
        Assert.True(terminal.Contains("255;224;138mne"));
        Assert.True(terminal.Contains("255;224;138medle"));
        state.Resize(80, 8);
        Assert.Single(state.Hits);
        state.Resize(9, 8);
        Assert.Single(state.Hits);
        terminal.ClearOutput();
        state.SetQuery(string.Empty);
        frame.Draw(state, terminal);
        Assert.True(terminal.Contains("\u001b[0;38;2;12;34;56mabcdefne"));
        Assert.True(terminal.Contains("\u001b[0;38;2;12;34;56medle"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Search_RedrawsEveryWrappedRowWhenTheSelectedMatchChanges(bool streaming) {
        using var spool = new PagerSpool();
        HighlightedDocument document = VT.Parse("abcdefneedle\nzzzzzzneedle");
        spool.Append(document);
        var state = streaming ? new PagerState(spool) : new PagerState(new TextMateView(document));
        state.Resize(9, 8);
        state.SetQuery("needle");
        var terminal = new ControlledTerminal();
        using var frame = new PagerFrame();
        frame.Draw(state, terminal);
        terminal.ClearOutput();
        state.Handle(new ConsoleKeyInfo('n', ConsoleKey.N, false, false, false));
        frame.Draw(state, terminal);
        Assert.Equal(1, state.SelectedHit);
        Assert.True(terminal.Contains("255;165;0medle"));
        Assert.True(terminal.Contains("255;224;138medle"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Search_FindsHyperlinkTargetsOnceAndNavigatesToTheirLabels(bool streaming) {
        using var spool = new PagerSpool();
        HighlightedDocument document = VT.Parse("head\n\u001b]8;;https://example.org/needle\u001b\\click \u001b[31mhere\u001b]8;;\u001b\\\nplain needle");
        spool.Append(document);
        var state = streaming ? new PagerState(spool) : new PagerState(new TextMateView(document));
        state.Resize(40, 4);
        state.SetQuery("needle");
        Assert.Equal(2, state.Hits.Count);
        Assert.Equal(1, state.Hits[0].Line);
        Assert.Equal(10, state.Hits[0].Length);
        state.Handle(new ConsoleKeyInfo('n', ConsoleKey.N, false, false, false));
        Assert.Equal(2, state.Hits[state.SelectedHit].Line);
        state.Handle(new ConsoleKeyInfo('N', ConsoleKey.N, true, false, false));
        Assert.Equal(1, state.Hits[state.SelectedHit].Line);
        state.SetQuery("click");
        Assert.Single(state.Hits);
        state.Resize(9, 8);
        state.SetQuery("example.org");
        Assert.Single(state.Hits);
        if (streaming) {
            spool.Append(VT.Parse("\u001b]8;;https://example.org/new\u001b\\new label\u001b]8;;\u001b\\"));
            state.RefreshSource();
            Assert.Equal(2, state.Hits.Count);
        }
    }

    [Fact]
    public void Spool_PreservesNumberedDocumentGuttersAndContinuationRowsAcrossResize() {
        using var spool = new PagerSpool();
        spool.Append(SyntaxHighlighter.Highlight("abcdefghij\nsecond", "csharp", lineNumbers: true));
        spool.Append(SyntaxHighlighter.Highlight("third", "csharp", lineNumbers: true));
        var state = new PagerState(spool);
        state.Resize(9, 8);
        PagerLine first = state.ReadLine(0);
        Assert.Equal(2, first.LineNumberTotal);
        Assert.Equal(1, first.LineNumber);
        Assert.Equal(0, state.ReadLine(1).LineNumber);
        Assert.Equal("abcd", first.Document.Text.Substring(first.Line.Start, first.Line.Length));
        var terminal = new ControlledTerminal();
        using var frame = new PagerFrame();
        frame.Draw(state, terminal);
        Assert.True(terminal.Contains("1 │"));
        Assert.True(terminal.Contains("2 │"));
        state.Resize(80, 8);
        Assert.Equal(3, state.LineCount);
        Assert.Equal(1, state.ReadLine(2).LineNumber);
        state.Resize(9, 8);
        Assert.True(state.LineCount > 3);
    }

    [Fact]
    public void Spool_ReservesGutterWidthFromTheWholeNumberedDocument() {
        using var spool = new PagerSpool();
        spool.Append(SyntaxHighlighter.Highlight(string.Join('\n', Enumerable.Repeat("abcd", 12)), "csharp", lineNumbers: true));
        spool.SetWidth(8);
        PagerLine first = spool.ReadLine(0);
        Assert.Equal(12, first.LineNumberTotal);
        Assert.Equal(3, first.Line.Length);
        Assert.Equal(0, spool.ReadLine(1).LineNumber);
        Assert.Equal(2, spool.ReadLine(2).LineNumber);
        spool.SetWidth(80);
        Assert.Equal(12, spool.LineCount);
        Assert.Equal(12, spool.ReadLine(11).LineNumber);
    }

    [Fact]
    public void Spool_PlainAppendUsesSpansWithoutIntermediateDocumentsOrAllocations() {
        using var spool = new PagerSpool();
        AppendBatch(spool);
        AppendBatch(spool);
        long before = GC.GetAllocatedBytesForCurrentThread();
        AppendBatch(spool);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal(3000, spool.LineCount);
        Assert.Equal("row", spool.ReadLine(2999).Document.Text);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static void AppendBatch(PagerSpool spool) {
        // Use the same non-inlined batch for warmup and measurement.
        for (int index = 0; index < 1000; index++)
            spool.Append("row", TextStyle.Plain);
    }

    [Fact]
    public void Spool_PlainAppendPreservesEmptyLinesAndMultilineStyles() {
        using var spool = new PagerSpool();
        var style = new TextStyle(TextColor.Red);
        spool.Append("one\r\n\r\nthree\n", style);
        Assert.Equal(4, spool.LineCount);
        Assert.Equal("one", spool.ReadLine(0).Document.Text);
        Assert.Equal(string.Empty, spool.ReadLine(1).Document.Text);
        Assert.Equal("three", spool.ReadLine(2).Document.Text);
        Assert.Equal(string.Empty, spool.ReadLine(3).Document.Text);
        Assert.Equal(style, spool.ReadLine(2).Document.Ranges.Span[0].Style);
    }
    [Fact]
    public void Spool_BoundsDecodedCacheBytesForLargeLines() {
        using var spool = new PagerSpool();
        spool.SetWidth(1_000_000);
        HighlightedDocument document = SyntaxHighlighter.PlainText(new string('x', 500_000));
        for (int index = 0; index < 6; index++)
            spool.Append(document);
        for (int index = 0; index < 6; index++)
            Assert.Equal(500_000, spool.ReadLine(index).Line.Length);
        Assert.InRange(spool.CachedBytes, 0, 4 * 1024 * 1024);
        Assert.InRange(spool.CachedLines, 1, 4);
        Assert.Equal(500_000, spool.ReadLine(0).Line.Length);
    }
    [Fact]
    public void Spool_DisposeDeletesEveryOwnedHistoryFileAndIsIdempotent() {
        var spool = new PagerSpool();
        (string Data, string Logical, string Index) paths = spool.HistoryPaths;
        spool.Append(VT.Parse("history"));
        spool.Dispose();
        spool.Dispose();
        Assert.False(File.Exists(paths.Data));
        Assert.False(File.Exists(paths.Logical));
        Assert.False(File.Exists(paths.Index));
        Assert.Throws<ObjectDisposedException>(() => spool.Append(VT.Parse("late")));
    }

    [Fact]
    public void CachedSpoolReads_DoNotAllocate() {
        using var spool = new PagerSpool();
        spool.Append(VT.Parse("cached"));
        for (int index = 0; index < 100; index++)
            spool.ReadLine(0);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int index = 0; index < 1000; index++)
            spool.ReadLine(0);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void Spool_RetainsHistoryAndStylesWithBoundedDecodedCache() {
        using var spool = new PagerSpool();
        for (int index = 0; index < 200; index++)
            spool.Append(VT.Parse($"\u001b[38;2;12;34;56mrow {index}"));
        Assert.Equal(200, spool.LineCount);
        for (int index = 0; index < 200; index++) {
            PagerLine row = spool.ReadLine(index);
            Assert.Equal($"row {index}", row.Document.Text);
            Assert.Equal(0x0c2238, row.Document.Ranges.Span[0].Style.Foreground);
        }
        Assert.Equal(64, spool.CachedLines);
        Assert.Equal("row 0", spool.ReadLine(0).Document.Text);
        spool.Complete();
        Assert.True(spool.IsComplete);
    }

    [Fact]
    public void Spool_ReindexesOriginalLinesOnResizeWithoutSplittingClusters() {
        using var spool = new PagerSpool();
        spool.Append(VT.Parse("\u001b[31mab界cd"));
        spool.SetWidth(4);
        Assert.Equal(2, spool.LineCount);
        PagerLine first = spool.ReadLine(0);
        Assert.Equal("ab界", first.Document.Text.Substring(first.Line.Start, first.Line.Length));
        PagerLine second = spool.ReadLine(1);
        Assert.Equal("cd", second.Document.Text.Substring(second.Line.Start, second.Line.Length));
        Assert.Equal(1, spool.LineAt(second.Offset + second.Line.Start));
        spool.SetWidth(20);
        Assert.Equal(1, spool.LineCount);
        Assert.Equal("ab界cd", spool.ReadLine(0).Document.Text);
    }

    [Fact]
    public void State_SearchesOldDiskRowsAndRefreshesArrivingInput() {
        using var spool = new PagerSpool();
        spool.Append(VT.Parse("old needle"));
        var state = new PagerState(spool);
        state.Resize(40, 8);
        for (int index = 0; index < 200; index++)
            spool.Append(VT.Parse($"line {index}"));
        state.RefreshSource();
        state.SetQuery("needle");
        Assert.Single(state.Hits);
        Assert.Equal(0, state.Hits[0].Line);
        spool.Append(VT.Parse("new needle"));
        state.RefreshSource();
        Assert.Equal(2, state.Hits.Count);
        Assert.Equal(201, state.Hits[1].Line);
        state.Handle(new ConsoleKeyInfo('F', ConsoleKey.F, true, false, false));
        spool.Append(VT.Parse("latest"));
        state.RefreshSource();
        Assert.True(state.Follow);
        Assert.Equal(state.LineCount - state.ContentRows, state.Top);
    }

    [Fact]
    public void Frame_DrawsWrappedRangesAndHighlightsWithoutLosingStyle() {
        using var spool = new PagerSpool();
        spool.Append(VT.Parse("\u001b[38;2;12;34;56mabcdefneedle"));
        var state = new PagerState(spool);
        state.Resize(9, 6);
        state.SetQuery("needle");
        var terminal = new ControlledTerminal();
        using var frame = new PagerFrame();
        frame.Draw(state, terminal);
        Assert.True(terminal.Contains("38;2;12;34;56"));
        Assert.True(terminal.Contains("cdef") || terminal.Contains("abcdefne"));
        Assert.Equal(2, state.LineCount);
    }

    [Fact]
    public void Session_PropagatesTerminalFailureAndStillCallsEnd() {
        var terminal = new ControlledTerminal { FailWrites = true };
        var session = new StreamingPager(CancellationToken.None, terminal);
        try {
            Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref terminal.Ends) == 1, TimeSpan.FromSeconds(5)));
            // End runs during terminal cleanup, before the worker publishes its failure.
            Assert.Throws<IOException>(() => session.Complete());
            Assert.Throws<IOException>(() => session.Append("late"));
        }
        finally {
            session.Dispose();
        }
        session.Dispose();
        Assert.Equal(1, terminal.Ends);
    }

    [Fact]
    public void Session_ControlCInterruptsBothCompletionAndSubsequentInput() {
        var terminal = new ControlledTerminal();
        using var session = new StreamingPager(CancellationToken.None, terminal);
        session.Append("first");
        terminal.Keys.Enqueue(new ConsoleKeyInfo('c', ConsoleKey.C, false, false, true));
        Assert.Throws<OperationCanceledException>(() => session.Complete());
        Assert.False(session.Quit);
        Assert.Equal(1, terminal.Ends);
        Assert.Throws<OperationCanceledException>(() => session.Append("late"));
    }

    [Fact]
    public void Session_DisplaysInputBeforeCompletionAndRestoresTerminalOnQuit() {
        var terminal = new ControlledTerminal();
        using var session = new StreamingPager(CancellationToken.None, terminal);
        session.Append("stream alpha");
        Assert.True(SpinWait.SpinUntil(() => terminal.Contains("stream alpha"), TimeSpan.FromSeconds(5)));
        session.Append("stream beta");
        Assert.True(SpinWait.SpinUntil(() => terminal.Contains("stream beta"), TimeSpan.FromSeconds(5)));
        terminal.Keys.Enqueue(new ConsoleKeyInfo('q', ConsoleKey.Q, false, false, false));
        session.Complete();
        Assert.True(session.Quit);
        Assert.Equal(1, terminal.Ends);
    }

    [Fact]
    public void Session_StreamsMultipleRichImagesBeforeEofAndRestoresTerminalOnQuit() {
        var terminal = new ControlledTerminal { Graphics = new(true, 2, 4) };
        using var session = new StreamingPager(CancellationToken.None, terminal);
        static HighlightedDocument image(string marker) {
            using var builder = new PresentedTextBuilder();
            builder.Append("before\n", TextStyle.Plain);
            builder.AddImage(builder.Length, new TerminalImage(3, 2,
                (VT.SixelStart + marker + VT.StringTerminator).AsMemory()));
            builder.Append("▀▀▀\n▀▀▀\nafter", TextStyle.Plain);
            return builder.Build(SyntaxHighlighter.PlainText("source"));
        }
        session.Append(image("first-pixels"));
        Assert.True(SpinWait.SpinUntil(() => terminal.Contains("first-pixels"), TimeSpan.FromSeconds(5)));
        session.Append(image("second-pixels"));
        terminal.Keys.Enqueue(new ConsoleKeyInfo('\0', ConsoleKey.End, false, false, false));
        Assert.True(SpinWait.SpinUntil(() => terminal.Contains("second-pixels"), TimeSpan.FromSeconds(5)));
        Assert.False(terminal.Contains("▀▀▀"));
        terminal.Keys.Enqueue(new ConsoleKeyInfo('q', ConsoleKey.Q, false, false, false));
        session.Complete();
        Assert.Equal(1, terminal.Ends);
    }

    [Fact]
    public void Session_CancellationRestoresTerminalAndReleasesHistory() {
        var terminal = new ControlledTerminal();
        using var cancellation = new CancellationTokenSource();
        using var session = new StreamingPager(cancellation.Token, terminal);
        session.Append("alpha");
        Assert.True(SpinWait.SpinUntil(() => terminal.Contains("alpha"), TimeSpan.FromSeconds(5)));
        cancellation.Cancel();
        session.Complete();
        Assert.Equal(1, terminal.Ends);
        Assert.Throws<OperationCanceledException>(() => session.Append("late"));
    }

    private sealed class ControlledTerminal : IPagerTerminal {
        public TerminalGraphics Graphics { get; set; }
        private readonly Lock _gate = new();
        private readonly StringBuilder _output = new();
        internal readonly ConcurrentQueue<ConsoleKeyInfo> Keys = new();
        internal int Ends;
        internal bool FailWrites;
        public int Width => 40;
        public int Height => 8;
        internal bool Contains(string text) {
            lock (_gate)
                return _output.ToString().Contains(text, StringComparison.Ordinal);
        }
        internal void ClearOutput() {
            lock (_gate)
                _output.Clear();
        }
        public void Begin() {

        }
        public void End() => Interlocked.Increment(ref Ends);
        public bool TryReadKey(out ConsoleKeyInfo key) => Keys.TryDequeue(out key);
        public void Write(ReadOnlySpan<char> text) {
            if (FailWrites)
                throw new IOException("Simulated terminal failure.");
            lock (_gate)
                _output.Append(text);
        }
        public void Flush() {

        }
        public void Idle() => Thread.Yield();
    }
}
