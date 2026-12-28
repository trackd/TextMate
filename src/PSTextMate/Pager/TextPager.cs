namespace PSTextMate.Pager;

/// <summary>Built-in document pager. Native output adapters do not own terminal sessions.</summary>
public static class TextPager {
    public static void ShowText(string text) => Show(VT.Parse(text));

    public static void Show(HighlightedDocument document, RendererOptions options = default, CancellationToken cancellationToken = default) =>
        Show(document, options, plainText: false, cancellationToken);

    internal static bool Show(HighlightedDocument document, RendererOptions options, bool plainText, CancellationToken cancellationToken,
        string? pendingInput = null, PagingOptions? pagingOptions = null) {
        ArgumentNullException.ThrowIfNull(document);
        if (!PagerTerminal.CanPage()) {
            DocumentPresentation.Prepare(document, options).WriteTo(Console.Out, ansi: false);
            return false;
        }
        bool plain = plainText;
        TerminalGraphics graphics = plain || document.Images.IsEmpty && document.Language != "markdown"
            ? default : DocumentPresentation.GetTerminalGraphics();
        var state = new PagerState(new TextMateView(document, options), pagingOptions) { PlainText = plain };
        TerminalPager.Run(state, new PagerTerminal(graphics, pendingInput: pendingInput), cancellationToken);
        return state.Interrupted;
    }
}
