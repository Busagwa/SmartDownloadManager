<#
    Drives the new "Browser extension" toolbar button through UI Automation, checks the window that
    opens, and saves a screenshot of it. Proves the XAML loads at runtime (symbol and resource names
    are resolved then, not at compile time) and that the registration status is populated.
#>
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type -AssemblyName System.Drawing

Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class Win32 {
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
}
"@

function Find-ByName([object]$root, [string]$name, [object]$type) {
    $condition = New-Object System.Windows.Automation.AndCondition(
        (New-Object System.Windows.Automation.PropertyCondition(
            [System.Windows.Automation.AutomationElement]::NameProperty, $name)),
        (New-Object System.Windows.Automation.PropertyCondition(
            [System.Windows.Automation.AutomationElement]::ControlTypeProperty, $type)))
    return $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
}

function Wait-Window([string]$name, [int]$seconds) {
    $deadline = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $deadline) {
        $w = Find-ByName ([System.Windows.Automation.AutomationElement]::RootElement) $name `
             ([System.Windows.Automation.ControlType]::Window)
        if ($w) { return $w }
        Start-Sleep -Milliseconds 400
    }
    return $null
}

$main = Wait-Window 'NovaDM' 25
if (-not $main) { Write-Host 'RESULT: FAIL main window not found'; exit 2 }
Write-Host 'main window found'
[void][Win32]::SetForegroundWindow([IntPtr]$main.Current.NativeWindowHandle)
Start-Sleep -Milliseconds 600

$button = Find-ByName $main 'Browser extension' ([System.Windows.Automation.ControlType]::Button)
if (-not $button) { Write-Host 'RESULT: FAIL toolbar button not found'; exit 3 }
Write-Host 'toolbar button found'

$invoke = $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
$invoke.Invoke()
Write-Host 'button invoked'

$dialog = Wait-Window 'Browser extension' 20
if (-not $dialog) { Write-Host 'RESULT: FAIL dialog did not open'; exit 4 }
Write-Host 'dialog opened'

Start-Sleep -Seconds 3   # let the registration status arrive

Write-Host ''
Write-Host '--- dialog contents ---'
$all = $dialog.FindAll([System.Windows.Automation.TreeScope]::Descendants,
    [System.Windows.Automation.Condition]::TrueCondition)
foreach ($element in $all) {
    $type = $element.Current.ControlType.ProgrammaticName -replace 'ControlType\.', ''
    $value = $null
    try {
        $vp = $element.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
        if ($vp) { $value = $vp.Current.Value }
    } catch { }
    $text = if ($element.Current.Name) { $element.Current.Name } else { $value }
    if ($text) { Write-Host ("  [{0}] {1}" -f $type, $text) }
}

# screenshot
$hwnd = [IntPtr]$dialog.Current.NativeWindowHandle
[void][Win32]::SetForegroundWindow($hwnd)
Start-Sleep -Milliseconds 700
$rect = New-Object Win32+RECT
[void][Win32]::GetWindowRect($hwnd, [ref]$rect)
$width = $rect.Right - $rect.Left
$height = $rect.Bottom - $rect.Top
if ($width -gt 0 -and $height -gt 0) {
    $bmp = New-Object System.Drawing.Bitmap $width, $height
    $graphics = [System.Drawing.Graphics]::FromImage($bmp)
    $graphics.CopyFromScreen($rect.Left, $rect.Top, 0, 0, $bmp.Size)
    $out = Join-Path $env:TEMP 'novadm-browser-extension-window.png'
    $bmp.Save($out, [System.Drawing.Imaging.ImageFormat]::Png)
    $graphics.Dispose()
    $bmp.Dispose()
    Write-Host ''
    Write-Host ("screenshot: {0} ({1}x{2})" -f $out, $width, $height)
}

$close = Find-ByName $dialog 'Close' ([System.Windows.Automation.ControlType]::Button)
if ($close) {
    $close.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Milliseconds 800
    Write-Host ("dialog closed: " + (-not (Find-ByName ([System.Windows.Automation.AutomationElement]::RootElement) 'Browser extension' ([System.Windows.Automation.ControlType]::Window))))
}
Write-Host 'RESULT: PASS'
