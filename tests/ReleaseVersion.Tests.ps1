BeforeAll {
    $versionScript = Join-Path $PSScriptRoot '../.github/Get-NextReleaseVersion.ps1'
}

Describe 'Release version stamping' {
    BeforeAll {
        $stampScript = Join-Path $PSScriptRoot '../.github/Set-ModuleVersion.ps1'
    }

    BeforeEach {
        $root = Join-Path $TestDrive 'checkout'
        New-Item "$root/Module", "$root/src/PSTextMate" -ItemType Directory -Force | Out-Null
        # Match the real manifest's line-oriented declaration.
        [IO.File]::WriteAllText("$root/Module/TextMate.psd1", "@{`r`n    ModuleVersion = '0.3.0'`r`n}`r`n")
        [IO.File]::WriteAllText("$root/src/PSTextMate/PSTextMate.csproj", '<Project><PropertyGroup><Version>0.3.0</Version></PropertyGroup></Project>')
    }

    It 'stamps matching module and assembly versions without changing line endings' {
        & $stampScript -Version 0.3.1 -Root $root
        (Import-PowerShellDataFile "$root/Module/TextMate.psd1").ModuleVersion | Should -Be '0.3.1'
        ([xml](Get-Content "$root/src/PSTextMate/PSTextMate.csproj" -Raw)).Project.PropertyGroup.Version | Should -Be '0.3.1'
        [IO.File]::ReadAllText("$root/Module/TextMate.psd1") | Should -Be "@{`r`n    ModuleVersion = '0.3.1'`r`n}`r`n"
    }

    It 'leaves both files unchanged when a declaration is missing or ambiguous' -ForEach @(
        @{ Project = '<Project />' }
        @{ Project = '<Project><Version>0.3.0</Version><Version>0.4.0</Version></Project>' }
    ) {
        [IO.File]::WriteAllText("$root/src/PSTextMate/PSTextMate.csproj", $Project)
        $before = [IO.File]::ReadAllText("$root/Module/TextMate.psd1")
        { & $stampScript -Version 0.3.1 -Root $root } | Should -Throw '*Expected one version declaration*'
        [IO.File]::ReadAllText("$root/Module/TextMate.psd1") | Should -Be $before
        [IO.File]::ReadAllText("$root/src/PSTextMate/PSTextMate.csproj") | Should -Be $Project
    }

    It 'rejects versions without exactly three components' -ForEach @(
        @{ Version = '0.4' }
        @{ Version = '0.4.0.1' }
    ) {
        { & $stampScript -Version $Version -Root $root } | Should -Throw '*exactly three components*'
        (Import-PowerShellDataFile "$root/Module/TextMate.psd1").ModuleVersion | Should -Be '0.3.0'
    }
}

Describe 'Release version selection' {
    It 'increments the build for a small bugfix' {
        (& $versionScript -Version 0.5.7 -Increment Build).ToString() | Should -Be '0.5.8'
    }

    It 'resets the build when incrementing the minor version' {
        (& $versionScript -Version 0.5.7 -Increment Minor).ToString() | Should -Be '0.6.0'
    }

    It 'increments the highest stable published version and ignores prereleases' {
        $published = @('0.5.9', '0.6.2+metadata', '1.0.0-preview1')
        (& $versionScript -Version 0.5.7 -PublishedVersion $published -Increment Build).ToString() | Should -Be '0.6.3'
        (& $versionScript -Version 0.5.7 -PublishedVersion $published -Increment Minor).ToString() | Should -Be '0.7.0'
    }

    It 'keeps the manifest as the baseline when published versions are older or absent' {
        (& $versionScript -Version 0.5.7 -PublishedVersion @('0.4.9') -Increment Build).ToString() | Should -Be '0.5.8'
        (& $versionScript -Version 0.5.7 -PublishedVersion @() -Increment Minor).ToString() | Should -Be '0.6.0'
    }
}
