using System.Windows;
using System.Windows.Controls;

namespace NovaDM.Views;

/// <summary>
/// Asks for a site sign-in. Built in code rather than XAML because it is one short form and the XAML pipeline
/// adds nothing here.
///
/// The password is handed straight to <c>SessionCredentials</c> and never persisted - the same rule the proxy
/// password follows.
/// </summary>
public sealed class CredentialsPrompt : Window
{
    private readonly TextBox _user = new() { Margin = new Thickness(0, 4, 0, 10) };
    private readonly PasswordBox _password = new() { Margin = new Thickness(0, 4, 0, 0) };

    private CredentialsPrompt(string host)
    {
        Title = "Sign in";
        Width = 420;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var panel = new StackPanel { Margin = new Thickness(20) };

        panel.Children.Add(new TextBlock
        {
            Text = $"\"{host}\" asked for a user name and password.",
            TextWrapping = TextWrapping.Wrap,
            FontWeight = FontWeights.SemiBold
        });

        panel.Children.Add(new TextBlock
        {
            Text = "They are kept for this session only and are never written to disk.",
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.75,
            Margin = new Thickness(0, 6, 0, 14)
        });

        panel.Children.Add(new TextBlock { Text = "User name" });
        panel.Children.Add(_user);

        panel.Children.Add(new TextBlock { Text = "Password" });
        panel.Children.Add(_password);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 18, 0, 0)
        };

        var cancel = new Button { Content = "Cancel", MinWidth = 90, Margin = new Thickness(0, 0, 8, 0), IsCancel = true };
        cancel.Click += (_, _) => DialogResult = false;

        var ok = new Button { Content = "Sign in", MinWidth = 90, IsDefault = true };
        ok.Click += (_, _) => DialogResult = true;

        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);
        panel.Children.Add(buttons);

        Content = panel;
        Loaded += (_, _) => _user.Focus();
    }

    public string UserName => _user.Text.Trim();

    public string Password => _password.Password;

    /// <summary>Shows the prompt; returns false when the user cancelled.</summary>
    public static bool TryAsk(Window owner, string host, out string userName, out string password)
    {
        var prompt = new CredentialsPrompt(host) { Owner = owner };
        bool accepted = prompt.ShowDialog() == true;
        userName = accepted ? prompt.UserName : "";
        password = accepted ? prompt.Password : "";
        return accepted;
    }
}
