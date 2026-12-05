#!/usr/bin/env pwsh
#Requires -Version 7.6
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',
    [switch]$SkipHelp,
    [switch]$SkipTests,
    [switch]$BuildAndTestOnly,
    [string]$Task,
    [switch]$RestoreDependencies,
    [ValidateSet('Spectre', 'Fullscreen', 'XenoAtom')]
    [string[]]$Renderer = @()
)

$ErrorActionPreference = 'Stop'
$requiredModules = @{
    InvokeBuild = '5.14.23'
    'Microsoft.PowerShell.PlatyPS' = '1.0.3'
    Pester = '6.3.0'
    PSReadLine = '2.4.5'
    'Microsoft.PowerShell.PSResourceGet' = '1.3.1'
}
$moduleSpecifications = @(
    foreach ($module in $requiredModules.GetEnumerator()) {
        @{
            ModuleName = $module.Key
            ModuleVersion = $module.Value
        }
    }
)
$modulePath = Join-Path $PSScriptRoot '.tools' 'Modules'
$env:PSModulePath = $modulePath + [IO.Path]::PathSeparator + $env:PSModulePath
# Restore in a separate process: its bundled PSResourceGet may differ from the selected runtime.
$powerShellPath = Join-Path $PSHOME $(if ($IsWindows) { 'pwsh.exe' } else { 'pwsh' })
$restore = {
    param($moduleSpecifications, $modulePath)
    $ErrorActionPreference = 'Stop'
    # PowerShell 7.6 includes PSResourceGet; use it to restore the build tools.
    Import-Module Microsoft.PowerShell.PSResourceGet -ErrorAction Stop
    $mirror = Get-PSResourceRepository -Name pwsh.gallery -ErrorAction SilentlyContinue
    if (-not $mirror) {
        Register-PSResourceRepository -Name pwsh.gallery -Uri 'https://pwsh.gallery/index.json' -Priority 1 -Trusted
    }
    elseif ($mirror.Uri -ne [uri]'https://pwsh.gallery/index.json') {
        throw 'The pwsh.gallery repository must use https://pwsh.gallery/index.json.'
    }
    elseif ($mirror.Priority -ne 1 -or -not $mirror.Trusted) {
        Set-PSResourceRepository -Name pwsh.gallery -Priority 1 -Trusted
    }
    if (-not (Get-PSResourceRepository -Name PSGallery -ErrorAction SilentlyContinue)) {
        Register-PSResourceRepository -PSGallery -Priority 50
    }
    foreach ($module in $moduleSpecifications) {
        if (Get-Module -ListAvailable -FullyQualifiedName $module) { continue }
        $version = "[$($module.ModuleVersion),)"
        $null = New-Item -ItemType Directory -Path $modulePath -Force
        try {
            Save-PSResource -Name $module.ModuleName -Version $version -Path $modulePath `
                -Repository pwsh.gallery -TrustRepository -Quiet -ErrorAction Stop
        }
        catch {
            Write-Verbose "Mirror restore failed for $($module.ModuleName): $_. Trying PSGallery."
            Save-PSResource -Name $module.ModuleName -Version $version -Path $modulePath `
                -Repository PSGallery -TrustRepository -Quiet -ErrorAction Stop
        }
    }
}
& $powerShellPath -NoProfile -NonInteractive -Command $restore -args $moduleSpecifications, $modulePath
if ($LASTEXITCODE -ne 0) {
    throw "Build dependency restore failed with exit code $LASTEXITCODE."
}
$moduleImports = @(
    foreach ($module in $moduleSpecifications) {
        $installed = Get-Module -ListAvailable -FullyQualifiedName $module |
            Sort-Object Version -Descending | Select-Object -First 1
        if (-not $installed) {
            throw "Build dependency $($module.ModuleName) is not available after bootstrap."
        }
        $installed.Path
    }
)

if ($RestoreDependencies.IsPresent) {
    foreach ($module in $moduleImports) {
        Import-Module -Name $module -ErrorAction Stop
    }
    return
}

$buildParameters = @{
    Configuration = $Configuration
    SkipHelp      = $SkipHelp.IsPresent
    SkipTests     = $SkipTests.IsPresent
    File          = Join-Path $PSScriptRoot 'TextMate.build.ps1'
    Task          = 'All'
    Result        = 'buildResult'
    Safe          = $true
    Renderer      = $Renderer
}

if ($Task) {
    $buildParameters.Task = $Task
}
elseif ($BuildAndTestOnly.IsPresent) {
    $buildParameters.Task = 'BuildAndTest'
}

# Keep the module assembly out of the calling session so it can be rebuilt.
$worker = {
    param($parameters, $moduleImports)
    $ErrorActionPreference = 'Stop'
    foreach ($module in $moduleImports) {
        Import-Module -Name $module -ErrorAction Stop
    }
    Invoke-Build @parameters
    if ($buildResult.Error) { exit 1 }
}
& $powerShellPath -NoProfile -Command $worker -args $buildParameters, $moduleImports
exit $LASTEXITCODE
