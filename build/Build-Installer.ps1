<#
.SYNOPSIS
    Builds a redistributable NovaDM installer.

.DESCRIPTION
    One command, reproducible. Produces one of two variants:

      (default)  full   - self-contained app + bundled yt-dlp/ffmpeg. Needs nothing installed. ~150 MB.
      -Slim             - framework-dependent app, no bundled tools. ~4 MB, but requires the
                          .NET 10 Desktop Runtime and a user-supplied yt-dlp/ffmpeg in
                          %LOCALAPPDATA%\NovaDM\Tools.

    Both variants share one AppId, so installing either over the other upgrades rather than
    duplicating the product.

    Steps: publish the payload, compile build\NovaDM.iss with Inno Setup 6, then report the artifact
    path, size and SHA-256.

.PARAMETER Slim
    Build the small framework-dependent variant.

.PARAMETER DotnetPath
    Path to a dotnet executable that has an SDK. Resolved automatically when omitted.

.PARAMETER IsccPath
    Path to ISCC.exe. Defaults to a per-user Inno Setup 6 install, then Program Files.

.PARAMETER SkipPublish
    Reuse the existing payload instead of publishing again.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File build\Build-Installer.ps1
    powershell -ExecutionPolicy Bypass -File build\Build-Installer.ps1 -Slim
#>
[CmdletBinding()]
param(
    [string] $Configuration = 'Release',
    [string] $Runtime = 'win-x64',
    [string] $DotnetPath,
    [string] $IsccPath,
    [switch] $Slim,
    [switch] $SkipPublish,
    # Signing. Windows shows "Unknown publisher" and SmartScreen blocks an unsigned installer; a
    # code-signing certificate is the only real fix. Supply either a .pfx file or the thumbprint of a
    # certificate already in the store, and every executable plus the setup itself gets signed.
    [string] $PfxPath,
    [string] $PfxPassword,
    [string] $CertificateThumbprint,
    [string] $TimestampUrl = 'http://timestamp.digicert.com'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

function Get-SigningCertificate {
    param([string] $Pfx, [string] $Password, [string] $Thumbprint)

    if (-not [string]::IsNullOrWhiteSpace($Pfx)) {
        if (-not (Test-Path $Pfx)) { throw "The certificate file was not found: $Pfx" }
        $flags = [System.Security.Cryptography.X509Certificates.X509KeyStorageFlags]::Exportable -bor
                 [System.Security.Cryptography.X509Certificates.X509KeyStorageFlags]::PersistKeySet
        return New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($Pfx, $Password, $flags)
    }

    if (-not [string]::IsNullOrWhiteSpace($Thumbprint)) {
        $normalized = $Thumbprint -replace '\s', ''
        foreach ($store in @('Cert:\CurrentUser\My', 'Cert:\LocalMachine\My')) {
            $certificate = Get-ChildItem $store -ErrorAction SilentlyContinue |
                           Where-Object { $_.Thumbprint -eq $normalized } |
                           Select-Object -First 1
            if ($certificate) { return $certificate }
        }
        throw "No certificate with thumbprint $Thumbprint was found in CurrentUser\My or LocalMachine\My."
    }

    return $null
}

function Set-CodeSignature {
    param([string] $Path, $Certificate)

    if (-not $Certificate) { return }
    if (-not (Test-Path $Path)) { return }

    $result = Set-AuthenticodeSignature -FilePath $Path -Certificate $Certificate `
        -TimestampServer $TimestampUrl -HashAlgorithm SHA256
    $name = Split-Path $Path -Leaf
    Write-Host ("  signed {0,-32} {1}" -f $name, $result.Status)
    if ($result.Status -ne 'Valid' -and $result.Status -ne 'UnknownError') {
        throw "Signing $name failed: $($result.StatusMessage)"
    }
}

$signingCertificate = Get-SigningCertificate -Pfx $PfxPath -Password $PfxPassword -Thumbprint $CertificateThumbprint

function Resolve-Iscc {
    param([string] $Explicit)

    if (-not [string]::IsNullOrWhiteSpace($Explicit)) {
        if (-not (Test-Path $Explicit)) { throw "ISCC.exe was not found at '$Explicit'." }
        return (Resolve-Path $Explicit).Path
    }

    $candidates = @(
        (Join-Path $env:LOCALAPPDATA 'InnoSetup6\ISCC.exe'),
        (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'),
        (Join-Path $env:ProgramFiles 'Inno Setup 6\ISCC.exe')
    )

    foreach ($candidate in $candidates) {
        if ($candidate -and (Test-Path $candidate)) { return $candidate }
    }

    throw @'
ISCC.exe was not found. Install Inno Setup 6 first, for example:

  winget download --id JRSoftware.InnoSetup -e --accept-package-agreements --accept-source-agreements -d "$env:TEMP\inno-dl"
  # then run the downloaded installer with:
  #   /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CURRENTUSER /NOICONS /DIR="$env:LOCALAPPDATA\InnoSetup6"

or pass -IsccPath <path to ISCC.exe>.
'@
}

<#
    A `dotnet` on PATH is not proof of a usable SDK: the machine-wide install can be damaged while the
    executable still runs (it then reports "No SDKs were found"). Probe each candidate for an actual SDK.
#>
function Resolve-Dotnet {
    param([string] $Explicit)

    $candidates = New-Object System.Collections.Generic.List[string]
    if (-not [string]::IsNullOrWhiteSpace($Explicit)) { $candidates.Add($Explicit) }

    $onPath = (Get-Command dotnet -ErrorAction SilentlyContinue)
    if ($onPath) { $candidates.Add($onPath.Source) }

    $candidates.Add((Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'))
    $candidates.Add((Join-Path $env:ProgramFiles 'dotnet\dotnet.exe'))

    $tried = New-Object System.Collections.Generic.List[string]
    foreach ($candidate in $candidates) {
        if ([string]::IsNullOrWhiteSpace($candidate)) { continue }
        if (-not (Test-Path $candidate)) { continue }
        if ($tried -contains $candidate) { continue }
        $tried.Add($candidate)

        $sdks = & $candidate --list-sdks 2>$null
        if ($LASTEXITCODE -eq 0 -and $sdks) {
            return [pscustomobject]@{ Exe = $candidate; Sdks = ($sdks -join '; ') }
        }
    }

    $detail = if ($tried.Count -gt 0) { "Tried: " + ($tried -join ', ') } else { 'No dotnet executables were found.' }
    throw @"
No .NET SDK was found. $detail

Install one per-user (no elevation required):
  Invoke-WebRequest https://dot.net/v1/dotnet-install.ps1 -OutFile `"`$env:TEMP\dotnet-install.ps1`"
  & `"`$env:TEMP\dotnet-install.ps1`" -Channel 10.0 -InstallDir `"`$env:LOCALAPPDATA\Microsoft\dotnet`" -NoPath

or pass -DotnetPath <path to dotnet.exe>.
"@
}

$repositoryRoot = Split-Path -Parent $PSScriptRoot
$buildDirectory = $PSScriptRoot
$payloadRoot    = Join-Path $buildDirectory 'out'
$variantSuffix  = if ($Slim) { '-slim' } else { '' }
$appPayload     = Join-Path $payloadRoot "app$variantSuffix"
$hostPayload    = Join-Path $payloadRoot "nativehost$variantSuffix"
$iconPath       = Join-Path $repositoryRoot 'SmartDownloadManager\Assets\NovaDM.ico'
$appProject     = Join-Path $repositoryRoot 'SmartDownloadManager\NovaDM.csproj'
$hostProject    = Join-Path $repositoryRoot 'NovaDM.NativeHost\NovaDM.NativeHost.csproj'
$issPath        = Join-Path $buildDirectory 'NovaDM.iss'

$iscc = Resolve-Iscc -Explicit $IsccPath
$dotnet = $null
if (-not $SkipPublish) { $dotnet = Resolve-Dotnet -Explicit $DotnetPath }

Write-Host ("NovaDM installer build [{0}]" -f $(if ($Slim) { 'slim, framework-dependent' } else { 'full, self-contained' })) -ForegroundColor Cyan
Write-Host ("  repository : {0}" -f $repositoryRoot)
Write-Host ("  iscc       : {0}" -f $iscc)
if ($dotnet) { Write-Host ("  dotnet     : {0}  [{1}]" -f $dotnet.Exe, $dotnet.Sdks) }

if (-not (Test-Path $iconPath)) {
    Write-Host ''
    Write-Host 'Generating application icon...' -ForegroundColor Yellow
    & powershell -ExecutionPolicy Bypass -NoProfile -File (Join-Path $buildDirectory 'Generate-Icon.ps1')
    if ($LASTEXITCODE -ne 0) { throw 'Icon generation failed.' }
}

if (-not $SkipPublish) {
    Write-Host ''
    Write-Host ("Publishing the application ({0})..." -f $(if ($Slim) { 'framework-dependent, no tools' } else { 'self-contained' })) -ForegroundColor Yellow
    Remove-Item $appPayload -Recurse -Force -ErrorAction SilentlyContinue

    $appArgs = @(
        'publish', $appProject, '-c', $Configuration, '-r', $Runtime,
        "-p:PublishSingleFile=false", "-p:DebugType=None", "-p:GenerateDocumentationFile=false",
        "-o", $appPayload
    )
    if ($Slim) { $appArgs += @('--self-contained', 'false', '-p:BundleTools=false') }
    else       { $appArgs += @('--self-contained', 'true') }

    & $dotnet.Exe @appArgs --nologo -v quiet
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed for $appProject." }

    Write-Host 'Publishing the native messaging host...' -ForegroundColor Yellow
    Remove-Item $hostPayload -Recurse -Force -ErrorAction SilentlyContinue

    $hostArgs = @(
        'publish', $hostProject, '-c', $Configuration, '-r', $Runtime,
        '-p:PublishSingleFile=true', '-p:DebugType=None', '-p:GenerateDocumentationFile=false',
        '-o', $hostPayload
    )
    if ($Slim) { $hostArgs += @('--self-contained', 'false') }
    else       { $hostArgs += @('--self-contained', 'true', '-p:EnableCompressionInSingleFile=true', '-p:IncludeNativeLibrariesForSelfExtract=true') }

    & $dotnet.Exe @hostArgs --nologo -v quiet
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed for $hostProject." }
}

# Payload sanity. A missing tool in the full build would ship a download manager that cannot merge
# video; a present tool in the slim build would defeat the point of the variant.
$required = @(
    (Join-Path $appPayload 'NovaDM.exe'),
    (Join-Path $hostPayload 'NovaDM.NativeHost.exe')
)
if (-not $Slim) {
    $required += (Join-Path $appPayload 'Tools\yt-dlp.exe')
    $required += (Join-Path $appPayload 'Tools\ffmpeg.exe')
}
foreach ($item in $required) {
    if (-not (Test-Path $item)) { throw "Required payload file is missing: $item" }
}

# Sign what the user actually runs. The native host matters as much as the app: SmartScreen also
# inspects the process a browser launches.
if ($signingCertificate -and -not $SkipPublish) {
    Write-Host ''
    Write-Host 'Signing the payload...' -ForegroundColor Yellow
    Set-CodeSignature -Path (Join-Path $appPayload 'NovaDM.exe') -Certificate $signingCertificate
    Set-CodeSignature -Path (Join-Path $hostPayload 'NovaDM.NativeHost.exe') -Certificate $signingCertificate
}
if ($Slim) {
    foreach ($unwanted in @((Join-Path $appPayload 'Tools\yt-dlp.exe'), (Join-Path $appPayload 'Tools\ffmpeg.exe'))) {
        if (Test-Path $unwanted) { throw "The slim payload must not contain $unwanted" }
    }
}

$payloadFiles = Get-ChildItem $appPayload, $hostPayload -Recurse -File
$payloadSizeMb = [math]::Round((($payloadFiles | Measure-Object Length -Sum).Sum / 1MB), 1)
Write-Host ("  payload    : {0} files, {1} MB" -f $payloadFiles.Count, $payloadSizeMb)

Write-Host ''
Write-Host 'Compiling the installer...' -ForegroundColor Yellow
$isccArgs = @($issPath)
if ($Slim) { $isccArgs = @('/DSlimBuild=1') + $isccArgs }
& $iscc @isccArgs
if ($LASTEXITCODE -ne 0) { throw "ISCC failed with exit code $LASTEXITCODE." }
$artifact = Get-ChildItem (Join-Path $buildDirectory 'dist') -Filter 'NovaDM-Setup-*.exe' |
            Where-Object { if ($Slim) { $_.Name -like '*-slim.exe' } else { $_.Name -notlike '*-slim.exe' } } |
            Sort-Object LastWriteTime -Descending |
            Select-Object -First 1

if (-not $artifact) { throw 'The installer was not produced.' }

# Sign the setup itself. Inno's own SignTool directive needs signtool.exe from the Windows SDK,
# which is not always installed; Set-AuthenticodeSignature signs the finished file just as well.
if ($signingCertificate) {
    Write-Host ''
    Set-CodeSignature -Path $artifact.FullName -Certificate $signingCertificate
    $signature = Get-AuthenticodeSignature $artifact.FullName
    Write-Host ("  setup signature: {0}  ({1})" -f $signature.Status, $signature.SignerCertificate.Subject)
}

$hash = (Get-FileHash $artifact.FullName -Algorithm SHA256).Hash

Write-Host ''
Write-Host 'Installer ready' -ForegroundColor Green
Write-Host ("  file   : {0}" -f $artifact.FullName)
Write-Host ("  size   : {0} MB" -f [math]::Round($artifact.Length / 1MB, 1))
Write-Host ("  sha256 : {0}" -f $hash)
Write-Host ''
Write-Host 'Silent install for testing:'
Write-Host ("  Start-Process '{0}' -ArgumentList '/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART' -Wait" -f $artifact.FullName)

[pscustomobject]@{
    Path     = $artifact.FullName
    SizeMb   = [math]::Round($artifact.Length / 1MB, 1)
    Sha256   = $hash
    Variant  = if ($Slim) { 'slim' } else { 'full' }
}
