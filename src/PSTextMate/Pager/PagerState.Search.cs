using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace PSTextMate.Pager;

internal sealed partial class PagerState {
    private static readonly Comparison<PagerHit> HitOrder = static (left, right) => left.Start.CompareTo(right.Start);
    private const int HitLimit = 100000;
    private long _windowStart;
    private int _windowLine;
    private Regex? _regex;
    private StringComparison _comparison = StringComparison.OrdinalIgnoreCase;
    private readonly List<string> _history = [];
    private int _historyIndex;
    private bool _backward;
    private bool _useRegex;
    private bool _smartCase;
    private bool _savedBackward;
    private bool _savedRegex;
    private bool _savedSmartCase;
    internal string? SearchError { get; private set; }
    internal string SearchPrefix => (_backward ? "?" : "/") + (_useRegex ? "r" : "") + (_smartCase ? "s" : "");

    private void FirstWindow() {
        _windowStart = 0;
        _windowLine = 0;
        IndexSearch();
    }

    private void ResetSearch() {
        _regex = null;
        SearchError = null;
        _comparison = _smartCase && Query.Any(char.IsUpper) ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        if (_useRegex && Query.Length != 0) {
            RegexOptions options = RegexOptions.CultureInvariant;
            if (_comparison == StringComparison.OrdinalIgnoreCase)
                options |= RegexOptions.IgnoreCase;
            try {
                _regex = new Regex(Query, options, TimeSpan.FromMilliseconds(100));
            }
            catch (ArgumentException) {
                SearchError = "Invalid regex";
            }
        }
        FirstWindow();
    }

    private void NextWindow() {
        PagerHit last = _hits[^1];
        _windowStart = last.Start + 1;
        LocateWindow();
        IndexSearch();
    }

    private void LocateWindow() {
        _windowLine = _windowStart == 0 ? 0 : LineAt(_windowStart);
        while (_windowLine > 0 && ReadLine(_windowLine).LineNumber == 0)
            _windowLine--;
    }

    private void IndexSearch(int firstLine = 0) {
        if (firstLine == 0) {
            HitSetVersion++;
            _hits.Clear();
            SelectedHit = -1;
            HitsTruncated = false;
            firstLine = _windowLine;
        }
        int count = LineCount;
        _indexedLines = count;
        if (Query.Length == 0 || HitsTruncated || SearchError is not null)
            return;
        for (int first = firstLine; first < count && !HitsTruncated && SearchError is null;) {
            PagerLine row = ReadLine(first);
            int last = first;
            // Both the spool and presented documents identify soft continuations with number zero.
            while (last + 1 < count && ReadLine(last + 1).LineNumber == 0)
                last++;
            try {
                IndexBlock(row, first, last);
            }
            catch (RegexMatchTimeoutException) {
                SearchError = "Regex timed out";
                HitSetVersion++;
                _hits.Clear();
                SelectedHit = -1;
            }
            first = last + 1;
        }
    }

    private void IndexBlock(PagerLine row, int first, int last) {
        int from = row.Line.Start;
        PagerLine final = last == first ? row : ReadLine(last);
        if (last == first || (_source is not null && final.Offset == row.Offset)) {
            // A wrapped spool line still owns its original contiguous text: search it in place.
            int length = final.Line.Start + final.Line.Length - from;
            IndexBlockContent(row, first, last, row.Document.Text.AsSpan(from, length), null);
            return;
        }
        int rows = last - first + 1;
        int[]? mapping = null;
        char[]? joined = null;
        try {
            // Store logical starts followed by display offsets in one reusable rental.
            mapping = ArrayPool<int>.Shared.Rent(checked(rows * 2));
            int length = 0;
            for (int index = first; index <= last; index++) {
                PagerLine current = ReadLine(index);
                mapping[index - first] = length;
                mapping[rows + index - first] = checked((int)(current.Offset - row.Offset + current.Line.Start));
                length = checked(length + current.Line.Length);
            }
            joined = ArrayPool<char>.Shared.Rent(length);
            for (int index = first; index <= last; index++) {
                PagerLine current = ReadLine(index);
                current.Document.Text.AsSpan(current.Line.Start, current.Line.Length)
                    .CopyTo(joined.AsSpan(mapping[index - first]));
            }
            IndexBlockContent(row, first, last, joined.AsSpan(0, length), mapping);
        }
        finally {
            if (joined is not null)
                ArrayPool<char>.Shared.Return(joined, clearArray: true);
            if (mapping is not null)
                ArrayPool<int>.Shared.Return(mapping);
        }
    }

    private void IndexBlockContent(PagerLine row, int first, int last, ReadOnlySpan<char> text, int[]? mapping) {
        int initialHits = _hits.Count;
        int cursor = 0;
        if (_regex is not null) {
            foreach (ValueMatch match in _regex.EnumerateMatches(text)) {
                if (match.Length > 0)
                    AddMatch(match.Index, match.Length);
                if (HitsTruncated)
                    break;
            }
        }
        else {
            while (cursor <= text.Length - Query.Length && !HitsTruncated) {
                int match = text[cursor..].IndexOf(Query, _comparison);
                if (match < 0)
                    break;
                cursor += match;
                AddMatch(cursor, Query.Length);
                cursor += Query.Length;
            }
        }

        void AddMatch(int offset, int count) {
            long start = DisplayOffset(offset, out int line);
            int length = mapping is null ? count : checked((int)(DisplayOffset(offset + count - 1, out _) - start + 1));
            AddSearchHit(line, start, length);
        }

        // A target match navigates to and highlights the linked label, not an invisible URL offset.
        // Adjacent differently styled runs with the same target are one link.
        string? link = null;
        long linkStart = 0;
        long linkEnd = 0;
        int linkLine = first;
        for (int index = first; index <= last && !HitsTruncated; index++) {
            PagerLine current = ReadLine(index);
            int endOfLine = current.Line.Start + current.Line.Length;
            foreach (StyledRange range in current.Document.Ranges.Span.Slice(current.Line.FirstRange, current.Line.RangeCount)) {
                if (range.Start >= endOfLine || HitsTruncated)
                    break;
                if (range.Start + range.Length <= current.Line.Start)
                    continue;
                long start = checked(current.Offset + Math.Max(current.Line.Start, range.Start));
                long end = checked(current.Offset + Math.Min(endOfLine, range.Start + range.Length));
                if (range.Style.Hyperlink is { } target) {
                    if (link == target && start <= linkEnd + 1) {
                        linkEnd = end;
                    }
                    else {
                        AddLinkHit();
                        link = target;
                        linkStart = start;
                        linkEnd = end;
                        linkLine = index;
                    }
                }
                else {
                    AddLinkHit();
                    link = null;
                }
            }
        }
        AddLinkHit();
        CollectionsMarshal.AsSpan(_hits)[initialHits..].Sort(HitOrder);

        long DisplayOffset(int offset, out int line) {
            if (mapping is null) {
                // Spool rows share contiguous text. Locate within this logical line, not the disk-wide index.
                int low = first;
                int high = last + 1;
                while (low + 1 < high) {
                    int middle = low + ((high - low) / 2);
                    if (ReadLine(middle).Line.Start <= row.Line.Start + offset)
                        low = middle;
                    else
                        high = middle;
                }
                line = low;
                return checked(row.Offset + row.Line.Start + offset);
            }
            int rows = last - first + 1;
            int index = Array.BinarySearch(mapping, 0, rows, offset);
            if (index < 0)
                index = ~index - 1;
            line = first + index;
            return row.Offset + mapping[rows + index] + offset - mapping[index];
        }

        void AddLinkHit() {
            if (link is null || !(_regex?.IsMatch(link) ?? link.Contains(Query, _comparison)))
                return;
            long start = linkStart;
            long end = linkEnd;
            // If the visible label already matched, retain those precise matches instead.
            for (int index = initialHits; index < _hits.Count; index++) {
                PagerHit hit = _hits[index];
                if (hit.Start < end && hit.Start + hit.Length > start)
                    return;
            }
            AddSearchHit(linkLine, start, checked((int)(end - start)));
        }
    }

    private void AddSearchHit(int line, long start, int length) {
        if (start < _windowStart)
            return;
        if (_hits.Count == HitLimit) {
            HitsTruncated = true;
            return;
        }
        _hits.Add(new(line, start, length));
    }
}
