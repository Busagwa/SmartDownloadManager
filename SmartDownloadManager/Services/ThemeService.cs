using Wpf.Ui.Appearance;

namespace NovaDM.Services;

public static class ThemeService
{
    public static bool IsDark => ApplicationThemeManager.GetAppTheme() == ApplicationTheme.Dark;

    public static void Apply(bool dark) =>
        ApplicationThemeManager.Apply(dark ? ApplicationTheme.Dark : ApplicationTheme.Light);
}