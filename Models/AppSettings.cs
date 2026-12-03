namespace GVRemoteControl.Models;

/// <summary>
/// Application settings persisted in SQLite. Passwords are stored encrypted with Windows DPAPI.
/// </summary>
public sealed class AppSettings
{
    public int Id { get; set; } = 1;
    public string Theme { get; set; } = "Dark";
    public string DefaultTvPasswordEncrypted { get; set; } = string.Empty;
    public string DefaultVncPasswordEncrypted { get; set; } = string.Empty;
    public string VncViewerPath { get; set; } = @"C:\Program Files\TightVNC\tvnviewer.exe";
    public string TeamViewerPath { get; set; } = @"C:\Program Files\TeamViewer\TeamViewer.exe";
    public string SubnetCidr { get; set; } = "192.168.10.0/24";
    public string AdDomain { get; set; } = "corp.local";
    public string AdSearchBaseDn { get; set; } = "DC=corp,DC=local";
    public int PingTimeoutMs { get; set; } = 400;
    public int PortCheckTimeoutMs { get; set; } = 350;
    public int ScanConcurrencyLimit { get; set; } = 32;
    public int AutoScanIntervalSeconds { get; set; } = 300;
    public string DefaultConnectMethod { get; set; } = "VNC";
    public bool AllowTeamViewerIdConnection { get; set; } = false;
    public bool EnableTvToVncFallback { get; set; } = true;
    public int TeamViewerWaitSeconds { get; set; } = 10;
    public bool MinimizeToTrayOnClose { get; set; } = true;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    public static int NormalizeTeamViewerWaitSeconds(int seconds) =>
        seconds is >= 2 and <= 60 ? seconds : 10;
}
