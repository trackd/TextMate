namespace PSTextMate.Pager;

internal readonly record struct PagerHit(int Line, long Start, int Length);

/// <summary>Terminal-independent pager navigation, bounded editing and indexed literal search.</summary>
internal sealed partial class PagerState(ITextRenderable view, PagingOptions? options = null) {
    private readonly IPagerSource? _source;
    private int _sourceVersion = -1;
    private int _indexedLines;
    internal bool HitsTruncated { get; private set; }
    internal PagerState(IPagerSource source, PagingOptions? options = null) : this(new TextMateView(SyntaxHighlighter.PlainText(string.Empty)), options) {
        _source = source;
    }
    internal int LineCount => _source?.LineCount ?? Document.LineCount;
    internal bool IsStreaming => _source is not null && !_source.IsComplete;
    internal bool Follow { get; private set; } = options?.Follow == true;
    internal bool KeepImagesWhole { get; set; }
    internal bool KittyUnicodePlaceholders { get; set; }
    internal bool PlainText { get; init; }
    internal int ImageCount => _source?.ImageCount ?? Document?.Images.Length ?? 0;
    internal TextBounds GetImageBounds(int index) => _source?.GetImageBounds(index) ?? Document.GetImageBounds(index);
    internal TerminalImage ReadImage(int index) => _source?.ReadImage(index) ?? Document.Images.Span[index].Image;
    private int _lastTop;
    internal PagerLine ReadLine(int index) => _source?.ReadLine(index) ?? new(Document, Document.Lines.Span[index], 0,
        Document.GetLineNumber(index), Document.ShowLineNumbers ? Document.LineNumberTotal : 0, IsHeading: Document.IsHeading(index));
    internal void RefreshSource() {
        if (_source is null || _sourceVersion == _source.Version)
            return;
        _sourceVersion = _source.Version;
        LineNumberDigits = LineNumberGutter.Digits(Math.Max(1, LineCount));
        IndexSearch(_indexedLines);
        ApplyInitialPosition();
        ClampTop();
        Version++;
    }
    private readonly List<PagerHit> _hits = [];
    internal const int MaxQueryLength = 256;
    private readonly char[] _input = new char[MaxQueryLength];
    private bool _selectFirstMatch = !string.IsNullOrEmpty(options?.Search) && options?.Follow != true;
    private int _inputLength;
    private int _width;

    internal HighlightedDocument Document { get; private set; } = null!;
    internal int Top { get; private set; }
    internal int Width => Math.Max(0, _width - 1);
    internal int Height { get; private set; }
    internal int LineNumberDigits { get; private set; } = 1;
    internal int FooterRows => Height >= 4 && Width >= 64 + (LineNumberDigits * 3) ? 3 : 1;
    internal int SearchRows => Editing && Height >= 7 ? 3 : 0;
    internal int ContentRows => Math.Max(0, Height - FooterRows - SearchRows);
    internal int Version { get; private set; }
    internal int LayoutVersion { get; private set; }
    internal int HitSetVersion { get; private set; }
    internal int SelectionVersion { get; private set; }
    internal bool ExitRequested { get; private set; }
    internal bool Interrupted { get; private set; }
    internal bool Editing { get; private set; }
    internal bool Help { get; private set; }
    internal int HelpTop { get; private set; }
    private int LastHelpRow => Math.Max(0, PagerFrame.HelpLineCount - ContentRows);
    internal string Query { get; private set; } = options?.Search ?? string.Empty;
    internal int SelectedHit { get; private set; } = -1;
    internal IReadOnlyList<PagerHit> Hits => _hits;
    internal ReadOnlySpan<char> Input => _input.AsSpan(0, _inputLength);
    internal int InputCursor { get; private set; }

    internal void Resize(int width, int height, bool reflow = false) {
        width = Math.Max(1, width);
        height = Math.Max(1, height);
        if (!reflow && width == _width && height == Height)
            return;
        if (_source is not null) {
            long anchor = Position(Top);
            bool changedWidth = reflow || _width != width;
            _width = width;
            Height = height;
            HelpTop = Math.Min(HelpTop, LastHelpRow);
            Document ??= SyntaxHighlighter.PlainText(string.Empty);
            _source.SetWidth(LayoutWidth);
            if (changedWidth) {
                LayoutVersion++;
                _indexedLines = 0;
                _sourceVersion = -1;
                LocateWindow();
            }
            Top = _source.LineAt(anchor);
            RefreshSource();
            ClampTop();
            Version++;
            return;
        }
        HighlightedDocument? previous = Document;
        int oldStart = previous is null ? 0 : previous.Lines.Span[Top].Start;
        bool widthChanged = reflow || _width != width;
        _width = width;
        Height = height;
        HelpTop = Math.Min(HelpTop, LastHelpRow);
        if (widthChanged || previous is null || view is TextMateView) {
            Document = view is TextMateView textView
                ? textView.Layout(LayoutWidth, Math.Max(1, Height - FooterRows - (Height >= 7 ? 3 : 0)))
                : view.Layout(LayoutWidth);
            if (previous is null) {
                if (Query.Length != 0)
                    IndexSearch();
                ApplyInitialPosition();
            }
            else if (!ReferenceEquals(previous, Document)) {
                RemapNavigation(previous);
                LocateWindow();
                HighlightedLine oldLine = previous.Lines.Span[Top];
                int length = TerminalCells.Fit(previous.Text.AsSpan(oldLine.Start, oldLine.Length), 12);
                ReadOnlySpan<char> anchor = previous.Text.AsSpan(oldLine.Start, length);
                int target = (int)((long)oldStart * Document.Text.Length / Math.Max(1, previous.Text.Length));
                int closest = -1;
                int cursor = 0;
                while (!anchor.IsEmpty && cursor <= Document.Text.Length - anchor.Length) {
                    int match = Document.Text.AsSpan(cursor).IndexOf(anchor, StringComparison.Ordinal);
                    if (match < 0)
                        break;
                    int offset = cursor + match;
                    if (closest < 0 || Math.Abs(offset - target) < Math.Abs(closest - target))
                        closest = offset;
                    cursor = offset + Math.Max(1, anchor.Length);
                }
                Top = LineAt(closest >= 0 ? closest : RemapPosition(previous, oldStart));
                IndexSearch();
            }
        }
        LineNumberDigits = LineNumberGutter.Digits(LineCount);
        ClampTop();
        Version++;
    }

    private void ApplyInitialPosition() {
        if (Follow)
            Top = LineCount;
        else if (_selectFirstMatch && _hits.Count != 0) {
            _selectFirstMatch = false;
            SelectMatch(0);
        }
    }

    internal int LineAt(long offset) {
        if (_source is not null)
            return _source.LineAt(offset);
        ReadOnlySpan<HighlightedLine> lines = Document.Lines.Span;
        int low = 0;
        int high = lines.Length;
        while (low + 1 < high) {
            int middle = low + ((high - low) / 2);
            if (lines[middle].Start <= offset)
                low = middle;
            else
                high = middle;
        }
        return low;
    }

    internal void Handle(ConsoleKeyInfo key) {
        _selectFirstMatch = false;
        // AltGr produces text with Ctrl+Alt on Windows. Do not interpret its physical key as a shortcut.
        const ConsoleModifiers AltGr = ConsoleModifiers.Control | ConsoleModifiers.Alt;
        if ((key.Modifiers & AltGr) == AltGr && !char.IsControl(key.KeyChar))
            key = new ConsoleKeyInfo(key.KeyChar, default, false, false, false);
        bool control = (key.Modifiers & ConsoleModifiers.Control) != 0;
        if (control && key.Key == ConsoleKey.C) {
            Interrupted = true;
            ExitRequested = true;
            return;
        }
        if (control && !Editing && key.Key is not (ConsoleKey.F or ConsoleKey.B or ConsoleKey.D or ConsoleKey.U))
            return;
        if (Editing) {
            Edit(key);
            return;
        }
        if (Help) {
            if (key.Key is ConsoleKey.UpArrow or ConsoleKey.DownArrow) {
                HelpTop = Math.Clamp(HelpTop + (key.Key == ConsoleKey.UpArrow ? -1 : 1), 0, LastHelpRow);
                Version++;
                return;
            }
            Help = false;
            Version++;
            if (key.Key is ConsoleKey.Q)
                ExitRequested = true;
            return;
        }
        if (key.KeyChar == '/' || (control && key.Key is ConsoleKey.F or ConsoleKey.B)) {
            Follow = false;
            Editing = true;
            _savedBackward = _backward;
            _savedRegex = _useRegex;
            _savedSmartCase = _smartCase;
            _backward = control && key.Key == ConsoleKey.B;
            _historyIndex = _history.Count;
            _inputLength = Math.Min(Query.Length, _input.Length);
            Query.AsSpan(0, _inputLength).CopyTo(_input);
            InputCursor = _inputLength;
            Version++;
            return;
        }
        if (key.KeyChar == '?') {
            Help = true;
            HelpTop = 0;
            Version++;
            return;
        }
        if (Navigate(key))
            return;
        int top = Top;
        bool endNavigation = false;
        if (key.KeyChar == 'F' && _source is not null) {
            Follow = true;
            Top = LineCount;
            ClampTop();
            Version++;
            return;
        }
        Follow = false;
        int page = BodyRows;
        if (control && key.Key == ConsoleKey.D) {
            Top += Math.Max(1, page / 2);
        }
        else if (control && key.Key == ConsoleKey.U) {
            Top -= Math.Max(1, page / 2);
        }
        else if (key.KeyChar == 'g') {
            Top = 0;
        }
        else if (key.KeyChar == 'G') {
            Top = LineCount;
            endNavigation = true;
        }
        else {
            switch (key.Key) {
                case ConsoleKey.DownArrow or ConsoleKey.J or ConsoleKey.Enter:
                    Top++;
                    break;
                case ConsoleKey.UpArrow or ConsoleKey.K:
                    Top--;
                    break;
                case ConsoleKey.PageDown or ConsoleKey.Spacebar or ConsoleKey.L:
                    Top += page;
                    break;
                case ConsoleKey.PageUp or ConsoleKey.H or ConsoleKey.B:
                    Top -= page;
                    break;
                case ConsoleKey.Home:
                    Top = 0;
                    break;
                case ConsoleKey.End:
                    Top = LineCount;
                    endNavigation = true;
                    break;
                case ConsoleKey.N:
                    MoveMatch(_backward ^ ((key.Modifiers & ConsoleModifiers.Shift) != 0));
                    return;
                case ConsoleKey.C:
                    SetQuery(string.Empty);
                    return;
                case ConsoleKey.Q or ConsoleKey.Escape:
                    ExitRequested = true;
                    return;
            }
        }
        ClampTop(endNavigation);
        if (Top != top) {
            if (key.Key is ConsoleKey.Home or ConsoleKey.End or ConsoleKey.G)
                _previous = Position(top);
            Version++;
        }
    }

    internal void SetQuery(string query) {
        if (query.Length > _input.Length)
            query = query[.._input.Length];
        Query = query;
        ResetSearch();
        SelectedHit = -1;
        MoveMatch(_backward);
        Version++;
    }

    internal int FirstHit(long offset) {
        int low = 0;
        int high = _hits.Count;
        while (low < high) {
            int middle = low + ((high - low) / 2);
            if (_hits[middle].Start + _hits[middle].Length <= offset)
                low = middle + 1;
            else
                high = middle;
        }
        return low;
    }

    private void MoveMatch(bool previous) {
        if (_hits.Count == 0) {
            Version++;
            return;
        }
        if (previous && SelectedHit == 0 && _windowStart > 0) {
            long start = _windowStart;
            FirstWindow();
            while (HitsTruncated && _hits[^1].Start + 1 < start)
                NextWindow();
            SelectedHit = _hits.Count - 1;
        }
        else if (previous && SelectedHit == 0 && HitsTruncated) {
            while (HitsTruncated)
                NextWindow();
            SelectedHit = _hits.Count - 1;
        }
        else if (!previous && SelectedHit == _hits.Count - 1 && (HitsTruncated || _windowStart > 0)) {
            if (HitsTruncated)
                NextWindow();
            else
                FirstWindow();
            SelectedHit = 0;
        }
        else if (SelectedHit >= 0) {
            SelectedHit = (SelectedHit + (previous ? _hits.Count - 1 : 1)) % _hits.Count;
        }
        else {
            long position = Position(Top);
            while (HitsTruncated && _hits[^1].Start < position)
                NextWindow();
            int first = FirstHit(position);
            if (previous && first == 0) {
                while (HitsTruncated)
                    NextWindow();
                first = 0;
            }
            if (!previous && first == _hits.Count && _windowStart > 0) {
                FirstWindow();
                first = 0;
            }
            if (_hits.Count != 0)
                SelectedHit = previous ? (first + _hits.Count - 1) % _hits.Count : first % _hits.Count;
        }
        // A regex timeout can clear the results while loading another window.
        if (_hits.Count == 0) {
            SelectedHit = -1;
            Version++;
            return;
        }
        SelectMatch(SelectedHit);
    }

    private void SelectMatch(int index) {
        SelectedHit = index;
        PagerHit hit = _hits[index];
        _previous = Position(Top);
        Top = hit.Line;
        if (_unwrapped) {
            PagerLine row = ReadLine(hit.Line);
            int length = (int)(hit.Start - row.Offset - row.Line.Start);
            ReadOnlySpan<char> text = row.Document.Text.AsSpan(row.Line.Start, row.Line.Length);
            int column = TerminalCells.Measure(text[..length]);
            int available = Width - (row.LineNumberTotal > 0 ? LineNumberGutter.Width(row.LineNumberTotal) : 0);
            if (column < HorizontalOffset || column >= HorizontalOffset + available)
                HorizontalOffset = Math.Max(0, column - available / 3);
        }
        ClampTop();
        SelectionVersion++;
        Version++;
    }

    private void ClampTop(bool endNavigation = false) {
        int last = Math.Max(0, LineCount - 1);
        int minimum = Math.Min(HeaderRows, last);
        int maximum = Math.Max(minimum, LineCount - BodyRows);
        bool down = endNavigation || Top >= _lastTop;
        bool images = KeepImagesWhole && ImageCount > 0;
        Top = Math.Clamp(Top, minimum, !endNavigation && images && _lastTop > maximum && Top > maximum ? last : maximum);
        if (KeepImagesWhole) {
            for (int pass = 0; pass < ImageCount; pass++) {
                int before = Top;
                for (int index = 0; index < ImageCount; index++) {
                    TextBounds bounds = GetImageBounds(index);
                    if (KittyUnicodePlaceholders && ReadImage(index).CanUseKittyPlaceholders)
                        continue;
                    if (Top > bounds.Row && Top < bounds.Row + bounds.Height) {
                        Top = Math.Clamp(down ? bounds.Row + bounds.Height : bounds.Row, 0, last);
                    }
                }
                if (Top == before)
                    break;
            }
        }
        _lastTop = Top;
    }

    private void Edit(ConsoleKeyInfo key) {
        if (Saving && key.Key is ConsoleKey.Enter or ConsoleKey.Escape) {
            Editing = Saving = false;
            if (key.Key == ConsoleKey.Enter)
                SaveSelection();
            Version++;
            return;
        }
        if (key.Key == ConsoleKey.Enter) {
            Editing = false;
            string query = new(Input);
            if (query.Length > 0 && (_history.Count == 0 || _history[^1] != query)) {
                if (_history.Count == 32)
                    _history.RemoveAt(0);
                _history.Add(query);
            }
            SetQuery(query);
            return;
        }
        if (key.Key == ConsoleKey.Escape) {
            Editing = false;
            _backward = _savedBackward;
            _useRegex = _savedRegex;
            _smartCase = _savedSmartCase;
            Version++;
            return;
        }
        switch (key.Key) {
            case ConsoleKey.UpArrow or ConsoleKey.DownArrow:
                if (Saving)
                    break;
                _historyIndex = Math.Clamp(_historyIndex + (key.Key == ConsoleKey.UpArrow ? -1 : 1), 0, _history.Count);
                string entry = _historyIndex == _history.Count ? Query : _history[_historyIndex];
                entry.AsSpan().CopyTo(_input);
                InputCursor = _inputLength = entry.Length;
                break;
            case ConsoleKey.Home:
                InputCursor = 0;
                break;
            case ConsoleKey.End:
                InputCursor = _inputLength;
                break;
            case ConsoleKey.LeftArrow:
                InputCursor = PreviousCluster();
                break;
            case ConsoleKey.RightArrow:
                if (InputCursor < _inputLength)
                    InputCursor += TerminalCells.NextClusterLength(Input[InputCursor..]);
                break;
            case ConsoleKey.Backspace:
                if (InputCursor > 0) {
                    int start = PreviousCluster();
                    Remove(start, InputCursor - start);
                    InputCursor = start;
                }
                break;
            case ConsoleKey.Delete:
                if (InputCursor < _inputLength)
                    Remove(InputCursor, TerminalCells.NextClusterLength(Input[InputCursor..]));
                break;
            default:
                if (!Saving && (key.Modifiers & ConsoleModifiers.Control) != 0 && key.Key == ConsoleKey.R) {
                    _useRegex = !_useRegex;
                }
                else if (!Saving && (key.Modifiers & ConsoleModifiers.Control) != 0 && key.Key == ConsoleKey.S) {
                    _smartCase = !_smartCase;
                }
                else if ((key.Modifiers & ConsoleModifiers.Control) != 0 && key.Key == ConsoleKey.U) {
                    InputCursor = _inputLength = 0;
                }
                else if ((key.Modifiers & ConsoleModifiers.Control) == 0 && !char.IsControl(key.KeyChar) && _inputLength < _input.Length) {
                    _input.AsSpan(InputCursor, _inputLength - InputCursor).CopyTo(_input.AsSpan(InputCursor + 1));
                    _input[InputCursor++] = key.KeyChar;
                    _inputLength++;
                }
                break;
        }
        Version++;
    }

    private int PreviousCluster() {
        int previous = 0;
        int index = 0;
        while (index < InputCursor) {
            previous = index;
            index += TerminalCells.NextClusterLength(Input[index..]);
        }
        return previous;
    }

    private void Remove(int start, int count) {
        _input.AsSpan(start + count, _inputLength - start - count).CopyTo(_input.AsSpan(start));
        _inputLength -= count;
    }
}
