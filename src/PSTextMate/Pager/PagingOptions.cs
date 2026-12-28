namespace PSTextMate.Pager;

/// <summary>Optional settings for Out-Page.</summary>
public sealed class PagingOptions {
    public bool QuitIfOneScreen { get; set; }
    public string? Search { get; set; }
    public bool Follow { get; set; }
    public bool Wrap { get; set; } = true;
    public bool PinHeader { get; set; }
}
