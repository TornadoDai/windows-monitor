$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$uiRoot = Join-Path $root 'src\WinMon.UI'

if (-not (Test-Path $uiRoot)) {
    Write-Host "WinMon.UI not yet created; skipping."
    exit 0
}

$errors = New-Object System.Collections.Generic.List[string]

# UI-01: Zero middle dot '·' in all UI XAML and CS files
$uiFiles = Get-ChildItem -Path $uiRoot -Recurse -Include *.xaml, *.cs
foreach ($file in $uiFiles) {
    $lines = Get-Content -Path $file.FullName -Encoding UTF8
    for ($i = 0; $i -lt $lines.Count; $i++) {
        if ($lines[$i].Contains([char]0x00B7)) {
            $errors.Add("UI-01 middle dot found in $($file.FullName):$($i + 1)")
        }
    }
}

# UI-08, UI-04, UI-10 checks on XAML
$xamlFiles = Get-ChildItem -Path $uiRoot -Recurse -Include *.xaml
$allowedFontSizes = @('12', '14', '18', '28')
foreach ($file in $xamlFiles) {
    $content = Get-Content -Path $file.FullName -Raw -Encoding UTF8
    $isThemeFile = $file.FullName -like '*\Themes\*'

    # UI-08: FontSize must be StaticResource or in {12, 14, 18, 28}
    $fontMatches = [regex]::Matches($content, 'FontSize="([^"]+)"')
    foreach ($m in $fontMatches) {
        $val = $m.Groups[1].Value.Trim()
        if ($val -like '{StaticResource *' -or $val -like '{DynamicResource *') {
            continue
        }
        if ($allowedFontSizes -notcontains $val) {
            $errors.Add("UI-08 disallowed FontSize='$val' in $($file.FullName)")
        }
    }

    # UI-04: No literal hex colors outside Themes/
    if (-not $isThemeFile) {
        $hexMatches = [regex]::Matches($content, '#[0-9A-Fa-f]{6,8}')
        foreach ($m in $hexMatches) {
            $errors.Add("UI-04 literal color '$($m.Value)' outside Themes in $($file.FullName)")
        }
    }

    # UI-10: No left-edge colored stripe borders
    if ($content -match 'BorderThickness="(2|3|4),0,0,0"') {
        $errors.Add("UI-10 left-edge stripe border found in $($file.FullName)")
    }
}

if ($errors.Count -gt 0) {
    foreach ($err in $errors) {
        Write-Error $err
    }
    exit 1
}

Write-Host "==> UI rules verification passed (UI-01, UI-04, UI-08, UI-10)."
