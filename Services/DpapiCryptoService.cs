using System.Security.Cryptography;
using System.Text;

namespace GVRemoteControl.Services;

/// <summary>
/// Provides DPAPI-based encryption and decryption bound to the current Windows user.
/// </summary>
public sealed class DpapiCryptoService
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("RemoteAdminTool.DPAPI.v1");

    /// <summary>
    /// Encrypts plaintext using Windows DPAPI (CurrentUser scope) and returns a Base64 string.
    /// </summary>
    public string Encrypt(string? plainText)
    {
        if (string.IsNullOrEmpty(plainText))
        {
            return string.Empty;
        }

        byte[] plainBytes = Encoding.UTF8.GetBytes(plainText);
        byte[] encryptedBytes = ProtectedData.Protect(plainBytes, Entropy, DataProtectionScope.CurrentUser);
        return Convert.ToBase64String(encryptedBytes);
    }

    /// <summary>
    /// Decrypts a DPAPI Base64 payload for the current Windows user.
    /// </summary>
    public string Decrypt(string? cipherTextBase64)
    {
        return TryDecrypt(cipherTextBase64, out string plainText) ? plainText : string.Empty;
    }

    /// <summary>
    /// Attempts to decrypt a DPAPI Base64 payload, returning false if empty or invalid.
    /// </summary>
    public bool TryDecrypt(string? cipherTextBase64, out string plainText)
    {
        plainText = string.Empty;
        if (string.IsNullOrWhiteSpace(cipherTextBase64))
        {
            return false;
        }

        try
        {
            byte[] cipherBytes = Convert.FromBase64String(cipherTextBase64.Trim());
            byte[] plainBytes = ProtectedData.Unprotect(cipherBytes, Entropy, DataProtectionScope.CurrentUser);
            plainText = Encoding.UTF8.GetString(plainBytes);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
        catch (CryptographicException)
        {
            return false;
        }
    }
}
