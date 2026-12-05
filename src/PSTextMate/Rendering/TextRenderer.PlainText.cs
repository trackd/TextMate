namespace PSTextMate.Rendering;

public static partial class TextRenderer {
    private static void WritePlainImages(HighlightedDocument document, TextWriter writer, int startLine, int count) {
        ReadOnlySpan<HighlightedLine> lines = document.Lines.Span;
        int first = Math.Clamp(startLine, 0, lines.Length);
        int last = first + Math.Min(Math.Max(0, count), lines.Length - first);
        bool inline = false;
        for (int row = first; row < last; row++) {
            HighlightedLine line = lines[row];
            ReadOnlySpan<char> text = document.Text.AsSpan(line.Start, line.Length);
            bool image = false, content = false, join = false;
            int position = 0;
            while (position < text.Length) {
                var span = NextPlainImage(document, row, text, position);
                content |= span.Start > position;
                image |= span.End > span.Start;
                join |= span.Continues;
                position = span.End;
            }
            // Only discard rows belonging to an image; authored blank lines remain intact.
            if (image && !content) {
                if (inline && !join) {
                    int end = line.Start + line.Length;
                    int next = row + 1 < lines.Length ? lines[row + 1].Start : document.Text.Length;
                    writer.Write(document.Text.AsSpan(end, next - end));
                    inline = false;
                }
                continue;
            }
            if (document.ShowLineNumbers)
                LineNumberGutter.Write(writer, document.GetLineNumber(row), document.LineNumberTotal);
            position = 0;
            while (position < text.Length) {
                var span = NextPlainImage(document, row, text, position);
                TextOutput.Write(writer, text[position..span.Start], TextStyle.Plain, ansi: false);
                position = span.End;
            }
            if (!join) {
                int end = line.Start + line.Length;
                int next = row + 1 < lines.Length ? lines[row + 1].Start : document.Text.Length;
                writer.Write(document.Text.AsSpan(end, next - end));
            }
            inline = join;
        }
    }

    private static (int Start, int End, bool Continues) NextPlainImage(HighlightedDocument document,
        int row, ReadOnlySpan<char> text, int position) {
        int from = text.Length, to = text.Length;
        bool continues = false;
        int gutter = document.ShowLineNumbers ? LineNumberGutter.Width(document.LineNumberTotal) : 0;
        for (int index = 0; index < document.Images.Length; index++) {
            TextBounds bounds = document.GetImageBounds(index);
            if (row < bounds.Row || row >= bounds.Row + bounds.Height)
                continue;
            int start = TerminalCells.Fit(text, Math.Max(0, bounds.Column - gutter));
            int end = start + TerminalCells.Fit(text[start..], bounds.Width);
            if (end <= position || start == end)
                continue;
            // Continuation rows of captured inline images contain synthetic left padding.
            bool syntheticRows = document.Images.Span[index].HasSyntheticRows;
            if (syntheticRows && row > bounds.Row && text[..start].IsWhiteSpace())
                start = 0;
            start = Math.Max(position, start);
            if (start > from)
                continue;
            bool continuation = syntheticRows && end == text.Length && row + 1 < bounds.Row + bounds.Height;
            if (start < from) {
                from = start;
                to = end;
                continues = continuation;
            }
            else {
                to = Math.Max(to, end);
                continues |= continuation;
            }
        }
        return (from, to, continues);
    }
}
