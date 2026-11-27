<#
.SYNOPSIS
    Builds the browser test extensions used by the verification scripts in this folder.

.DESCRIPTION
    The product manifests only match https:// for the real sites. The end-to-end tests serve a fixture on
    http://localhost, which no product match pattern covers, so each test needs a copy of the extension
    whose manifest adds that one match.

    The copy keeps the manifest "key", so the extension id stays
    aabmcjpnkjpibbpdfkagnojbjjhiklcc and the already-registered native host still accepts it. That is what
    makes these copies usable against a real install without re-registering anything.

    Produces:
      %TEMP%\ext-http-test          Chromium copy (+ http://localhost/* match)
      %TEMP%\fx-ext-test            Firefox copy (+ http://localhost/* match)
      %TEMP%\novadm-firefox-test.xpi  the Firefox copy zipped for Marionette's temporary install

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File build\verify\prepare-test-extension.ps1
#>
[CmdletBinding()]
param(
    [string] $RepositoryRoot = (Split-Path -Parent (Split-Path -Parent $PSScriptRoot))
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem

$chromiumSource = Join-Path $RepositoryRoot 'BrowserExtension\Chromium'
$firefoxSource  = Join-Path $RepositoryRoot 'BrowserExtension\Firefox'
if (-not (Test-Path $chromiumSource)) { throw "Chromium extension not found: $chromiumSource" }
if (-not (Test-Path $firefoxSource))  { throw "Firefox extension not found: $firefoxSource" }

function New-TestCopy {
    param([string] $Source, [string] $Destination, [string] $HostPattern)

    Remove-Item $Destination -Recurse -Force -ErrorAction SilentlyContinue
    Copy-Item $Source $Destination -Recurse -Force

    $manifestPath = Join-Path $Destination 'manifest.json'
    $manifest = Get-Content $manifestPath -Raw | ConvertFrom-Json

    if ($manifest.manifest_version -eq 3) {
        $manifest.host_permissions = @($manifest.host_permissions) + $HostPattern
    } else {
        $manifest.permissions = @($manifest.permissions) + $HostPattern
    }
    $manifest.content_scripts[0].matches = @($manifest.content_scripts[0].matches) + $HostPattern

    [System.IO.File]::WriteAllText($manifestPath, ($manifest | ConvertTo-Json -Depth 12),
        (New-Object System.Text.UTF8Encoding($false)))

    Write-Host ("  {0}  (matches: {1})" -f $Destination, $manifest.content_scripts[0].matches.Count)
    return $manifestPath
}

Write-Host 'Preparing browser test extensions'

$chromiumTest = Join-Path $env:TEMP 'ext-http-test'
$null = New-TestCopy -Source $chromiumSource -Destination $chromiumTest -HostPattern 'http://localhost/*'

$firefoxTest = Join-Path $env:TEMP 'fx-ext-test'
$null = New-TestCopy -Source $firefoxSource -Destination $firefoxTest -HostPattern 'http://localhost/*'

$xpi = Join-Path $env:TEMP 'novadm-firefox-test.xpi'
Remove-Item $xpi -Force -ErrorAction SilentlyContinue
[System.IO.Compression.ZipFile]::CreateFromDirectory($firefoxTest, $xpi)
Write-Host ("  {0}  ({1:N0} bytes)" -f $xpi, (Get-Item $xpi).Length)

# Prove the pinned id still matches what the installed native host allows.
$manifest = Get-Content (Join-Path $chromiumTest 'manifest.json') -Raw | ConvertFrom-Json
if (-not $manifest.key) { throw 'The test copy lost the manifest key; the extension id would change.' }

Write-Host ''
Write-Host 'Ready. Chromium test copy:' $chromiumTest
Write-Host 'If that id is not registered for the browsers you test, run the installed host with --verify.'
