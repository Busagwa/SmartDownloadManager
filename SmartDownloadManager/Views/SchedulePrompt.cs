using System.Windows;
using System.Windows.Controls;

namespace NovaDM.Views;

/// <summary>
/// Picks a start time for a download. Code-built for the same reason as the sign-in prompt: one short form, no
/// value from XAML.
/// </summary>
public sealed class SchedulePrompt : Window
{
    private readonly DatePicker _date = new() { Margin = new Thickness(0, 4, 0, 10) };
    private readonly TextBox _time = new() { Margin = new Thickness(0, 4, 0, 0), Text = "01:00" };

    private SchedulePrompt(DateTimeOffset suggested)
    {
        Title = "Schedule download";
        Width = 380;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _date.SelectedDate = suggested.LocalDateTime.Date;
        _time.Text = suggested.LocalDateTime.ToString("HH:mm");

        var panel = new StackPanel { Margin = new Thickness(20) };

        panel.Children.Add(new TextBlock
        {
            Text = "Start this download at:",
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 8)
        });

        panel.Children.Add(new TextBlock { Text = "Date" });
        panel.Children.Add(_date);

        panel.Children.Add(new TextBlock { Text = "Time (24-hour, HH:mm)" });
        panel.Children.Add(_time);

        panel.Children.Add(new TextBlock
        {
            Text = "If a download window is set in Settings, the download starts at the first moment inside it.",
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.7,
            Margin = new Thickness(0, 10, 0, 0)
        });

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 18, 0, 0)
        };

        var cancel = new Button { Content = "Cancel", MinWidth = 90, Margin = new Thickness(0, 0, 8, 0), IsCancel = true };
        cancel.Click += (_, _) => DialogResult = false;

        var ok = new Button { Content = "Schedule", MinWidth = 90, IsDefault = true };
        ok.Click += (_, _) => DialogResult = true;

        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);
        panel.Children.Add(buttons);

        Content = panel;
    }

    /// <summary>Shows the picker. Returns false when cancelled or the entry cannot be understood.</summary>
    public static bool TryAsk(Window owner, DateTimeOffset suggested, out DateTimeOffset when)
    {
        var prompt = new SchedulePrompt(suggested) { Owner = owner };
        if (prompt.ShowDialog() != true)
        {
            when = default;
            return false;
        }

        if (prompt._date.SelectedDate is not { } date ||
            !TimeSpan.TryParse(prompt._time.Text.Trim(), System.Globalization.CultureInfo.CurrentCulture, out var time) ||
            time < TimeSpan.Zero || time >= TimeSpan.FromDays(1))
        {
            System.Windows.MessageBox.Show(owner, "Enter a time such as 01:30.", "Schedule",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            when = default;
            return false;
        }

        var local = new DateTimeOffset(date.Date + time, TimeZoneInfo.Local.GetUtcOffset(date.Date + time));
        when = local;
        return true;
    }
}
