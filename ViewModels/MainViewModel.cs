using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GVRemoteControl.Data;
using GVRemoteControl.Helpers;
using GVRemoteControl.Models;
using GVRemoteControl.Services;

namespace GVRemoteControl.ViewModels;

/// <summary>
/// Main ViewModel driving AD sync, multi-threaded network scanning, filtering,
/// remote connection actions, CSV export, and the Inspector drawer.
/// </summary>
public partial class MainViewModel : ObservableObject, IDisposable
{
    public const string AllDepartmentsOption = "Все подразделения";

    private readonly ComputerRepository _repository;
    private readonly DpapiCryptoService _cryptoService;
    private readonly ThemeService _themeService;
    private readonly ClipboardService _clipboardService;
    private readonly RemoteLauncherService _launcherService;
    private readonly ActiveDirectoryService _activeDirectoryService;
    private readonly NetworkScannerService _networkScannerService;
    private readonly ISettingsDialogService _settingsDialogService;
    private readonly CsvExportService _csvExportService;
    private readonly IFileDialogService _fileDialogService;
    private readonly LocalConfigService? _localConfigService;
    private readonly string? _startupWarningMessage;

    private AppSettings _settings = new();
    private bool _hasAppliedInitialOuFilter;
    private bool _clearInspectorTvPassword;
    private bool _clearInspectorVncPassword;
    private CancellationTokenSource? _scanCts;
    private CancellationTokenSource? _autoScanLoopCts;

    public MainViewModel(
        ComputerRepository repository,
        DpapiCryptoService cryptoService,
        ThemeService themeService,
        ClipboardService clipboardService,
        RemoteLauncherService launcherService,
        ActiveDirectoryService activeDirectoryService,
        NetworkScannerService networkScannerService,
        ISettingsDialogService settingsDialogService,
        CsvExportService csvExportService,
        IFileDialogService fileDialogService,
        LocalConfigService? localConfigService = null,
        string? startupWarningMessage = null)
    {
        _repository = repository;
        _cryptoService = cryptoService;
        _themeService = themeService;
        _clipboardService = clipboardService;
        _launcherService = launcherService;
        _activeDirectoryService = activeDirectoryService;
        _networkScannerService = networkScannerService;
        _settingsDialogService = settingsDialogService;
        _csvExportService = csvExportService;
        _fileDialogService = fileDialogService;
        _localConfigService = localConfigService;
        _startupWarningMessage = startupWarningMessage;

        ComputersView = CollectionViewSource.GetDefaultView(Computers);
        ComputersView.Filter = FilterComputer;

        FilteredAdUsersView = new CollectionViewSource { Source = AdUsers }.View;
        FilteredAdUsersView.Filter = FilterAdUser;
    }

    public bool MinimizeToTrayOnClose => _settings.MinimizeToTrayOnClose;

    public ObservableCollection<ComputerItem> Computers { get; } = [];
    public ICollectionView ComputersView { get; }

    public ObservableCollection<AdUserItem> AdUsers { get; } = [];
    public ICollectionView FilteredAdUsersView { get; }
    public ObservableCollection<string> AvailableOus { get; } = [AllDepartmentsOption];

    public IReadOnlyList<PreferredMethodOption> AvailablePreferredMethods { get; } =
    [
        new(RemoteLauncherService.DefaultMethodValue, "По умолчанию (из настроек)"),
        new("VNC", "VNC (Управление)"),
        new("VNCViewOnly", "VNC (Только просмотр)"),
        new("TV", "TeamViewer (TV)"),
        new("RDP", "RDP (Удалённый рабочий стол)"),
        new("Share", @"Шара \\ПК\c$")
    ];

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAllFilter))]
    [NotifyPropertyChangedFor(nameof(IsOnlineFilter))]
    [NotifyPropertyChangedFor(nameof(IsFavoritesFilter))]
    private string _activeFilterChip = "All";

    [ObservableProperty]
    private string _selectedOu = AllDepartmentsOption;

    [ObservableProperty]
    private ComputerItem? _selectedComputer;

    [ObservableProperty]
    private bool _isInspectorOpen;

    [ObservableProperty]
    private AdUserItem? _inspectorPinnedUser;

    [ObservableProperty]
    private AdUserItem? _inspectorEffectiveAdUser;

    [ObservableProperty]
    private string _inspectorUserSearchText = string.Empty;

    [ObservableProperty]
    private bool _isUserSearchDropdownOpen;

    [ObservableProperty]
    private AdUserItem? _inspectorSelectedSearchUser;

    [ObservableProperty]
    private string _inspectorTeamViewerId = string.Empty;

    [ObservableProperty]
    private string _inspectorTvPassword = string.Empty;

    [ObservableProperty]
    private string _inspectorVncPassword = string.Empty;

    [ObservableProperty]
    private bool _inspectorHasCustomTvPassword;

    [ObservableProperty]
    private bool _inspectorHasCustomVncPassword;

    [ObservableProperty]
    private string _inspectorNote = string.Empty;

    [ObservableProperty]
    private bool _inspectorIsFavorite;

    [ObservableProperty]
    private string _inspectorPreferredMethod = RemoteLauncherService.DefaultMethodValue;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ScanButtonText))]
    private bool _isScanning;

    [ObservableProperty]
    private string _statusMessage = "Готово к работе";

    [ObservableProperty]
    private bool _isDarkTheme = true;

    [ObservableProperty]
    private int _visibleCount;

    [ObservableProperty]
    private int _totalCount;

    [ObservableProperty]
    private int _onlineCount;

    public string ScanButtonText => IsScanning ? "Отменить скан" : "Сканировать сеть";
    public bool IsAllFilter => ActiveFilterChip == "All";
    public bool IsOnlineFilter => ActiveFilterChip == "Online";
    public bool IsFavoritesFilter => ActiveFilterChip == "Favorites";

    public async Task InitializeAsync()
    {
        IsBusy = true;
        try
        {
            _settings = await _repository.GetSettingsAsync();
            _themeService.ApplyTheme(_settings.Theme);
            IsDarkTheme = _themeService.IsDarkTheme;

            await ReloadInventoryAsync();
            StartOrRestartAutoScanLoop();
            StatusMessage = !string.IsNullOrWhiteSpace(_startupWarningMessage)
                ? $"⚠ {_startupWarningMessage} | Загружено компьютеров: {TotalCount}"
                : $"Загружено компьютеров: {TotalCount} (онлайн: {OnlineCount})";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Ошибка загрузки данных: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    partial void OnSearchTextChanged(string value)
    {
        ApplyFilters();
    }

    partial void OnActiveFilterChipChanged(string value)
    {
        ApplyFilters();
    }

    partial void OnSelectedOuChanged(string value)
    {
        if (_hasAppliedInitialOuFilter)
        {
            _localConfigService?.Update(cfg => cfg.LastSelectedOuFilter = value);
        }

        ApplyFilters();
    }

    partial void OnInspectorUserSearchTextChanged(string value)
    {
        FilteredAdUsersView.Refresh();
        if (!string.IsNullOrWhiteSpace(value))
        {
            IsUserSearchDropdownOpen = true;
        }
    }

    partial void OnInspectorSelectedSearchUserChanged(AdUserItem? value)
    {
        if (value is null || SelectedComputer is null)
        {
            return;
        }

        ComputerItem target = SelectedComputer;
        string normalizedLogin = LoginNormalizer.Normalize(value.SamAccountName);

        InspectorPinnedUser = value;
        target.AssignedUserLogin = normalizedLogin;
        target.PinnedUserFullName = value.DisplayName;
        target.IsUserPinned = true;
        target.IsAdUserLockedOut = value.IsLockedOut;
        InspectorEffectiveAdUser = value;

        InspectorUserSearchText = string.Empty;
        IsUserSearchDropdownOpen = false;
        _inspectorSelectedSearchUser = null;
        OnPropertyChanged(nameof(InspectorSelectedSearchUser));

        ApplyFilters();
        _ = PersistPinnedUserSelectionAsync(target, value, normalizedLogin);
    }

    partial void OnSelectedComputerChanged(ComputerItem? value)
    {
        if (value is null)
        {
            IsInspectorOpen = false;
            return;
        }

        LoadInspectorFromComputer(value);
    }

    [RelayCommand]
    private void OpenInspector(ComputerItem? item)
    {
        ComputerItem? target = item ?? SelectedComputer;
        if (target is null)
        {
            return;
        }

        if (!ReferenceEquals(SelectedComputer, target))
        {
            SelectedComputer = target;
        }
        else
        {
            LoadInspectorFromComputer(target);
        }

        IsInspectorOpen = true;
    }

    [RelayCommand]
    private void SetFilterChip(string? filterMode)
    {
        if (string.IsNullOrWhiteSpace(filterMode))
        {
            return;
        }

        ActiveFilterChip = filterMode;
    }

    [RelayCommand]
    private void ClearSearch()
    {
        SearchText = string.Empty;
    }

    [RelayCommand]
    private void CopyIp(string? ipAddress)
    {
        if (string.IsNullOrWhiteSpace(ipAddress))
        {
            StatusMessage = "У выбранного ПК не указан IP-адрес";
            return;
        }

        StatusMessage = _clipboardService.TryCopyText(ipAddress)
            ? $"IP {ipAddress} скопирован в буфер обмена"
            : "Не удалось скопировать IP в буфер обмена";
    }

    [RelayCommand]
    private void CopyHostName(ComputerItem? item)
    {
        ComputerItem? target = item ?? SelectedComputer;
        if (target is null || string.IsNullOrWhiteSpace(target.HostName))
        {
            StatusMessage = "У выбранного ПК не указано имя хоста";
            return;
        }

        StatusMessage = _clipboardService.TryCopyText(target.HostName)
            ? $"Имя ПК {target.HostName} скопировано в буфер обмена"
            : "Не удалось скопировать имя ПК в буфер обмена";
    }

    [RelayCommand]
    private void CopyComputerIp(ComputerItem? item)
    {
        ComputerItem? target = item ?? SelectedComputer;
        CopyIp(target?.IpAddress);
    }

    [RelayCommand]
    private void CopyMac(ComputerItem? item)
    {
        ComputerItem? target = item ?? SelectedComputer;
        if (target is null || string.IsNullOrWhiteSpace(target.MacAddress))
        {
            StatusMessage = "У выбранного ПК не указан MAC-адрес";
            return;
        }

        StatusMessage = _clipboardService.TryCopyText(target.MacAddress)
            ? $"MAC {target.MacAddress} скопирован в буфер обмена"
            : "Не удалось скопировать MAC в буфер обмена";
    }

    [RelayCommand]
    private async Task ToggleFavoriteAsync(ComputerItem? item)
    {
        if (item is null)
        {
            return;
        }

        item.IsFavorite = !item.IsFavorite;
        if (SelectedComputer?.Id == item.Id)
        {
            InspectorIsFavorite = item.IsFavorite;
        }

        await _repository.UpdateInspectorFieldsAsync(item);
        ApplyFilters();
        StatusMessage = item.IsFavorite
            ? $"{item.HostName} добавлен в избранное"
            : $"{item.HostName} убран из избранного";
    }

    [RelayCommand]
    private async Task ToggleThemeAsync()
    {
        string nextTheme = _themeService.ToggleTheme();
        IsDarkTheme = _themeService.IsDarkTheme;
        _settings.Theme = nextTheme;
        await _repository.SaveSettingsAsync(_settings);
        StatusMessage = IsDarkTheme ? "Включена тёмная тема" : "Включена светлая тема";
    }

    [RelayCommand]
    private async Task SyncAdAsync()
    {
        if (IsBusy || IsScanning)
        {
            return;
        }

        IsBusy = true;
        StatusMessage = "Подключение к Active Directory...";
        try
        {
            AdSyncResult adResult = await _activeDirectoryService.SyncAsync(_settings);
            StatusMessage = $"Сохранение объектов AD ({adResult.Computers.Count} ПК, {adResult.Users.Count} пользователей)...";

            await _repository.SyncFromActiveDirectoryAsync(adResult.Computers, adResult.Users);
            await ReloadInventoryAsync();

            await _repository.AddHistoryEntryAsync(new ScanAndConnectHistoryItem
            {
                ActionType = "SyncAd",
                Method = "AD",
                Success = true,
                Details = $"AD ({adResult.DomainLabel}): ПК {adResult.Computers.Count}, пользователей {adResult.Users.Count}"
            });

            StatusMessage = $"Синхронизация AD ({adResult.DomainLabel}) завершена: ПК {adResult.Computers.Count}, пользователей {adResult.Users.Count}";
        }
        catch (Exception ex)
        {
            string errorMessage = $"Ошибка синхронизации AD: {ex.Message}";
            StatusMessage = errorMessage;
            try
            {
                await _repository.AddHistoryEntryAsync(new ScanAndConnectHistoryItem
                {
                    ActionType = "SyncAd",
                    Method = "AD",
                    Success = false,
                    Details = errorMessage
                });
            }
            catch
            {
                // Ignore secondary history write errors.
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task ScanNetworkAsync()
    {
        if (IsScanning)
        {
            _scanCts?.Cancel();
            StatusMessage = "Отмена сканирования сети...";
            return;
        }

        await RunNetworkScanAsync(isAutoScan: false);
    }

    private async Task RunNetworkScanAsync(bool isAutoScan)
    {
        if (IsScanning)
        {
            return;
        }

        var targets = Computers.ToList();
        if (targets.Count == 0)
        {
            if (!isAutoScan)
            {
                StatusMessage = "Список ПК пуст. Выполните синхронизацию с Active Directory.";
            }
            return;
        }

        _scanCts?.Dispose();
        _scanCts = new CancellationTokenSource();

        IsScanning = true;
        StatusMessage = isAutoScan
            ? $"Фоновое автосканирование ({targets.Count} ПК)..."
            : $"Сканирование сети: 0 / {targets.Count}...";

        try
        {
            var progress = new Progress<ScanProgress>(p =>
            {
                StatusMessage = isAutoScan
                    ? $"Автоскан: {p.Completed} / {p.Total} (онлайн: {p.OnlineCount}) — {p.CurrentHostName}"
                    : $"Сканирование: {p.Completed} / {p.Total} (онлайн: {p.OnlineCount}) — {p.CurrentHostName}";
            });

            NetworkScanSummary summary = await _networkScannerService.ScanAllAsync(
                targets,
                _settings,
                progress,
                _scanCts.Token);

            await _repository.AddHistoryEntryAsync(new ScanAndConnectHistoryItem
            {
                ActionType = "Scan",
                Method = isAutoScan ? "AutoScan" : "ManualScan",
                Success = !summary.WasCancelled,
                Details = summary.WasCancelled
                    ? $"Сканирование отменено ({summary.CompletedText(targets.Count)})"
                    : $"Проверено {summary.TotalScanned} ПК, онлайн: {summary.OnlineCount}"
            });

            ApplyFilters();
            StatusMessage = summary.WasCancelled
                ? $"Сканирование отменено: проверено {summary.TotalScanned} из {targets.Count}, онлайн {summary.OnlineCount}"
                : $"Сканирование завершено: онлайн {OnlineCount} из {TotalCount}";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Ошибка сканирования сети: {ex.Message}";
        }
        finally
        {
            IsScanning = false;
            _scanCts?.Dispose();
            _scanCts = null;
        }
    }

    [RelayCommand]
    private async Task OpenSettingsAsync()
    {
        AppSettings? updated = await _settingsDialogService.ShowSettingsDialogAsync(
            _settings,
            ApplyDefaultMethodToAllComputersAsync);
        if (updated is null)
        {
            return;
        }

        _settings = updated;
        _themeService.ApplyTheme(_settings.Theme);
        IsDarkTheme = _themeService.IsDarkTheme;
        await _repository.SaveSettingsAsync(_settings);
        foreach (ComputerItem pc in Computers)
        {
            pc.GlobalDefaultMethod = _settings.DefaultConnectMethod;
        }
        StartOrRestartAutoScanLoop();
        StatusMessage = $"Настройки сохранены (метод по умолчанию: {_settings.DefaultConnectMethod})";
    }

    private async Task<int> ApplyDefaultMethodToAllComputersAsync()
    {
        int updatedCount = await _repository.ResetAllPreferredMethodsToDefaultAsync();
        foreach (ComputerItem pc in Computers)
        {
            pc.PreferredMethod = RemoteLauncherService.DefaultMethodValue;
        }

        if (SelectedComputer is not null)
        {
            InspectorPreferredMethod = RemoteLauncherService.DefaultMethodValue;
        }

        StatusMessage = updatedCount > 0
            ? $"Метод «По умолчанию» применён ко всем ПК (обновлено: {updatedCount})"
            : "У всех ПК уже установлен метод «По умолчанию»";

        return updatedCount;
    }

    [RelayCommand]
    private void CloseInspector()
    {
        IsInspectorOpen = false;
        SelectedComputer = null;
    }

    [RelayCommand]
    private void ToggleUserSearchDropdown()
    {
        FilteredAdUsersView.Refresh();
        IsUserSearchDropdownOpen = !IsUserSearchDropdownOpen;
    }

    [RelayCommand]
    private async Task ClearPinnedUserAsync()
    {
        InspectorPinnedUser = null;
        InspectorUserSearchText = string.Empty;
        IsUserSearchDropdownOpen = false;

        if (SelectedComputer is null)
        {
            return;
        }

        ComputerItem target = SelectedComputer;
        target.IsUserPinned = false;
        target.AssignedUserLogin = null;
        target.PinnedUserFullName = null;

        AdUserItem? currentAdUser = FindAdUserByLogin(target.CurrentUserLogin);
        target.IsAdUserLockedOut = currentAdUser?.IsLockedOut ?? false;
        InspectorEffectiveAdUser = currentAdUser;

        try
        {
            await _repository.UpdateInspectorFieldsAsync(target);
            ApplyFilters();
            StatusMessage = $"Закрепление пользователя для {target.HostName} сброшено (автоопределение активно)";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Ошибка сброса закрепления для {target.HostName}: {ex.Message}";
        }
    }

    [RelayCommand]
    private void ClearInspectorTvPassword()
    {
        InspectorTvPassword = string.Empty;
        InspectorHasCustomTvPassword = false;
        _clearInspectorTvPassword = true;
    }

    [RelayCommand]
    private void ClearInspectorVncPassword()
    {
        InspectorVncPassword = string.Empty;
        InspectorHasCustomVncPassword = false;
        _clearInspectorVncPassword = true;
    }

    [RelayCommand]
    private async Task SaveInspectorAsync()
    {
        if (SelectedComputer is null)
        {
            return;
        }

        ComputerItem target = SelectedComputer;

        target.IsUserPinned = InspectorPinnedUser is not null;
        target.AssignedUserLogin = LoginNormalizer.NormalizeOrNull(InspectorPinnedUser?.SamAccountName);
        target.PinnedUserFullName = InspectorPinnedUser?.DisplayName;
        target.IsAdUserLockedOut = InspectorPinnedUser?.IsLockedOut
            ?? FindAdUserByLogin(target.CurrentUserLogin)?.IsLockedOut
            ?? target.IsAdUserLockedOut;
        target.TeamViewerId = InspectorTeamViewerId.Trim();
        target.Note = InspectorNote.Trim();
        target.IsFavorite = InspectorIsFavorite;
        target.PreferredMethod = RemoteLauncherService.IsDefaultMethodPlaceholder(InspectorPreferredMethod)
            ? RemoteLauncherService.DefaultMethodValue
            : InspectorPreferredMethod.Trim();

        if (_clearInspectorTvPassword)
        {
            target.EncryptedTvPassword = string.Empty;
        }
        else if (!string.IsNullOrEmpty(InspectorTvPassword))
        {
            target.EncryptedTvPassword = _cryptoService.Encrypt(InspectorTvPassword);
        }

        if (_clearInspectorVncPassword)
        {
            target.EncryptedVncPassword = string.Empty;
        }
        else if (!string.IsNullOrEmpty(InspectorVncPassword))
        {
            target.EncryptedVncPassword = _cryptoService.Encrypt(InspectorVncPassword);
        }

        await _repository.UpdateInspectorFieldsAsync(target);
        LoadInspectorFromComputer(target);
        ApplyFilters();

        StatusMessage = $"Карточка {target.HostName} сохранена (пароли защищены DPAPI)";
    }

    [RelayCommand]
    private async Task UnlockSelectedUserAsync(ComputerItem? item = null)
    {
        ComputerItem? target = item ?? SelectedComputer;
        if (target is null || IsBusy)
        {
            return;
        }

        string login = LoginNormalizer.Normalize(!string.IsNullOrWhiteSpace(target.PinnedUserLogin)
            ? target.PinnedUserLogin
            : target.CurrentUserLogin);

        if (string.IsNullOrWhiteSpace(login))
        {
            StatusMessage = $"Для {target.HostName} не определён логин пользователя AD.";
            return;
        }

        IsBusy = true;
        StatusMessage = $"Разблокировка учётной записи {login} в Active Directory...";
        try
        {
            await _activeDirectoryService.UnlockUserAsync(login, _settings);
            await _repository.MarkUserUnlockedAsync(login);

            target.IsAdUserLockedOut = false;
            AdUserItem? adUser = FindAdUserByLogin(login);
            if (adUser is not null)
            {
                adUser.IsLockedOut = false;
            }

            if (SelectedComputer?.Id == target.Id)
            {
                LoadInspectorFromComputer(target);
            }

            await _repository.AddHistoryEntryAsync(new ScanAndConnectHistoryItem
            {
                ComputerId = target.Id,
                HostName = target.HostName,
                IpAddress = target.IpAddress,
                ActionType = "UnlockAdUser",
                Method = "AD",
                UserLogin = login,
                Success = true,
                Details = $"Учётная запись {login} разблокирована в AD"
            });

            StatusMessage = $"Учётная запись {login} успешно разблокирована в Active Directory.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Ошибка разблокировки УЗ {login}: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task ConnectDefaultAsync(ComputerItem? item)
    {
        ComputerItem? target = item ?? SelectedComputer;
        bool usesGlobalDefault = RemoteLauncherService.IsDefaultMethodPlaceholder(target?.PreferredMethod);
        string effectiveMethod = RemoteLauncherService.ResolveMethod(
            target?.PreferredMethod,
            _settings.DefaultConnectMethod);
        return ExecuteConnectAsync(target, effectiveMethod, usesGlobalDefault);
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task ConnectAutoAsync(ComputerItem? item) => ConnectDefaultAsync(item);

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task ConnectTvAsync(ComputerItem? item) => ExecuteConnectAsync(item ?? SelectedComputer, "TV");

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task ConnectVncAsync(ComputerItem? item) => ExecuteConnectAsync(item ?? SelectedComputer, "VNC");

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task ConnectVncViewOnlyAsync(ComputerItem? item) => ExecuteConnectAsync(item ?? SelectedComputer, "VNCViewOnly");

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task ConnectRdpAsync(ComputerItem? item) => ExecuteConnectAsync(item ?? SelectedComputer, "RDP");

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task ConnectShareAsync(ComputerItem? item) => ExecuteConnectAsync(item ?? SelectedComputer, "Share");

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task WakeOnLanAsync(ComputerItem? item) => ExecuteConnectAsync(item ?? SelectedComputer, "WakeOnLan");

    [RelayCommand]
    private async Task RefreshSelectedComputerAsync(ComputerItem? item = null)
    {
        ComputerItem? target = item ?? SelectedComputer;
        if (target is null || IsBusy || IsScanning)
        {
            return;
        }

        IsBusy = true;
        StatusMessage = $"Обновление сведений о {target.HostName}...";
        try
        {
            bool isOnline = await _networkScannerService.ScanSingleComputerAsync(target, _settings);

            if (SelectedComputer?.Id == target.Id)
            {
                LoadInspectorFromComputer(target);
            }
            ApplyFilters();

            string userPart = string.IsNullOrWhiteSpace(target.DisplayUserLogin)
                ? "сессия не найдена"
                : $"пользователь: {target.DisplayUserLogin}";
            StatusMessage = $"{target.HostName}: {(isOnline ? "Онлайн" : "Оффлайн")} | TV: {(target.TeamViewerPortOpen ? "5938 OK" : "закрыт")} | VNC: {(target.VncPortOpen ? "5900 OK" : "закрыт")} | {userPart}";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Ошибка обновления {target.HostName}: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ExportCsvAsync()
    {
        List<ComputerItem> filtered = ComputersView.Cast<ComputerItem>().ToList();
        if (filtered.Count == 0)
        {
            StatusMessage = "Нет записей для экспорта в CSV";
            return;
        }

        string defaultName = $"GVRemoteControl_Computers_{DateTime.Now:yyyyMMdd_HHmm}.csv";
        string? filePath = _fileDialogService.ShowSaveCsvDialog(defaultName);
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return;
        }

        try
        {
            await _csvExportService.ExportAsync(filePath, filtered);
            StatusMessage = $"Экспортировано в CSV: {filtered.Count} ПК ({Path.GetFileName(filePath)})";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Ошибка экспорта в CSV: {ex.Message}";
        }
    }

    /// <summary>
    /// Handles Escape sequentially: close Inspector -> clear Search -> return false to minimize to tray.
    /// </summary>
    public bool TryHandleEscape()
    {
        if (IsInspectorOpen)
        {
            CloseInspector();
            return true;
        }

        if (!string.IsNullOrEmpty(SearchText))
        {
            SearchText = string.Empty;
            return true;
        }

        return false;
    }

    private void StartOrRestartAutoScanLoop()
    {
        _autoScanLoopCts?.Cancel();
        _autoScanLoopCts?.Dispose();
        _autoScanLoopCts = null;

        int intervalSeconds = _settings.AutoScanIntervalSeconds;
        if (intervalSeconds <= 0)
        {
            return;
        }

        _autoScanLoopCts = new CancellationTokenSource();
        CancellationToken token = _autoScanLoopCts.Token;

        _ = RunAutoScanLoopAsync(TimeSpan.FromSeconds(Math.Clamp(intervalSeconds, 10, 86400)), token);
    }

    private async Task RunAutoScanLoopAsync(TimeSpan interval, CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(interval);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken))
            {
                if (!IsBusy && !IsScanning && Computers.Count > 0)
                {
                    await RunNetworkScanAsync(isAutoScan: true);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown or timer reconfiguration.
        }
    }

    private async Task ExecuteConnectAsync(ComputerItem? item, string method, bool isFromGlobalDefault = false)
    {
        if (item is null || item.IsConnecting)
        {
            return;
        }

        string effectiveMethod = RemoteLauncherService.ResolveMethod(method, _settings.DefaultConnectMethod);
        string methodLabel = isFromGlobalDefault
            ? $"{effectiveMethod} (по умолчанию)"
            : effectiveMethod;

        item.IsConnecting = true;
        StatusMessage = $"Подключение к {item.HostName}: применён метод {methodLabel}...";
        try
        {
            var statusProgress = new Progress<string>(message => StatusMessage = $"[{methodLabel}] {message}");
            ConnectionLaunchResult result = await _launcherService.LaunchAsync(
                item,
                effectiveMethod,
                _settings,
                statusProgress);
            StatusMessage = $"[Метод: {methodLabel}] {result.Message}";
        }
        catch (Exception ex)
        {
            StatusMessage = $"[Метод: {methodLabel}] Ошибка запуска для {item.HostName}: {ex.Message}";
        }
        finally
        {
            item.IsConnecting = false;
        }
    }

    private async Task ReloadInventoryAsync()
    {
        List<ComputerItem> loadedComputers = await _repository.GetAllComputersAsync();
        List<AdUserItem> loadedUsers = await _repository.GetAllAdUsersAsync();

        Computers.Clear();
        foreach (ComputerItem pc in loadedComputers)
        {
            pc.GlobalDefaultMethod = _settings.DefaultConnectMethod;
            Computers.Add(pc);
        }

        AdUsers.Clear();
        var userMap = new Dictionary<string, AdUserItem>(StringComparer.OrdinalIgnoreCase);
        foreach (AdUserItem user in loadedUsers)
        {
            user.SamAccountName = LoginNormalizer.Normalize(user.SamAccountName);
            AdUsers.Add(user);
            if (!string.IsNullOrWhiteSpace(user.SamAccountName))
            {
                userMap[user.SamAccountName] = user;
            }
        }

        foreach (ComputerItem pc in Computers)
        {
            string normalizedCurrent = LoginNormalizer.Normalize(pc.CurrentUserLogin);
            if (!string.IsNullOrWhiteSpace(normalizedCurrent))
            {
                pc.CurrentUserLogin = normalizedCurrent;
                if (userMap.TryGetValue(normalizedCurrent, out AdUserItem? currentAdUser))
                {
                    pc.CurrentUserFullName = currentAdUser.DisplayName;
                }
            }

            string? normalizedPinned = LoginNormalizer.NormalizeOrNull(pc.PinnedUserLogin);
            if (normalizedPinned is not null)
            {
                pc.PinnedUserLogin = normalizedPinned;
                if (userMap.TryGetValue(normalizedPinned, out AdUserItem? pinnedAdUser))
                {
                    pc.PinnedUserFullName = pinnedAdUser.DisplayName;
                }
            }

            string effectiveLogin = !string.IsNullOrWhiteSpace(pc.PinnedUserLogin)
                ? pc.PinnedUserLogin
                : pc.CurrentUserLogin;
            if (!string.IsNullOrWhiteSpace(effectiveLogin) &&
                userMap.TryGetValue(effectiveLogin, out AdUserItem? effectiveUser))
            {
                pc.IsAdUserLockedOut = effectiveUser.IsLockedOut;
            }
        }

        FilteredAdUsersView.Refresh();

        string currentOu = SelectedOu;
        AvailableOus.Clear();
        AvailableOus.Add(AllDepartmentsOption);

        foreach (string dept in loadedComputers
            .Select(c => c.Department)
            .Where(d => !string.IsNullOrWhiteSpace(d))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(d => d, StringComparer.CurrentCultureIgnoreCase))
        {
            AvailableOus.Add(dept);
        }

        if (!_hasAppliedInitialOuFilter)
        {
            _hasAppliedInitialOuFilter = true;
            string? savedOu = _localConfigService?.Current.LastSelectedOuFilter;
            string? matchedSavedOu = !string.IsNullOrWhiteSpace(savedOu)
                ? AvailableOus.FirstOrDefault(o => string.Equals(o, savedOu, StringComparison.OrdinalIgnoreCase))
                : null;
            SelectedOu = matchedSavedOu ?? AllDepartmentsOption;
        }
        else
        {
            SelectedOu = AvailableOus.Contains(currentOu) ? currentOu : AllDepartmentsOption;
        }

        if (SelectedComputer is not null)
        {
            SelectedComputer = Computers.FirstOrDefault(c => c.Id == SelectedComputer.Id);
        }

        ApplyFilters();
    }

    private void LoadInspectorFromComputer(ComputerItem item)
    {
        string? normalizedPinned = LoginNormalizer.NormalizeOrNull(item.PinnedUserLogin);
        InspectorPinnedUser = item.IsUserPinned && !string.IsNullOrWhiteSpace(normalizedPinned)
            ? FindAdUserByLogin(normalizedPinned)
            : null;

        string effectiveLogin = LoginNormalizer.Normalize(
            !string.IsNullOrWhiteSpace(item.PinnedUserLogin) ? item.PinnedUserLogin : item.CurrentUserLogin);
        InspectorEffectiveAdUser = InspectorPinnedUser ?? FindAdUserByLogin(effectiveLogin);
        InspectorUserSearchText = string.Empty;
        IsUserSearchDropdownOpen = false;

        InspectorTeamViewerId = item.TeamViewerId;
        InspectorNote = item.Note;
        InspectorIsFavorite = item.IsFavorite;
        string normalizedMethod = RemoteLauncherService.IsDefaultMethodPlaceholder(item.PreferredMethod)
            ? RemoteLauncherService.DefaultMethodValue
            : item.PreferredMethod.Trim();
        InspectorPreferredMethod = AvailablePreferredMethods.Any(m =>
                string.Equals(m.Value, normalizedMethod, StringComparison.Ordinal))
            ? normalizedMethod
            : RemoteLauncherService.DefaultMethodValue;

        InspectorTvPassword = string.Empty;
        InspectorVncPassword = string.Empty;
        InspectorHasCustomTvPassword = item.HasCustomTvPassword;
        InspectorHasCustomVncPassword = item.HasCustomVncPassword;
        _clearInspectorTvPassword = false;
        _clearInspectorVncPassword = false;
    }

    private AdUserItem? FindAdUserByLogin(string? login)
    {
        string normalized = LoginNormalizer.Normalize(login);
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return null;
        }

        return AdUsers.FirstOrDefault(u =>
            string.Equals(LoginNormalizer.Normalize(u.SamAccountName), normalized, StringComparison.OrdinalIgnoreCase));
    }

    private async Task PersistPinnedUserSelectionAsync(ComputerItem target, AdUserItem user, string normalizedLogin)
    {
        try
        {
            await _repository.UpdateInspectorFieldsAsync(target);
            StatusMessage = $"Для {target.HostName} закреплён пользователь: {user.DisplayName} ({normalizedLogin})";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Ошибка сохранения закреплённого пользователя: {ex.Message}";
        }
    }

    private bool FilterAdUser(object obj)
    {
        if (obj is not AdUserItem user)
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(InspectorUserSearchText))
        {
            return true;
        }

        var variants = KeyboardLayoutConverter.GetSearchVariants(InspectorUserSearchText);
        return KeyboardLayoutConverter.ContainsAnyVariant(user.DisplayName, variants)
            || KeyboardLayoutConverter.ContainsAnyVariant(user.SamAccountName, variants)
            || KeyboardLayoutConverter.ContainsAnyVariant(user.Department, variants);
    }

    private void ApplyFilters()
    {
        ComputersView.Refresh();
        TotalCount = Computers.Count;
        OnlineCount = Computers.Count(c => c.IsOnline);
        VisibleCount = ComputersView.Cast<object>().Count();
    }

    private bool FilterComputer(object obj)
    {
        if (obj is not ComputerItem pc)
        {
            return false;
        }

        if (ActiveFilterChip == "Online" && !pc.IsOnline)
        {
            return false;
        }

        if (ActiveFilterChip == "Favorites" && !pc.IsFavorite)
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(SelectedOu) &&
            !string.Equals(SelectedOu, AllDepartmentsOption, StringComparison.Ordinal))
        {
            bool matchesDept = string.Equals(pc.Department, SelectedOu, StringComparison.OrdinalIgnoreCase)
                || pc.OuPath.Contains(SelectedOu, StringComparison.OrdinalIgnoreCase);
            if (!matchesDept)
            {
                return false;
            }
        }

        if (string.IsNullOrWhiteSpace(SearchText))
        {
            return true;
        }

        var variants = KeyboardLayoutConverter.GetSearchVariants(SearchText);
        return KeyboardLayoutConverter.ContainsAnyVariant(pc.HostName, variants)
            || KeyboardLayoutConverter.ContainsAnyVariant(pc.IpAddress, variants)
            || KeyboardLayoutConverter.ContainsAnyVariant(pc.DisplayUserFullName, variants)
            || KeyboardLayoutConverter.ContainsAnyVariant(pc.CurrentUserFullName, variants)
            || KeyboardLayoutConverter.ContainsAnyVariant(pc.PinnedUserFullName, variants)
            || KeyboardLayoutConverter.ContainsAnyVariant(pc.DisplayUserLogin, variants)
            || KeyboardLayoutConverter.ContainsAnyVariant(pc.CurrentUserLogin, variants)
            || KeyboardLayoutConverter.ContainsAnyVariant(pc.PinnedUserLogin, variants)
            || KeyboardLayoutConverter.ContainsAnyVariant(pc.Department, variants)
            || KeyboardLayoutConverter.ContainsAnyVariant(pc.OuPath, variants)
            || KeyboardLayoutConverter.ContainsAnyVariant(pc.Note, variants);
    }

    public void Dispose()
    {
        _autoScanLoopCts?.Cancel();
        _autoScanLoopCts?.Dispose();
        _autoScanLoopCts = null;

        _scanCts?.Cancel();
        _scanCts?.Dispose();
        _scanCts = null;
    }
}

public sealed record PreferredMethodOption(string Value, string DisplayName);

file static class ScanSummaryExtensions
{
    public static string CompletedText(this NetworkScanSummary summary, int total) =>
        $"{summary.TotalScanned}/{total}, онлайн: {summary.OnlineCount}";
}
