using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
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

    public SettingsViewModel(
        AppSettings settings,
        DpapiCryptoService cryptoService,
        Func<Task<int>>? resetAllPreferredMethodsAsync = null)
    {
        _originalSettings = settings;
        _cryptoService = cryptoService;
        _resetAllPreferredMethodsAsync = resetAllPreferredMethodsAsync;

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
        _minimizeToTrayOnClose = settings.MinimizeToTrayOnClose;
        _hasDefaultTvPassword = !string.IsNullOrWhiteSpace(settings.DefaultTvPasswordEncrypted);
        _hasDefaultVncPassword = !string.IsNullOrWhiteSpace(settings.DefaultVncPasswordEncrypted);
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
