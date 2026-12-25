# Using TextMate

[Back to the README](../../README.md)

## Source files and snippets

Pass a file path or `FileInfo` to infer its language from the extension. For source text, supply a language or use one of the language-specific cmdlets:

```powershell
Format-TextMate ./script.ps1 -LineNumbers
Get-Item ./example.cs | Format-TextMate
"print('hello')" | Format-TextMate -Language python
'Write-Output 42' | Format-PowerShell -Theme SolarizedLight
```

`Format-CSharp`, `Format-PowerShell` and `Format-Markdown` select the language for you. Use `Get-TextMateGrammar` to discover languages and extensions, or `Test-TextMate` to check support before formatting.

## Markdown

```powershell
Format-Markdown ./README.md -Page
Get-Content ./README.md -Raw | Format-Markdown -Theme SolarizedLight
Format-Markdown ./README.md -Alternate
```

Markdown renders headings, lists, task lists, tables, links and highlighted code blocks. `-Alternate` displays the Markdown source instead. Mermaid fences currently display as code.

When you pass a Markdown file, relative image paths resolve from its directory. Prefer file input over `Get-Content` when the document contains relative images.

### Images

PNG images work directly in Kitty-compatible terminals. iTerm2-compatible terminals can display PNG, JPEG and GIF directly. Other image formats, Sixel output and block-character previews use the optional [Sixel module](https://github.com/trackd/Sixel):

```powershell
Install-Module Sixel
Format-Markdown ./guide.md -Page
```

TextMate imports Sixel when needed but does not install it automatically. Images preserve their aspect ratio, shrink to fit and are not enlarged by default. Missing images or unavailable decoders leave a linked image label. Direct terminal images may appear as reserved blank space in output backends that cannot display their pixels.

Remote images have a five-second download timeout and a 32 MiB size limit. Recognized images larger than 64 megapixels are rejected. Image bytes are cached for the source document's lifetime; create a new document to reload an edited image.

Image detection normally needs no configuration. For troubleshooting, inspect the detected terminal and reset detection after changing your environment:

```powershell
[PSTextMate.Terminal.TerminalCapabilities]::Current
[PSTextMate.Terminal.TerminalCapabilities]::Reset()
```

## The pager

Use a formatter's `-Page` switch, or pipe highlighted documents, ordinary objects or captured terminal output to `Out-Page`:

```powershell
Format-TextMate ./script.ps1 -Page
Get-Process | Out-Page
Get-Content ./application.log -Tail 100 -Wait | Out-Page -PagingOptions @{ Follow = $true; Search = 'ERROR' }
git diff | Out-Page -PagingOptions @{ Search = 'TODO' }
Get-Process | Out-Page -PagingOptions @{ QuitIfOneScreen = $true }
Get-ChildItem -Recurse | Out-String -Stream | Out-Page
ConvertTo-Sixel ./photo.png | Out-Page
```

Press `?` for help, `/` to search, `n`/`N` to move between matches, `F` to follow arriving output and `q` to quit. The full key list is in [Out-Page](../en-us/Out-Page.md).

Pipeline output arrives while the producer continues running. Quitting stops the producer at its next pipeline write; Ctrl+C requests normal PowerShell cancellation. Other console writers, including progress and error output, can draw over a running pager.

You can pipe input into a child PowerShell process and still use the keyboard to navigate. This also works with the format cmdlets' `-Page` switch when the child has an attached terminal.

```powershell
Get-ChildItem -Recurse | pwsh -NoProfile -Command 'Import-Module TextMate; $input | page'
```

The pager supports the [Kitty keyboard protocol](https://sw.kovidgoyal.net/kitty/keyboard-protocol/) for shortcuts such as Ctrl+F and Escape. It restores the previous keyboard mode when you quit. With piped stdin, TextMate reads terminal replies through `CONIN$` on Windows or `/dev/tty` on Linux and macOS. Windows Terminal supports the protocol starting with [stable version 1.25](https://github.com/microsoft/terminal/releases/tag/v1.25.2733.0).

Captured output retains colors, links and supported inline images. The pager is a viewer, not a terminal emulator: arbitrary cursor commands and terminal queries are discarded. Images scroll as whole units and remain hidden while partially outside the viewport. Redirected output is written as plain text without opening the pager.

## Choosing an output format

| Format | Returned value | Use |
| --- | --- | --- |
| `Native` (default) | `HighlightedDocument` | Display in PowerShell, inspect or convert later. |
| `Spectre` | Native Spectre renderable | Embed in PwshSpectreConsole panels, tables and layouts. |
| `Fullscreen` | Native XenoAtom visual | Embed in a Fullscreen application. |
| `PlainText` | String | Unstyled displayed content, without colors, links or image protocols. |
| `Html` | String | Export the displayed content as a complete HTML page. |

Native, PlainText and HTML need no UI module. For Spectre and Fullscreen output, TextMate uses an installed `PwshSpectreConsole` or `fullscreen` module. A source build can also bundle the corresponding UI runtime; see [building](../../CONTRIBUTING.md#building).

Native images render automatically through the type formatter in ConsoleHost and virtual-terminal-capable hosts, including the VS Code PowerShell Extension Terminal. Capturing that native image display with `Out-String` or `Out-File` is unsupported. Use `-OutputFormat PlainText`, `ToPlainText(width)`, or `ToHtml(width)` to export strings for files or downstream processing.

```powershell
Import-Module PwshSpectreConsole
Format-PowerShell 'Write-Output 42' -OutputFormat Spectre |
    Format-SpectrePanel -Header 'PowerShell'

Format-Markdown ./README.md -OutputFormat Html |
    Set-Content -LiteralPath ./readme.html -Encoding utf8
```

All formats share Markdown content, themes, links and line numbering. Native reflows when displayed; PlainText is exported at the selected width; native output reflows within its container. `-Width` caps that width. HTML keeps source lines unwrapped unless a width is supplied.

See [embedding and the .NET API](embedding.md) for conversion methods and composition.

## Custom languages and themes

```powershell
Add-TextMateLanguage -Path ./custom.tmLanguage.json -Name custom -Extension .custom
Add-TextMateTheme -Path ./custom-theme.json -Name CustomDark
Format-TextMate ./example.custom -Theme CustomDark
```

Use `-Force` to replace a registration. Registrations last for the loaded module instance; put them in your profile to load them in future processes. Existing documents retain their original grammar catalog and theme.

See [Add-TextMateLanguage](../en-us/Add-TextMateLanguage.md) and [Add-TextMateTheme](../en-us/Add-TextMateTheme.md) for parameters and examples.

## Upgrading from 0.3

Format cmdlets now return a `HighlightedDocument` instead of a Spectre `HighlightedText`. Normal terminal display needs no change. If another command expects a Spectre renderable, use `-OutputFormat Spectre` or call `.ToSpectre()` on the document.

To keep Spectre output as your default, set each TextMate cmdlet explicitly in your profile:

```powershell
foreach ($command in 'Format-TextMate', 'Format-CSharp', 'Format-Markdown', 'Format-PowerShell') {
    $PSDefaultParameterValues["${command}:OutputFormat"] = 'Spectre'
}
```

Avoid a `Format-*` wildcard, which would also affect commands such as `Format-Table`. Spectre output retains `ToPanel()`, `WithPadding()` and `ShowPager()`.

PowerShell 7.6 is now required. `-Theme` accepts registered theme names as strings, and missing input paths produce errors instead of being skipped silently.
