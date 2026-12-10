param([Guid]$AdapterId, [switch]$Remove)

$ErrorActionPreference = 'Stop'
$taskName = 'v2rayN QoL RU - Zapret adapter'

try {
    if ($Remove) {
        $task = Get-ScheduledTask -TaskPath '\' | Where-Object TaskName -eq $taskName
        if ($task) {
            Disable-ScheduledTask -InputObject $task | Out-Null
            $scheduler = New-Object -ComObject 'Schedule.Service'
            $scheduler.Connect()
            $registeredTask = $scheduler.GetFolder('\').GetTask($taskName)
            $deadline = [DateTime]::UtcNow.AddSeconds(50)
            while ($registeredTask.GetInstances(0).Count -gt 0) {
                if ([DateTime]::UtcNow -ge $deadline) {
                    throw 'The binding task is still finishing its current run.'
                }
                Start-Sleep -Milliseconds 250
            }
            Unregister-ScheduledTask -InputObject $task -Confirm:$false
        }
        exit 0
    }

    $repair = {
        param([Guid]$AdapterId, [string]$ExpectedSignature)

        $ErrorActionPreference = 'Stop'
        $service = Get-CimInstance -ClassName Win32_Service -Filter "Name='zapret'"
        $key = 'HKLM:\SYSTEM\CurrentControlSet\Services\zapret'
        $installationProperty = 'v2rayN-QoL-RU-ZapretInstallation'
        $registration = Get-ItemProperty -LiteralPath $key -ErrorAction SilentlyContinue
        $strategy = $registration.'zapret-discord-youtube'
        $core = [regex]::Match($service.PathName + '', '(?i)^"[^"]+\\(?<core>winws2?\.exe)"\s')
        $capture = '(?i)(?<=\s)--wf-(?:iface|raw(?:-filter)?)(?==|\s|$)'
        $prefix = if ($core.Groups['core'].Value -eq 'winws2.exe') { '--wf-raw-filter=ifIdx=' } else { '--wf-iface=' }
        $pattern = '(?i)(?<=\s)' + [regex]::Escape($prefix) + '(?<index>[1-9][0-9]*)(?=\s|$)'
        $binding = [regex]::Match($service.PathName + '', $pattern)
        if ($strategy -notmatch ' \(TUN [1-9][0-9]*\)$' -or !$core.Success -or !$binding.Success -or
            [regex]::Matches($service.PathName, $capture).Count -ne 1) {
            return
        }

        $installation = $registration.$installationProperty
        if (!$installation) {
            if ($ExpectedSignature) {
                return
            }
            $installation = [Guid]::NewGuid().ToString('D')
            New-ItemProperty -LiteralPath $key -Name $installationProperty -PropertyType String -Value $installation | Out-Null
        }

        # Pin the service installation and command. Only the interface index may vary.
        $number = $binding.Groups['index']
        $normalized = $service.PathName.Remove($number.Index, $number.Length).Insert($number.Index, '{index}')
        $sha256 = [Security.Cryptography.SHA256]::Create()
        try {
            $signature = [BitConverter]::ToString($sha256.ComputeHash(
                [Text.Encoding]::Unicode.GetBytes("$installation`n$strategy`n$normalized"))).Replace('-', '')
        } finally {
            $sha256.Dispose()
        }
        if (!$ExpectedSignature) {
            return $signature
        }
        if ($signature -cne $ExpectedSignature -or $service.StartMode -eq 'Disabled') {
            return
        }

        $adapter = Get-NetAdapter -Physical | Where-Object { $_.Status -eq 'Up' -and [Guid]$_.InterfaceGuid -eq $AdapterId } |
            Select-Object -First 1
        if (!$adapter -or $adapter.ifIndex -le 0) {
            return
        }
        $index = $adapter.ifIndex.ToString([Globalization.CultureInfo]::InvariantCulture)
        $command = $service.PathName
        if ($number.Value -ne $index) {
            $current = Get-CimInstance -ClassName Win32_Service -Filter "Name='zapret'"
            $registration = Get-ItemProperty -LiteralPath $key -ErrorAction SilentlyContinue
            if ($current.PathName -cne $service.PathName -or $current.StartMode -eq 'Disabled' -or
                $registration.'zapret-discord-youtube' -cne $strategy -or $registration.$installationProperty -cne $installation) {
                return
            }
            $command = $service.PathName.Remove($number.Index, $number.Length).Insert($number.Index, $index)
            $changed = Invoke-CimMethod -InputObject $current -MethodName Change -Arguments @{ PathName = $command }
            if ($changed.ReturnValue -ne 0) {
                throw "Win32_Service.Change failed: $($changed.ReturnValue)"
            }
        }

        # A previous tick may have updated the service while it was starting. Check the actual process.
        if ($service.State -eq 'Running' -and $service.ProcessId -gt 0) {
            $process = Get-CimInstance -ClassName Win32_Process -Filter "ProcessId=$($service.ProcessId)"
            $running = [regex]::Match($process.CommandLine + '', $pattern)
            if ($running.Success -and $running.Groups['index'].Value -ne $index) {
                $current = Get-CimInstance -ClassName Win32_Service -Filter "Name='zapret'"
                if ($current.State -eq 'Running' -and $current.ProcessId -eq $service.ProcessId -and
                    $current.PathName -ceq $command -and $current.StartMode -ne 'Disabled' -and
                    (Get-ItemProperty -LiteralPath $key -ErrorAction SilentlyContinue).$installationProperty -ceq $installation) {
                    $stop = Invoke-CimMethod -InputObject $current -MethodName StopService
                    if ($stop.ReturnValue -in 5, 6) {
                        return # The service is already stopping or stopped.
                    }
                    if ($stop.ReturnValue -ne 0) {
                        throw "Win32_Service.StopService failed: $($stop.ReturnValue)"
                    }
                    $controller = Get-Service -Name zapret
                    try {
                        $controller.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(25))
                    } finally {
                        $controller.Dispose()
                    }
                    $current = Get-CimInstance -ClassName Win32_Service -Filter "Name='zapret'"
                    if ($current.State -eq 'Stopped' -and $current.PathName -ceq $command -and $current.StartMode -ne 'Disabled' -and
                        (Get-ItemProperty -LiteralPath $key -ErrorAction SilentlyContinue).$installationProperty -ceq $installation) {
                        $start = Invoke-CimMethod -InputObject $current -MethodName StartService
                        if ($start.ReturnValue -notin 0, 10) {
                            throw "Win32_Service.StartService failed: $($start.ReturnValue)"
                        }
                    }
                }
            }
        }
    }

    $signature = & $repair -AdapterId $AdapterId
    if (!$signature) {
        exit 2
    }
    $code = "& { $repair } -AdapterId '$($AdapterId.ToString('D'))' -ExpectedSignature '$signature'"
    $encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($code))
    $action = New-ScheduledTaskAction -Execute "$PSHOME\powershell.exe" `
        -Argument "-NoProfile -NonInteractive -WindowStyle Hidden -EncodedCommand $encoded"
    $principal = New-ScheduledTaskPrincipal -UserId 'S-1-5-18' -LogonType ServiceAccount -RunLevel Highest
    $triggers = @(
        New-ScheduledTaskTrigger -AtStartup
        New-ScheduledTaskTrigger -Once -At (Get-Date).AddMinutes(1) -RepetitionInterval (New-TimeSpan -Minutes 1)
    )
    $settings = New-ScheduledTaskSettingsSet -StartWhenAvailable -AllowStartIfOnBatteries `
        -DontStopIfGoingOnBatteries -MultipleInstances IgnoreNew -ExecutionTimeLimit (New-TimeSpan -Minutes 3)
    Register-ScheduledTask -TaskPath '\' -TaskName $taskName -Action $action -Principal $principal `
        -Trigger $triggers -Settings $settings -Force | Out-Null
    Start-ScheduledTask -TaskPath '\' -TaskName $taskName
    exit 0
} catch {
    Write-Error -ErrorRecord $_ -ErrorAction Continue
    exit 1
}
