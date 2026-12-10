using System.Security.Cryptography;
using System.Text;

namespace LeagueCfg.Storage;

/// <summary>DPAPI encryption bound to the current Windows user (SPEC §4).</summary>
public static class Secrets
{
    private static readonly byte[] Entropy = "leaguecfg.v1"u8.ToArray();

    public static string Protect(string plain) =>
        Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), Entropy, DataProtectionScope.CurrentUser));

    public static string Unprotect(string protectedBase64) =>
        Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(protectedBase64), Entropy, DataProtectionScope.CurrentUser));
}
