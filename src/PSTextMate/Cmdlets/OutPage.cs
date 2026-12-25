namespace PSTextMate.Commands;

/// <summary>Pages highlighted documents or streams ordinary PowerShell output into disk-backed history.</summary>
[Cmdlet(VerbsData.Out, "Page", HelpUri = "https://x64.se/TextMate/cmdlets/out-page/")]
[Alias("page")]
[OutputType(typeof(void))]
public sealed class OutPageCmdlet : PSCmdlet, IDisposable {
    // PowerShell help passes the entire PAGER argument string as a single positional value.
    [Parameter(ValueFromRemainingArguments = true, DontShow = true, Position = 0)]
    public PSObject[]? EaterOfArgs { get; set; }

    [Parameter(Mandatory = true, ValueFromPipeline = true)]
    [AllowNull]
    public PSObject? InputObject { get; set; }

    [Parameter]
    [ValidateNotNull]
    public PagingOptions? PagingOptions { get; set; }

    // PSStyle.Instance is process-wide; each formatter must restore the value it actually inherited.
    private static readonly Lock FormatterGate = new();
    private SteppablePipeline? _formatter;
    private StreamingPager? _pager;
    private PagerSpool? _preview;
    private RemotePager? _remote;
    private string? _pendingInput;
    private HighlightedDocument? _pendingDocument;
    private TextStyle _style = TextStyle.Plain;
    private bool _redirected;
    private bool _wrote;
    private int _width;
    private int _disposed;
    // Set when the user closed the pager while input was still arriving.
    private bool _closed;

    private bool SkipShortPage => PagingOptions is { QuitIfOneScreen: true, Follow: false };

    protected override void BeginProcessing() {
        if (PagingOptions?.Search is { Length: > PagerState.MaxQueryLength } search)
            ThrowTerminatingError(new ErrorRecord(new ArgumentException($"Search accepts up to {PagerState.MaxQueryLength} characters."),
                "PagerSearchTooLong", ErrorCategory.InvalidArgument, search));
        if (RemotePager.IsRemote(this)) {
            _remote = new RemotePager(Host.UI, PipelineStopToken, search: PagingOptions?.Search);
            _width = _remote.Width;
            return;
        }
        _redirected = !PagerTerminal.CanPage();
        // Before the pager thread owns keyboard input: later image sizing only reads the cached result.
        if (!_redirected)
            _pendingInput = TerminalCapabilities.Prepare(this, paging: true);
        _width = 80;
        try {
            int width = Host.UI.RawUI.WindowSize.Width;
            if (width > 0)
                _width = width;
        }
        catch (Exception error) when (error is System.Management.Automation.Host.HostException or NotImplementedException
            or NotSupportedException or InvalidOperationException or IOException) {

        }
    }

    protected override void ProcessRecord() {
        if (_closed)
            return;
        try {
            PipelineStopToken.ThrowIfCancellationRequested();
            if (InputObject is not { BaseObject: { } value } input)
                return;
            if (_pendingDocument is { } pending) {
                _pendingDocument = null;
                Emit(pending);
            }
            if (OutputRenderer.TryGetDocument(value, out HighlightedDocument? document)) {
                FlushFormatter();
                if (!_wrote && !_redirected && _remote is null && !SkipShortPage && PagingOptions?.Follow != true)
                    _pendingDocument = document;
                else
                    Emit(document!);
            }
            else if (value is string text) {
                FlushFormatter();
                Emit(text);
            }
            else {
                WriteFormatted(FormatInput(input));
            }
            if (_remote?.Quit == true) {
                _closed = true;
                StopUpstreamCommands();
            }
        }
        catch (OperationCanceledException) when (ClosedByUser) {
            _closed = true;
            StopUpstreamCommands();
        }
        catch (OperationCanceledException) {
            throw new PipelineStoppedException();
        }
        catch (IOException error) {
            ThrowTerminatingError(new ErrorRecord(error, "PagerFailed", ErrorCategory.WriteError, this));
        }
    }

    private static void WritePreview(PagerState state) {
        using var buffer = new TextBufferWriter();
        for (int index = 0; index < state.LineCount; index++) {
            buffer.Clear();
            PagerFrame.RenderLine(state, index, buffer);
            Console.Out.WriteLine(buffer.WrittenSpan);
        }
    }

    private PagerSpool Preview() {
        if (_preview is null) {
            _preview = new PagerSpool(PipelineStopToken);
            _preview.SetWidth(PagingOptions?.Wrap == false ? int.MaxValue : Math.Max(1, Console.WindowWidth - 1));
        }
        return _preview;
    }

    private void StartIfFull() {
        PagerSpool history = _preview!;
        if (history.ImageCount == 0) {
            if (history.LineCount < Console.WindowHeight - 2)
                return;
            var state = new PagerState(history, PagingOptions);
            state.Resize(Console.WindowWidth, Console.WindowHeight);
            if (state.LineCount <= state.ContentRows)
                return;
        }
        StartPager(history);
    }

    private void StartPager(PagerSpool history) {
        _pager = new StreamingPager(PipelineStopToken, pendingInput: _pendingInput, history: history, options: PagingOptions);
        _preview = null;
    }

    // The pager ended while this command was not being stopped: the user quit before the input finished.
    private bool ClosedByUser => _pager?.Quit == true && !PipelineStopToken.IsCancellationRequested;

    private void StopUpstreamCommands() {
        if (PipelineControl.CreateStopUpstream(this) is { } stop)
            throw stop;
        // Without the engine type, the remaining input is discarded; the caller's script continues either way.
    }

    private void WriteFormatted(Array values) {
        foreach (object? value in values)
            Emit(PSObject.AsPSObject(value).ToString());
    }

    private void FlushFormatter() {
        if (_formatter is null)
            return;
        try {
            WriteFormatted(FormatInput(null));
        }
        finally {
            _formatter.Dispose();
            _formatter = null;
        }
    }

    private Array FormatInput(PSObject? input) {
        lock (FormatterGate)
            return FormatInputCore(input);
    }

    private Array FormatInputCore(PSObject? input) {
        OutputRendering previous = PSStyle.Instance.OutputRendering;
        try {
            // Out-String removes styles in Host mode even when the pager owns an interactive terminal.
            // Limit the override to formatter execution so upstream producers keep their own preference.
            PSStyle.Instance.OutputRendering = OutputRendering.Ansi;
            if (input is null)
                return _formatter!.End();
            if (_formatter is null) {
                string command = "Microsoft.PowerShell.Utility\\Out-String -Stream -Width " + _width.ToString(CultureInfo.InvariantCulture);
                _formatter = ScriptBlock.Create(command).GetSteppablePipeline(CommandOrigin.Internal);
                _formatter.Begin(true);
            }
            return _formatter.Process(input);
        }
        finally {
            PSStyle.Instance.OutputRendering = previous;
        }
    }

    private void Emit(string text) {
        if (_remote is not null) {
            _remote.Append(text);
        }
        else if (!_redirected && SkipShortPage && _pager is null) {
            Preview().Append(text);
            StartIfFull();
        }
        else if (!_redirected) {
            (_pager ??= new StreamingPager(PipelineStopToken, pendingInput: _pendingInput, options: PagingOptions)).Append(text);
        }
        else {
            if (!TerminalText.HasControls(text) && !text.AsSpan().Contains('\t') && !text.AsSpan().Contains('\r')) {
                Console.Out.Write(text.AsSpan());
                Console.Out.WriteLine();
                Console.Out.Flush();
                _wrote = true;
                return;
            }
            using var parser = new VTParser(_style);
            parser.Append(text);
            HighlightedDocument document = parser.Build(text);
            _style = parser.CurrentStyle;
            WriteRedirected(document);
        }
        _wrote = true;
    }

    private void Emit(HighlightedDocument document) {
        if (_remote is not null) {
            _remote.Append(document);
            return;
        }
        int width = _redirected ? _width : Math.Max(1, Console.WindowWidth);
        int height = _redirected ? 0 : Math.Max(1, Console.WindowHeight - 6);
        var view = new TextMateView(document);
        // The spool needs logical lines so it can rewrap them when the viewport or wrap mode changes.
        int layoutWidth = !_redirected && view.CanUnwrap ? int.MaxValue : Math.Max(1, width - 1);
        document = view.Layout(layoutWidth, height);
        if (_redirected)
            WriteRedirected(document);
        else if (SkipShortPage && _pager is null) {
            Preview().Append(document);
            StartIfFull();
        }
        else
            (_pager ??= new StreamingPager(PipelineStopToken, pendingInput: _pendingInput, options: PagingOptions)).Append(document);
        _wrote = true;
    }

    private static void WriteRedirected(HighlightedDocument document) {
        document.WriteTo(Console.Out, ansi: false);
        Console.Out.WriteLine();
        Console.Out.Flush();
    }

    protected override void EndProcessing() {
        try {
            if (_closed)
                return;
            if (_pendingDocument is { } document) {
                if (TextPager.Show(document, default, plainText: false, PipelineStopToken, _pendingInput, PagingOptions))
                    throw new PipelineStoppedException();
                _pendingDocument = null;
            }
            FlushFormatter();
            _remote?.Complete();
            if (_preview is not null) {
                var state = new PagerState(_preview, PagingOptions);
                state.Resize(Console.WindowWidth, Console.WindowHeight);
                if (state.LineCount <= state.ContentRows && state.ImageCount == 0 && state.FitsWidth())
                    WritePreview(state);
                else
                    StartPager(_preview);
            }
            _pager?.Complete();
        }
        catch (OperationCanceledException) when (ClosedByUser) {
            // Quitting while the last formatted lines arrive ends the command normally.
        }
        catch (OperationCanceledException) {
            throw new PipelineStoppedException();
        }
        catch (IOException error) {
            ThrowTerminatingError(new ErrorRecord(error, "PagerFailed", ErrorCategory.WriteError, this));
        }
        finally {
            Dispose();
        }
    }

    public void Dispose() {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;
        try {
            _formatter?.Dispose();
        }
        finally {
            _formatter = null;
            try {
                _remote?.Dispose();
                _preview?.Dispose();
                _pager?.Dispose();
            }
            finally {
                _pager = null;
            }
        }
    }
}
