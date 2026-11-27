<#
    Drives Firefox with geckodriver + Marionette, installs the NovaDM add-on as a temporary add-on,
    navigates to the fixture page and exercises the overlay button end to end.

    Temporary add-ons do not need signing, and Marionette is the only scriptable install path in
    release Firefox. If any step fails the script reports exactly which one.
#>
[CmdletBinding()]
param(
    [string] $GeckoDriver = (Join-Path $env:TEMP 'geckodriver\geckodriver.exe'),
    [string] $Firefox     = 'C:\Program Files\Mozilla Firefox\firefox.exe',
    [string] $Xpi         = (Join-Path $env:TEMP 'novadm-firefox-test.xpi'),
    [string] $Url         = 'http://localhost:8080/',
    [int]    $Port        = 4444
)

$ErrorActionPreference = 'Stop'
$base = "http://127.0.0.1:$Port"

function Wait-Until([scriptblock]$Test, [int]$TimeoutSeconds, [string]$What) {
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    while ((Get-Date) -lt $deadline) {
        try { if (& $Test) { return $true } } catch { }
        Start-Sleep -Milliseconds 500
    }
    throw "timed out waiting for $What"
}

if (-not (Test-Path $GeckoDriver)) { throw "geckodriver not found: $GeckoDriver" }
if (-not (Test-Path $Firefox))     { throw "firefox not found: $Firefox" }
if (-not (Test-Path $Xpi))         { throw "extension not found: $Xpi" }

Get-Process geckodriver -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
$driver = Start-Process -FilePath $GeckoDriver -ArgumentList @('--port', $Port, '--allow-hosts', '127.0.0.1') -PassThru -WindowStyle Hidden

$sessionId = $null
try {
    Wait-Until { (Invoke-RestMethod "$base/status" -TimeoutSec 2).value.ready } 30 'geckodriver' | Out-Null
    Write-Host 'geckodriver ready'

    $capabilities = @{
        capabilities = @{
            alwaysMatch = @{
                browserName = 'firefox'
                'moz:firefoxOptions' = @{
                    binary = $Firefox
                    args   = @('-headless')
                }
            }
        }
    } | ConvertTo-Json -Depth 10

    $session = Invoke-RestMethod -Method Post -Uri "$base/session" -Body $capabilities -ContentType 'application/json' -TimeoutSec 120
    $sessionId = $session.value.sessionId
    Write-Host "firefox session: $sessionId"

    $install = Invoke-RestMethod -Method Post -Uri "$base/session/$sessionId/moz/addon/install" `
        -Body (@{ path = $Xpi; temporary = $true } | ConvertTo-Json) -ContentType 'application/json' -TimeoutSec 120
    Write-Host ("add-on installed, id: " + $install.value)

    Invoke-RestMethod -Method Post -Uri "$base/session/$sessionId/url" -Body (@{ url = $Url } | ConvertTo-Json) -ContentType 'application/json' -TimeoutSec 120 | Out-Null
    Start-Sleep -Seconds 3

    $probe = @'
const done = arguments[0];
const cands = [...document.querySelectorAll('video')]
  .map(v => ({ v, r: v.getBoundingClientRect() }))
  .filter(o => o.r.width > 100 && o.r.height > 60)
  .sort((a,b) => (b.r.width*b.r.height) - (a.r.width*a.r.height));
if (!cands.length) return { ok: false, reason: 'no video', title: document.title, marker: document.documentElement.getAttribute('data-novadm-overlay') };
const { v, r } = cands[0];
v.dispatchEvent(new PointerEvent('pointerover', { bubbles: true, composed: true, clientX: r.left + r.width/2, clientY: r.top + Math.min(r.height/2, 120) }));
const host = document.getElementById('novadm-overlay-host');
const btn = host && host.shadowRoot && host.shadowRoot.querySelector('button');
if (!btn) return { ok: false, reason: 'no button', marker: document.documentElement.getAttribute('data-novadm-overlay') };
const label = btn.textContent;
btn.click();
return { ok: true, label, w: Math.round(r.width), h: Math.round(r.height) };
'@

    $click = Invoke-RestMethod -Method Post -Uri "$base/session/$sessionId/execute/sync" `
        -Body (@{ script = $probe; args = @() } | ConvertTo-Json -Depth 5) -ContentType 'application/json' -TimeoutSec 120
    $result = $click.value
    Write-Host ("hover+click: " + ($result | ConvertTo-Json -Compress))
    if (-not $result.ok) { Write-Host ('RESULT: FAIL ' + ($result | ConvertTo-Json -Compress)); exit 3 }

    $readLabel = @'
const host = document.getElementById('novadm-overlay-host');
const btn = host && host.shadowRoot && host.shadowRoot.querySelector('button');
return btn ? btn.textContent : null;
'@

    $text = $null
    for ($i = 0; $i -lt 24; $i++) {
        Start-Sleep -Milliseconds 500
        $r = Invoke-RestMethod -Method Post -Uri "$base/session/$sessionId/execute/sync" `
            -Body (@{ script = $readLabel; args = @() } | ConvertTo-Json -Depth 5) -ContentType 'application/json' -TimeoutSec 60
        $text = $r.value
        if ($text -is [string] -and ($text -match 'Sent to NovaDM|not running|NovaDM:')) { break }
    }

    Write-Host ("button after click: " + ($text | ConvertTo-Json -Compress))
    if ($text -is [string] -and $text -match 'Sent to NovaDM') { Write-Host 'RESULT: PASS'; exit 0 }
    Write-Host 'RESULT: FAIL'
    exit 4
}
catch {
    Write-Host ("RESULT: FAIL driver error: " + $_.Exception.Message)
    exit 1
}
finally {
    if ($sessionId) {
        try { Invoke-RestMethod -Method Delete -Uri "$base/session/$sessionId" -TimeoutSec 30 | Out-Null } catch { }
    }
    try { Stop-Process -Id $driver.Id -Force -ErrorAction SilentlyContinue } catch { }
    Get-Process geckodriver -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    Get-Process firefox -ErrorAction SilentlyContinue | Where-Object { $_.Path -like '*Mozilla Firefox*' } | Stop-Process -Force -ErrorAction SilentlyContinue
}
