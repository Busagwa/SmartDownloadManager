# Verifies the NovaDM browser extension inside Brave.
#
# Brave is Chromium and uses the same unpacked build as Chrome, but it is a separate product with its own
# native messaging registration, so "works in Chrome" does not prove "works in Brave". This harness loads the
# test copy, drives the real overlay through CDP, and asserts the click completes the whole chain.
#
# Requires: Brave installed, NovaDM running (it can be started by the click, but starting it first is faster),
# and build/verify/prepare-test-extension.ps1 already run once.

param(
    [string]$Url = "http://localhost:8080/",
    [int]$CdpPort = 9334
)

$ErrorActionPreference = 'Stop'
$root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$node = "C:\Users\USER\.dsh\dsh-runtimes\dsh-primary-runtime\dependencies\node\bin\node.exe"

$braveCandidates = @(
    "$env:ProgramFiles\BraveSoftware\Brave-Browser\Application\brave.exe",
    "${env:ProgramFiles(x86)}\BraveSoftware\Brave-Browser\Application\brave.exe",
    "$env:LOCALAPPDATA\BraveSoftware\Brave-Browser\Application\brave.exe"
)
$brave = $braveCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $brave) {
    Write-Output "RESULT: SKIP - Brave is not installed"
    exit 0
}

$extension = Join-Path $env:TEMP 'ext-http-test'
if (-not (Test-Path (Join-Path $extension 'manifest.json'))) {
    Write-Output "RESULT: SKIP - run build\verify\prepare-test-extension.ps1 first"
    exit 0
}

# The app must be reachable; start the installed build if it is not already running.
if (-not (Get-Process NovaDM -ErrorAction SilentlyContinue)) {
    $package = Get-AppxPackage -Name 'Busagwa.NovaDM' -ErrorAction SilentlyContinue
    if ($package) {
        Start-Process explorer.exe -ArgumentList ("shell:AppsFolder\" + $package.PackageFamilyName + "!NovaDM")
        Start-Sleep -Seconds 8
    }
}
Write-Output ("app running : " + [bool](Get-Process NovaDM -ErrorAction SilentlyContinue))
Write-Output ("brave        : " + (Get-Item $brave).VersionInfo.ProductVersion)

$server = $null
$browser = $null
$profile = Join-Path $env:TEMP ("brave-novadm-test-" + [guid]::NewGuid().ToString('N').Substring(0, 6))

try {
    $server = Start-Process -FilePath $node -ArgumentList @((Join-Path $PSScriptRoot 'novadm-overlay-page.js'), '8080') -PassThru -WindowStyle Hidden
    for ($i = 0; $i -lt 20; $i++) {
        Start-Sleep -Milliseconds 500
        try { $null = Invoke-WebRequest 'http://127.0.0.1:8080/' -UseBasicParsing -TimeoutSec 3; break } catch { }
    }

    $browser = Start-Process -FilePath $brave -PassThru -ArgumentList @(
        "--remote-debugging-port=$CdpPort",
        "--user-data-dir=$profile",
        "--load-extension=$extension",
        '--no-first-run',
        '--no-default-browser-check',
        $Url
    )
    Start-Sleep -Seconds 10

    & $node (Join-Path $PSScriptRoot 'novadm-overlay-test.js') $CdpPort $Url
    $result = $LASTEXITCODE
    Write-Output ("harness exit : " + $result)
    exit $result
}
finally {
    if ($browser -and -not $browser.HasExited) { Stop-Process -Id $browser.Id -Force -ErrorAction SilentlyContinue }
    Get-Process brave -ErrorAction SilentlyContinue | Where-Object { $_.Path -like '*BraveSoftware*' } | ForEach-Object {
        try { Stop-Process -Id $_.Id -Force -ErrorAction SilentlyContinue } catch { }
    }
    if ($server -and -not $server.HasExited) { Stop-Process -Id $server.Id -Force -ErrorAction SilentlyContinue }
    Start-Sleep -Seconds 1
    if (Test-Path $profile) { Remove-Item $profile -Recurse -Force -ErrorAction SilentlyContinue }
}
