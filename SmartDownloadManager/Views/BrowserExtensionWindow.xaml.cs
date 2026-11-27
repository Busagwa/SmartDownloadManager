using NovaDM.Helpers;
using System.Windows;
using System.Windows.Controls;

namespace NovaDM.Views;

/// <summary>
/// Shows the user exactly what to click to load the bundled browser extension, and lets them open or
/// copy the folder instead of hunting for it. Also reports whether the native messaging host is
/// registered, which is the other half of "the button does not appear".
/// </summary>
public partial class BrowserExtensionWindow : Wpf.Ui.Controls.FluentWindow
{
    private readonly string? _chromiumPath;
    private readonly string? _firefoxPath;

    public BrowserExtensionWindow()
    {
        InitializeComponent();

        _chromiumPath = BrowserExtensionHelper.GetChromiumPath();
        _firefoxPath = BrowserExtensionHelper.GetFirefoxPath();

        if (_chromiumPath is null)
        {
            ChromiumPathBox.Text = "not found";
            MissingText.Visibility = Visibility.Visible;
        }
        else
        {
            ChromiumPathBox.Text = _chromiumPath;
        }

        Loaded += async (_, _) => await RefreshStatusAsync();
    }

    private async Task RefreshStatusAsync()
    {
        try
        {
            IReadOnlyList<BrowserExtensionHelper.BrowserRegistration> registrations =
                await BrowserExtensionHelper.ReadRegistrationAsync(CancellationToken.None);

            if (registrations.Count == 0)
            {
                StatusText.Text = "The native host is not installed next to NovaDM, so the browser cannot reach it. "
                                + "Install the NovaDM package (not a development build) to register it.";
                return;
            }

            StatusText.Text = string.Join("   -   ", registrations.Select(r => $"{r.Browser}: {r.State}"))
                            + "   (Registered is what you want; run 'NovaDM.NativeHost.exe --register' from the NativeHost folder to repair)";
        }
        catch (Exception ex)
        {
            StatusText.Text = "Could not read the registration: " + ex.Message;
        }
    }

    private void CopyChromium_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_chromiumPath)) return;

        try
        {
            Clipboard.SetText(_chromiumPath);
            StatusText.Text = "Path copied to the clipboard: " + _chromiumPath;
        }
        catch (Exception)
        {
            // The clipboard is occasionally locked by another app; the path is visible and selectable anyway.
        }
    }

    private void OpenChromium_Click(object sender, RoutedEventArgs e)
        => BrowserExtensionHelper.OpenFolder(_chromiumPath);

    private void OpenFirefox_Click(object sender, RoutedEventArgs e)
        => BrowserExtensionHelper.OpenFolder(_firefoxPath);

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
