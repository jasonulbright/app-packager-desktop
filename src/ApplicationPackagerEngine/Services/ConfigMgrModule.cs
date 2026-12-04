using System.Text;

namespace ApplicationPackagerEngine.Services;

/// <summary>
/// The import of the ConfigurationManager module in a generated script. The module adds a drive for each saved console
/// connection, and two connections to one site raise "A drive with the name ... already exists" while the module and the
/// first drive stay usable. The import therefore never stops on its own errors; the loaded cmdlets decide.
/// </summary>
internal static class ConfigMgrModule
{
    internal static void AppendImport(StringBuilder sb)
    {
        sb.AppendLine("$cmModule = Join-Path $env:SMS_ADMIN_UI_PATH '..\\ConfigurationManager.psd1'");
        sb.AppendLine("if (-not (Test-Path $cmModule)) { $cmModule = 'ConfigurationManager' }");
        sb.AppendLine("$cmImportErrors = $null");
        sb.AppendLine("Import-Module $cmModule -ErrorAction SilentlyContinue -ErrorVariable cmImportErrors");
        sb.AppendLine("if (-not (Get-Command -Name Get-CMApplication -ErrorAction SilentlyContinue)) { throw ('The ConfigurationManager PowerShell module did not load. {0}' -f (@($cmImportErrors) -join ' ')) }");
    }

    /// <summary>
    /// Leaves a site drive at the configured provider. A drive of the same host under its short or fully qualified name
    /// is kept; a drive of another host is replaced. Without a configured provider an existing drive is kept.
    /// </summary>
    internal static void AppendSiteDrive(StringBuilder sb, string siteCode, string? providerMachine)
    {
        var name = PowerShellLiteral.EscapeSingleQuoted(siteCode);
        var provider = providerMachine?.Trim() ?? "";
        var root = provider.Length == 0 ? "$env:COMPUTERNAME" : $"'{PowerShellLiteral.EscapeSingleQuoted(provider)}'";
        sb.AppendLine($"$cmDrive = Get-PSDrive -Name '{name}' -ErrorAction SilentlyContinue");
        if (provider.Length > 0)
        {
            sb.AppendLine(SameProviderHostFunction);
            sb.AppendLine($"if ($cmDrive -and $cmDrive.Root -and -not (Test-SameProviderHost -Left ([string]$cmDrive.Root) -Right {root})) {{");
            sb.AppendLine($"    Remove-PSDrive -Name '{name}' -Force");
            sb.AppendLine("    $cmDrive = $null");
            sb.AppendLine("}");
        }
        sb.AppendLine("if (-not $cmDrive) {");
        sb.AppendLine($"    New-PSDrive -Name '{name}' -PSProvider CMSite -Root {root} | Out-Null");
        sb.AppendLine("}");
    }

    internal const string SameProviderHostFunction = """
        function Test-SameProviderHost {
            param([string]$Left, [string]$Right)
            $a = $Left.Trim().TrimEnd('\').ToLowerInvariant()
            $b = $Right.Trim().TrimEnd('\').ToLowerInvariant()
            if ($a -eq $b) { return $true }
            # A short name and the fully qualified name of the same host.
            if ($a.Contains('.') -eq $b.Contains('.')) { return $false }
            return (($a -split '\.')[0] -eq ($b -split '\.')[0])
        }
        """;
}
