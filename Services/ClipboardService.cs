using System.Windows;

namespace GVRemoteControl.Services;

/// <summary>
/// Provides clipboard operations for ViewModels without coupling to WPF statics directly.
/// </summary>
public sealed class ClipboardService
{
    public bool TryCopyText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        try
        {
            Clipboard.SetText(text);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
