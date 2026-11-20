using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace NovaDM.Services;

/// <summary>Listens for clipboard changes with AddClipboardFormatListener (event driven, no polling). Create and use on the UI thread.</summary>
public sealed class ClipboardMonitor : IDisposable
{
    private const int WM_CLIPBOARDUPDATE = 0x031D;
    private static readonly IntPtr HwndMessage = new(-3);

    private HwndSource? _source;
    private long _lastTick;

    /// <summary>Raised on the UI thread with the clipboard text after each change.</summary>
    public event Action<string>? TextCopied;

    public bool IsRunning => _source is not null;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool AddClipboardFormatListener(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RemoveClipboardFormatListener(IntPtr hwnd);

    public void Start()
    {
        if (_source is not null) return;

        var parameters = new HwndSourceParameters("NovaDM.ClipboardListener")
        {
            ParentWindow = HwndMessage, // message-only window: invisible, no taskbar entry
            Width = 0,
            Height = 0
        };
        _source = new HwndSource(parameters);
        _source.AddHook(WndProc);
        AddClipboardFormatListener(_source.Handle);
    }

    public void Stop()
    {
        if (_source is null) return;
        try { RemoveClipboardFormatListener(_source.Handle); } catch { }
        _source.RemoveHook(WndProc);
        _source.Dispose();
        _source = null;
    }

    public void Dispose() => Stop();

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_CLIPBOARDUPDATE) OnClipboardUpdate();
        return IntPtr.Zero;
    }

    private async void OnClipboardUpdate()
    {
        long now = Environment.TickCount64;
        if (now - _lastTick < 250) return; // one copy can raise several updates
        _lastTick = now;

        string? text = await ReadTextAsync();
        if (!string.IsNullOrWhiteSpace(text))
        {
            try { TextCopied?.Invoke(text); } catch { }
        }
    }

    /// <summary>The clipboard is often locked for a moment by the app that just copied, so retry briefly.</summary>
    private static async Task<string?> ReadTextAsync()
    {
        for (int attempt = 0; attempt < 6; attempt++)
        {
            try
            {
                return Clipboard.ContainsText() ? Clipboard.GetText() : null;
            }
            catch (ExternalException)
            {
                await Task.Delay(40);
            }
        }
        return null;
    }
}