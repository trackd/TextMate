namespace PSTextMate.Rendering;

/// <summary>Owns pooled scratch until disposal; every built document owns independent immutable storage.</summary>
internal sealed class PresentedTextBuilder : IDisposable {
    private List<PlacedImage>? _images;
    internal void AddImage(int offset, TerminalImage image, bool syntheticRows = false) {
        ObjectDisposedException.ThrowIf(_disposed, this);
        (_images ??= []).Add(new(offset, image) { HasSyntheticRows = syntheticRows });
    }
    internal static readonly TextStyle Plain = new(-1, -1, TextDecoration.None);
    private readonly TextBufferWriter _text = new();
    private const int MaximumPooledRanges = 65536;
    private StyledRange[] _ranges = [];
    private int _rangeCount;
    private bool _disposed;
    private bool _skipLineFeed;
    internal int SourcePosition { get; set; }
    internal int Length => _text.Length;
    internal int LineCount { get; private set; } = 1;

    internal const int TabSize = 4;
    // Start of the current output line, and the cell column known at _columnAt (both indexes into _text).
    private int _lineStart;
    private int _columnAt;
    private int _column;

    internal void Append(ReadOnlySpan<char> text, TextStyle style) {
        int start = _text.Length;
        if (!_skipLineFeed && text.IndexOfAny('\r', '\t') < 0 && !TerminalText.HasControls(text)) {
            _text.Write(text);
            int lines = text.Count('\n');
            if (lines != 0) {
                LineCount += lines;
                _lineStart = start + text.LastIndexOf('\n') + 1;
            }
            AddRange(start, text.Length, style);
            return;
        }
        foreach (char character in text) {
            if (_skipLineFeed && character == '\n') {
                _skipLineFeed = false;
                continue;
            }
            _skipLineFeed = false;
            if (character == '\r') {
                _text.Write('\n');
                LineCount++;
                _lineStart = _text.Length;
                _skipLineFeed = true;
            }
            else if (character == '\t') {
                // Tab stops are columns, as in an editor: a tab after "ab" advances two cells, not four.
                WriteRepeated(' ', TabSize - (CurrentColumn() % TabSize));
            }
            else if (character != '\n' && char.IsControl(character)) {
                _text.Write(TerminalText.Visible(character));
            }
            else {
                _text.Write(character);
                if (character == '\n') {
                    LineCount++;
                    _lineStart = _text.Length;
                }
            }
        }
        AddRange(start, _text.Length - start, style);
    }

    /// <summary>Cells on the current output line, measured incrementally from the last known column.</summary>
    private int CurrentColumn() {
        if (_columnAt < _lineStart) {
            _columnAt = _lineStart;
            _column = 0;
        }
        int length = _text.Length - _columnAt;
        if (length > 0) {
            _column += TerminalCells.Measure(_text.WrittenSpan.Slice(_columnAt, length));
            _columnAt = _text.Length;
        }
        return _column;
    }

    // Layout padding and borders are printable characters and need no control normalization.
    internal void AppendRepeated(char character, int count, TextStyle style) {
        if (count <= 0)
            return;
        int start = _text.Length;
        _skipLineFeed = false;
        WriteRepeated(character, count);
        AddRange(start, count, style);
    }

    private void WriteRepeated(char character, int count) {
        _text.GetSpan(count)[..count].Fill(character);
        _text.Advance(count);
    }

    private void AddRange(int start, int length, TextStyle style) {
        if (length == 0)
            return;
        if (_rangeCount > 0 && _ranges[_rangeCount - 1].Style == style && _ranges[_rangeCount - 1].Start + _ranges[_rangeCount - 1].Length == start) {
            StyledRange previous = _ranges[_rangeCount - 1];
            _ranges[_rangeCount - 1] = previous with { Length = previous.Length + length };
        }
        else {
            if (_rangeCount == _ranges.Length) {
                int capacity = Math.Max(16, checked(_rangeCount * 2));
                // Oversized style buffers are temporary allocations, not retained in the shared pool.
                StyledRange[] replacement = capacity <= MaximumPooledRanges
                    ? ArrayPool<StyledRange>.Shared.Rent(capacity) : new StyledRange[capacity];
                _ranges.AsSpan(0, _rangeCount).CopyTo(replacement);
                ReturnRanges();
                _ranges = replacement;
            }
            _ranges[_rangeCount++] = new(start, length, style);
        }
    }

    private void ReturnRanges() {
        if (_ranges.Length is > 0 and <= MaximumPooledRanges)
            ArrayPool<StyledRange>.Shared.Return(_ranges, clearArray: true);
    }

    public void Dispose() {
        if (_disposed)
            return;
        _disposed = true;
        _text.Dispose();
        ReturnRanges();
        _ranges = [];
        _rangeCount = 0;
        _images = null;
    }

    internal void Append(HighlightedDocument document) {
        foreach (PlacedImage image in document.Images.Span)
            AddImage(_text.Length + image.Start, image.Image, image.HasSyntheticRows);
        int cursor = 0;
        foreach (StyledRange range in document.Ranges.Span) {
            Append(document.Text.AsSpan(cursor, range.Start - cursor), Plain);
            Append(document.Text.AsSpan(range.Start, range.Length), range.Style);
            cursor = range.Start + range.Length;
        }
        Append(document.Text.AsSpan(cursor), Plain);
    }

    internal void AppendSlice(HighlightedDocument document, int start, int length, bool preserveSyntheticRows = true) {
        foreach (PlacedImage image in document.Images.Span) {
            if (image.Start >= start && (image.Start < start + length || (length == 0 && image.Start == start)))
                AddImage(_text.Length + image.Start - start, image.Image, preserveSyntheticRows && image.HasSyntheticRows);
        }
        int cursor = start;
        int end = start + length;
        ReadOnlySpan<StyledRange> ranges = document.Ranges.Span;
        int low = 0, high = ranges.Length;
        while (low < high) {
            int middle = low + ((high - low) / 2);
            if (ranges[middle].Start + ranges[middle].Length <= start)
                low = middle + 1;
            else
                high = middle;
        }
        for (int index = low; index < ranges.Length; index++) {
            StyledRange range = ranges[index];
            if (range.Start >= end)
                break;
            int from = Math.Max(cursor, range.Start);
            int to = Math.Min(end, range.Start + range.Length);
            if (from > cursor)
                Append(document.Text.AsSpan(cursor, from - cursor), Plain);
            if (to > from)
                Append(document.Text.AsSpan(from, to - from), range.Style);
            cursor = to;
        }
        if (cursor < end)
            Append(document.Text.AsSpan(cursor, end - cursor), Plain);
    }

    internal void NewLine() => Append("\n", Plain);

    internal HighlightedDocument Build(HighlightedDocument original) => Build(original, null);

    /// <param name="lineNumbers">Source line number per built line; negative marks a heading and 0 marks a continuation.</param>
    internal HighlightedDocument Build(HighlightedDocument original, int[]? lineNumbers) {
        ObjectDisposedException.ThrowIf(_disposed, this);
        string text = _text.ToString();
        var lines = new HighlightedLine[LineCount];
        int lineIndex = 0;
        // A style run may cross line breaks. Count its nonempty pieces so the immutable result
        // needs one exact array, rather than a second growing list followed by an array copy.
        int rangeCount = 0;
        foreach (StyledRange range in _ranges.AsSpan(0, _rangeCount)) {
            ReadOnlySpan<char> run = text.AsSpan(range.Start, range.Length);
            while (!run.IsEmpty) {
                int separator = run.IndexOfAny('\r', '\n');
                if (separator != 0)
                    rangeCount++;
                if (separator < 0)
                    break;
                run = run[(separator + 1)..];
            }
        }
        StyledRange[] ranges = rangeCount == 0 ? [] : new StyledRange[rangeCount];
        int outputRange = 0;
        int start = 0;
        int rangeIndex = 0;
        while (start <= text.Length) {
            int length = text.AsSpan(start).IndexOfAny('\r', '\n');
            if (length < 0)
                length = text.Length - start;
            int end = start + length;
            int first = outputRange;
            while (rangeIndex < _rangeCount && _ranges[rangeIndex].Start < end) {
                StyledRange range = _ranges[rangeIndex];
                int from = Math.Max(start, range.Start);
                int to = Math.Min(end, range.Start + range.Length);
                if (to > from)
                    ranges[outputRange++] = new(from, to - from, range.Style);
                if (range.Start + range.Length > end)
                    break;
                rangeIndex++;
            }
            lines[lineIndex++] = new(start, length, first, outputRange - first);
            if (end == text.Length)
                break;
            start = end + (text[end] == '\r' && end + 1 < text.Length && text[end + 1] == '\n' ? 2 : 1);
            while (rangeIndex < _rangeCount && _ranges[rangeIndex].Start + _ranges[rangeIndex].Length <= start)
                rangeIndex++;
        }
        return original.WithPresentation(text, ranges, lines, _images?.ToArray(),
            lineNumbers?.Length == lines.Length ? lineNumbers : null);
    }
}
