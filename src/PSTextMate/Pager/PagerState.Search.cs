namespace PSTextMate.Pager;

internal sealed partial class PagerState {
    private static readonly IComparer<PagerHit> HitOrder = Comparer<PagerHit>.Create(static (left, right) => left.Start.CompareTo(right.Start));

    private void IndexSearch(int firstLine = 0) {
        if (firstLine == 0) {
            _hits.Clear();
            SelectedHit = -1;
            HitsTruncated = false;
        }
        SearchVersion++;
        int count = LineCount;
        _indexedLines = count;
        if (Query.Length == 0 || HitsTruncated)
            return;
        for (int first = firstLine; first < count && !HitsTruncated;) {
            PagerLine row = ReadLine(first);
            int last = first;
            // Both the spool and presented documents identify soft continuations with number zero.
            while (last + 1 < count && ReadLine(last + 1).LineNumber == 0)
                last++;
            IndexBlock(row, first, last);
            first = last + 1;
        }
    }

    private void IndexBlock(PagerLine row, int first, int last) {
        int from = row.Line.Start;
        int[]? starts = null;
        int[]? positions = null;
        string? joined = null;
        if (last > first) {
            starts = new int[last - first + 1];
            positions = new int[starts.Length];
            var builder = new StringBuilder();
            for (int index = first; index <= last; index++) {
                PagerLine current = ReadLine(index);
                HighlightedLine line = current.Line;
                starts[index - first] = builder.Length;
                positions[index - first] = checked(current.Offset + line.Start);
                builder.Append(current.Document.Text.AsSpan(line.Start, line.Length));
            }
            joined = builder.ToString();
        }
        ReadOnlySpan<char> text = joined is null ? row.Document.Text.AsSpan(from, row.Line.Length) : joined.AsSpan();
        int initialHits = _hits.Count;
        int cursor = 0;
        while (cursor <= text.Length - Query.Length && !HitsTruncated) {
            int match = text[cursor..].IndexOf(Query, StringComparison.OrdinalIgnoreCase);
            if (match < 0)
                break;
            cursor += match;
            int start = DisplayOffset(cursor);
            AddSearchHit(start, DisplayOffset(cursor + Query.Length - 1) - start + 1);
            cursor += Query.Length;
        }

        // A target match navigates to and highlights the linked label, not an invisible URL offset.
        // Adjacent differently styled runs with the same target are one link.
        string? link = null;
        int linkStart = 0;
        int linkEnd = 0;
        for (int index = first; index <= last && !HitsTruncated; index++) {
            PagerLine current = ReadLine(index);
            int endOfLine = current.Line.Start + current.Line.Length;
            foreach (StyledRange range in current.Document.Ranges.Span.Slice(current.Line.FirstRange, current.Line.RangeCount)) {
                if (range.Start >= endOfLine || HitsTruncated)
                    break;
                if (range.Start + range.Length <= current.Line.Start)
                    continue;
                int start = checked(current.Offset + Math.Max(current.Line.Start, range.Start));
                int end = checked(current.Offset + Math.Min(endOfLine, range.Start + range.Length));
                if (range.Style.Hyperlink is { } target) {
                    if (link == target && start <= linkEnd + 1) {
                        linkEnd = end;
                    }
                    else {
                        AddLinkHit();
                        link = target;
                        linkStart = start;
                        linkEnd = end;
                    }
                }
                else {
                    AddLinkHit();
                    link = null;
                }
            }
        }
        AddLinkHit();
        _hits.Sort(initialHits, _hits.Count - initialHits, HitOrder);

        int DisplayOffset(int offset) {
            if (starts is null)
                return checked(row.Offset + from + offset);
            int index = Array.BinarySearch(starts, offset);
            if (index < 0)
                index = ~index - 1;
            return positions![index] + offset - starts[index];
        }

        void AddLinkHit() {
            if (link is null || link.IndexOf(Query, StringComparison.OrdinalIgnoreCase) < 0)
                return;
            int start = linkStart;
            int end = linkEnd;
            // If the visible label already matched, retain those precise matches instead.
            for (int index = initialHits; index < _hits.Count; index++) {
                PagerHit hit = _hits[index];
                if (hit.Start < end && hit.Start + hit.Length > start)
                    return;
            }
            AddSearchHit(start, end - start);
        }
    }

    private void AddSearchHit(int start, int length) {
        if (_hits.Count == 100000) {
            HitsTruncated = true;
            return;
        }
        _hits.Add(new(LineAt(start), start, length));
    }
}
