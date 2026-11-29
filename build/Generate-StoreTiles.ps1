<#
.SYNOPSIS
    Draws the store promotional tiles that Edge and Chrome ask for.

.DESCRIPTION
    The listing forms require artwork that is not part of the extension package:

      Extension logo   300 x 300   docs/store/artwork/store-logo-300.png   (separate script)
      Small tile       440 x 280   docs/store/artwork/tile-small-440x280.png
      Large tile      1400 x 560   docs/store/artwork/tile-large-1400x560.png

    Same visual language as the app icon and the extension icons (dark panel, blue accent, the
    download glyph), so a store page looks like one product instead of three unrelated images.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File build\Generate-StoreTiles.ps1
#>
[CmdletBinding()]
param(
    [string] $RepositoryRoot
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
if (-not (Test-Path $artwork)) { New-Item -ItemType Directory -Path $artwork -Force | Out-Null }

$iconPath = Join-Path $artwork 'store-icon-128.png'
if (-not (Test-Path $iconPath)) { throw "The icon is missing: $iconPath (run build\Generate-ExtensionIcons.ps1 first)" }
$icon = [System.Drawing.Image]::FromFile($iconPath)

function New-StoreTile {
    param(
        [string] $Path,
        [int] $Width,
        [int] $Height,
        [int] $IconSize,
        [float] $TitleSize,
        [float] $SubtitleSize,
        [float] $Margin,
        [string] $Title,
        [string] $Subtitle,
        [string] $Pill
    )

    $bitmap = New-Object System.Drawing.Bitmap($Width, $Height, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    try {
        $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $graphics.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::ClearTypeGridFit
        $graphics.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality

        $rect = New-Object System.Drawing.Rectangle(0, 0, $Width, $Height)
        $background = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
            $rect,
            [System.Drawing.Color]::FromArgb(19, 26, 38),
            [System.Drawing.Color]::FromArgb(9, 12, 18),
            30.0)
        $graphics.FillRectangle($background, $rect)

        # soft blue glow behind the icon so the tile does not look flat
        $glowSize = [int]($IconSize * 2.6)
        $glowBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(46, 59, 130, 246))
        $graphics.FillEllipse($glowBrush, [int]($Margin - $glowSize / 3), [int](($Height - $glowSize) / 2), $glowSize, $glowSize)

        $graphics.DrawImage($icon, [int]$Margin, [int](($Height - $IconSize) / 2), $IconSize, $IconSize)

        $textLeft = [float]($Margin + $IconSize + $Margin * 0.6)
        $titleFont = New-Object System.Drawing.Font('Segoe UI Semibold', $TitleSize, [System.Drawing.FontStyle]::Regular, [System.Drawing.GraphicsUnit]::Pixel)
        $subtitleFont = New-Object System.Drawing.Font('Segoe UI', $SubtitleSize, [System.Drawing.FontStyle]::Regular, [System.Drawing.GraphicsUnit]::Pixel)
        $titleBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(240, 246, 252))
        $subtitleBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(154, 166, 184))
        try {
            $titleSizeF = $graphics.MeasureString($Title, $titleFont)
            $subtitleSizeF = $graphics.MeasureString($Subtitle, $subtitleFont)
            $blockHeight = $titleSizeF.Height + $SubtitleSize * 0.5 + $subtitleSizeF.Height
            $top = ($Height - $blockHeight) / 2

            $graphics.DrawString($Title, $titleFont, $titleBrush, $textLeft, $top)
            $graphics.DrawString($Subtitle, $subtitleFont, $subtitleBrush, $textLeft, $top + $titleSizeF.Height + $SubtitleSize * 0.5)

            if ($Pill) {
                $pillFont = New-Object System.Drawing.Font('Segoe UI Semibold', [float]($SubtitleSize * 1.05), [System.Drawing.FontStyle]::Regular, [System.Drawing.GraphicsUnit]::Pixel)
                $pillText = $graphics.MeasureString($Pill, $pillFont)
                $pillWidth = [int]($pillText.Width + $SubtitleSize * 2.2)
                $pillHeight = [int]($pillText.Height + $SubtitleSize * 1.1)
                $pillX = [int]($Width - $Margin - $pillWidth)
                $pillY = [int](($Height - $pillHeight) / 2)

                $pillPath = New-Object System.Drawing.Drawing2D.GraphicsPath
                $radius = $pillHeight / 2
                $pillPath.AddArc($pillX, $pillY, $radius, $radius, 180, 90)
                $pillPath.AddArc($pillX + $pillWidth - $radius, $pillY, $radius, $radius, 270, 90)
                $pillPath.AddArc($pillX + $pillWidth - $radius, $pillY + $pillHeight - $radius, $radius, $radius, 0, 90)
                $pillPath.AddArc($pillX, $pillY + $pillHeight - $radius, $radius, $radius, 90, 90)
                $pillPath.CloseFigure()

                $pillBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(37, 99, 235))
                $graphics.FillPath($pillBrush, $pillPath)
                $graphics.DrawString($Pill, $pillFont, $titleBrush, $pillX + $SubtitleSize * 1.1, $pillY + $SubtitleSize * 0.55)

                $pillBrush.Dispose(); $pillPath.Dispose(); $pillFont.Dispose()
            }
        }
        finally {
            $titleFont.Dispose(); $subtitleFont.Dispose(); $titleBrush.Dispose(); $subtitleBrush.Dispose()
        }
    }
    finally {
        $graphics.Dispose()
        $bitmap.Save($Path, [System.Drawing.Imaging.ImageFormat]::Png)
        $bitmap.Dispose()
        Write-Host ("  {0}  ({1}x{2}, {3:N0} bytes)" -f (Split-Path $Path -Leaf), $Width, $Height, (Get-Item $Path).Length)
    }
}

Write-Host 'Drawing store tiles'
New-StoreTile -Path (Join-Path $artwork 'tile-small-440x280.png') -Width 440 -Height 280 `
    -IconSize 68 -TitleSize 30 -SubtitleSize 14 -Margin 26 `
    -Title 'NovaDM' -Subtitle 'Download with NovaDM'

New-StoreTile -Path (Join-Path $artwork 'tile-large-1400x560.png') -Width 1400 -Height 560 `
    -IconSize 150 -TitleSize 62 -SubtitleSize 26 -Margin 76 `
    -Title 'NovaDM' -Subtitle 'Send videos and downloads to your PC' -Pill 'Download with NovaDM'

# Opera's add-on control panel asks for exactly 300x188 for its optional promotional slot.
New-StoreTile -Path (Join-Path $artwork 'tile-opera-300x188.png') -Width 300 -Height 188 `
    -IconSize 46 -TitleSize 22 -SubtitleSize 11 -Margin 16 `
    -Title 'NovaDM' -Subtitle 'Download with NovaDM'

$icon.Dispose()
Write-Host ("Output: {0}" -f $artwork)
