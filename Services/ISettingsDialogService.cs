using GVRemoteControl.Models;

namespace GVRemoteControl.Services;

/// <summary>
/// Abstraction for opening the Settings dialog from MainViewModel without referencing WPF Views.
/// </summary>
public interface ISettingsDialogService
{
    Task<AppSettings?> ShowSettingsDialogAsync(
        AppSettings currentSettings,
        Func<Task<int>>? resetAllPreferredMethodsAsync = null);
}
