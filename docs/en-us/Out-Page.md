---
external help file: PSTextMate.dll-Help.xml
Module Name: TextMate
online version: https://x64.se/TextMate/cmdlets/out-page/
schema: 2.0.0
---

# Out-Page

## SYNOPSIS

Displays pipeline content in the interactive pager.

## SYNTAX

### (All)

```powershell
Out-Page -InputObject <psobject> [-PagingOptions <PagingOptions>] [<CommonParameters>]
```

## ALIASES

This cmdlet has the following aliases,
 page

## DESCRIPTION

Out-Page displays pipeline input as it arrives, while the upstream command continues running.

In an interactive PowerShell remote session, TextMate writes pages through the client host and waits for a key only when another row is ready. Space advances a page, Enter advances one line, b replays the previous page and q or Escape stops paging. Use / to enter a search, n to find the next matching row and N to search retained rows backward. Use ma to mark a page, 'a to return to it and '' to return to the previous jump. If the host cannot read keys, TextMate streams the remaining output. A host that blocks in ReadKey controls when the read returns.

In a Start-Job background job, Out-Page streams output without prompting. Receive-Job displays the lines through the receiving host.

Use the named -PagingOptions parameter to configure the initial view. PowerShell help can use Out-Page or page as its PAGER command. Positional pager arguments are ignored.

When a child PowerShell process receives input through a pipe, Out-Page reads navigation keys from the attached terminal. Redirected output or a missing keyboard produces plain text.

A single highlighted document can use the Kitty keyboard protocol. The pager restores the previous keyboard mode on exit. Streaming uses standard terminal keys so Ctrl+C can interrupt a waiting producer. With piped input, TextMate reads terminal replies from the attached keyboard. Windows Terminal supports the protocol starting with stable version 1.25.
TextMate documents and their native output wrappers are displayed through the shared presentation model. Other objects use PowerShell formatting before paging. The pager is built into TextMate and does not load Spectre or Fullscreen.

Interactive streams use temporary files for history and a decoded cache limited to 64 source lines and an approximately 4 MiB budget. Temporary history is removed when the session closes. A single TextMate document retains the normal document pager, including its retained graphics. Redirected strings are written immediately as plain text. PowerShell's object formatter can initially buffer objects while choosing table columns.

Captured strings and PowerShell-formatted output retain ANSI colors, text decorations and OSC 8 hyperlinks through the shared document model. Cursor movement, terminal queries and other terminal commands are discarded. This is a styled output viewer, not a terminal emulator. Source files passed to TextMate formatters continue to display control characters literally.

Each changed local pager frame is enclosed in synchronized-output mode 2026 boundaries. Terminals that support this mode present the frame together. Windows input/output modes are restored when the session exits, including cancellation and errors.

When the optional Sixel module supplies image pixels, the pager retains full images rather than clipping them or substituting block characters during scrolling. Navigation crosses an image as one unit. Images that cannot fit in the current viewport reserve blank space until a full placement is possible.

The pager supports keyboard navigation for scrolling and paging through large output.

use `?` for interactive help.

Navigation:

- Up/Down or j/k: move one displayed line.
- PageUp/PageDown, Space/l or b/h: move one page.
- Ctrl+U/Ctrl+D: move half a page.
- Home/End or g/G: jump to the first or last page.
- 42g or 50%: jump to displayed row 42 or halfway through the available rows.
- ma, 'a or '': set a mark, jump to it or return to the previous jump.
- [ and ]: move between Markdown headings and Git diff headers or hunks in the displayed text.
- p: pin the first row. For text, w toggles wrapping and Left/Right scroll horizontally when wrapping is off.
- v: start a selection at the top row. Navigate to the other endpoint and press s to save the range. Without a selection, s saves the visible body. Enter an absolute path to a new file.
- F: follow arriving output; ordinary navigation leaves follow mode.
- `/` or Ctrl+F: edit a literal, case-insensitive search. Enter applies; Escape cancels editing.
- n/N: next/previous occurrence, wrapping at the document boundaries.
- Ctrl+B starts a backward search. While editing, Ctrl+R toggles regex, Ctrl+S toggles smart case and Up/Down recalls recent queries.
- c: clear search; ?: show help; Up/Down: scroll help; q/Escape/Ctrl+C: quit.

Search supports cursor movement, Home/End, Delete, grapheme-aware Backspace and Ctrl+U to clear the input. Matches are highlighted. The pager responds to resizing while idle, caches visible styled rows and writes only rows that change. It uses an alternate screen and restores terminal input and cursor state when exiting. Redirected output is written as plain text without opening an interactive session.

Search keeps up to 100,000 occurrences in memory at a time. A plus sign indicates more matches ahead. Smart case treats uppercase queries as case sensitive. Quitting stops the producer at its next pipeline write. A producer blocked between writes may finish its current operation first. Ctrl+C requests normal PowerShell pipeline cancellation.

## EXAMPLES

### Example 1

Example: page output from a TextMate formatter cmdlet

```powershell
Get-Content .\src\PSTextMate\Cmdlets\OutPage.cs -Raw | Format-CSharp | Out-Page
```

### Example 2

Example: capture and pipe a `HighlightedDocument` object directly

```powershell
$highlighted = Get-Content .\README.md -Raw | Format-Markdown
$highlighted | Out-Page
```

### Example 3

Example: page ordinary PowerShell objects

```powershell
Get-Process | Select-Object Name, Id, CPU | Out-Page
```

### Example 4

Example: page regular `Out-String` content

```powershell
Get-ChildItem -Recurse | Out-String -Stream | Out-Page
```

### Example 5

Page a directory listing in a child PowerShell process. The child needs TextMate on its module path.

```powershell
Get-ChildItem -Recurse | pwsh -NoProfile -Command 'Import-Module TextMate; $input | Out-Page'
```

### Example 6

Use the page alias as the PowerShell help pager in this session.

```powershell
$env:PAGER = 'page'
help Format-PowerShell
```

### Example 7

Follow arriving log entries and highlight errors. Navigate away from the latest rows to pause following. Press F to resume.

```powershell
Get-Content ./application.log -Tail 100 -Wait | Out-Page -PagingOptions @{ Follow = $true; Search = 'ERROR' }
```

### Example 8

Keep a short listing on the main screen. Longer output opens the pager.

```powershell
Get-Process | Out-Page -PagingOptions @{ QuitIfOneScreen = $true }
```

### Example 9

Jump to the first match in a diff. Use n and N to move through the results.

```powershell
git diff | Out-Page -PagingOptions @{ Search = 'TODO' }
```

### Example 10

Keep the first row visible and scroll a wide table horizontally with Left and Right.

```powershell
Get-Process | Format-Table Name, Id, CPU, Path | Out-String -Stream -Width 240 |
    Out-Page -PagingOptions @{ Wrap = $false; PinHeader = $true }
```

## PARAMETERS

### -InputObject

Input to display in the pager. Accepts TextMate documents, their native wrappers, strings, or general objects from the pipeline. Native renderables are otherwise intended for their framework's layout and event loop.

```yaml
Type: System.Management.Automation.PSObject
DefaultValue: ''
SupportsWildcards: false
Aliases: []
ParameterSets:
- Name: (All)
  Position: Named
  IsRequired: true
  ValueFromPipeline: true
  ValueFromPipelineByPropertyName: false
  ValueFromRemainingArguments: false
DontShow: false
AcceptedValues: []
HelpMessage: ''
```

### -PagingOptions

Supply a hashtable or a PagingOptions object. These settings apply to the current invocation.

- Search takes a literal, case-insensitive string of up to 256 characters. The pager highlights matches and jumps to the first one, even if it arrives later. Navigating before that match cancels the automatic jump.
- Follow starts at the latest rows and tracks arriving output. When combined with Search, the pager highlights matches while following the stream. Follow takes precedence over QuitIfOneScreen.
- Wrap defaults to true. Set it to false to start with horizontal scrolling. The w key toggles wrapping for text. Rich Markdown and composed layouts retain their own layout.
- PinHeader keeps the first displayed row visible. The p key toggles this setting. The pager reserves the header only when there is room for a body row and no images are present.
- QuitIfOneScreen leaves short output on the main screen. It waits until the input ends or exceeds the available rows. A wide unwrapped line still opens the pager so you can scroll across it.

Remote paging supports Search and waits for another row before prompting. Follow, Wrap and PinHeader apply to the local interactive pager. Redirected output is written as plain text.

```yaml
Type: PSTextMate.Pager.PagingOptions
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

Accepts any pipeline object. Renderables are used directly; non-renderables are formatted into text lines for paging.

## OUTPUTS

### System.Void

This cmdlet writes to the interactive pager and does not emit pipeline output.

## NOTES

Use `q` or `Esc` to exit the pager. Arrow keys, PageUp/PageDown, Spacebar, Home, and End are supported for navigation.

Quitting before the input ends stops the upstream commands, as `Select-Object -First` does; the statements after the pipeline still run. Ctrl+C stops the whole pipeline as usual.

While input streams into the pager, the pager owns the terminal. Anything else that writes to the console meanwhile, such as error records, warnings or `Write-Progress` from upstream commands, is drawn over the pager. Silence or redirect those streams, for example `Get-ChildItem -Recurse -ErrorAction SilentlyContinue | Out-Page`, or collect the output first.

## RELATED LINKS

See also `Format-TextMate`, `Format-CSharp`, `Format-Markdown`, and `Format-PowerShell`.
