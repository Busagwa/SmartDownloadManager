<#
.SYNOPSIS
    Builds an MSIX package for NovaDM, the format the Microsoft Store accepts.

.DESCRIPTION
    Why MSIX: a Store-distributed MSIX is signed by Microsoft, so SmartScreen does not warn on install,
    and the Store handles updates. That is the only free route to a warning-free install.

    Steps:
      1. dotnet publish (self-contained, win-x64) into a clean layout folder.
      2. Generate the package images the manifest references (no image editor needed).
      3. Copy Package.appxmanifest, patch Identity/Version.
      4. makeappx pack.
      5. Optionally sign: -SelfSign creates a self-signed certificate whose subject matches the manifest
         Publisher, trusts it for the CURRENT USER only, and signs the package. That is enough for a
         local install with Add-AppxPackage; the Store replaces the signature on submission.

    makeappx/signtool are not assumed to be installed: the script uses build\tools\sdk (extracted from
    the Microsoft.Windows.SDK.BuildTools NuGet package), falling back to a Windows SDK install.

.PARAMETER Publisher
    The Identity/Publisher to write into the manifest. Must equal the certificate subject (self-sign) or
    the value Partner Center assigned (Store submission, e.g. CN=1a2b3c4d-....

.PARAMETER Version
    4-part package version, e.g. 0.7.4.0. Must match the app version for a coherent Store listing.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File build\Build-Msix.ps1 -SelfSign
#>
[CmdletBinding()]
param(
    [string] $Configuration = 'Release',
    [string] $Runtime = 'win-x64',
    [string] $Version = '0.7.4.0',
    [string] $Publisher = 'CN=NovaDM',
    [string] $IdentityName = 'NovaDM.DownloadManager',
    # Must equal the publisher display name of the Partner Center account, or submission validation fails.
    [string] $PublisherDisplayName = 'NovaDM',
    [string] $DotnetPath,
    [string] $MakeAppxPath,
    [string] $SignToolPath,
    [switch] $SelfSign,
    [switch] $SkipPublish,
    # Builds the CONTROL package for the restricted-capability justification: same app, but without
    # unvirtualizedResources and without the disabled write virtualizations, so HKCU/AppData writes are
    # virtualized. Used to demonstrate to Microsoft that browser integration fails in that configuration.
    [switch] $Virtualized
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

function Resolve-Tool {
    param([string] $Explicit, [string] $Name, [string] $BundledRoot)

    if (-not [string]::IsNullOrWhiteSpace($Explicit)) {
        if (-not (Test-Path $Explicit)) { throw "$Name was not found at '$Explicit'." }
        return (Resolve-Path $Explicit).Path
    }

    $bundled = Join-Path $BundledRoot $Name
    if (Test-Path $bundled) { return $bundled }

    $candidates = @(
        (Join-Path ${env:ProgramFiles(x86)} "Windows Kits\10\bin"),
        (Join-Path $env:ProgramFiles "Windows Kits\10\bin")
    )
    foreach ($candidate in $candidates) {
        if (-not (Test-Path $candidate)) { continue }
        $found = Get-ChildItem $candidate -Recurse -Filter $Name -ErrorAction SilentlyContinue |
                 Where-Object { $_.FullName -like '*\x64\*' } |
                 Sort-Object FullName -Descending | Select-Object -First 1
        if ($found) { return $found.FullName }
    }

    throw @"
$Name was not found. Either install the Windows SDK, or extract the build tools once:

  `$v = (Invoke-RestMethod https://api.nuget.org/v3-flatcontainer/microsoft.windows.sdk.buildtools/index.json).versions[-1]
  Invoke-WebRequest "https://api.nuget.org/v3-flatcontainer/microsoft.windows.sdk.buildtools/`$v/microsoft.windows.sdk.buildtools.`$v.nupkg" -OutFile `$env:TEMP\sdk.nupkg
  # extract bin\<version>\x64\* (the DLLs matter - the exes fail with a side-by-side error without them)
  # into build\tools\sdk
"@
}

$repositoryRoot = Split-Path -Parent $PSScriptRoot
$buildDirectory = $PSScriptRoot
$msixDirectory = Join-Path $buildDirectory 'msix'
$layoutDirectory = Join-Path $buildDirectory 'msix\layout'
$distDirectory = Join-Path $buildDirectory 'dist'
$manifestTemplate = Join-Path $msixDirectory 'Package.appxmanifest'
$bundledTools = Join-Path $buildDirectory 'tools\sdk'
$appProject = Join-Path $repositoryRoot 'SmartDownloadManager\NovaDM.csproj'

$makeappx = Resolve-Tool -Explicit $MakeAppxPath -Name 'makeappx.exe' -BundledRoot $bundledTools
$signtool = if ($SelfSign) { Resolve-Tool -Explicit $SignToolPath -Name 'signtool.exe' -BundledRoot $bundledTools } else { $null }

Write-Host 'NovaDM MSIX build' -ForegroundColor Cyan
Write-Host ("  version    : {0}" -f $Version)
Write-Host ("  identity   : {0}" -f $IdentityName)
Write-Host ("  publisher  : {0}" -f $Publisher)
Write-Host ("  display    : {0}" -f $PublisherDisplayName)
Write-Host ("  makeappx   : {0}" -f $makeappx)

if (-not (Test-Path $distDirectory)) { New-Item -ItemType Directory -Path $distDirectory -Force | Out-Null }

if (-not $SkipPublish) {
    Write-Host ''
    Write-Host 'Publishing the application...' -ForegroundColor Yellow
    Remove-Item $layoutDirectory -Recurse -Force -ErrorAction SilentlyContinue

    $dotnet = if (-not [string]::IsNullOrWhiteSpace($DotnetPath)) { $DotnetPath } else { (Get-Command dotnet -ErrorAction SilentlyContinue).Source }
    if (-not $dotnet) { $dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe' }
    $sdks = & $dotnet --list-sdks 2>$null
    if ($LASTEXITCODE -ne 0 -or -not $sdks) { throw "No .NET SDK found. Pass -DotnetPath." }

    & $dotnet publish $appProject -c $Configuration -r $Runtime --self-contained true `
        -p:PublishSingleFile=false -p:DebugType=None -p:GenerateDocumentationFile=false `
        -o $layoutDirectory --nologo -v quiet
    if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }

    # The app's own publish output does not contain these two folders - the Inno Setup script copies
    # them in separately. Without them in the package, the first-run provisioner has nothing to copy and
    # the packaged app cannot reach a browser.
    Write-Host '  adding the native host and the browser extension to the layout...'

    $hostProject = Join-Path $repositoryRoot 'NovaDM.NativeHost\NovaDM.NativeHost.csproj'
    $hostLayout = Join-Path $layoutDirectory 'NativeHost'
    & $dotnet publish $hostProject -c $Configuration -r $Runtime --self-contained true `
        -p:PublishSingleFile=true -p:DebugType=None -p:GenerateDocumentationFile=false `
        -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
        -o $hostLayout --nologo -v quiet
    if ($LASTEXITCODE -ne 0) { throw 'publishing the native host failed.' }

    $extensionSource = Join-Path $repositoryRoot 'BrowserExtension'
    $extensionTarget = Join-Path $layoutDirectory 'BrowserExtension'
    if (-not (Test-Path $extensionSource)) { throw "The browser extension source is missing: $extensionSource" }
    Copy-Item $extensionSource $extensionTarget -Recurse -Force
}
elseif (-not (Test-Path $layoutDirectory)) {
    throw "The layout folder does not exist: $layoutDirectory (drop -SkipPublish to publish it)."
}

Write-Host ''
Write-Host 'Generating package images...' -ForegroundColor Yellow
Add-Type -AssemblyName System.Drawing

$assets = Join-Path $layoutDirectory 'Assets'
if (-not (Test-Path $assets)) { New-Item -ItemType Directory -Path $assets -Force | Out-Null }

$sourceIcon = Join-Path $repositoryRoot 'docs\store\artwork\store-icon-128.png'
if (-not (Test-Path $sourceIcon)) { throw "Icon source missing: $sourceIcon" }
$icon = [System.Drawing.Image]::FromFile($sourceIcon)
try {
    foreach ($spec in @(
        @{ Name = 'StoreLogo.png'; Size = 50 },
        @{ Name = 'Square44x44Logo.png'; Size = 44 },
        @{ Name = 'Square150x150Logo.png'; Size = 150 },
        @{ Name = 'Square150x150Logo.scale-200.png'; Size = 300 },
        @{ Name = 'Square44x44Logo.scale-200.png'; Size = 88 }
    )) {
        $bitmap = New-Object System.Drawing.Bitmap($spec.Size, $spec.Size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
        $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
        try {
            $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
            $graphics.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
            $graphics.Clear([System.Drawing.Color]::Transparent)
            $graphics.DrawImage($icon, 0, 0, $spec.Size, $spec.Size)
        }
        finally { $graphics.Dispose() }
        $bitmap.Save((Join-Path $assets $spec.Name), [System.Drawing.Imaging.ImageFormat]::Png)
        $bitmap.Dispose()
        Write-Host ("  {0,-36} {1}x{1}" -f $spec.Name, $spec.Size)
    }
}
finally { $icon.Dispose() }

Write-Host ''
Write-Host 'Writing the package manifest...' -ForegroundColor Yellow
# Edit the XML by attribute, never by regex: 'Version="..."' also matches 'MinVersion="..."', which
# silently rewrote the minimum Windows version to the package version and made Partner Center reject the
# upload with "targets Windows MinVersion <= 10.0.17134.0".
[xml] $manifestXml = Get-Content $manifestTemplate -Raw
$ns = New-Object System.Xml.XmlNamespaceManager($manifestXml.NameTable)
$ns.AddNamespace('appx', 'http://schemas.microsoft.com/appx/manifest/foundation/windows10')
$ns.AddNamespace('desktop6', 'http://schemas.microsoft.com/appx/manifest/desktop/windows10/6')

if ($Virtualized) {
    $rescapNs = 'http://schemas.microsoft.com/appx/manifest/foundation/windows10/restrictedcapabilities'
    $capabilities = $manifestXml.SelectSingleNode('/appx:Package/appx:Capabilities', $ns)
    if (-not $capabilities) { throw 'The manifest template has no Package/Capabilities element.' }
    # Match on LocalName: XmlElement.Name is prefix-qualified ("rescap:Capability"), so an equality test
    # against the prefixed string silently never matched and the capability stayed in the package.
    $removed = 0
    foreach ($node in @($capabilities.ChildNodes)) {
        if ($node.NodeType -eq 'Element' -and $node.LocalName -eq 'Capability' -and $node.GetAttribute('Name') -eq 'unvirtualizedResources') {
            [void]$capabilities.RemoveChild($node)
            $removed++
        }
    }
    if ($removed -ne 1) { throw ("Expected to remove exactly one unvirtualizedResources capability, removed $removed.") }
    $propertiesNode = $manifestXml.SelectSingleNode('/appx:Package/appx:Properties', $ns)
    foreach ($name in @('FileSystemWriteVirtualization', 'RegistryWriteVirtualization')) {
        $node = $propertiesNode.SelectSingleNode("desktop6:$name", $ns)
        if ($node) { [void]$propertiesNode.RemoveChild($node) }
    }
    Write-Host '  CONTROL BUILD: unvirtualizedResources removed, write virtualizations left at their defaults'
}

$identity = $manifestXml.SelectSingleNode('/appx:Package/appx:Identity', $ns)
if (-not $identity) { throw 'The manifest template has no Package/Identity element.' }
$identity.SetAttribute('Name', $IdentityName)
$identity.SetAttribute('Publisher', $Publisher)
$identity.SetAttribute('Version', $Version)

$properties = $manifestXml.SelectSingleNode('/appx:Package/appx:Properties', $ns)
if (-not $properties) { throw 'The manifest template has no Package/Properties element.' }
$displayNode = $properties.SelectSingleNode('appx:PublisherDisplayName', $ns)
if ($displayNode) { $displayNode.InnerText = $PublisherDisplayName }

$writerSettings = New-Object System.Xml.XmlWriterSettings
$writerSettings.Encoding = New-Object System.Text.UTF8Encoding($false)
$writerSettings.Indent = $true
$outputPath = Join-Path $layoutDirectory 'AppxManifest.xml'
$writer = [System.Xml.XmlWriter]::Create($outputPath, $writerSettings)
try { $manifestXml.Save($writer) } finally { $writer.Dispose() }

# prove the two values that Partner Center validates
$written = [xml](Get-Content $outputPath -Raw)
$target = $written.Package.Dependencies.TargetDeviceFamily
Write-Host ("  Identity : {0} / {1} / {2}" -f $written.Package.Identity.Name, $written.Package.Identity.Publisher, $written.Package.Identity.Version)
Write-Host ("  MinVersion: {0}  (must be > 10.0.17134.0)" -f $target.MinVersion)
if ([version]$target.MinVersion -le [version]'10.0.17134.0') {
    throw ("The package MinVersion {0} would be rejected by Partner Center." -f $target.MinVersion)
}

$packageName = "NovaDM-$Version-x64.msix"
$packagePath = Join-Path $distDirectory $packageName
Write-Host ''
Write-Host 'Packing...' -ForegroundColor Yellow
Remove-Item $packagePath -Force -ErrorAction SilentlyContinue
& $makeappx pack /d $layoutDirectory /p $packagePath /o
if ($LASTEXITCODE -ne 0) { throw "makeappx failed with exit code $LASTEXITCODE." }

$sizeMb = [math]::Round((Get-Item $packagePath).Length / 1MB, 1)
Write-Host ("  {0}  {1} MB" -f $packageName, $sizeMb)

if ($SelfSign) {
    Write-Host ''
    Write-Host 'Creating a self-signed certificate for the manifest Publisher...' -ForegroundColor Yellow
    $subject = $Publisher
    $existing = Get-ChildItem Cert:\CurrentUser\My | Where-Object { $_.Subject -eq $subject } | Select-Object -First 1
    if (-not $existing) {
        $existing = New-SelfSignedCertificate -Type CodeSigning -Subject $subject `
            -KeyUsage DigitalSignature -FriendlyName 'NovaDM MSIX (test)' `
            -CertStoreLocation 'Cert:\CurrentUser\My' -NotAfter (Get-Date).AddYears(2) `
            -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}')
        Write-Host ('  created: ' + $existing.Thumbprint)
    } else {
        Write-Host ('  reusing: ' + $existing.Thumbprint)
    }

    # trusting it for the current user is what lets Add-AppxPackage accept the package locally
    $trusted = Get-ChildItem Cert:\CurrentUser\TrustedPeople | Where-Object { $_.Thumbprint -eq $existing.Thumbprint }
    if (-not $trusted) {
        $store = New-Object System.Security.Cryptography.X509Certificates.X509Store('TrustedPeople', 'CurrentUser')
        $store.Open('ReadWrite')
        $store.Add($existing)
        $store.Close()
        Write-Host '  added to CurrentUser\TrustedPeople'
    }

    & $signtool sign /fd SHA256 /a /sha1 $existing.Thumbprint $packagePath
    if ($LASTEXITCODE -ne 0) { throw "signtool failed with exit code $LASTEXITCODE." }
    Write-Host '  package signed'
}

$hash = (Get-FileHash $packagePath -Algorithm SHA256).Hash
Write-Host ''
Write-Host 'MSIX ready' -ForegroundColor Green
Write-Host ("  file   : {0}" -f $packagePath)
Write-Host ("  size   : {0} MB" -f $sizeMb)
Write-Host ("  sha256 : {0}" -f $hash)
Write-Host ''
Write-Host 'Install locally (after -SelfSign):'
Write-Host ("  Add-AppxPackage -Path '{0}'" -f $packagePath)
Write-Host ''
Write-Host 'For Store submission:'
Write-Host '  - Reserve the app name in Partner Center, copy the Publisher value it shows (CN=<guid>),'
Write-Host '    then rebuild with -Publisher "CN=<guid>" WITHOUT -SelfSign (Microsoft signs on submit).'
Write-Host '  - Upload this .msix under Packages; the Store serves the updates.'

[pscustomobject]@{
    Path    = $packagePath
    Version = $Version
    SizeMb  = $sizeMb
    Sha256  = $hash
    Signed  = [bool]$SelfSign
}
