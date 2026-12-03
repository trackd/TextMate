# Contributing

Use PowerShell 7.6 or newer and the .NET 10 SDK. Run commands below from the repository root.
On Linux and macOS, use `pwsh` in place of `pwsh.exe`.

## Building

Prepare the pinned build tools, build the module and import the result:

```powershell
pwsh.exe -NoProfile -File ./.github/Initialize-Build.ps1
pwsh.exe -NoProfile -File ./build.ps1 -Task BuildModule
Import-Module ./output/TextMate.psd1
```

The default package includes the core and native adapters, but does not bundle their UI frameworks. Native output can use an installed `PwshSpectreConsole` or `fullscreen` module. To bundle UI runtimes in a source build:

```powershell
pwsh.exe -NoProfile -Command { ./build.ps1 -Task BuildModule -Renderer Spectre,Fullscreen }
```

`XenoAtom` is also accepted as a build renderer name for the Fullscreen backend.

## Validation

Run the same build and test workflow as CI:

```powershell
pwsh.exe -NoProfile -File ./build.ps1 -Task BuildAndTest
pwsh.exe -NoProfile -Command { ./build.ps1 -Task BuildAndTest -Renderer Spectre,Fullscreen }
```

The first command validates built-in output; the second includes both native renderers and adapter tests. CI runs both configurations on Windows, Linux and macOS. Installed Sixel, PwshSpectreConsole and Fullscreen modules are not required for these tests.

The built module is written to `output/`. .NET test reports are written to `TestResults/`; CI writes the PowerShell test report there too.

For a pull request, add relevant regression tests and update command help or guides when behavior changes. Command help lives in `docs/en-us/`; broader examples belong in `docs/guides/` or `examples/`.

## Project layout

| Location | Responsibility |
| --- | --- |
| `src/PSTextMate` | Highlighting, Markdown, images, shared layout, terminal output and pager. |
| `src/PSTextMate.ALC` | PowerShell assembly-loading entry point. |
| `src/PSTextMate.Spectre` | Native Spectre adapter. |
| `src/PSTextMate.XenoAtom` | Native Fullscreen/XenoAtom adapter. |
| `Module` | PowerShell manifest, loader and formatting definitions. |
| `tests` | .NET and PowerShell regression tests. |

Keep content and layout decisions in core so the adapters produce the same text, styles and links. Adapters translate the shared presentation into framework objects; they do not parse Markdown or own the pager.

## Dependencies

The managed highlighting engine uses [Tint](https://github.com/sebastienros/tint), [GregsEx](https://github.com/sebastienros/gregsex), and Tint's grammars and themes. Markdown uses the signed Markdig assembly supplied by PowerShell. Image conversion can use the optional [Sixel module](https://github.com/trackd/Sixel); TextMate ships no image codecs.

Native adapters compile against Spectre.Console and XenoAtom.Terminal.UI. Their runtimes belong to the consuming application unless explicitly bundled with `-Renderer`.
