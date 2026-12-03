namespace PSTextMate.Terminal;

/// <summary>Cell measurement shared by presentation backends; clusters are never split.</summary>
internal static class TerminalCells {
    private static readonly SearchValues<char> PrintableAscii = CreatePrintableAscii();

    private static SearchValues<char> CreatePrintableAscii() {
        Span<char> values = stackalloc char[95];
        for (int index = 0; index < values.Length; index++)
            values[index] = (char)(' ' + index);
        return SearchValues.Create(values);
    }

    internal static int Measure(ReadOnlySpan<char> text) {
        if (Ascii.IsValid(text))
            return text.Length;
        int width = 0;
        while (!text.IsEmpty) {
            if (text.Length > 1 && text[0] is >= ' ' and < '\u007f' && text[1] is >= ' ' and < '\u007f') {
                int ascii = text.IndexOfAnyExcept(PrintableAscii);
                if (ascii < 0)
                    return width + text.Length;
                width += ascii - 1;
                text = text[(ascii - 1)..];
            }
            var cluster = new UnicodeGraphemes.GraphemeState(0);
            ReadCluster(ref cluster, text);
            width += cluster.Width;
            text = text[cluster.Len..];
        }
        return width;
    }

    internal static int Fit(ReadOnlySpan<char> text, int columns) {
        if (Ascii.IsValid(text))
            return Math.Min(text.Length, Math.Max(0, columns));
        int offset = 0;
        while (offset < text.Length) {
            // Keep the last ASCII character next to a non-ASCII character in the grapheme reader:
            // a following combining mark, variation selector or keycap may belong to it.
            ReadOnlySpan<char> remaining = text[offset..];
            if (remaining.Length > 1 && remaining[0] is >= ' ' and < '\u007f' && remaining[1] is >= ' ' and < '\u007f') {
                int ascii = remaining.IndexOfAnyExcept(PrintableAscii);
                int run = ascii < 0 ? remaining.Length : ascii - 1;
                int fit = Math.Min(run, Math.Max(0, columns));
                offset += fit;
                columns -= fit;
                if (fit < run || ascii < 0)
                    return offset;
            }
            var cluster = new UnicodeGraphemes.GraphemeState(offset);
            ReadCluster(ref cluster, text);
            int width = cluster.Width;
            if (width > columns)
                break;
            columns -= width;
            offset += cluster.Len;
        }
        return offset;
    }

    internal static int NextClusterLength(ReadOnlySpan<char> text) {
        if (text.IsEmpty)
            return 0;
        if (text[0] is >= ' ' and < '\u007f' && (text.Length == 1 || text[1] is >= ' ' and < '\u007f'))
            return 1;
        var cluster = new UnicodeGraphemes.GraphemeState(0);
        ReadCluster(ref cluster, text);
        return cluster.Len;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void ReadCluster(ref UnicodeGraphemes.GraphemeState cluster, ReadOnlySpan<char> text) {
        int offset = cluster.Beg;
        UnicodeGraphemes.Next(ref cluster, text);
        // The compact terminal tables omit Indic conjunct rule GB9c.
        // Preserve the runtime's segmentation policy for these script blocks.
        char first = text[offset];
        if (first is (>= '\u0900' and <= '\u1cff') or (>= '\ua800' and <= '\uabff')
            or (>= '\ud804' and <= '\ud807')) {
            ReadRuntimeCluster(ref cluster, text, offset);
        }
    }

    private static void ReadRuntimeCluster(ref UnicodeGraphemes.GraphemeState cluster, ReadOnlySpan<char> text, int offset) {
        int length = StringInfo.GetNextTextElementLength(text[offset..]);
        int end = offset + length;
        while (cluster.Beg + cluster.Len < end) {
            int width = cluster.Width;
            UnicodeGraphemes.Next(ref cluster, text[..end]);
            cluster.Width = Math.Min(2, width + cluster.Width);
        }
        cluster.Beg = offset;
        cluster.Len = length;
    }
}
