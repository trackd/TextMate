
namespace PSTextMate.Commands;

/// <summary>
/// Cmdlet for rendering PowerShell input using TextMate syntax highlighting.
/// </summary>
[Cmdlet(VerbsCommon.Format, "PowerShell", HelpUri = "https://x64.se/TextMate/cmdlets/format-powershell/")]
[Alias("fps")]
[OutputType(typeof(HighlightedDocument), typeof(string))]
[OutputType("PSTextMate.Spectre.TextMateRenderable", "PSTextMate.XenoAtom.TextMateVisual")]
public sealed class FormatPowerShellCmdlet : TextMateCmdletBase {
    protected override string FixedToken => "powershell";
}
