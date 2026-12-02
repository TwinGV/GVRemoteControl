using Wpf.Ui.Appearance;

namespace GVRemoteControl.Services;

/// <summary>
/// Manages switching between Dark and Light Fluent themes via WPF-UI.
/// </summary>
public sealed class ThemeService
{
    public bool IsDarkTheme { get; private set; } = true;

    public void ApplyTheme(string? themeName)
    {
        bool useDark = !string.Equals(themeName, "Light", StringComparison.OrdinalIgnoreCase);
        IsDarkTheme = useDark;

        ApplicationThemeManager.Apply(
            useDark ? ApplicationTheme.Dark : ApplicationTheme.Light,
            updateAccent: true);
    }

    public string ToggleTheme()
    {
        string nextTheme = IsDarkTheme ? "Light" : "Dark";
        ApplyTheme(nextTheme);
        return nextTheme;
    }
}
