namespace PSTextMate.Terminal.Images;

/// <summary>
/// Frames an encoded image file for terminals that decode it themselves. No pixels are decoded or resampled:
/// the terminal scales the image into the requested cell rectangle.
/// </summary>
internal static class TerminalImageWriter {
    private const int ChunkBytes = 3072;
    internal enum Sizing { Cells, Native, Width, Height }

    internal enum Format { Unknown, Png, Jpeg, Gif }

    internal static Format Detect(ReadOnlySpan<byte> header) =>
        header.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]) ? Format.Png
        : header.StartsWith((ReadOnlySpan<byte>)[0xff, 0xd8, 0xff]) ? Format.Jpeg
        : header.StartsWith("GIF87a"u8) || header.StartsWith("GIF89a"u8) ? Format.Gif
        : Format.Unknown;

    /// <summary>
    /// Kitty graphics: a direct PNG transfer displayed in exactly <paramref name="columns"/> x <paramref name="rows"/>
    /// cells, in 4096-character chunks, quiet, without moving the cursor. Kitty decodes PNG only.
    /// </summary>
    internal static string Kitty(ReadOnlyMemory<byte> png, int columns, int rows, Sizing sizing = Sizing.Cells) {
        ArgumentOutOfRangeException.ThrowIfLessThan(columns, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(rows, 1);
        Span<char> header = stackalloc char[128];
        WriteKittyHeader(header, columns, rows, sizing, out int headerLength);
        int chunks = Math.Max(1, checked((png.Length + ChunkBytes - 1) / ChunkBytes));
        int length = checked((png.Length + 2) / 3 * 4 + headerLength + 6 + (chunks - 1) * 13);
        return string.Create(length, (png, columns, rows, sizing), static (destination, state) => {
            int position = 0;
            do {
                int count = Math.Min(ChunkBytes, state.png.Length - position);
                bool more = position + count < state.png.Length;
                if (position == 0) {
                    WriteKittyHeader(destination, state.columns, state.rows, state.sizing, out int written);
                    destination = destination[written..];
                }
                else {
                    "\u001b_Gq=2,".CopyTo(destination);
                    destination = destination[7..];
                }
                (more ? "m=1;" : "m=0;").CopyTo(destination);
                destination = destination[4..];
                Convert.TryToBase64Chars(state.png.Span.Slice(position, count), destination, out int encoded);
                destination = destination[encoded..];
                "\u001b\\".CopyTo(destination);
                destination = destination[2..];
                position += count;
            } while (position < state.png.Length);
        });
    }

    /// <summary>iTerm2 inline image (also WezTerm, VS Code and mintty) in a cell rectangle, keeping its aspect ratio.</summary>
    internal static string InlineImage(ReadOnlyMemory<byte> image, int columns, int rows, bool pixels = false) {
        ArgumentOutOfRangeException.ThrowIfLessThan(columns, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(rows, 1);
        Span<char> header = stackalloc char[160];
        WriteInlineHeader(header, image.Length, columns, rows, pixels, out int headerLength);
        return string.Create(checked(headerLength + (image.Length + 2) / 3 * 4 + 1), (image, columns, rows, pixels), static (destination, state) => {
            WriteInlineHeader(destination, state.image.Length, state.columns, state.rows, state.pixels, out int written);
            Convert.TryToBase64Chars(state.image.Span, destination[written..^1], out _);
            destination[^1] = '\a';
        });
    }

    private static void WriteKittyHeader(Span<char> destination, int columns, int rows, Sizing sizing, out int written) {
        destination.TryWrite(CultureInfo.InvariantCulture, $"\u001b_Ga=T,f=100,t=d,q=2,C=1,", out written);
        if (sizing is Sizing.Cells or Sizing.Width) {
            destination[written..].TryWrite(CultureInfo.InvariantCulture, $"c={columns},", out int count);
            written += count;
        }
        if (sizing is Sizing.Cells or Sizing.Height) {
            destination[written..].TryWrite(CultureInfo.InvariantCulture, $"r={rows},", out int count);
            written += count;
        }
    }

    private static void WriteInlineHeader(Span<char> destination, int size, int columns, int rows, bool pixels, out int written) =>
        destination.TryWrite(CultureInfo.InvariantCulture, $"\u001b]1337;File=inline=1;size={size};width={columns}{(pixels ? "px" : "")};height={rows}{(pixels ? "px" : "")};preserveAspectRatio=1:", out written);
}
