---
external help file: PSTextMate.dll-Help.xml
Module Name: TextMate
online version: https://x64.se/TextMate/cmdlets/format-textmate/
schema: 2.0.0
---

# Format-TextMate

## SYNOPSIS

Displays syntax-highlighted text using TextMate grammars. Accepts strings or file input and returns a `HighlightedDocument` object for rendering.

## SYNTAX

### Default (Default)

```
Format-TextMate [-InputObject] <psobject> [-Language <string>] [-Alternate] [-Theme <string>]
 [-LineNumbers] [-Background] [<CommonParameters>]
```

## ALIASES

This cmdlet has the following aliases,
  ftm, Show-TextMate

## DESCRIPTION

Format-TextMate renders textual input using an appropriate TextMate grammar.
When `-Language` is provided it forces that language;
when omitted the cmdlet may infer language from file extension or default to `powershell`.
Use `-Alternate` to force the standard renderer for Markdown files.

## EXAMPLES

### Example 1

Example: highlight a snippet with an explicit language

```
"print('hello')" | Format-TextMate -Language python
```

### Example 2

Example: render a file and let the cmdlet infer language from extension

```
Format-TextMate -InputObject (Get-Content scripts\deploy.ps1 -Raw)
```

### Example 3

Example: preview a Markdown file

```
Get-Content README.md -Raw | Format-TextMate -Theme SolarizedDark
```

## PARAMETERS

### -Background

Applies the selected theme's background to text and line numbers. When omitted, text without an explicit background inherits the surrounding terminal or container background. Explicit background highlights are preserved.

```yaml
Type: System.Management.Automation.SwitchParameter
DefaultValue: ''
SupportsWildcards: false
Aliases: []
ParameterSets:
- Name: (All)
  Position: Named
  IsRequired: false
  ValueFromPipeline: false
  ValueFromPipelineByPropertyName: false
  ValueFromRemainingArguments: false
DontShow: false
AcceptedValues: []
HelpMessage: ''
```

### -Page

Opens the built-in TextMate pager instead of returning output. Navigation, search and terminal lifecycle are independent of OutputFormat. Redirected output is written as plain text.

```yaml
Type: System.Management.Automation.SwitchParameter
DefaultValue: ''
SupportsWildcards: false
Aliases: []
ParameterSets:
- Name: (All)
  Position: Named
  IsRequired: false
  ValueFromPipeline: false
  ValueFromPipelineByPropertyName: false
  ValueFromRemainingArguments: false
DontShow: false
AcceptedValues: []
HelpMessage: ''
```

### -Width

Caps the layout width in terminal columns for every output format. Like a Spectre renderable, Native output is laid out when they are displayed, at the width then available (the console window width, or the width of a native container); -Width only narrows that width. When omitted, Native output reflows to the current window, and HTML output keeps each source line unwrapped. With -LineNumbers, wrapped rows keep the source line's number and leave the gutter of continuation rows blank.

```yaml
Type: System.Int32
DefaultValue: ''
SupportsWildcards: false
Aliases: []
ParameterSets:
- Name: (All)
  Position: Named
  IsRequired: false
  ValueFromPipeline: false
  ValueFromPipelineByPropertyName: false
  ValueFromRemainingArguments: false
DontShow: false
AcceptedValues: []
HelpMessage: ''
```

### -OutputFormat

Selects Native (default), PlainText, Spectre, Fullscreen, or Html. Native returns a source-preserving HighlightedDocument rendered by PowerShell formatting. PlainText returns an unstyled string. Html returns a complete HTML page as one string. Spectre and Fullscreen return native framework objects. TextMate ships their lightweight adapters and automatically imports an installed PwshSpectreConsole or fullscreen module when explicitly requested. A build with -Renderer can bundle the optional UI runtime instead. Every format uses the same rich Markdown, styles, links, wrapping and line numbers at the same Width and theme. Alternate selects Markdown source highlighting for every format. The shared image decoder is optional and independent of OutputFormat.

```yaml
Type: PSTextMate.Rendering.OutputFormat
DefaultValue: ''
SupportsWildcards: false
Aliases: []
ParameterSets:
- Name: (All)
  Position: Named
  IsRequired: false
  ValueFromPipeline: false
  ValueFromPipelineByPropertyName: false
  ValueFromRemainingArguments: false
DontShow: false
AcceptedValues: []
HelpMessage: ''
```

### -Alternate

Forces the standard (non-markdown-specialized) renderer. Useful for previewing how code blocks will appear under the generic renderer.

```yaml
Type: System.Management.Automation.SwitchParameter
DefaultValue: ''
SupportsWildcards: false
Aliases: []
ParameterSets:
- Name: (All)
  Position: Named
  IsRequired: false
  ValueFromPipeline: false
  ValueFromPipelineByPropertyName: false
  ValueFromRemainingArguments: false
DontShow: false
AcceptedValues: []
HelpMessage: ''
```

### -InputObject

Accepts source text, a file, or a script block.
Piped strings are source text; a string passed as an argument is a path unless it cannot be one (it spans several lines, or names a drive that does not exist).
Script blocks, piped or passed as an argument, are their source text, for example `$function:prompt | Format-TextMate`.
FileInfo objects and objects with a `FullName` property (or a `Path` property on custom objects) are read as files.

```yaml
Type: System.Object
DefaultValue: ''
SupportsWildcards: false
Aliases:
- FullName
- Path
ParameterSets:
- Name: (All)
  Position: 0
  IsRequired: true
  ValueFromPipeline: true
  ValueFromPipelineByPropertyName: true
  ValueFromRemainingArguments: false
DontShow: false
AcceptedValues: []
HelpMessage: ''
```

### -Language

Hint to force a particular TextMate language ID (for example `powershell`, `csharp`, `python`).
When provided it overrides extension-based inference.

```yaml
Type: System.String
DefaultValue: ''
SupportsWildcards: false
Aliases: []
ParameterSets:
- Name: (All)
  Position: Named
  IsRequired: false
  ValueFromPipeline: false
  ValueFromPipelineByPropertyName: false
  ValueFromRemainingArguments: false
DontShow: false
AcceptedValues: []
HelpMessage: ''
```

### -LineNumbers

Include line numbers in the output when specified.

```yaml
Type: System.Management.Automation.SwitchParameter
DefaultValue: ''
SupportsWildcards: false
Aliases: []
ParameterSets:
- Name: (All)
  Position: Named
  IsRequired: false
  ValueFromPipeline: false
  ValueFromPipelineByPropertyName: false
  ValueFromRemainingArguments: false
DontShow: false
AcceptedValues: []
HelpMessage: ''
```

### -Theme

Select a named theme (built-in or registered with Add-TextMateTheme) used for styling output.

```yaml
Type: System.String
DefaultValue: ''
SupportsWildcards: false
Aliases: []
ParameterSets:
- Name: (All)
  Position: Named
  IsRequired: false
  ValueFromPipeline: false
  ValueFromPipelineByPropertyName: false
  ValueFromRemainingArguments: false
DontShow: false
AcceptedValues: []
HelpMessage: ''
```

### CommonParameters

This cmdlet supports the common parameters: -Debug, -ErrorAction, -ErrorVariable,
-InformationAction, -InformationVariable, -OutBuffer, -OutVariable, -PipelineVariable,
-ProgressAction, -Verbose, -WarningAction, and -WarningVariable. For more information, see
[about_CommonParameters](https://go.microsoft.com/fwlink/?LinkID=113216).

## INPUTS

### PSObject

Accepts textual input or objects containing text; commonly used with `Get-Content -Raw` or pipeline strings or FileInfo objects.

## OUTPUTS

### PSTextMate.Documents.HighlightedDocument

Returns a `HighlightedDocument` object representing the rendered tokens and styling metadata.

## NOTES

If language cannot be inferred and `-Language` is not provided, the cmdlet defaults to `powershell` for string input. Use `-Language` to override detection.

## RELATED LINKS

See `Get-SupportedTextMate` to discover available language IDs and `Format-*` cmdlets for language-specific formatting.
