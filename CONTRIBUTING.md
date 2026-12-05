# Contributing

Use PowerShell 7.6 or newer and the .NET 10 SDK. Run commands below from the repository root.
On Linux and macOS, use `pwsh` in place of `pwsh.exe`.

## Building

Prepare the pinned build tools (including Pester 6.3.0), build the module and import the result:

```powershell
pwsh.exe -NoProfile -File ./.github/Initialize-Build.ps1
pwsh.exe -NoProfile -File ./build.ps1 -Task BuildModule
Import-Module ./output/TextMate.psd1
```

`build.ps1` also restores missing tools automatically. Tool versions are pinned there, except PSResourceGet, which accepts 1.3.1 or newer and selects the newest installed version. PowerShell's built-in PSResourceGet saves missing tools into the ignored `.tools/Modules` directory, preferring `pwsh.gallery` with PSGallery as a fallback. Bootstrap registers the repositories as needed, but does not install into user module directories or change profiles.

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
| `src/PSTextMate/Rendering/Spectre` | Native Spectre rendering. |
| `src/PSTextMate/Rendering/XenoAtom` | Native Fullscreen/XenoAtom rendering. |
| `Module` | PowerShell manifest, loader and formatting definitions. |
| `tests` | .NET and PowerShell regression tests. |

Keep content and layout decisions in core so the adapters produce the same text, styles and links. Adapters translate the shared presentation into framework objects; they do not parse Markdown or own the pager.

## Releases

Run the **Release** GitHub Actions workflow on the default branch for a minor release, or **Release bugfix (+1 build)** for a patch release. For example, `0.3.7` becomes `0.4.0` or `0.3.8`, respectively. Version selection starts from the highest stable version in the manifest or gallery.

Both workflows stamp the manifest and assembly version, run the full build/test matrix, and package the default module without bundled UI runtimes. After validation, they commit the version, publish the tested package to PSGallery, and attach that same package to a GitHub release. Configure the `PSGALLERY_API_KEY` repository secret first; branch protection must allow the release version commit. A concurrent default-branch update stops publication rather than forcing a push.

## Dependencies

The managed highlighting engine uses [Tint](https://github.com/sebastienros/tint), [GregsEx](https://github.com/sebastienros/gregsex), and Tint's grammars and themes. Markdown uses the signed Markdig assembly supplied by PowerShell. Image conversion can use the optional [Sixel module](https://github.com/trackd/Sixel); TextMate ships no image codecs.

The main project compiles against Spectre.Console and XenoAtom.Terminal.UI. Their runtimes come from the consuming PowerShell modules unless explicitly bundled with `-Renderer`. UI implementation types stay internal so importing TextMate or using built-in output does not load either framework. Restart PowerShell after replacing a loaded UI runtime.

Module packaging removes debug symbols and dependency JSON from `lib`; the custom loader resolves assemblies directly. License sources stay in the repository and are embedded in the main DLL, with no loose notices file in the installed module.
