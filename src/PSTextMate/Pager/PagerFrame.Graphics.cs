namespace PSTextMate.Pager;

internal sealed partial class PagerFrame {
    private bool _graphicsPainted;
    private bool _graphicsInvalidated;
    private readonly Dictionary<int, KittyPlacement> _kitty = [];
    private readonly List<int> _staleKitty = [];
    private HighlightedDocument? _graphicsDocument;
    private uint _nextImageId;
    private readonly record struct KittyPlacement(uint Id, TextBounds Bounds, bool Virtual = false);

    /// <summary>Kitty placements live above the text, so redrawing rows does not remove them.</summary>
    internal bool HasKittyPlacements { get; private set; }

    internal void ClearGraphics(IPagerTerminal terminal) {
        _frame.Clear();
        foreach (KittyPlacement placement in _kitty.Values)
            VT.DeleteKittyImage(_frame, placement.Id);
        terminal.Write(_frame.WrittenSpan);
        _kitty.Clear();
        HasKittyPlacements = false;
    }

    private void AppendGraphics(PagerState state, bool supported, bool placeholders) {
        supported &= !state.PlainText;
        _graphicsPainted = false;
        bool sameDocument = ReferenceEquals(_graphicsDocument, state.Document);
        _graphicsDocument = state.Document;
        _staleKitty.Clear();
        foreach (var retained in _kitty) {
            bool visible = sameDocument && !_graphicsInvalidated && !state.Help && supported && retained.Key < state.ImageCount;
            if (visible) {
                TextBounds current = state.GetImageBounds(retained.Key);
                current = current with { Row = current.Row - state.Top + state.SearchRows };
                visible = retained.Value.Virtual
                    ? placeholders && current.Row < state.SearchRows + state.ContentRows && current.Row + current.Height > state.SearchRows
                    : current == retained.Value.Bounds && current.Column + current.Width <= state.Width
                        && current.Row >= state.SearchRows && current.Row + current.Height <= state.SearchRows + state.ContentRows;
            }
            if (!visible) {
                VT.DeleteKittyImage(_frame, retained.Value.Id);
                _staleKitty.Add(retained.Key);
            }
        }
        foreach (int index in _staleKitty)
            _kitty.Remove(index);
        HasKittyPlacements = _kitty.Count > 0;
        if (state.Help || !supported || state.ImageCount == 0)
            return;
        for (int index = 0; index < state.ImageCount; index++) {
            TextBounds bounds = state.GetImageBounds(index);
            int top = bounds.Row - state.Top;
            if (bounds.Column >= state.Width)
                continue;
            int first = Math.Max(0, top);
            int last = Math.Min(state.ContentRows, top + bounds.Height);
            if (last <= first)
                continue;
            TerminalImage image = state.ReadImage(index);
            bool usePlaceholders = placeholders && image.Protocol == TerminalImageProtocol.Kitty
                && image.Width <= KittyPlaceholder.MaximumCells && image.Height <= KittyPlaceholder.MaximumCells;
            if (usePlaceholders) {
                if (!_kitty.TryGetValue(index, out KittyPlacement placement)) {
                    uint id = ++_nextImageId;
                    VT.WriteKittyImage(_frame, image, id, virtualPlacement: true);
                    placement = new(id, bounds, Virtual: true);
                    _kitty.Add(index, placement);
                }
                TextStyle defaults = SyntaxHighlighter.GetDefaultStyle(state.Document.Theme, state.Document.Catalog);
                for (int row = first; row < last; row++) {
                    _frame.MoveTo(bounds.Column + 1, row + state.SearchRows + 1);
                    KittyPlaceholder.WriteRow(_frame, placement.Id, row - top, Math.Min(bounds.Width, state.Width - bounds.Column), defaults.Background);
                }
                HasKittyPlacements = true;
                continue;
            }
            if (bounds.Column + bounds.Width > state.Width || _kitty.ContainsKey(index))
                continue;
            for (int row = first; row < last; row++) {
                _frame.MoveTo(bounds.Column + 1, row + state.SearchRows + 1);
                _frame.Write(VT.Reset);
                TextGeometry.WritePadding(_frame, bounds.Width);
            }
            // Reserve the visible footprint, but never substitute lower-quality cells or draw a fragment.
            if (top < 0 || top + bounds.Height > state.ContentRows)
                continue;
            // Every protocol draws at the cursor; the next row or image positions the cursor absolutely again.
            _frame.MoveTo(bounds.Column + 1, top + state.SearchRows + 1);
            if (image.Protocol == TerminalImageProtocol.Kitty) {
                uint id = ++_nextImageId;
                VT.WriteKittyImage(_frame, image, id);
                _kitty.Add(index, new(id, bounds with { Row = top + state.SearchRows }));
                HasKittyPlacements = true;
            }
            else {
                VT.WriteImage(_frame, image);
                _graphicsPainted = true;
            }
            _frame.Write(VT.Reset);
        }
    }
}
