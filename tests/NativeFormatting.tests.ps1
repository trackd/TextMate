BeforeAll {
    $moduleFile = Join-Path $PSScriptRoot '../output/TextMate.psd1'
    if (-not ('TextMateWidthHost' -as [type])) {
        Add-Type -Path (Join-Path $PSScriptRoot 'ConsoleWidthHost.cs')
    }
}

Describe 'Automatic native formatting' {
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
