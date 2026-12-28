namespace PSTextMate.Pager;

/// <summary>Instance boundary for terminal lifecycle, input, resizing and batched writes.</summary>
internal interface IPagerTerminal {
    TerminalGraphics Graphics => default;
    int Width { get; }
    int Height { get; }
    void Begin();
    void End();
    bool TryReadKey(out ConsoleKeyInfo key);
    void Write(ReadOnlySpan<char> text);
    void Flush();
    void Idle();
}

internal sealed class PagerTerminal(TerminalGraphics graphics = default, bool captureControlC = true,
    Func<bool>? retainedImages = null, string? pendingInput = null) : IPagerTerminal {
    private readonly VtKeyboardDecoder? _replay = pendingInput is null ? null : new();
    private int _replayed;
    public TerminalGraphics Graphics => graphics;
    public bool SupportsImages => graphics.CanDraw || retainedImages?.Invoke() == true;
    internal static bool CanDraw(IPagerTerminal terminal) => terminal is PagerTerminal owned
        ? owned.SupportsImages : terminal.Graphics.CanDraw;
    private bool _controlC;
    private bool _begun;
    private bool _kittyKeyboard;
    private bool _cursorVisible = true;
    private ConsoleModeLease? _modes;
    private PagerKeyboard? _keyboard;
    private Stream? _output;
    private Encoding? _encoding;
    public int Width => Console.WindowWidth;
    public int Height => Console.WindowHeight;

    internal static bool CanPage() => !Console.IsOutputRedirected &&
        (!Console.IsInputRedirected || PagerKeyboard.IsAvailable());

    public void Begin() {
        if (OperatingSystem.IsWindows())
            _cursorVisible = Console.CursorVisible;
        _keyboard = PagerKeyboard.Open(captureControlC);
        if (_keyboard is null) {
            _controlC = Console.TreatControlCAsInput;
            _modes = ConsoleModeLease.Enter();
        }
        _begun = true;
        _encoding = Console.OutputEncoding;
        _output = Console.OpenStandardOutput();
        if (_keyboard is null)
            Console.TreatControlCAsInput = captureControlC;
        // A streaming producer may be blocked between writes. Keep Ctrl+C as an OS signal.
        _kittyKeyboard = captureControlC && _keyboard?.UsesVt == true
            && TerminalCapabilities.Current.KittyKeyboardSupport != CapabilitySupport.Unsupported;
        VT.EnterPager(Console.Out, _kittyKeyboard);
        Flush();
    }

    public void End() {
        if (!_begun)
            return;
        try {
            VT.LeavePager(Console.Out, _cursorVisible, _kittyKeyboard);
            Flush();
        }
        finally {
            try {
                if (_keyboard is null)
                    Console.TreatControlCAsInput = _controlC;
                else
                    _keyboard.Dispose();
            }
            finally {
                _keyboard = null;
                try {
                    _modes?.Dispose();
                }
                finally {
                    _modes = null;
                    _output?.Dispose();
                    _output = null;
                    _begun = false;
                }
            }
        }
    }

    public bool TryReadKey(out ConsoleKeyInfo key) {
        if (_replay is not null && _replay.TryRead(ReadPending, out key))
            return true;
        if (_keyboard is not null)
            return _keyboard.TryReadKey(out key);
        key = default;
        if (!Console.KeyAvailable)
            return false;
        key = Console.ReadKey(true);
        return true;
    }

    private char? ReadPending() => _replayed < pendingInput!.Length ? pendingInput[_replayed++] : null;

    public void Write(ReadOnlySpan<char> text) {
        if (_output is null || _encoding is null) {
            Console.Out.Write(text);
            return;
        }
        // StreamWriter fragments Kitty APCs into character-buffer writes. On Windows a concurrent
        // console-size query can insert ConPTY cursor resynchronization between those fragments.
        // Encode the complete frame first and send it through the console stream in one write.
        lock (Console.Out) {
            Console.Out.Flush();
            TerminalFrameWriter.WriteFrame(_output, _encoding, text);
        }
    }

    public void Flush() => Console.Out.Flush();
    public void Idle() => Thread.Sleep(25);
}

internal static class TerminalPager {
    private static readonly SemaphoreSlim Sessions = new(1, 1);

    internal static void Run(PagerState state, IPagerTerminal terminal, CancellationToken cancellationToken = default) {
        if (cancellationToken.IsCancellationRequested)
            return;
        Sessions.Wait(cancellationToken);
        try {
            RunOwned(state, terminal, cancellationToken);
        }
        finally {
            Sessions.Release();
        }
    }

    private static void RunOwned(PagerState state, IPagerTerminal terminal, CancellationToken cancellationToken) {
        using var frame = new PagerFrame();
        int rendered = -1;
        try {
            terminal.Begin();
            while (!state.ExitRequested && !cancellationToken.IsCancellationRequested) {
                state.KeepImagesWhole = PagerTerminal.CanDraw(terminal);
                state.KittyUnicodePlaceholders = terminal.Graphics.KittyUnicodePlaceholders;
                state.Resize(terminal.Width, terminal.Height);
                state.RefreshSource();
                if (rendered != state.Version) {
                    frame.Draw(state, terminal);
                    rendered = state.Version;
                }
                if (terminal.TryReadKey(out ConsoleKeyInfo key)) {
                    state.Handle(key);
                    // Coalesce bursts of navigation/paste without starving resize or cancellation checks.
                    for (int pending = 0; pending < 31 && !state.ExitRequested && !cancellationToken.IsCancellationRequested; pending++) {
                        if (!terminal.TryReadKey(out key))
                            break;
                        state.Handle(key);
                    }
                }
                else {
                    terminal.Idle();
                }
            }
        }
        finally {
            try {
                // Kitty images are a layer above the text: remove ours before leaving the alternate screen.
                if (frame.HasKittyPlacements) {
                    frame.ClearGraphics(terminal);
                    terminal.Flush();
                }
            }
            finally {
                terminal.End();
            }
        }
    }
}
