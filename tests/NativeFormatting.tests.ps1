BeforeAll {
    $moduleFile = Join-Path $PSScriptRoot '../output/TextMate.psd1'
    if (-not ('TextMateWidthHost' -as [type])) {
        Add-Type -Path (Join-Path $PSScriptRoot 'ConsoleWidthHost.cs')
    }
}

Describe 'Automatic native formatting' {
    It 'Displays Markdown without extra outer blank rows while preserving paragraph spacing and document order' {
        $widthHost = [TextMateWidthHost]::new()
        $runspace = [Management.Automation.Runspaces.RunspaceFactory]::CreateRunspace($widthHost)
        $pipeline = [PowerShell]::Create()
        try {
            $runspace.Open()
            $pipeline.Runspace = $runspace
            $null = $pipeline.AddScript('param($moduleFile) Import-Module $moduleFile; & { "first`n`nlast" | Format-Markdown; "second" | Format-Markdown } | Out-Default').AddArgument($moduleFile)
            $null = $pipeline.Invoke()
            $pipeline.HadErrors | Should -BeFalse
            $plain = [regex]::Replace($widthHost.Output, '\x1b\[[0-9;]*m', '').Replace("`r`n", "`n")
            $plain | Should -BeExactly "first`n`nlast`nsecond`n"
        }
        finally {
            $pipeline.Dispose()
            $runspace.Dispose()
        }
    }

    It 'Returns image-bearing document text to a custom host' {
        $widthHost = [TextMateWidthHost]::new()
        $runspace = [Management.Automation.Runspaces.RunspaceFactory]::CreateRunspace($widthHost)
        $pipeline = [PowerShell]::Create()
        try {
            $runspace.Open()
            $pipeline.Runspace = $runspace
            $null = $pipeline.AddScript('param($moduleFile) Import-Module $moduleFile; $packet="`e_Ga=T,f=100,c=2,r=2;AAAA`e\"; [PSTextMate.Terminal.VT]::Parse("before${packet}after") | Out-Default').AddArgument($moduleFile)
            $null = $pipeline.Invoke()
            $pipeline.HadErrors | Should -BeFalse
            $widthHost.Output | Should -Match 'before'
            $widthHost.Output | Should -Match 'after'
            $widthHost.Output | Should -Not -Match ([regex]::Escape("`e_G"))
        }
        finally {
            $pipeline.Dispose()
            $runspace.Dispose()
        }
    }
}
