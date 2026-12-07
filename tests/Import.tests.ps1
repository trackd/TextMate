BeforeAll {
    $moduleFile = Join-Path $PSScriptRoot '../output/TextMate.psd1'
    $probeFile = Join-Path $TestDrive 'import-warning.ps1'
    @'
param([string]$ModuleFile, [string]$EncodingName, [string]$OutputTarget, [string]$ResultFile)
$ErrorActionPreference = 'Stop'
Add-Type -TypeDefinition @"
using System.Text;
public static class TextMateImportConsole {
    public static Encoding OutputEncoding { get; set; }
    public static bool IsOutputRedirected { get; set; }
}
"@
[TextMateImportConsole]::OutputEncoding = [Text.Encoding]::GetEncoding($EncodingName)
[TextMateImportConsole]::IsOutputRedirected = $OutputTarget -eq 'Redirected'
# Isolate the import-time console conditions without changing the real process encoding.
# Substitute only the import script's console reads; binary cmdlets use System.Console.
$isolatedModule = Join-Path (Split-Path $ResultFile) 'TextMate'
Copy-Item -LiteralPath (Split-Path $ModuleFile) -Destination $isolatedModule -Recurse -Force
$isolatedScript = Join-Path $isolatedModule 'TextMate.psm1'
$scriptText = [System.IO.File]::ReadAllText($isolatedScript).Replace('= [Console]::OutputEncoding', '= [TextMateImportConsole]::OutputEncoding').Replace('-not [Console]::IsOutputRedirected', '-not [TextMateImportConsole]::IsOutputRedirected')
[System.IO.File]::WriteAllText($isolatedScript, $scriptText)
$ModuleFile = Join-Path $isolatedModule 'TextMate.psd1'
$originalCodePage = [System.Console]::OutputEncoding.CodePage
$importWarnings = @(Import-Module $ModuleFile -WarningAction Continue 3>&1 | Where-Object { $_ -is [System.Management.Automation.WarningRecord] })
$repeatWarnings = @(Import-Module $ModuleFile -WarningAction Continue 3>&1 | Where-Object { $_ -is [System.Management.Automation.WarningRecord] })
$commandWarnings = @('int value = 42;' | Format-CSharp -WarningAction Continue 3>&1 | Where-Object { $_ -is [System.Management.Automation.WarningRecord] })
$pagerWarnings = @('text' | Out-Page -WarningAction Continue 3>&1 | Where-Object { $_ -is [System.Management.Automation.WarningRecord] })
[pscustomobject]@{
    ImportWarnings = $importWarnings.Count
    Message = ($importWarnings | ForEach-Object Message) -join "`n"
    RepeatWarnings = $repeatWarnings.Count
    CommandWarnings = $commandWarnings.Count
    PagerWarnings = $pagerWarnings.Count
    OriginalCodePage = $originalCodePage
    FinalCodePage = [System.Console]::OutputEncoding.CodePage
} | ConvertTo-Json -Compress | Set-Content -LiteralPath $ResultFile -Encoding utf8
'@ | Set-Content -LiteralPath $probeFile -Encoding utf8
}

Describe 'Module import encoding warning' {
    It 'Warns only at import for a non-UTF8 console and never on command invocation' {
        $resultFile = Join-Path $TestDrive 'legacy.json'
        $null = & (Join-Path $PSHOME ($IsWindows ? 'pwsh.exe' : 'pwsh')) -NoProfile -File $probeFile -ModuleFile $moduleFile -EncodingName us-ascii -OutputTarget Console -ResultFile $resultFile
        $LASTEXITCODE | Should -Be 0
        $result = Get-Content -LiteralPath $resultFile -Raw | ConvertFrom-Json
        $result.ImportWarnings | Should -Be 1
        $result.Message | Should -Match '20127'
        $result.Message | Should -Match ([regex]::Escape('PowerShell profile ($PROFILE), before importing TextMate'))
        $result.Message | Should -Match ([regex]::Escape('$OutputEncoding = [console]::InputEncoding = [console]::OutputEncoding = [System.Text.UTF8Encoding]::new()'))
        $result.RepeatWarnings | Should -Be 0
        $result.CommandWarnings | Should -Be 0
        $result.PagerWarnings | Should -Be 0
        $result.FinalCodePage | Should -Be $result.OriginalCodePage
    }

    It 'Does not warn for <EncodingName> with <OutputTarget> output' -ForEach @(
        @{ EncodingName = 'utf-8'; OutputTarget = 'Console' }
        @{ EncodingName = 'us-ascii'; OutputTarget = 'Redirected' }
    ) {
        $resultFile = Join-Path $TestDrive "$EncodingName-$OutputTarget.json"
        $null = & (Join-Path $PSHOME ($IsWindows ? 'pwsh.exe' : 'pwsh')) -NoProfile -File $probeFile -ModuleFile $moduleFile -EncodingName $EncodingName -OutputTarget $OutputTarget -ResultFile $resultFile
        $LASTEXITCODE | Should -Be 0
        $result = Get-Content -LiteralPath $resultFile -Raw | ConvertFrom-Json
        $result.ImportWarnings | Should -Be 0
        $result.RepeatWarnings | Should -Be 0
        $result.CommandWarnings | Should -Be 0
        $result.PagerWarnings | Should -Be 0
        $result.FinalCodePage | Should -Be $result.OriginalCodePage
    }
}
