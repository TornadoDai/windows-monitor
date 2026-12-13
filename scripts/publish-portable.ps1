$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

$global:LASTEXITCODE = 0
& (Join-Path $PSScriptRoot 'build.ps1') -Configuration Release
if (-not $? -or $LASTEXITCODE -ne 0) {
    $buildExitCode = [int]$LASTEXITCODE
    if ($buildExitCode -eq 0) {
        $buildExitCode = 1
    }
    exit $buildExitCode
}

$outRelease = Join-Path $root 'out\Release'
$publishDir = Join-Path $root 'publish\WindowsMonitor'
$driverService = 'R0WinMon_Workers_Hardware'
$driverSysFile = Join-Path $publishDir 'WinMon.Workers.Hardware.sys'

# Gracefully stop any lingering WinMon* processes before cleaning publish\WindowsMonitor
$lingeringProcesses = @(Get-Process -Name 'WinMon*' -ErrorAction SilentlyContinue)
if ($lingeringProcesses.Count -gt 0) {
    Write-Host "==> Stopping $($lingeringProcesses.Count) lingering WinMon process(es)..."
    Get-Process -Name 'WinMon*' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    try {
        $lingeringProcesses | Wait-Process -Timeout 2 -ErrorAction SilentlyContinue
    }
    catch {
        # Best-effort wait; bounded retry loop below handles residual file handle delays.
    }
}

# Check kernel driver service and stop cleanly if present/running (never fail if non-elevated or already stopped)
$prevErrorAction = $ErrorActionPreference
try {
    $ErrorActionPreference = 'Continue'
    $global:LASTEXITCODE = 0
    $queryOutput = (& sc.exe query $driverService 2>&1 | Out-String)
    $queryExitCode = $LASTEXITCODE

    if ($queryExitCode -eq 0) {
        $isAlreadyStopped = ($queryOutput -match '\bSTOPPED\b')
        if (-not $isAlreadyStopped) {
            Write-Host "==> Stopping kernel driver service '$driverService'..."
            $global:LASTEXITCODE = 0
            $null = (& sc.exe stop $driverService 2>&1 | Out-String)
            $stopExitCode = $LASTEXITCODE
            if ($stopExitCode -ne 0 -and $stopExitCode -ne 1062) {
                Write-Warning "Could not stop kernel driver service '$driverService' (sc.exe exit $stopExitCode; elevation may be required). Continuing..."
            }
        }

        # Wait up to 1.5s for service stop and file handles on WinMon.Workers.Hardware.sys to release
        $waitDeadline = [DateTime]::UtcNow.AddMilliseconds(1500)
        while ([DateTime]::UtcNow -lt $waitDeadline) {
            $global:LASTEXITCODE = 0
            $stateOutput = (& sc.exe query $driverService 2>&1 | Out-String)
            $stateExitCode = $LASTEXITCODE
            $serviceStopped = ($stateExitCode -ne 0) -or ($stateOutput -match '\bSTOPPED\b')

            $driverFileUnlocked = $true
            if (Test-Path $driverSysFile) {
                $stream = $null
                try {
                    $stream = [System.IO.File]::Open(
                        $driverSysFile,
                        [System.IO.FileMode]::Open,
                        [System.IO.FileAccess]::Read,
                        [System.IO.FileShare]::None
                    )
                }
                catch {
                    $driverFileUnlocked = $false
                }
                finally {
                    if ($null -ne $stream) {
                        $stream.Dispose()
                    }
                }
            }

            if ($serviceStopped -and $driverFileUnlocked) {
                break
            }

            Start-Sleep -Milliseconds 150
        }
    }
}
catch {
    Write-Warning "Kernel driver cleanup check encountered a non-fatal error: $($_.Exception.Message)"
}
finally {
    $ErrorActionPreference = $prevErrorAction
    $global:LASTEXITCODE = 0
}

if (Test-Path $publishDir) {
    $maxAttempts = 5
    $retryDelayMs = 400
    $removed = $false
    $lastRemoveError = $null

    for ($attempt = 1; $attempt -le $maxAttempts; $attempt++) {
        try {
            Remove-Item -Path $publishDir -Recurse -Force -ErrorAction Stop
            if (-not (Test-Path $publishDir)) {
                $removed = $true
                break
            }
        }
        catch {
            $lastRemoveError = $_
        }

        if ($attempt -lt $maxAttempts) {
            Write-Warning "Failed to remove '$publishDir' (attempt $attempt/$maxAttempts). Retrying in ${retryDelayMs}ms..."
            Start-Sleep -Milliseconds $retryDelayMs
        }
    }

    if (-not $removed -and (Test-Path $publishDir)) {
        $errorDetail = ''
        if ($null -ne $lastRemoveError) {
            $errorDetail = " Last error: $($lastRemoveError.Exception.Message)"
        }
        throw "Failed to delete '$publishDir' after $maxAttempts attempts because one or more files remain locked.$errorDetail Close any running WinMon* processes or Explorer/terminal windows using '$publishDir'. If '$driverSysFile' is locked by kernel driver '$driverService', re-run this script from an elevated PowerShell prompt or stop the driver via 'sc.exe stop $driverService'."
    }
}
New-Item -ItemType Directory -Path $publishDir -Force | Out-Null

Copy-Item -Path (Join-Path $outRelease '*') -Destination $publishDir -Recurse -Force
Set-Content -Path (Join-Path $publishDir 'portable.flag') -Value 'portable' -Encoding ASCII

$expectedExes = @(
    'WinMon.Supervisor.exe',
    'WinMon.FanReset.exe',
    'WinMon.Workers.CorePerf.exe',
    'WinMon.Workers.Hardware.exe',
    'WinMon.Workers.ProcessNet.exe',
    'WinMon.Workers.Activity.exe',
    'WinMon.Workers.System.exe',
    'WinMon.Workers.NetProbe.exe',
    'WinMon.Workers.Telemetry.exe',
    'WinMon.Workers.Automation.exe',
    'WinMon.Workers.WebMirror.exe',
    'WinMon.UI.exe'
)

foreach ($exe in $expectedExes) {
    if (-not (Test-Path (Join-Path $publishDir $exe))) {
        throw "Missing expected executable in portable package: $exe"
    }
}

Write-Host "==> Portable single-directory package ready at: $publishDir"
