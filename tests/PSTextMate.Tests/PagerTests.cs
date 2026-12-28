using System.Text;
using System.Text.RegularExpressions;
using Xunit;

namespace PSTextMate.Tests;

public sealed partial class PagerTests {
    [Fact]
    public void ReapplyingQueryWithSmartCase_RepaintsPreviouslyHighlightedRows() {
        PagerState state = Create("ABC\nabc");
        state.SetQuery("ABC");
        var terminal = new FakeTerminal();
        using var frame = new PagerFrame();
        frame.Draw(state, terminal);
        Assert.Contains("48;2;255;165;0", terminal.Output.ToString());
        terminal.Output.Clear();
        state.Handle(Key(ConsoleKey.Oem2, '/'));
        state.Handle(Key(ConsoleKey.S, 's', control: true));
        state.Handle(Key(ConsoleKey.Enter));
        frame.Draw(state, terminal);
        Assert.Single(state.Hits);
        Assert.Contains("abc", terminal.Output.ToString());
        Assert.DoesNotContain("48;2;255;165;0", terminal.Output.ToString());
    }

    [Fact]
    public void StreamingWrapToggle_ReplacesRowsCachedAtThePreviousWidth() {
        using var spool = new PagerSpool();
        spool.Append("abcdefghij\nnext\nlast");
        var state = new PagerState(spool);
        state.Resize(6, 5);
        var terminal = new FakeTerminal { Width = 6, Height = 5 };
        using var frame = new PagerFrame();
        frame.Draw(state, terminal);
        Assert.Contains("fghij", terminal.Output.ToString());
        terminal.Output.Clear();
        state.Handle(Key(ConsoleKey.W, 'w'));
        frame.Draw(state, terminal);
        Assert.Contains("next", terminal.Output.ToString());
        Assert.DoesNotContain("fghij", terminal.Output.ToString());
    }

    [Fact]
    public void Reflow_PreservesMarksPreviousJumpAndSelectionAcrossInsertedNewlines() {
        PagerState state = Create(new string('x', 30) + "\nanchor\nsecond\nthird\nfourth", 7, 2);
        state.Handle(Key(ConsoleKey.D6, '6'));
        state.Handle(Key(ConsoleKey.G, 'g'));
        state.Handle(Key(ConsoleKey.M, 'm'));
        state.Handle(Key(ConsoleKey.A, 'a'));
        state.Handle(Key(ConsoleKey.V, 'v'));
        state.Handle(Key(ConsoleKey.G, 'G', shift: true));
        state.Resize(50, 2);
        state.Handle(Key(ConsoleKey.Oem7, '\''));
        state.Handle(Key(ConsoleKey.Oem7, '\''));
        Assert.Equal("anchor", Text(state));
        state.Handle(Key(ConsoleKey.Oem7, '\''));
        state.Handle(Key(ConsoleKey.Oem7, '\''));
        Assert.Equal("fourth", Text(state));
        string path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try {
            state.Handle(Key(ConsoleKey.S, 's'));
            foreach (char character in path)
                state.Handle(Key(ConsoleKey.A, character));
            state.Handle(Key(ConsoleKey.Enter));
            string[] expected = ["anchor", "second", "third", "fourth"];
            Assert.Equal(expected, File.ReadAllLines(path));
        }
        finally {
            File.Delete(path);
        }
        state.Handle(Key(ConsoleKey.Oem7, '\''));
        state.Handle(Key(ConsoleKey.A, 'a'));
        Assert.Equal("anchor", Text(state));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SectionJumps_UseRenderedMarkdownHeadings(bool streaming) {
        var view = new TextMateView(SyntaxHighlighter.Highlight("# First\n\nBody\n\n## Second\n\nMore\n\nThird\n=====", "markdown"));
        using var spool = new PagerSpool();
        spool.Append(view.Layout(40));
        var state = streaming ? new PagerState(spool) : new PagerState(view);
        state.Resize(40, 2);
        state.Handle(Key(ConsoleKey.Oem6, ']'));
        Assert.True(state.ReadLine(state.Top).IsHeading);
        Assert.Equal("Second", Text(state));
        state.Handle(Key(ConsoleKey.Oem6, ']'));
        Assert.True(state.ReadLine(state.Top).IsHeading);
        Assert.Equal("Third", Text(state));
        state.Handle(Key(ConsoleKey.Oem4, '['));
        Assert.True(state.ReadLine(state.Top).IsHeading);
        Assert.Equal("Second", Text(state));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SearchWindow_RemainsNavigableAfterUnwrapping(bool streaming) {
        string text = new string('x', 100001);
        using var spool = new PagerSpool();
        spool.Append(text);
        var state = streaming ? new PagerState(spool) : new PagerState(new TextMateView(SyntaxHighlighter.PlainText(text)));
        state.Resize(81, 6);
        state.SetQuery("x");
        state.Handle(Key(ConsoleKey.N, 'N', shift: true));
        Assert.True(state.Hits[state.SelectedHit].Line > 0);
        state.Handle(Key(ConsoleKey.W, 'w'));
        Assert.Single(state.Hits);
        Assert.Equal(100000L, state.Hits[0].Start);
        state.Handle(Key(ConsoleKey.N, 'n'));
        Assert.Equal(100000L, state.Hits[state.SelectedHit].Start);
        state.Handle(Key(ConsoleKey.N, 'n'));
        Assert.Equal(0L, state.Hits[state.SelectedHit].Start);
    }

    [Fact]
    public void Options_ApplyBeforeLayoutAndRevealAnOffscreenMatch() {
        var options = new PagingOptions { Wrap = false, PinHeader = true, Search = "NEEDLE" };
        var view = new TextMateView(SyntaxHighlighter.PlainText("header\none\ntwo\n0123456789needle\nlast"));
        var state = new PagerState(view, options);
        state.Resize(9, 3);
        Assert.Equal(5, state.LineCount);
        Assert.Equal(1, state.HeaderRows);
        Assert.Equal(3, state.Top);
        Assert.Equal(0, state.SelectedHit);
        using var buffer = new TextBufferWriter();
        PagerFrame.RenderLine(state, state.Top, buffer);
        Assert.Contains("needle", buffer.ToString());
        Assert.Contains("48;2;255;224;138", buffer.ToString());
        state.Handle(Key(ConsoleKey.W, 'w'));
        Assert.Equal(0, state.HorizontalOffset);
        Assert.Equal(6, state.LineCount);
        state.Handle(Key(ConsoleKey.P, 'p'));
        Assert.Equal(0, state.HeaderRows);
    }

    [Fact]
    public void Options_KeepMarkdownLayoutWithinTheViewport() {
        var view = new TextMateView(SyntaxHighlighter.Highlight("# Heading\n\nSome text", "markdown"));
        var state = new PagerState(view, new PagingOptions { Wrap = false });
        state.Resize(40, 8);
        state.Handle(Key(ConsoleKey.RightArrow));
        Assert.Equal(0, state.HorizontalOffset);
        Assert.Contains("Heading", state.Document.Text);
    }

    [Fact]
    public void SaveSelection_JoinsWrappedLinesAndNeverOverwritesAnExistingFile() {
        string path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try {
            PagerState state = Create("abcdef\nsecond\nthird", 5, 2);
            state.Handle(Key(ConsoleKey.V, 'v'));
            state.Handle(Key(ConsoleKey.DownArrow));
            state.Handle(Key(ConsoleKey.DownArrow));
            Save();
            Assert.Equal("abcdef" + Environment.NewLine + "seco" + Environment.NewLine, File.ReadAllText(path));
            File.WriteAllText(path, "preserve");
            Save();
            Assert.Equal("preserve", File.ReadAllText(path));

            void Save() {
                state.Handle(Key(ConsoleKey.S, 's'));
                foreach (char character in path)
                    state.Handle(Key(ConsoleKey.A, character));
                state.Handle(Key(ConsoleKey.Enter));
            }
        }
        finally {
            File.Delete(path);
        }
    }

    [Fact]
    public void Navigation_MarksSurviveReflowAndJumpsCanBeReversed() {
        PagerState state = Create();
        state.Handle(Key(ConsoleKey.D4, '4'));
        state.Handle(Key(ConsoleKey.D2, '2'));
        state.Handle(Key(ConsoleKey.G, 'g'));
        Assert.Equal(41, state.Top);
        state.Handle(Key(ConsoleKey.M, 'm'));
        state.Handle(Key(ConsoleKey.A, 'a'));
        state.Handle(Key(ConsoleKey.D5, '5'));
        state.Handle(Key(ConsoleKey.D0, '0'));
        state.Handle(Key(ConsoleKey.D5, '%', shift: true));
        Assert.Equal(49, state.Top);
        state.Resize(80, 8);
        state.Handle(Key(ConsoleKey.Oem7, '\''));
        state.Handle(Key(ConsoleKey.A, 'a'));
        Assert.Equal(41, state.Top);
        state.Handle(Key(ConsoleKey.Oem7, '\''));
        state.Handle(Key(ConsoleKey.Oem7, '\''));
        Assert.Equal(49, state.Top);
    }

    [Fact]
    public void Navigation_ClipsWholeGraphemesAndPinsFirstRow() {
        PagerState state = Create("header\nabc界defghijkl\nlast", width: 9, height: 3);
        state.Handle(Key(ConsoleKey.W, 'w'));
        state.Handle(Key(ConsoleKey.P, 'p'));
        Assert.Equal(1, state.Top);
        Assert.Equal(3, state.LineCount);
        state.Handle(Key(ConsoleKey.RightArrow));
        using var buffer = new TextBufferWriter();
        PagerFrame.RenderLine(state, 1, buffer);
        Assert.Equal("界defghi", TerminalSequence().Replace(buffer.ToString(), ""));
        state.Handle(Key(ConsoleKey.W, 'w'));
        Assert.Equal(0, state.HorizontalOffset);
        Assert.Equal(4, state.LineCount);
    }

    [Fact]
    public void Search_TimeoutInNextWindowClearsSelectionWithoutCrashing() {
        PagerState state = Create(new string('x', 100001) + "\n" + new string('a', 1000) + "!", width: 100010);
        state.Handle(Key(ConsoleKey.Oem2, '/'));
        state.Handle(Key(ConsoleKey.R, control: true));
        foreach (char character in "x|(a+)+$")
            state.Handle(Key(ConsoleKey.A, character));
        state.Handle(Key(ConsoleKey.Enter));
        Assert.True(state.HitsTruncated);
        state.Handle(Key(ConsoleKey.N, 'N', shift: true));
        Assert.Equal("Regex timed out", state.SearchError);
        Assert.Empty(state.Hits);
        Assert.Equal(-1, state.SelectedHit);
    }

    [Fact]
    public void Search_CrossesBoundedWindowsInBothDirections() {
        PagerState state = Create(new string('x', 100001), width: 100010);
        state.SetQuery("x");
        Assert.True(state.HitsTruncated);
        state.Handle(Key(ConsoleKey.N, 'N', shift: true));
        Assert.Equal(100000L, state.Hits[state.SelectedHit].Start);
        state.Handle(Key(ConsoleKey.N, 'N', shift: true));
        Assert.Equal(99999L, state.Hits[state.SelectedHit].Start);
        state.Handle(Key(ConsoleKey.N, 'n'));
        Assert.Equal(100000L, state.Hits[state.SelectedHit].Start);
        state.Handle(Key(ConsoleKey.N, 'n'));
        Assert.Equal(0L, state.Hits[state.SelectedHit].Start);
    }

    [Fact]
    public void Search_RegexSmartCaseAndHistoryAreOptIn() {
        PagerState state = Create("abc1 ABC2 ABC3");
        state.Handle(Key(ConsoleKey.Oem2, '/'));
        state.Handle(Key(ConsoleKey.R, control: true));
        state.Handle(Key(ConsoleKey.S, control: true));
        foreach (char character in "ABC[0-9]")
            state.Handle(Key(ConsoleKey.A, character));
        state.Handle(Key(ConsoleKey.Enter));
        Assert.Equal(2, state.Hits.Count);
        state.Handle(Key(ConsoleKey.Oem2, '/'));
        state.Handle(Key(ConsoleKey.U, control: true));
        state.Handle(Key(ConsoleKey.A, '['));
        state.Handle(Key(ConsoleKey.Enter));
        Assert.NotNull(state.SearchError);
        state.Handle(Key(ConsoleKey.Oem2, '/'));
        state.Handle(Key(ConsoleKey.UpArrow));
        state.Handle(Key(ConsoleKey.UpArrow));
        state.Handle(Key(ConsoleKey.Enter));
        Assert.Equal(2, state.Hits.Count);
    }

    [Fact]
    public void Spool_IndexesAndSearchesBeyondInt32Offsets() {
        using var spool = new PagerSpool();
        typeof(PagerSpool).GetField("_offset", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(spool, (long)int.MaxValue);
        spool.Append("a\nneedle", TextStyle.Plain);
        var state = new PagerState(spool);
        state.Resize(5, 3);
        state.SetQuery("needle");
        Assert.Equal((long)int.MaxValue + 2, Assert.Single(state.Hits).Start);
        Assert.Equal(2, spool.LineAt((long)int.MaxValue + 6));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Pager_ThemeBackgroundSurvivesDocumentAndSpool(bool background, bool streaming) {
        HighlightedDocument document = DocumentPresentation.Prepare(
            SyntaxHighlighter.Highlight("plain text", "plaintext", lineNumbers: true),
            new RendererOptions { Background = background });
        using var spool = new PagerSpool();
        spool.Append(document);
        var state = streaming ? new PagerState(spool) : new PagerState(new TextMateView(document));
        state.Resize(40, 6);
        var terminal = new FakeTerminal { Width = 40, Height = 6 };
        using var frame = new PagerFrame();
        frame.Draw(state, terminal);
        Assert.Contains("38;2;212;212;212", terminal.Output.ToString());
        Assert.Equal(background, terminal.Output.ToString().Contains("48;2;30;30;30", StringComparison.Ordinal));
    }

    [GeneratedRegex("\u001b\\[[0-?]*[ -/]*[@-~]")]
    private static partial Regex TerminalSequence();
    private static PagerState Create(string? source = null, int width = 40, int height = 6) {
        source ??= string.Join('\n', Enumerable.Range(1, 100).Select(index => $"line {index:000}"));
        var state = new PagerState(new TextMateView(SyntaxHighlighter.Highlight(source, "plaintext")));
        state.Resize(width, height);
        return state;
    }

    private static ConsoleKeyInfo Key(ConsoleKey key, char character = '\0', bool shift = false, bool control = false) => new(character, key, shift, false, control);

    [Fact]
    public void Navigation_RestoresOriginalBindingsAndClampsAtBothEnds() {
        PagerState state = Create();
        state.Handle(Key(ConsoleKey.DownArrow));
        Assert.Equal(1, state.Top);
        state.Handle(Key(ConsoleKey.PageDown));
        Assert.Equal(6, state.Top);
        state.Handle(Key(ConsoleKey.H, 'h'));
        Assert.Equal(1, state.Top);
        state.Handle(Key(ConsoleKey.Home));
        state.Handle(Key(ConsoleKey.UpArrow));
        Assert.Equal(0, state.Top);
        state.Handle(Key(ConsoleKey.End));
        Assert.Equal(95, state.Top);
        state.Handle(Key(ConsoleKey.PageDown));
        Assert.Equal(95, state.Top);
        state.Handle(Key(ConsoleKey.G, 'g'));
        Assert.Equal(0, state.Top);
        state.Handle(Key(ConsoleKey.G, 'G', shift: true));
        Assert.Equal(95, state.Top);
        state.Handle(Key(ConsoleKey.U, control: true));
        Assert.Equal(93, state.Top);
    }

    [Fact]
    public void Search_IndexesEveryOccurrenceAndWrapsInBothDirections() {
        PagerState state = Create("alpha ALPHA\nbeta\nalpha\nlast", height: 2);
        state.SetQuery("alpha");
        Assert.Equal(3, state.Hits.Count);
        Assert.Equal(0, state.SelectedHit);
        state.Handle(Key(ConsoleKey.N, 'n'));
        Assert.Equal(1, state.SelectedHit);
        state.Handle(Key(ConsoleKey.N, 'n'));
        Assert.Equal(2, state.SelectedHit);
        Assert.Equal(2, state.Top);
        state.Handle(Key(ConsoleKey.N, 'n'));
        Assert.Equal(0, state.SelectedHit);
        state.Handle(Key(ConsoleKey.N, 'N', shift: true));
        Assert.Equal(2, state.SelectedHit);
        state.Handle(Key(ConsoleKey.C, 'c'));
        Assert.Empty(state.Hits);
        Assert.Empty(state.Query);
        Assert.Equal(-1, state.SelectedHit);
    }

    [Fact]
    public void Search_MissesAndWhitespaceRemainLiteralWithoutStaleHits() {
        PagerState state = Create("a b\na  b\nother");
        state.SetQuery(" ");
        Assert.Equal(3, state.Hits.Count);
        state.SetQuery("missing");
        Assert.Empty(state.Hits);
        Assert.Equal(-1, state.SelectedHit);
        state.Handle(Key(ConsoleKey.N, 'N', shift: true));
        Assert.Equal(0, state.Top);
    }

    [Fact]
    public void SearchEditor_SupportsInsertionDeletionAndCancelWithoutChangingActiveQuery() {
        PagerState state = Create("alpha\nbeta");
        state.SetQuery("alpha");
        state.Handle(Key(ConsoleKey.F, control: true));
        Assert.True(state.Editing);
        state.Handle(Key(ConsoleKey.Home));
        state.Handle(Key(ConsoleKey.Delete));
        state.Handle(Key(ConsoleKey.A, 'A'));
        Assert.Equal("Alpha", state.Input.ToString());
        state.Handle(Key(ConsoleKey.Escape));
        Assert.False(state.Editing);
        Assert.Equal("alpha", state.Query);
        state.Handle(Key(ConsoleKey.Oem2, '/'));
        state.Handle(Key(ConsoleKey.U, control: true));
        foreach (char value in "beta")
            state.Handle(Key(ConsoleKey.A, value));
        state.Handle(Key(ConsoleKey.Enter));
        Assert.Equal("beta", state.Query);
        Assert.Single(state.Hits);
    }

    [Fact]
    public void SearchEditor_DeletesWholeGraphemesAndBoundsInput() {
        PagerState state = Create();
        state.Handle(Key(ConsoleKey.Oem2, '/'));
        foreach (char value in "🦊e\u0301")
            state.Handle(Key(ConsoleKey.A, value));
        state.Handle(Key(ConsoleKey.Backspace));
        Assert.Equal("🦊", state.Input.ToString());
        state.Handle(Key(ConsoleKey.Backspace));
        Assert.True(state.Input.IsEmpty);
        for (int index = 0; index < 300; index++)
            state.Handle(Key(ConsoleKey.A, 'a'));
        Assert.Equal(256, state.Input.Length);
    }

    [Fact]
    public void Resize_ReflowsFromSourceWithoutRetokenizingAndRetainsVisibleAnchor() {
        HighlightedDocument lexical = SyntaxHighlighter.Highlight(new string('x', 100) + "\nanchor unique\nlast", "plaintext");
        var state = new PagerState(new TextMateView(lexical));
        state.Resize(40, 2);
        state.Handle(Key(ConsoleKey.End));
        state.Handle(Key(ConsoleKey.UpArrow));
        Assert.Equal("anchor unique", Text(state));
        state.Resize(80, 3);
        Assert.Equal("anchor unique", Text(state));
        int version = state.Version;
        HighlightedDocument document = state.Document;
        state.Resize(80, 3);
        Assert.Equal(version, state.Version);
        Assert.Same(document, state.Document);
        Assert.Same(lexical.Source, state.Document.Source);
    }

    [Fact]
    public void Frame_HighlightsMatchesPreservesUnicodeAndEmitsNoUnchangedRows() {
        PagerState state = Create("alpha 🦊\nsecond", width: 30);
        state.SetQuery("alpha");
        var terminal = new FakeTerminal();
        using var frame = new PagerFrame();
        frame.Draw(state, terminal);
        Assert.StartsWith("\u001b[?2026h", terminal.Output.ToString());
        Assert.EndsWith("\u001b[?2026l", terminal.Output.ToString());
        Assert.Contains("48;2;255;224;138", terminal.Output.ToString());
        Assert.Contains("🦊", terminal.Output.ToString());
        Assert.DoesNotContain("\u001b[2J", terminal.Output.ToString());
        int length = terminal.Output.Length;
        frame.Draw(state, terminal);
        Assert.Equal(length, terminal.Output.Length);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(8, 3)]
    public void Frame_TinyTerminalsAndWideInputRemainUsable(int width, int height) {
        PagerState state = Create("🦊\n\nend", width, height);
        state.Handle(Key(ConsoleKey.Oem2, '/'));
        foreach (char value in "🦊🦊")
            state.Handle(Key(ConsoleKey.A, value));
        var terminal = new FakeTerminal { Width = width, Height = height };
        using var frame = new PagerFrame();
        frame.Draw(state, terminal);
        Assert.True(terminal.Flushes > 0);
        state.Handle(Key(ConsoleKey.Escape));
        Assert.False(state.Editing);
    }

    [Fact]
    public void Frame_EndsSynchronizedOutputWhenAFrameWriteFails() {
        var terminal = new FakeTerminal { FailWriteAt = 2 };
        using var frame = new PagerFrame();
        Assert.Throws<IOException>(() => frame.Draw(Create(), terminal));
        Assert.Equal("\u001b[?2026h\u001b[?2026l", terminal.Output.ToString());
        Assert.Equal(1, terminal.Flushes);
    }

    [Fact]
    public void TerminalLoop_RespondsToIdleResizeWithoutRedrawingOnIdleAndRestoresSession() {
        PagerState state = Create("first\nsecond");
        var terminal = new FakeTerminal();
        terminal.Keys.Enqueue(null);
        terminal.Keys.Enqueue(null);
        terminal.Keys.Enqueue(Key(ConsoleKey.Q, 'q'));
        terminal.OnIdle = () => {
            if (terminal.Idles == 2)
                terminal.Width = 18;
        };
        TerminalPager.Run(state, terminal);
        Assert.Equal(1, terminal.Begins);
        Assert.Equal(1, terminal.Ends);
        Assert.Equal(2, terminal.Idles);
        Assert.Equal(17, state.Width);
        Assert.True(terminal.Flushes <= 2);
    }

    [Fact]
    public void TerminalLoop_CleansUpWhenRenderingFailsOrCancellationArrives() {
        var failed = new FakeTerminal { FailWrite = true };
        Assert.Throws<IOException>(() => TerminalPager.Run(Create(), failed));
        Assert.Equal(1, failed.Ends);
        using var cancellation = new CancellationTokenSource();
        var terminal = new FakeTerminal { OnIdle = cancellation.Cancel };
        TerminalPager.Run(Create(), terminal, cancellation.Token);
        Assert.Equal(1, terminal.Ends);
        var alreadyCancelled = new FakeTerminal();
        TerminalPager.Run(Create(), alreadyCancelled, cancellation.Token);
        Assert.Equal(0, alreadyCancelled.Begins);
    }

    [Fact]
    public void Help_ScrollsIndependentlyAndClampsAfterResizing() {
        PagerState state = Create(width: 80, height: 24);
        state.Handle(Key(ConsoleKey.PageDown));
        int top = state.Top;
        state.Handle(Key(ConsoleKey.Oem2, '?'));
        for (int i = 0; i < 10; i++)
            state.Handle(Key(ConsoleKey.DownArrow));
        Assert.True(state.Help);
        Assert.Equal(PagerFrame.HelpLineCount - state.ContentRows, state.HelpTop);
        var terminal = new FakeTerminal { Width = 80, Height = 24 };
        using var frame = new PagerFrame();
        frame.Draw(state, terminal);
        Assert.Contains("save to a new file", terminal.Output.ToString());
        state.Handle(Key(ConsoleKey.UpArrow));
        Assert.Equal(PagerFrame.HelpLineCount - state.ContentRows - 1, state.HelpTop);
        state.Resize(80, 40);
        Assert.Equal(0, state.HelpTop);
        state.Handle(Key(ConsoleKey.Escape));
        Assert.False(state.Help);
        Assert.Equal(top, state.Top);
    }

    [Fact]
    public void AltGr_InsertsTextInSearchAndSaveWithoutTriggeringControlShortcuts() {
        PagerState state = Create();
        var altGr = new ConsoleKeyInfo('@', ConsoleKey.Q, false, true, true);
        state.Handle(Key(ConsoleKey.Oem2, '/'));
        state.Handle(altGr);
        Assert.Equal("@", state.Input.ToString());
        state.Handle(Key(ConsoleKey.Escape));
        state.Handle(Key(ConsoleKey.S, 's'));
        state.Handle(altGr);
        Assert.True(state.Saving);
        Assert.Equal("@", state.Input.ToString());
    }

    [Fact]
    public void HelpAndControlC_WorkWithoutCommittingSearchInput() {
        PagerState state = Create();
        state.Handle(Key(ConsoleKey.Oem2, '?', shift: true));
        Assert.True(state.Help);
        state.Handle(Key(ConsoleKey.Escape));
        Assert.False(state.Help);
        Assert.False(state.ExitRequested);
        state.Handle(Key(ConsoleKey.Oem2, '/'));
        state.Handle(Key(ConsoleKey.C, control: true));
        Assert.True(state.ExitRequested);
        Assert.Empty(state.Query);
    }

    private static string Text(PagerState state) {
        PagerLine row = state.ReadLine(state.Top);
        return row.Document.Text.Substring(row.Line.Start, row.Line.Length);
    }

    [Fact]
    public void CachedRows_KeepTheSameScreenAsFreshRenderingAcrossEvictionSearchHelpAndResize() {
        PagerState state = Create(width: 100, height: 12);
        var terminal = new FakeTerminal { Width = 100, Height = 12 };
        using var frame = new PagerFrame();
        string[] screen = new string[12];
        for (int step = 0; step < 180; step++) {
            if (step == 60)
                state.SetQuery("line");
            if (step == 100)
                state.Handle(Key(ConsoleKey.Oem2, '?'));
            if (step == 101)
                state.Handle(Key(ConsoleKey.Escape));
            if (step == 120) {
                terminal.Width = 80;
                terminal.Height = 10;
                state.Resize(80, 10);
                screen = new string[10];
            }
            if (step is < 60 or >= 121)
                state.Handle(Key(step % 2 == 0 ? ConsoleKey.PageDown : ConsoleKey.DownArrow));
            else if (step is > 60 and < 100)
                state.Handle(Key(ConsoleKey.N, 'n'));
            terminal.Output.Clear();
            frame.Draw(state, terminal);
            ApplyRows(terminal.Output.ToString(), screen);
            using var fresh = new PagerFrame();
            var expectedTerminal = new FakeTerminal { Width = terminal.Width, Height = terminal.Height };
            fresh.Draw(state, expectedTerminal);
            string[] expected = new string[screen.Length];
            ApplyRows(expectedTerminal.Output.ToString(), expected);
            Assert.Equal(expected, screen);
        }
    }

    [GeneratedRegex("\u001b\\[(?<row>[0-9]+);1H\u001b\\[0m\u001b\\[2K")]
    private static partial Regex RowPosition();

    private static void ApplyRows(string output, string[] rows) {
        MatchCollection matches = RowPosition().Matches(output);
        for (int index = 0; index < matches.Count; index++) {
            Match match = matches[index];
            int start = match.Index + match.Length;
            int end = index + 1 < matches.Count ? matches[index + 1].Index : output.Length;
            string text = output[start..end];
            if (text.EndsWith("\u001b[?2026l", StringComparison.Ordinal))
                text = text[..^8];
            rows[int.Parse(match.Groups["row"].Value, System.Globalization.CultureInfo.InvariantCulture) - 1] = text;
        }
    }

    [Fact]
    public void UnchangedViewport_UsesCachedLayoutWithoutAllocating() {
        PagerState state = Create();
        var view = new TextMateView(state.Document);
        view.Layout(39);
        for (int index = 0; index < 100; index++) {
            state.Resize(40, 6);
            view.Layout(39);
        }
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int index = 0; index < 1000; index++) {
            state.Resize(40, 6);
            view.Layout(39);
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, allocated);
    }

    [Fact]
    public void View_AutoWidthCanGrowWhileExplicitWidthRemainsConstrained() {
        HighlightedDocument document = SyntaxHighlighter.Highlight(new string('x', 100), "plaintext");
        var automatic = new TextMateView(document, new RendererOptions(Width: 40, ConstrainWidth: false));
        var fixedWidth = new TextMateView(document, new RendererOptions(Width: 40, ConstrainWidth: true));
        Assert.Equal(3, automatic.Layout(40).LineCount);
        Assert.Equal(1, automatic.Layout(120).LineCount);
        Assert.Equal(3, fixedWidth.Layout(120).LineCount);
    }

    [Fact]
    public void SearchPanel_IsAtTopAndProgressUsesTerminalPalette() {
        PagerState state = Create(width: 100, height: 24);
        state.Handle(Key(ConsoleKey.Oem2, '/'));
        var terminal = new FakeTerminal { Width = 100, Height = 24 };
        using var frame = new PagerFrame();
        frame.Draw(state, terminal);
        using var expected = new TextBufferWriter();
        VT.WriteRow(expected, 1, PanelFrame.Border(state.Width, "Search"));
        Assert.Contains(expected.ToString(), terminal.Output.ToString());
        Assert.Contains("\u001b[92m", terminal.Output.ToString());
        Assert.DoesNotContain("\u001b[38;2;0;255;0m", terminal.Output.ToString());
        string output = terminal.Output.ToString();
        int body = output.IndexOf("\u001b[4;1H", StringComparison.Ordinal);
        int next = output.IndexOf("\u001b[5;1H", StringComparison.Ordinal);
        Assert.True(body >= 0 && next > body);
        Assert.StartsWith("line 001", VT.Parse(output[body..next]).Text);
    }

    [Fact]
    public void RichFooterAndSearchPanel_KeepRoundedBordersInsideViewportWithWideInput() {
        PagerState state = Create(width: 100, height: 24);
        state.Handle(Key(ConsoleKey.Oem2, '/'));
        foreach (char value in new string('界', 100))
            state.Handle(Key(ConsoleKey.A, value));
        state.Handle(Key(ConsoleKey.Home));
        var terminal = new FakeTerminal { Width = 100, Height = 24 };
        using var frame = new PagerFrame();
        frame.Draw(state, terminal);
        string plain = TerminalSequence().Replace(terminal.Output.ToString(), match => match.Value.EndsWith('H') ? "\n" : string.Empty);
        string[] panelRows = [.. plain.Split('\n', StringSplitOptions.RemoveEmptyEntries).Where(row => row.StartsWith('│') || row.StartsWith('╭') || row.StartsWith('╰'))];
        Assert.Equal(6, panelRows.Length);
        Assert.All(panelRows, row => Assert.Equal(99, TerminalCells.Measure(row)));
        Assert.Contains("Search", panelRows[0]);
        Assert.StartsWith("╭", panelRows[3]);
        Assert.Contains("1-", panelRows[4]);
        Assert.EndsWith("╯", panelRows[5]);
    }

    [Fact]
    public void SixelImages_DrawWholeAndSkipTheirInteriorWhenScrolling() {
        string payload = VT.SixelStart + "\"1;1;6;8#1;2;100;0;0!6~" + VT.StringTerminator;
        using var builder = new PresentedTextBuilder();
        builder.Append("head\n", TextStyle.Plain);
        builder.AddImage(builder.Length, new TerminalImage(3, 2, payload.AsMemory()));
        builder.Append("▀▀▀\n▀▀▀\nafter\n1\n2\n3\n4\n5\n6", TextStyle.Plain);
        HighlightedDocument document = builder.Build(SyntaxHighlighter.PlainText(string.Empty));
        Assert.Equal(new TextBounds(0, 1, 3, 2), document.GetImageBounds(0));
        var state = new PagerState(new TextMateView(document)) { KeepImagesWhole = true };
        state.Resize(12, 6);
        var terminal = new FakeTerminal { Width = 12, Height = 6, Graphics = new(true, 2, 4) };
        using var frame = new PagerFrame();
        frame.Draw(state, terminal);
        Assert.Contains(payload, terminal.Output.ToString());
        state.Handle(Key(ConsoleKey.DownArrow));
        state.Handle(Key(ConsoleKey.DownArrow));
        Assert.Equal(3, state.Top);
        terminal.Output.Clear();
        frame.Draw(state, terminal);
        Assert.DoesNotContain(VT.SixelStart, terminal.Output.ToString());
        Assert.DoesNotContain("▀▀▀", VT.Parse(terminal.Output.ToString()).Text);
        state.Handle(Key(ConsoleKey.UpArrow));
        Assert.Equal(1, state.Top);
        terminal.Output.Clear();
        frame.Draw(state, terminal);
        Assert.Contains(payload, terminal.Output.ToString());
        HighlightedDocument composed = document.AsContent().Panel("image").Layout(16);
        Assert.Single(composed.Images.ToArray());
        Assert.Equal(2, composed.GetImageBounds(0).Column);
    }

    [Fact]
    public void WholeImageScrolling_KeepsTheFinalRowsReachableWithoutEnteringAnImage() {
        using var builder = new PresentedTextBuilder();
        builder.Append("head\n", TextStyle.Plain);
        builder.AddImage(builder.Length, new TerminalImage(1, 5, VT.SixelStart.AsMemory()));
        builder.Append("▀\n▀\n▀\n▀\n▀\na\nb\nc\nd\ne\nf", TextStyle.Plain);
        HighlightedDocument document = builder.Build(SyntaxHighlighter.PlainText(string.Empty));
        var state = new PagerState(new TextMateView(document)) { KeepImagesWhole = true };
        state.Resize(20, 11);
        state.Handle(Key(ConsoleKey.DownArrow));
        Assert.Equal(1, state.Top);
        state.Handle(Key(ConsoleKey.DownArrow));
        Assert.Equal(6, state.Top);
        state.Handle(Key(ConsoleKey.DownArrow));
        Assert.Equal(7, state.Top);
        state.Handle(Key(ConsoleKey.UpArrow));
        Assert.Equal(6, state.Top);
        state.Handle(Key(ConsoleKey.UpArrow));
        Assert.Equal(1, state.Top);
        state.Handle(Key(ConsoleKey.End));
        Assert.Equal(6, state.Top);
        Assert.True(state.Top + state.ContentRows >= state.LineCount);
    }

    [Fact]
    public void SixelImages_SuppressAllSideBySideCellFallbacks() {
        string payload = VT.SixelStart + "~" + VT.StringTerminator;
        using var builder = new PresentedTextBuilder();
        builder.AddImage(0, new TerminalImage(1, 2, payload.AsMemory()));
        builder.AddImage(3, new TerminalImage(1, 2, payload.AsMemory()));
        builder.Append("▀  ▀\n▀  ▀\ntail", TextStyle.Plain);
        var state = new PagerState(new TextMateView(builder.Build(SyntaxHighlighter.PlainText(string.Empty)))) {
            KeepImagesWhole = true
        };
        state.Resize(12, 6);
        var terminal = new FakeTerminal { Width = 12, Height = 6, Graphics = new(true, 2, 4) };
        using var frame = new PagerFrame();
        frame.Draw(state, terminal);
        Assert.DoesNotContain('▀', terminal.Output.ToString());
        Assert.Equal(2, terminal.Output.ToString().Split(payload, StringSplitOptions.None).Length - 1);
    }

    private sealed class FakeTerminal : IPagerTerminal {
        public TerminalGraphics Graphics { get; set; }
        public int Width { get; set; } = 30;
        public int Height { get; set; } = 6;
        internal Queue<ConsoleKeyInfo?> Keys { get; } = new();
        internal StringBuilder Output { get; } = new();
        internal int Begins;
        internal int Ends;
        internal int Flushes;
        internal int Idles;
        internal bool FailWrite;
        internal int FailWriteAt;
        private int _writes;
        internal Action? OnIdle;
        public void Begin() => Begins++;
        public void End() => Ends++;
        public void Write(ReadOnlySpan<char> text) {
            if (FailWrite || ++_writes == FailWriteAt)
                throw new IOException("Simulated terminal failure");
            Output.Append(text);
        }
        public void Flush() => Flushes++;
        public void Idle() {
            Idles++;
            OnIdle?.Invoke();
        }
        public bool TryReadKey(out ConsoleKeyInfo key) {
            ConsoleKeyInfo? value = Keys.Count > 0 ? Keys.Dequeue() : null;
            key = value ?? default;
            return value.HasValue;
        }
    }
}
