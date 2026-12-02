using System.Windows;
using GVRemoteControl.Models;
using GVRemoteControl.ViewModels;
using GVRemoteControl.Views.Pages;

namespace GVRemoteControl.Services;

/// <summary>
/// Opens the SettingsDialog modal dialog and returns updated settings when confirmed.
/// </summary>
public sealed class SettingsDialogService : ISettingsDialogService
{
    private readonly DpapiCryptoService _cryptoService;

    public SettingsDialogService(DpapiCryptoService cryptoService)
    {
        _cryptoService = cryptoService;
    }

    public Task<AppSettings?> ShowSettingsDialogAsync(
        AppSettings currentSettings,
        Func<Task<int>>? resetAllPreferredMethodsAsync = null)
    {
        var vm = new SettingsViewModel(currentSettings, _cryptoService, resetAllPreferredMethodsAsync);
        var window = new SettingsDialog(vm)
        {
            Owner = Application.Current.MainWindow
        };

        bool? result = window.ShowDialog();
        return Task.FromResult(result == true ? vm.SavedSettings : null);
    }
}
