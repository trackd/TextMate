using System.Diagnostics;

namespace PSTextMate.Terminal;

/// <summary>The console as seen by a terminal query. Tests substitute a scripted terminal.</summary>
internal interface ITerminalQueryTransport {
    bool IsRedirected { get; }
    bool KeyAvailable { get; }
    long ElapsedMilliseconds { get; }
    char? Read();
    void Write(string text);
    void Wait();
    IDisposable? EnterQueryMode();
    bool SaveInput(string text) => false;
    bool MayReplyAfterDa1 => false;
}

internal sealed class ConsoleQueryTransport(PagerKeyboard? keyboard = null) : ITerminalQueryTransport {
    private StringBuilder? _pending;
    internal string? PendingInput => _pending?.ToString();
    public bool MayReplyAfterDa1 => OperatingSystem.IsWindows();

    public bool SaveInput(string text) {
        if (keyboard is null)
            return false;
        (_pending ??= new StringBuilder()).Append(text);
        return true;
    }
    private readonly Stopwatch _timer = Stopwatch.StartNew();
    public bool IsRedirected => Console.IsOutputRedirected || keyboard is null && Console.IsInputRedirected;
    public bool KeyAvailable => keyboard?.HasInput ?? Console.KeyAvailable;
    public long ElapsedMilliseconds => _timer.ElapsedMilliseconds;
    public char? Read() => keyboard is null ? Console.ReadKey(intercept: true).KeyChar : keyboard.ReadCharacter();
    public void Write(string text) {
        Console.Out.Write(text);
        Console.Out.Flush();
    }
    public void Wait() => Thread.Sleep(1);
    public IDisposable? EnterQueryMode() => keyboard is null ? ConsoleModeLease.EnterQuery() : null;
}

/// <summary>
/// One bounded batch of terminal queries, ported from the Sixel module. Device attributes (DA1) come last.
/// ConPTY may answer DA1 before the outer terminal replies to the keyboard query.
/// One batch, one timeout, no retry.
/// </summary>
internal static class TerminalQuery {
    internal const int TimeoutMilliseconds = 1500;

    /// <summary>Query keyboard flags immediately before DA1 so its reply bounds the keyboard test.</summary>
    internal const string Probe = KittyFeatureProbe.Query + "\u001b[16t\u001b[14t\u001b[18t\u001b[?u\u001b[c";

    /// <summary>The replies, including DA1, or an empty string if the query was interrupted or timed out.</summary>
    internal static string Read(ITerminalQueryTransport transport) {
        try {
            // Pending input belongs to the user: never drain it to make room for replies.
            if (transport.IsRedirected || transport.KeyAvailable)
                return string.Empty;
            using IDisposable? mode = transport.EnterQueryMode();
            var result = new StringBuilder();
            var sequence = new StringBuilder();
            long deadline = transport.ElapsedMilliseconds + TimeoutMilliseconds;
            bool keyboardReply = false;
            bool deviceAttributes = false;
            transport.Write(Probe);
            while (transport.ElapsedMilliseconds < deadline) {
                if (!transport.KeyAvailable) {
                    transport.Wait();
                    continue;
                }
                if (transport.Read() is not char value)
                    continue;
                // A user can press Escape and type before the next reply arrives.
                if (sequence.Length == 1 && value is not ('[' or 'O' or 'P' or ']' or '_' or '^' or 'X')
                    && transport.SaveInput("\u001b"))
                    sequence.Clear();
                if (sequence.Length == 0 && value != '\u001b') {
                    if (!transport.SaveInput(value.ToString()))
                        return string.Empty;
                    continue;
                }
                sequence.Append(value);
                if (sequence.Length > 4096)
                    return string.Empty;
                if (!IsComplete(sequence))
                    continue;
                string reply = sequence.ToString();
                sequence.Clear();
                if (reply.StartsWith("\u001bO", StringComparison.Ordinal) && transport.SaveInput(reply))
                    continue;
                if (reply.StartsWith("\u001b[", StringComparison.Ordinal) && !reply.StartsWith("\u001b[?", StringComparison.Ordinal)
                    && reply[^1] != 't' && transport.SaveInput(reply))
                    continue;
                result.Append(reply);
                if (!reply.StartsWith("\u001b[?", StringComparison.Ordinal))
                    continue;
                if (reply[^1] == 'u')
                    keyboardReply = true;
                if (reply[^1] == 'c') {
                    deviceAttributes = true;
                    // ConPTY can answer DA1 itself before the outer terminal sees CSI ? u.
                    if (transport.MayReplyAfterDa1)
                        deadline = Math.Min(deadline, transport.ElapsedMilliseconds + 60);
                }
                if (deviceAttributes && (keyboardReply || !transport.MayReplyAfterDa1))
                    return result.ToString();
            }
            if (sequence.Length == 1 && sequence[0] == '\u001b')
                transport.SaveInput("\u001b");
            if (deviceAttributes)
                return result.ToString();
        }
        catch (InvalidOperationException) {
        }
        catch (IOException) {
        }
        return string.Empty;
    }

    private static bool IsComplete(StringBuilder sequence) {
        int length = sequence.Length;
        if (length < 3)
            return false;
        char last = sequence[length - 1];
        if (sequence[1] is '[' or 'O')
            return last is >= '@' and <= '~';
        return (last == '\\' && sequence[length - 2] == '\u001b') || (sequence[1] == ']' && last == '\a');
    }

    /// <summary>What a probe reply proves. Null fields were not answered.</summary>
    internal sealed record Result(bool? Kitty, bool? Sixel, bool? GoodImage, string? Identity, int CellWidth, int CellHeight) {
        internal KittyFeatures Features { get; init; }
        internal KittyFeatures KnownFeatures { get; init; }
        internal int? KeyboardFlags { get; init; }
    }

    internal static Result Parse(ReadOnlySpan<char> response) {
        bool? sixel = null, good = null;
        int? keyboardFlags = null;
        KittyCapabilities kitty = default;
        string? identity = null;
        int cellWidth = 0, cellHeight = 0, pixelWidth = 0, pixelHeight = 0, columns = 0, rows = 0;
        foreach (Range range in response.Split('\u001b')) {
            ReadOnlySpan<char> segment = response[range];
            if (segment.StartsWith("_G", StringComparison.Ordinal)) {
                KittyFeatureProbe.Read(segment, ref kitty);
            }
            else if (segment.StartsWith("[?", StringComparison.Ordinal) && segment.EndsWith('u')
                && int.TryParse(segment[2..^1], NumberStyles.None, CultureInfo.InvariantCulture, out int flags)) {
                keyboardFlags = flags;
            }
            else if (segment.StartsWith("[?", StringComparison.Ordinal) && segment.EndsWith('c')) {
                sixel = good = false;
                bool first = true;
                ReadOnlySpan<char> attributes = segment[2..^1];
                foreach (Range attribute in attributes.Split(';')) {
                    if (first) { first = false; continue; }
                    if (attributes[attribute].SequenceEqual("4")) sixel = true;
                    if (attributes[attribute].SequenceEqual("90")) good = true;
                }
            }
            else if (segment.StartsWith("P>|", StringComparison.Ordinal)) {
                identity = segment[3..].ToString();
            }
            else if (TryParseSize(segment, '6', out int height, out int width)) {
                (cellWidth, cellHeight) = (width, height);
            }
            else if (TryParseSize(segment, '4', out height, out width)) {
                (pixelWidth, pixelHeight) = (width, height);
            }
            else if (TryParseSize(segment, '8', out height, out width)) {
                (columns, rows) = (width, height);
            }
        }
        // Without a cell size report, derive it from the window's pixels and cells.
        if (cellWidth <= 0 && columns > 0 && rows > 0 && pixelWidth >= columns && pixelHeight >= rows)
            (cellWidth, cellHeight) = (pixelWidth / columns, pixelHeight / rows);
        // The kitty reply is only conclusive once the fence arrived; a missing reply then means no support.
        bool? transmission = kitty.Transmission ?? (sixel is not null ? false : null);
        return new(transmission, sixel, good, identity, cellWidth, cellHeight) {
            Features = kitty.Supported, KnownFeatures = kitty.Known, KeyboardFlags = keyboardFlags
        };
    }

    // CSI report ; height ; width t
    private static bool TryParseSize(ReadOnlySpan<char> segment, char report, out int height, out int width) {
        height = width = 0;
        if (segment.Length < 6 || segment[0] != '[' || segment[1] != report || segment[2] != ';' || segment[^1] != 't')
            return false;
        ReadOnlySpan<char> parts = segment[3..^1];
        int separator = parts.IndexOf(';');
        return separator > 0
            && int.TryParse(parts[..separator], NumberStyles.None, CultureInfo.InvariantCulture, out height)
            && int.TryParse(parts[(separator + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out width)
            && height > 0 && width > 0;
    }
}
