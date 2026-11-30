<#
.SYNOPSIS
    Renders a 1920x1080 store trailer for NovaDM plus its thumbnail.

.DESCRIPTION
    The Microsoft Store accepts an optional trailer: MP4, 1920x1080, with a 1920x1080 PNG thumbnail.
    A trailer is NOT required to publish - it only adds a video block to the product page.

    Frames are drawn at native 1920x1080 with System.Drawing rather than upscaled from screenshots, so
    text stays crisp. ffmpeg (bundled with the app) then concatenates them into an H.264 MP4 with a
    silent AAC track, which is what the Store expects.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File build\Generate-StoreTrailer.ps1
#>
[CmdletBinding()]
param(
    [string] $RepositoryRoot,
    [string] $FfmpegPath,
    [int] $SecondsPerFrame = 4
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

if ([string]::IsNullOrWhiteSpace($RepositoryRoot)) {
    $scriptDirectory = $PSScriptRoot
    if ([string]::IsNullOrWhiteSpace($scriptDirectory)) {
        $scriptDirectory = Split-Path -Parent $MyInvocation.MyCommand.Path
    }
    $RepositoryRoot = Split-Path -Parent $scriptDirectory
}

$artwork = Join-Path $RepositoryRoot 'docs\store\artwork'
$output = Join-Path $RepositoryRoot 'build\dist\store'
$framesDirectory = Join-Path $output 'trailer-frames'
if (-not (Test-Path $output)) { New-Item -ItemType Directory -Path $output -Force | Out-Null }
Remove-Item $framesDirectory -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Path $framesDirectory -Force | Out-Null

$iconPath = Join-Path $artwork 'store-icon-128.png'
if (-not (Test-Path $iconPath)) { throw "Icon missing: $iconPath" }
$icon = [System.Drawing.Image]::FromFile($iconPath)

$width = 1920
$height = 1080

function New-Frame {
    param([string] $Path, [scriptblock] $Draw)

    $bitmap = New-Object System.Drawing.Bitmap($width, $height, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    try {
        $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $graphics.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::ClearTypeGridFit
        $graphics.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic

        # shared backdrop: dark diagonal gradient with a soft blue glow
        $rect = New-Object System.Drawing.Rectangle(0, 0, $width, $height)
        $background = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
            $rect,
            [System.Drawing.Color]::FromArgb(16, 22, 33),
            [System.Drawing.Color]::FromArgb(7, 10, 16),
            35.0)
        $graphics.FillRectangle($background, $rect)
        $background.Dispose()

        $glow = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(38, 59, 130, 246))
        $graphics.FillEllipse($glow, -260, -180, 1100, 1100)
        $graphics.FillEllipse($glow, $width - 620, $height - 420, 900, 900)
        $glow.Dispose()

        & $Draw $graphics
    }
    finally {
        $graphics.Dispose()
        $bitmap.Save($Path, [System.Drawing.Imaging.ImageFormat]::Png)
        $bitmap.Dispose()
    }
}

$titleFont = New-Object System.Drawing.Font('Segoe UI Semibold', 92, [System.Drawing.FontStyle]::Regular, [System.Drawing.GraphicsUnit]::Pixel)
$subFont = New-Object System.Drawing.Font('Segoe UI', 40, [System.Drawing.FontStyle]::Regular, [System.Drawing.GraphicsUnit]::Pixel)
$bulletFont = New-Object System.Drawing.Font('Segoe UI', 38, [System.Drawing.FontStyle]::Regular, [System.Drawing.GraphicsUnit]::Pixel)
$pillFont = New-Object System.Drawing.Font('Segoe UI Semibold', 40, [System.Drawing.FontStyle]::Regular, [System.Drawing.GraphicsUnit]::Pixel)
$white = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(244, 248, 252))
$muted = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(158, 170, 188))
$blue = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(37, 99, 235))

try {
    # 1. title card
    $frame1 = Join-Path $framesDirectory 'frame1.png'
    New-Frame -Path $frame1 -Draw {
        param($g)
        $g.DrawImage($icon, 160, 400, 220, 220)
        $g.DrawString('NovaDM', $titleFont, $white, 430, 400)
        $g.DrawString('Fast, resumable downloads for Windows', $subFont, $muted, 432, 520)
    }

    # 2. the in-page button
    $frame2 = Join-Path $framesDirectory 'frame2.png'
    New-Frame -Path $frame2 -Draw {
        param($g)
        $g.DrawString('Download button over any video', $subFont, $white, 160, 120)

        $playerRect = New-Object System.Drawing.Rectangle(160, 230, 1600, 700)
        $player = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(12, 18, 28))
        $g.FillRectangle($player, $playerRect)
        $player.Dispose()

        $border = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(46, 58, 78), 3)
        $g.DrawRectangle($border, $playerRect)
        $border.Dispose()

        $label = 'Download with NovaDM'
        $textSize = $g.MeasureString($label, $pillFont)
        $pillW = [int]($textSize.Width + 90)
        $pillH = [int]($textSize.Height + 34)
        $pillX = $playerRect.Right - $pillW - 60
        $pillY = $playerRect.Top + 60

        $pillPath = New-Object System.Drawing.Drawing2D.GraphicsPath
        $radius = $pillH
        $pillPath.AddArc($pillX, $pillY, $radius, $radius, 180, 90)
        $pillPath.AddArc($pillX + $pillW - $radius, $pillY, $radius, $radius, 270, 90)
        $pillPath.AddArc($pillX + $pillW - $radius, $pillY + $pillH - $radius, $radius, $radius, 0, 90)
        $pillPath.AddArc($pillX, $pillY + $pillH - $radius, $radius, $radius, 90, 90)
        $pillPath.CloseFigure()
        $g.FillPath($blue, $pillPath)
        $pillPath.Dispose()
        $g.DrawString($label, $pillFont, $white, $pillX + 44, $pillY + 16)
    }

    # 3. what happens next
    $frame3 = Join-Path $framesDirectory 'frame3.png'
    New-Frame -Path $frame3 -Draw {
        param($g)
        $g.DrawString('NovaDM takes over', $titleFont, $white, 160, 200)
        $lines = @(
            'Up to 16 connections per download',
            'Pause, resume, stop without losing data',
            'Video and audio with quality selection',
            'Queue, speed limit and a clean history'
        )
        $y = 400
        foreach ($line in $lines) {
            $dot = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(59, 130, 246))
            $g.FillEllipse($dot, 168, $y + 16, 14, 14)
            $dot.Dispose()
            $g.DrawString($line, $bulletFont, $muted, 210, $y)
            $y += 80
        }
    }

    # 4. closing card
    $frame4 = Join-Path $framesDirectory 'frame4.png'
    New-Frame -Path $frame4 -Draw {
        param($g)
        $g.DrawImage($icon, 810, 330, 300, 300)
        $text = 'NovaDM'
        $size = $g.MeasureString($text, $titleFont)
        $g.DrawString($text, $titleFont, $white, (1920 - $size.Width) / 2, 670)
        $sub = 'Windows 10 and 11  -  free'
        $subSize = $g.MeasureString($sub, $subFont)
        $g.DrawString($sub, $subFont, $muted, (1920 - $subSize.Width) / 2, 800)
    }
}
finally {
    $titleFont.Dispose(); $subFont.Dispose(); $bulletFont.Dispose(); $pillFont.Dispose()
    $white.Dispose(); $muted.Dispose(); $blue.Dispose()
    $icon.Dispose()
}

if ([string]::IsNullOrWhiteSpace($FfmpegPath)) {
    $candidates = @(
        (Join-Path $RepositoryRoot 'SmartDownloadManager\Tools\ffmpeg.exe'),
        (Join-Path $env:LOCALAPPDATA 'Programs\NovaDM\Tools\ffmpeg.exe')
    )
    $FfmpegPath = $candidates | Where-Object { Test-Path $_ } | Select-Object -First 1
}
if (-not $FfmpegPath) { throw 'ffmpeg.exe was not found; pass -FfmpegPath.' }

$listFile = Join-Path $framesDirectory 'frames.txt'
$lines = @()
foreach ($n in 1..4) {
    $lines += ("file '{0}'" -f (Join-Path $framesDirectory ("frame$n.png")).Replace('\', '/'))
    $lines += ("duration {0}" -f $SecondsPerFrame)
}
$lines += ("file '{0}'" -f (Join-Path $framesDirectory 'frame4.png').Replace('\', '/'))
[System.IO.File]::WriteAllLines($listFile, $lines, (New-Object System.Text.UTF8Encoding($false)))

$video = Join-Path $output 'NovaDM-trailer-1920x1080.mp4'
Remove-Item $video -Force -ErrorAction SilentlyContinue

# ffmpeg writes its banner to stderr; with $ErrorActionPreference='Stop' that becomes a terminating
# error in Windows PowerShell. Relax the preference only around the native calls and check the exit code.
$previousPreference = $ErrorActionPreference
$ErrorActionPreference = 'Continue'
& $FfmpegPath -y -f concat -safe 0 -i $listFile -f lavfi -i anullsrc=channel_layout=stereo:sample_rate=48000 `
    -shortest -pix_fmt yuv420p -c:v libx264 -preset medium -crf 20 -r 30 -c:a aac -b:a 128k $video 2>&1 |
    Select-Object -Last 3 | ForEach-Object { "  " + $_ }
$ffmpegExit = $LASTEXITCODE
$ErrorActionPreference = $previousPreference
if ($ffmpegExit -ne 0) { throw "ffmpeg failed with exit code $ffmpegExit." }

$thumbnail = Join-Path $output 'NovaDM-trailer-thumbnail-1920x1080.png'
Copy-Item (Join-Path $framesDirectory 'frame1.png') $thumbnail -Force

Write-Host ''
Write-Host ("  video     : {0}  ({1:N1} MB)" -f $video, ((Get-Item $video).Length / 1MB))
Write-Host ("  thumbnail : {0}" -f $thumbnail)
$ErrorActionPreference = 'Continue'
& $FfmpegPath -i $video 2>&1 | Select-String -Pattern 'Duration|Stream #0:0' | ForEach-Object { "  " + $_.Line.Trim() }
$ErrorActionPreference = 'Stop'
