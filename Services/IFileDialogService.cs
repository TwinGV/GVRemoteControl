namespace GVRemoteControl.Services;

/// <summary>
/// Abstraction for file save dialogs to keep ViewModels decoupled from Win32/WPF dialogs.
/// </summary>
public interface IFileDialogService
{
    string? ShowSaveCsvDialog(string defaultFileName);
    string? ShowSelectDatabaseDialog(string currentDatabasePath);
}
