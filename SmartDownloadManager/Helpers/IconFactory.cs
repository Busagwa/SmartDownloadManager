using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NovaDM.Helpers;

/// <summary>Draws the app icon in code so no .ico file is needed (replace later if you like).</summary>
public static class IconFactory
{
    public static BitmapSource Create(int size = 64)
    {
        double s = size;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var background = new LinearGradientBrush(Color.FromRgb(0x3B, 0x82, 0xF6), Color.FromRgb(0x1D, 0x4E, 0xD8), 45);
            dc.DrawRoundedRectangle(background, null, new Rect(0, 0, s, s), s * 0.22, s * 0.22);

            var pen = new Pen(Brushes.White, s * 0.09)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
                LineJoin = PenLineJoin.Round
            };

            var geometry = new StreamGeometry();
            using (var g = geometry.Open())
            {
                g.BeginFigure(new Point(s * 0.5, s * 0.2), false, false);
                g.LineTo(new Point(s * 0.5, s * 0.62), true, true);

                g.BeginFigure(new Point(s * 0.3, s * 0.45), false, false);
                g.LineTo(new Point(s * 0.5, s * 0.65), true, true);
                g.LineTo(new Point(s * 0.7, s * 0.45), true, true);

                g.BeginFigure(new Point(s * 0.25, s * 0.8), false, false);
                g.LineTo(new Point(s * 0.75, s * 0.8), true, true);
            }
            geometry.Freeze();
            dc.DrawGeometry(null, pen, geometry);
        }

        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }
}
