<#
.SYNOPSIS
    Proves the life of locally published WSUS updates on a lab WSUS server: revision, approval with a deadline, approval for removal, expiry of a
    superseded update, the removal of old package folders, and Clean Up Server.

.DESCRIPTION
    Run it on the WSUS server (a standalone lab server), in Windows PowerShell 5.1, as a WSUS administrator. It dot-sources WsusAdapter.ps1 (the file of the
    application) and calls the same operations that the application calls, so a pass covers the application's own WSUS code. The test updates carry the rule
    "False" for installable and installed, so no computer can install them. The script removes every update and folder it made, also after a failure.
.PARAMETER ServerName
    The WSUS server. The script refuses to run against a server that it does not name here.
.PARAMETER AdapterPath
    WsusAdapter.ps1 from src\ApplicationPackagerEngine\Services\Wsus.
#>
param(
    [Parameter(Mandatory)][string]$ServerName,
    [int]$PortNumber = 8530,
    [string]$AdapterPath = (Join-Path $PSScriptRoot 'WsusAdapter.ps1')
)
$ErrorActionPreference = 'Stop'
. $AdapterPath
$settings = [pscustomobject]@{ ServerName = $ServerName; PortNumber = $PortNumber; UseSsl = $false }
function Assert-True([bool]$Condition, [string]$Message) { if (-not $Condition) { throw "FAIL: $Message" } else { "ok   : $Message" } }
function Get-Row($Id) { @((Invoke-WsusListOperation -Request ([pscustomobject]@{ Settings = $settings })).Rows | Where-Object { $_.PackageId -eq $Id }) | Select-Object -First 1 }
function Get-Share { '\\{0}\UpdateServicesPackages' -f $ServerName }

$status = Invoke-WsusStatusOperation -Request ([pscustomobject]@{ Settings = $settings })
Assert-True ($status.Connected -and $status.Role -eq 'Administrator') "connected to $ServerName as a WSUS administrator"
Assert-True ($null -ne $status.SigningCertificate) 'the server has a signing certificate'

# A revision verifies the signature of the package on the server, so this computer must trust the signing certificate. The script adds the trust when it is
# missing and takes it away again.
$trustAdded = New-Object System.Collections.Generic.List[string]
$certificate = Get-WsusSigningCertificateObject -Server (Get-WsusServerConnection -Settings $settings)
foreach ($storeName in 'Root', 'TrustedPublisher') {
    if (-not (Test-Path "Cert:\LocalMachine\$storeName\$($certificate.Thumbprint)")) {
        $store = New-Object System.Security.Cryptography.X509Certificates.X509Store($storeName, 'LocalMachine')
        $store.Open('ReadWrite'); $store.Add($certificate); $store.Close()
        $trustAdded.Add($storeName)
    }
}
$work = Join-Path $env:TEMP ('wsus-life-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
$source = Join-Path $work 'content'
$null = New-Item -ItemType Directory -Force $source
Copy-Item (Join-Path $env:SystemRoot 'System32\whoami.exe') (Join-Path $source 'probe.exe')
$hash = Get-WsusFileSha256 -Path (Join-Path $source 'probe.exe')
$tag = 'AppPackager identity: lab:wsus-lifecycle-test/default'
$idOld = [guid]::NewGuid(); $idNew = [guid]::NewGuid()
$extra = New-Object System.Collections.Generic.List[string]
$created = New-Object System.Collections.Generic.List[string]

function New-Plan($Id, $Title, $Description, $Superseded = @()) {
    [pscustomobject]@{
        PackageId = $Id.ToString(); InstallerType = 'EXE'; InstallerFile = 'probe.exe'; Classification = 'Updates'; Title = $Title; Description = $Description
        VendorName = 'Lab Test'; ProductName = 'Lab Test'; SupportUrl = ''; CommandLine = '/?'; ReturnCodes = @()
        IsInstallable = '<lar:False />'; IsInstalled = '<lar:False />'; SupersededPackageIds = @($Superseded | ForEach-Object { $_.ToString() })
    }
}
function Publish($Id, $Title, $Description, $Superseded = @(), [switch]$Revise) {
    $request = [pscustomobject]@{ Settings = $settings; Plan = (New-Plan $Id $Title $Description $Superseded); ContentFolder = $source; PayloadFiles = @('probe.exe'); PayloadSha256 = @($hash); SkipFollowUp = $true }
    if ($Revise) {
        $request = [pscustomobject]@{ Settings = $settings; Revise = $true; ExistingPackageId = $Id.ToString(); PackageId = $Id.ToString(); SkipFollowUp = $true; ReviseTitle = $Title; ReviseDescription = $Description; Plan = (New-Plan $Id $Title $Description $Superseded) }
    }
    Invoke-WsusPublishCommit -Request $request
}
function Set-State($Action, $Ids, $Group = '', $Deadline = '') {
    (Invoke-WsusSetStateOperation -Request ([pscustomobject]@{ Settings = $settings; Action = $Action; PackageIds = @($Ids | ForEach-Object { $_.ToString() }); GroupName = $Group; DeadlineUtc = $Deadline })).Results
}

try {
    # Two versions: the new one supersedes the old one.
    $oldResult = Publish $idOld 'Lab Lifecycle Test 1.0' "Lab Lifecycle Test 1.0`r`n$tag; type Update; version 1.0"
    $created.Add($idOld.ToString())
    $newResult = Publish $idNew 'Lab Lifecycle Test 2.0' "Lab Lifecycle Test 2.0`r`n$tag; type Update; version 2.0" @($idOld)
    $created.Add($idNew.ToString())
    Assert-True ($oldResult.Published -and $newResult.Published) 'both test updates are published'
    Assert-True (Test-Path (Join-Path (Get-Share) $idNew.ToString())) 'the package folder is named by the package id'

    # A repeat publish compares the description on the server with the description it would publish, so the server must return the text unchanged.
    $sent = "Lab Lifecycle Test 2.0`r`n$tag; type Update; version 2.0"
    $back = [string](Get-Row $idNew.ToString()).Description
    Assert-True (($back -replace "`r?`n", "`n").TrimEnd() -ceq ($sent -replace "`r?`n", "`n").TrimEnd()) 'the description on the server is the description that was published'

    # Revision column.
    $row = Get-Row $idNew.ToString()
    Assert-True ($row.Revision -ge 1) "the list reports revision $($row.Revision)"
    Assert-True ([bool](Get-Row $idOld.ToString()).Superseded) 'the older update is reported as superseded'

    # Approval with a deadline, then approval for removal.
    $deadline = [datetime]::UtcNow.AddDays(3)
    $approve = @(Set-State 'Approve' @($idNew) 'All Computers' $deadline.ToString('o'))
    Assert-True $approve[0].Ok "approval for install with a UTC deadline works ($($approve[0].Message))"
    $update = Get-WsusUpdateObject -Server (Get-WsusServerConnection -Settings $settings) -PackageId $idNew
    $approval = @($update.GetUpdateApprovals() | Where-Object { [string]$_.Action -eq 'Install' }) | Select-Object -First 1
    Assert-True ($null -ne $approval -and [math]::Abs(($approval.Deadline.ToUniversalTime() - $deadline).TotalMinutes) -lt 2) "the approval carries the deadline ($($approval.Deadline.ToUniversalTime().ToString('o')))"
    Assert-True ((Get-Row $idNew.ToString()).ApprovedGroups -contains 'All Computers') 'the list shows the install approval'
    $removal = @(Set-State 'ApproveRemoval' @($idNew) 'All Computers')
    "RESULT approval for removal: ok=$($removal[0].Ok) message=$($removal[0].Message)"
    "RESULT removal groups in the list: $(((Get-Row $idNew.ToString()).RemovalGroups) -join ', ')"
    $badDeadline = $null
    try { [void](Set-State 'Approve' @($idNew) 'All Computers' 'not a date') } catch { $badDeadline = $_.Exception.Message }
    "RESULT bad deadline: $badDeadline"

    # An MSI update carries an uninstall command, so WSUS accepts an approval for removal: the removal approval must work for it.
    $msiFile = Get-ChildItem (Join-Path $env:ProgramData 'Package Cache'), (Join-Path $env:SystemRoot 'Installer') -Recurse -Filter *.msi -ErrorAction SilentlyContinue | Sort-Object Length | Select-Object -First 1
    if ($msiFile) {
        $msiSource = Join-Path $work 'msi'
        $null = New-Item -ItemType Directory -Force $msiSource
        Copy-Item $msiFile.FullName (Join-Path $msiSource 'probe.msi')
        $idMsi = [guid]::NewGuid()
        $msiPlan = New-Plan $idMsi 'Lab Lifecycle Test MSI 1.0' "Lab Lifecycle Test MSI 1.0`r`n$tag; type Update; version 1.0"
        $msiPlan.InstallerType = 'MSI'; $msiPlan.InstallerFile = 'probe.msi'; $msiPlan.CommandLine = '/qn'
        $msiHash = Get-WsusFileSha256 -Path (Join-Path $msiSource 'probe.msi')
        [void](Invoke-WsusPublishCommit -Request ([pscustomobject]@{ Settings = $settings; Plan = $msiPlan; ContentFolder = $msiSource; PayloadFiles = @('probe.msi'); PayloadSha256 = @($msiHash); SkipFollowUp = $true }))
        $created.Add($idMsi.ToString())
        $msiUpdate = Get-WsusUpdateObject -Server (Get-WsusServerConnection -Settings $settings) -PackageId $idMsi
        $supported = Get-WsusUninstallSupported -Update $msiUpdate
        "RESULT the MSI update reports UninstallationBehavior.IsSupported = $supported"
        Assert-True ($supported -eq [bool]$msiUpdate.UninstallationBehavior.IsSupported) 'the check reads UninstallationBehavior.IsSupported'
        $msiRemoval = @(Set-State 'ApproveRemoval' @($idMsi) 'All Computers')
        "RESULT approval for removal of the MSI update: ok=$($msiRemoval[0].Ok) message=$($msiRemoval[0].Message)"
        Assert-True ($msiRemoval[0].Ok -eq $supported) 'the removal approval works exactly when the update supports removal'
        if ($supported) { Assert-True ((Get-Row $idMsi.ToString()).RemovalGroups -contains 'All Computers') 'the list shows the removal approval' }
    }
    else { 'RESULT no MSI file on this server: the removal step for an MSI update was skipped' }

    # Revision of title and description.
    $revision = Publish $idNew 'Lab Lifecycle Test 2.0 (revised)' "Lab Lifecycle Test 2.0 revised`r`n$tag; type Update; version 2.0" @($idOld) -Revise
    Assert-True ($revision.Revised -and -not $revision.ReviseError) "RevisePackage revised the update ($($revision.ReviseError))"
    $row = Get-Row $idNew.ToString()
    Assert-True ($row.Title -eq 'Lab Lifecycle Test 2.0 (revised)') 'the revised title is on the server'
    $sentRevised = "Lab Lifecycle Test 2.0 revised`r`n$tag; type Update; version 2.0"
    Assert-True ((([string]$row.Description) -replace "`r?`n", "`n").TrimEnd() -ceq ($sentRevised -replace "`r?`n", "`n").TrimEnd()) 'the revised description is on the server unchanged'
    "RESULT revision after the revise: $($row.Revision)"

    # Expire the superseded update.
    $expire = @(Set-State 'Expire' @($idOld))
    Assert-True $expire[0].Ok "the superseded update is expired ($($expire[0].Message))"
    Assert-True ((Get-Row $idOld.ToString()).PublicationState -eq 'Expired') 'the list reports the update as expired'

    # Orphan folders: by id, by the old Title_PackageId name, and one that is too new to touch.
    $orphanA = [guid]::NewGuid().ToString(); $orphanB = 'Old Title_' + [guid]::NewGuid().ToString(); $orphanC = [guid]::NewGuid().ToString(); $keep = 'Notes without an id'
    foreach ($name in @($orphanA, $orphanB, $orphanC, $keep)) {
        $path = Join-Path (Get-Share) $name
        $null = New-Item -ItemType Directory -Path $path -Force
        Set-Content -LiteralPath (Join-Path $path 'file.txt') -Value 'x'
        $extra.Add($path)
    }
    foreach ($name in @($orphanA, $orphanB, $keep)) { (Get-Item -LiteralPath (Join-Path (Get-Share) $name)).LastWriteTimeUtc = [datetime]::UtcNow.AddHours(-3) }
    $clean = Invoke-WsusCleanupOperation -Request ([pscustomobject]@{ Settings = $settings })
    Assert-True ($clean.Cleanup.Ok) "the WSUS cleanup ran (freed $($clean.Cleanup.DiskSpaceFreed) bytes, declined $($clean.Cleanup.ExpiredUpdatesDeclined) expired)"
    Assert-True ($clean.FoldersRead) 'the package folders were read'
    Assert-True (-not (Test-Path (Join-Path (Get-Share) $orphanA))) 'the orphan folder named by an id is deleted'
    Assert-True (-not (Test-Path (Join-Path (Get-Share) $orphanB))) 'the orphan folder with the old Title_PackageId name is deleted'
    Assert-True (Test-Path (Join-Path (Get-Share) $orphanC)) 'a new folder is left alone'
    Assert-True (Test-Path (Join-Path (Get-Share) $keep)) 'a folder without a package id is left alone'
    Assert-True (Test-Path (Join-Path (Get-Share) $idNew.ToString())) 'the folder of a live update stays'
    Assert-True (Test-Path (Join-Path (Get-Share) $idOld.ToString())) 'the folder of an expired update stays'
    $again = Invoke-WsusCleanupOperation -Request ([pscustomobject]@{ Settings = $settings; MinimumAgeMinutes = 0 })
    Assert-True (-not (Test-Path (Join-Path (Get-Share) $orphanC))) 'with no minimum age the new orphan is deleted too'

    # Remove with an old-named folder: the folder of the older update is renamed to the old naming first.
    Rename-Item -LiteralPath (Join-Path (Get-Share) $idOld.ToString()) -NewName ('Lab Lifecycle Test 1.0_' + $idOld.ToString())
    $remove = @(Set-State 'Remove' @($idNew, $idOld))
    "RESULT remove: $(($remove | ForEach-Object { "$($_.PackageId.Substring(0,8)) ok=$($_.Ok) $($_.Message) folder=$($_.FolderError)" }) -join ' | ')"
    foreach ($entry in $remove) { Assert-True ($entry.Ok -and -not $entry.FolderError) "removed $($entry.PackageId.Substring(0, 8)) with its folder" }
    Assert-True (-not (Test-Path (Join-Path (Get-Share) $idNew.ToString()))) 'the package folder of the new update is gone'
    Assert-True (-not (Test-Path (Join-Path (Get-Share) ('Lab Lifecycle Test 1.0_' + $idOld.ToString())))) 'the old-named folder of the old update is gone'
    'PASS: the update life works on this server.'
}
finally {
    foreach ($id in $created) { try { [void](Set-State 'Remove' @($id)) } catch { "cleanup: $($_.Exception.Message)" } }
    foreach ($path in $extra) { Remove-Item -LiteralPath $path -Recurse -Force -ErrorAction SilentlyContinue }
    foreach ($id in $created) { Get-ChildItem -LiteralPath (Get-Share) -Directory -ErrorAction SilentlyContinue | Where-Object { $_.Name -like "*$id" } | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue }
    Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
    foreach ($storeName in $trustAdded) { Remove-Item "Cert:\LocalMachine\$storeName\$($certificate.Thumbprint)" -ErrorAction SilentlyContinue }
}
