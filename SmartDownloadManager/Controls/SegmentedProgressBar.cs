using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using NovaDM.Models;

namespace NovaDM.Controls;

/// <summary>Progress bar that draws every download segment (IDM style) and repaints as the item changes.</summary>
public sealed class SegmentedProgressBar : FrameworkElement
{
    public static readonly DependencyProperty ItemProperty = DependencyProperty.Register(
        nameof(Item), typeof(DownloadItem), typeof(SegmentedProgressBar),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnItemChanged));

    public static readonly DependencyProperty FillBrushProperty = RegisterBrush(nameof(FillBrush));
    public static readonly DependencyProperty SuccessBrushProperty = RegisterBrush(nameof(SuccessBrush));
    public static readonly DependencyProperty ErrorBrushProperty = RegisterBrush(nameof(ErrorBrush));
    public static readonly DependencyProperty PausedBrushProperty = RegisterBrush(nameof(PausedBrush));

    private static readonly Brush DefaultFill = Freeze(new SolidColorBrush(Color.FromRgb(0x3B, 0x82, 0xF6)));
    private static readonly Brush DefaultSuccess = Freeze(new SolidColorBrush(Color.FromRgb(0x10, 0xB9, 0x81)));
    private static readonly Brush DefaultError = Freeze(new SolidColorBrush(Color.FromRgb(0xEF, 0x44, 0x44)));
    private static readonly Brush DefaultPaused = Freeze(new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B)));
    private static readonly Brush TrackBrush = Freeze(new SolidColorBrush(Color.FromArgb(70, 128, 128, 128)));
    private static readonly Brush GapBrush = Freeze(new SolidColorBrush(Color.FromArgb(170, 0, 0, 0)));

    private DownloadItem? _attached;
    private int _repaintQueued;

    public SegmentedProgressBar()
    {
        Loaded += (_, _) => Attach();
        Unloaded += (_, _) => Detach();
    }

    public DownloadItem? Item { get => (DownloadItem?)GetValue(ItemProperty); set => SetValue(ItemProperty, value); }
    public Brush? FillBrush { get => (Brush?)GetValue(FillBrushProperty); set => SetValue(FillBrushProperty, value); }
    public Brush? SuccessBrush { get => (Brush?)GetValue(SuccessBrushProperty); set => SetValue(SuccessBrushProperty, value); }
    public Brush? ErrorBrush { get => (Brush?)GetValue(ErrorBrushProperty); set => SetValue(ErrorBrushProperty, value); }
    public Brush? PausedBrush { get => (Brush?)GetValue(PausedBrushProperty); set => SetValue(PausedBrushProperty, value); }

    private static DependencyProperty RegisterBrush(string name) =>
        DependencyProperty.Register(name, typeof(Brush), typeof(SegmentedProgressBar),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private static Brush Freeze(Brush brush)
    {
        brush.Freeze();
        return brush;
    }

    private static void OnItemChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((SegmentedProgressBar)d).Attach();

    private void Attach()
    {
        Detach();
        if (Item is { } item && IsLoaded)
        {
            _attached = item;
            item.PropertyChanged += OnItemPropertyChanged;
        }
        InvalidateVisual();
    }

    private void Detach()
    {
        if (_attached is null) return;
        _attached.PropertyChanged -= OnItemPropertyChanged;
        _attached = null;
    }

    // Raised on worker threads: marshal to the UI thread and coalesce bursts into one repaint.
    private void OnItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (Interlocked.Exchange(ref _repaintQueued, 1) != 0) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(() =>
        {
            Interlocked.Exchange(ref _repaintQueued, 0);
            InvalidateVisual();
        }));
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 1 || h < 1) return;

        double radius = Math.Min(4, h / 2);
        var bounds = new Rect(0, 0, w, h);
        dc.DrawRoundedRectangle(TrackBrush, null, bounds, radius, radius);

        var item = Item;
        if (item is null) return;

        Brush fill = item.Status switch
        {
            DownloadStatus.Completed => SuccessBrush ?? DefaultSuccess,
            DownloadStatus.Error => ErrorBrush ?? DefaultError,
            DownloadStatus.Paused or DownloadStatus.Stopped => PausedBrush ?? DefaultPaused,
            _ => FillBrush ?? DefaultFill
        };

        dc.PushClip(new RectangleGeometry(bounds, radius, radius));
        try
        {
            var segments = item.Segments.ToArray();
            long total = item.TotalBytes;

            if (item.Status == DownloadStatus.Completed)
            {
                dc.DrawRectangle(fill, null, bounds);
            }
            else if (segments.Length > 1 && total > 0)
            {
                foreach (var seg in segments)
                {
                    double x = seg.StartByte * w / total;
                    double segmentWidth = seg.Length * w / total;
                    double filled = segmentWidth * seg.Progress;
                    if (filled > 0.5) dc.DrawRectangle(fill, null, new Rect(x, 0, filled, h));
                    if (seg.Index > 0) dc.DrawRectangle(GapBrush, null, new Rect(x - 0.75, 0, 1.5, h));
                }
            }
            else
            {
                double percent = item.ProgressPercent;
                if (percent > 0) dc.DrawRectangle(fill, null, new Rect(0, 0, w * percent / 100.0, h));
            }
        }
        finally
        {
            dc.Pop();
        }
    }
}