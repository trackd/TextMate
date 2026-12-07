namespace PSTextMate.Rendering;

/// <summary>Compiles Markdown into backend-independent displayed text and styles.</summary>
public interface IMarkdownPresentation {
    HighlightedDocument Render(HighlightedDocument document, RendererOptions options);
}

/// <summary>Optional image provider; output uses the same colored cells in every backend.</summary>
public interface IImagePresentation {
    TerminalGraphics GetTerminalGraphics() => default;
    HighlightedDocument? Render(HighlightedDocument document, string source, string? baseDirectory, int width, int height = 0);
}

/// <summary>Applies content decisions once, before conversion to a rendering framework.</summary>
public static class DocumentPresentation {
    // Cached by TerminalCapabilities; reading it never performs terminal I/O.
    internal static TerminalGraphics GetTerminalGraphics() => TerminalCapabilities.Current.Graphics;
    private static readonly Lazy<IMarkdownPresentation> Markdown = new(static () => new PSTextMate.Markdown.MarkdownPresentation());
    private static readonly Lazy<IImagePresentation> Images = new(static () => new PSTextMate.Images.ImagePresentation());
    private static readonly ConditionalWeakTable<HighlightedDocument, DocumentLayout> Layouts = new();

    private sealed class DocumentLayout {
        internal RendererOptions Options;
        internal TerminalGraphics Graphics;
        internal int Height;
        internal HighlightedDocument? Document;
    }

    public static HighlightedDocument? Image(HighlightedDocument document, string source, RendererOptions options) =>
        options.SuppressImages ? null : Images.Value.Render(document, source, options.BaseDirectory, options.Width > 0 ? options.Width : 80, options.Height);

    public static HighlightedDocument Prepare(HighlightedDocument document, RendererOptions options = default) {
        ArgumentNullException.ThrowIfNull(document);
        if (document.Content is { } content)
            return content.Layout(options.Width > 0 ? options.Width : 80, options.SuppressImages).WithLayoutContext(document, options);
        if (document.IsPresented)
            return document;
        int width = options.Width > 0 ? options.Width : 80;
        if (width < 1)
            throw new ArgumentOutOfRangeException(nameof(options), "Presentation width must be positive.");
        bool markdown = document.Language == "markdown" && !options.Alternate;
        DocumentLayout layout = Layouts.GetValue(document, static _ => new());
        bool imageLayout = markdown && !options.SuppressImages;
        TerminalGraphics graphics = imageLayout ? GetTerminalGraphics() : default;
        int height = imageLayout ? options.Height > 0 ? options.Height : !Console.IsOutputRedirected ? Math.Max(1, Console.WindowHeight - 2) : 30 : 0;
        lock (layout) {
            if (layout.Document is not null && layout.Options == options && layout.Graphics == graphics && layout.Height == height
                && (!markdown || !PSTextMate.Images.ImagePresentation.HasFailures(document)))
                return layout.Document;
            layout.Document = markdown ? PrepareMarkdown(document, options, width) : PrepareText(document, options, width);
            layout.Options = options;
            layout.Graphics = graphics;
            layout.Height = height;
            return layout.Document;
        }
    }

    private static HighlightedDocument PrepareMarkdown(HighlightedDocument document, RendererOptions options, int width) {
        int reserved = document.ShowLineNumbers ? LineNumberGutter.Width(document.LineCount) : 0;
        while (true) {
            HighlightedDocument result = Markdown.Value.Render(document, options with { Width = Math.Max(1, width - reserved) });
            int actual = document.ShowLineNumbers ? LineNumberGutter.Width(result.LineCount) : 0;
            if (actual <= reserved)
                return result.WithLayoutContext(document, options);
            reserved = actual;
        }
    }

    private static HighlightedDocument PrepareText(HighlightedDocument document, RendererOptions options, int width) {
        bool needsNormalization = document.Text.AsSpan().IndexOfAny('\t', '\r') >= 0 || TerminalText.HasControls(document.Text);
        int gutter = document.ShowLineNumbers ? LineNumberGutter.Width(document.LineCount) : 0;
        int contentWidth = Math.Max(1, width - gutter);
        bool wrap = false;
        foreach (HighlightedLine line in document.Lines.Span) {
            if (TerminalCells.Measure(document.Text.AsSpan(line.Start, line.Length)) > contentWidth) {
                wrap = true;
                break;
            }
        }
        if (!needsNormalization && !wrap)
            return document.WithIdentityPresentation().WithLayoutContext(document, options);
        HighlightedDocument expanded = document;
        if (needsNormalization) {
            using var builder = new PresentedTextBuilder();
            foreach (StyledRange range in document.Ranges.Span) {
                builder.Append(document.Text.AsSpan(builder.SourcePosition, range.Start - builder.SourcePosition), PresentedTextBuilder.Plain);
                builder.Append(document.Text.AsSpan(range.Start, range.Length), range.Style);
                builder.SourcePosition = range.Start + range.Length;
            }
            builder.Append(document.Text.AsSpan(builder.SourcePosition), PresentedTextBuilder.Plain);
            expanded = builder.Build(document);
        }
        if (!wrap) {
            foreach (HighlightedLine line in expanded.Lines.Span) {
                if (TerminalCells.Measure(expanded.Text.AsSpan(line.Start, line.Length)) > contentWidth) {
                    wrap = true;
                    break;
                }
            }
        }
        if (!wrap)
            return expanded.WithLayoutContext(document, options);
        // Continuation rows keep the gutter of their source line blank, so numbers always identify source lines
        // and the gutter width depends only on the source line count.
        using var folded = new PresentedTextBuilder();
        var lineNumbers = new List<int>(expanded.LineCount);
        for (int index = 0; index < expanded.LineCount; index++) {
            HighlightedLine line = expanded.Lines.Span[index];
            int cursor = line.Start;
            int end = cursor + line.Length;
            lineNumbers.Add(index + 1);
            while (cursor < end) {
                int count = TerminalCells.Fit(expanded.Text.AsSpan(cursor, end - cursor), contentWidth);
                if (count == 0)
                    count = TerminalCells.NextClusterLength(expanded.Text.AsSpan(cursor));
                if (cursor + count < end) {
                    ReadOnlySpan<char> candidate = expanded.Text.AsSpan(cursor, count);
                    int space = candidate.LastIndexOf(' ');
                    if (space > 0 && candidate[..space].IndexOfAnyExcept(' ') >= 0)
                        count = space + 1;
                }
                folded.AppendSlice(expanded, cursor, count);
                cursor += count;
                if (cursor < end) {
                    folded.NewLine();
                    lineNumbers.Add(0);
                }
            }
            int next = index + 1 < expanded.LineCount ? expanded.Lines.Span[index + 1].Start : expanded.Text.Length;
            folded.Append(expanded.Text.AsSpan(end, next - end), PresentedTextBuilder.Plain);
        }
        return folded.Build(document, [.. lineNumbers]).WithLayoutContext(document, options);
    }
}

/// <summary>Builds one styled presentation; no per-character objects or backend types.</summary>
