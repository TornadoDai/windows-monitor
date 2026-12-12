$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

& (Join-Path $PSScriptRoot 'build.ps1') -Configuration Release
if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}

$outRelease = Join-Path $root 'out\Release'
$publishDir = Join-Path $root 'publish\WindowsMonitor'

if (Test-Path $publishDir) {
    Remove-Item -Path $publishDir -Recurse -Force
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
