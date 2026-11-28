<#
.SYNOPSIS
    Teaches the NovaDM native messaging host to accept an extension id from a store.

.DESCRIPTION
    A store package cannot carry the manifest "key" (Edge rejects the field), so the store assigns its
    own extension id. The host can only be reached by ids it allows, and those are read from
    %LOCALAPPDATA%\NovaDM\extension-origins.json at --register time.

    This script adds one id there and re-registers the host, so no rebuild is needed. The file survives
    reinstalls because it lives in the per-user data folder, not next to the application.

.PARAMETER ExtensionId
    The 32-character extension id, either bare (abcdefgh...) or as a full origin
    (chrome-extension://abcdefgh.../).

.PARAMETER HostExe
    The native host executable. Defaults to the installed copy.

.PARAMETER List
    Only print what is currently trusted.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File build\Add-StoreOrigin.ps1 -ExtensionId abcdefghijklmnopqrstuvwxyzabcdef
#>
[CmdletBinding()]
param(
    [string] $ExtensionId,
    [string] $HostExe,
    [switch] $List
)

$ErrorActionPreference = 'Stop'

$dataDirectory = Join-Path $env:LOCALAPPDATA 'NovaDM'
$originsFile = Join-Path $dataDirectory 'extension-origins.json'

function Read-Origins {
    if (-not (Test-Path $originsFile)) { return @() }
    try {
        $existing = Get-Content $originsFile -Raw | ConvertFrom-Json
        return @($existing | Where-Object { $_ })
    }
    catch {
        Write-Warning "Could not parse $originsFile; it will be rewritten."
        return @()
    }
}

if ([string]::IsNullOrWhiteSpace($HostExe)) {
    $installed = Join-Path $env:LOCALAPPDATA 'Programs\NovaDM\NativeHost\NovaDM.NativeHost.exe'
    if (Test-Path $installed) { $HostExe = $installed }
}

if ($List -or [string]::IsNullOrWhiteSpace($ExtensionId)) {
    $current = Read-Origins
    Write-Host ("Origins file: {0}" -f $originsFile)
    if ($current.Count -eq 0) { Write-Host '  (empty - only the built-in side-load id is accepted)' }
    else { $current | ForEach-Object { Write-Host ("  {0}" -f $_) } }

    if ($HostExe -and (Test-Path $HostExe)) {
        Write-Host ''
        Write-Host 'What the host currently accepts:'
        & $HostExe --status --json
    }
    return
}

# Accept either a bare id or a full origin, and store the normalised origin.
$trimmed = $ExtensionId.Trim()
if ($trimmed -match '^chrome-extension://([0-9a-z]{32})/?$') { $id = $Matches[1] }
elseif ($trimmed -match '^[0-9a-z]{32}$') { $id = $trimmed }
else { throw "That does not look like an extension id: '$ExtensionId'. Expected 32 characters a-z and 0-9." }

$origin = "chrome-extension://$id/"
$current = @(Read-Origins)
if ($current -contains $origin) {
    Write-Host ("Already trusted: {0}" -f $origin)
}
else {
    $current += $origin
    if (-not (Test-Path $dataDirectory)) { New-Item -ItemType Directory -Path $dataDirectory -Force | Out-Null }
    $json = ConvertTo-Json -InputObject @($current) -Depth 3
    [System.IO.File]::WriteAllText($originsFile, $json, (New-Object System.Text.UTF8Encoding($false)))
    Write-Host ("Added {0}" -f $origin)
}

if (-not (Test-Path $HostExe)) {
    Write-Warning "Host executable not found at '$HostExe'. Run --register once NovaDM is installed."
    return
}

Write-Host ''
Write-Host 'Re-registering the host...'
& $HostExe --register
Write-Host ''
Write-Host 'Verifying...'
& $HostExe --verify
Write-Host ''
Write-Host 'Accepted ids now:'
& $HostExe --status --json | Select-String -Pattern 'chrome-extension://'
