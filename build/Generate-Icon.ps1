<#
.SYNOPSIS
    Generates SmartDownloadManager/Assets/NovaDM.ico from the same geometry that
    Helpers/IconFactory.cs draws at runtime, so the installed executable, the
    shortcuts and the window all share one icon.

.DESCRIPTION
    Writes an uncompressed 32bpp .ico (BMP entries, not PNG) because Inno Setup's
    icon parser is happiest with plain DIB frames, and Windows renders DIB entries
    at any size.

    The artwork is deliberately a port of IconFactory.Create:
      - rounded rectangle, 45 degree gradient #3B82F6 -> #1D4ED8, corner radius 22% of the size
      - white stroke of 9% of the size with round caps and joins
      - a downward arrow above a tray line

    Run from the repository root:  powershell -ExecutionPolicy Bypass -File build\Generate-Icon.ps1
#>
[CmdletBinding()]
param(
    [string] $OutputPath
)

$ErrorActionPreference = 'Stop'

# $PSScriptRoot is not populated yet when a param default is evaluated on Windows PowerShell 5.1,
# so resolve the default here instead.
if ([string]::IsNullOrWhiteSpace($OutputPath)) {
    $scriptDirectory = $PSScriptRoot
    if ([string]::IsNullOrWhiteSpace($scriptDirectory)) {
        $scriptDirectory = Split-Path -Parent $MyInvocation.MyCommand.Path
    }
    $OutputPath = Join-Path (Join-Path $scriptDirectory '..\SmartDownloadManager\Assets') 'NovaDM.ico'
}

Add-Type -AssemblyName System.Drawing

Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @'
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

public static class NovaDmIconGenerator
{
    public static void Generate(string path, int[] sizes)
    {
        Bitmap[] bitmaps = new Bitmap[sizes.Length];
        byte[][] images = new byte[sizes.Length][];
        try
        {
            for (int i = 0; i < sizes.Length; i++)
            {
                bitmaps[i] = Draw(sizes[i]);
                images[i] = ToDib(bitmaps[i]);
            }

            string directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                Directory.CreateDirectory(directory);

            using (FileStream stream = new FileStream(path, FileMode.Create, FileAccess.Write))
            using (BinaryWriter writer = new BinaryWriter(stream))
            {
                writer.Write((short)0);              // reserved
                writer.Write((short)1);              // type: icon
                writer.Write((short)sizes.Length);   // image count

                int offset = 6 + (16 * sizes.Length);
                for (int i = 0; i < sizes.Length; i++)
                {
                    int size = sizes[i];
                    writer.Write((byte)(size >= 256 ? 0 : size));  // width  (0 means 256)
                    writer.Write((byte)(size >= 256 ? 0 : size));  // height (0 means 256)
                    writer.Write((byte)0);                          // palette count
                    writer.Write((byte)0);                          // reserved
                    writer.Write((short)1);                         // planes
                    writer.Write((short)32);                        // bits per pixel
                    writer.Write(images[i].Length);
                    writer.Write(offset);
                    offset += images[i].Length;
                }

                for (int i = 0; i < sizes.Length; i++)
                    writer.Write(images[i]);
            }
        }
        finally
        {
            for (int i = 0; i < bitmaps.Length; i++)
                if (bitmaps[i] != null) bitmaps[i].Dispose();
        }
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

            float weight = Math.Max(1.1f, s * 0.09f);
            using (Pen pen = new Pen(Color.White, weight))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;

                // shaft
                graphics.DrawLine(pen, s * 0.5f, s * 0.20f, s * 0.5f, s * 0.62f);
                // head
                graphics.DrawLines(pen, new PointF[]
                {
                    new PointF(s * 0.30f, s * 0.45f),
                    new PointF(s * 0.50f, s * 0.65f),
                    new PointF(s * 0.70f, s * 0.45f)
                });
                // tray
                graphics.DrawLine(pen, s * 0.25f, s * 0.80f, s * 0.75f, s * 0.80f);
            }
        }

        return bitmap;
    }

    private static GraphicsPath RoundedRectangle(RectangleF bounds, float radius)
    {
        float diameter = radius * 2f;
        GraphicsPath path = new GraphicsPath();
        path.AddArc(bounds.X, bounds.Y, diameter, diameter, 180f, 90f);
        path.AddArc(bounds.Right - diameter, bounds.Y, diameter, diameter, 270f, 90f);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0f, 90f);
        path.AddArc(bounds.X, bounds.Bottom - diameter, diameter, diameter, 90f, 90f);
        path.CloseFigure();
        return path;
    }

    /// <summary>Converts a 32bpp bitmap into an ICO DIB frame: BITMAPINFOHEADER, bottom-up BGRA, AND mask.</summary>
    private static byte[] ToDib(Bitmap bitmap)
    {
        int size = bitmap.Width;
        byte[] pixels = new byte[size * size * 4];

        BitmapData data = bitmap.LockBits(
            new Rectangle(0, 0, size, size),
            ImageLockMode.ReadOnly,
            PixelFormat.Format32bppArgb);
        try
        {
            for (int y = 0; y < size; y++)
            {
                IntPtr source = new IntPtr(data.Scan0.ToInt64() + (long)(size - 1 - y) * data.Stride);
                Marshal.Copy(source, pixels, y * size * 4, size * 4);
            }
        }
        finally
        {
            bitmap.UnlockBits(data);
        }

        using (MemoryStream stream = new MemoryStream())
        using (BinaryWriter writer = new BinaryWriter(stream))
        {
            writer.Write(40);              // biSize
            writer.Write(size);            // biWidth
            writer.Write(size * 2);        // biHeight (XOR image + AND mask)
            writer.Write((short)1);        // biPlanes
            writer.Write((short)32);       // biBitCount
            writer.Write(0);               // biCompression = BI_RGB
            writer.Write(size * size * 4); // biSizeImage
            writer.Write(0);               // biXPelsPerMeter
            writer.Write(0);               // biYPelsPerMeter
            writer.Write(0);               // biClrUsed
            writer.Write(0);               // biClrImportant
            writer.Write(pixels);

            // AND mask: 1bpp, rows padded to 4 bytes. Zero means "use the alpha channel".
            int maskStride = ((size + 31) / 32) * 4;
            writer.Write(new byte[maskStride * size]);
            writer.Flush();
            return stream.ToArray();
        }
    }
}
'@

$sizes = @(16, 24, 32, 48, 64, 128, 256)
[NovaDmIconGenerator]::Generate($OutputPath, $sizes)

$file = Get-Item $OutputPath
Write-Host ("Wrote {0} ({1:N0} bytes) with sizes: {2}" -f $file.FullName, $file.Length, ($sizes -join ', '))

# Read it back the way the shell would, to prove the container is well formed.
$icon = New-Object System.Drawing.Icon($OutputPath)
Write-Host ("Readback OK: default {0}x{1}" -f $icon.Width, $icon.Height)
$icon.Dispose()

$frameCount = [System.IO.File]::ReadAllBytes($OutputPath)[4] + ([System.IO.File]::ReadAllBytes($OutputPath)[5] * 256)
Write-Host ("Frames in container: {0}" -f $frameCount)
