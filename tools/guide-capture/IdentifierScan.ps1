<#
.SYNOPSIS
    The identifiers that no guide image may show, and the functions that look for them in a text. Dot-source it.

.DESCRIPTION
    Four kinds of identifier:
    - Sid: a SID of an account, S-1-5-21-<number>-<number>-<number>-<number>. The app writes a path for a user as Users\<SID>.
    - Deny: the pattern in the environment variable GUIDE_DENY_NAMES (names of the objects of a site that no image may show).
    - Owner: the names in the environment variable GUIDE_OWNER_NAMES (separated by | or ;), and the profile name and the computer name of the
      computer where the script runs when that computer is not a lab machine. The names are never written in a file: the pattern is built
      when the script runs, and a finding names the kind and the place, and shows the text only with each match taken out.
    - UsersFolder (only with -UsersFolder, for the OCR of an image): a path of the form Users\<anything> except Users\LabAdmin (the lab account is public), because the app scopes every user path under Users\<SID> and the OCR cannot read a SID in a long small line.
    The public lab names (CM01, DC01, CLIENT01, contoso.com, MCM, the lab account, the builder addresses) are no identifier.
#>

$script:SidPattern = 'S-1-5-21-\d+-\d+-\d+-\d+'
# Texts that name the publisher of the product (public).
$script:PublicStrings = @('Jason Ulbright')
# The names that the builder ships by default and the lab account: public, never an identifier.
$script:PublicNames = @('CM01', 'DC01', 'CLIENT01', 'CONTOSO', 'LABADMIN', 'ADMINISTRATOR', 'SYSTEM', 'PUBLIC', 'DEFAULT', 'USER', 'USERS')

# The owner names: the environment variable first, then the profile and computer name of the local computer unless that computer is a lab machine.
function Get-OwnerNames {
    $names = New-Object System.Collections.Generic.List[string]
    foreach ($n in @("$env:GUIDE_OWNER_NAMES" -split '[|;]')) { if ($n.Trim()) { $names.Add($n.Trim()) } }
    $local = "$env:COMPUTERNAME".ToUpperInvariant()
    if ($local -notin @('CM01', 'CLIENT01', 'DC01')) {
        foreach ($n in @($env:USERNAME, $env:COMPUTERNAME, [Environment]::MachineName, [Environment]::UserName)) { if ($n) { $names.Add($n) } }
    }
    @($names | Where-Object { $_.Length -ge 3 -and $script:PublicNames -notcontains $_.ToUpperInvariant() } | Sort-Object -Unique)
}

# The patterns as (Kind, Regex) pairs.
function Get-IdentifierPatterns([switch]$UsersFolder) {
    $list = New-Object System.Collections.Generic.List[object]
    $list.Add([pscustomobject]@{ Kind = 'Sid'; Regex = [regex]$script:SidPattern })
    if ($env:GUIDE_DENY_NAMES) { $list.Add([pscustomobject]@{ Kind = 'Deny'; Regex = [regex]::new($env:GUIDE_DENY_NAMES, 'IgnoreCase') }) }
    $owner = @(Get-OwnerNames)
    if ($owner.Count -gt 0) {
        $list.Add([pscustomobject]@{ Kind = 'Owner'; Regex = [regex]::new('(?<![A-Za-z0-9])(?:' + (($owner | ForEach-Object { [regex]::Escape($_) }) -join '|') + ')(?![A-Za-z0-9])', 'IgnoreCase') })
    }
    if ($UsersFolder) { $list.Add([pscustomobject]@{ Kind = 'UsersFolder'; Regex = [regex]'(?i)(?:^|[\\/\s])Users[\\/](?!labadmin(?:[\\/\s]|$))[^\s\\/]' }) }
    $list
}

# The kinds of identifier that the text holds (an empty list when it holds none).
function Find-IdentifierKinds([string]$Text, $Patterns = (Get-IdentifierPatterns)) {
    if ([string]::IsNullOrEmpty($Text)) { return @() }
    # The publisher name of the product is public (README, LICENSE, the signature of the installer); a row of the site that names it is no finding. The first name
    # alone, as the name of a profile, still is.
    foreach ($public in $script:PublicStrings) { $Text = $Text -replace [regex]::Escape($public), ' ' }
    @($Patterns | Where-Object { $_.Regex.IsMatch($Text) } | ForEach-Object { $_.Kind })
}
