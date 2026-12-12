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

Write-Host "==> Running static UI rule verification..."
& (Join-Path $PSScriptRoot 'verify-ui-rules.ps1')
if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}

Write-Host "==> Running unit and integration tests ($Configuration)..."
& $dotnet test (Join-Path $root 'WindowsMonitor.sln') -c $Configuration --nologo --verbosity normal
if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}

Write-Host "==> All tests passed."
