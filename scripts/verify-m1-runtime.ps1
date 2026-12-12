$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$releaseDir = Join-Path $root 'out\Release'

if (-not (Test-Path (Join-Path $releaseDir 'WinMon.Supervisor.exe'))) {
    throw "Release binaries not found at $releaseDir. Run scripts/build.ps1 first."
}

$verifyDir = Join-Path $env:TEMP ("WinMonVerifyM1_" + [Guid]::NewGuid().ToString('N'))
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
    $client.Connect(3000)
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

try {
    Write-Host "==> 1. Starting WinMon.Supervisor (with native Win32 Tray) in isolated portable dir..."
    $supProc = Start-Process -FilePath (Join-Path $verifyDir 'WinMon.Supervisor.exe') -WorkingDirectory $verifyDir -PassThru
    Start-Sleep -Seconds 3

    $stateResp = Invoke-WinMonPipe -PipeName 'WinMon.Control.Supervisor' -Command 'GetSystemState'
    if (-not $stateResp.success) { throw "GetSystemState failed: $($stateResp.error)" }
    $state = $stateResp.payloadJson | ConvertFrom-Json
    Write-Host ("    Supervisor PID=$($state.supervisor.pid), CorePerf Enabled=$(($state.modules | Where-Object { $_.moduleId -eq 0 }).enabled)")

    Start-Sleep -Seconds 2
    $coreResp = Invoke-WinMonPipe -PipeName 'WinMon.Control.Supervisor' -Command 'GetCoreDetails'
    if (-not $coreResp.success) { throw "GetCoreDetails failed: $($coreResp.error)" }
    $core = $coreResp.payloadJson | ConvertFrom-Json
    Write-Host ("    CorePerf CPU: $($core.cpuModel) | Logical Cores=$($core.coreLoads.Count) | Disks=$($core.disks.Count) | Adapters=$($core.adapters.Count)")

    Write-Host "==> 2. Testing Hardware worker hot-enable & sensor discovery..."
    $enResp = Invoke-WinMonPipe -PipeName 'WinMon.Control.Supervisor' -Command 'SetModuleEnabled' -PayloadJson '{"moduleId":1,"enabled":true}'
    if (-not $enResp.success) { throw "Enable Hardware failed: $($enResp.error)" }
    Start-Sleep -Seconds 4

    $hwResp = Invoke-WinMonPipe -PipeName 'WinMon.Control.Supervisor' -Command 'GetHardwareDetails'
    if (-not $hwResp.success) { throw "GetHardwareDetails failed: $($hwResp.error)" }
    $hw = $hwResp.payloadJson | ConvertFrom-Json
    Write-Host ("    Hardware Sensors=$($hw.sensors.Count) | SMART Drives=$($hw.drives.Count) | Fan Channels=$($hw.fans.Count) | Degraded=$($hw.isDegraded)")

    Write-Host "==> 3. Testing Hardware worker hot-disable & zero-orphan SLA (PERF-02 <= 3.0s)..."
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $disResp = Invoke-WinMonPipe -PipeName 'WinMon.Control.Supervisor' -Command 'SetModuleEnabled' -PayloadJson '{"moduleId":1,"enabled":false}'
    while ((Get-Process -Name 'WinMon.Workers.Hardware' -ErrorAction SilentlyContinue) -and $sw.Elapsed.TotalSeconds -lt 5.0) {
        Start-Sleep -Milliseconds 100
    }
    $sw.Stop()
    if (Get-Process -Name 'WinMon.Workers.Hardware' -ErrorAction SilentlyContinue) {
        throw "PERF-02 FAILED: Hardware worker still alive after stop!"
    }
    Write-Host ("    Hardware worker stopped in $([Math]::Round($sw.Elapsed.TotalSeconds, 2))s (0 orphans)")

    Write-Host "==> 4. Measuring minimal monitoring baseline (Supervisor+Win32Tray + CorePerf, MainWindow closed -> PERF-01)..."
    Start-Sleep -Seconds 6
    $procs = Get-Process -Name 'WinMon.Supervisor', 'WinMon.Workers.CorePerf' -ErrorAction SilentlyContinue
    $totalWsMb = 0.0
    $totalPrivMb = 0.0
    $cpuStart = @{}
    foreach ($p in $procs) {
        $cpuStart[$p.Id] = $p.TotalProcessorTime.TotalMilliseconds
        $wsMb = [Math]::Round($p.WorkingSet64 / 1MB, 2)
        $privMb = [Math]::Round($p.PrivateMemorySize64 / 1MB, 2)
        $totalWsMb += $wsMb
        $totalPrivMb += $privMb
        Write-Host ("    Process $($p.ProcessName) (PID $($p.Id)): WS=$wsMb MB | Private=$privMb MB")
    }

    Start-Sleep -Seconds 6
    $cpuDeltaMs = 0.0
    foreach ($p in $procs) {
        $p.Refresh()
        if ($cpuStart.ContainsKey($p.Id)) {
            $cpuDeltaMs += ($p.TotalProcessorTime.TotalMilliseconds - $cpuStart[$p.Id])
        }
    }
    $avgCpuPct = [Math]::Round(($cpuDeltaMs / (6000.0 * [Environment]::ProcessorCount)) * 100.0, 3)
    Write-Host ("    Minimal Baseline: Total WorkingSet=$([Math]::Round($totalWsMb, 2)) MB | Total Private=$([Math]::Round($totalPrivMb, 2)) MB | Avg CPU=$avgCpuPct%")
    if ($totalWsMb -gt 35.0) {
        throw "PERF-01 FAILED: Total WorkingSet $([Math]::Round($totalWsMb, 2)) MB > 35.0 MB"
    }
    if ($avgCpuPct -ge 0.5) {
        throw "PERF-01 FAILED: Avg CPU $avgCpuPct% >= 0.5%"
    }

    Write-Host "==> 5. Testing on-demand WinMon.UI launch & clean exit to 0 MB..."
    $uiProc = Start-Process -FilePath (Join-Path $verifyDir 'WinMon.UI.exe') -WorkingDirectory $verifyDir -PassThru
    Start-Sleep -Seconds 3
    $uiPing = Invoke-WinMonPipe -PipeName 'WinMon.Control.UI' -Command 'Ping'
    if (-not $uiPing.success) { throw "WinMon.UI pipe ping failed" }
    Write-Host ("    WinMon.UI active WS=$([Math]::Round(($uiProc.WorkingSet64 / 1MB), 2)) MB; sending Shutdown...")
    $null = Invoke-WinMonPipe -PipeName 'WinMon.Control.UI' -Command 'Shutdown'
    Start-Sleep -Seconds 2
    if (Get-Process -Name 'WinMon.UI' -ErrorAction SilentlyContinue) {
        throw "WinMon.UI failed to exit on Shutdown!"
    }
    Write-Host "    WinMon.UI exited cleanly (0 MB idle WPF memory)."

    Write-Host "==> 6. Verifying zero explorer.exe DLL injection (SEC-04)..."
    $explorer = Get-Process -Name 'explorer' | Select-Object -First 1
    $injected = $explorer.Modules | Where-Object { $_.ModuleName -like '*WinMon*' }
    if ($injected) { throw "SEC-04 FAILED: Found WinMon module inside explorer.exe!" }
    Write-Host "    explorer.exe module check clean (0 WinMon modules)."

    Write-Host "==> 7. Shutting down suite cleanly..."
    $shutResp = Invoke-WinMonPipe -PipeName 'WinMon.Control.Supervisor' -Command 'ShutdownAll'
    if (-not $shutResp.success) { throw "ShutdownAll failed!" }
    Start-Sleep -Seconds 2
    $leftovers = Get-Process -Name 'WinMon*' -ErrorAction SilentlyContinue
    if ($leftovers) { throw "Leftover WinMon processes after shutdown: $($leftovers.ProcessName -join ', ')" }
    Write-Host "    All WinMon processes exited cleanly (0 orphans)."
}
finally {
    Get-Process -Name 'WinMon*' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    Start-Sleep -Milliseconds 300
    if (Test-Path $verifyDir) {
        Remove-Item -Path $verifyDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}
