# Embedding TextMate

[Back to the README](../../README.md) · [Output formats](usage.md#choosing-an-output-format)

## Working with documents

The default formatter result is a `HighlightedDocument`. Keep it to reuse highlighted content or convert it for another destination:

```powershell
$document = 'Write-Output "hello"' | Format-PowerShell
$renderable = $document.ToSpectre()
$visual = $document.ToFullscreen()
$html = $document.ToHtml()
$document.ToHtml() | Set-Content -LiteralPath ./example.html -Encoding utf8
```

Spectre output belongs in a Spectre layout; Fullscreen output is a native XenoAtom visual for the application's layout and event loop. Import the consuming application before creating its native output when you need to share its framework types.

For code that inspects or renders documents directly:

| Member | Meaning |
| --- | --- |
| `Source` | Original input, including whitespace and line terminators. |
| `Text` | Displayed text after presentation and wrapping. |
| `Lines`, `Ranges` | Line boundaries and styled UTF-16 ranges into `Text`. |
| `GetLineNumber(line)` | Source line number; zero identifies a wrapped continuation. |
| `Images`, `GetImageBounds(index)` | Retained terminal images and their cell footprints. |
| `WriteTo(writer, ansi)` | Write text and styling to a `TextWriter`. |
| `ToString()` / `ToAnsi()` | Export styled ANSI text. |
| `ToPlainText()` | Export unstyled text as a string. |
| `ToHtml()` | Export a complete HTML page as a string. |
| `Source` / `ToString($false)` | Return the original source. |

Presentation normalizes line endings, expands tabs to four-column stops and preserves grapheme boundaries during wrapping. Source control characters display as visible glyphs rather than executing terminal commands. Captured ANSI output can be converted separately with `VT.Parse(text)`.

## Streaming output

Use `.WriteTo([Console]::Out)` when you want to display a retained document without first creating an ANSI string:

```powershell
$document.WriteTo([Console]::Out)
```

If you only need lexical highlighting, stream directly from the highlighter:

```powershell
[PSTextMate.Highlighting.SyntaxHighlighter]::WriteTo('Write-Output 42', [Console]::Out)
```

The streaming API also accepts `ReadOnlySpan<char>` in C#. It preserves source whitespace and multiline syntax state, but does not build rich Markdown or a reflowable document. It avoids document and range-array allocations; the syntax engine can still allocate.

`TextBufferWriter` provides reusable storage for custom rendering loops. Its `WrittenSpan` is borrowed: do not retain it across writes, clearing or disposal. String conversions and PowerShell's formatter still allocate the strings they return.

## Composing content

`TextContent` combines text and highlighted documents into panels, rows, columns, padding, alignment, rules, progress bars and numbered content:

```powershell
using namespace PSTextMate.Composition

$style = [TextStyle]::Plain.WithForeground([TextColor]::Parse('#66D9EF'))
$content = [TextContent]::Rows(
    [TextContent]::Text('Build complete', $style),
    [TextContent]::Progress(3, 4)
).Panel('Build', '3/4')

$content
$content | Out-Page
$document = $content.ToDocument(60)
$html = $document.ToHtml()

# Compose an existing document without an ANSI round-trip.
('Write-Output 42' | Format-PowerShell).AsContent().Panel('PowerShell').ToDocument(60)
```

`PanelOptions` controls borders, titles and padding. `TextContent.Columns(gap, columns)` accepts `TextColumn` values: positive widths reserve cells, while zero shares the remaining space. Styles include colors, decorations and hyperlinks. `TextColor.FromPalette` preserves terminal palette references.

Composed content retains its structure when a native container or pager resizes. Run [Show-TextMateComposition.ps1](../../examples/Show-TextMateComposition.ps1) after building for a complete example.

Custom C# content can implement `ITextRenderable.Layout(int width)` and enter a composition through `TextContent.FromRenderable(value)`. `TextMateView` supplies width-aware layout over an existing document. `PanelFrame`, `LineNumberGutter`, `TextGeometry` and `TextOutput` expose helpers for custom render loops.

## Terminal images and colors

Direct terminal output can draw retained image payloads with `TextRenderer.Write(document, writer, graphics: true)` in C#. `.ToAnsi()` retains the portable cell representation. A custom renderer can use `Images` and `GetImageBounds(index)` to place pixels independently of the text.

Captured Sixel, Kitty, iTerm2 inline and Good Image one-shot sequences are supported. Only inline data that draws at the cursor is retained; file access, queries, download requests and stored-image management commands are discarded. Kitty Unicode placeholders and transmit-only images are not retained.

Color output adapts to truecolor, 256-color or 16-color terminals. Override detection with `[PSTextMate.Terminal.VT]::ColorDepth` when needed. For terminal image detection and optional conversion, see [images](usage.md#images).

Renderers fill unspecified foreground colors from the document's theme and inherit the surrounding background. Use `-Background` on format cmdlets to apply the theme background; explicit colors and palette references are preserved. HTML reserves terminal cell widths for Unicode clusters; set the surrounding page's monospace font size and line height to match your terminal when comparing dimensions.

## Standalone .NET consumers

Reference `PSTextMate.dll` and its bundled engine dependencies. Supply the UI framework if you use its native adapter. Markdown uses PowerShell's signed Markdig parser without shipping a second copy; standalone applications must provide a compatible `Markdig.Signed` runtime (compiled against 0.44.0).

Direct image protocols need no codec library. Optional Sixel conversion requires a PowerShell runspace; callers without one retain image links when conversion is unavailable.

`ToSpectre(width)`, `ToFullscreen(width)`, `ToHtml(width)` and `ToPlainText(width)` accept a rendered width in terminal cells. `ToHtml()` returns the complete HTML page as one string.

`TextContent` is a composition builder for rows, columns, panels and padding. Calling `ToDocument(width)` produces a `HighlightedDocument`. Spectre and Fullscreen conversions return their framework integration types; Native output retains the document; HTML and PlainText exports return strings.

Kitty extensions are assessed separately using feature queries, with version fallbacks for kitty itself. `TerminalCapabilities.Current.GetKittySupport(feature)` reports Supported, Unsupported or Unknown. The pager uses Unicode placeholders for supported cell-sized images, allowing clipping and upload reuse while visible. Native and single-dimension sizes keep direct placements to preserve their fitting behavior. Animation and relative-placement support are reported for consumers, but Markdown images remain static.
