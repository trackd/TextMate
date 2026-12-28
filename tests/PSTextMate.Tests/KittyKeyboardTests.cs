using Xunit;

namespace PSTextMate.Tests;

public sealed class KittyKeyboardTests {
    [Theory]
    [InlineData("\u001b[27u", ConsoleKey.Escape, ConsoleModifiers.None)]
    [InlineData("\u001bq", ConsoleKey.Q, ConsoleModifiers.Alt)]
    [InlineData("\u001b[102;5u", ConsoleKey.F, ConsoleModifiers.Control)]
    [InlineData("\u001b[99;5u", ConsoleKey.C, ConsoleModifiers.Control)]
    [InlineData("\u001b[1;5A", ConsoleKey.UpArrow, ConsoleModifiers.Control)]
    [InlineData("\u001b[6;1:2~", ConsoleKey.PageDown, ConsoleModifiers.None)]
    [InlineData("\u001b[57421u", ConsoleKey.PageUp, ConsoleModifiers.None)]
    [InlineData("\u001b[57414u", ConsoleKey.Enter, ConsoleModifiers.None)]
    [InlineData("\u001b[3~", ConsoleKey.Delete, ConsoleModifiers.None)]
    [InlineData("\u001bOD", ConsoleKey.LeftArrow, ConsoleModifiers.None)]
    public void Navigation_RecognizesKittyAndLegacyKeys(string input, ConsoleKey expected, ConsoleModifiers modifiers) {
        var decoder = new VtKeyboardDecoder();
        int index = 0;
        Assert.True(decoder.TryRead(() => index < input.Length ? input[index++] : null, out var key));
        Assert.Equal(expected, key.Key);
        Assert.Equal(modifiers, key.Modifiers);
    }

    [Fact]
    public void FragmentedInput_IgnoresReleasesAndReportsOnlyCompleteKeys() {
        var decoder = new VtKeyboardDecoder();
        var input = new Queue<char>("\u001b[113;1:3u\u001b[1;1:3B\u001b[?1u\u001b[103:");
        char? Read() => input.TryDequeue(out char value) ? value : null;
        Assert.False(decoder.TryRead(Read, out _));
        foreach (char value in "71;2u")
            input.Enqueue(value);
        Assert.True(decoder.TryRead(Read, out var key));
        Assert.Equal('G', key.KeyChar);
        Assert.Equal(ConsoleModifiers.Shift, key.Modifiers);
        Assert.False(decoder.TryRead(Read, out _));
    }

    [Fact]
    public void Search_AcceptsAssociatedUnicodeTextAndLegacyInput() {
        var decoder = new VtKeyboardDecoder();
        var state = new PagerState(new TextMateView(SyntaxHighlighter.Highlight("a\nå🦊", "plaintext")));
        state.Resize(40, 8);
        var input = new Queue<char>("\u001b[102;5u\u001b[0;;229:129418u\r");
        while (decoder.TryRead(() => input.TryDequeue(out char value) ? value : null, out var key))
            state.Handle(key);
        Assert.Equal("å🦊", state.Query);
        Assert.Single(state.Hits);
    }

    [Fact]
    public void ControlShortcuts_DoNotTriggerCharacterBindingsOrInsertText() {
        var state = new PagerState(new TextMateView(SyntaxHighlighter.PlainText("first\nsecond")));
        state.Resize(40, 8);
        var decoder = new VtKeyboardDecoder();
        void Send(string sequence) {
            int index = 0;
            while (decoder.TryRead(() => index < sequence.Length ? sequence[index++] : null, out var key))
                state.Handle(key);
        }

        Send("\u001b[115;5u\u001b[112;5u\u001b[119;5u");
        Assert.False(state.Editing);
        Assert.False(state.PinnedHeader);
        Assert.Equal(0, state.HorizontalOffset);
        Send("\u001b[102;5u\u001b[102;5u");
        Assert.True(state.Editing);
        Assert.True(state.Input.IsEmpty);
        Send("\u001b[27us\u001b[115;5u");
        Assert.True(state.Saving);
        Assert.True(state.Input.IsEmpty);
    }

    [Fact]
    public void KeyboardMode_IsScopedToTheAlternateScreen() {
        using var writer = new StringWriter();
        VT.EnterPager(writer, kittyKeyboard: true);
        VT.LeavePager(writer, cursorVisible: true, kittyKeyboard: true);
        string output = writer.ToString();
        Assert.Contains("\u001b[?1049h\u001b[>1u", output);
        Assert.Contains("\u001b[<u\u001b[?1049l", output);
    }
}
