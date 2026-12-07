# TextMate

Syntax highlighting, rich Markdown and a built-in pager for PowerShell. Read source files in your terminal, choose a theme, or embed highlighted output in Spectre and Fullscreen applications.

- TextMate grammars for PowerShell, C#, Python, YAML, TOML and many more languages.
- Markdown with tables, links, highlighted code blocks and terminal images.
- An interactive pager with search, streaming output and resize support.
- Built-in text and HTML output, plus optional native Spectre and Fullscreen output.

![Demo](./assets/demo.png)

## Installation

Requires **PowerShell 7.6 or newer**. Works on Windows, Linux and macOS.

Use UTF-8 for Unicode icons and borders. TextMate checks the console encoding once during module import and warns when it is not UTF-8; it does not change your settings. Add this to your PowerShell profile (`$PROFILE`), before importing TextMate, to configure UTF-8 for console input, console output, and text sent to native commands:

```powershell
$OutputEncoding = [console]::InputEncoding = [console]::OutputEncoding = [System.Text.UTF8Encoding]::new()
```

```powershell
Install-Module TextMate
Import-Module TextMate
```

## Quick start

```powershell
# Highlight a file, with its language inferred from the extension.
Format-TextMate ./script.ps1 -LineNumbers

# Highlight a snippet with a theme.
'public class Demo { }' | Format-CSharp -Theme SolarizedLight

# Read Markdown in the pager.
Format-Markdown ./README.md -Page

# Highlight Markdown source instead of rendering it.
Format-Markdown ./README.md -Alternate

# Page ordinary PowerShell output too.
Get-Process | Out-Page
```

Normal output needs no other PowerShell module. Image support depends on your terminal; some formats use the optional Sixel module. See the [usage guide](docs/guides/usage.md) for images, output formats and custom themes.

## Commands

| Cmdlet | Purpose |
| --- | --- |
| [Format-TextMate](docs/en-us/Format-TextMate.md) | Highlight a file or snippet. |
| [Format-CSharp](docs/en-us/Format-CSharp.md) | Highlight C# source. |
| [Format-PowerShell](docs/en-us/Format-PowerShell.md) | Highlight PowerShell source. |
| [Format-Markdown](docs/en-us/Format-Markdown.md) | Render Markdown or highlight its source. |
| [Out-Page](docs/en-us/Out-Page.md) | Browse output in the terminal pager. |
| [Get-TextMateGrammar](docs/en-us/Get-TextMateGrammar.md) | Discover languages and file extensions. |
| [Test-TextMate](docs/en-us/Test-TextMate.md) | Check language or file support. |
| [Add-TextMateLanguage](docs/en-us/Add-TextMateLanguage.md) | Register a custom grammar. |
| [Add-TextMateTheme](docs/en-us/Add-TextMateTheme.md) | Register a custom theme. |

## Guides

- [Usage](docs/guides/usage.md): files, Markdown images, paging, output formats and custom grammars/themes.
- [Embedding](docs/guides/embedding.md): native application output, document APIs, composition and streaming.
- [Building and contributing](CONTRIBUTING.md): source builds, validation and project structure.

## Upgrading from 0.3

Format cmdlets now return a `HighlightedDocument` and display without a UI module. If you pass their results into PwshSpectreConsole, request `-OutputFormat Spectre` or convert with `.ToSpectre()`. See [migration examples](docs/guides/usage.md#upgrading-from-03).

[MIT license](LICENSE)
