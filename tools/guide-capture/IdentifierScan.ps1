<#
.SYNOPSIS
    The identifiers that no guide image may show, and the functions that look for them in a text. Dot-source it.

.DESCRIPTION
    The kinds of identifier:
    - Sid: a SID of an account, S-1-5-21-<number>-<number>-<number>-<number>. The app writes a path for a user as Users\<SID>.
    - Deny: the pattern in the environment variable GUIDE_DENY_NAMES (names of the objects of a site that no image may show).
    - Owner: the names in the environment variable GUIDE_OWNER_NAMES (separated by | or ;), the names in the names file (GUIDE_OWNER_NAMES_FILE, else C:\guide\owner-names.local.txt;
      the harness of the development computer writes a file with a new name for each run to a lab machine, for the length of the run, and only the user of the run can read it), and the profile name and the computer name of the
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

# The file that holds the owner names on a lab machine: GUIDE_OWNER_NAMES_FILE (the harness sets it to the names file of the run, C:\guide\owner-names-<GUID>.local.txt), else the old fixed name
# C:\guide\owner-names.local.txt. One name on each line (or separated by | or ;).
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

# The names file of one run: a name with a new GUID in the folder of the capture lock, so a run never reads or removes the file of another run, and the name of a leftover shows its kind.
function New-OwnerNamesFileName([string]$Folder = 'C:\guide') {
    Join-Path $Folder ('owner-names-' + [guid]::NewGuid().ToString('N') + '.local.txt')
}

# Writes the owner names of this computer to a names file of one run on a lab machine over an open session. The file is created empty, restricted to the user of the session (no inherited
# right), and then filled, so no other account can read the names. At the start of every run the files of earlier runs that are older than -StaleMinutes (also the old fixed name
# owner-names.local.txt) are deleted: a run that was stopped (a killed process, a lost remote session) leaves its file, and the next run removes it. Each removed file is named in a line of the
# output. Returns the path; Remove-OwnerNames deletes it. Start the command of the run with $env:GUIDE_OWNER_NAMES_FILE set to that path.
function Publish-OwnerNames($Session, [string]$File = (New-OwnerNamesFileName), [int]$StaleMinutes = 60) {
    $names = @(Get-LocalOwnerNames)
    if ($names.Count -eq 0) { throw 'This computer has no owner name to publish.' }
    $removed = @(Invoke-Command -Session $Session -ScriptBlock {
        param($f, $lines, $stale)
        $folder = Split-Path $f
        $null = New-Item -ItemType Directory -Force $folder
        $gone = New-Object System.Collections.Generic.List[string]
        foreach ($old in @(Get-ChildItem -LiteralPath $folder -File -Filter 'owner-names*.txt' -ErrorAction SilentlyContinue)) {
            if ($old.FullName -ne $f -and $old.LastWriteTime -lt (Get-Date).AddMinutes(-$stale)) {
                Remove-Item -LiteralPath $old.FullName -Force -ErrorAction SilentlyContinue
                if (-not (Test-Path -LiteralPath $old.FullName)) { $gone.Add($old.Name) }
            }
        }
        $null = New-Item -ItemType File -Path $f -Force
        $acl = New-Object System.Security.AccessControl.FileSecurity
        $acl.SetAccessRuleProtection($true, $false)
        $user = [System.Security.Principal.WindowsIdentity]::GetCurrent().User
        $acl.AddAccessRule((New-Object System.Security.AccessControl.FileSystemAccessRule($user, 'FullControl', 'Allow')))
        Set-Acl -LiteralPath $f -AclObject $acl
        Set-Content -LiteralPath $f -Value $lines -Encoding ASCII
        , @($gone)
    } -ArgumentList $File, $names, $StaleMinutes)
    foreach ($name in @($removed | ForEach-Object { $_ } | Where-Object { $_ })) { Write-Host "Removed a leftover names file of an earlier run: $name" }
    $File
}

function Remove-OwnerNames($Session, [string]$File = (Get-OwnerNamesFile)) {
    Invoke-Command -Session $Session -ScriptBlock { param($f) Remove-Item -LiteralPath $f -Force -ErrorAction SilentlyContinue } -ArgumentList $File
}

# The names of the machines and objects that the lab builder does not ship. A site server or domain controller name has two digits or more, as CM01 and DC01 do (the OCR reads a cut name such as cm0 behind a dialog). The builder ships CM01, DC01 and CLIENT01 only, so another machine name (CLIENT02, a WSUS01 server) is no public name.
$script:NonBuilderNamePattern = '(?<![A-Za-z0-9])(?<![0-9A-Fa-f]{4,8}-)(?:CLIENT(?!01(?![0-9]))\d+|WSUS\d+|(?:CM|DC)(?!01(?![0-9]))\d{2,})(?![A-Za-z0-9])(?!-[0-9A-Fa-f]{4}-)'

# A GUID as the screen or the OCR gives it: 8-4-4-4-12 characters of the hex set, in braces or not, with a hyphen, a space, a dot, an underscore, a colon or nothing between the groups. The OCR
# reads 0 as O or o, and 1 as l, I or |, so these stand in the set. It is no case-insensitive pattern: the letters O, o, l, I and the hex letters are named, and a machine name such as CLIENT02 is no GUID.
# A GUID holds hex groups that look like a machine name (DC93 in {E9FAF0E5-DC93-494E-848C-4BF89FEE18DA}), so the text loses its GUIDs before the check of the machine names.
$script:GuidPattern = '(?<![A-Za-z0-9])\{?[0-9A-Fa-fOolI|]{8}[\s._:-]*[0-9A-Fa-fOolI|]{4}[\s._:-]*[0-9A-Fa-fOolI|]{4}[\s._:-]*[0-9A-Fa-fOolI|]{4}[\s._:-]*[0-9A-Fa-fOolI|]{12}\}?'

# The text with each GUID-shaped token replaced by a space.
function Remove-GuidTokens([string]$Text) {
    if ([string]::IsNullOrEmpty($Text)) { return $Text }
    [regex]::Replace($Text, $script:GuidPattern, ' ', 'CultureInvariant')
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
    $withoutGuids = Remove-GuidTokens $Text
    @($Patterns | Where-Object { $_.Regex.IsMatch($(if ($_.Kind -eq 'NonBuilderName') { $withoutGuids } else { $Text })) } | ForEach-Object { $_.Kind })
}
