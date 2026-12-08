namespace PSTextMate.Utilities;

/// <summary>Completes built-in and runtime-registered theme names.</summary>
public sealed class ThemeCompleter : IArgumentCompleter {
    public IEnumerable<CompletionResult> CompleteArgument(string commandName, string parameterName,
        string wordToComplete, CommandAst commandAst, IDictionary fakeBoundParameters) {
        string prefix = wordToComplete ?? string.Empty;
        if (prefix.Length > 0 && prefix[0] is '\'' or '"') {
            char quote = prefix[0];
            prefix = prefix[1..];
            if (prefix.Length > 0 && prefix[^1] == quote)
                prefix = prefix[..^1];
            if (quote == '\'')
                prefix = prefix.Replace("''", "'", StringComparison.Ordinal);
        }
        foreach (string name in HighlightingExtensions.ThemeNames) {
            if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) {
                yield return new CompletionResult(CompletionText(name), name,
                    CompletionResultType.ParameterValue, "TextMate theme");
            }
        }
    }

    private static string CompletionText(string name) {
        if (name[0] != '-') {
            bool bare = true;
            foreach (char character in name) {
                if (!char.IsLetterOrDigit(character) && character is not ('_' or '-' or '.')) {
                    bare = false;
                    break;
                }
            }
            if (bare)
                return name;
        }
        return "'" + name.Replace("'", "''", StringComparison.Ordinal) + "'";
    }
}
