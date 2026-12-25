namespace PSTextMate.Rendering;

/// <summary>Direct terminal output from styled ranges, with no layout-framework dependency.</summary>
public static partial class TextRenderer {
    public static void Write(HighlightedDocument document, TextWriter writer, bool ansi = true,
        int startLine = 0, int count = int.MaxValue, bool graphics = false) {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(writer);
        if (!ansi && !document.Images.IsEmpty) {
            WritePlainImages(document, writer, startLine, count);
            return;
        }
        if (ReferenceEquals(writer, Console.Out)) {
            var buffer = TextBufferWriter.Rent();
            try {
                buffer.Attach(writer);
                Write(document, buffer, ansi, startLine, count, graphics);
                buffer.Flush();
            }
            finally {
                TextBufferWriter.Return(buffer);
            }
            return;
        }
        ReadOnlySpan<HighlightedLine> lines = document.Lines.Span;
        ReadOnlySpan<StyledRange> ranges = document.Ranges.Span;
        int firstLine = Math.Clamp(startLine, 0, lines.Length);
        int lastLine = firstLine + Math.Min(Math.Max(0, count), lines.Length - firstLine);
        bool drawImages = graphics && ansi && !document.Images.IsEmpty;
        TextStyle defaults = SyntaxHighlighter.GetDefaultStyle(document.Theme, document.Catalog);
        if (!document.LayoutOptions.Background)
            defaults = defaults with { Background = -1 };
        for (int lineIndex = firstLine; lineIndex < lastLine; lineIndex++) {
            HighlightedLine line = lines[lineIndex];
            if (document.ShowLineNumbers) {
                if (ansi)
                    VT.WriteStyle(writer, defaults);
                LineNumberGutter.Write(writer, document.GetLineNumber(lineIndex), document.LineNumberTotal);
                if (ansi)
                    writer.Write(VT.Reset);
            }
            int cursor = line.Start;
            for (int index = line.FirstRange; index < line.FirstRange + line.RangeCount; index++) {
                StyledRange range = ranges[index];
                if (range.Start > cursor) {
                    if (drawImages)
                        WriteImageCells(document, writer, lineIndex, cursor, range.Start - cursor, defaults, firstLine, lastLine);
                    else
                        TextOutput.Write(writer, document.Text.AsSpan(cursor, range.Start - cursor), defaults, ansi);
                }
                if (drawImages)
                    WriteImageCells(document, writer, lineIndex, range.Start, range.Length, range.Style.ResolveDefaults(defaults), firstLine, lastLine);
                else
                    TextOutput.Write(writer, document.Text.AsSpan(range.Start, range.Length), range.Style.ResolveDefaults(defaults), ansi);
                cursor = range.Start + range.Length;
            }
            int end = line.Start + line.Length;
            if (cursor < end) {
                if (drawImages)
                    WriteImageCells(document, writer, lineIndex, cursor, end - cursor, defaults, firstLine, lastLine);
                else
                    TextOutput.Write(writer, document.Text.AsSpan(cursor, end - cursor), defaults, ansi);
            }
            int next = lineIndex + 1 < lines.Length ? lines[lineIndex + 1].Start : document.Text.Length;
            writer.Write(document.Text.AsSpan(end, next - end));
            if (drawImages)
                WriteCompletedImages(document, writer, lineIndex, next > end, firstLine, lastLine);
        }
    }

    /// <summary>Formats text without terminal side effects.</summary>
    public static string Format(HighlightedDocument document) => FormatText(document,
        PSStyle.Instance.OutputRendering != OutputRendering.PlainText);

    internal static string Format(HighlightedDocument document, bool terminalGraphics) => Format(document,
        TerminalFrameWriter.ConsoleOutput, graphics: terminalGraphics && !Console.IsOutputRedirected);

    internal static string Format(HighlightedDocument document, TextWriter output, bool graphics) {
        bool ansi = PSStyle.Instance.OutputRendering != OutputRendering.PlainText;
        if (!graphics || !ansi || document.Images.IsEmpty)
            return FormatText(document, ansi);
        var buffer = TextBufferWriter.Rent();
        try {
            Write(document, buffer, graphics: true);
            // PowerShell wraps custom-control strings. Image protocol packets must never enter that path.
            output.Write(buffer.WrittenSpan);
            output.Flush();
            return string.Empty;
        }
        finally {
            TextBufferWriter.Return(buffer);
        }
    }

    internal static string FormatText(HighlightedDocument document, bool ansi, bool graphics = false) {
        var writer = TextBufferWriter.Rent();
        try {
            Write(document, writer, ansi, graphics: graphics);
            return writer.ToString();
        }
        finally {
            TextBufferWriter.Return(writer);
        }
    }
}
