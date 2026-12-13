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

Write-Host "==> [1/2] UI Rules Verification"
$global:LASTEXITCODE = 0
& "$PSScriptRoot\verify-ui-rules.ps1"
if (-not $? -or $LASTEXITCODE -ne 0) {
    throw "UI rules check failed"
}

Write-Host "==> [2/2] Running Automated Test Suite ($Configuration)"
$global:LASTEXITCODE = 0
& $dotnet test (Join-Path $root 'WindowsMonitor.sln') -c $Configuration --nologo --verbosity normal
$testSucceeded = $?
$testExitCode = [int]$LASTEXITCODE
if (-not $testSucceeded -or $testExitCode -ne 0) {
    if ($testExitCode -eq 0) {
        $testExitCode = 1
    }
    [Console]::Error.WriteLine("Automated test suite failed with exit code $testExitCode.")
    exit $testExitCode
}

Write-Host "==> All tests passed."
