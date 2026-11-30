<#
.SYNOPSIS
    Verifies a Microsoft Store (MSIX) install of NovaDM end to end.

.DESCRIPTION
    The Store build differs from the Inno Setup build in ways that are easy to get wrong and hard to see:
    it runs from C:\Program Files\WindowsApps, it copies its own host/tools/extension to
    %LOCALAPPDATA%\NovaDM on first run, and it must register the native messaging host with paths that
    survive the next Store update.

    Run this after installing from the Store. It reports PASS/FAIL per check and exits non-zero if any
    check fails.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File build\verify\novadm-store-verify.ps1
#>
[CmdletBinding()]
param(
    [string] $PackageName = 'Busagwa.NovaDM'
)

$ErrorActionPreference = 'Continue'

$results = New-Object System.Collections.Generic.List[object]

function Test-Check {
    param([string] $Name, [scriptblock] $Condition, [string] $Detail)

    $passed = $false
    $observed = ''
    try {
        $observed = & $Condition
        $passed = [bool]$observed
    }
    catch {
        $observed = $_.Exception.Message
        $passed = $false
    }

    $text = if ($Detail) { $Detail } else { [string]$observed }
    $results.Add([pscustomobject]@{ Check = $Name; Passed = $passed; Observed = $text })
    $colour = if ($passed) { 'Green' } else { 'Red' }
    Write-Host ("  [{0}] {1,-46} {2}" -f $(if ($passed) { 'PASS' } else { 'FAIL' }), $Name, $text) -ForegroundColor $colour
}

$dataDirectory = Join-Path $env:LOCALAPPDATA 'NovaDM'
$stableHost = Join-Path $dataDirectory 'NativeHost\NovaDM.NativeHost.exe'
$stableTools = Join-Path $dataDirectory 'Tools\yt-dlp.exe'
$stableExtension = Join-Path $dataDirectory 'BrowserExtension\Chromium\manifest.json'
$marker = Join-Path $dataDirectory 'provisioned.txt'

Write-Host ''
Write-Host 'NovaDM Store install verification' -ForegroundColor Cyan
Write-Host ''

Write-Host 'Package' -ForegroundColor Yellow
$package = Get-AppxPackage -Name $PackageName -ErrorAction SilentlyContinue
Test-Check 'Package is registered' { -not [string]::IsNullOrWhiteSpace($package) } $(if ($package) { $package.Version.ToString() } else { 'not installed' })
Test-Check 'Installed from WindowsApps' { $package.InstallLocation -like '*WindowsApps*' } $(if ($package) { $package.InstallLocation } else { '' })
Test-Check 'Package status is Ok' { $package.Status -eq 'Ok' } $(if ($package) { $package.Status.ToString() } else { '' })

Write-Host ''
Write-Host 'First-run provisioning' -ForegroundColor Yellow
Test-Check 'provisioned.txt exists' { Test-Path $marker } $(if (Test-Path $marker) { (Get-Content $marker -Raw).Trim() } else { 'launch the app once' })
Test-Check 'Native host copied to LOCALAPPDATA' { Test-Path $stableHost } $stableHost
Test-Check 'Tools copied to LOCALAPPDATA' { Test-Path $stableTools } $stableTools
Test-Check 'Extension copied to LOCALAPPDATA' { Test-Path $stableExtension } $stableExtension

Write-Host ''
Write-Host 'Native messaging registration' -ForegroundColor Yellow
$browsers = @(
    @{ Name = 'Chrome'; Key = 'HKCU:\Software\Google\Chrome\NativeMessagingHosts\com.novadm.nativehost' },
    @{ Name = 'Edge'; Key = 'HKCU:\Software\Microsoft\Edge\NativeMessagingHosts\com.novadm.nativehost' },
    @{ Name = 'Firefox'; Key = 'HKCU:\Software\Mozilla\NativeMessagingHosts\com.novadm.nativehost' }
)

foreach ($browser in $browsers) {
    $value = (Get-ItemProperty $browser.Key -ErrorAction SilentlyContinue).'(default)'
    Test-Check ("{0} manifest registered" -f $browser.Name) { -not [string]::IsNullOrWhiteSpace($value) } $(if ($value) { $value } else { 'missing' })

    if ($value -and (Test-Path $value)) {
        $manifest = Get-Content $value -Raw | ConvertFrom-Json
        $pointsAtStable = $manifest.path -eq $stableHost
        Test-Check ("{0} points at the stable host" -f $browser.Name) { $pointsAtStable } $manifest.path
    }
}

Write-Host ''
Write-Host 'Host self-check' -ForegroundColor Yellow
if (Test-Path $stableHost) {
    & $stableHost --verify --quiet | Out-Null
    $verifyExit = $LASTEXITCODE
    Test-Check 'host --verify passes' { $verifyExit -eq 0 } ("exit {0}" -f $verifyExit)
}
else {
    Test-Check 'host --verify passes' { $false } 'host missing'
}

Write-Host ''
$failed = @($results | Where-Object { -not $_.Passed })
if ($failed.Count -eq 0) {
    Write-Host ("All {0} checks passed. Browser integration is wired to stable paths." -f $results.Count) -ForegroundColor Green
    exit 0
}

Write-Host ("{0} of {1} checks failed:" -f $failed.Count, $results.Count) -ForegroundColor Red
$failed | ForEach-Object { Write-Host ("  - " + $_.Check + " : " + $_.Observed) -ForegroundColor Red }
Write-Host ''
Write-Host 'If provisioning checks failed, launch the Store app once and re-run: the copy happens on first start.'
exit 1
