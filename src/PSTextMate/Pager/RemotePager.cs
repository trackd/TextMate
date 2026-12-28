using System.Management.Automation.Host;
using System.Management.Automation.Remoting;

namespace PSTextMate.Pager;

/// <summary>Pages through the remoting client on the pipeline thread. A host read is blocking,
/// so request a key only when another row is ready to display.</summary>
internal sealed class RemotePager : IDisposable {
    private readonly PSHostUserInterface _ui;
    private readonly PSHostRawUserInterface? _raw;
    private readonly CancellationToken _stop;
    private readonly PagerSpool _history;
    private readonly PagerState _state;
    private readonly TextBufferWriter _line = new();
    private readonly int _pageSize;
    private int _next;
    private int _remaining;
    private int _pageStart;
    private readonly Dictionary<char, int> _marks = [];
    private int _previous;
    private bool _interactive;
    private string? _query;
    private int _searchStart;
    private TextStyle _style = TextStyle.Plain;
    internal bool Quit { get; private set; }
    internal int Width => _state.Width;

    // Start-Job uses the out-of-process server. SSH remoting uses -sshs and can read keys.
    private static readonly bool IsBackgroundJob = Environment.GetCommandLineArgs().Skip(1).Any(argument =>
        argument.Equals("-s", StringComparison.OrdinalIgnoreCase) || argument.Equals("-servermode", StringComparison.OrdinalIgnoreCase));

    internal static bool IsRemote(PSCmdlet cmdlet) =>
        cmdlet.Host.Name == "ServerRemoteHost" && cmdlet.SessionState.PSVariable.GetValue("PSSenderInfo") is PSSenderInfo;

    internal RemotePager(PSHostUserInterface ui, CancellationToken stop, bool plainText = false, string? search = null) {
        _ui = ui;
        _stop = stop;
        int width = 80;
        try {
            _raw = ui.RawUI;
            if (_raw is not null) {
                Size size = _raw.WindowSize;
                width = Math.Clamp(size.Width, 8, 32767);
                _interactive = size.Height > 1 && !IsBackgroundJob;
                _pageSize = Math.Clamp(size.Height - 1, 1, 32767);
            }
        }
        catch (Exception error) when (Unsupported(error)) {
            _interactive = false;
        }
        _remaining = _pageSize;
        _history = new PagerSpool(stop);
        _state = new PagerState(_history) { PlainText = plainText || !ui.SupportsVirtualTerminal };
        _state.Resize(width, Math.Max(2, _pageSize + 1));
        if (_interactive && !string.IsNullOrEmpty(search)) {
            _lastSearch = _query = search;
            _state.SetQuery(search);
        }
    }

    private static bool Unsupported(Exception error) => error is HostException or NotSupportedException
        or NotImplementedException or PSNotImplementedException or InvalidOperationException or RemoteException;

    internal void Append(string text) {
        if (Quit)
            return;
        using var parser = new VTParser(_style);
        parser.Append(text);
        _style = parser.CurrentStyle;
        _history.Append(parser.Build(text), TextStyle.Plain);
        Display();
    }

    internal void Append(HighlightedDocument document, RendererOptions options = default) {
        if (Quit)
            return;
        var view = new TextMateView(document, options with { SuppressImages = true });
        _history.Append(view.Layout(_state.Width));
        Display();
    }

    internal void Complete() {
        _history.Complete();
        Display();
    }

    private void Display() {
        if (_state.Query.Length != 0) {
            _state.RefreshSource();
            if (_query is not null && _searchStart == 0) {
                if (_state.Hits.Count > 0) {
                    Jump(_state.Hits[0].Line);
                    _query = null;
                }
                else if (!_history.IsComplete)
                    return;
                else {
                    _ui.WriteLine("No match.");
                    _query = null;
                }
            }
        }
        while (!Quit) {
            _stop.ThrowIfCancellationRequested();
            if (_query is not null) {
                while (_searchStart < _history.LineCount) {
                    PagerLine row = _history.ReadLine(_searchStart++);
                    if (row.Document.Text.AsSpan(row.Line.Start, row.Line.Length).Contains(_query, StringComparison.OrdinalIgnoreCase)) {
                        Jump(_searchStart - 1);
                        _query = null;
                        break;
                    }
                    _stop.ThrowIfCancellationRequested();
                }
                if (_query is not null) {
                    if (!_history.IsComplete)
                        return;
                    _ui.WriteLine("No match.");
                    _query = null;
                }
            }
            if (_next >= _history.LineCount)
                return;
            if (_interactive && _remaining == 0) {
                Prompt();
                continue;
            }
            _line.Clear();
            PagerFrame.RenderLine(_state, _next++, _line);
            _ui.WriteLine(_line.ToString());
            if (_interactive)
                _remaining--;
        }
    }

    private string _lastSearch = string.Empty;

    private void Prompt() {
        _ui.Write("Space next  Enter line  b back  / search  n/N repeat  m mark  ' jump  q quit");
        try {
            while (true) {
                _stop.ThrowIfCancellationRequested();
                KeyInfo key = _raw!.ReadKey(ReadKeyOptions.NoEcho | ReadKeyOptions.IncludeKeyDown);
                _stop.ThrowIfCancellationRequested();
                switch (key.Character) {
                    case 'm' or '\'':
                        KeyInfo label = _raw.ReadKey(ReadKeyOptions.NoEcho | ReadKeyOptions.IncludeKeyDown);
                        _stop.ThrowIfCancellationRequested();
                        if (key.Character == 'm' && char.IsAsciiLetter(label.Character))
                            _marks[label.Character] = _pageStart;
                        else if (key.Character == '\'' && label.Character == '\'')
                            Jump(_previous);
                        else if (key.Character == '\'' && _marks.TryGetValue(label.Character, out int mark))
                            Jump(mark);
                        if (_remaining == 0)
                            continue;
                        break;
                    case 'q' or 'Q' or '\u001b':
                        Quit = true;
                        break;
                    case ' ':
                        _pageStart = _next;
                        _remaining = _pageSize;
                        break;
                    case '\r' or '\n':
                        _remaining = 1;
                        break;
                    case 'b' or 'B':
                        Jump(Math.Max(0, _pageStart - _pageSize));
                        break;
                    case '/':
                        _ui.WriteLine();
                        _ui.Write("/");
                        _lastSearch = _ui.ReadLine() ?? string.Empty;
                        _state.SetQuery(string.Empty);
                        if (_lastSearch.Length == 0)
                            return;
                        _query = _lastSearch;
                        _searchStart = _next;
                        return;
                    case 'n' when _lastSearch.Length != 0:
                        _query = _lastSearch;
                        _searchStart = _next;
                        break;
                    case 'N' when _lastSearch.Length != 0:
                        for (int index = _pageStart - 1; index >= 0; index--) {
                            PagerLine row = _history.ReadLine(index);
                            if (row.Document.Text.AsSpan(row.Line.Start, row.Line.Length).Contains(_lastSearch, StringComparison.OrdinalIgnoreCase)) {
                                Jump(index);
                                break;
                            }
                        }
                        break;
                    default:
                        continue;
                }
                _ui.WriteLine();
                return;
            }
        }
        catch (Exception error) when (Unsupported(error)) {
            _interactive = false;
            _ui.WriteLine();
        }
    }

    private void Jump(int index) {
        _previous = _pageStart;
        _pageStart = _next = index;
        _remaining = _pageSize;
    }

    public void Dispose() {
        _line.Dispose();
        _history.Dispose();
    }
}
