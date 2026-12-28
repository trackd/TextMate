
namespace PSTextMate.Commands;

/// <summary>
/// Cmdlet for retrieving all supported TextMate languages and their configurations.
/// Returns detailed information about available grammars and extensions.
/// </summary>
[OutputType(typeof(Language))]
[Cmdlet(VerbsCommon.Get, "TextMateGrammar", HelpUri = "https://x64.se/TextMate/cmdlets/get-textmategrammar/")]
public sealed class GetTextMateGrammarCmdlet : PSCmdlet {
    /// <summary>
    /// Finalizes processing and outputs all supported languages.
    /// </summary>
    protected override void EndProcessing()
        => WriteObject(TextMateHelper.AvailableLanguages, enumerateCollection: true);
}
