namespace GVRemoteControl.Helpers;

/// <summary>
/// Normalizes domain/UPN user logins by trimming whitespace, removing DOMAIN\ prefixes,
/// and stripping @domain.tld UPN suffixes.
/// </summary>
public static class LoginNormalizer
{
    public static string Normalize(string? rawLogin)
    {
        if (string.IsNullOrWhiteSpace(rawLogin))
        {
            return string.Empty;
        }

        string value = rawLogin.Trim();

        int slashIndex = value.LastIndexOf('\\');
        if (slashIndex >= 0)
        {
            value = slashIndex < value.Length - 1
                ? value[(slashIndex + 1)..]
                : string.Empty;
        }

        int atIndex = value.IndexOf('@');
        if (atIndex >= 0)
        {
            value = value[..atIndex];
        }

        return value.Trim();
    }

    public static string? NormalizeOrNull(string? rawLogin)
    {
        string normalized = Normalize(rawLogin);
        return string.IsNullOrEmpty(normalized) ? null : normalized;
    }
}
