<#
.SYNOPSIS
    Renders the NovaDM extension icons as PNG files.

.DESCRIPTION
    Chrome and Edge ignore SVG in `icons` and `action.default_icon`: the extension then shows a
    letter placeholder instead of the artwork, which is why NovaDM was the only unnamed-looking
    entry in chrome://extensions. PNG is the only format that renders everywhere, so this script
    draws the same artwork as Helpers/IconFactory.cs and build\Generate-Icon.ps1 (rounded blue
    square, 45 degree gradient #3B82F6 -> #1D4ED8, white download arrow over a tray line) at the
    four sizes the manifests reference.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File build\Generate-ExtensionIcons.ps1
#>
[CmdletBinding()]
param(
    [string] $RepositoryRoot
)

$ErrorActionPreference = 'Stop'

if ([string]::IsNullOrWhiteSpace($RepositoryRoot)) {
    $scriptDirectory = $PSScriptRoot
    if ([string]::IsNullOrWhiteSpace($scriptDirectory)) {
        $scriptDirectory = Split-Path -Parent $MyInvocation.MyCommand.Path
    }
    $RepositoryRoot = Split-Path -Parent $scriptDirectory
}

Add-Type -AssemblyName System.Drawing

Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @'
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

public static class NovaDmExtensionIcons
{
    public static void Generate(string directory, int size)
    {
        using (Bitmap bitmap = Draw(size))
        {
            bitmap.Save(Path.Combine(directory, "icon" + size + ".png"), ImageFormat.Png);
        }
    }

    private static GraphicsPath RoundedRectangle(RectangleF bounds, float radius)
    {
        float diameter = radius * 2f;
        GraphicsPath path = new GraphicsPath();
        path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180f, 90f);
        path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270f, 90f);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0f, 90f);
        path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90f, 90f);
        path.CloseFigure();
        return path;
    }

    private static Bitmap Draw(int size)
    {
        float s = size;
        Bitmap bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (Graphics graphics = Graphics.FromImage(bitmap))
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            graphics.Clear(Color.Transparent);

            RectangleF bounds = new RectangleF(0f, 0f, s, s);
            using (GraphicsPath background = RoundedRectangle(bounds, s * 0.22f))
            using (LinearGradientBrush brush = new LinearGradientBrush(
                       bounds,
                       Color.FromArgb(0x3B, 0x82, 0xF6),
                       Color.FromArgb(0x1D, 0x4E, 0xD8),
                       45f))
            {
                graphics.FillPath(brush, background);
            }

            // A 16 px tile leaves almost no room for the 9% stroke used at larger sizes, so the
            // smallest icon gets a slightly heavier line and a tighter arrow.
            float weight = Math.Max(1.6f, s * 0.11f);
            using (Pen pen = new Pen(Color.White, weight))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;

                graphics.DrawLine(pen, s * 0.5f, s * 0.18f, s * 0.5f, s * 0.60f);
                graphics.DrawLines(pen, new PointF[]
                {
                    new PointF(s * 0.28f, s * 0.43f),
                    new PointF(s * 0.50f, s * 0.66f),
                    new PointF(s * 0.72f, s * 0.43f)
                });
                graphics.DrawLine(pen, s * 0.24f, s * 0.80f, s * 0.76f, s * 0.80f);
            }
        }

        return bitmap;
    }
}
'@

$targets = @(
    (Join-Path $RepositoryRoot 'BrowserExtension\Chromium\icons'),
    (Join-Path $RepositoryRoot 'BrowserExtension\Firefox\icons')
)

foreach ($directory in $targets) {
    if (-not (Test-Path $directory)) { throw "Icon directory not found: $directory" }

    foreach ($size in @(16, 32, 48, 128)) {
        [NovaDmExtensionIcons]::Generate($directory, $size)
    }

    # The SVG stubs were never rendered by Chrome or Edge; keeping them only invites reuse.
    Get-ChildItem $directory -Filter '*.svg' -ErrorAction SilentlyContinue | Remove-Item -Force

    $written = Get-ChildItem $directory -Filter '*.png' | Sort-Object Name |
               ForEach-Object { "{0} ({1} bytes)" -f $_.Name, $_.Length }
    Write-Host ("{0}: {1}" -f $directory, ($written -join ', '))
}

Write-Host 'Extension icons written.'
