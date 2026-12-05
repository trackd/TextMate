BeforeAll {
    Import-Module Microsoft.PowerShell.PSResourceGet -MinimumVersion 1.3.1 -ErrorAction Stop
    $tokens = $null
    $parseErrors = $null
    $ast = [Management.Automation.Language.Parser]::ParseFile((Join-Path $PSScriptRoot '../build.ps1'), [ref]$tokens, [ref]$parseErrors)
    $assignment = $ast.Find({ param($node)
        $node -is [Management.Automation.Language.AssignmentStatementAst] -and $node.Left.Extent.Text -eq '$restore'
    }, $false)
    $restore = [scriptblock]::Create($assignment.Right.Expression.ScriptBlock.Extent.Text.Trim().TrimStart('{').TrimEnd('}'))
}

Describe 'Build dependency restore' {
    BeforeEach {
        Mock Get-PSResourceRepository { [pscustomobject]@{ Uri = [uri]'https://pwsh.gallery/index.json'; Priority = 1; Trusted = $true } }
        Mock Get-Module { $null } -ParameterFilter { $null -ne $FullyQualifiedName }
        $destination = Join-Path $TestDrive 'Modules'
    }

    It 'Restores from PSGallery when the mirror throws a repository error' {
        Mock Save-PSResource {
            if ($Repository[0] -eq 'pwsh.gallery') {
                throw [Net.Http.HttpRequestException]::new('Mirror unavailable')
            }
            Set-Content -LiteralPath (Join-Path $Path 'restored.txt') -Value "$Name $Version"
        }
        & $restore @(@{ ModuleName = 'BuildProbe'; ModuleVersion = '1.2.3' }) $destination
        Get-Content -LiteralPath (Join-Path $destination 'restored.txt') | Should -Be 'BuildProbe [1.2.3,)'
    }

    It 'Fails restore when both repositories fail' {
        Mock Save-PSResource { throw 'Both repositories unavailable' }
        { & $restore @(@{ ModuleName = 'BuildProbe'; ModuleVersion = '1.2.3' }) $destination } |
            Should -Throw '*Both repositories unavailable*'
    }
}
