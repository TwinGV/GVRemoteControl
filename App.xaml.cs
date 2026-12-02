using System.Windows;
using GVRemoteControl.Data;
using GVRemoteControl.Services;
using GVRemoteControl.ViewModels;
using GVRemoteControl.Views;

namespace GVRemoteControl;

public partial class App : Application
{
    private SingleInstanceService? _singleInstanceService;
    private TrayService? _trayService;
    private MainViewModel? _mainViewModel;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstanceService = new SingleInstanceService();
        if (!_singleInstanceService.TryAcquirePrimaryInstance())
        {
            Shutdown();
            return;
        }

        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        var cryptoService = new DpapiCryptoService();
        var dbInitializer = new DatabaseInitializer(cryptoService);
        var repository = new ComputerRepository(dbInitializer);
        var themeService = new ThemeService();
        var clipboardService = new ClipboardService();
        var launcherService = new RemoteLauncherService(cryptoService, repository);
        var activeDirectoryService = new ActiveDirectoryService();
        var probeService = new NetworkProbeService();
        var networkScannerService = new NetworkScannerService(probeService, repository);
        var settingsDialogService = new SettingsDialogService(cryptoService);
        var csvExportService = new CsvExportService();
        var fileDialogService = new FileDialogService();

        themeService.ApplyTheme("Dark");

        _mainViewModel = new MainViewModel(
            repository,
            cryptoService,
            themeService,
            clipboardService,
            launcherService,
            activeDirectoryService,
            networkScannerService,
            settingsDialogService,
            csvExportService,
            fileDialogService);

        var mainWindow = new MainWindow(_mainViewModel);
        MainWindow = mainWindow;

        _trayService = new TrayService();
        _trayService.OpenRequested += () => Dispatcher.Invoke(() => mainWindow.RestoreAndFocusSearch(selectAll: true));
        _trayService.ScanNetworkRequested += () => Dispatcher.Invoke(() =>
        {
            if (_mainViewModel.ScanNetworkCommand.CanExecute(null))
            {
                _mainViewModel.ScanNetworkCommand.Execute(null);
            }
        });
        _trayService.ExitRequested += () => Dispatcher.Invoke(() =>
        {
            mainWindow.AllowCloseAndClose();
            Shutdown();
        });

        _singleInstanceService.StartListening(() =>
            Dispatcher.Invoke(() => mainWindow.RestoreAndFocusSearch(selectAll: true)));

        mainWindow.Show();

        await dbInitializer.InitializeAsync();
        await _mainViewModel.InitializeAsync();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _mainViewModel?.Dispose();
        _trayService?.Dispose();
        _singleInstanceService?.Dispose();
        base.OnExit(e);
    }
}
