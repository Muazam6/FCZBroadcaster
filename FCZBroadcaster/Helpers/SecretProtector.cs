using System;
using System.Security.Cryptography;
using System.Text;

namespace FCZBroadcaster.Helpers
{
    /// <summary>
    /// Encrypts secrets (stream passwords) for the current Windows user with DPAPI,
    /// so settings.json never contains them in plain text.
    /// </summary>
    public static class SecretProtector
    {
        private const string Prefix = "dpapi:";
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("FCZBroadcaster.StreamServer.v1");

        public static string? Protect(string? plain)
        {
            if (string.IsNullOrEmpty(plain))
                return string.Empty;
            try
            {
                if (!OperatingSystem.IsWindows())
                    return null;
                byte[] data = ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), Entropy, DataProtectionScope.CurrentUser);
                return Prefix + Convert.ToBase64String(data);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"DPAPI protect failed: {ex.Message}");
                return null;
            }
        }

        /// <summary>Returns the plain text, or null if it can't be decrypted (e.g. settings copied from another PC/user).</summary>
        public static string? Unprotect(string? stored)
        {
            if (string.IsNullOrEmpty(stored))
                return string.Empty;
            if (!stored.StartsWith(Prefix, StringComparison.Ordinal))
                return stored; // tolerate a plain value
            try
            {
                if (!OperatingSystem.IsWindows())
                    return null;
                byte[] data = Convert.FromBase64String(stored.Substring(Prefix.Length));
                return Encoding.UTF8.GetString(ProtectedData.Unprotect(data, Entropy, DataProtectionScope.CurrentUser));
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"DPAPI unprotect failed: {ex.Message}");
                return null;
            }
        }
    }
}
