using CommunityToolkit.Mvvm.ComponentModel;

namespace GVRemoteControl.Models;

/// <summary>
/// Represents a managed workstation or server stored in the local inventory.
/// </summary>
public partial class ComputerItem : ObservableObject
{
    public long Id { get; set; }

    [ObservableProperty]
    private string _hostName = string.Empty;

    [ObservableProperty]
    private string _ipAddress = string.Empty;

    [ObservableProperty]
    private string _macAddress = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OrganizationalUnit))]
    private string _department = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DistinguishedName))]
    private string _ouPath = string.Empty;

    [ObservableProperty]
    private bool _isOnline;

    [ObservableProperty]
    private DateTime? _lastSeenUtc;

    [ObservableProperty]
    private bool _isFavorite;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayUserLogin))]
    [NotifyPropertyChangedFor(nameof(DetectedUserLogin))]
    private string _currentUserLogin = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayUserFullName))]
    private string _currentUserFullName = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayUserLogin))]
    [NotifyPropertyChangedFor(nameof(AssignedUserLogin))]
    private string? _pinnedUserLogin;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayUserFullName))]
    private string? _pinnedUserFullName;

    [ObservableProperty]
    private bool _isUserPinned;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SessionStatusLabel))]
    private string _userSessionStatus = "Offline";

    [ObservableProperty]
    private bool _isAdUserLockedOut;

    [ObservableProperty]
    private string _teamViewerId = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTvAvailable))]
    private bool _teamViewerPortOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsVncAvailable))]
    private bool _vncPortOpen;

    [ObservableProperty]
    private bool _rdpPortOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCustomTvPassword))]
    private string _encryptedTvPassword = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCustomVncPassword))]
    private string _encryptedVncPassword = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Notes))]
    private string _note = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EffectiveProtocolBadge))]
    [NotifyPropertyChangedFor(nameof(ConnectButtonToolTip))]
    private string _preferredMethod = "Default";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EffectiveProtocolBadge))]
    [NotifyPropertyChangedFor(nameof(ConnectButtonToolTip))]
    private string _globalDefaultMethod = "VNC";

    [ObservableProperty]
    private bool _isConnecting;

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    [ObservableProperty]
    private DateTime _updatedAtUtc = DateTime.UtcNow;

    public string OrganizationalUnit
    {
        get => Department;
        set => Department = value;
    }

    public string DistinguishedName
    {
        get => OuPath;
        set => OuPath = value;
    }

    public string DetectedUserLogin
    {
        get => CurrentUserLogin;
        set => CurrentUserLogin = value;
    }

    public string? AssignedUserLogin
    {
        get => PinnedUserLogin;
        set => PinnedUserLogin = value;
    }

    public bool IsTvAvailable
    {
        get => TeamViewerPortOpen;
        set => TeamViewerPortOpen = value;
    }

    public bool IsVncAvailable
    {
        get => VncPortOpen;
        set => VncPortOpen = value;
    }

    public string Notes
    {
        get => Note;
        set => Note = value;
    }

    public string DisplayUserFullName =>
        !string.IsNullOrWhiteSpace(PinnedUserFullName)
            ? PinnedUserFullName
            : CurrentUserFullName;

    public string DisplayUserLogin =>
        !string.IsNullOrWhiteSpace(PinnedUserLogin)
            ? PinnedUserLogin
            : CurrentUserLogin;

    public bool HasCustomTvPassword => !string.IsNullOrWhiteSpace(EncryptedTvPassword);

    public bool HasCustomVncPassword => !string.IsNullOrWhiteSpace(EncryptedVncPassword);

    public string SessionStatusLabel => UserSessionStatus switch
    {
        "Active" => "Активна",
        "Disconnected" => "Отключена",
        "Locked" => "Экран заблок.",
        "Offline" => "Нет сессии",
        _ => string.IsNullOrWhiteSpace(UserSessionStatus) ? "Нет данных" : UserSessionStatus
    };

    public string EffectiveProtocolBadge
    {
        get
        {
            string resolved = ResolveEffectiveMethod();
            return resolved.ToUpperInvariant() switch
            {
                "TV" => "TV",
                "VNC" => "VNC",
                "VNCVIEWONLY" => "VNC RO",
                "RDP" => "RDP",
                "SHARE" => "C$",
                _ => "VNC"
            };
        }
    }

    public string ConnectButtonToolTip
    {
        get
        {
            bool isIndividual = !IsDefaultPlaceholder(PreferredMethod);
            string resolved = ResolveEffectiveMethod();
            string friendlyName = resolved.ToUpperInvariant() switch
            {
                "TV" => "TeamViewer",
                "VNC" => "TightVNC",
                "VNCVIEWONLY" => "TightVNC (только просмотр)",
                "RDP" => "RDP",
                "SHARE" => @"Шара \\ПК\c$",
                _ => resolved
            };

            return isIndividual
                ? $"Подключить по умолчанию ({friendlyName} — индивидуально)"
                : $"Подключить по умолчанию ({friendlyName})";
        }
    }

    private string ResolveEffectiveMethod()
    {
        if (!IsDefaultPlaceholder(PreferredMethod))
        {
            return PreferredMethod.Trim();
        }

        if (!IsDefaultPlaceholder(GlobalDefaultMethod))
        {
            return GlobalDefaultMethod.Trim();
        }

        return "VNC";
    }

    private static bool IsDefaultPlaceholder(string? method)
    {
        if (string.IsNullOrWhiteSpace(method))
        {
            return true;
        }

        string trimmed = method.Trim();
        return string.Equals(trimmed, "Default", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "Auto", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "По умолчанию", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "По умолчанию (из настроек)", StringComparison.OrdinalIgnoreCase);
    }
}
