<#
.SYNOPSIS
Stamps the module and assembly release version before building.
.DESCRIPTION
Validates both version declarations before changing either source file.
.PARAMETER Version
Three-component release version.
.PARAMETER Root
Repository root containing Module and src.
.EXAMPLE
./.github/Set-ModuleVersion.ps1 -Version 0.4.0
.EXAMPLE
./.github/Set-ModuleVersion.ps1 -Version 0.3.1 -Root ./checkout
.OUTPUTS
None.
.NOTES
Does not build or publish the module.
#>
param(
    [Parameter(Mandatory)]
    [version]$Version,
    [string]$Root = (Join-Path $PSScriptRoot '..')
)

$ErrorActionPreference = 'Stop'
if ($Version.Build -lt 0 -or $Version.Revision -ge 0) {
    throw 'Release versions must have exactly three components.'
}
$declarations = @(
    @{ Path = 'Module/TextMate.psd1'; Pattern = "(?m)^(\s*ModuleVersion\s*=\s*')[^']+(')" }
    @{ Path = 'src/PSTextMate/PSTextMate.csproj'; Pattern = '(<Version>)[^<]+(</Version>)' }
)
$updates = foreach ($declaration in $declarations) {
    $path = [IO.Path]::GetFullPath((Join-Path $Root $declaration.Path))
    $content = [IO.File]::ReadAllText($path)
    $pattern = [regex]::new($declaration.Pattern)
    if ($pattern.Matches($content).Count -ne 1) {
        throw "Expected one version declaration in $path."
    }
    @{ Path = $path; Content = $pattern.Replace($content, { param($match) "$($match.Groups[1].Value)$Version$($match.Groups[2].Value)" }) }
}
foreach ($update in $updates) {
    [IO.File]::WriteAllText($update.Path, $update.Content)
}
