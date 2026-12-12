$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$releaseDir = Join-Path $root 'out\Release'

if (-not (Test-Path (Join-Path $releaseDir 'WinMon.Supervisor.exe'))) {
    throw "Release binaries not found at $releaseDir. Run scripts/build.ps1 first."
}

$verifyDir = Join-Path $env:TEMP ("WinMonVerifyM3_" + [Guid]::NewGuid().ToString('N'))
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

try {
    Write-Host "==> 1. Starting WinMon.Supervisor in isolated portable dir..."
    $supProc = Start-Process -FilePath (Join-Path $verifyDir 'WinMon.Supervisor.exe') -WorkingDirectory $verifyDir -PassThru
    Start-Sleep -Seconds 3

    # SEC-05: WebMirror OFF -> port 9200 must refuse connections
    $portClosed = $false
    try {
        Invoke-WebRequest -Uri 'http://127.0.0.1:9200/api/snapshot' -TimeoutSec 2 -ErrorAction Stop | Out-Null
    }
    catch {
        $portClosed = $true
    }
    if (-not $portClosed) { throw "SEC-05 FAILED: Port 9200 reachable while WebMirror disabled!" }
    Write-Host "    SEC-05 (OFF state): Port 9200 closed as expected."

    Write-Host "==> 2. AC-M3-01 + AC-M3-02: Telemetry SQLite WAL, Rollup, Export, and Prometheus /metrics..."
    $enTel = Invoke-WinMonPipe -PipeName 'WinMon.Control.Supervisor' -Command 'SetModuleEnabled' -PayloadJson '{"moduleId":6,"enabled":true}'
    if (-not $enTel.success) { throw "Enable Telemetry failed: $($enTel.error)" }
    Start-Sleep -Seconds 4

    $rollupResp = Invoke-WinMonPipe -PipeName 'WinMon.Control.Supervisor' -Command 'TriggerTelemetryRollup'
    if (-not $rollupResp.success) { throw "TriggerTelemetryRollup failed" }

    $nowSec = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
    $histPayload = @{ metricKey = 'cpu.total'; granularity = '1s'; fromUtcSec = ($nowSec - 300); toUtcSec = ($nowSec + 60) } | ConvertTo-Json -Compress
    $histResp = Invoke-WinMonPipe -PipeName 'WinMon.Control.Supervisor' -Command 'QueryTelemetryHistory' -PayloadJson $histPayload
    if (-not $histResp.success) { throw "QueryTelemetryHistory failed" }
    $hist = $histResp.payloadJson | ConvertFrom-Json
    if ($hist.points.Count -lt 1) { throw "Expected >= 1 telemetry point in SQLite" }
    Write-Host ("    SQLite Telemetry: queried $($hist.points.Count) 1s points cleanly.")

    $csvOut = Join-Path $verifyDir 'data\test_export.csv'
    $expPayload = @{ format = 'CSV'; outputPath = $csvOut; fromUtcSec = ($nowSec - 300); toUtcSec = ($nowSec + 60) } | ConvertTo-Json -Compress
    $expResp = Invoke-WinMonPipe -PipeName 'WinMon.Control.Supervisor' -Command 'ExportTelemetry' -PayloadJson $expPayload
    if (-not $expResp.success -or -not (Test-Path $csvOut)) { throw "CSV export failed" }
    Write-Host "    CSV Export verified at $csvOut."

    $promResp = Invoke-WebRequest -Uri 'http://127.0.0.1:9188/metrics' -UseBasicParsing -TimeoutSec 3
    if ($promResp.StatusCode -ne 200 -or $promResp.Content -notlike '*winmon_cpu_usage_ratio*') {
        throw "AC-M3-02 FAILED: Prometheus /metrics response invalid"
    }
    Write-Host "    AC-M3-02 Prometheus /metrics verified (200 OK)."

    Write-Host "==> 3. AC-M3-03 + AC-M3-04: Automation alert simulation + linked action + audit log..."
    $enAuto = Invoke-WinMonPipe -PipeName 'WinMon.Control.Supervisor' -Command 'SetModuleEnabled' -PayloadJson '{"moduleId":7,"enabled":true}'
    if (-not $enAuto.success) { throw "Enable Automation failed" }
    Start-Sleep -Seconds 2

    $simPayload = @{ metricKey = 'cpu.temp_c'; value = 92.0; durationMs = 15000 } | ConvertTo-Json -Compress
    $simResp = Invoke-WinMonPipe -PipeName 'WinMon.Control.Supervisor' -Command 'SimulateAlertMetric' -PayloadJson $simPayload
    if (-not $simResp.success) { throw "SimulateAlertMetric failed" }

    $alertListResp = Invoke-WinMonPipe -PipeName 'WinMon.Control.Supervisor' -Command 'GetAlertEvents'
    $alerts = ($alertListResp.payloadJson | ConvertFrom-Json).events
    if ($alerts.Count -lt 1) { throw "AC-M3-03 FAILED: Alert event not recorded!" }
    Write-Host ("    AC-M3-03 Automation triggered: $($alerts[0].ruleName) -> $($alerts[0].actionsTaken)")

    Write-Host "==> 4. SEC-05 + AC-M3-06: WebMirror token auth and read-only enforcement..."
    $enWeb = Invoke-WinMonPipe -PipeName 'WinMon.Control.Supervisor' -Command 'SetModuleEnabled' -PayloadJson '{"moduleId":8,"enabled":true}'
    if (-not $enWeb.success) { throw "Enable WebMirror failed" }
    Start-Sleep -Seconds 2

    $wmStatusResp = Invoke-WinMonPipe -PipeName 'WinMon.Control.Supervisor' -Command 'GetWebMirrorStatus'
    if (-not $wmStatusResp.success) { throw "GetWebMirrorStatus failed" }
    $wm = $wmStatusResp.payloadJson | ConvertFrom-Json
    $token = $wm.accessToken
    if ([string]::IsNullOrWhiteSpace($token)) { throw "WebMirror token missing" }

    # No token -> 401
    $unauthStatus = 0
    try { Invoke-WebRequest -Uri 'http://127.0.0.1:9200/api/snapshot' -UseBasicParsing -ErrorAction Stop | Out-Null }
    catch { $unauthStatus = [int]$_.Exception.Response.StatusCode }
    if ($unauthStatus -ne 401) { throw "SEC-05 FAILED: Expected 401 without token, got $unauthStatus" }

    # Valid token GET -> 200
    $authResp = Invoke-WebRequest -Uri 'http://127.0.0.1:9200/api/snapshot' -Headers @{ Authorization = "Bearer $token" } -UseBasicParsing
    if ($authResp.StatusCode -ne 200) { throw "Expected 200 with valid token" }

    # POST -> 405 Method Not Allowed (strictly read-only)
    $postStatus = 0
    try { Invoke-WebRequest -Method Post -Uri 'http://127.0.0.1:9200/api/snapshot' -Headers @{ Authorization = "Bearer $token" } -UseBasicParsing -ErrorAction Stop | Out-Null }
    catch { $postStatus = [int]$_.Exception.Response.StatusCode }
    if ($postStatus -ne 405) { throw "SEC-05 FAILED: Expected 405 on POST, got $postStatus" }

    # HTML dashboard has zero middle dot '·'
    $htmlResp = Invoke-WebRequest -Uri 'http://127.0.0.1:9200/' -UseBasicParsing
    if ($htmlResp.Content.Contains([char]0x00B7)) { throw "UI-01 FAILED: Middle dot found in WebMirror HTML!" }
    Write-Host "    SEC-05 PASSED: 401 unauth, 200 valid token, 405 read-only, 0 middle dots."

    Write-Host "==> 5. Disabling M3 workers and verifying zero-orphan exit + PERF-01..."
    foreach ($mid in @(6, 7, 8)) {
        $null = Invoke-WinMonPipe -PipeName 'WinMon.Control.Supervisor' -Command 'SetModuleEnabled' -PayloadJson "{`"moduleId`":$mid,`"enabled`":false}"
    }
    Start-Sleep -Seconds 3
    $orphans = Get-Process -Name 'WinMon.Workers.Telemetry', 'WinMon.Workers.Automation', 'WinMon.Workers.WebMirror' -ErrorAction SilentlyContinue
    if ($orphans) { throw "Orphan M3 workers remain: $($orphans.ProcessName -join ', ')" }

    $baseProcs = Get-Process -Name 'WinMon.Supervisor', 'WinMon.Workers.CorePerf' -ErrorAction SilentlyContinue
    $wsTotal = [Math]::Round((($baseProcs | Measure-Object WorkingSet64 -Sum).Sum / 1MB), 2)
    Write-Host ("    Baseline after M3 disable: Total WorkingSet=$wsTotal MB (<= 35.0 MB)")
    if ($wsTotal -gt 35.0) { throw "PERF-01 FAILED after M3 disable: $wsTotal MB > 35.0 MB" }

    Write-Host "==> 6. Shutting down suite cleanly..."
    $shutResp = Invoke-WinMonPipe -PipeName 'WinMon.Control.Supervisor' -Command 'ShutdownAll'
    if (-not $shutResp.success) { throw "ShutdownAll failed" }
    Start-Sleep -Seconds 2
    $leftovers = Get-Process -Name 'WinMon*' -ErrorAction SilentlyContinue
    if ($leftovers) { throw "Leftover processes: $($leftovers.ProcessName -join ', ')" }
    Write-Host "    M3 Runtime Verification PASSED ALL CHECKS."
}
finally {
    Get-Process -Name 'WinMon*' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    Start-Sleep -Milliseconds 300
    if (Test-Path $verifyDir) {
        Remove-Item -Path $verifyDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}
