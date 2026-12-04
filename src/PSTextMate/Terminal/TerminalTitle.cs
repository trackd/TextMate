namespace PSTextMate.Terminal;

/// <summary>Borrowed title text; control glyphs use caller storage or a returned pooled buffer.</summary>
internal readonly ref struct TerminalTitle {
    private readonly char[]? _rented;
    internal ReadOnlySpan<char> Text { get; }

    internal TerminalTitle(ReadOnlySpan<char> source, Span<char> scratch) {
        _rented = null;
        Text = source;
        foreach (char value in source) {
            if (!char.IsControl(value))
                continue;
            if (source.Length > scratch.Length)
                scratch = _rented = ArrayPool<char>.Shared.Rent(source.Length);
            for (int index = 0; index < source.Length; index++)
                scratch[index] = char.IsControl(source[index]) ? TerminalText.Visible(source[index]) : source[index];
            Text = scratch[..source.Length];
            break;
        }
    }

    public void Dispose() {
        if (_rented is not null)
            ArrayPool<char>.Shared.Return(_rented);
    }
}
