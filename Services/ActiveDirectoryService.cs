using System.DirectoryServices;
using System.DirectoryServices.AccountManagement;
using System.Text;
using GVRemoteControl.Helpers;
using GVRemoteControl.Models;

namespace GVRemoteControl.Services;

public sealed record AdComputerRecord(
    string HostName,
    string DnsHostName,
    string DistinguishedName,
    string OrganizationalUnit);

public sealed record AdSyncResult(
    IReadOnlyList<AdComputerRecord> Computers,
    IReadOnlyList<AdUserItem> Users,
    string DomainLabel);

/// <summary>
/// Queries Active Directory computers and users via DirectorySearcher and unlocks AD accounts.
/// </summary>
public sealed class ActiveDirectoryService
{
    private const int UfAccountDisable = 0x0002;
    private const int UfLockout = 0x0010;
    private const int UfPasswordExpired = 0x800000;

    public async Task<AdSyncResult> SyncAsync(
        AppSettings settings,
        CancellationToken cancellationToken = default)
    {
        return await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();

            (string ldapPath, string domainLabel) = ResolveSearchRoot(settings);
            using var searchRoot = string.IsNullOrWhiteSpace(ldapPath)
                ? new DirectoryEntry()
                : new DirectoryEntry(ldapPath);

            // Force early bind validation so unreachable DC or auth failure surfaces clearly.
            _ = searchRoot.NativeObject;

            List<AdComputerRecord> computers = QueryComputers(searchRoot, cancellationToken);
            List<AdUserItem> users = QueryUsers(searchRoot, cancellationToken);

            return new AdSyncResult(computers, users, domainLabel);
        }, cancellationToken);
    }

    public async Task UnlockUserAsync(
        string samAccountName,
        AppSettings settings,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(samAccountName))
        {
            throw new ArgumentException("Не указан логин пользователя для разблокировки.", nameof(samAccountName));
        }

        string cleanLogin = LoginNormalizer.Normalize(samAccountName);
        if (string.IsNullOrWhiteSpace(cleanLogin))
        {
            throw new ArgumentException("Не указан логин пользователя для разблокировки.", nameof(samAccountName));
        }

        await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();

            using PrincipalContext context = !string.IsNullOrWhiteSpace(settings.AdDomain)
                ? new PrincipalContext(ContextType.Domain, settings.AdDomain.Trim())
                : new PrincipalContext(ContextType.Domain);

            using UserPrincipal? user = UserPrincipal.FindByIdentity(
                context,
                IdentityType.SamAccountName,
                cleanLogin);

            if (user is null)
            {
                throw new InvalidOperationException(
                    $"Пользователь '{cleanLogin}' не найден в Active Directory.");
            }

            if (user.IsAccountLockedOut())
            {
                user.UnlockAccount();
                user.Save();
            }
        }, cancellationToken);
    }

    private static (string LdapPath, string DomainLabel) ResolveSearchRoot(AppSettings settings)
    {
        string domain = settings.AdDomain.Trim();
        string baseDn = settings.AdSearchBaseDn.Trim();

        if (!string.IsNullOrWhiteSpace(baseDn))
        {
            string path = string.IsNullOrWhiteSpace(domain)
                ? $"LDAP://{baseDn}"
                : $"LDAP://{domain}/{baseDn}";
            string label = string.IsNullOrWhiteSpace(domain) ? baseDn : domain;
            return (path, label);
        }

        if (!string.IsNullOrWhiteSpace(domain))
        {
            return ($"LDAP://{domain}", domain);
        }

        using var rootDse = new DirectoryEntry("LDAP://RootDSE");
        string? defaultNamingContext = rootDse.Properties["defaultNamingContext"]?.Value?.ToString();
        if (string.IsNullOrWhiteSpace(defaultNamingContext))
        {
            return (string.Empty, Environment.UserDomainName);
        }

        return ($"LDAP://{defaultNamingContext}", defaultNamingContext);
    }

    private static List<AdComputerRecord> QueryComputers(
        DirectoryEntry searchRoot,
        CancellationToken cancellationToken)
    {
        using var searcher = new DirectorySearcher(searchRoot)
        {
            Filter = "(objectClass=computer)",
            SearchScope = SearchScope.Subtree,
            PageSize = 1000
        };

        searcher.PropertiesToLoad.Add("name");
        searcher.PropertiesToLoad.Add("cn");
        searcher.PropertiesToLoad.Add("sAMAccountName");
        searcher.PropertiesToLoad.Add("dNSHostName");
        searcher.PropertiesToLoad.Add("distinguishedName");
        searcher.PropertiesToLoad.Add("userAccountControl");

        var list = new List<AdComputerRecord>();
        using SearchResultCollection results = searcher.FindAll();
        foreach (SearchResult result in results)
        {
            cancellationToken.ThrowIfCancellationRequested();

            int uac = GetInt32Property(result, "userAccountControl");
            if ((uac & UfAccountDisable) != 0)
            {
                continue;
            }

            string name = GetStringProperty(result, "name");
            string cn = GetStringProperty(result, "cn");
            string sam = GetStringProperty(result, "sAMAccountName");
            string dnsHostName = GetStringProperty(result, "dNSHostName");
            string dn = GetStringProperty(result, "distinguishedName");

            string hostName = !string.IsNullOrWhiteSpace(name)
                ? name
                : !string.IsNullOrWhiteSpace(cn)
                    ? cn
                    : !string.IsNullOrWhiteSpace(sam)
                        ? sam.TrimEnd('$').Trim()
                        : dnsHostName;

            if (string.IsNullOrWhiteSpace(hostName))
            {
                continue;
            }

            string readableOu = ExtractOrganizationalUnit(dn);
            list.Add(new AdComputerRecord(hostName, dnsHostName, dn, readableOu));
        }

        return list;
    }

    private static List<AdUserItem> QueryUsers(
        DirectoryEntry searchRoot,
        CancellationToken cancellationToken)
    {
        using var searcher = new DirectorySearcher(searchRoot)
        {
            Filter = "(&(objectCategory=person)(objectClass=user))",
            SearchScope = SearchScope.Subtree,
            PageSize = 1000
        };

        searcher.PropertiesToLoad.Add("sAMAccountName");
        searcher.PropertiesToLoad.Add("displayName");
        searcher.PropertiesToLoad.Add("department");
        searcher.PropertiesToLoad.Add("company");
        searcher.PropertiesToLoad.Add("title");
        searcher.PropertiesToLoad.Add("telephoneNumber");
        searcher.PropertiesToLoad.Add("lockoutTime");
        searcher.PropertiesToLoad.Add("msDS-User-Account-Control-Computed");
        searcher.PropertiesToLoad.Add("userAccountControl");
        searcher.PropertiesToLoad.Add("distinguishedName");
        searcher.PropertiesToLoad.Add("mail");

        var list = new List<AdUserItem>();
        using SearchResultCollection results = searcher.FindAll();
        foreach (SearchResult result in results)
        {
            cancellationToken.ThrowIfCancellationRequested();

            string sam = LoginNormalizer.Normalize(GetStringProperty(result, "sAMAccountName"));
            if (string.IsNullOrWhiteSpace(sam))
            {
                continue;
            }

            string displayName = GetStringProperty(result, "displayName");
            string dn = GetStringProperty(result, "distinguishedName");
            long lockoutTime = GetInt64Property(result, "lockoutTime");
            int uac = GetInt32Property(result, "userAccountControl");
            int computedUac = GetInt32Property(result, "msDS-User-Account-Control-Computed");

            bool isLockedOut = (computedUac & UfLockout) != 0 || lockoutTime > 0;
            bool isPasswordExpired = (computedUac & UfPasswordExpired) != 0;
            bool isEnabled = (uac & UfAccountDisable) == 0;

            list.Add(new AdUserItem
            {
                SamAccountName = sam,
                DisplayName = string.IsNullOrWhiteSpace(displayName) ? sam : displayName.Trim(),
                Department = GetStringProperty(result, "department"),
                Company = GetStringProperty(result, "company"),
                Title = GetStringProperty(result, "title"),
                Email = GetStringProperty(result, "mail"),
                TelephoneNumber = GetStringProperty(result, "telephoneNumber"),
                OrganizationalUnit = ExtractOrganizationalUnit(dn),
                IsEnabled = isEnabled,
                IsLockedOut = isLockedOut,
                IsPasswordExpired = isPasswordExpired,
                SyncedAtUtc = DateTime.UtcNow
            });
        }

        return list;
    }

    public static string ExtractOrganizationalUnit(string? distinguishedName)
    {
        if (string.IsNullOrWhiteSpace(distinguishedName))
        {
            return string.Empty;
        }

        List<string> parts = SplitDistinguishedName(distinguishedName);
        var ouValues = new List<string>();
        string? containerFallback = null;

        foreach (string part in parts)
        {
            if (part.StartsWith("OU=", StringComparison.OrdinalIgnoreCase))
            {
                string val = UnescapeDnValue(part[3..].Trim());
                if (!string.IsNullOrWhiteSpace(val))
                {
                    ouValues.Add(val);
                }
            }
            else if (containerFallback is null &&
                     part.StartsWith("CN=", StringComparison.OrdinalIgnoreCase))
            {
                // Skip the object's own CN (first RDN) and keep parent container CN if no OU exists.
                if (parts.IndexOf(part) > 0)
                {
                    containerFallback = UnescapeDnValue(part[3..].Trim());
                }
            }
        }

        if (ouValues.Count == 0)
        {
            return containerFallback ?? string.Empty;
        }

        ouValues.Reverse();
        return string.Join(" / ", ouValues);
    }

    private static List<string> SplitDistinguishedName(string dn)
    {
        var segments = new List<string>();
        var current = new StringBuilder();
        bool escaping = false;

        foreach (char ch in dn)
        {
            if (escaping)
            {
                current.Append(ch);
                escaping = false;
                continue;
            }

            if (ch == '\\')
            {
                current.Append(ch);
                escaping = true;
                continue;
            }

            if (ch == ',')
            {
                segments.Add(current.ToString().Trim());
                current.Clear();
                continue;
            }

            current.Append(ch);
        }

        if (current.Length > 0)
        {
            segments.Add(current.ToString().Trim());
        }

        return segments;
    }

    private static string UnescapeDnValue(string value) =>
        value.Replace("\\,", ",", StringComparison.Ordinal)
             .Replace("\\+", "+", StringComparison.Ordinal)
             .Replace("\\\"", "\"", StringComparison.Ordinal)
             .Replace("\\\\", "\\", StringComparison.Ordinal);

    private static string GetStringProperty(SearchResult result, string propertyName)
    {
        if (!result.Properties.Contains(propertyName) || result.Properties[propertyName].Count == 0)
        {
            return string.Empty;
        }

        return result.Properties[propertyName][0]?.ToString()?.Trim() ?? string.Empty;
    }

    private static int GetInt32Property(SearchResult result, string propertyName)
    {
        if (!result.Properties.Contains(propertyName) || result.Properties[propertyName].Count == 0)
        {
            return 0;
        }

        object? raw = result.Properties[propertyName][0];
        return raw is null ? 0 : Convert.ToInt32(raw);
    }

    private static long GetInt64Property(SearchResult result, string propertyName)
    {
        if (!result.Properties.Contains(propertyName) || result.Properties[propertyName].Count == 0)
        {
            return 0;
        }

        object? raw = result.Properties[propertyName][0];
        return raw is null ? 0 : Convert.ToInt64(raw);
    }
}
