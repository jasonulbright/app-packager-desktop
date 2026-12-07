<#
.SYNOPSIS
    The identifiers that no guide image may show, and the functions that look for them in a text. Dot-source it.

.DESCRIPTION
    The kinds of identifier:
    - Sid: a SID of an account, S-1-5-21-<number>-<number>-<number>-<number>. The app writes a path for a user as Users\<SID>.
    - Deny: the pattern in the environment variable GUIDE_DENY_NAMES (names of the objects of a site that no image may show).
    - Owner: the names in the environment variable GUIDE_OWNER_NAMES (separated by | or ;), the names in the names file (GUIDE_OWNER_NAMES_FILE, else C:\guide\owner-names.local.txt,
      which the harness of the development computer writes to a lab machine for the length of a run), and the profile name and the computer name of the
      computer where the script runs when that computer is not a lab machine. No file of the repository holds a name: the pattern is built
      when the script runs, and a finding names the kind and the place, and shows the text only with each match taken out. A run with no owner name stops
      (Assert-OwnerNamesConfigured): a scan with no owner name would check nothing.
    - NonBuilderName: a machine name that the public lab builder does not ship (CLIENT02, WSUS01, CM02, DC02). The builder ships CM01, DC01 and CLIENT01 only.
    - UsersFolder (with -UsersFolder; the UIA scan of the capture and the OCR scan of an image use it): a path of the form Users\<anything> except Users\LabAdmin (the lab account is public), because the app scopes every user path under Users\<SID> and the OCR cannot read a SID in a long small line.
    The public lab names (CM01, DC01, CLIENT01, contoso.com, MCM, the lab account, the builder addresses) are no identifier.
#>

$script:SidPattern = 'S-1-5-21-\d+-\d+-\d+-\d+'
# Texts that name the publisher of the product (public).
$script:PublicStrings = @('Jason Ulbright')
# The names that the builder ships by default and the lab account: public, never an identifier.
$script:PublicNames = @('CM01', 'DC01', 'CLIENT01', 'CONTOSO', 'LABADMIN', 'ADMINISTRATOR', 'SYSTEM', 'PUBLIC', 'DEFAULT', 'USER', 'USERS')

# The file that holds the owner names on a lab machine: GUIDE_OWNER_NAMES_FILE, else C:\guide\owner-names.local.txt. One name on each line (or separated by | or ;).
# The file is never in the repository: the harness that the orchestrator runs on the development computer writes it to the lab machine (Publish-OwnerNames) and removes it.
function Get-OwnerNamesFile { if ($env:GUIDE_OWNER_NAMES_FILE) { $env:GUIDE_OWNER_NAMES_FILE } else { 'C:\guide\owner-names.local.txt' } }

# The owner names: the environment variable, then the names file, then the profile and computer name of the local computer unless that computer is a lab machine.
function Get-OwnerNames {
    $names = New-Object System.Collections.Generic.List[string]
    foreach ($n in @("$env:GUIDE_OWNER_NAMES" -split '[|;]')) { if ($n.Trim()) { $names.Add($n.Trim()) } }
    $file = Get-OwnerNamesFile
    if (Test-Path -LiteralPath $file) {
        foreach ($line in @(Get-Content -LiteralPath $file)) { foreach ($n in @("$line" -split '[|;]')) { if ($n.Trim()) { $names.Add($n.Trim()) } } }
    }
    $local = "$env:COMPUTERNAME".ToUpperInvariant()
    if ($local -notin @('CM01', 'CLIENT01', 'DC01')) {
        foreach ($n in @($env:USERNAME, $env:COMPUTERNAME, [Environment]::MachineName, [Environment]::UserName)) { if ($n) { $names.Add($n) } }
    }
    @($names | Where-Object { $_.Length -ge 3 -and $script:PublicNames -notcontains $_.ToUpperInvariant() } | Sort-Object -Unique)
}

# Stops when no owner name is known. A scan with no owner name checks nothing, so a capture, a manifest update and an OCR scan all stop instead of passing.
function Assert-OwnerNamesConfigured {
    if (@(Get-OwnerNames).Count -eq 0) {
        throw "No owner name is configured, so the scan for the owner's names would check nothing. Set GUIDE_OWNER_NAMES, or write the names to $(Get-OwnerNamesFile) (the harness does it: Publish-OwnerNames). The names never go into the repository."
    }
}

# The names of the computer where this runs (the development computer), as lines for the names file of a lab machine. Never printed.
function Get-LocalOwnerNames {
    $names = New-Object System.Collections.Generic.List[string]
    foreach ($n in @("$env:GUIDE_OWNER_NAMES" -split '[|;]')) { if ($n.Trim()) { $names.Add($n.Trim()) } }
    foreach ($n in @($env:USERNAME, $env:COMPUTERNAME, [Environment]::MachineName, [Environment]::UserName)) { if ($n) { $names.Add($n) } }
    @($names | Where-Object { $_.Length -ge 3 -and $script:PublicNames -notcontains $_.ToUpperInvariant() } | Sort-Object -Unique)
}

# Writes the owner names of this computer to the names file of a lab machine over an open session. Returns the path; Remove-OwnerNames deletes it.
function Publish-OwnerNames($Session) {
    $names = @(Get-LocalOwnerNames)
    if ($names.Count -eq 0) { throw 'This computer has no owner name to publish.' }
    $file = Get-OwnerNamesFile
    Invoke-Command -Session $Session -ScriptBlock { param($f, $lines) $null = New-Item -ItemType Directory -Force (Split-Path $f); Set-Content -LiteralPath $f -Value $lines -Encoding ASCII } -ArgumentList $file, $names
    $file
}

function Remove-OwnerNames($Session) {
    $file = Get-OwnerNamesFile
    Invoke-Command -Session $Session -ScriptBlock { param($f) Remove-Item -LiteralPath $f -Force -ErrorAction SilentlyContinue } -ArgumentList $file
}

# The names of the machines and objects that the lab builder does not ship. A site server or domain controller name has two digits or more, as CM01 and DC01 do (the OCR reads a cut name such as cm0 behind a dialog). The builder ships CM01, DC01 and CLIENT01 only, so another machine name (CLIENT02, a WSUS01 server) is no public name.
$script:NonBuilderNamePattern = '(?<![A-Za-z0-9])(?<![0-9A-Fa-f]{4,8}-)(?:CLIENT(?!01(?![0-9]))\d+|WSUS\d+|(?:CM|DC)(?!01(?![0-9]))\d{2,})(?![A-Za-z0-9])(?!-[0-9A-Fa-f]{4}-)'

# The patterns as (Kind, Regex) pairs.
function Get-IdentifierPatterns([switch]$UsersFolder) {
    $list = New-Object System.Collections.Generic.List[object]
    $list.Add([pscustomobject]@{ Kind = 'Sid'; Regex = [regex]$script:SidPattern })
    if ($env:GUIDE_DENY_NAMES) { $list.Add([pscustomobject]@{ Kind = 'Deny'; Regex = [regex]::new($env:GUIDE_DENY_NAMES, 'IgnoreCase') }) }
    $owner = @(Get-OwnerNames)
    if ($owner.Count -gt 0) {
        $list.Add([pscustomobject]@{ Kind = 'Owner'; Regex = [regex]::new('(?<![A-Za-z0-9])(?:' + (($owner | ForEach-Object { [regex]::Escape($_) }) -join '|') + ')(?![A-Za-z0-9])', 'IgnoreCase') })
    }
    $list.Add([pscustomobject]@{ Kind = 'NonBuilderName'; Regex = [regex]::new($script:NonBuilderNamePattern, 'IgnoreCase') })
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
