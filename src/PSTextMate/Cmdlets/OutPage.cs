namespace PSTextMate.Commands;

/// <summary>Pages highlighted documents or streams ordinary PowerShell output into disk-backed history.</summary>
[Cmdlet(VerbsData.Out, "Page")]
[Alias("page")]
[OutputType(typeof(void))]
public sealed class OutPageCmdlet : PSCmdlet, IDisposable {
    // PSStyle.Instance is process-wide; each formatter must restore the value it actually inherited.
    private static readonly Lock FormatterGate = new();
    private readonly CancellationTokenSource _cancellation = new();
    private SteppablePipeline? _formatter;
    private StreamingPager? _pager;
    private HighlightedDocument? _pendingDocument;
    private TextStyle _style = TextStyle.Plain;
    private bool _redirected;
    private bool _wrote;
    private int _width;
    private int _disposed;
    // Set when the user closed the pager while input was still arriving.
    private bool _closed;

    [Parameter(ValueFromRemainingArguments = true, DontShow = true, Position = 0)]
    public PSObject[]? EaterOfArgs { get; set; }

    [Parameter(Mandatory = true, ValueFromPipeline = true)]
    [AllowNull]
    public PSObject? InputObject { get; set; }

    protected override void BeginProcessing() {
        _redirected = Console.IsInputRedirected || Console.IsOutputRedirected;
        // Before the pager thread owns keyboard input: later image sizing only reads the cached result.
        TerminalCapabilities.Prepare(this);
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
        if (_closed || InputObject?.BaseObject is not { } value)
            return;
        try {
            _cancellation.Token.ThrowIfCancellationRequested();
            if (_pendingDocument is { } pending) {
                _pendingDocument = null;
                Emit(pending);
            }
            if (OutputRenderer.TryGetDocument(value, out HighlightedDocument? document)) {
                FlushFormatter();
                if (!_wrote && !_redirected)
                    _pendingDocument = document;
                else
                    Emit(document!);
            }
            else if (value is string text) {
                FlushFormatter();
                Emit(text);
            }
            else {
                WriteFormatted(FormatInput(InputObject));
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

    // The pager ended while this command was not being stopped: the user quit before the input finished.
    private bool ClosedByUser => _pager is not null && !_cancellation.IsCancellationRequested;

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
        if (!_redirected) {
            (_pager ??= new StreamingPager(_cancellation.Token)).Append(text);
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
        int width = _redirected ? _width : Math.Max(1, Console.WindowWidth);
        int height = _redirected ? 0 : Math.Max(1, Console.WindowHeight - 6);
        document = new TextMateView(document).Layout(Math.Max(1, width - 1), height);
        if (_redirected)
            WriteRedirected(document);
        else
            (_pager ??= new StreamingPager(_cancellation.Token)).Append(document);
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
                TextPager.Show(document, cancellationToken: _cancellation.Token);
                _pendingDocument = null;
            }
            FlushFormatter();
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

    protected override void StopProcessing() {
        try {
            _cancellation.Cancel();
        }
        catch (ObjectDisposedException) {
            // StopProcessing can race with EndProcessing's final cleanup.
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
                _pager?.Dispose();
            }
            finally {
                _pager = null;
                _cancellation.Dispose();
            }
        }
    }
}
