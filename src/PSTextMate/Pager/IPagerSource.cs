namespace PSTextMate.Pager;

internal readonly record struct PagerLine(HighlightedDocument Document, HighlightedLine Line, long Offset,
    int LineNumber = 0, int LineNumberTotal = 0, TextStyle? DefaultStyle = null, bool IsHeading = false);

internal interface IPagerSource {
    int LineCount { get; }
    int Version { get; }
    bool IsComplete { get; }
    int ImageCount { get; }
    TextBounds GetImageBounds(int index);
    TerminalImage ReadImage(int index);
    void SetWidth(int width);
    PagerLine ReadLine(int index);
    int LineAt(long offset);
}
