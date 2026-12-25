namespace PSTextMate.Pager;

internal sealed partial class PagerState {
    private Dictionary<char, long>? _marks;
    private long? _previous;
    private char _markCommand;
    private int _count;
    private bool _unwrapped = options?.Wrap == false && (view is not TextMateView textView || textView.CanUnwrap);
    private long? _selection;
    internal bool Saving { get; private set; }
    internal string? Notice { get; private set; }
    private int SelectionStart => _selection is long start ? LineAt(start) : Top;
    private int SelectionEnd => _selection.HasValue ? Top : Math.Min(LineCount - 1, Top + BodyRows - 1);
    internal int HorizontalOffset { get; private set; }
    internal bool PinnedHeader { get; private set; } = options?.PinHeader == true;
    internal int HeaderRows => PinnedHeader && ContentRows > 1 && ImageCount == 0 ? 1 : 0;
    internal int BodyRows => Math.Max(1, ContentRows - HeaderRows);
    private int LayoutWidth => _unwrapped ? int.MaxValue : Math.Max(1, Width);

    internal bool FitsWidth() {
        if (!_unwrapped)
            return true;
        for (int index = 0; index < LineCount; index++) {
            PagerLine row = ReadLine(index);
            int gutter = row.LineNumberTotal > 0 ? LineNumberGutter.Width(row.LineNumberTotal) : 0;
            if (TerminalCells.Measure(row.Document.Text.AsSpan(row.Line.Start, row.Line.Length)) > Width - gutter)
                return false;
        }
        return true;
    }

    private long Position(int line) {
        if (LineCount == 0)
            return 0;
        PagerLine row = ReadLine(Math.Clamp(line, 0, LineCount - 1));
        return row.Offset + row.Line.Start;
    }

    // Wrapped rows add presentation-only newlines. Keep the logical line and the
    // character position within it when the document gets a different layout.
    private long RemapPosition(HighlightedDocument previous, long offset) {
        int logicalLine = 0;
        int column = 0;
        for (int index = 0; index < previous.LineCount; index++) {
            HighlightedLine line = previous.Lines.Span[index];
            if (previous.GetLineNumber(index) != 0) {
                logicalLine++;
                column = 0;
            }
            if (offset <= line.Start + line.Length) {
                column += (int)Math.Max(0, offset - line.Start);
                break;
            }
            column += line.Length;
        }
        for (int index = 0; index < Document.LineCount; index++) {
            if (Document.GetLineNumber(index) != 0)
                logicalLine--;
            if (logicalLine > 0)
                continue;
            HighlightedLine line = Document.Lines.Span[index];
            bool continues = index + 1 < Document.LineCount && Document.GetLineNumber(index + 1) == 0;
            if (!continues || column < line.Length)
                return line.Start + Math.Min(column, line.Length);
            column -= line.Length;
        }
        return Document.Lines.Span[^1].Start;
    }

    private void RemapNavigation(HighlightedDocument previous) {
        if (_marks is not null) {
            foreach (char name in _marks.Keys)
                _marks[name] = RemapPosition(previous, _marks[name]);
        }
        if (_previous is long prior)
            _previous = RemapPosition(previous, prior);
        if (_selection is long start)
            _selection = RemapPosition(previous, start);
        if (_windowStart != 0)
            _windowStart = RemapPosition(previous, _windowStart);
    }

    private void Jump(int line) {
        _previous = Position(Top);
        Top = line;
        Follow = false;
        ClampTop();
        Version++;
    }

    private bool Navigate(ConsoleKeyInfo key) {
        char character = key.KeyChar;
        if (Notice is not null) {
            Notice = null;
            Version++;
        }
        if (_markCommand != 0) {
            char command = _markCommand;
            _markCommand = default;
            if (character == '\'' && command == '\'' && _previous is long previous)
                Jump(LineAt(previous));
            else if (char.IsAsciiLetter(character)) {
                if (command == 'm')
                    (_marks ??= [])[character] = Position(Top);
                else if (_marks?.TryGetValue(character, out long mark) == true)
                    Jump(LineAt(mark));
            }
            else if (key.Key is ConsoleKey.Q or ConsoleKey.Escape)
                return false;
            return true;
        }
        if (char.IsAsciiDigit(character)) {
            _count = (int)Math.Min(int.MaxValue, (long)_count * 10 + character - '0');
            return true;
        }
        int count = _count;
        _count = 0;
        if (count > 0 && character is 'g' or 'G' or '%') {
            Jump(character == '%' ? (int)((long)Math.Max(0, LineCount - 1) * Math.Min(100, count) / 100) : count - 1);
            return true;
        }
        if (character is 'm' or '\'') {
            _markCommand = character;
            return true;
        }
        if (character == 'v') {
            _selection = _selection is null ? Position(Top) : null;
            Notice = _selection is null ? "Selection cleared" : $"Selected from row {Top + 1}";
            Version++;
            return true;
        }
        if (character == 's' && LineCount > 0) {
            Follow = false;
            Editing = Saving = true;
            InputCursor = _inputLength = 0;
            Version++;
            return true;
        }
        if (character is '[' or ']') {
            int step = character == '[' ? -1 : 1;
            for (int index = Top + step; index >= 0 && index < LineCount; index += step) {
                PagerLine row = ReadLine(index);
                if (row.LineNumber == 0)
                    continue;
                ReadOnlySpan<char> text = row.Document.Text.AsSpan(row.Line.Start, row.Line.Length);
                if (row.IsHeading || text.StartsWith("diff --git ") || text.StartsWith("@@ ") || text.StartsWith("# ")
                    || (text.StartsWith("##") && text.TrimStart('#').StartsWith(" "))) {
                    Jump(index);
                    break;
                }
            }
            return true;
        }
        if (character == 'p' && ImageCount == 0) {
            PinnedHeader = !PinnedHeader;
            ClampTop();
            Version++;
            return true;
        }
        if (character == 'w' && ImageCount == 0 && (view is not TextMateView textView || textView.CanUnwrap)) {
            _unwrapped = !_unwrapped;
            HorizontalOffset = 0;
            Resize(_width, Height, reflow: true);
            return true;
        }
        if (_unwrapped && key.Key is ConsoleKey.LeftArrow or ConsoleKey.RightArrow) {
            int step = Math.Max(1, Width / 2);
            HorizontalOffset = key.Key == ConsoleKey.LeftArrow
                ? Math.Max(0, HorizontalOffset - step)
                : (int)Math.Min(int.MaxValue, (long)HorizontalOffset + step);
            Version++;
            return true;
        }
        return false;
    }

    private void SaveSelection() {
        string path = new(Input);
        if (!Path.IsPathFullyQualified(path)) {
            Notice = "Enter an absolute path";
            return;
        }
        int start = SelectionStart;
        int end = SelectionEnd;
        int first = Math.Min(start, end);
        int last = Math.Max(start, end);
        try {
            using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            using var writer = new StreamWriter(file);
            for (int index = first; index <= last; index++) {
                PagerLine row = ReadLine(index);
                if (index > first && row.LineNumber != 0)
                    writer.WriteLine();
                writer.Write(row.Document.Text.AsSpan(row.Line.Start, row.Line.Length));
            }
            writer.WriteLine();
            Notice = $"Saved rows {first + 1}–{last + 1}";
            _selection = null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) {
            Notice = error.Message;
        }
    }
}
