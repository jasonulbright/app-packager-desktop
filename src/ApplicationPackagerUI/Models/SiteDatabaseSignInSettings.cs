namespace ApplicationPackagerUI.Models;

/// <summary>
/// The account of the site database connection of one site, when it is not the signed-in Windows account. The
/// password is not here: it is protected for the Windows user in the global settings file.
/// </summary>
public sealed class SiteDatabaseSignInSettings
{
    /// <summary>"WindowsAccount" or "SqlLogin".</summary>
    public string Account { get; set; } = "";

    /// <summary>DOMAIN\user or user@domain for a Windows account; the login name for a SQL Server login.</summary>
    public string UserName { get; set; } = "";
}
