namespace ApplicationPackagerEngine.Services;

/// <summary>
/// The CMSite provider accepts a drive of any name for a provider host. Such a drive reads and writes the site that the provider
/// serves, so an open drive does not prove that the configured site code is that site.
/// </summary>
public static class SiteDriveCheck
{
    /// <summary>
    /// Test-SameProviderHost: true when two provider names are one host: the same text, or a short name that DNS resolves
    /// to the full name on the other side. The shipped scripts that cannot take this text hold a copy of it.
    /// </summary>
    public const string SameProviderHostFunction = """
        function Resolve-ProviderHostName {
            param([string]$Name)
            [System.Net.Dns]::GetHostEntry($Name).HostName
        }

        function Test-SameProviderHost {
            param([string]$Left, [string]$Right)
            $a = $Left.Trim().TrimEnd('\').TrimEnd('.')
            $b = $Right.Trim().TrimEnd('\').TrimEnd('.')
            if ($a -eq $b) { return $true }
            # A short name and a full name are one host only when DNS gives the full name for the short one: the DNS suffix of
            # this computer can complete a short name with another domain. A name that DNS does not resolve is another host.
            if ($a.Contains('.') -eq $b.Contains('.') -or ($a -split '\.')[0] -ne ($b -split '\.')[0]) { return $false }
            if ($a.Contains('.')) { $full = $a; $short = $b } else { $full = $b; $short = $a }
            try { $resolved = [string](Resolve-ProviderHostName -Name $short) } catch { return $false }
            return ($resolved.TrimEnd('.') -eq $full)
        }
        """;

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
