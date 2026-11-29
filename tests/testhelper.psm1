using namespace System.Management.Automation;

function _GetSpectreRenderable {
    param(
        [Parameter(Mandatory)]
        [object] $RenderableObject,
        [switch] $EscapeAnsi,
        [Nullable[int]] $Width
    )
    # Render with the Spectre assembly the renderable was built against: PwshSpectreConsole's or the bundled one.
    $renderable = $RenderableObject.psobject.BaseObject
    $contract = $renderable.GetType().GetInterfaces().Where({ $_.FullName -eq 'Spectre.Console.Rendering.IRenderable' }, 'First')[0]
    if (-not $contract) { throw "Expected a native Spectre renderable, got $($renderable.GetType().FullName)." }
    $spectre = $contract.Assembly
    $writer = [IO.StringWriter]::new([cultureinfo]::InvariantCulture)
    $settings = [Activator]::CreateInstance($spectre.GetType('Spectre.Console.AnsiConsoleSettings', $true))
    $settings.Out = [Activator]::CreateInstance($spectre.GetType('Spectre.Console.AnsiConsoleOutput', $true), @($writer))
    $settings.Ansi = $EscapeAnsi ? 'No' : 'Yes'
    $settings.ColorSystem = 'TrueColor'
    $settings.Interactive = 'No'
    $console = $spectre.GetType('Spectre.Console.AnsiConsole', $true)::Create($settings)
    # The console type is internal; use its public interface. CI detection can override the requested ANSI setting.
    $consoleContract = $spectre.GetType('Spectre.Console.IAnsiConsole', $true)
    $profile = $consoleContract.GetProperty('Profile').GetValue($console)
    $profile.Capabilities.Ansi = -not $EscapeAnsi
    $profile.Capabilities.Links = -not $EscapeAnsi
    if ($Width -gt 0) { $profile.Width = $Width }
    # Invoke returns $null for this void method; keep it out of the function's output.
    [void]$consoleContract.GetMethod('Write', [type[]]@($contract)).Invoke($console, @($renderable))
    $writer.ToString()
}



function Get-HostBuffer {
    <#
    Applications that use the GetConsoleScreenBufferInfo family of APIs to retrieve the active console colors in Win32 format and then attempt to transform them into cross-platform VT sequences (for example, by transforming BACKGROUND_RED to \x1b[41m) may interfere with Terminal's ability to detect what background color the application is attempting to use.

    Application developers are encouraged to choose either Windows API functions or VT sequences for adjusting colors and not attempt to mix them.
    https://learn.microsoft.com/en-us/windows/terminal/troubleshooting#technical-notes
    https://learn.microsoft.com/en-us/windows/console/getconsolescreenbufferinfoex
    #>
    $windowSize = $host.UI.RawUI.WindowSize
    $windowPosition = $host.UI.RawUI.WindowPosition
    $windowWidth = $windowSize.Width
    $windowHeight = $windowSize.Height
    $windowRect = [System.Management.Automation.Host.Rectangle]::new(
        $windowPosition.X,
        $windowPosition.Y,
        ($windowPosition.X + $windowWidth - 1),
        ($windowPosition.Y + $windowHeight - 1))
    $windowBuffer = $host.UI.RawUI.GetBufferContents($windowRect)
    foreach ($x in 0..($windowHeight - 1)) {
        $row = foreach ($y in 0..($windowWidth - 1)) {
            $windowBuffer[$x, $y].Character
        }
        -join $row
    }
}

Export-ModuleMember -Function _GetSpectreRenderable, Get-HostBuffer
