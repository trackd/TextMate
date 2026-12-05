namespace PSTextMate.Terminal;

/// <summary>Writes complete terminal frames without StreamWriter fragmentation.</summary>
internal sealed class TerminalFrameWriter : TextWriter {
    internal static readonly TerminalFrameWriter ConsoleOutput = new();
    public override Encoding Encoding => Console.OutputEncoding;

    public override void Write(ReadOnlySpan<char> frame) {
        lock (Console.Out) {
            Console.Out.Flush();
            using Stream output = Console.OpenStandardOutput();
            WriteFrame(output, Encoding, frame);
            output.Flush();
        }
    }

    internal static void WriteFrame(Stream output, Encoding encoding, ReadOnlySpan<char> frame) {
        byte[] buffer = ArrayPool<byte>.Shared.Rent(encoding.GetMaxByteCount(frame.Length));
        try {
            int written = encoding.GetBytes(frame, buffer);
            output.Write(buffer.AsSpan(0, written));
        }
        finally {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}
