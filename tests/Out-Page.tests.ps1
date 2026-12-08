BeforeAll {
    if (-not (Get-Module 'TextMate')) {
        Import-Module (Join-Path $PSScriptRoot '..' 'output' 'TextMate.psd1') -ErrorAction Stop
    }

    Import-Module (Join-Path $PSScriptRoot 'testhelper.psm1') -Force

}

Describe 'Out-Page' {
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

    It 'Has command metadata and help' {
        $cmd = Get-Command Out-Page -ErrorAction Stop
        $cmd | Should -Not -BeNullOrEmpty

        $help = Get-Help Out-Page -Full
        $help.Synopsis | Should -Not -BeNullOrEmpty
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
