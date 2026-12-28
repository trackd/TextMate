Describe 'TextMate paging in a background job' {
    It 'Delivers every line to the receiving host without a key prompt' {
        if (-not ('TextMateWidthHost' -as [type])) {
            Add-Type -Path (Join-Path $PSScriptRoot 'ConsoleWidthHost.cs')
        }
        $moduleFile = (Resolve-Path (Join-Path $PSScriptRoot '../output/TextMate.psd1')).Path
        $testHost = [TextMateWidthHost]::new()
        $testHost.SetHeight(8)
        $runspace = [runspacefactory]::CreateRunspace($testHost)
        $command = [powershell]::Create()
        try {
            $runspace.Open()
            $command.Runspace = $runspace
            $null = $command.AddScript({
                param($moduleFile)
                $job = Start-Job -ArgumentList $moduleFile -ScriptBlock {
                    param($moduleFile)
                    Import-Module $moduleFile -ErrorAction Stop
                    1..100 | ForEach-Object { "line $_" } | Out-Page
                }
                try {
                    $null = Wait-Job -Job $job -Timeout 15
                    if ($job.State -ne 'Completed') {
                        throw "Pager job ended in state $($job.State)"
                    }
                    Receive-Job -Job $job -ErrorAction Stop
                }
                finally {
                    Remove-Job -Job $job -Force
                }
            }.ToString()).AddArgument($moduleFile)
            $null = $command.Invoke()
            $command.HadErrors | Should -BeFalse
            $testHost.Reads | Should -Be 0
            $testHost.Output.Trim() -split '\r?\n' | Should -Be @(1..100 | ForEach-Object { "line $_" })
        }
        finally {
            $command.Dispose()
            $runspace.Dispose()
        }
    }
}

Describe 'TextMate paging over PSRP' -Skip:(-not $IsWindows) {
    BeforeAll {
        if (-not ('TextMateWidthHost' -as [type])) {
            Add-Type -Path (Join-Path $PSScriptRoot 'ConsoleWidthHost.cs')
        }
        $moduleFile = (Resolve-Path (Join-Path $PSScriptRoot '../output/TextMate.psd1')).Path
        $serverProcess = Start-Process -FilePath (Join-Path $PSHOME 'pwsh.exe') -ArgumentList @(
            '-NoProfile', '-Command', 'Start-Sleep -Seconds 180'
        ) -WindowStyle Hidden -PassThru

        function Invoke-RemotePagerCase {
            param(
                [scriptblock]$Source,
                [char[]]$Keys,
                [string]$Search
            )

            $testHost = [TextMateWidthHost]::new()
            $testHost.SetHeight(8)
            foreach ($key in $Keys) {
                $testHost.AddKey($key)
            }
            $testHost.Search = $Search
            $connection = [System.Management.Automation.Runspaces.NamedPipeConnectionInfo]::new($serverProcess.Id)
            $connection.OpenTimeout = 10000
            $runspace = [runspacefactory]::CreateRunspace($testHost, $connection)
            $command = [powershell]::Create()
            try {
                $runspace.Open()
                $command.Runspace = $runspace
                $null = $command.AddScript($Source.ToString()).AddArgument($moduleFile)
                $pending = $command.BeginInvoke()
                if (-not $pending.AsyncWaitHandle.WaitOne(15000)) {
                    Stop-Process -Id $serverProcess.Id -Force
                    throw 'Remote pager timed out'
                }
                $result = @($command.EndInvoke($pending))
                if ($command.HadErrors) {
                    throw ($command.Streams.Error | Out-String)
                }
                [pscustomobject]@{
                    Output = $testHost.Output
                    Reads = $testHost.Reads
                    Results = $result
                }
            }
            finally {
                $command.Dispose()
                $runspace.Dispose()
            }
        }

        $stream = {
            param($moduleFile)
            Import-Module $moduleFile -ErrorAction Stop
            $script:produced = 0
            & {
                foreach ($number in 1..100) {
                    $script:produced++
                    "line $number"
                }
            } | Out-Page
            $script:produced
        }
    }

    AfterAll {
        if ($serverProcess -and -not $serverProcess.HasExited) {
            Stop-Process -Id $serverProcess.Id -Force
        }
        if ($serverProcess) {
            $serverProcess.Dispose()
        }
    }

    It 'stops upstream at the first page and lets the script continue' {
        $case = Invoke-RemotePagerCase -Source $stream -Keys 'q'
        $case.Reads | Should -Be 1
        $case.Results | Should -Be 8
        $case.Output | Should -Match 'line 7'
        $case.Output | Should -Not -Match 'line 8'
    }

    It 'does not prompt for an exact screen of rows' {
        $case = Invoke-RemotePagerCase -Source {
            param($moduleFile)
            Import-Module $moduleFile -ErrorAction Stop
            1..7 | Out-Page
        }
        $case.Reads | Should -Be 0
        $case.Output | Should -Match '7'
    }

    It 'supports page, line and backward navigation' {
        $case = Invoke-RemotePagerCase -Source $stream -Keys ' ', "`r", 'b', 'q'
        $case.Reads | Should -Be 4
        $case.Output | Should -Match 'line 15'
        ([regex]::Matches($case.Output, 'line 1\r?\n')).Count | Should -Be 2
    }

    It 'searches forward as new rows arrive' {
        $case = Invoke-RemotePagerCase -Source $stream -Keys '/', 'q' -Search 'line 50'
        $case.Output | Should -Match 'line 50'
        $case.Output | Should -Not -Match 'line 49'
        $case.Results | Should -Be 57
    }

    It 'starts at a matching remote row without an initial keypress' {
        $case = Invoke-RemotePagerCase -Keys 'q' -Source {
            param($moduleFile)
            Import-Module $moduleFile -ErrorAction Stop
            1..100 | ForEach-Object { "line $_" } | Out-Page -PagingOptions @{ Search = 'LINE 50' }
        }
        $case.Reads | Should -Be 1
        $case.Output | Should -Match 'line 50'
        $case.Output | Should -Match 'line 56'
        $case.Output | Should -Not -Match 'line 49|line 57'
    }

    It 'streams the rest when the host cannot read keys' {
        $case = Invoke-RemotePagerCase -Source $stream
        $case.Reads | Should -Be 1
        $case.Output | Should -Match 'line 100'
    }

    It 'replays marked pages without consuming more upstream input' {
        $case = Invoke-RemotePagerCase -Source $stream -Keys 'm', 'a', ' ', "'", 'a', 'q'
        $case.Results | Should -Be 15
        ([regex]::Matches($case.Output, 'line 1\r?\n')).Count | Should -Be 2
    }

    It 'pages formatted PowerShell source through the client host' {
        $case = Invoke-RemotePagerCase -Keys 'q' -Source {
            param($moduleFile)
            Import-Module $moduleFile -ErrorAction Stop
            1..20 | ForEach-Object { "Write-Output $_" } | Format-PowerShell -Page
            'continued'
        }
        $case.Reads | Should -Be 1
        $case.Output | Should -Match 'Write-Output 7'
        $case.Output | Should -Not -Match 'Write-Output 8'
        $case.Results | Should -Be 'continued'
    }

    It 'uses the host for ordinary formatted objects' {
        $case = Invoke-RemotePagerCase -Keys 'q' -Source {
            param($moduleFile)
            Import-Module $moduleFile -ErrorAction Stop
            1..30 | ForEach-Object { [pscustomobject]@{ Number = $_ } } | Out-Page
        }
        $case.Reads | Should -Be 1
        $case.Output | Should -Match 'Number'
        $case.Output | Should -Not -Match '30'
    }
}
