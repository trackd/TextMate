using System.Management.Automation.Runspaces;

namespace PSTextMate.Terminal;

/// <summary>Warns once per runspace/encoding without modifying the caller's console settings.</summary>
internal sealed class ConsoleEncodingWarning {
    private static readonly ConditionalWeakTable<Runspace, ConsoleEncodingWarning> Sessions = new();
    private static readonly ConsoleEncodingWarning Fallback = new();
    private int _warnedCodePage;

    internal bool ShouldWarn(int codePage) {
        int previous = Interlocked.Exchange(ref _warnedCodePage, codePage);
        return codePage != Encoding.UTF8.CodePage && previous != codePage;
    }

    internal static string Message(Encoding encoding) =>
        $"TextMate detected non-UTF-8 console output encoding '{encoding.WebName}' (code page {encoding.CodePage}). "
        + "Unicode characters, icons, and borders may be degraded. To use UTF-8 in this session, run: "
        + "[Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)";

    internal static void Warn(PSCmdlet cmdlet) {
        if (Console.IsOutputRedirected)
            return;
        Encoding encoding = Console.OutputEncoding;
        ConsoleEncodingWarning state = Runspace.DefaultRunspace is { } runspace
            ? Sessions.GetValue(runspace, static _ => new()) : Fallback;
        if (state.ShouldWarn(encoding.CodePage))
            cmdlet.WriteWarning(Message(encoding));
    }
}
