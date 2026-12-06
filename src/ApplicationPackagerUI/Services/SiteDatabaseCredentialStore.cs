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

    /// <summary>
    /// The entry of a site: the name of its folder. Before the per-site layout starts, the site code, which is the name that
    /// the first folder gets. The key is never empty, because Windows PowerShell 5.1 cannot read an empty JSON property name.
    /// </summary>
    private static string SiteKey(AppSettings settings) =>
        SiteContext.ActiveFolderName ?? ((settings.SiteCode ?? "").Trim() is { Length: > 0 } code ? code.ToUpperInvariant() : "default");

    private static SiteDatabaseAccountKind? Kind(AppSettings settings) => SiteDatabaseAccounts.Parse(settings.SiteDatabaseSignIn?.Account);

    private const string NoTargetMessage = "Another site database account needs the Discovery SQL Server or the SMS Provider host: enter one of the two boxes in Settings, ConfigMgr. The password is stored for that name. Nothing was read from the site database.";

    /// <summary>
    /// Why the account of <paramref name="settings"/> permits no connection and no stored password, or null: an account kind that this
    /// version does not know, or another account with no name that its password can be bound to.
    /// </summary>
    private static string? AccountProblem(AppSettings settings, string? sqlServer)
    {
        if (Kind(settings) is not { } kind)
            return $"The site settings name the site database account kind '{settings.SiteDatabaseSignIn?.Account?.Trim()}', which this version does not know. Nothing was read from the site database. The stored account and password stay. Use the version that saved them, or select a Site database account in Settings, ConfigMgr and save.";
        if (kind == SiteDatabaseAccountKind.SignedInAccount) return null;
        return string.IsNullOrWhiteSpace(sqlServer ?? settings.DiscoverySqlServer) && string.IsNullOrWhiteSpace(settings.ProviderMachine) ? NoTargetMessage : null;
    }

    private static byte[] Binding(AppSettings settings, string? sqlServer)
    {
        var account = Kind(settings) ?? SiteDatabaseAccountKind.SignedInAccount;
        var server = (sqlServer ?? settings.DiscoverySqlServer ?? "").Trim();
        var target = server.Length > 0 ? "server=" + server : "provider=" + (settings.ProviderMachine ?? "").Trim();
        return Encoding.UTF8.GetBytes(string.Join("\n", Purpose, (settings.SiteCode ?? "").Trim().ToUpperInvariant(), account.ToString(),
            (settings.SiteDatabaseSignIn?.UserName ?? "").Trim().ToUpperInvariant(), target.ToUpperInvariant()));
    }

    /// <summary>The stored protected value of the active site, or an empty text.</summary>
    public static string StoredValue(AppSettings settings) => settings.SiteDatabasePasswordsProtected?.GetValueOrDefault(SiteKey(settings)) ?? "";

    /// <summary>
    /// Protects the password for the account and the server of <paramref name="settings"/> and puts it in the settings. Nothing is trimmed.
    /// Stores nothing for an empty password or for settings that permit no connection.
    /// </summary>
    public static void Store(AppSettings settings, string password)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (string.IsNullOrEmpty(password) || AccountProblem(settings, null) is not null) return;
        var bytes = Encoding.UTF8.GetBytes(password);
        try
        {
            var value = Convert.ToBase64String(ProtectedData.Protect(bytes, Binding(settings, null), DataProtectionScope.CurrentUser));
            settings.SiteDatabasePasswordsProtected = new Dictionary<string, string>(settings.SiteDatabasePasswordsProtected ?? [], StringComparer.Ordinal)
            {
                [SiteKey(settings)] = value
            };
        }
        finally { Array.Clear(bytes); }
    }

    /// <summary>Removes the stored password of the active site.</summary>
    public static void Remove(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (settings.SiteDatabasePasswordsProtected is not { } stored) return;
        var left = new Dictionary<string, string>(stored, StringComparer.Ordinal);
        left.Remove(SiteKey(settings));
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
    public static bool HasPassword(AppSettings settings) =>
        AccountProblem(settings, null) is null && Unprotect(StoredValue(settings), Binding(settings, null)) is { Length: > 0 };

    /// <summary>
    /// The sign-in of the site database connection, or null for the signed-in account. <paramref name="sqlServer"/> is
    /// the SQL Server of the connection when it is not the stored one (the field of the Site Hygiene page). Settings that cannot be read,
    /// or that permit no connection, give a sign-in that refuses with the reason: the signed-in account is never used instead.
    /// </summary>
    public static SiteDatabaseSignIn? SignInFor(AppSettings settings, string? sqlServer = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (settings.ReadProblem is { } unread)
            return SiteDatabaseSignIn.Refused($"The settings cannot be read ({unread}), so the account of the site database connection is not known. Nothing was read from the site database. Close the program that holds the file or repair it. Save settings replaces the file and keeps a copy of it.");
        if (AccountProblem(settings, sqlServer) is { } problem) return SiteDatabaseSignIn.Refused(problem);
        var account = Kind(settings)!.Value;
        if (account == SiteDatabaseAccountKind.SignedInAccount) return null;
        var value = StoredValue(settings);
        var binding = Binding(settings, sqlServer);
        return new SiteDatabaseSignIn(account, settings.SiteDatabaseSignIn?.UserName ?? "", () => Unprotect(value, binding), value);
    }
}
