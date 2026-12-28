
namespace PSTextMate.Commands;

/// <summary>
/// Cmdlet for rendering C# input using TextMate syntax highlighting.
/// </summary>
[Cmdlet(VerbsCommon.Format, "CSharp", HelpUri = "https://x64.se/TextMate/cmdlets/format-csharp/")]
[Alias("fcs")]
[OutputType(typeof(HighlightedDocument), typeof(string))]
[OutputType("PSTextMate.Spectre.TextMateRenderable", "PSTextMate.XenoAtom.TextMateVisual")]
public sealed class FormatCSharpCmdlet : TextMateCmdletBase {
    protected override string FixedToken => "csharp";
}
