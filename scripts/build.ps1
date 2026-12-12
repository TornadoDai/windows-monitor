param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$dotnet = 'C:\Program Files\dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) {
    $dotnet = 'dotnet'
}

Write-Host "==> Building WindowsMonitor.sln ($Configuration)..."
& $dotnet build (Join-Path $root 'WindowsMonitor.sln') -c $Configuration --nologo
if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}

$outDir = Join-Path $root "out\$Configuration"
if (Test-Path $outDir) {
    Remove-Item -Path $outDir -Recurse -Force
}
New-Item -ItemType Directory -Path $outDir -Force | Out-Null

$projects = @(
    'WinMon.Supervisor',
    'WinMon.FanReset',
    'WinMon.Workers.CorePerf',
    'WinMon.Workers.Hardware',
    'WinMon.Workers.ProcessNet',
    'WinMon.Workers.Activity',
    'WinMon.Workers.System',
    'WinMon.Workers.NetProbe',
    'WinMon.Workers.Telemetry',
    'WinMon.Workers.Automation',
    'WinMon.Workers.WebMirror',
    'WinMon.UI'
)

foreach ($proj in $projects) {
    $binDir = Join-Path $root "src\$proj\bin\$Configuration\net8.0-windows"
    if (Test-Path $binDir) {
        Copy-Item -Path (Join-Path $binDir '*') -Destination $outDir -Recurse -Force
    }
    else {
        Write-Warning "Build output not found for $proj at $binDir"
    }
}

Write-Host "==> Unified runnable output ready at: $outDir"
