namespace GVRemoteControl.Models;

/// <summary>
/// Audit record of network scans, AD syncs, and remote connection attempts.
/// </summary>
public sealed class ScanAndConnectHistoryItem
{
    public long Id { get; set; }
    public long? ComputerId { get; set; }
    public string HostName { get; set; } = string.Empty;
    public string IpAddress { get; set; } = string.Empty;
    public string ActionType { get; set; } = string.Empty;
    public string Method { get; set; } = string.Empty;
    public string UserLogin { get; set; } = string.Empty;
    public bool Success { get; set; }
    public string Details { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
