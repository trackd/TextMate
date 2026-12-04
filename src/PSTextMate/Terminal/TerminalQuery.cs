using System.Diagnostics;

namespace PSTextMate.Terminal;

/// <summary>The console as seen by a terminal query. Tests substitute a scripted terminal.</summary>
internal interface ITerminalQueryTransport {
    bool IsRedirected { get; }
    bool KeyAvailable { get; }
    long ElapsedMilliseconds { get; }
    char Read();
    void Write(string text);
    void Wait();
    IDisposable? EnterQueryMode();
}

internal sealed class ConsoleQueryTransport : ITerminalQueryTransport {
    private readonly Stopwatch _timer = Stopwatch.StartNew();
    public bool IsRedirected => Console.IsInputRedirected || Console.IsOutputRedirected;
    public bool KeyAvailable => Console.KeyAvailable;
    public long ElapsedMilliseconds => _timer.ElapsedMilliseconds;
    public char Read() => Console.ReadKey(intercept: true).KeyChar;
    public void Write(string text) {
        Console.Out.Write(text);
        Console.Out.Flush();
    }
    public void Wait() => Thread.Sleep(1);
    public IDisposable? EnterQueryMode() => ConsoleModeLease.EnterQuery();
}

/// <summary>
/// One bounded batch of terminal queries, ported from the Sixel module. Device attributes (DA1) come last and
/// fence the batch: every terminal answers them, so once they arrive no late reply can reach the line editor.
/// One batch, one timeout, no retry.
/// </summary>
internal static class TerminalQuery {
    internal const int TimeoutMilliseconds = 1500;
    internal const uint KittyQueryId = 31;

    /// <summary>Kitty graphics query, XTVERSION, cell size, window pixels, window cells, then DA1.</summary>
    internal const string Probe = "\u001b_Gi=31,s=1,v=1,a=q,t=d,f=24;AAAA\u001b\\"
        + "\u001b_Ga=q,i=32,e=p,x=1,y=1,w=1,h=1,C=1,U=1\u001b\\"
        + "\u001b_Ga=q,i=33,e=p,P=1,Q=1,H=1,V=1\u001b\\"
        + "\u001b_Ga=q,i=34,e=T,f=100,t=d,o=z,s=1,v=1,U=1\u001b\\"
        + "\u001b_Ga=q,i=35,e=a\u001b\\\u001b_Ga=q,i=36,e=f\u001b\\\u001b_Ga=q,i=37,e=c\u001b\\"
        + "\u001b[>q\u001b[16t\u001b[14t\u001b[18t\u001b[c";

    /// <summary>The replies, ending with DA1; empty when the terminal did not answer in time or input was lost.</summary>
    internal static string Read(ITerminalQueryTransport transport) {
        try {
            // Pending input belongs to the user: never drain it to make room for replies.
            if (transport.IsRedirected || transport.KeyAvailable)
                return string.Empty;
            using IDisposable? mode = transport.EnterQueryMode();
            var result = new StringBuilder();
            var sequence = new StringBuilder();
            long started = transport.ElapsedMilliseconds;
            transport.Write(Probe);
            while (transport.ElapsedMilliseconds - started < TimeoutMilliseconds) {
                if (!transport.KeyAvailable) {
                    transport.Wait();
                    continue;
                }
                char value = transport.Read();
                if (sequence.Length == 0 && value != '\u001b')
                    return string.Empty; // The user typed: input ownership was lost.
                sequence.Append(value);
                if (sequence.Length > 4096)
                    return string.Empty;
                if (!IsComplete(sequence))
                    continue;
                string reply = sequence.ToString();
                sequence.Clear();
                result.Append(reply);
                if (reply.StartsWith("\u001b[?", StringComparison.Ordinal) && reply[^1] == 'c')
                    return result.ToString();
            }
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
        if (sequence[1] == '[')
            return last is >= '@' and <= '~';
        return (last == '\\' && sequence[length - 2] == '\u001b') || (sequence[1] == ']' && last == '\a');
    }

    /// <summary>What a probe reply proves. Null fields were not answered.</summary>
    internal sealed record Result(bool? Kitty, bool? Sixel, bool? GoodImage, string? Identity, int CellWidth, int CellHeight) {
        internal KittyFeatures Features { get; init; }
        internal KittyFeatures KnownFeatures { get; init; }
    }

    internal static Result Parse(ReadOnlySpan<char> response) {
        bool? kitty = null, sixel = null, good = null;
        KittyFeatures features = KittyFeatures.None, known = KittyFeatures.None;
        bool animation = false, frames = false, placeholders = false;
        string? identity = null;
        int cellWidth = 0, cellHeight = 0, pixelWidth = 0, pixelHeight = 0, columns = 0, rows = 0;
        foreach (Range range in response.Split('\u001b')) {
            ReadOnlySpan<char> segment = response[range];
            if (segment.StartsWith("_G", StringComparison.Ordinal)) {
                int separator = segment.IndexOf(';');
                if (separator <= 2)
                    continue;
                ReadOnlySpan<char> controls = segment[2..separator];
                if (!ValidControls(controls) || !uint.TryParse(Value(controls, 'i'), out uint id))
                    continue;
                bool ok = segment[(separator + 1)..].SequenceEqual("OK");
                if (id == KittyQueryId) {
                    kitty = ok;
                    continue;
                }
                if (!ok)
                    continue;
                ReadOnlySpan<char> action = Value(controls, 'e');
                if (id == 32 && action.SequenceEqual("p")) {
                    placeholders |= Value(controls, 'U').SequenceEqual("1");
                    Assess(KittyFeatures.UnicodePlaceholders, Value(controls, 'U').SequenceEqual("1"));
                    Assess(KittyFeatures.CursorMovementPolicy, Value(controls, 'C').SequenceEqual("1"));
                    Assess(KittyFeatures.SourceRectangle, Value(controls, 'x').SequenceEqual("1") && Value(controls, 'y').SequenceEqual("1")
                        && Value(controls, 'w').SequenceEqual("1") && Value(controls, 'h').SequenceEqual("1"));
                }
                else if (id == 33 && action.SequenceEqual("p")) {
                    Assess(KittyFeatures.RelativePlacements, Value(controls, 'P').SequenceEqual("1") && Value(controls, 'Q').SequenceEqual("1")
                        && Value(controls, 'H').SequenceEqual("1") && Value(controls, 'V').SequenceEqual("1"));
                }
                else if (id == 34 && action.SequenceEqual("T")) {
                    placeholders |= Value(controls, 'U').SequenceEqual("1");
                    if ((features & KittyFeatures.UnicodePlaceholders) == 0)
                        Assess(KittyFeatures.UnicodePlaceholders, Value(controls, 'U').SequenceEqual("1"));
                    Assess(KittyFeatures.Png, Value(controls, 'f').SequenceEqual("100"));
                    Assess(KittyFeatures.Deflate, Value(controls, 'o').SequenceEqual("z"));
                }
                else if (id == 35 && action.SequenceEqual("a")) animation = true;
                else if (id == 36 && action.SequenceEqual("f")) frames = true;
                else if (id == 37 && action.SequenceEqual("c")) Assess(KittyFeatures.FrameComposition, true);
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
        if (kitty is null && sixel is not null)
            kitty = false;
        if (animation && frames) Assess(KittyFeatures.Animation, true);
        if (placeholders) Assess(KittyFeatures.UnicodePlaceholders, true);
        return new(kitty, sixel, good, identity, cellWidth, cellHeight) { Features = features, KnownFeatures = known };

        void Assess(KittyFeatures feature, bool supported) {
            known |= feature;
            if (supported) features |= feature;
            else features &= ~feature;
        }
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

    private static ReadOnlySpan<char> Value(ReadOnlySpan<char> controls, char key) {
        foreach (Range range in controls.Split(',')) {
            ReadOnlySpan<char> entry = controls[range];
            if (entry.Length >= 3 && entry[0] == key && entry[1] == '=')
                return entry[2..];
        }
        return default;
    }

    private static bool ValidControls(ReadOnlySpan<char> controls) {
        ulong seen = 0;
        foreach (Range range in controls.Split(',')) {
            ReadOnlySpan<char> entry = controls[range];
            if (entry.Length < 3 || entry[1] != '=' || !char.IsAsciiLetter(entry[0])) return false;
            ulong bit = 1UL << (entry[0] - 'A');
            if ((seen & bit) != 0) return false;
            seen |= bit;
        }
        return true;
    }
}
