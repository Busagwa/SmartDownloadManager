<#
    Reads the Firefox browser console for messages mentioning the add-on. Used to find a load-time
    exception in the extension's background scripts, which otherwise only shows as "the popup/overlay
    does not answer".
#>
$ErrorActionPreference = 'Stop'
$port = 4444
$base = "http://127.0.0.1:$port"
$geckodriver = Join-Path $env:TEMP 'geckodriver\geckodriver.exe'
$firefox = 'C:\Program Files\Mozilla Firefox\firefox.exe'
$xpi = Join-Path $env:TEMP 'novadm-firefox-test.xpi'

Get-Process geckodriver -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
$driver = Start-Process -FilePath $geckodriver -ArgumentList @('--port', $port, '--allow-hosts', '127.0.0.1') -PassThru -WindowStyle Hidden

$sessionId = $null
try {
    $deadline = (Get-Date).AddSeconds(30)
    while ((Get-Date) -lt $deadline) {
        try { if ((Invoke-RestMethod "$base/status" -TimeoutSec 2).value.ready) { break } } catch { }
        Start-Sleep -Milliseconds 500
    }

    $caps = @{ capabilities = @{ alwaysMatch = @{ browserName = 'firefox'; 'moz:firefoxOptions' = @{ binary = $firefox; args = @('-headless') } } } } | ConvertTo-Json -Depth 10
    $session = Invoke-RestMethod -Method Post -Uri "$base/session" -Body $caps -ContentType 'application/json' -TimeoutSec 120
    $sessionId = $session.value.sessionId

    $install = Invoke-RestMethod -Method Post -Uri "$base/session/$sessionId/moz/addon/install" `
        -Body (@{ path = $xpi; temporary = $true } | ConvertTo-Json) -ContentType 'application/json' -TimeoutSec 120
    Write-Host ("add-on: " + $install.value)

    # Open a page so the content script runs, then give the background time to settle.
    Invoke-RestMethod -Method Post -Uri "$base/session/$sessionId/url" `
        -Body (@{ url = 'http://localhost:8080/' } | ConvertTo-Json) -ContentType 'application/json' -TimeoutSec 120 | Out-Null
    Start-Sleep -Seconds 4

    # Chrome (privileged) context: the only place where Services.console is reachable.
    $null = Invoke-RestMethod -Method Post -Uri "$base/session/$sessionId/moz/context" `
        -Body (@{ context = 'chrome' } | ConvertTo-Json) -ContentType 'application/json' -TimeoutSec 30

    $script = @'
const messages = Services.console.getMessageArray();
const rows = [];
for (const m of messages) {
  const text = String(m.message ?? m);
  if (!/novadm|WebExtension|extension/i.test(text)) continue;
  rows.push({
    error: m.errorMessage !== undefined ? String(m.errorMessage) : null,
    text,
    file: m.sourceName ?? null,
    line: m.lineNumber ?? null
  });
}
return rows.slice(-25);
'@

    $result = Invoke-RestMethod -Method Post -Uri "$base/session/$sessionId/execute/sync" `
        -Body (@{ script = $script; args = @() } | ConvertTo-Json -Depth 6) -ContentType 'application/json' -TimeoutSec 60

    Write-Host ''
    Write-Host '--- console messages mentioning the extension ---'
    foreach ($row in @($result.value)) {
        if ($row) {
            $text = if ($row.error) { $row.error } else { $row.text }
            Write-Host ("  [{0}:{1}] {2}" -f $row.file, $row.line, $text)
        }
    }
    if (-not @($result.value).Count) { Write-Host '  (none)' }
}
catch {
    Write-Host ("diag failed: " + $_.Exception.Message)
}
finally {
    if ($sessionId) { try { Invoke-RestMethod -Method Delete -Uri "$base/session/$sessionId" -TimeoutSec 30 | Out-Null } catch { } }
    Get-Process geckodriver -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    Get-Process firefox -ErrorAction SilentlyContinue | Where-Object { $_.Path -like '*Mozilla Firefox*' } | Stop-Process -Force -ErrorAction SilentlyContinue
}
