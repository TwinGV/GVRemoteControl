namespace GVRemoteControl.Models;

/// <summary>
/// Represents an Active Directory user record cached in SQLite.
/// </summary>
public sealed class AdUserItem
{
    public long Id { get; set; }
    public string SamAccountName { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string Department { get; set; } = string.Empty;
    public string Company { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string TelephoneNumber { get; set; } = string.Empty;
    public string OrganizationalUnit { get; set; } = string.Empty;
    public bool IsEnabled { get; set; } = true;
    public bool IsLockedOut { get; set; }
    public bool IsPasswordExpired { get; set; }
    public string LastLogonComputer { get; set; } = string.Empty;
    public DateTime SyncedAtUtc { get; set; } = DateTime.UtcNow;

    public string DisplayLabel =>
        string.IsNullOrWhiteSpace(SamAccountName)
            ? DisplayName
            : $"{DisplayName} ({SamAccountName})";

    public string SearchDisplayLabel
    {
        get
        {
            string baseLabel = DisplayLabel;
            return string.IsNullOrWhiteSpace(Department)
                ? baseLabel
                : $"{baseLabel} — {Department}";
        }
    }
}
