using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using GVRemoteControl.Data;
using GVRemoteControl.Services;
using GVRemoteControl.ViewModels;
using GVRemoteControl.Views;

namespace GVRemoteControl;

public partial class App : Application
{
    private static readonly string CrashLogPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "GVRemoteControl",
        "crash.log");

    private static readonly object CrashLogLock = new();

    private SingleInstanceService? _singleInstanceService;
    private TrayService? _trayService;
    private MainViewModel? _mainViewModel;
    private MainWindow? _mainWindow;

    public bool IsShuttingDown { get; private set; }

    public App()
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
    }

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

        bool startMinimized = e.Args.Any(arg =>
            string.Equals(arg, "--minimized", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(arg, "/minimized", StringComparison.OrdinalIgnoreCase));

        var localConfigService = new LocalConfigService();
        var cryptoService = new DpapiCryptoService();
        var dbInitializer = new DatabaseInitializer(cryptoService, localConfigService);
        var repository = new ComputerRepository(dbInitializer);
        var themeService = new ThemeService();
        var clipboardService = new ClipboardService();
        var launcherService = new RemoteLauncherService(cryptoService, repository);
        var activeDirectoryService = new ActiveDirectoryService();
        var probeService = new NetworkProbeService();
        var networkScannerService = new NetworkScannerService(probeService, repository);
        var fileDialogService = new FileDialogService();
        var settingsDialogService = new SettingsDialogService(
            cryptoService,
            localConfigService,
            dbInitializer,
            fileDialogService,
            RestartApplication);
        var csvExportService = new CsvExportService();

        themeService.ApplyTheme("Dark");

        await dbInitializer.InitializeAsync();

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
            fileDialogService,
            localConfigService,
            dbInitializer.FallbackWarningMessage);

        var mainWindow = new MainWindow(_mainViewModel, localConfigService);
        _mainWindow = mainWindow;
        MainWindow = mainWindow;

        _trayService = new TrayService();
        _trayService.OpenRequested += () => InvokeIfAlive(() => mainWindow.RestoreAndFocusSearch(selectAll: true));
        _trayService.ScanNetworkRequested += () => InvokeIfAlive(() =>
        {
            if (_mainViewModel.ScanNetworkCommand.CanExecute(null))
            {
                _mainViewModel.ScanNetworkCommand.Execute(null);
            }
        });
        _trayService.ExitRequested += () =>
        {
            if (IsShuttingDown || Dispatcher.HasShutdownStarted)
            {
                return;
            }

            Dispatcher.Invoke(() =>
            {
                IsShuttingDown = true;
                mainWindow.SaveWindowStateToConfig();
                PrepareForShutdown();
                mainWindow.AllowCloseAndClose();
                Shutdown();
            });
        };

        _singleInstanceService.StartListening(() =>
            InvokeIfAlive(() => mainWindow.RestoreAndFocusSearch(selectAll: true)));

        if (startMinimized)
        {
            mainWindow.InitializeHiddenForTrayAndHotkeys();
        }
        else
        {
            mainWindow.ShowInitialWindow();
        }

        await _mainViewModel.InitializeAsync();
    }

    public void PrepareForShutdown()
    {
        IsShuttingDown = true;
        _trayService?.Dispose();
        _singleInstanceService?.Dispose();
    }

    private void InvokeIfAlive(Action action)
    {
        if (IsShuttingDown || Dispatcher.HasShutdownStarted || (_mainWindow?.IsClosedOrClosing ?? true))
        {
            return;
        }

        try
        {
            Dispatcher.Invoke(() =>
            {
                if (!IsShuttingDown && !(_mainWindow?.IsClosedOrClosing ?? true))
                {
                    action();
                }
            });
        }
        catch (TaskCanceledException)
        {
            // Ignore callbacks arriving during Dispatcher shutdown.
        }
    }

    private void RestartApplication()
    {
        IsShuttingDown = true;
        _mainWindow?.SaveWindowStateToConfig();
        _mainViewModel?.Dispose();
        PrepareForShutdown();

        string? exePath = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(exePath))
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = exePath,
                UseShellExecute = true
            });
        }

        _mainWindow?.AllowCloseAndClose();
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        IsShuttingDown = true;
        DispatcherUnhandledException -= OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException -= OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException -= OnUnobservedTaskException;

        _mainWindow?.SaveWindowStateToConfig();
        _mainViewModel?.Dispose();
        PrepareForShutdown();
        base.OnExit(e);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        WriteCrashLog("DispatcherUnhandledException", e.Exception);

        string message =
            $"Произошла непредвиденная ошибка:\n{e.Exception.Message}\n\n" +
            $"Подробности сохранены в журнал:\n{CrashLogPath}";

        MessageBox.Show(
            message,
            "GVRemoteControl — Ошибка приложения",
            MessageBoxButton.OK,
            MessageBoxImage.Error);

        if (MainWindow is { IsLoaded: true } || _trayService is not null)
        {
            e.Handled = true;
        }
        else
        {
            e.Handled = true;
            Shutdown(-1);
        }
    }

    private static void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        Exception? exception = e.ExceptionObject as Exception;
        WriteCrashLog(
            $"AppDomain.CurrentDomain.UnhandledException (IsTerminating={e.IsTerminating})",
            exception,
            e.ExceptionObject);
    }

    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        WriteCrashLog("TaskScheduler.UnobservedTaskException", e.Exception);
        e.SetObserved();
    }

    private static void WriteCrashLog(string source, Exception? exception, object? rawExceptionObject = null)
    {
        try
        {
            var sb = new StringBuilder();
            sb.AppendLine("================================================================================");
            sb.AppendLine($"Timestamp : {DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.InvariantCulture)}");
            sb.AppendLine($"Source    : {source}");

            if (exception is not null)
            {
                AppendExceptionDetails(sb, exception, depth: 0);
            }
            else
            {
                sb.AppendLine($"Exception : {rawExceptionObject?.GetType().FullName ?? "Unknown"}");
                sb.AppendLine($"Message   : {rawExceptionObject?.ToString() ?? "<null>"}");
            }

            sb.AppendLine();

            lock (CrashLogLock)
            {
                string? directory = Path.GetDirectoryName(CrashLogPath);
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                File.AppendAllText(CrashLogPath, sb.ToString(), Encoding.UTF8);
            }
        }
        catch
        {
            // Never allow crash logging failures to trigger secondary unhandled exceptions.
        }
    }

    private static void AppendExceptionDetails(StringBuilder sb, Exception exception, int depth)
    {
        string prefix = depth == 0 ? "Exception" : $"InnerException[{depth}]";
        sb.AppendLine($"{prefix} Type    : {exception.GetType().FullName}");
        sb.AppendLine($"{prefix} Message : {exception.Message}");
        sb.AppendLine($"{prefix} StackTrace:");
        sb.AppendLine(string.IsNullOrWhiteSpace(exception.StackTrace)
            ? "  <no stack trace>"
            : exception.StackTrace);

        if (exception is AggregateException aggregate && aggregate.InnerExceptions.Count > 1)
        {
            for (int i = 0; i < aggregate.InnerExceptions.Count; i++)
            {
                sb.AppendLine($"--- AggregateInner[{i}] ---");
                AppendExceptionDetails(sb, aggregate.InnerExceptions[i], depth + 1);
            }
            return;
        }

        if (exception.InnerException is not null)
        {
            AppendExceptionDetails(sb, exception.InnerException, depth + 1);
        }
    }
}
