<#
.SYNOPSIS
    Builds store-ready zip packages of the browser extension.

.DESCRIPTION
    Chrome Web Store, Microsoft Edge Add-ons and Firefox AMO all take a plain zip with manifest.json
    at its root. Two details matter:

      * Entry names must use forward slashes. ZipFile.CreateFromDirectory on .NET Framework writes
        "content\overlay.js", which Firefox then cannot resolve - it cost a whole debugging session.
        The entries are written explicitly here for that reason.
      * The Firefox package stays MV2 because that is what the extension is built for; AMO still
        signs MV2, but warns, so the manifest_version is printed with each package.

    The Chromium package keeps the manifest "key". That pins the extension id to
    aabmcjpnkjpibbpdfkagnojbjjhiklcc, which is the id the installed native host allows, so the same
    build works whether it is side-loaded or installed from a store.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File build\Package-Extensions.ps1
#>
[CmdletBinding()]
param(
    [string] $RepositoryRoot,
    [string] $OutputDirectory
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

if ([string]::IsNullOrWhiteSpace($RepositoryRoot)) {
    $scriptDirectory = $PSScriptRoot
    if ([string]::IsNullOrWhiteSpace($scriptDirectory)) {
        $scriptDirectory = Split-Path -Parent $MyInvocation.MyCommand.Path
    }
    $RepositoryRoot = Split-Path -Parent $scriptDirectory
}

if ([string]::IsNullOrWhiteSpace($OutputDirectory)) {
    $OutputDirectory = Join-Path (Join-Path $RepositoryRoot 'build\dist') 'extensions'
}

function New-ExtensionPackage {
    param([string] $Source, [string] $Target, [string] $Browser)

    $manifestPath = Join-Path $Source 'manifest.json'
    if (-not (Test-Path $manifestPath)) { throw "manifest.json not found in $Source" }

    $manifest = Get-Content $manifestPath -Raw | ConvertFrom-Json
    $version = $manifest.version
    if (-not $manifest.key -and $Browser -eq 'Chromium') {
        throw 'The Chromium manifest lost its "key": the extension id would change and the native host would reject it.'
    }

    Remove-Item $Target -Force -ErrorAction SilentlyContinue
    $archive = [System.IO.Compression.ZipFile]::Open($Target, [System.IO.Compression.ZipArchiveMode]::Create)
    try {
        $prefix = $Source.Length + 1
        foreach ($file in (Get-ChildItem $Source -Recurse -File)) {
            $relative = $file.FullName.Substring($prefix) -replace '\\', '/'
            $null = [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $file.FullName, $relative)
        }
    }
    finally {
        $archive.Dispose()
    }

    $size = [math]::Round((Get-Item $Target).Length / 1KB, 1)
    $hash = (Get-FileHash $Target -Algorithm SHA256).Hash
    Write-Host ("  {0,-34} v{1}  MV{2}  {3,8} KB" -f (Split-Path $Target -Leaf), $version, $manifest.manifest_version, $size)
    Write-Host ("    sha256 {0}" -f $hash)

    return [pscustomobject]@{
        Browser       = $Browser
        Path          = $Target
        Version       = $version
        ManifestVersion = $manifest.manifest_version
        SizeKb        = $size
        Sha256        = $hash
    }
}

if (-not (Test-Path $OutputDirectory)) { New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null }

$chromiumManifest = Get-Content (Join-Path $RepositoryRoot 'BrowserExtension\Chromium\manifest.json') -Raw | ConvertFrom-Json
$firefoxManifest = Get-Content (Join-Path $RepositoryRoot 'BrowserExtension\Firefox\manifest.json') -Raw | ConvertFrom-Json
$version = $chromiumManifest.version

Write-Host 'Packaging the browser extension for the stores'
$packages = @(
    (New-ExtensionPackage -Source (Join-Path $RepositoryRoot 'BrowserExtension\Chromium') `
        -Target (Join-Path $OutputDirectory "NovaDM-Chromium-$version.zip") -Browser 'Chromium'),
    (New-ExtensionPackage -Source (Join-Path $RepositoryRoot 'BrowserExtension\Firefox') `
        -Target (Join-Path $OutputDirectory "NovaDM-Firefox-$version.zip") -Browser 'Firefox')
)

Write-Host ''
Write-Host 'Upload targets'
Write-Host '  Chromium zip -> Chrome Web Store (developer.chrome.com) and Microsoft Edge Add-ons (partner.microsoft.com)'
Write-Host '  Firefox zip  -> addons.mozilla.org (AMO signs it, so no self-signing is needed)'
Write-Host ''
Write-Host ("Output: {0}" -f $OutputDirectory)

$packages
