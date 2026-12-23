using System.Diagnostics;
using System.IO;
using ApplicationPackagerEngine.Models;
using ApplicationPackagerEngine.Services;

namespace ApplicationPackagerUI.Services;

public class MecmQueryService(SettingsService settingsService)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

    // Runs from a file with the site code, the name and the provider passed as parameters,
    // so none is ever spliced into executable text. With a provider, the site drive is the
    // one rooted at that provider: a drive the console left for another provider of the
    // same site code is replaced, so the answer comes from the provider the caller names.
    public const string QueryScript = """
        param($SiteCode, $CMName, $ProviderMachineName, $ArpName)
        if (-not (Get-Command -Name Get-CMApplication -ErrorAction SilentlyContinue)) {
            try {
                if ($env:SMS_ADMIN_UI_PATH) {
                    $cmModule = Join-Path (Split-Path $env:SMS_ADMIN_UI_PATH) 'ConfigurationManager.psd1'
                    if (Test-Path -LiteralPath $cmModule) { Import-Module $cmModule -Force -ErrorAction SilentlyContinue }
                }
            } catch {}
        }
        if (-not (Get-Command -Name Get-CMApplication -ErrorAction SilentlyContinue)) {
            Write-Output 'ERROR:CM_CMDLETS_NOT_AVAILABLE'; exit 3
        }
        """ + "\n" + SiteDriveCheck.SameProviderHostFunction + "\n" + """
        $provider = ([string]$ProviderMachineName).Trim()
        if ($provider) {
            try {
                $drive = Get-PSDrive -Name $SiteCode -ErrorAction SilentlyContinue
                if ($drive -and -not (Test-SameProviderHost -Left ([string]$drive.Root) -Right $provider)) {
                    Remove-PSDrive -Name $SiteCode -Force -ErrorAction Stop
                    $drive = $null
                }
                if (-not $drive) {
                    # A new CMSite drive fails with "The drive root is not valid" while the location is on a CMSite drive.
                    Set-Location -LiteralPath $env:SystemRoot
                    New-PSDrive -Name $SiteCode -PSProvider CMSite -Root $provider -ErrorAction Stop | Out-Null
                }
            } catch {
                Write-Output 'ERROR:SITE_DRIVE_FAILED'; exit 4
            }
        }
        try { Set-Location "${SiteCode}:" -ErrorAction Stop } catch {
            Write-Output 'ERROR:SITE_DRIVE_FAILED'; exit 4
        }
        """ + "\n" + SiteDriveCheck.PowerShellFunction + "\n" + """
        $served = $false
        try { $served = Test-SiteDriveCode -Code $SiteCode } catch { Write-Output 'ERROR:SITE_DRIVE_FAILED'; exit 4 }
        if (-not $served) { Write-Output 'ERROR:SITE_CODE_MISMATCH'; exit 4 }
        """ + "\n" + MecmApplicationTitleRule.PowerShellFunctions + "\n" + VersionCompare.PowerShellFunction + "\n" + EarlierVersionForms.PowerShellFunction + "\n" + """
        # Each run of digits padded to one width, so that text order reads "3.15" after "3.7".
        function Get-MecmNumberOrderKey {
            param([AllowEmptyString()][string]$Text)
            return [regex]::Replace([string]$Text, '\d+', [System.Text.RegularExpressions.MatchEvaluator] { param($m) $m.Value.PadLeft(20, '0') })
        }
        # The two sort keys of the release details of a version, without the architecture label. Fields: all dotted numbers
        # without trailing zero fields ("24.09.0.0" is "24.09"). Suffix: the text after them, as words and numbers in number
        # order ("2024.10-10" is after "2024.10-9", "3.15.2-x64" is "3.15.2"). Fields rank first: "1.0.0.0.3" is after "1.0.0.0-2".
        function Get-MecmReleaseOrderKey {
            param([AllowEmptyString()][string]$Text)
            $plain = ([string]$Text).Trim() -replace '(?i)[-_ ]\(?(x86_64|x64|x86|amd64|arm64|64-bit|32-bit)\)?(?![A-Za-z0-9])', ''
            $match = [regex]::Match($plain, '(?s)^[vV]?(\d+(?:\.\d+)*)(.*)$')
            $fields = ''
            if ($match.Success) { $fields = $match.Groups[1].Value -replace '(\.0+)+$', ''; $plain = $match.Groups[2].Value }
            $keys = @($fields, $plain) | ForEach-Object {
                $words = $_.ToLowerInvariant() -replace '[^0-9a-z]+', ' '
                [regex]::Replace($words, '\d+', [System.Text.RegularExpressions.MatchEvaluator] { param($m) $m.Value.TrimStart('0').PadLeft(20, '0') })
            }
            return [pscustomobject]@{ Fields = [string]$keys[0]; Suffix = [string]$keys[1] }
        }
        function Get-MecmTitleExtraWordCount {
            param([string]$CMName, [string]$Title)
            $lead = $CMName.Trim()
            if (-not $Title.StartsWith($lead, [System.StringComparison]::OrdinalIgnoreCase)) { return 0 }
            $inner = '^(x64|x86|arm64|amd64|32-bit|64-bit|exe|msi|v?\d+([.\-+_]\w+)*|[a-z]{2}-[a-z]{2}|latest)$'
            $extra = 0
            foreach ($m in [regex]::Matches($Title.Substring($lead.Length), '\([^)]*\)|\S+')) {
                $t = $m.Value
                if ($t -match '^\((.*)\)$') {
                    $words = @($Matches[1] -split '[\s,+/]+' | Where-Object { $_ })
                    if (@($words | Where-Object { $_ -notmatch $inner }).Count -gt 0) { $extra++ }
                    continue
                }
                if ($t -match '^-?(x64|x86|arm64|amd64|latest)?$' -or $t -match '^-?v?\d+([.\-+_]\w+)*$') { continue }
                $extra++
            }
            return $extra
        }
        $tier = 'rule'
        try {
            $named = @(Get-CMApplication -Name $CMName -ErrorAction Stop)
            # The wildcard between the words also returns a title that carries the version mid-name.
            $titled = @(Get-CMApplication -Name (Get-MecmApplicationNamePattern -CMName $CMName) -ErrorAction Stop | Where-Object {
                    $title = if ($_.LocalizedDisplayName) { [string]$_.LocalizedDisplayName } else { [string]$_.Name }
                    Test-MecmApplicationTitle -CMName $CMName -Title $title
                })
            if ($named.Count -eq 0) { $apps = $titled }
            else {
                # An application named exactly CMName does not hide a newer one whose title adds release details only.
                $tier = 'name'
                $apps = $named + @($titled | Where-Object {
                        $title = if ($_.LocalizedDisplayName) { [string]$_.LocalizedDisplayName } else { [string]$_.Name }
                        $title -ne $CMName -and (Get-MecmTitleExtraWordCount -CMName $CMName -Title $title) -eq 0
                    })
            }
            if (-not $apps -or $apps.Count -eq 0) {
                # The PowerShell app creates the name of an installer ("PuTTY release 0.85 (64-bit)", "Git 2.47.1 (x64)"),
                # and the rule above allows release details only. Last tier: the words of CMName at the start of the title,
                # any words after them; the next character must end the word, so "Git" does not find "GitHub Desktop".
                $tier = 'prefix'
                $apps = @(Get-CMApplication -Name (([string]$CMName).Trim() + '*') -ErrorAction Stop | Where-Object {
                        $title = if ($_.LocalizedDisplayName) { [string]$_.LocalizedDisplayName } else { [string]$_.Name }
                        $lead = ([string]$CMName).Trim()
                        $title.StartsWith($lead, [System.StringComparison]::OrdinalIgnoreCase) -and ($title.Length -eq $lead.Length -or -not [char]::IsLetterOrDigit($title[$lead.Length]))
                    })
            }
            if (-not $apps -or $apps.Count -eq 0) {
                # The installer names the application by its Add/Remove Programs name (ArpName of the definition, patterns joined by " | ",
                # for example "Microsoft Azure PowerShell - *" or "IntuneDebugTools*"). The text before the first wildcard asks the site; -like decides.
                $tier = 'arp'
                $found = @()
                foreach ($pattern in (([string]$ArpName) -split '\s*\|\s*' | Where-Object { $_ -and $_ -ne 'none' })) {
                    $head = ($pattern -split '[*?\[]')[0].TrimEnd()
                    if ($head.Length -lt 3) { continue }
                    $found += @(Get-CMApplication -Name ($head + '*') -ErrorAction Stop | Where-Object {
                            $title = if ($_.LocalizedDisplayName) { [string]$_.LocalizedDisplayName } else { [string]$_.Name }
                            $title -like $pattern
                        })
                }
                $apps = @($found | Sort-Object LocalizedDisplayName -Unique)
            }
        } catch {
            Write-Output 'ERROR:QUERY_FAILED'; exit 5
        }
        if (-not $apps -or $apps.Count -eq 0) {
            Write-Output 'NOT_FOUND'; exit 0
        }
        # Best fit: the title with the fewest words after CMName that are not release details ("PowerShell 7-x64" before
        # "PowerShell 7 (Devolutions)"); then the newest version and release, a pre-release last; at the same release the
        # application named exactly CMName.
        # A version that an earlier release recorded in another form is ranked in the form the other applications show.
        $versions = [string[]]@($apps | ForEach-Object { [string]$_.SoftwareVersion })
        $scored = @($apps | ForEach-Object {
                $title = if ($_.LocalizedDisplayName) { [string]$_.LocalizedDisplayName } else { [string]$_.Name }
                $exact = $_.LocalizedDisplayName -eq $CMName -or $_.Name -eq $CMName
                $version = ConvertTo-CanonicalVersion ([string]$_.SoftwareVersion) $versions
                $details = Get-MecmReleaseOrderKey $version
                [pscustomobject]@{ App = $_; Exact = [int]$exact
                    Extra = $(if ($exact) { 0 } else { Get-MecmTitleExtraWordCount -CMName $CMName -Title $title })
                    Ver = (ConvertTo-ComparableVersion $version)
                    Release = [int]($version -notmatch '-(?!(x64|x86|amd64|arm64|bit)(?![A-Za-z]))[A-Za-z]| (alpha|beta|preview|rc)(?![A-Za-z])')
                    Fields = $details.Fields
                    ReleaseText = $details.Suffix
                    VerText = (Get-MecmNumberOrderKey $version); Title = (Get-MecmNumberOrderKey $title) }
            })
        $chosen = ($scored | Sort-Object @{ Expression = 'Extra'; Descending = $false }, @{ Expression = 'Ver'; Descending = $true }, @{ Expression = 'Release'; Descending = $true }, @{ Expression = 'Fields'; Descending = $true }, @{ Expression = 'ReleaseText'; Descending = $true }, @{ Expression = 'Exact'; Descending = $true }, @{ Expression = 'VerText'; Descending = $true }, @{ Expression = 'Title'; Descending = $true } | Select-Object -First 1).App
        $note = ''
        if ($tier -in 'prefix','arp' -or ($tier -eq 'name' -and [string]$chosen.LocalizedDisplayName -ne $CMName)) {
            $others = @($apps | Where-Object { [string]$_.LocalizedDisplayName -ne [string]$chosen.LocalizedDisplayName } | ForEach-Object { ([string]$_.LocalizedDisplayName) -replace '[|;]', ' ' })
            $note = "tier=$tier; chose '$((([string]$chosen.LocalizedDisplayName) -replace '[|;]', ' '))'" + $(if ($others.Count) { "; other matches: " + ($others -join '; ') } else { '' })
        }
        $suffix = if ($note) { "|$note" } else { '' }
        Write-Output "FOUND|$($chosen.LocalizedDisplayName)|$($chosen.SoftwareVersion)|$($apps.Count)$suffix"
        exit 0
        """;

    /// <summary>The query process: the site, the provider and the name are argument values, never script text.</summary>
    public static ProcessStartInfo BuildStartInfo(string scriptFile, string? siteCode, string? providerMachine, string? cmName, string? arpName = null, bool utf8Output = false)
    {
        var startInfo = new ProcessStartInfo { FileName = WindowsPowerShellHost.ExecutableName };
        if (utf8Output)
        {
            startInfo.StandardOutputEncoding = System.Text.Encoding.UTF8;
            startInfo.StandardErrorEncoding = System.Text.Encoding.UTF8;
        }
        WindowsPowerShellHost.ApplyLogonModulePath(startInfo);
        startInfo.ArgumentList.Add("-NoProfile");
        startInfo.ArgumentList.Add("-NonInteractive");
        startInfo.ArgumentList.Add("-ExecutionPolicy");
        startInfo.ArgumentList.Add("Bypass");
        startInfo.ArgumentList.Add("-File");
        startInfo.ArgumentList.Add(scriptFile);
        startInfo.ArgumentList.Add("-SiteCode");
        startInfo.ArgumentList.Add(siteCode ?? "");
        startInfo.ArgumentList.Add("-CMName");
        startInfo.ArgumentList.Add(cmName ?? "");
        if (!string.IsNullOrWhiteSpace(arpName))
        {
            startInfo.ArgumentList.Add("-ArpName");
            startInfo.ArgumentList.Add(arpName.Trim());
        }
        // An empty value would not survive the -File argument parsing as a bound parameter.
        if (!string.IsNullOrWhiteSpace(providerMachine))
        {
            startInfo.ArgumentList.Add("-ProviderMachineName");
            startInfo.ArgumentList.Add(providerMachine.Trim());
        }
        return startInfo;
    }

    /// <summary>
    /// The query for CMName; when the site holds no application under it, the names that earlier releases of the definition published
    /// under are asked in turn. A failed query is returned as it is.
    /// </summary>
    public async Task<MecmQueryResult> QueryVersionAsync(string cmName, IReadOnlyList<string>? earlierNames, CancellationToken ct = default, string? arpName = null)
    {
        var result = await QueryVersionAsync(cmName, ct, arpName).ConfigureAwait(false);
        if (result.Found || result.Failed) return result;
        foreach (var earlier in earlierNames ?? [])
        {
            if (string.IsNullOrWhiteSpace(earlier) || string.Equals(earlier.Trim(), cmName?.Trim(), StringComparison.OrdinalIgnoreCase)) continue;
            var other = await QueryVersionAsync(earlier.Trim(), ct, null).ConfigureAwait(false);
            if (other.Found || other.Failed) return other;
        }
        return result;
    }

    public virtual async Task<MecmQueryResult> QueryVersionAsync(string cmName, CancellationToken ct = default, string? arpName = null)
    {
        var settings = settingsService.Load();

        var scriptFile = Path.Combine(Path.GetTempPath(), $"packr-cmquery-{Guid.NewGuid():N}.ps1");
        try
        {
            // The child writes in the OEM code page unless the console encoding is set, and an application name can hold other characters.
            await File.WriteAllTextAsync(scriptFile, WindowsPowerShellHost.WithUtf8Output(QueryScript, out var utf8Output), ct).ConfigureAwait(false);
            var startInfo = BuildStartInfo(scriptFile, settings.SiteCode, settings.ProviderMachine, cmName, arpName, utf8Output);

            var run = await BoundedProcessRunner.RunAsync(startInfo, Timeout, ct).ConfigureAwait(false);

            if (run.TimedOut)
                return MecmQueryResult.Failure($"query timed out after {Timeout.TotalSeconds:0}s");

            return MecmQueryClassifier.Classify(run.ExitCode, run.StdOut, run.StdErr);
        }
        finally
        {
            try { File.Delete(scriptFile); } catch (IOException) { }
        }
    }
}
