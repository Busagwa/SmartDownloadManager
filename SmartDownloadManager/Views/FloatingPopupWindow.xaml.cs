using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using NovaDM.Services;

namespace NovaDM.Views;

/// <summary>Small always-on-top toast with a one-click download. Never steals focus.</summary>
public partial class FloatingPopupWindow : Window
{
    private readonly DispatcherTimer _autoClose = new() { Interval = TimeSpan.FromSeconds(12) };
    private bool _closing;
    private bool _closed;
    private bool _locked; // busy or showing a result: do not auto-restart the timer on mouse leave

    public event EventHandler? DownloadClicked;
    public event EventHandler? OptionsClicked;

    public FloatingPopupWindow(string headline, string subtitle, string? meta, string glyph)
    {
        InitializeComponent();

        HeadlineText.Text = headline;
        SubtitleText.Text = subtitle;
        MetaText.Text = meta ?? "";
        MetaText.Visibility = string.IsNullOrWhiteSpace(meta) ? Visibility.Collapsed : Visibility.Visible;
        GlyphText.Text = glyph;

        ApplyTheme();

        _autoClose.Tick += (_, _) =>
        {
            _autoClose.Stop();
            CloseAnimated();
        };
        Loaded += OnLoaded;
        Closed += (_, _) => { _closed = true; _autoClose.Stop(); };
    }

    // ------------------------------------------------------------ public state changes
    public void SetBusy(string text)
    {
        _locked = true;
        _autoClose.Stop();
        DownloadButton.Content = text;
        DownloadButton.IsEnabled = false;
        OptionsButton.IsEnabled = false;
    }

    public void ShowSuccess(string text)
    {
        if (_closed) return;
        _locked = true;
        ButtonPanel.Visibility = Visibility.Collapsed;
        ShowStatus(text, error: false);
        RestartTimer(TimeSpan.FromSeconds(1.4));
    }

    public void ShowError(string text)
    {
        if (_closed) return;
        _locked = false;
        DownloadButton.Content = "Download";
        DownloadButton.IsEnabled = true;
        OptionsButton.IsEnabled = true;
        ShowStatus(text, error: true);
        RestartTimer(TimeSpan.FromSeconds(8));
    }

    public void CloseAnimated()
    {
        if (_closing || _closed) return;
        _closing = true;
        _autoClose.Stop();

        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(150));
        fade.Completed += (_, _) =>
        {
            if (!_closed) Close();
        };
        BeginAnimation(OpacityProperty, fade);
    }

    // ------------------------------------------------------------ internals
    private void ApplyTheme()
    {
        // The window is transparent, so use opaque colours instead of the semi-transparent theme card brushes.
        bool dark = ThemeService.IsDark;
        Card.Background = Frozen(dark ? Color.FromRgb(0x2B, 0x2B, 0x2B) : Color.FromRgb(0xFB, 0xFB, 0xFB));
        Card.BorderBrush = Frozen(dark ? Color.FromRgb(0x45, 0x45, 0x45) : Color.FromRgb(0xD6, 0xD6, 0xD6));
        TextElement.SetForeground(Card, Frozen(dark ? Color.FromRgb(0xF3, 0xF3, 0xF3) : Color.FromRgb(0x1A, 0x1A, 0x1A)));
    }

    private static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private void ShowStatus(string text, bool error)
    {
        StatusText.Text = text;
        StatusText.Foreground = error ? Brushes.IndianRed : Frozen(Color.FromRgb(0x10, 0xB9, 0x81));
        StatusText.Visibility = Visibility.Visible;
    }

    private void RestartTimer(TimeSpan interval)
    {
        _autoClose.Stop();
        _autoClose.Interval = interval;
        _autoClose.Start();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        var area = SystemParameters.WorkArea;
        double left = area.Right - ActualWidth;
        double top = area.Bottom - ActualHeight;
        Left = left;
        Top = top + 24;
        Opacity = 0;

        var fadeIn = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180));
        fadeIn.Completed += (_, _) =>
        {
            BeginAnimation(OpacityProperty, null);
            Opacity = 1;
        };
        BeginAnimation(OpacityProperty, fadeIn);

        var slide = new DoubleAnimation(top + 24, top, TimeSpan.FromMilliseconds(220))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        slide.Completed += (_, _) =>
        {
            BeginAnimation(TopProperty, null);
            Top = top;
        };
        BeginAnimation(TopProperty, slide);

        RestartTimer(TimeSpan.FromSeconds(12));
    }

    // ------------------------------------------------------------ events
    private void Card_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_closing) _autoClose.Stop(); // do not vanish while the mouse is over it
    }

    private void Card_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_closing && !_locked) RestartTimer(TimeSpan.FromSeconds(5));
    }

    private void Download_Click(object sender, RoutedEventArgs e) => DownloadClicked?.Invoke(this, EventArgs.Empty);

    private void Options_Click(object sender, RoutedEventArgs e) => OptionsClicked?.Invoke(this, EventArgs.Empty);

    private void Close_Click(object sender, RoutedEventArgs e) => CloseAnimated();
}
