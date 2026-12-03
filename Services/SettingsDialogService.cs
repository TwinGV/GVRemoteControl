using System.Windows;
using GVRemoteControl.Data;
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
    private readonly LocalConfigService _localConfigService;
    private readonly DatabaseInitializer _databaseInitializer;
    private readonly IFileDialogService _fileDialogService;
    private readonly Action _requestRestartAction;

    public SettingsDialogService(
        DpapiCryptoService cryptoService,
        LocalConfigService localConfigService,
        DatabaseInitializer databaseInitializer,
        IFileDialogService fileDialogService,
        Action requestRestartAction)
    {
        _cryptoService = cryptoService;
        _localConfigService = localConfigService;
        _databaseInitializer = databaseInitializer;
        _fileDialogService = fileDialogService;
        _requestRestartAction = requestRestartAction;
    }

    public Task<AppSettings?> ShowSettingsDialogAsync(
        AppSettings currentSettings,
        Func<Task<int>>? resetAllPreferredMethodsAsync = null)
    {
        var vm = new SettingsViewModel(
            currentSettings,
            _cryptoService,
            resetAllPreferredMethodsAsync,
            _localConfigService,
            _databaseInitializer,
            _fileDialogService,
            _requestRestartAction);
        var window = new SettingsDialog(vm)
        {
            Owner = Application.Current.MainWindow is { IsLoaded: true } mainWindow ? mainWindow : null
        };

        bool? result = window.ShowDialog();
        return Task.FromResult(result == true ? vm.SavedSettings : null);
    }
}
