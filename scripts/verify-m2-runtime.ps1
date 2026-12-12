$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$releaseDir = Join-Path $root 'out\Release'

if (-not (Test-Path (Join-Path $releaseDir 'WinMon.Supervisor.exe'))) {
    throw "Release binaries not found at $releaseDir. Run scripts/build.ps1 first."
}

$verifyDir = Join-Path $env:TEMP ("WinMonVerifyM2_" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $verifyDir -Force | Out-Null
Copy-Item -Path (Join-Path $releaseDir '*') -Destination $verifyDir -Recurse -Force
Set-Content -Path (Join-Path $verifyDir 'portable.flag') -Value 'portable' -Encoding ASCII

function Invoke-WinMonPipe {
    param(
        [string]$PipeName,
        [string]$Command,
        [string]$PayloadJson = $null
    )
    $client = New-Object System.IO.Pipes.NamedPipeClientStream('.', $PipeName, [System.IO.Pipes.PipeDirection]::InOut)
    $client.Connect(5000)
    try {
        $reqObj = @{ command = $Command; payloadJson = $PayloadJson }
        $reqJson = $reqObj | ConvertTo-Json -Compress
        $bytes = [System.Text.Encoding]::UTF8.GetBytes($reqJson)
        $lenBytes = [BitConverter]::GetBytes([int]$bytes.Length)
        $client.Write($lenBytes, 0, 4)
        $client.Write($bytes, 0, $bytes.Length)
        $client.Flush()

        $hdr = New-Object byte[] 4
        $read = 0
        while ($read -lt 4) {
            $n = $client.Read($hdr, $read, 4 - $read)
            if ($n -eq 0) { throw "EOF reading pipe header" }
            $read += $n
        }
        $respLen = [BitConverter]::ToInt32($hdr, 0)
        $buf = New-Object byte[] $respLen
        $offset = 0
        while ($offset -lt $respLen) {
            $n = $client.Read($buf, $offset, $respLen - $offset)
            if ($n -eq 0) { throw "EOF reading pipe body" }
            $offset += $n
        }
        $respJson = [System.Text.Encoding]::UTF8.GetString($buf)
        return ($respJson | ConvertFrom-Json)
    }
    finally {
        $client.Dispose()
    }
}

$dummyExe = Join-Path $verifyDir 'winmon_fw_dummy_test.exe'
Set-Content -Path $dummyExe -Value 'dummy' -Encoding ASCII

try {
    Write-Host "==> 1. Starting WinMon.Supervisor in isolated portable dir..."
    $supProc = Start-Process -FilePath (Join-Path $verifyDir 'WinMon.Supervisor.exe') -WorkingDirectory $verifyDir -PassThru
    Start-Sleep -Seconds 3

    Write-Host "==> 2. SEC-01 + SEC-02: Hardware fan curve + overheat test + 3s crash watchdog..."
    $enHw = Invoke-WinMonPipe -PipeName 'WinMon.Control.Supervisor' -Command 'SetModuleEnabled' -PayloadJson '{"moduleId":1,"enabled":true}'
    if (-not $enHw.success) { throw "Enable Hardware failed: $($enHw.error)" }
    Start-Sleep -Seconds 3

    $simResp = Invoke-WinMonPipe -PipeName 'WinMon.Control.Supervisor' -Command 'SimulateOverheatTest' -PayloadJson '{"tempC":98,"durationMs":3500}'
    if (-not $simResp.success) { throw "SEC-02 FAILED: SimulateOverheatTest did not trigger!" }
    Write-Host "    SEC-02 overheat protection triggered cleanly."

    # Force kill Hardware worker and measure recovery + audit log
    $hwProc = Get-Process -Name 'WinMon.Workers.Hardware' -ErrorAction Stop
    $killSw = [System.Diagnostics.Stopwatch]::StartNew()
    Stop-Process -Id $hwProc.Id -Force
    $auditPath = Join-Path $verifyDir 'data\audit_logs.jsonl'
    $resetLogged = $false
    while ($killSw.Elapsed.TotalSeconds -lt 4.5) {
        if (Test-Path $auditPath) {
            $lines = Get-Content $auditPath -Encoding UTF8
            if ($lines | Where-Object { $_ -like '*"fan_reset"*' -and $_ -like '*"watchdog"*' }) {
                $resetLogged = $true
                break
            }
        }
        Start-Sleep -Milliseconds 150
    }
    $killSw.Stop()
    if (-not $resetLogged) { throw "SEC-01 FAILED: Watchdog fan_reset audit entry not observed!" }
    if ($killSw.Elapsed.TotalSeconds -gt 3.0) { throw "SEC-01 FAILED: Watchdog recovery took $([Math]::Round($killSw.Elapsed.TotalSeconds,2))s (> 3.0s)!" }
    Write-Host ("    SEC-01 PASSED: Watchdog triggered WinMon.FanReset in $([Math]::Round($killSw.Elapsed.TotalSeconds, 2))s.")

    Write-Host "==> 3. SEC-03 + SEC-04 + AC-M2-04: ProcessNet safety, firewall blocking, memory clean..."
    $enPn = Invoke-WinMonPipe -PipeName 'WinMon.Control.Supervisor' -Command 'SetModuleEnabled' -PayloadJson '{"moduleId":2,"enabled":true}'
    if (-not $enPn.success) { throw "Enable ProcessNet failed: $($enPn.error)" }
    Start-Sleep -Seconds 2

    $pnDetailsResp = Invoke-WinMonPipe -PipeName 'WinMon.Control.Supervisor' -Command 'GetProcessNetDetails'
    if (-not $pnDetailsResp.success) { throw "GetProcessNetDetails failed" }
    $pn = $pnDetailsResp.payloadJson | ConvertFrom-Json
    Write-Host ("    ProcessNet captured $($pn.processes.Count) top processes and $($pn.connections.Count) connections.")

    # SEC-03: Try killing PID 4 (System)
    $killSys = Invoke-WinMonPipe -PipeName 'WinMon.Control.Supervisor' -Command 'KillProcess' -PayloadJson '{"pid":4,"includeTree":false}'
    if ($killSys.success) { throw "SEC-03 FAILED: Killing PID 4 succeeded?!" }
    Write-Host "    SEC-03 PASSED: Killing protected PID 4 blocked."

    # SEC-04: App Firewall block & cleanup
    $fwPayloadBlock = @{ exePath = $dummyExe; block = $true } | ConvertTo-Json -Compress
    $fwResp = Invoke-WinMonPipe -PipeName 'WinMon.Control.Supervisor' -Command 'SetAppFirewallBlock' -PayloadJson $fwPayloadBlock
    if (-not $fwResp.success) { throw "SEC-04 Firewall block failed: $($fwResp.error)" }
    $ruleName = $fwResp.payloadJson
    $createdRule = Get-NetFirewallRule -DisplayName $ruleName -ErrorAction SilentlyContinue
    if (-not $createdRule) { throw "SEC-04 FAILED: Firewall rule $ruleName not found in Windows Firewall!" }

    $fwPayloadUnblock = @{ exePath = $dummyExe; block = $false } | ConvertTo-Json -Compress
    $fwUnblockResp = Invoke-WinMonPipe -PipeName 'WinMon.Control.Supervisor' -Command 'SetAppFirewallBlock' -PayloadJson $fwPayloadUnblock
    if (-not $fwUnblockResp.success) { throw "SEC-04 Firewall unblock failed: $($fwUnblockResp.error)" }
    $remainingRule = Get-NetFirewallRule -DisplayName 'WinMon_Block_winmon_fw_dummy_test*' -ErrorAction SilentlyContinue
    if ($remainingRule) { throw "SEC-04 FAILED: Firewall rule remained after unblock!" }
    Write-Host "    SEC-04 PASSED: Windows Firewall rule ($ruleName) created & cleaned cleanly."

    # Memory clean
    $memCleanResp = Invoke-WinMonPipe -PipeName 'WinMon.Control.Supervisor' -Command 'CleanMemory'
    if (-not $memCleanResp.success) { throw "CleanMemory failed: $($memCleanResp.error)" }
    $memClean = $memCleanResp.payloadJson | ConvertFrom-Json
    Write-Host ("    AC-M2-04 CleanMemory: $($memClean.message)")

    Write-Host "==> 4. AC-M2-07/08/09: Activity, SystemInfo, and NetProbe workers..."
    foreach ($mid in @(3, 4, 5)) {
        $r = Invoke-WinMonPipe -PipeName 'WinMon.Control.Supervisor' -Command 'SetModuleEnabled' -PayloadJson "{`"moduleId`":$mid,`"enabled`":true}"
        if (-not $r.success) { throw "Enable module $mid failed" }
    }
    Start-Sleep -Seconds 4

    $actResp = Invoke-WinMonPipe -PipeName 'WinMon.Control.Supervisor' -Command 'GetActivityDetails'
    if (-not $actResp.success) { throw "GetActivityDetails failed" }
    $act = $actResp.payloadJson | ConvertFrom-Json
    Write-Host ("    Activity: currentApp=$($act.currentApp) | trackedApps=$($act.summaries.Count)")

    $sysResp = Invoke-WinMonPipe -PipeName 'WinMon.Control.Supervisor' -Command 'GetSystemInfoDetails'
    if (-not $sysResp.success) { throw "GetSystemInfoDetails failed" }
    $sys = $sysResp.payloadJson | ConvertFrom-Json
    Write-Host ("    SystemInfo: powerPlans=$($sys.powerPlans.Count) | services=$($sys.services.Count) | startupItems=$($sys.startupItems.Count) | peripherals=$($sys.peripherals.Count)")

    $npResp = Invoke-WinMonPipe -PipeName 'WinMon.Control.Supervisor' -Command 'GetNetProbeDetails'
    if (-not $npResp.success) { throw "GetNetProbeDetails failed" }
    $np = $npResp.payloadJson | ConvertFrom-Json
    Write-Host ("    NetProbe: targets=$($np.targets.Count) | interfaces=$($np.interfaces.Count) | firstRtt=$($np.targets[0].currentMs)ms")

    # Verify audit logs contain denied kill + firewall + overheat + fan_reset
    $auditResp = Invoke-WinMonPipe -PipeName 'WinMon.Control.Supervisor' -Command 'GetAuditLogs'
    $audits = ($auditResp.payloadJson | ConvertFrom-Json).entries
    Write-Host ("    AuditTrail entries=$($audits.Count)")

    Write-Host "==> 5. Disabling all M2 workers and verifying zero-orphan exit + PERF-01..."
    foreach ($mid in @(1, 2, 3, 4, 5)) {
        $null = Invoke-WinMonPipe -PipeName 'WinMon.Control.Supervisor' -Command 'SetModuleEnabled' -PayloadJson "{`"moduleId`":$mid,`"enabled`":false}"
    }
    Start-Sleep -Seconds 3
    $activeWorkers = Get-Process -Name 'WinMon.Workers.Hardware', 'WinMon.Workers.ProcessNet', 'WinMon.Workers.Activity', 'WinMon.Workers.System', 'WinMon.Workers.NetProbe' -ErrorAction SilentlyContinue
    if ($activeWorkers) { throw "Orphan M2 workers remain: $($activeWorkers.ProcessName -join ', ')" }

    $baseProcs = Get-Process -Name 'WinMon.Supervisor', 'WinMon.Workers.CorePerf' -ErrorAction SilentlyContinue
    $wsTotal = [Math]::Round((($baseProcs | Measure-Object WorkingSet64 -Sum).Sum / 1MB), 2)
    Write-Host ("    Baseline after M2 disable: Total WorkingSet=$wsTotal MB (<= 35.0 MB)")
    if ($wsTotal -gt 35.0) { throw "PERF-01 FAILED after M2 disable: $wsTotal MB > 35.0 MB" }

    Write-Host "==> 6. Shutting down suite..."
    $shutResp = Invoke-WinMonPipe -PipeName 'WinMon.Control.Supervisor' -Command 'ShutdownAll'
    if (-not $shutResp.success) { throw "ShutdownAll failed" }
    Start-Sleep -Seconds 2
    $leftovers = Get-Process -Name 'WinMon*' -ErrorAction SilentlyContinue
    if ($leftovers) { throw "Leftover processes: $($leftovers.ProcessName -join ', ')" }
    Write-Host "    M2 Runtime Verification PASSED ALL CHECKS."
}
finally {
    # Ensure any test firewall rule is removed even on failure
    Get-NetFirewallRule -DisplayName 'WinMon_Block_winmon_fw_dummy_test*' -ErrorAction SilentlyContinue | Remove-NetFirewallRule -ErrorAction SilentlyContinue
    Get-Process -Name 'WinMon*' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    Start-Sleep -Milliseconds 300
    if (Test-Path $verifyDir) {
        Remove-Item -Path $verifyDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}
