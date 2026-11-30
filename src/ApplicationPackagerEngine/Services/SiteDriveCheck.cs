namespace ApplicationPackagerEngine.Services;

/// <summary>
/// The CMSite provider accepts a drive of any name for a provider host. Such a drive reads and writes the site that the provider
/// serves, so an open drive does not prove that the configured site code is that site.
/// </summary>
public static class SiteDriveCheck
{
    /// <summary>
    /// Test-SiteDriveCode: true when the drive's connection serves the site of this code. A connection that does not say which
    /// site it serves is asked for that site.
    /// </summary>
    public const string PowerShellFunction = """
        function Test-SiteDriveCode {
            param([string]$Code)
            $served = ''
            try { $served = [string](Get-PSDrive -Name $Code -ErrorAction Stop).Connection.NamedValueDictionary['ConnectedSiteCode'] } catch { }
            if ($served) { return ($served -eq $Code) }
            return (@(Get-CMSite -SiteCode $Code -ErrorAction Stop).Count -gt 0)
        }
        """;
}
