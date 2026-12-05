#! /usr/bin/pwsh
#Requires -Version 7.6 -Module InvokeBuild
param(
    [string]$Configuration = 'Release',
    [switch]$SkipHelp,
    [switch]$SkipTests,
    [ValidateSet('Spectre', 'Fullscreen', 'XenoAtom')]
    [string[]]$Renderer = @()
)

Write-Host "$($PSBoundParameters.GetEnumerator())" -ForegroundColor Cyan

$modulename = [System.IO.Path]::GetFileName($PSCommandPath) -replace '\.build\.ps1$'
# $modulename = 'PSTextMate'

$script:folders = @{
    ModuleName       = $modulename
    ProjectRoot      = $PSScriptRoot
    TempLib          = Join-Path $PSScriptRoot 'templib'
    OutputPath       = Join-Path $PSScriptRoot 'output'
    DestinationPath  = Join-Path $PSScriptRoot 'output' 'lib'
    ModuleSourcePath = Join-Path $PSScriptRoot 'Module'
    DocsPath         = Join-Path $PSScriptRoot 'docs' 'en-us'
    TestPath         = Join-Path $PSScriptRoot 'tests'
    CsprojPath       = Join-Path $PSScriptRoot 'src' 'PSTextMate' 'PSTextMate.csproj'
}

task Clean {
    if (Test-Path $folders.OutputPath) {
        $resolvedOutput = [System.IO.Path]::GetFullPath($folders.OutputPath)
        $expectedOutput = [System.IO.Path]::Combine($PSScriptRoot, 'output')
        if ($resolvedOutput -ne $expectedOutput) {
            throw "Refusing to clean unexpected output path '$resolvedOutput'."
        }
        Remove-Item -LiteralPath $resolvedOutput -Recurse -Force -ErrorAction Stop
    }
    New-Item -Path $folders.OutputPath -ItemType Directory -Force | Out-Null
}


task Build {
    if (-not (Test-Path $folders.CsprojPath)) {
        Write-Warning 'C# project not found, skipping Build'
        return
    }
    $spectre = ($Renderer -contains 'Spectre').ToString().ToLowerInvariant()
    $xenoAtom = ($Renderer -contains 'XenoAtom' -or $Renderer -contains 'Fullscreen').ToString().ToLowerInvariant()
    exec {
        dotnet publish $folders.CsprojPath --configuration $Configuration --nologo --verbosity minimal --output $folders.DestinationPath "-p:BundleSpectreRuntime=$spectre" "-p:BundleXenoAtomRuntime=$xenoAtom"
    }
    $unexpected = Get-ChildItem -LiteralPath $folders.DestinationPath -File -Recurse | Where-Object {
        ($spectre -eq 'false' -and $_.Name -like 'Spectre.*.dll') -or
        ($xenoAtom -eq 'false' -and $_.Name -match '^(XenoAtom|Wcwidth)\..*\.dll$')
    }
    if ($unexpected) {
        throw "Unrequested UI runtime assemblies would ship: $($unexpected.Name -join ', ')"
    }
}

task ModuleFiles {
    if (Test-Path $folders.ModuleSourcePath) {
        Get-ChildItem -Path $folders.ModuleSourcePath -File | Copy-Item -Destination $folders.OutputPath -Force
    }
    else {
        Write-Warning "Module directory not found at: $($folders.ModuleSourcePath)"
    }
}

task GenerateHelp -if (-not $SkipHelp) {
    if (-not (Test-Path $folders.DocsPath)) {
        Write-Warning "Documentation path not found at: $($folders.DocsPath)"
        return
    }
    $modulePath = Join-Path $folders.OutputPath ($folders.ModuleName + '.psd1')
    if (-not (Test-Path $modulePath)) {
        Write-Warning "Module manifest not found at: $modulePath. Skipping help generation."
        return
    }

    Import-Module $modulePath -Force

    $helpOutputPath = Join-Path $folders.OutputPath 'en-US'
    New-Item -Path $helpOutputPath -ItemType Directory -Force | Out-Null

    $allCommandHelp = Get-ChildItem -Path $folders.DocsPath -Filter '*.md' -Recurse -File |
        Where-Object { $_.Name -ne "$($folders.ModuleName).md" } |
        Import-MarkdownCommandHelp

    if ($allCommandHelp.Count -gt 0) {
        $tempOutputPath = Join-Path $helpOutputPath 'temp'
        Export-MamlCommandHelp -CommandHelp $allCommandHelp -OutputFolder $tempOutputPath -Force | Out-Null

        $generatedFile = Get-ChildItem -Path $tempOutputPath -Filter '*.xml' -Recurse -File | Select-Object -First 1
        if ($generatedFile) {
            # PlatyPS 1.0 emits fenced example code in introduction paragraphs, leaving dev:code empty.
            # Populate standard MAML code/remarks so Get-Help exposes executable examples correctly.
            $maml = [xml][IO.File]::ReadAllText($generatedFile.FullName)
            foreach ($example in $maml.SelectNodes('//*[local-name()="example"]')) {
                $codeNode = $example.SelectSingleNode('*[local-name()="code"]')
                $introduction = $example.SelectSingleNode('*[local-name()="introduction"]')
                $remarks = $example.SelectSingleNode('*[local-name()="remarks"]')
                if (-not $codeNode -or -not $introduction -or $codeNode.InnerText.Trim()) { continue }
                $text = ($introduction.ChildNodes | ForEach-Object InnerText) -join "`n"
                $fences = [regex]::Matches($text, '(?ms)^```[^\r\n]*\r?\n(.*?)^```[ \t]*\r?$')
                if ($fences.Count -eq 0) { continue }
                $codeNode.InnerText = (($fences | ForEach-Object { $_.Groups[1].Value.TrimEnd() }) -join "`n`n")
                $explanation = [regex]::Replace($text, '(?ms)^```[^\r\n]*\r?\n(.*?)^```[ \t]*\r?$', '')
                $explanation = $explanation.Replace([char]0x80, ' ').Trim()
                $remarks.RemoveAll()
                if ($explanation) {
                    $paragraph = $maml.CreateElement('maml', 'para', $introduction.NamespaceURI)
                    $paragraph.InnerText = $explanation
                    $null = $remarks.AppendChild($paragraph)
                }
                $introduction.RemoveAll()
            }
            $maml.Save($generatedFile.FullName)
            Move-Item -Path $generatedFile.FullName -Destination $helpOutputPath -Force
        }
        Remove-Item -Path $tempOutputPath -Recurse -Force -ErrorAction SilentlyContinue
    }
}

task Test -if (-not $SkipTests) {
    if (-not (Test-Path $folders.TestPath)) {
        Write-Warning "Test directory not found at: $($folders.TestPath)"
        return
    }

    Import-Module (Join-Path $folders.OutputPath ($folders.ModuleName + '.psd1')) -ErrorAction Stop
    Import-Module (Join-Path $folders.TestPath 'testhelper.psm1') -ErrorAction Stop

    $pesterConfig = New-PesterConfiguration
    # $pesterConfig.Output.Verbosity = 'Detailed'
    $pesterConfig.Run.Path = $folders.TestPath
    $pesterConfig.Filter.ExcludeTag = @(
        if ($Renderer -notcontains 'Spectre') { 'Adapter'; 'BundledSpectre' }
        if ($Renderer -notcontains 'Fullscreen' -and $Renderer -notcontains 'XenoAtom') { 'BundledFullscreen' }
        if ($Renderer -notcontains 'Spectre' -or ($Renderer -notcontains 'Fullscreen' -and $Renderer -notcontains 'XenoAtom')) { 'BothRenderers' }
    )
    $pesterConfig.Run.Throw = $true
    $pesterConfig.Run.Exit = $false
    $pesterConfig.Run.PassThru = $true
    if ($env:CI) {
        $pesterConfig.TestResult.Enabled = $true
        $pesterConfig.TestResult.OutputPath = Join-Path $PSScriptRoot 'TestResults' 'pester.xml'
    }
    $pesterConfig.Debug.WriteDebugMessages = $false
    $result = Invoke-Pester -Configuration $pesterConfig
    if ($result.TotalCount -eq 0) {
        throw 'No PowerShell tests were discovered.'
    }
}

task DotNetTest -if (-not $SkipTests) {
    exec {
        dotnet test (Join-Path $PSScriptRoot 'tests' 'PSTextMate.Tests' 'PSTextMate.Tests.csproj') --configuration $Configuration --nologo --logger trx --results-directory (Join-Path $PSScriptRoot 'TestResults')
    }
    if ($Renderer -contains 'Spectre') {
        exec {
            dotnet test (Join-Path $PSScriptRoot 'tests' 'PSTextMate.AdapterTests' 'PSTextMate.AdapterTests.csproj') --configuration $Configuration --nologo --logger trx --results-directory (Join-Path $PSScriptRoot 'TestResults')
        }
    }
}

task CleanAfter {
    if ($script:folders.DestinationPath -and (Test-Path $script:folders.DestinationPath)) {
        # Custom assembly loaders resolve DLLs directly; library deps files are unused.
        Get-ChildItem $script:folders.DestinationPath -File -Recurse |
            Where-Object { $_.Extension -in '.pdb', '.json', '.txt' } |
            ForEach-Object { Remove-Item -LiteralPath $_.FullName -Force -ErrorAction Stop }
    }
}


task All -Jobs Clean, Build, ModuleFiles, GenerateHelp, CleanAfter, Test, DotNetTest
task BuildAndTest -Jobs Clean, Build, ModuleFiles, GenerateHelp, CleanAfter, Test, DotNetTest
task BuildModule -Jobs Clean, Build, ModuleFiles, GenerateHelp, CleanAfter
