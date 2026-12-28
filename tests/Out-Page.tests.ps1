BeforeAll {
    if (-not (Get-Module 'TextMate')) {
        Import-Module (Join-Path $PSScriptRoot '..' 'output' 'TextMate.psd1') -ErrorAction Stop
    }

    Import-Module (Join-Path $PSScriptRoot 'testhelper.psm1') -Force

}

Describe 'Out-Page' {
    It 'Pages only the supplied lines and formats FileInfo as metadata' {
        $file = Join-Path $TestDrive 'example.txt'
        Set-Content -LiteralPath $file -Value @('first', 'second', 'excluded')
        $moduleFile = (Resolve-Path (Join-Path $PSScriptRoot '../output/TextMate.psd1')).Path
        $executable = Join-Path $PSHOME ($IsWindows ? 'pwsh.exe' : 'pwsh')
        $childCommand = @"
        Import-Module '$($moduleFile.Replace("'", "''"))' -ErrorAction Stop
        `$file = '$($file.Replace("'", "''"))'
        Get-Content -LiteralPath `$file -TotalCount 2 | Out-Page
        Get-Item -LiteralPath `$file | Out-Page
"@
        $output = & $executable -NoProfile -Command $childCommand
        $LASTEXITCODE | Should -Be 0
        $output[0..1] | Should -Be @('first', 'second')
        ($output -join "`n") | Should -Match 'example\.txt'
        ($output -join "`n") | Should -Not -Match 'excluded'
    }

    BeforeAll {
        function Invoke-IsolatedPager {
            param(
                [string]$Command,
                [string]$QuitOnText,
                [string]$Keys = '',
                [string]$NextPrompt = '',
                [switch]$Kitty
            )

            if (-not ('PipedPagerConsole' -as [type])) {
                Add-Type -Path (Join-Path $PSScriptRoot 'PipedPagerConsole.cs') -ErrorAction Stop
            }
            $moduleFile = (Resolve-Path (Join-Path $PSScriptRoot '../output/TextMate.psd1')).Path
            $helper = Join-Path $PSScriptRoot 'PipedPagerConsole.cs'
            $childScript = @"
            Import-Module '$($moduleFile.Replace("'", "''"))' -ErrorAction Stop
            $Command
            'PAGER-FINISHED'
"@
            $childCommand = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($childScript))
            $scriptText = @"
            Add-Type -Path '$($helper.Replace("'", "''"))' -ErrorAction Stop
            `$consoleOutput = [PipedPagerConsole]::AttachOutput()
            try {
                & (Join-Path `$PSHOME 'pwsh.exe') -NoProfile -EncodedCommand '$childCommand'
            }
            finally {
                `$consoleOutput.Dispose()
            }
"@
            $encodedCommand = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($scriptText))
            [PipedPagerConsole]::Run((Join-Path $PSHOME 'pwsh.exe'), $encodedCommand, $Kitty.IsPresent, $QuitOnText, $Keys, $NextPrompt).GetAwaiter().GetResult()
        }
    }

    It 'Unwraps long lines from multiple highlighted documents' -Skip:(-not $IsWindows) {
        $output = Invoke-IsolatedPager -QuitOnText 'SECOND-DOCUMENT' -Keys "w`e[C" -NextPrompt 'TAIL-MARKER' -Command @'
            $source = @(('x' * 90 + 'TAIL-MARKER'), 'SECOND-DOCUMENT')
            $source | Format-PowerShell | Out-Page
'@
        $output | Should -Match '(?s)SECOND-DOCUMENT.*TAIL-MARKER.*\?1049l.*PAGER-FINISHED'
    }

    It '<Scenario> on a Unix pseudoterminal' -Skip:$IsWindows -TestCases @(
        @{ Scenario = 'Interrupts a waiting producer'; Navigate = $false }
        @{ Scenario = 'Reads navigation and search keys'; Navigate = $true }
    ) {
        param($Scenario, $Navigate)
        $startInfo = [Diagnostics.ProcessStartInfo]::new('script')
        $startInfo.UseShellExecute = $false
        $startInfo.RedirectStandardInput = $true
        $startInfo.RedirectStandardOutput = $true
        $startInfo.Environment['TextMateTestModule'] = (Resolve-Path (Join-Path $PSScriptRoot '../output/TextMate.psd1')).Path
        $startInfo.Environment['TextMateTestNavigate'] = $Navigate.ToString()
        $childScript = @'
            $ErrorActionPreference = 'Stop'
            $deviceOption = $IsMacOS ? '-f' : '-F'
            & stty $deviceOption /dev/tty rows 24 cols 80
            Import-Module $env:TextMateTestModule
            try {
                if ($env:TextMateTestNavigate -eq 'True') {
                    1..100 | page
                    return
                }
                & {
                    'INTERRUPT-READY'
                    Start-Sleep -Seconds 30
                    'next'
                } | Out-Page
                'PAGER-CONTINUED'
            }
            finally {
                [Console]::WriteLine('PAGER-FINISHED')
            }
'@
        $encodedCommand = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($childScript))
        $executable = Join-Path $PSHOME 'pwsh'
        $startInfo.ArgumentList.Add('-q')
        if ($IsMacOS) {
            $startInfo.ArgumentList.Add('/dev/null')
            $startInfo.ArgumentList.Add($executable)
            $startInfo.ArgumentList.Add('-NoProfile')
            $startInfo.ArgumentList.Add('-EncodedCommand')
            $startInfo.ArgumentList.Add($encodedCommand)
        }
        else {
            $startInfo.ArgumentList.Add('-c')
            $startInfo.ArgumentList.Add("`"$executable`" -NoProfile -EncodedCommand $encodedCommand")
            $startInfo.ArgumentList.Add('/dev/null')
        }
        $process = [Diagnostics.Process]::Start($startInfo)
        $timeout = [Threading.CancellationTokenSource]::new([TimeSpan]::FromSeconds(15))
        $buffer = [char[]]::new(2048)
        $output = ''
        $replied = $false
        $interrupted = $false
        $moved = $false
        $searched = $false
        $quit = $false
        try {
            while ($true) {
                $count = $process.StandardOutput.ReadAsync([Memory[char]]::new($buffer), $timeout.Token).GetAwaiter().GetResult()
                if ($count -eq 0) {
                    break
                }
                $output += [string]::new($buffer, 0, $count)
                if (!$replied -and $output.Contains("`e[c")) {
                    $process.StandardInput.Write("`e[?0u`e[?62c")
                    $replied = $true
                }
                if ($Navigate) {
                    if (!$moved -and $output.Contains('1- 21/100')) {
                        $process.StandardInput.Write('j')
                        $moved = $true
                    }
                    if (!$searched -and $output.Contains('2- 22/100')) {
                        $process.StandardInput.Write('/')
                        $searched = $true
                    }
                    if (!$quit -and $output.Contains('Search: Enter Apply')) {
                        $process.StandardInput.Write("`rq")
                        $quit = $true
                    }
                }
                elseif (!$interrupted -and $output.Contains('INTERRUPT-READY')) {
                    $process.StandardInput.Write([char]3)
                    $interrupted = $true
                }
                if ($output.Contains('PAGER-FINISHED')) {
                    break
                }
            }
            if ($Navigate) {
                $output | Should -Match '(?s)\?1049h.*1- 21/100.*2- 22/100.*Search: Enter Apply.*\?1049l.*PAGER-FINISHED'
            }
            else {
                $output | Should -Match '(?s)\[\?u.*\?1049h.*INTERRUPT-READY.*\?1049l.*PAGER-FINISHED'
            }
            $output | Should -Not -Match '\[>1u|PAGER-CONTINUED'
        }
        finally {
            if (!$process.HasExited) {
                $process.Kill($true)
            }
            $process.Dispose()
            $timeout.Dispose()
        }
    }

    It 'Stops a waiting producer with Ctrl+C on a Kitty-capable terminal' -Skip:(-not $IsWindows) {
        $output = Invoke-IsolatedPager -Kitty -QuitOnText 'INTERRUPT-READY' -Keys ([string][char]3) -Command @'
            try {
                & {
                    'INTERRUPT-READY'
                    Start-Sleep -Seconds 30
                    'next'
                } | Out-Page
                'PAGER-CONTINUED'
            }
            finally {
                [Console]::WriteLine('PAGER-FINISHED')
            }
'@
        $output | Should -Match '(?s)\?1049h.*INTERRUPT-READY.*\?1049l.*PAGER-FINISHED'
        $output | Should -Not -Match '\[>1u'
        $output | Should -Not -Match 'PAGER-CONTINUED'
    }

    It 'Uses Kitty keyboard mode for a single document and restores it on exit' -Skip:(-not $IsWindows) {
        $output = Invoke-IsolatedPager -Kitty -QuitOnText 'Press ? for help' -Keys "`e[113u" -Command @'
            'Get-Process' | Format-PowerShell | Out-Page
'@
        $output | Should -Match '(?s)\[>1u.*Get-Process.*\[<u.*PAGER-FINISHED'
    }

    It 'Keeps a short stream on the main screen when requested' -Skip:(-not $IsWindows) {
        $output = Invoke-IsolatedPager -Command "'first', 'second' | Out-Page -PagingOptions @{ QuitIfOneScreen = `$true }"
        $output | Should -Match '(?s)first.*second.*PAGER-FINISHED'
        $output | Should -Not -Match '\?1049h'
    }

    It 'Opens interactive PowerShell help with pager arguments and returns on q' -Skip:(-not $IsWindows) {
        $output = Invoke-IsolatedPager -QuitOnText 'Press ? for help' -Command @'
            $env:PAGER = 'page -R -F'
            help Format-PowerShell -Full -ErrorAction Stop
'@
        $output | Should -Match '(?s)\?1049h.*Format-PowerShell.*Press \? for help.*\?1049l.*PAGER-FINISHED'
    }

    It 'Starts the interactive pager when the stream exceeds one screen' -Skip:(-not $IsWindows) {
        $output = Invoke-IsolatedPager -Command '1..100 | ForEach-Object { "line $_" } | Out-Page -PagingOptions @{ QuitIfOneScreen = $true }'
        $output | Should -Match '(?s)\?1049h.*line 1.*line 90.*\[1/1\].*\?1049l.*PAGER-FINISHED'
    }

    It 'Keeps a color opened in the preview on later streamed rows' -Skip:(-not $IsWindows) {
        $output = Invoke-IsolatedPager -QuitOnText '[1/1]' -Command @'
            & {
                "`e[31mfirst"
                2..12 | ForEach-Object { "line $_" }
                'after promotion'
            } | Out-Page -PagingOptions @{ QuitIfOneScreen = $true; Search = 'promotion' }
'@
        $output | Should -Match '(?s)\?1049h.*\[31m.*after .*promotion.*\?1049l.*PAGER-FINISHED'
    }

    It 'Finds a late match with a pinned header before the producer finishes' -Skip:(-not $IsWindows) {
        $output = Invoke-IsolatedPager -QuitOnText '[1/1]' -Command @'
            & {
                'HEADER'
                1..30 | ForEach-Object { "line $_" }
                Start-Sleep -Milliseconds 250
                'late match'
                Start-Sleep -Milliseconds 500
                'next'
            } | Out-Page -PagingOptions @{ PinHeader = $true; Search = 'MATCH' }
'@
        $output | Should -Match '(?s)HEADER.*late .*match.*\[1/1\].*PAGER-FINISHED'
    }

    It 'Starts a single highlighted document at its search match' -Skip:(-not $IsWindows) {
        $output = Invoke-IsolatedPager -QuitOnText '[1/1]' -Command @'
            $source = (1..40 | ForEach-Object { "Write-Output $_" }) -join "`n"
            $source | Format-PowerShell | Out-Page -PagingOptions @{ Search = '40'; Wrap = $false }
'@
        $output | Should -Match '(?s)Write-Output.*40.*\[1/1\].*PAGER-FINISHED'
    }

    It 'Allows horizontal navigation when a short stream has a wide line' -Skip:(-not $IsWindows) {
        $output = Invoke-IsolatedPager -QuitOnText 'Press ? for help' -Command @'
            ('x' * 100) | Out-Page -PagingOptions @{ Wrap = $false; QuitIfOneScreen = $true }
'@
        $output | Should -Match '(?s)\?1049h.*1-1/1.*\?1049l.*PAGER-FINISHED'
    }

    It 'Starts following a stream even when short-output handling is enabled' -Skip:(-not $IsWindows) {
        $output = Invoke-IsolatedPager -QuitOnText 'Following  ? help' -Command @'
            & {
                'first'
                Start-Sleep -Milliseconds 500
                'second'
            } | Out-Page -PagingOptions @{ Follow = $true; QuitIfOneScreen = $true }
'@
        $output | Should -Match '(?s)\?1049h.*Following  \? help.*\?1049l.*PAGER-FINISHED'
    }

    It 'Searches piped input and restores the terminal with <Terminal>' -Skip:(-not $IsWindows) -TestCases @(
        @{ Terminal = 'console' }
        @{ Terminal = 'WezTerm' }
        @{ Terminal = 'Windows Terminal' }
    ) {
        param($Terminal)
        if (-not ('PipedPagerConsole' -as [type])) {
            Add-Type -Path (Join-Path $PSScriptRoot 'PipedPagerConsole.cs') -ErrorAction Stop
        }
        $moduleFile = (Resolve-Path (Join-Path $PSScriptRoot '../output/TextMate.psd1')).Path
        $helper = Join-Path $PSScriptRoot 'PipedPagerConsole.cs'
        $scriptText = @'
        Add-Type -Path '__HELPER__' -ErrorAction Stop
        $consoleOutput = [PipedPagerConsole]::AttachOutput()
        try {
            $env:TextMateTestModule = '__MODULE__'
            $env:TERM_PROGRAM = '__PROGRAM__'
            $env:WT_SESSION = '__SESSION__'
            1..100 | ForEach-Object { "line $_" } | & (Join-Path $PSHOME 'pwsh.exe') -NoProfile -Command 'Import-Module $env:TextMateTestModule -ErrorAction Stop; $input | page; [PSTextMate.Terminal.TerminalCapabilities]::Current.KittyKeyboardSupport.ToString(); "PAGER-FINISHED"'
        }
        finally {
            $consoleOutput.Dispose()
        }
'@
        $scriptText = $scriptText.Replace('__HELPER__', $helper.Replace("'", "''"))
        $scriptText = $scriptText.Replace('__MODULE__', $moduleFile.Replace("'", "''"))
        $kitty = $Terminal -ne 'console'
        $scriptText = $scriptText.Replace('__PROGRAM__', ($Terminal -eq 'WezTerm' ? 'WezTerm' : ''))
        $scriptText = $scriptText.Replace('__SESSION__', ($Terminal -eq 'Windows Terminal' ? 'test-session' : ''))
        $encodedCommand = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($scriptText))
        $output = [PipedPagerConsole]::Run((Join-Path $PSHOME 'pwsh.exe'), $encodedCommand, $kitty).GetAwaiter().GetResult()
        if ($kitty) {
            $output | Should -Match '(?s)\[\?u.*\?1049h.*line 1.*line 90.*\[1/1\].*\?1049l.*Supported.*PAGER-FINISHED'
            $output | Should -Not -Match '\[>1u'
        }
        else {
            $output | Should -Match '(?s)\[\?u.*\?1049h.*line 1.*line 90.*\[1/1\].*\?1049l.*Unsupported.*PAGER-FINISHED'
        }
    }

    It 'Keeps piped input plain when stdout is redirected for <Command>' -TestCases @(
        @{ Command = 'Out-Page' }
        @{ Command = 'Format-PowerShell -Page' }
    ) {
        param($Command)
        $moduleFile = (Resolve-Path (Join-Path $PSScriptRoot '../output/TextMate.psd1')).Path
        $executable = Join-Path $PSHOME ($IsWindows ? 'pwsh.exe' : 'pwsh')
        $childCommand = "Import-Module '$($moduleFile.Replace("'", "''"))' -ErrorAction Stop; `$input | $Command"
        $output = @('first', 'second') | & $executable -NoProfile -Command $childCommand
        $LASTEXITCODE | Should -Be 0
        ($output -join "`n").Trim() | Should -BeExactly "first`nsecond"
    }

    It 'Serializes formatter rendering overrides across runspaces' {
        $check = {
            param($moduleFile, $resultFile)
            Import-Module $moduleFile -ErrorAction Stop
            $PSStyle.OutputRendering = 'Host'
            $entered = [Threading.ManualResetEventSlim]::new()
            $secondStarted = [Threading.ManualResetEventSlim]::new()
            $modes = [Collections.Concurrent.ConcurrentQueue[string]]::new()
            $first = [powershell]::Create()
            $second = [powershell]::Create()
            try {
                $worker = {
                    param($moduleFile, $entered, $secondStarted, $modes, $number)
                    Import-Module $moduleFile -ErrorAction Stop
                    if ($number -eq 2) {
                        if (-not $entered.Wait(10000)) { throw 'First formatter did not start' }
                        $secondStarted.Set()
                    }
                    $item = [pscustomobject]@{ Number = $number }
                    $item | Add-Member -MemberType ScriptProperty -Name Rendering -Value {
                        if ($this.Number -eq 1) {
                            $entered.Set()
                            if (-not $secondStarted.Wait(10000)) { throw 'Second pipeline did not start' }
                            Start-Sleep -Milliseconds 200
                        }
                        else {
                            Start-Sleep -Milliseconds 400
                        }
                        $modes.Enqueue($PSStyle.OutputRendering.ToString())
                        $PSStyle.OutputRendering.ToString()
                    }.GetNewClosure()
                    $item | Out-Page
                }
                $null = $first.AddScript($worker.ToString()).AddArgument($moduleFile).AddArgument($entered).AddArgument($secondStarted).AddArgument($modes).AddArgument(1)
                $null = $second.AddScript($worker.ToString()).AddArgument($moduleFile).AddArgument($entered).AddArgument($secondStarted).AddArgument($modes).AddArgument(2)
                $firstRun = $first.BeginInvoke()
                $secondRun = $second.BeginInvoke()
                $null = $first.EndInvoke($firstRun)
                $null = $second.EndInvoke($secondRun)
                if ($first.HadErrors -or $second.HadErrors) { throw 'Concurrent pager invocation failed' }
                [pscustomobject]@{
                    Modes = @($modes.ToArray())
                    After = $PSStyle.OutputRendering.ToString()
                } | ConvertTo-Json -Compress | Set-Content -LiteralPath $resultFile
            }
            finally {
                $first.Dispose()
                $second.Dispose()
                $entered.Dispose()
                $secondStarted.Dispose()
            }
        }
        $moduleFile = Join-Path $PSScriptRoot '../output/TextMate.psd1'
        $resultFile = Join-Path $TestDrive 'concurrent.json'
        $null = & (Join-Path $PSHOME ($IsWindows ? 'pwsh.exe' : 'pwsh')) -NoProfile -NonInteractive -Command $check -args $moduleFile, $resultFile
        $LASTEXITCODE | Should -Be 0
        $result = Get-Content -LiteralPath $resultFile -Raw | ConvertFrom-Json
        $result.Modes.Count | Should -BeGreaterOrEqual 2
        @($result.Modes | Where-Object { $_ -ne 'Ansi' }).Count | Should -Be 0
        $result.After | Should -BeExactly 'Host'
    }

    It 'Preserves rich content and order between separate object formatting groups' {
        $check = {
            param($moduleFile)
            Import-Module $moduleFile -ErrorAction Stop
            & {
                [pscustomobject]@{ Before = 'FIRST-MARKER' }
                [PSTextMate.Composition.TextContent]::Text('RICH-MARKER').Panel('Rich panel')
                'STRING-MARKER'
                [pscustomobject]@{ After = 'LAST-MARKER' }
            } | Out-Page
        }
        $moduleFile = Join-Path $PSScriptRoot '../output/TextMate.psd1'
        $output = & (Join-Path $PSHOME ($IsWindows ? 'pwsh.exe' : 'pwsh')) -NoProfile -NonInteractive -Command $check -args $moduleFile
        $LASTEXITCODE | Should -Be 0
        $text = $output -join "`n"
        $text | Should -Match '(?s)FIRST-MARKER.*Rich panel.*RICH-MARKER.*STRING-MARKER.*After.*LAST-MARKER'
    }

    It 'Writes redirected pipeline input before the producer completes' {
        $releaseFile = Join-Path $TestDrive 'release.txt'
        $moduleFile = Join-Path $PSScriptRoot '../output/TextMate.psd1'
        $commandText = @'
param($moduleFile, $releaseFile)
Import-Module $moduleFile -ErrorAction Stop
& {
    'early-output'
    while (-not [IO.File]::Exists($releaseFile)) { Start-Sleep -Milliseconds 20 }
    'late-output'
} | Out-Page
'@
        $scriptFile = Join-Path $TestDrive 'producer.ps1'
        Set-Content -LiteralPath $scriptFile -Value $commandText
        $startInfo = [Diagnostics.ProcessStartInfo]::new((Join-Path $PSHOME ($IsWindows ? 'pwsh.exe' : 'pwsh')))
        foreach ($argument in @('-NoProfile', '-NonInteractive', '-File', $scriptFile, $moduleFile, $releaseFile)) {
            $startInfo.ArgumentList.Add($argument)
        }
        $startInfo.UseShellExecute = $false
        $startInfo.RedirectStandardOutput = $true
        $startInfo.RedirectStandardError = $true
        $childProcess = [Diagnostics.Process]::Start($startInfo)
        try {
            $firstLine = $childProcess.StandardOutput.ReadLineAsync()
            $firstLine.Wait(10000) | Should -BeTrue
            $firstLine.Result | Should -BeExactly 'early-output'
            $childProcess.HasExited | Should -BeFalse
            Set-Content -LiteralPath $releaseFile -Value 'continue'
            $remaining = $childProcess.StandardOutput.ReadToEndAsync()
            $childProcess.WaitForExit(10000) | Should -BeTrue
            $childProcess.ExitCode | Should -Be 0
            $remaining.Result.Trim() | Should -BeExactly 'late-output'
            $childProcess.StandardError.ReadToEnd() | Should -BeNullOrEmpty
        }
        finally {
            if (-not $childProcess.HasExited) { $childProcess.Kill($true) }
            $childProcess.Dispose()
        }
    }
    It 'Ends only the upstream commands, not the calling script, when the pager closes early' {
        # Out-Page throws this when the user quits before the input ends; the statement after the pipeline must run.
        $control = [PSTextMate.Commands.OutPageCmdlet].Assembly.GetType('PSTextMate.Utilities.PipelineControl', $true)
        if (-not ('TextMateTests.StopAtThreeCommand' -as [type])) {
            Add-Type -TypeDefinition @'
using System;
using System.Management.Automation;
using System.Reflection;
namespace TextMateTests {
    [Cmdlet("Stop", "AtThree")]
    public sealed class StopAtThreeCommand : PSCmdlet {
        public static MethodInfo Create;
        [Parameter(ValueFromPipeline = true)] public int Value { get; set; }
        protected override void ProcessRecord() {
            if (Value == 3)
                throw (Exception)Create.Invoke(null, new object[] { this });
            WriteObject(Value);
        }
    }
}
'@
        }
        [TextMateTests.StopAtThreeCommand]::Create = $control.GetMethod('CreateStopUpstream', [Reflection.BindingFlags]'NonPublic, Static')
        Import-Module -Assembly ([TextMateTests.StopAtThreeCommand].Assembly) -Force
        $produced = [Collections.Generic.List[int]]::new()
        $result = & {
            1..1000 | ForEach-Object { $produced.Add($_); $_ } | Stop-AtThree
            'after'
        }
        $result | Should -Be @(1, 2, 'after')
        $produced.Count | Should -Be 3
    }

    It 'Accepts PowerShell help through PAGER with <Pager>' -TestCases @(
        @{ Pager = 'Out-Page' }
        @{ Pager = 'page' }
        @{ Pager = 'page -R -F' }
        @{ Pager = 'Out-Page -PagingOptions' }
    ) {
        param($Pager)
        $moduleFile = (Resolve-Path (Join-Path $PSScriptRoot '../output/TextMate.psd1')).Path
        $executable = Join-Path $PSHOME ($IsWindows ? 'pwsh.exe' : 'pwsh')
        $childCommand = @"
        Import-Module '$($moduleFile.Replace("'", "''"))' -ErrorAction Stop
        `$env:PAGER = '$Pager'
        help Format-PowerShell -Full -ErrorAction Stop
"@
        $output = & $executable -NoProfile -NonInteractive -Command $childCommand
        $LASTEXITCODE | Should -Be 0
        ($output -join "`n") | Should -Match 'Format-PowerShell'
        ($output -join "`n") | Should -Match 'Background'
    }

    It 'Has command metadata and help' {
        $cmd = Get-Command Out-Page -ErrorAction Stop
        $cmd | Should -Not -BeNullOrEmpty
        $cmd.ParameterSets.Count | Should -Be 1
        $cmd.Parameters['PagingOptions'].Attributes.Position | Should -Contain ([int]::MinValue)
        $cmd.Parameters['PagingOptions'].Attributes.ValueFromPipeline | Should -Not -Contain $true
        $cmd.Parameters.Keys | Should -Not -Contain 'Path'
        $cmd.Parameters.Keys | Should -Not -Contain 'QuitIfOneScreen'
        $cmd.Parameters['EaterOfArgs'].Attributes.DontShow | Should -Contain $true
        Get-Command -Module TextMate -Name Show-TextMatePage -ErrorAction Ignore | Should -BeNullOrEmpty

        $help = Get-Help Out-Page -Full
        $help.Synopsis | Should -Not -BeNullOrEmpty
    }

    It 'Rejects unknown option names during parameter binding' {
        { 'input' | Out-Page -PagingOptions @{ Path = 'unused.txt' } } | Should -Throw
    }

    It 'Rejects a search longer than the pager editor can hold' {
        { 'input' | Out-Page -PagingOptions @{ Search = 'a' * 257 } } | Should -Throw -ErrorId 'PagerSearchTooLong*'
    }

    It 'Preserves formatter styles without changing the producer rendering preference <Rendering>' -TestCases @(
        @{ Rendering = 'Host' }
        @{ Rendering = 'PlainText' }
    ) {
        param($Rendering)
        $check = {
            param($moduleFile, $rendering, $resultFile)
            Import-Module $moduleFile -ErrorAction Stop
            $PSStyle.OutputRendering = $rendering
            $producerModes = [Collections.Generic.List[string]]::new()
            & {
                foreach ($number in 1..2) {
                    $producerModes.Add($PSStyle.OutputRendering.ToString())
                    $item = [pscustomobject]@{ Number = $number }
                    # The getter runs inside the real PowerShell formatter, including its buffered End call.
                    $item | Add-Member -MemberType ScriptProperty -Name FormatterRendering -Value {
                        $PSStyle.OutputRendering.ToString()
                    }
                    $item
                }
            } | Out-Page
            [pscustomobject]@{
                ProducerModes = @($producerModes)
                After = $PSStyle.OutputRendering.ToString()
            } | ConvertTo-Json -Compress | Set-Content -LiteralPath $resultFile
        }
        $moduleFile = Join-Path $PSScriptRoot '../output/TextMate.psd1'
        $resultFile = Join-Path $TestDrive "$Rendering.json"
        $output = & (Join-Path $PSHOME ($IsWindows ? 'pwsh.exe' : 'pwsh')) -NoProfile -NonInteractive -Command $check -args $moduleFile, $Rendering, $resultFile
        $LASTEXITCODE | Should -Be 0
        $text = $output -join "`n"
        $text | Should -Match 'FormatterRendering'
        [regex]::Matches($text, '\bAnsi\b').Count | Should -Be 2
        $result = Get-Content -LiteralPath $resultFile -Raw | ConvertFrom-Json
        $result.ProducerModes | Should -Be @($Rendering, $Rendering)
        $result.After | Should -BeExactly $Rendering
    }

    It 'Decodes ANSI from <Kind> input before redirecting it as plain text' -TestCases @(
        @{ Kind = 'strings' }
        @{ Kind = 'formatted objects' }
    ) {
        param($Kind)
        $check = {
            param($moduleFile, $kind)
            Import-Module $moduleFile -ErrorAction Stop
            $PSStyle.OutputRendering = 'Ansi'
            $colored = "`e[38;2;12;34;56mColoredValue`e[0m"
            if ($kind -eq 'strings') { $colored | Out-Page }
            else { [pscustomobject]@{ Label = $colored; Count = 7 } | Out-Page }
        }
        $moduleFile = Join-Path $PSScriptRoot '../output/TextMate.psd1'
        $output = & (Join-Path $PSHOME ($IsWindows ? 'pwsh.exe' : 'pwsh')) -NoProfile -NonInteractive -Command $check -args $moduleFile, $Kind
        $LASTEXITCODE | Should -Be 0
        $text = $output -join "`n"
        $text | Should -Match 'ColoredValue'
        $text | Should -Not -Match '[\u001b\u241b]|38;2;12;34;56'
        if ($Kind -eq 'formatted objects') { $text | Should -Match 'Label\s+Count' }
    }
}
