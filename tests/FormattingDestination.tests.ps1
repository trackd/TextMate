BeforeAll {
    Import-Module (Join-Path $PSScriptRoot '../output/TextMate.psd1') -ErrorAction Stop
    $probe = [PSTextMate.Rendering.OutputRenderer].Assembly.GetType('PSTextMate.Utilities.PowerShellOutput').
        GetMethod('IsHostOutput', [Reflection.BindingFlags]'Static,NonPublic').CreateDelegate([Func[bool]])
    $formatFile = Join-Path $TestDrive 'Sink.format.ps1xml'
    @'
<Configuration><ViewDefinitions><View><Name>TextMateSinkProbe</Name>
<ViewSelectedBy><TypeName>TextMate.SinkProbe</TypeName></ViewSelectedBy>
<CustomControl><CustomEntries><CustomEntry><CustomItem><ExpressionBinding><ScriptBlock>
$_.Results.Add($_.Probe.Invoke()); $_.Text
</ScriptBlock></ExpressionBinding></CustomItem></CustomEntry></CustomEntries></CustomControl>
</View></ViewDefinitions></Configuration>
'@ | Set-Content -LiteralPath $formatFile
    if (-not ('TextMateWidthHost' -as [type])) {
        Add-Type -Path (Join-Path $PSScriptRoot 'ConsoleWidthHost.cs')
    }
    $runspace = [Management.Automation.Runspaces.RunspaceFactory]::CreateRunspace([TextMateWidthHost]::new())
    $runspace.Open()
    $pipeline = [PowerShell]::Create()
    $pipeline.Runspace = $runspace
    $null = $pipeline.AddCommand('Update-FormatData').AddParameter('PrependPath', $formatFile)
    $null = $pipeline.Invoke()
    $pipeline.Commands.Clear()
}

AfterAll {
    $pipeline.Dispose()
    $runspace.Dispose()
}

Describe 'Formatting destination' {
    It 'Distinguishes terminal output from captured formatting for <Command>' -ForEach @(
        @{ Command = 'Out-Default'; HostOutput = $true }
        @{ Command = 'Out-Host'; HostOutput = $true }
        @{ Command = 'Out-String'; HostOutput = $false }
        @{ Command = 'Out-File'; HostOutput = $false }
        @{ Command = 'Format-Custom'; HostOutput = $false }
    ) {
        $results = [Collections.Generic.List[bool]]::new()
        $value = [pscustomobject]@{ PSTypeName = 'TextMate.SinkProbe'; Text = 'content'; Probe = $probe; Results = $results }
        $file = Join-Path $TestDrive 'captured.txt'
        $runspace.SessionStateProxy.SetVariable('value', $value)
        $null = $pipeline.AddScript('param($sink, $file) if ($sink -eq "Out-File") { $value | Out-File -LiteralPath $file } else { $value | & $sink }').AddArgument($Command).AddArgument($file)
        $captured = $pipeline.Invoke()
        $pipeline.Commands.Clear()
        $pipeline.HadErrors | Should -BeFalse
        $results.Count | Should -Be 1
        $results[0] | Should -Be $HostOutput
        if ($Command -eq 'Out-String') { $captured[0].ToString() | Should -Match 'content' }
        if ($Command -eq 'Out-File') { Get-Content -LiteralPath $file -Raw | Should -Match 'content' }
    }

    It 'Captures image-bearing document text without graphics packets' {
        $packet = "`e_Ga=T,f=100,c=2,r=2;AAAA`e\"
        $document = [PSTextMate.Terminal.VT]::Parse("before${packet}after")
        $text = $document | Out-String
        $file = Join-Path $TestDrive 'document.txt'
        $document | Out-File -LiteralPath $file
        foreach ($captured in @($text, (Get-Content -LiteralPath $file -Raw))) {
            $captured | Should -Match 'before'
            $captured | Should -Match 'after'
            $captured | Should -Not -Match ([regex]::Escape("`e_G"))
        }
    }
}
