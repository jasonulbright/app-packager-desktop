using ApplicationPackagerEngine.Services;
using ApplicationPackagerUI.Models;
using ApplicationPackagerUI.Services;

namespace ApplicationPackagerUI.ViewModels.Pages;

/// <summary>
/// The Discover unmanaged software fields of the Settings page: the source, the SQL overrides, the account
/// of the site database connection and the dismissed list. Written to the store only by Save Settings.
/// </summary>
public sealed partial class DiscoverySettingsEditor : ObservableObject
{
    [ObservableProperty] private string _source = DiscoverySources.SqlDatabase;
    [ObservableProperty] private string _sqlServer = "";
    [ObservableProperty] private string _sqlDatabase = "";
    [ObservableProperty] private bool _encryptConnection;
    [ObservableProperty] private bool _trustServerCertificate;
    [ObservableProperty] private int _dismissedCount;
    [ObservableProperty] private bool _clearPending;
    [ObservableProperty] private string _account = nameof(SiteDatabaseAccountKind.SignedInAccount);
    [ObservableProperty] private string _userName = "";
    /// <summary>A password that the operator typed and has not saved. Empty keeps the stored one.</summary>
    [ObservableProperty] private string _password = "";

    /// <summary>The account, user name and SQL Server that the stored password fits; null while none is stored.</summary>
    private (string Account, string UserName, string SqlServer)? _storedFor;

    /// <summary>The SMS Provider host of the page: with an empty SQL Server, a stored password is bound to it.</summary>
    [ObservableProperty] private string _providerMachine = "";

    /// <summary>The stored account of a kind that this version does not know; it stays as stored until the user selects an account.</summary>
    private SiteDatabaseSignInSettings? _unknownAccount;

    /// <summary>True while no known account is selected in place of a stored kind that this version does not know.</summary>
    private bool KeepsUnknownAccount => _unknownAccount is not null && (string.IsNullOrEmpty(Account) || SiteDatabaseAccounts.Parse(Account) is null);

    private SiteDatabaseAccountKind AccountKind => SiteDatabaseAccounts.Parse(Account) ?? SiteDatabaseAccountKind.SignedInAccount;

    public bool UsesOtherAccount => AccountKind != SiteDatabaseAccountKind.SignedInAccount;

    public string UserNamePlaceholder => AccountKind == SiteDatabaseAccountKind.SqlLogin ? "SQL Server login name" : @"DOMAIN\user or user@domain";

    private bool StoredPasswordFits => _storedFor is { } s && s.Account == Account
        && string.Equals(s.UserName, (UserName ?? "").Trim(), StringComparison.OrdinalIgnoreCase)
        && string.Equals(s.SqlServer, (SqlServer ?? "").Trim(), StringComparison.OrdinalIgnoreCase);

    public string PasswordHint => StoredPasswordFits ? "Stored — leave empty to keep it" : "Not set";

    /// <summary>What the chosen account does, or what is missing.</summary>
    public string AccountNote
    {
        get
        {
            if (KeepsUnknownAccount)
                return $"The site settings name the account kind '{_unknownAccount!.Account}', which this version does not know. Nothing is read from the site database. Save settings keeps it until you select an account.";
            if (!UsesOtherAccount) return "Discover and Site Hygiene Live read the site database with the Windows account that runs the app.";
            if (SiteDatabaseAccounts.UserNameProblem(AccountKind, UserName) is { } problem) return problem;
            if (string.IsNullOrWhiteSpace(SqlServer) && string.IsNullOrWhiteSpace(ProviderMachine))
                return "Enter the Discovery SQL Server or the SMS Provider host. The password is stored for one of the two.";
            if (!StoredPasswordFits && string.IsNullOrEmpty(Password))
                return "Enter the password. A stored password is for one account and one SQL Server only.";
            return AccountKind == SiteDatabaseAccountKind.SqlLogin
                ? "SQL Server must permit SQL Server authentication. Save settings stores the password encrypted for your Windows user."
                : "Only the connection to SQL Server uses this account. Save settings stores the password encrypted for your Windows user.";
        }
    }

    partial void OnAccountChanged(string value) => NotifyAccount();
    partial void OnUserNameChanged(string value) => NotifyAccount();
    partial void OnPasswordChanged(string value) => NotifyAccount();
    partial void OnSqlServerChanged(string value) => NotifyAccount();
    partial void OnProviderMachineChanged(string value) => NotifyAccount();

    private void NotifyAccount()
    {
        OnPropertyChanged(nameof(UsesOtherAccount));
        OnPropertyChanged(nameof(UserNamePlaceholder));
        OnPropertyChanged(nameof(PasswordHint));
        OnPropertyChanged(nameof(AccountNote));
    }

    public string DismissedSummary => ClearPending ? "0 applications hidden from Discover after Save settings" : Hidden(DismissedCount);

    private static string Hidden(int count) => $"{count} {(count == 1 ? "application" : "applications")} hidden from Discover";

    public bool CanClearDismissed => DismissedCount > 0 && !ClearPending;

    partial void OnDismissedCountChanged(int value) => NotifySummary();
    partial void OnClearPendingChanged(bool value) => NotifySummary();

    private void NotifySummary()
    {
        OnPropertyChanged(nameof(DismissedSummary));
        OnPropertyChanged(nameof(CanClearDismissed));
        ClearDismissedCommand.NotifyCanExecuteChanged();
    }

    /// <summary>The certificate options as the page loaded or saved them last: a value that still equals this one is not the operator's edit.</summary>
    private (bool Encrypt, bool Trust) _loadedCertificate;

    public void Load(AppSettings settings)
    {
        Source = DiscoverySources.Normalize(settings.DiscoverySource);
        SqlServer = settings.DiscoverySqlServer ?? "";
        SqlDatabase = settings.DiscoverySqlDatabase ?? "";
        EncryptConnection = settings.SiteHygieneLive?.EncryptSql ?? false;
        TrustServerCertificate = settings.SiteHygieneLive?.TrustSqlCertificate ?? false;
        _loadedCertificate = (EncryptConnection, TrustServerCertificate);
        var kind = SiteDatabaseAccounts.Parse(settings.SiteDatabaseSignIn?.Account);
        _unknownAccount = kind is null ? settings.SiteDatabaseSignIn : null;
        ProviderMachine = settings.ProviderMachine ?? "";
        Account = kind?.ToString() ?? settings.SiteDatabaseSignIn!.Account!.Trim();
        UserName = settings.SiteDatabaseSignIn?.UserName ?? "";
        Password = "";
        NoteStoredPassword(settings);
        DismissedCount = (settings.DiscoveryDismissed ?? []).Count(id => !string.IsNullOrWhiteSpace(id));
        ClearPending = false;
    }

    /// <summary>After a save that wrote <paramref name="settings"/>: a typed password leaves the box only when it was stored.</summary>
    public void AfterSave(AppSettings settings)
    {
        // Only a write that succeeded moves the loaded values: a save that failed and is tried again still sees the edit. The boxes show the
        // stored values, so an option that the Live page changed while this page was open shows as it is stored.
        EncryptConnection = settings.SiteHygieneLive?.EncryptSql ?? false;
        TrustServerCertificate = settings.SiteHygieneLive?.TrustSqlCertificate ?? false;
        _loadedCertificate = (EncryptConnection, TrustServerCertificate);
        if (!KeepsUnknownAccount)
        {
            _unknownAccount = null;
            UserName = settings.SiteDatabaseSignIn?.UserName ?? "";
        }
        NoteStoredPassword(settings);
        if (!UsesOtherAccount || SiteDatabaseCredentialStore.HasPassword(settings)) Password = "";
    }

    /// <summary>Reads which account and server the stored password of <paramref name="settings"/> fits: after a load and after a save that wrote the file.</summary>
    public void NoteStoredPassword(AppSettings settings)
    {
        _storedFor = UsesOtherAccount && SiteDatabaseCredentialStore.HasPassword(settings)
            ? (Account, (settings.SiteDatabaseSignIn?.UserName ?? "").Trim(), (settings.DiscoverySqlServer ?? "").Trim())
            : null;
        NotifyAccount();
    }

    private SiteDatabaseSignInSettings? SignInSettings() =>
        UsesOtherAccount ? new SiteDatabaseSignInSettings { Account = AccountKind.ToString(), UserName = (UserName ?? "").Trim() } : null;

    /// <summary>Puts the account of the page and a typed password into <paramref name="settings"/>, which holds the site and the server already.</summary>
    private void ApplyAccount(AppSettings settings)
    {
        if (KeepsUnknownAccount)
        {
            settings.SiteDatabaseSignIn = _unknownAccount;
            return;
        }
        settings.SiteDatabaseSignIn = SignInSettings();
        if (!UsesOtherAccount) SiteDatabaseCredentialStore.Remove(settings);
        else if (!string.IsNullOrEmpty(Password)) SiteDatabaseCredentialStore.Store(settings, Password);
    }

    /// <summary>The settings as the page shows them now, for Test connection: nothing is stored.</summary>
    public AppSettings Snapshot(AppSettings basis)
    {
        var copy = new AppSettings { SiteCode = basis.SiteCode, ProviderMachine = basis.ProviderMachine, Systems = basis.Systems, ReadProblem = basis.ReadProblem,
            SiteHygieneLive = new SiteHygieneLiveSettings { EncryptSql = EncryptConnection, TrustSqlCertificate = TrustServerCertificate } };
        copy.DiscoverySource = DiscoverySources.Normalize(Source);
        copy.DiscoverySqlServer = (SqlServer ?? "").Trim();
        copy.DiscoverySqlDatabase = (SqlDatabase ?? "").Trim();
        copy.SiteDatabasePasswordsProtected = basis.SiteDatabasePasswordsProtected;
        ApplyAccount(copy);
        return copy;
    }

    /// <summary>Writes the fields; the enabled list and, unless a clear is pending, the dismissed list stay as stored.</summary>
    public void ApplyTo(AppSettings settings)
    {
        settings.DiscoverySource = DiscoverySources.Normalize(Source);
        settings.DiscoverySqlServer = (SqlServer ?? "").Trim();
        settings.DiscoverySqlDatabase = (SqlDatabase ?? "").Trim();
        // The certificate option is the one of Site Hygiene, Live: one stored value per site. Unset stays unset until the user changes it.
        // Each value is written only when the operator changed it on this page: the page may have been opened before the Live page changed
        // the stored value, and a save must not put the older value back.
        var live = settings.SiteHygieneLive;
        var encryptEdited = EncryptConnection != _loadedCertificate.Encrypt;
        var trustEdited = TrustServerCertificate != _loadedCertificate.Trust;
        if (encryptEdited || trustEdited)
        {
            live ??= new SiteHygieneLiveSettings();
            if (encryptEdited) live.EncryptSql = EncryptConnection;
            if (trustEdited) live.TrustSqlCertificate = TrustServerCertificate;
            settings.SiteHygieneLive = live;
        }
        ApplyAccount(settings);
        if (ClearPending) settings.DiscoveryDismissed = [];
        SqlServer = settings.DiscoverySqlServer;
        SqlDatabase = settings.DiscoverySqlDatabase;
        DismissedCount = (settings.DiscoveryDismissed ?? []).Length;
        ClearPending = false;
    }

    [RelayCommand(CanExecute = nameof(CanClearDismissed))]
    private void ClearDismissed() => ClearPending = true;
}
