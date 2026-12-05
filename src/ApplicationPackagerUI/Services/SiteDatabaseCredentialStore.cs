using System.Security.Cryptography;
using System.Text;
using ApplicationPackagerEngine.Services;
using ApplicationPackagerUI.Models;

namespace ApplicationPackagerUI.Services;

/// <summary>
/// The account of the site database connection. The account and the user name are site settings. The password is
/// protected with DPAPI for the current Windows user and stays in the global settings file, one entry for each site
/// folder: it never reaches a site file, a site export or an import. The protection is bound to the site code, the
/// account, the user name and the SQL Server (the SMS Provider while the SQL Server field is empty), so a changed or
/// imported setting never sends a stored password to another server or account.
/// </summary>
public static class SiteDatabaseCredentialStore
{
    private const string Purpose = "ApplicationPackager.SiteDatabase.Password";

    private static string SiteFolderKey => SiteContext.ActiveFolderName ?? "";

    private static byte[] Binding(AppSettings settings, string? sqlServer)
    {
        var account = SiteDatabaseAccounts.Parse(settings.SiteDatabaseSignIn?.Account);
        var server = (sqlServer ?? settings.DiscoverySqlServer ?? "").Trim();
        var target = server.Length > 0 ? "server=" + server : "provider=" + (settings.ProviderMachine ?? "").Trim();
        return Encoding.UTF8.GetBytes(string.Join("\n", Purpose, (settings.SiteCode ?? "").Trim().ToUpperInvariant(), account.ToString(),
            (settings.SiteDatabaseSignIn?.UserName ?? "").Trim().ToUpperInvariant(), target.ToUpperInvariant()));
    }

    /// <summary>The stored protected value of the active site, or an empty text.</summary>
    public static string StoredValue(AppSettings settings)
    {
        if (settings.SiteDatabasePasswordsProtected is not { } stored) return "";
        return stored.GetValueOrDefault(SiteFolderKey) ?? stored.GetValueOrDefault("") ?? "";
    }

    /// <summary>Protects the password for the account and the server of <paramref name="settings"/> and puts it in the settings. Nothing is trimmed.</summary>
    public static void Store(AppSettings settings, string password)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (string.IsNullOrEmpty(password)) return;
        var bytes = Encoding.UTF8.GetBytes(password);
        try
        {
            var value = Convert.ToBase64String(ProtectedData.Protect(bytes, Binding(settings, null), DataProtectionScope.CurrentUser));
            var stored = new Dictionary<string, string>(settings.SiteDatabasePasswordsProtected ?? [], StringComparer.Ordinal);
            // The entry of the single-site layout belongs to the site that is now active.
            stored.Remove("");
            stored[SiteFolderKey] = value;
            settings.SiteDatabasePasswordsProtected = stored;
        }
        finally { Array.Clear(bytes); }
    }

    /// <summary>Removes the stored password of the active site.</summary>
    public static void Remove(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (settings.SiteDatabasePasswordsProtected is not { } stored) return;
        var left = new Dictionary<string, string>(stored, StringComparer.Ordinal);
        left.Remove(SiteFolderKey);
        left.Remove("");
        settings.SiteDatabasePasswordsProtected = left.Count > 0 ? left : null;
    }

    /// <summary>
    /// The password, or null when none is stored, or when the stored one belongs to another Windows user, computer,
    /// site, account, user name or SQL Server.
    /// </summary>
    private static string? Unprotect(string protectedBase64, byte[] binding)
    {
        if (protectedBase64.Length == 0) return null;
        try
        {
            var plain = ProtectedData.Unprotect(Convert.FromBase64String(protectedBase64), binding, DataProtectionScope.CurrentUser);
            try { return Encoding.UTF8.GetString(plain); }
            finally { Array.Clear(plain); }
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException) { return null; }
    }

    /// <summary>True when the stored password fits the account and the server of <paramref name="settings"/>.</summary>
    public static bool HasPassword(AppSettings settings) => Unprotect(StoredValue(settings), Binding(settings, null)) is { Length: > 0 };

    /// <summary>
    /// The sign-in of the site database connection, or null for the signed-in account. <paramref name="sqlServer"/> is
    /// the SQL Server of the connection when it is not the stored one (the field of the Site Hygiene page).
    /// </summary>
    public static SiteDatabaseSignIn? SignInFor(AppSettings settings, string? sqlServer = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var account = SiteDatabaseAccounts.Parse(settings.SiteDatabaseSignIn?.Account);
        if (account == SiteDatabaseAccountKind.SignedInAccount) return null;
        var value = StoredValue(settings);
        var binding = Binding(settings, sqlServer);
        return new SiteDatabaseSignIn(account, settings.SiteDatabaseSignIn?.UserName ?? "", () => Unprotect(value, binding), value);
    }
}
