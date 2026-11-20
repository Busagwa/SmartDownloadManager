using System.Windows.Controls;
using Hardcodet.Wpf.TaskbarNotification;
using NovaDM.Helpers;

namespace NovaDM.Services;

public sealed class TrayService : IDisposable
{
    private readonly TaskbarIcon _icon;
    private readonly MenuItem _monitorItem;

    public event EventHandler? ShowRequested;
    public event EventHandler? AddUrlRequested;
    public event EventHandler? PauseAllRequested;
    public event EventHandler? ExitRequested;

    /// <summary>Raised when the user ticks or unticks "Monitor clipboard" in the tray menu.</summary>
    public event EventHandler<bool>? MonitorClipboardChanged;

    public TrayService()
    {
        _monitorItem = new MenuItem { Header = "Monitor clipboard", IsCheckable = true };
        _monitorItem.Click += (_, _) => MonitorClipboardChanged?.Invoke(this, _monitorItem.IsChecked);

        var menu = new ContextMenu();
        menu.Items.Add(CreateItem("Open NovaDM", () => ShowRequested?.Invoke(this, EventArgs.Empty)));
        menu.Items.Add(CreateItem("Add URL...", () => AddUrlRequested?.Invoke(this, EventArgs.Empty)));
        menu.Items.Add(CreateItem("Pause all", () => PauseAllRequested?.Invoke(this, EventArgs.Empty)));
        menu.Items.Add(new Separator());
        menu.Items.Add(_monitorItem);
        menu.Items.Add(new Separator());
        menu.Items.Add(CreateItem("Exit", () => ExitRequested?.Invoke(this, EventArgs.Empty)));

        _icon = new TaskbarIcon
        {
            ToolTipText = "NovaDM",
            IconSource = IconFactory.Create(32),
            ContextMenu = menu,
            MenuActivation = PopupActivationMode.RightClick
        };
        _icon.TrayMouseDoubleClick += (_, _) => ShowRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Updates the tick without raising MonitorClipboardChanged.</summary>
    public void SetMonitorChecked(bool isChecked) => _monitorItem.IsChecked = isChecked;

    public void SetTooltip(string text) => _icon.ToolTipText = text.Length > 120 ? text[..120] : text;

    public void ShowBalloon(string title, string message) =>
        _icon.ShowBalloonTip(title, message, BalloonIcon.Info);

    public void Dispose() => _icon.Dispose();

    private static MenuItem CreateItem(string header, Action action)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) => action();
        return item;
    }
}