using System.Globalization;
using System.Text;
using System.Text.Json;

namespace ApplicationPackagerEngine.Services;

/// <summary>The account of the site database connection.</summary>
public enum SiteDatabaseAccountKind
{
    /// <summary>The Windows account that runs the application. The default.</summary>
    SignedInAccount,

    /// <summary>Another Windows account, used for the network connection to SQL Server only.</summary>
    WindowsAccount,

    /// <summary>A SQL Server login (SQL Server authentication).</summary>
    SqlLogin
}

/// <summary>The stored text of <see cref="SiteDatabaseAccountKind"/> and the rules for a user name.</summary>
public static class SiteDatabaseAccounts
{
    /// <summary>The longest SQL Server login name and password that SqlCredential accepts.</summary>
    public const int MaxSqlLength = 128;

    /// <summary>
    /// The kind that a stored text names; no text is the signed-in account. Null for a text that names no known kind, such as one that a
    /// later version wrote: such a setting is never read as another kind.
    /// </summary>
    public static SiteDatabaseAccountKind? Parse(string? value)
    {
        var text = value?.Trim() ?? "";
        if (text.Length == 0) return SiteDatabaseAccountKind.SignedInAccount;
        foreach (var kind in Enum.GetValues<SiteDatabaseAccountKind>())
            if (string.Equals(kind.ToString(), text, StringComparison.OrdinalIgnoreCase)) return kind;
        return null;
    }

    /// <summary>What is wrong with the user name, or null. The signed-in account needs none.</summary>
    public static string? UserNameProblem(SiteDatabaseAccountKind account, string? userName)
    {
        if (account == SiteDatabaseAccountKind.SignedInAccount) return null;
        var user = userName?.Trim() ?? "";
        if (user.Length == 0) return "Enter the user name of the site database account.";
        if (user.Any(char.IsControl)) return "The user name of the site database account holds a control character.";
        if (account == SiteDatabaseAccountKind.SqlLogin)
            return user.Length > MaxSqlLength ? $"A SQL Server login name has at most {MaxSqlLength.ToString(CultureInfo.InvariantCulture)} characters." : null;
        var slash = user.IndexOf('\\');
        var valid = slash >= 0
            ? slash > 0 && slash < user.Length - 1 && user.IndexOf('\\', slash + 1) < 0
            : user.IndexOf('@') is var at && at > 0 && at < user.Length - 1;
        return valid ? null : @"Enter a Windows user name as DOMAIN\user or user@domain.";
    }
}

/// <summary>
/// A site database account that is not the signed-in one. A connection with the signed-in account has no
/// instance: every <c>SignIn</c> property is then null. The password is read only when a connection starts,
/// goes to the child process on standard input and is in no script, no argument and no message.
/// Two instances are equal when the account, the user name and the stamp of the stored password are equal.
/// </summary>
public sealed class SiteDatabaseSignIn : IEquatable<SiteDatabaseSignIn>
{
    internal const string ScriptResource = "ApplicationPackagerEngine.Services.DiscoveryScripts.SiteDatabaseSignIn.ps1";
    private const string Mask = "[redacted]";

    private readonly Func<string?> _readPassword;

    /// <param name="account">Another Windows account or a SQL Server login.</param>
    /// <param name="userName">The user name or login name.</param>
    /// <param name="readPassword">The stored password, or null when none is stored for this account and server.</param>
    /// <param name="stamp">A text that changes with the stored password and holds nothing of it in clear, such as the protected value.</param>
    public SiteDatabaseSignIn(SiteDatabaseAccountKind account, string userName, Func<string?> readPassword, string stamp = "")
    {
        if (account == SiteDatabaseAccountKind.SignedInAccount)
            throw new ArgumentException("The signed-in account has no sign-in object.", nameof(account));
        Account = account;
        UserName = userName?.Trim() ?? "";
        _readPassword = readPassword ?? throw new ArgumentNullException(nameof(readPassword));
        Stamp = stamp ?? "";
    }

    private SiteDatabaseSignIn(string refusal)
    {
        Account = SiteDatabaseAccountKind.WindowsAccount;
        UserName = "";
        _readPassword = () => null;
        Stamp = refusal;
        Refusal = refusal;
    }

    /// <summary>
    /// The sign-in of settings that must not open the site database, such as settings that cannot be read. A connection with it fails with
    /// <paramref name="reason"/> before it starts; it never becomes the signed-in account.
    /// </summary>
    public static SiteDatabaseSignIn Refused(string reason) => new(reason ?? throw new ArgumentNullException(nameof(reason)));

    /// <summary>Why no connection starts, or null.</summary>
    public string? Refusal { get; }

    public SiteDatabaseAccountKind Account { get; }
    public string UserName { get; }
    public string Stamp { get; }

    /// <summary>The words for the account in a message.</summary>
    public string Description => Account == SiteDatabaseAccountKind.SqlLogin ? $"the SQL Server login {UserName}" : $"the Windows account {UserName}";

    /// <summary>
    /// The password for one connection. A missing password or a wrong user name is a failure before any
    /// connection: the signed-in account is never used instead.
    /// </summary>
    internal string ReadPassword(string server)
    {
        if (Refusal is not null) throw new DiscoveryException(Refusal);
        if (SiteDatabaseAccounts.UserNameProblem(Account, UserName) is { } problem)
            throw new DiscoveryException($"{problem} Correct it in {DiscoveryService.SettingsLocation}.");
        var password = _readPassword();
        if (string.IsNullOrEmpty(password))
            throw new DiscoveryException($"No password is stored for {Description} on SQL Server {server}. A stored password is for one account and one SQL Server only. Enter it in {DiscoveryService.SettingsLocation}. Nothing was read: the signed-in account is not used instead.");
        if (Account == SiteDatabaseAccountKind.SqlLogin && password.Length > SiteDatabaseAccounts.MaxSqlLength)
            throw new DiscoveryException($"A SQL Server password has at most {SiteDatabaseAccounts.MaxSqlLength.ToString(CultureInfo.InvariantCulture)} characters. Correct it in {DiscoveryService.SettingsLocation}.");
        return password;
    }

    /// <summary>The mask of a run that sent this password, or null for a run that sent none.</summary>
    internal static Func<string, string>? MaskOf(string? password) => password is null ? null : text => Scrub(text, password);

    /// <summary>The line that the script reads from standard input.</summary>
    internal static string InputLine(string password) => Convert.ToBase64String(Encoding.UTF8.GetBytes(password));

    /// <summary>
    /// The text without the password. No part of the application puts it in a text; this guards a text that
    /// comes back from the child process or the server, and is applied to that text only, so a password that is
    /// a common word does not change the words of the application. A password shorter than 4 characters is not
    /// replaced, because it would replace ordinary text.
    /// </summary>
    internal static string Scrub(string text, string password)
    {
        if (password.Length < 4) return text;
        return text.Replace(password, Mask, StringComparison.Ordinal).Replace(InputLine(password), Mask, StringComparison.Ordinal);
    }

    /// <summary>The script text that goes ahead of a site database script for this account. It holds the user name, never the password.</summary>
    internal string ScriptPrefix()
    {
        var sb = new StringBuilder();
        sb.Append("$SiteSignInAccount = ").AppendLine(PowerShellLiteral.SingleQuoted(Account == SiteDatabaseAccountKind.SqlLogin ? "Sql" : "Windows"));
        sb.Append("$SiteSignInUser = ").AppendLine(PowerShellLiteral.SingleQuoted(UserName));
        sb.AppendLine(DiscoveryService.ReadResource(ScriptResource));
        return sb.ToString();
    }

    /// <summary>The message for a sign-in error line of a site database script.</summary>
    internal string Message(JsonElement line, string server, Func<string, string>? mask = null)
    {
        string Read(string name) => line.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
        string Child(string name) => mask is null ? Read(name) : mask(Read(name));
        var code = line.TryGetProperty("code", out var c) && c.TryGetInt32(out var number) ? number : 0;
        var detail = DiscoveryService.OneLine(Child("detail"));
        return Read("reason") switch
        {
            "read" => $"The script did not receive the password of {Description}. Nothing was read.",
            "logon" => $"Windows did not accept the sign-in of {Description} (Windows error {code.ToString(CultureInfo.InvariantCulture)}{(detail.Length > 0 ? ": " + detail : "")}). Check the user name and the password in {DiscoveryService.SettingsLocation}.",
            "sameLogin" => $"SQL Server {server} saw the account {Child("login")}, not {Description}. Windows did not use that account for this connection, and SQL Server saw the signed-in account. Nothing was read. Check the user name, the password and the SQL Server name, use a SQL Server login, or run the app as that account.",
            _ => $"The sign-in of {Description} could not be prepared{(detail.Length > 0 ? ": " + detail : "")}. Check that application control allows Windows PowerShell to compile code."
        };
    }

    public bool Equals(SiteDatabaseSignIn? other) =>
        other is not null && Account == other.Account && string.Equals(UserName, other.UserName, StringComparison.Ordinal) && string.Equals(Stamp, other.Stamp, StringComparison.Ordinal);

    public override bool Equals(object? obj) => Equals(obj as SiteDatabaseSignIn);

    public override int GetHashCode() => HashCode.Combine(Account, UserName, Stamp);

    public override string ToString() => $"{Account} {UserName}";
}
