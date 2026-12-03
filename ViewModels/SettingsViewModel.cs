using System.Diagnostics;
using System.IO;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GVRemoteControl.Data;
using GVRemoteControl.Models;
using GVRemoteControl.Services;

namespace GVRemoteControl.ViewModels;

/// <summary>
/// ViewModel for the Settings dialog. Encrypts default passwords using DPAPI on save.
/// </summary>
public partial class SettingsViewModel : ObservableObject
{
    private readonly DpapiCryptoService _cryptoService;
    private readonly AppSettings _originalSettings;
    private readonly Func<Task<int>>? _resetAllPreferredMethodsAsync;
    private readonly LocalConfigService? _localConfigService;
    private readonly DatabaseInitializer? _databaseInitializer;
    private readonly IFileDialogService? _fileDialogService;
    private readonly Action? _requestRestartAction;

    public SettingsViewModel(
        AppSettings settings,
        DpapiCryptoService cryptoService,
        Func<Task<int>>? resetAllPreferredMethodsAsync = null,
        LocalConfigService? localConfigService = null,
        DatabaseInitializer? databaseInitializer = null,
        IFileDialogService? fileDialogService = null,
        Action? requestRestartAction = null)
    {
        _originalSettings = settings;
        _cryptoService = cryptoService;
        _resetAllPreferredMethodsAsync = resetAllPreferredMethodsAsync;
        _localConfigService = localConfigService;
        _databaseInitializer = databaseInitializer;
        _fileDialogService = fileDialogService;
        _requestRestartAction = requestRestartAction;

        _selectedTheme = string.Equals(settings.Theme, "Light", StringComparison.OrdinalIgnoreCase) ? "Light" : "Dark";
        _vncViewerPath = settings.VncViewerPath;
        _teamViewerPath = settings.TeamViewerPath;
        _subnetCidr = settings.SubnetCidr;
        _adDomain = settings.AdDomain;
        _adSearchBaseDn = settings.AdSearchBaseDn;
        _pingTimeoutMs = settings.PingTimeoutMs;
        _portCheckTimeoutMs = settings.PortCheckTimeoutMs;
        _scanConcurrencyLimit = settings.ScanConcurrencyLimit;
        _autoScanIntervalSeconds = settings.AutoScanIntervalSeconds;
        _defaultConnectMethod = AvailableMethods.Contains(settings.DefaultConnectMethod, StringComparer.Ordinal)
            ? settings.DefaultConnectMethod
            : "VNC";
        _allowTeamViewerIdConnection = settings.AllowTeamViewerIdConnection;
        _enableTvToVncFallback = settings.EnableTvToVncFallback;
        _teamViewerWaitSeconds = AppSettings.NormalizeTeamViewerWaitSeconds(settings.TeamViewerWaitSeconds);
        _minimizeToTrayOnClose = settings.MinimizeToTrayOnClose;
        _hasDefaultTvPassword = !string.IsNullOrWhiteSpace(settings.DefaultTvPasswordEncrypted);
        _hasDefaultVncPassword = !string.IsNullOrWhiteSpace(settings.DefaultVncPasswordEncrypted);

        string activeDbPath = databaseInitializer?.DatabasePath
            ?? LocalConfigService.GetDefaultDatabasePath();
        _currentDatabasePath = activeDbPath;
        _isNetworkDatabase = databaseInitializer?.IsNetworkDatabase
            ?? DatabaseInitializer.IsNetworkPath(activeDbPath);
        _hasCustomDatabasePath = !string.IsNullOrWhiteSpace(localConfigService?.Current.CustomDatabasePath);
        _databaseModeLabel = BuildDatabaseModeLabel(_isNetworkDatabase);

        if (databaseInitializer?.UsedFallbackToLocal == true &&
            !string.IsNullOrWhiteSpace(databaseInitializer.FallbackWarningMessage))
        {
            _databaseStatusMessage = databaseInitializer.FallbackWarningMessage;
        }
    }

    public IReadOnlyList<string> AvailableThemes { get; } = ["Dark", "Light"];
    public IReadOnlyList<string> AvailableMethods { get; } = ["VNC", "VNCViewOnly", "TV", "RDP", "Share"];

    [ObservableProperty]
    private string _selectedTheme = "Dark";

    [ObservableProperty]
    private string _vncViewerPath = string.Empty;

    [ObservableProperty]
    private string _teamViewerPath = string.Empty;

    [ObservableProperty]
    private string _subnetCidr = string.Empty;

    [ObservableProperty]
    private string _adDomain = string.Empty;

    [ObservableProperty]
    private string _adSearchBaseDn = string.Empty;

    [ObservableProperty]
    private int _pingTimeoutMs = 400;

    [ObservableProperty]
    private int _portCheckTimeoutMs = 350;

    [ObservableProperty]
    private int _scanConcurrencyLimit = 32;

    [ObservableProperty]
    private int _autoScanIntervalSeconds = 300;

    [ObservableProperty]
    private string _defaultConnectMethod = "VNC";

    [ObservableProperty]
    private bool _allowTeamViewerIdConnection;

    [ObservableProperty]
    private bool _enableTvToVncFallback = true;

    [ObservableProperty]
    private int _teamViewerWaitSeconds = 10;

    [ObservableProperty]
    private bool _minimizeToTrayOnClose = true;

    [ObservableProperty]
    private string _defaultTvPasswordInput = string.Empty;

    [ObservableProperty]
    private string _defaultVncPasswordInput = string.Empty;

    [ObservableProperty]
    private bool _hasDefaultTvPassword;

    [ObservableProperty]
    private bool _hasDefaultVncPassword;

    [ObservableProperty]
    private string _applyAllStatusMessage = string.Empty;

    [ObservableProperty]
    private bool _isApplyingToAll;

    [ObservableProperty]
    private string _currentDatabasePath = string.Empty;

    [ObservableProperty]
    private bool _isNetworkDatabase;

    [ObservableProperty]
    private bool _hasCustomDatabasePath;

    [ObservableProperty]
    private string _databaseModeLabel = string.Empty;

    [ObservableProperty]
    private string _databaseStatusMessage = string.Empty;

    private bool _clearDefaultTvPassword;
    private bool _clearDefaultVncPassword;

    public AppSettings? SavedSettings { get; private set; }

    public event Action<bool>? RequestClose;

    [RelayCommand]
    private async Task ApplyDefaultMethodToAllAsync()
    {
        if (_resetAllPreferredMethodsAsync is null || IsApplyingToAll)
        {
            return;
        }

        IsApplyingToAll = true;
        try
        {
            int updatedCount = await _resetAllPreferredMethodsAsync();
            ApplyAllStatusMessage = updatedCount > 0
                ? $"Сброшено индивидуальных методов ПК: {updatedCount}"
                : "У всех ПК уже установлен режим «По умолчанию»";
        }
        catch (Exception ex)
        {
            ApplyAllStatusMessage = $"Ошибка сброса: {ex.Message}";
        }
        finally
        {
            IsApplyingToAll = false;
        }
    }

    [RelayCommand]
    private void OpenDataFolder()
    {
        try
        {
            string targetPath = CurrentDatabasePath;
            if (!string.IsNullOrWhiteSpace(targetPath) && File.Exists(targetPath))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"/select,\"{targetPath}\"",
                    UseShellExecute = true
                });
                return;
            }

            string? directory = Path.GetDirectoryName(targetPath);
            if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            {
                directory = LocalConfigService.GetDefaultAppDataDirectory();
                Directory.CreateDirectory(directory);
            }

            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"\"{directory}\"",
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            DatabaseStatusMessage = $"Не удалось открыть папку данных: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task ChangeDatabasePathAsync()
    {
        if (_fileDialogService is null || _localConfigService is null)
        {
            return;
        }

        string? selectedPath = _fileDialogService.ShowSelectDatabaseDialog(CurrentDatabasePath);
        if (string.IsNullOrWhiteSpace(selectedPath))
        {
            return;
        }

        string fullNewPath;
        try
        {
            fullNewPath = Path.GetFullPath(selectedPath.Trim());
        }
        catch (Exception ex)
        {
            DatabaseStatusMessage = $"Некорректный путь к БД: {ex.Message}";
            return;
        }

        if (string.Equals(fullNewPath, CurrentDatabasePath, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        try
        {
            string? parentDir = Path.GetDirectoryName(fullNewPath);
            if (string.IsNullOrWhiteSpace(parentDir))
            {
                DatabaseStatusMessage = "Не удалось определить родительскую папку для БД.";
                return;
            }

            if (!Directory.Exists(parentDir))
            {
                Directory.CreateDirectory(parentDir);
            }
        }
        catch (Exception ex)
        {
            DatabaseStatusMessage = $"Нет доступа к папке БД: {ex.Message}";
            return;
        }

        if (!File.Exists(fullNewPath))
        {
            MessageBoxResult copyChoice = MessageBox.Show(
                $"Файл базы данных по новому пути ещё не существует:\n{fullNewPath}\n\n" +
                "Скопировать туда текущую базу данных?\n" +
                "• Да — скопировать текущие ПК, настройки и историю.\n" +
                "• Нет — создать новую чистую базу при перезапуске.",
                "GVRemoteControl — Перенос базы данных",
                MessageBoxButton.YesNoCancel,
                MessageBoxImage.Question);

            if (copyChoice == MessageBoxResult.Cancel)
            {
                return;
            }

            if (copyChoice == MessageBoxResult.Yes && File.Exists(CurrentDatabasePath))
            {
                try
                {
                    if (_databaseInitializer is not null)
                    {
                        await _databaseInitializer.CheckpointAsync();
                    }

                    File.Copy(CurrentDatabasePath, fullNewPath, overwrite: false);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(
                        $"Не удалось скопировать текущую базу данных:\n{ex.Message}",
                        "GVRemoteControl — Ошибка копирования БД",
                        MessageBoxButton.OK,
                        MessageBoxImage.Error);
                    return;
                }
            }
        }

        _localConfigService.Update(cfg => cfg.CustomDatabasePath = fullNewPath);

        CurrentDatabasePath = fullNewPath;
        IsNetworkDatabase = DatabaseInitializer.IsNetworkPath(fullNewPath);
        HasCustomDatabasePath = !string.Equals(
            fullNewPath,
            LocalConfigService.GetDefaultDatabasePath(),
            StringComparison.OrdinalIgnoreCase);
        DatabaseModeLabel = BuildDatabaseModeLabel(IsNetworkDatabase);
        DatabaseStatusMessage = "Путь к БД сохранён в local_config.json (требуется перезапуск).";

        PromptRestartAfterDatabasePathChange();
    }

    [RelayCommand]
    private void ResetDatabasePath()
    {
        if (_localConfigService is null)
        {
            return;
        }

        string defaultPath = LocalConfigService.GetDefaultDatabasePath();
        _localConfigService.Update(cfg => cfg.CustomDatabasePath = null);

        CurrentDatabasePath = defaultPath;
        IsNetworkDatabase = false;
        HasCustomDatabasePath = false;
        DatabaseModeLabel = BuildDatabaseModeLabel(isNetwork: false);
        DatabaseStatusMessage = "Путь к БД сброшен на локальный по умолчанию (требуется перезапуск).";

        PromptRestartAfterDatabasePathChange();
    }

    private void PromptRestartAfterDatabasePathChange()
    {
        MessageBoxResult restartChoice = MessageBox.Show(
            "Настройка пути к базе данных сохранена в local_config.json.\n" +
            "Перезапустить приложение сейчас для подключения к выбранной БД?",
            "GVRemoteControl — Перезапуск",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (restartChoice == MessageBoxResult.Yes)
        {
            RequestClose?.Invoke(false);
            _requestRestartAction?.Invoke();
        }
    }

    private static string BuildDatabaseModeLabel(bool isNetwork) =>
        isNetwork
            ? "Сетевая БД (SMB • journal_mode=DELETE, synchronous=NORMAL)"
            : "Локальная БД (journal_mode=WAL)";

    [RelayCommand]
    private void ClearDefaultTvPassword()
    {
        DefaultTvPasswordInput = string.Empty;
        HasDefaultTvPassword = false;
        _clearDefaultTvPassword = true;
    }

    [RelayCommand]
    private void ClearDefaultVncPassword()
    {
        DefaultVncPasswordInput = string.Empty;
        HasDefaultVncPassword = false;
        _clearDefaultVncPassword = true;
    }

    [RelayCommand]
    private void Save()
    {
        string tvEncrypted = _clearDefaultTvPassword
            ? string.Empty
            : !string.IsNullOrEmpty(DefaultTvPasswordInput)
                ? _cryptoService.Encrypt(DefaultTvPasswordInput)
                : _originalSettings.DefaultTvPasswordEncrypted;

        string vncEncrypted = _clearDefaultVncPassword
            ? string.Empty
            : !string.IsNullOrEmpty(DefaultVncPasswordInput)
                ? _cryptoService.Encrypt(DefaultVncPasswordInput)
                : _originalSettings.DefaultVncPasswordEncrypted;

        SavedSettings = new AppSettings
        {
            Id = 1,
            Theme = SelectedTheme,
            DefaultTvPasswordEncrypted = tvEncrypted,
            DefaultVncPasswordEncrypted = vncEncrypted,
            VncViewerPath = VncViewerPath.Trim(),
            TeamViewerPath = TeamViewerPath.Trim(),
            SubnetCidr = SubnetCidr.Trim(),
            AdDomain = AdDomain.Trim(),
            AdSearchBaseDn = AdSearchBaseDn.Trim(),
            PingTimeoutMs = Math.Clamp(PingTimeoutMs, 100, 3000),
            PortCheckTimeoutMs = Math.Clamp(PortCheckTimeoutMs, 100, 3000),
            ScanConcurrencyLimit = Math.Clamp(ScanConcurrencyLimit, 1, 128),
            AutoScanIntervalSeconds = Math.Clamp(AutoScanIntervalSeconds, 0, 86400),
            DefaultConnectMethod = DefaultConnectMethod,
            AllowTeamViewerIdConnection = AllowTeamViewerIdConnection,
            EnableTvToVncFallback = EnableTvToVncFallback,
            TeamViewerWaitSeconds = AppSettings.NormalizeTeamViewerWaitSeconds(TeamViewerWaitSeconds),
            MinimizeToTrayOnClose = MinimizeToTrayOnClose,
            UpdatedAtUtc = DateTime.UtcNow
        };

        RequestClose?.Invoke(true);
    }

    [RelayCommand]
    private void Cancel()
    {
        RequestClose?.Invoke(false);
    }
}
