<#
.SYNOPSIS
    Builds store-ready zip packages of the browser extension.

.DESCRIPTION
    Chrome Web Store, Microsoft Edge Add-ons and Firefox AMO all take a plain zip with manifest.json
    at its root. Three details decide whether a package is accepted:

      * Entry names must use forward slashes. ZipFile.CreateFromDirectory on .NET Framework writes
        "content\overlay.js", which Firefox then cannot resolve - it cost a whole debugging session.
        The entries are written explicitly here for that reason.

      * Microsoft Edge Add-ons REJECTS the manifest "key" field outright:
            "The manifest shouldn't contain the key field."
        Chrome tolerates it (it pins the extension id). So the store package is produced without
        "key", and a separate -sideload package keeps it for local testing where the pinned id
        aabmcjpnkjpibbpdfkagnojbjjhiklcc is what the installed native host allows.

        A consequence worth knowing: without "key", the store assigns its own extension id. That id
        must be added to the native host's allowed origins (BrowserIntegrationDefaults) and shipped in
        an app update, or the store build cannot reach NovaDM.

      * The Firefox package keeps its explicit gecko id, which IS how Firefox identifies the add-on,
        so the native host allow-list stays valid.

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

<#
    Removes the "key" property from manifest text without rewriting the rest of the JSON.
    A parse-and-reserialize round trip is not safe here: PowerShell 5.1's ConvertTo-Json collapses a
    single-element array (content_scripts has exactly one entry) into an object, which would produce a
    manifest that no browser accepts.
#>
function Remove-ManifestKey {
    param([string] $ManifestText)

    $withoutKey = [regex]::Replace($ManifestText, '\s*"key"\s*:\s*"[^"]*"\s*,', '')
    if ($withoutKey -eq $ManifestText) {
        # "key" was the last property: drop the now-trailing comma on the previous line instead.
        $withoutKey = [regex]::Replace($ManifestText, ',\s*"key"\s*:\s*"[^"]*"', '')
    }

    $parsed = $withoutKey | ConvertFrom-Json
    if ($parsed.PSObject.Properties.Name -contains 'key') { throw 'Failed to remove the "key" field from the manifest.' }
    if (-not $parsed.content_scripts) { throw 'The manifest lost content_scripts while removing "key".' }

    return $withoutKey
}

<#
    Opera has no description field in its developer panel. Its store text comes from the manifest
    "description", split on a blank line: the first part is the summary, the rest the detailed
    description. A single-line description therefore fails moderation with
    "Detailed description missing for English".
#>
function Set-OperaDescription {
    param([string] $ManifestText)

    # Opera's uploader validates the manifest with the same 132-character limit Chrome uses, so the long
    # description CANNOT live here: an over-long value fails with "manifest.json is invalid ... is too long".
    # The panel's Translations tab is where the per-language detailed description goes.
    $summary = 'Adds a Download button over videos and sends downloads to the NovaDM app on your PC.'
    $details = @(
        'NovaDM Browser Integration connects your browser to the NovaDM download manager for Windows, so downloads happen in NovaDM instead of the browser.',
        '',
        'WHAT IT DOES',
        '- Adds a "Download with NovaDM" button over the video you are watching. Click it and NovaDM shows the title and quality options, then downloads it.',
        '- Detects media the page loads in the background (.m3u8, .mpd, .mp4), so player pages with no visible video element still work.',
        '- Takes over downloads you start in the browser: the browser copy is cancelled and the file continues in NovaDM''s queue with resume, multiple connections and a speed limit.',
        '- Right-click any link or video to send it to NovaDM.',
        '',
        'WHAT YOU NEED',
        'The NovaDM desktop application must be installed on the same PC. Install it free from https://github.com/Busagwa/SmartDownloadManager/releases/latest - this extension is only the bridge.',
        '',
        'PRIVACY',
        'Nothing is uploaded. The page address and the media addresses it detects are sent only to the NovaDM application on your own computer, over a local connection.'
    ) -join '\n'

    # Summary only, 84 characters: well inside the limit.
    $escaped = $summary.Replace('"', '\"')

    $pattern = '"description"\s*:\s*"[^"]*"'
    if (-not [regex]::IsMatch($ManifestText, $pattern)) { throw 'The manifest has no description field to replace.' }
    $updated = [regex]::Replace($ManifestText, $pattern, ('"description": "' + $escaped + '"'))

    $parsed = $updated | ConvertFrom-Json
    if ($parsed.description.Length -gt 132) {
        throw ("The Opera manifest description is {0} characters; the limit is 132." -f $parsed.description.Length)
    }

    return $updated
}

function New-ExtensionPackage {
    param(
        [string] $Source,
        [string] $Target,
        [string] $Browser,
        [switch] $StripKey,
        [switch] $Opera,
        [string] $VersionOverride
    )

    $manifestPath = Join-Path $Source 'manifest.json'
    if (-not (Test-Path $manifestPath)) { throw "manifest.json not found in $Source" }

    $manifestText = Get-Content $manifestPath -Raw
    $manifest = $manifestText | ConvertFrom-Json
    $version = $manifest.version

    if (-not $StripKey -and -not $manifest.key -and $Browser -eq 'Chromium') {
        throw 'The side-load Chromium manifest lost its "key": the extension id would change and the native host would reject it.'
    }

    $temporaryManifest = $null
    $rewritten = if ($StripKey -and $manifest.key) { Remove-ManifestKey -ManifestText $manifestText } else { $manifestText }
    if ($Opera) { $rewritten = Set-OperaDescription -ManifestText $rewritten }
    if (-not [string]::IsNullOrWhiteSpace($VersionOverride)) {
        $rewritten = [regex]::Replace($rewritten, '"version"\s*:\s*"[^"]*"', ('"version": "' + $VersionOverride + '"'))
        $version = $VersionOverride
    }

    if ($rewritten -ne $manifestText) {
        $temporaryManifest = Join-Path ([System.IO.Path]::GetTempPath()) ("novadm-manifest-{0}.json" -f [guid]::NewGuid().ToString('N'))
        [System.IO.File]::WriteAllText($temporaryManifest, $rewritten, (New-Object System.Text.UTF8Encoding($false)))
    }

    Remove-Item $Target -Force -ErrorAction SilentlyContinue
    $archive = [System.IO.Compression.ZipFile]::Open($Target, [System.IO.Compression.ZipArchiveMode]::Create)
    try {
        $prefix = $Source.Length + 1
        foreach ($file in (Get-ChildItem $Source -Recurse -File)) {
            $relative = $file.FullName.Substring($prefix) -replace '\\', '/'

            if ($temporaryManifest -and $relative -eq 'manifest.json') {
                $null = [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $temporaryManifest, 'manifest.json')
                continue
            }

            $null = [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $file.FullName, $relative)
        }
    }
    finally {
        $archive.Dispose()
        if ($temporaryManifest -and (Test-Path $temporaryManifest)) { Remove-Item $temporaryManifest -Force -ErrorAction SilentlyContinue }
    }

    $size = [math]::Round((Get-Item $Target).Length / 1KB, 1)
    $hash = (Get-FileHash $Target -Algorithm SHA256).Hash
    $keyState = if ($StripKey -and $manifest.key) { 'no key (store)' } else { 'key kept (sideload)' }
    Write-Host ("  {0,-38} v{1}  MV{2}  {3,8} KB  {4}" -f (Split-Path $Target -Leaf), $version, $manifest.manifest_version, $size, $keyState)
    Write-Host ("    sha256 {0}" -f $hash)

    return [pscustomobject]@{
        Browser         = $Browser
        Path            = $Target
        Version         = $version
        ManifestVersion = $manifest.manifest_version
        SizeKb          = $size
        Sha256          = $hash
    }
}

if (-not (Test-Path $OutputDirectory)) { New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null }

$chromiumManifest = Get-Content (Join-Path $RepositoryRoot 'BrowserExtension\Chromium\manifest.json') -Raw | ConvertFrom-Json
$firefoxManifest = Get-Content (Join-Path $RepositoryRoot 'BrowserExtension\Firefox\manifest.json') -Raw | ConvertFrom-Json
# Each package is named after its OWN manifest version: the Firefox id change bumped only Firefox.
$version = $chromiumManifest.version
# Opera will not accept a replacement package at a version it already has, so its package carries its own
# number. The add-on identity is unaffected.
$operaVersion = '0.4.3'
$firefoxVersion = $firefoxManifest.version

Write-Host 'Packaging the browser extension'
$packages = @(
    (New-ExtensionPackage -Source (Join-Path $RepositoryRoot 'BrowserExtension\Chromium') `
        -Target (Join-Path $OutputDirectory "NovaDM-Chromium-$version.zip") -Browser 'Chromium' -StripKey),
    (New-ExtensionPackage -Source (Join-Path $RepositoryRoot 'BrowserExtension\Chromium') `
        -Target (Join-Path $OutputDirectory "NovaDM-Chromium-$version-sideload.zip") -Browser 'Chromium'),
    (New-ExtensionPackage -Source (Join-Path $RepositoryRoot 'BrowserExtension\Chromium') `
        -Target (Join-Path $OutputDirectory "NovaDM-Chromium-$operaVersion-opera.zip") -Browser 'Opera' -StripKey -Opera -VersionOverride $operaVersion),
    (New-ExtensionPackage -Source (Join-Path $RepositoryRoot 'BrowserExtension\Firefox') `
        -Target (Join-Path $OutputDirectory "NovaDM-Firefox-$firefoxVersion.zip") -Browser 'Firefox')
)

Write-Host ''
Write-Host 'Upload targets'
Write-Host '  NovaDM-Chromium-<v>.zip           -> Microsoft Edge Add-ons AND Chrome Web Store (no "key"; Edge rejects it)'
Write-Host '  NovaDM-Chromium-<v>-sideload.zip  -> local install only ("Load unpacked"); keeps the pinned id'
Write-Host '  NovaDM-Chromium-<v>-opera.zip     -> Opera add-ons (same zip, description split into summary + details)'
Write-Host '  NovaDM-Firefox-<v>.zip            -> addons.mozilla.org (AMO signs it)'
Write-Host ''
Write-Host 'Remember: a store build gets its own extension id. Add it to BrowserIntegrationDefaults and'
Write-Host 'ship an app update, or the store build cannot reach the native host.'
Write-Host ''
Write-Host ("Output: {0}" -f $OutputDirectory)

$packages
