#Requires -Version 5.1
<#
.SYNOPSIS
    The one place the application calls Microsoft.UpdateServices.Administration.

.DESCRIPTION
    Runs under Windows PowerShell 5.1: the WSUS administration API is a .NET
    Framework assembly. Every value arrives in the JSON request file named by
    -InputPath; the script text itself carries none. A PFX password arrives on
    standard input, never in a file or on the command line. The result is one
    JSON document written to the request's ResultPath.

    Result: { Ok, Operation, ErrorKind, Error, Data }. ErrorKind is one of
    ApiMissing, Unreachable, Connect, NotAdministrator, InsecureConnection,
    NoCertificate, SelfSignedRefused, PublishRejected, Input, Failed.

    Dot-sourcing the script defines its functions without running a request.
#>
param([string]$InputPath = '')

Set-StrictMode -Version 2.0

$script:WsusAdministrationAssemblyName = 'Microsoft.UpdateServices.Administration'

class WsusAdapterError : System.Exception {
    [string]$Kind
    WsusAdapterError([string]$kind, [string]$message) : base($message) { $this.Kind = $kind }
}

function Get-InputValue {
    param($InputObject, [Parameter(Mandatory)][string]$Name, $Default = $null)
    if ($null -eq $InputObject) { return $Default }
    $property = $InputObject.PSObject.Properties[$Name]
    if ($property -and $null -ne $property.Value) { return $property.Value }
    return $Default
}

function Get-WsusErrorMessage {
    # API failures arrive wrapped in MethodInvocationException; the inner
    # exception carries the server's own text.
    param([Parameter(Mandatory)]$ErrorRecord)
    $exception = $ErrorRecord
    if ($ErrorRecord -is [System.Management.Automation.ErrorRecord]) { $exception = $ErrorRecord.Exception }
    while ($exception -is [System.Management.Automation.MethodInvocationException] -and $exception.InnerException) {
        $exception = $exception.InnerException
    }
    return [string]$exception.Message
}

function Get-WsusErrorKind {
    param([Parameter(Mandatory)]$ErrorRecord)
    $exception = $ErrorRecord
    if ($ErrorRecord -is [System.Management.Automation.ErrorRecord]) { $exception = $ErrorRecord.Exception }
    if ($exception -is [WsusAdapterError]) { return $exception.Kind }
    return 'Failed'
}

function Import-WsusAdministrationAssembly {
    $loaded = @([AppDomain]::CurrentDomain.GetAssemblies() | Where-Object { $_.GetName().Name -eq $script:WsusAdministrationAssemblyName })
    if ($loaded.Count -gt 0) { return $loaded[0] }
    if ($PSVersionTable.PSEdition -eq 'Core') {
        throw [WsusAdapterError]::new('ApiMissing', 'The WSUS administration API is a .NET Framework assembly and does not load in PowerShell 7. Run AppPackager under Windows PowerShell 5.1 (powershell.exe).')
    }
    $assembly = $null
    try { $assembly = [System.Reflection.Assembly]::LoadWithPartialName($script:WsusAdministrationAssemblyName) } catch { $assembly = $null }
    if ($assembly) { return $assembly }
    $programFiles = if ($env:ProgramW6432) { $env:ProgramW6432 } else { $env:ProgramFiles }
    $path = [System.IO.Path]::Combine([string]$programFiles, 'Update Services\Api\Microsoft.UpdateServices.Administration.dll')
    if (Test-Path -LiteralPath $path -PathType Leaf) { return [System.Reflection.Assembly]::LoadFrom($path) }
    throw [WsusAdapterError]::new('ApiMissing', ('The WSUS administration API is not installed on this computer. Install the WSUS console: on Windows 10 or 11, ' +
        'Settings > System > Optional features > RSAT: Windows Server Update Services Tools (Add-WindowsCapability -Online -Name Rsat.WSUS.Tools~~~~0.0.1.0); ' +
        'on Windows Server, Install-WindowsFeature UpdateServices-UI.'))
}

function Test-WsusServerReachable {
    # A short TCP probe first: the API's own connect waits out a full HTTP
    # timeout against an address that never answers.
    param([Parameter(Mandatory)][string]$ServerName, [Parameter(Mandatory)][int]$PortNumber, [int]$TimeoutMilliseconds = 5000)
    $client = New-Object System.Net.Sockets.TcpClient
    try {
        $pending = $client.BeginConnect($ServerName, $PortNumber, $null, $null)
        if (-not $pending.AsyncWaitHandle.WaitOne($TimeoutMilliseconds)) {
            throw [WsusAdapterError]::new('Unreachable', ('WSUS server {0} did not answer on port {1} within {2} seconds.' -f $ServerName, $PortNumber, [int]($TimeoutMilliseconds / 1000)))
        }
        try { $client.EndConnect($pending) }
        catch { throw [WsusAdapterError]::new('Unreachable', ('WSUS server {0} refused port {1}: {2}' -f $ServerName, $PortNumber, (Get-WsusErrorMessage -ErrorRecord $_))) }
    }
    finally { $client.Close() }
}

function Test-WsusServerIsLocal {
    # The API reports only its parameterless local connection as secure; a
    # connection to this computer by name reports insecure and would refuse
    # a PFX import on the WSUS server itself.
    param([Parameter(Mandatory)][string]$ServerName)
    $name = $ServerName.Trim().TrimEnd('.')
    if ($name -in @('localhost', '127.0.0.1')) { return $true }
    if ($name -ieq $env:COMPUTERNAME) { return $true }
    $fqdn = ''
    try { $fqdn = [System.Net.Dns]::GetHostEntry([System.Net.Dns]::GetHostName()).HostName } catch { $fqdn = '' }
    return ([bool]$fqdn -and $name -ieq $fqdn)
}

function New-WsusServerObject {
    param([Parameter(Mandatory)][string]$ServerName, [Parameter(Mandatory)][bool]$UseSsl, [Parameter(Mandatory)][int]$PortNumber)
    if (Test-WsusServerIsLocal -ServerName $ServerName) {
        $server = [Microsoft.UpdateServices.Administration.AdminProxy]::GetUpdateServer()
    }
    else {
        $server = [Microsoft.UpdateServices.Administration.AdminProxy]::GetUpdateServer($ServerName, $UseSsl, $PortNumber)
    }
    $server.PreferredCulture = 'en'
    return $server
}

function Get-WsusServerConnection {
    param([Parameter(Mandatory)]$Settings)
    $serverName = [string](Get-InputValue $Settings 'ServerName' '')
    $portNumber = [int](Get-InputValue $Settings 'PortNumber' 8530)
    $useSsl = [bool](Get-InputValue $Settings 'UseSsl' $false)
    if ([string]::IsNullOrWhiteSpace($serverName)) { throw [WsusAdapterError]::new('Input', 'No WSUS server is configured.') }
    [void](Import-WsusAdministrationAssembly)
    Test-WsusServerReachable -ServerName $serverName -PortNumber $portNumber
    try { return (New-WsusServerObject -ServerName $serverName -UseSsl $useSsl -PortNumber $portNumber) }
    catch { throw [WsusAdapterError]::new('Connect', (Get-WsusErrorMessage -ErrorRecord $_)) }
}

function Get-WsusUserRoleName {
    param([Parameter(Mandatory)]$Server)
    return [string]$Server.GetCurrentUserRole()
}

function Assert-WsusAdministrator {
    # Publishing, approval and certificate changes need WSUS Administrators
    # membership; the role check names that before a call fails halfway.
    param([Parameter(Mandatory)]$Server)
    $role = Get-WsusUserRoleName -Server $Server
    if ($role -ne 'Administrator') {
        throw [WsusAdapterError]::new('NotAdministrator', ('The account {0}\{1} has the role {2} on WSUS {3}. Add it to the WSUS Administrators group on the server.' -f $env:USERDOMAIN, $env:USERNAME, $role, [string]$Server.Name))
    }
}

function Get-WsusSigningCertificateObject {
    # The API saves the public certificate to a file on this computer rather
    # than returning it. $null when the server hands back no certificate.
    param([Parameter(Mandatory)]$Server)
    $path = [System.IO.Path]::Combine([System.IO.Path]::GetTempPath(), ('apwsus-cert-' + [guid]::NewGuid().ToString('N') + '.cer'))
    try {
        try { $Server.GetConfiguration().GetSigningCertificate($path) }
        catch {
            # A server without a registered certificate answers with the
            # Win32 file-not-found error rather than an empty result.
            $inner = $_.Exception
            while ($inner.InnerException) { $inner = $inner.InnerException }
            $nativeCode = $null
            if ($inner.PSObject.Properties['NativeErrorCode']) { $nativeCode = $inner.NativeErrorCode }
            if ($nativeCode -eq 2 -or $inner.HResult -eq -2147024894 -or $inner.Message -match 'cannot find the file') { return $null }
            throw
        }
        if (-not (Test-Path -LiteralPath $path -PathType Leaf) -or (Get-Item -LiteralPath $path).Length -eq 0) { return $null }
        return (New-Object System.Security.Cryptography.X509Certificates.X509Certificate2(, [System.IO.File]::ReadAllBytes($path)))
    }
    finally { Remove-Item -LiteralPath $path -Force -ErrorAction SilentlyContinue }
}

function ConvertTo-WsusCertificateInfo {
    param($Certificate)
    if ($null -eq $Certificate) { return $null }
    $keyLength = 0
    try { $keyLength = [int]$Certificate.PublicKey.Key.KeySize } catch { $keyLength = 0 }
    return [ordered]@{
        Subject    = [string]$Certificate.Subject
        Issuer     = [string]$Certificate.Issuer
        Thumbprint = [string]$Certificate.Thumbprint
        NotBefore  = ([datetime]$Certificate.NotBefore).ToUniversalTime().ToString('o')
        NotAfter   = ([datetime]$Certificate.NotAfter).ToUniversalTime().ToString('o')
        KeyLength  = $keyLength
    }
}

function Get-WsusLocallyPublishedUpdateObjects {
    param([Parameter(Mandatory)]$Server)
    $scope = New-Object Microsoft.UpdateServices.Administration.UpdateScope
    $scope.UpdateSources = [Microsoft.UpdateServices.Administration.UpdateSources]::Other
    return @($Server.GetUpdates($scope))
}

function Get-WsusUpdateObject {
    # $null when no update carries this id.
    param([Parameter(Mandatory)]$Server, [Parameter(Mandatory)][guid]$PackageId)
    try { return $Server.GetUpdate((New-Object Microsoft.UpdateServices.Administration.UpdateRevisionId($PackageId))) }
    catch {
        $inner = $_.Exception
        while ($inner.InnerException) { $inner = $inner.InnerException }
        if ($inner.GetType().Name -eq 'WsusObjectNotFoundException' -or (Get-WsusErrorMessage -ErrorRecord $_) -match 'not found|could not be found|does not exist') { return $null }
        throw
    }
}

function Get-WsusComputerGroupObjects {
    param([Parameter(Mandatory)]$Server)
    return @($Server.GetComputerTargetGroups())
}

function ConvertTo-WsusDeadline {
    # The API takes the deadline of an approval as a UTC time. $null means no deadline.
    param($Text)
    if ($null -eq $Text -or [string]::IsNullOrWhiteSpace([string]$Text)) { return $null }
    # ConvertFrom-Json in Windows PowerShell 5.1 turns an ISO text into a local DateTime already.
    if ($Text -is [datetime]) { return [datetime]::SpecifyKind($Text.ToUniversalTime(), [System.DateTimeKind]::Utc) }
    $parsed = [datetime]::MinValue
    if (-not [datetime]::TryParse([string]$Text, [System.Globalization.CultureInfo]::InvariantCulture, [System.Globalization.DateTimeStyles]'AssumeUniversal,AdjustToUniversal', [ref]$parsed)) {
        throw [WsusAdapterError]::new('Input', ("The deadline '{0}' is not a date and time." -f [string]$Text))
    }
    return [datetime]::SpecifyKind($parsed, [System.DateTimeKind]::Utc)
}

function Invoke-WsusUpdateApproval {
    # Action is Install or Uninstall. A past deadline applies at the next client scan.
    param([Parameter(Mandatory)]$Server, [Parameter(Mandatory)]$Update, [Parameter(Mandatory)][string]$GroupName,
        [ValidateSet('Install', 'Uninstall')][string]$Action = 'Install', $DeadlineUtc = $null)
    $group = @(Get-WsusComputerGroupObjects -Server $Server | Where-Object { [string]$_.Name -eq $GroupName }) | Select-Object -First 1
    if (-not $group) { throw ("WSUS has no computer group named '{0}'." -f $GroupName) }
    $approvalAction = [Microsoft.UpdateServices.Administration.UpdateApprovalAction]$Action
    if ($null -ne $DeadlineUtc) { [void]$Update.Approve($approvalAction, $group, [datetime]$DeadlineUtc) }
    else { [void]$Update.Approve($approvalAction, $group) }
}

function Get-WsusUninstallSupported {
    # WSUS accepts an approval for removal only when the update says it
    # supports removal. The API can return no behavior object.
    param([Parameter(Mandatory)]$Update)
    $behavior = Get-InputValue $Update 'UninstallationBehavior'
    if ($null -eq $behavior) { return $false }
    return [bool](Get-InputValue $behavior 'IsSupported' $false)
}

function Invoke-WsusUpdateDecline { param([Parameter(Mandatory)]$Update) $Update.Decline() }

function Invoke-WsusUpdateExpiry { param([Parameter(Mandatory)]$Update) $Update.ExpirePackage() }

function Invoke-WsusUpdateDeletion {
    param([Parameter(Mandatory)]$Server, [Parameter(Mandatory)][guid]$UpdateId)
    $Server.DeleteUpdate($UpdateId)
}

function Get-WsusPackageShareRoot {
    param([Parameter(Mandatory)]$Server)
    return ('\\{0}\UpdateServicesPackages' -f [string]$Server.Name)
}

function Get-WsusPackageFolderId {
    # The package id in a folder name: the whole name, or the text after the
    # last underscore (folders from older builds are named Title_PackageId).
    # $null for a folder that carries no package id.
    param([Parameter(Mandatory)][AllowEmptyString()][string]$FolderName)
    $match = [regex]::Match($FolderName, '(?i)(?:^|_)([0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})$')
    if ($match.Success) { return $match.Groups[1].Value.ToLowerInvariant() }
    return $null
}

function Get-WsusPackageFolderObjects {
    # The package folders on the server share, as name and last write time (UTC).
    param([Parameter(Mandatory)]$Server)
    $root = Get-WsusPackageShareRoot -Server $Server
    if (-not (Test-Path -LiteralPath $root -PathType Container)) { return @() }
    return @(Get-ChildItem -LiteralPath $root -Directory -ErrorAction Stop | ForEach-Object { [pscustomobject]@{ Name = [string]$_.Name; LastWriteUtc = $_.LastWriteTimeUtc } })
}

function Remove-WsusPackageFolderByName {
    # A share can hold a file open for a moment after the update is deleted;
    # the delete is tried three times.
    param([Parameter(Mandatory)]$Server, [Parameter(Mandatory)][string]$FolderName)
    $folder = Join-Path (Get-WsusPackageShareRoot -Server $Server) $FolderName
    for ($attempt = 1; $attempt -le 3; $attempt++) {
        try { Remove-Item -LiteralPath $folder -Recurse -Force -ErrorAction Stop; return }
        catch { if ($attempt -eq 3) { throw }; Start-Sleep -Milliseconds 700 }
    }
}

function Remove-WsusPackageFolder {
    # Deleting an update leaves its signed cab in the server's
    # UpdateServicesPackages share. The folder is named by the package id
    # (older builds: Title_PackageId) and belongs to that one update. Returns
    # the number of folders deleted.
    param([Parameter(Mandatory)]$Server, [Parameter(Mandatory)][guid]$PackageId)
    $id = $PackageId.ToString().ToLowerInvariant()
    $deleted = 0
    foreach ($folder in @(Get-WsusPackageFolderObjects -Server $Server | Where-Object { (Get-WsusPackageFolderId -FolderName $_.Name) -eq $id })) {
        Remove-WsusPackageFolderByName -Server $Server -FolderName $folder.Name
        $deleted++
    }
    return $deleted
}

function Select-WsusOrphanFolders {
    # A folder is an orphan when its name carries a package id and no update
    # on the server has that id, and it has not changed in the last
    # MinimumAgeMinutes (a publish that is still running owns its new folder).
    param([Parameter(Mandatory)]$Folders, [Parameter(Mandatory)][AllowEmptyCollection()][string[]]$UpdateIds, [int]$MinimumAgeMinutes = 10, [datetime]$NowUtc = [datetime]::UtcNow)
    $known = @{}
    foreach ($id in $UpdateIds) { $known[([string]$id).ToLowerInvariant()] = $true }
    $orphans = New-Object System.Collections.Generic.List[object]
    foreach ($folder in @($Folders)) {
        $id = Get-WsusPackageFolderId -FolderName ([string]$folder.Name)
        if (-not $id -or $known.ContainsKey($id)) { continue }
        $young = ($NowUtc - ([datetime]$folder.LastWriteUtc)).TotalMinutes -lt $MinimumAgeMinutes
        $orphans.Add([pscustomobject]@{ Name = [string]$folder.Name; Young = $young })
    }
    return @($orphans.ToArray())
}

function Invoke-WsusServerCleanup {
    # The server cleanup of the WSUS console, limited to the two steps that
    # matter for local publishing: delete local published content files that
    # no update needs, and decline expired updates.
    param([Parameter(Mandatory)]$Server)
    $scope = New-Object Microsoft.UpdateServices.Administration.CleanupScope
    $scope.CleanupLocalPublishedContentFiles = $true
    $scope.DeclineExpiredUpdates = $true
    $results = $Server.GetCleanupManager().PerformCleanup($scope)
    return [ordered]@{
        DiskSpaceFreed         = [long](Get-InputValue $results 'DiskSpaceFreed' 0)
        ExpiredUpdatesDeclined = [int](Get-InputValue $results 'ExpiredUpdatesDeclined' 0)
    }
}

function Invoke-WsusCatalogImport {
    param([Parameter(Mandatory)]$Server, [Parameter(Mandatory)][guid]$UpdateId)
    $Server.ImportUpdateFromCatalogSite($UpdateId.ToString(), [string[]]@())
}

function Resolve-WsusPayloadPath {
    # A recorded payload path resolves inside the content folder or not at
    # all: a rooted, drive-relative, stream, or parent-relative path would
    # copy a file from elsewhere on this computer into a signed update.
    param([Parameter(Mandatory)][string]$ContentFolder, [Parameter(Mandatory)][AllowEmptyString()][string]$RelativePath)
    if ([string]::IsNullOrWhiteSpace($RelativePath) -or $RelativePath.Contains(':') -or [System.IO.Path]::IsPathRooted($RelativePath)) {
        throw [WsusAdapterError]::new('Input', ("The staged file path '{0}' is not a path inside the content folder." -f $RelativePath))
    }
    $root = [System.IO.Path]::GetFullPath($ContentFolder).TrimEnd('\')
    $full = [System.IO.Path]::GetFullPath([System.IO.Path]::Combine($root, $RelativePath))
    if (-not $full.StartsWith($root + '\', [System.StringComparison]::OrdinalIgnoreCase)) {
        throw [WsusAdapterError]::new('Input', ("The staged file path '{0}' points outside the content folder." -f $RelativePath))
    }
    return $full
}

function Get-WsusFileSha256 {
    param([Parameter(Mandatory)][string]$Path)
    $algorithm = [System.Security.Cryptography.SHA256]::Create()
    $stream = [System.IO.File]::OpenRead($Path)
    try { return ([System.BitConverter]::ToString($algorithm.ComputeHash($stream))).Replace('-', '') }
    finally { $stream.Dispose(); $algorithm.Dispose() }
}

function New-WsusSoftwareDistributionPackageFile {
    # Builds the Software Distribution Package through the API class, which
    # computes the file digests and writes schema-valid XML.
    param([Parameter(Mandatory)]$Plan, [Parameter(Mandatory)][string]$SourceFolder, [Parameter(Mandatory)][string]$Path)

    $sdp = New-Object Microsoft.UpdateServices.Administration.SoftwareDistributionPackage
    $installerPath = Resolve-WsusPayloadPath -ContentFolder $SourceFolder -RelativePath ([string]$Plan.InstallerFile)
    if ([string]$Plan.InstallerType -eq 'MSI') { $sdp.PopulatePackageFromWindowsInstaller($installerPath) }
    else { $sdp.PopulatePackageFromExe($installerPath) }

    $sdp.PackageId = [guid][string]$Plan.PackageId
    # Every package is a WSUS Update: WSUS files an Application package under
    # the Applications classification, which a Configuration Manager
    # software update point cannot subscribe to. Classification is an
    # Update-only property: the type is set first.
    $sdp.PackageType = [Microsoft.UpdateServices.Administration.PackageType]::Update
    $sdp.PackageUpdateClassification = [Microsoft.UpdateServices.Administration.PackageUpdateClassification][string]$Plan.Classification
    $sdp.Title = [string]$Plan.Title
    $sdp.Description = [string]$Plan.Description
    $sdp.VendorName = [string]$Plan.VendorName
    $sdp.ProductNames.Clear()
    [void]$sdp.ProductNames.Add([string]$Plan.ProductName)
    $supportUri = $null
    $supportUrl = [string](Get-InputValue $Plan 'SupportUrl' '')
    if ($supportUrl -and [Uri]::TryCreate($supportUrl, [UriKind]::Absolute, [ref]$supportUri)) { $sdp.SupportUrl = $supportUri }
    $sdp.IsInstallable = [string]$Plan.IsInstallable
    foreach ($superseded in @(Get-InputValue $Plan 'SupersededPackageIds' @())) { $sdp.SupersededPackages.Add([guid][string]$superseded) }

    # Populate writes item-level rules (InstalledOnce for an EXE,
    # MsiApplicationInstalled for an MSI) that are ANDed with any package
    # rule; the item rules are replaced so detection means what the manifest
    # says.
    $item = $sdp.InstallableItems[0]
    $item.IsInstallableApplicabilityRule = [string]$Plan.IsInstallable
    $item.IsInstalledApplicabilityRule = [string]$Plan.IsInstalled
    if ([string]$Plan.InstallerType -eq 'MSI') {
        $item.InstallCommandLine = [string]$Plan.CommandLine
    }
    else {
        $item.Arguments = [string]$Plan.CommandLine
        $item.RebootByDefault = $false
        $item.DefaultResult = [Microsoft.UpdateServices.Administration.InstallationResult]::Failed
        $item.ReturnCodes.Clear()
        foreach ($code in @(Get-InputValue $Plan 'ReturnCodes' @())) {
            $returnCode = New-Object Microsoft.UpdateServices.Administration.ReturnCode
            $returnCode.ReturnCodeValue = [int]$code.Code
            $returnCode.InstallationResult = [Microsoft.UpdateServices.Administration.InstallationResult][string]$code.Result
            $returnCode.IsRebootRequired = [bool]$code.Reboot
            $item.ReturnCodes.Add($returnCode)
        }
        # An item that can request user input is excluded from automatic
        # installation.
        if ($null -eq $item.InstallBehavior) { $item.InstallBehavior = New-Object Microsoft.UpdateServices.Administration.InstallBehavior }
        $item.InstallBehavior.CanRequestUserInput = $false
        $item.InstallBehavior.Impact = [Microsoft.UpdateServices.Administration.InstallationImpact]::Normal
        $item.InstallBehavior.RebootBehavior = [Microsoft.UpdateServices.Administration.RebootBehavior]::CanRequestReboot
    }
    $sdp.Save($Path)
}

function Invoke-WsusPublisher {
    # The package folder on the server takes the package id as its name, so
    # a later removal finds it whatever the server's default naming is.
    param([Parameter(Mandatory)]$Server, [Parameter(Mandatory)][string]$SdpPath, [Parameter(Mandatory)][string]$SourceFolder, [Parameter(Mandatory)][guid]$PackageId)
    $publisher = $Server.GetPublisher($SdpPath)
    $publisher.PublishPackage($SourceFolder, $PackageId.ToString())
}

function Invoke-WsusPackageRevision {
    # Revises an update in place: the server exports the package metadata, the
    # title and the description change, and the publisher revises the package
    # with the same package id. RevisePackage performs no file operation, and
    # the approvals move to the new revision. A binary or rule change is a new
    # update instead.
    param([Parameter(Mandatory)]$Server, [Parameter(Mandatory)]$Update, [Parameter(Mandatory)][string]$Title, [Parameter(Mandatory)][AllowEmptyString()][string]$Description)
    $path = [System.IO.Path]::Combine([System.IO.Path]::GetTempPath(), ('apwsus-revise-' + [guid]::NewGuid().ToString('N') + '.xml'))
    try {
        $Server.ExportPackageMetadata($Update.Id, $path)
        $sdp = New-Object Microsoft.UpdateServices.Administration.SoftwareDistributionPackage($path)
        $sdp.Title = $Title
        $sdp.Description = $Description
        $sdp.Save($path)
        $Server.GetPublisher($path).RevisePackage()
    }
    finally { Remove-Item -LiteralPath $path -Force -ErrorAction SilentlyContinue }
}

function Get-WsusUpdateRevisionNumber {
    param($Update)
    try { return [int]$Update.Id.RevisionNumber } catch { return 0 }
}

function Invoke-WsusRevision {
    # One revision with its own result. WSUS refuses a revision of an expired
    # update, so that is reported before the call.
    param([Parameter(Mandatory)]$Server, [Parameter(Mandatory)][guid]$PackageId, [Parameter(Mandatory)][string]$Title, [Parameter(Mandatory)][AllowEmptyString()][string]$Description)
    $entry = [ordered]@{ PackageId = $PackageId.ToString(); Title = ''; Found = $true; Ok = $false; Message = ''; OldRevision = 0; NewRevision = 0 }
    try {
        $update = Get-WsusUpdateObject -Server $Server -PackageId $PackageId
        if (-not $update) { $entry.Found = $false; return $entry }
        $entry.Title = [string]$update.Title
        $entry.OldRevision = Get-WsusUpdateRevisionNumber -Update $update
        $entry.NewRevision = $entry.OldRevision
        if ([string](Get-InputValue $update 'PublicationState' '') -eq 'Expired') { $entry.Message = 'The update is expired. WSUS cannot revise an expired update.'; return $entry }
        Invoke-WsusPackageRevision -Server $Server -Update $update -Title $Title -Description $Description
        $revised = Get-WsusUpdateObject -Server $Server -PackageId $PackageId
        if ($revised) { $entry.NewRevision = Get-WsusUpdateRevisionNumber -Update $revised; $entry.Title = [string]$revised.Title }
        $entry.Ok = $true
    }
    catch { $entry.Message = Get-WsusErrorMessage -ErrorRecord $_ }
    return $entry
}

function Read-WsusPfxPassword {
    # The password is the first line of standard input; it is never written
    # to the request file or the command line. The parent writes UTF-8, and
    # [Console]::In decodes with the console input code page instead.
    $reader = New-Object System.IO.StreamReader -ArgumentList ([Console]::OpenStandardInput()), (New-Object System.Text.UTF8Encoding -ArgumentList $false)
    $line = $reader.ReadLine()
    $secure = New-Object System.Security.SecureString
    if ($null -ne $line) { foreach ($character in $line.ToCharArray()) { $secure.AppendChar($character) } }
    $secure.MakeReadOnly()
    return $secure
}

function Get-WsusApprovalText {
    # One approval as the Approved For column shows it: the group, then
    # "remove" for an approval for removal, then the deadline in UTC.
    param([Parameter(Mandatory)][string]$GroupName, [string]$Action, $Deadline)
    $notes = New-Object System.Collections.Generic.List[string]
    if ($Action -eq 'Uninstall') { $notes.Add('remove') }
    if ($null -ne $Deadline) {
        try {
            $utc = ([datetime]$Deadline).ToUniversalTime()
            # A date at the end of time means the approval has no deadline.
            if ($utc.Year -lt 9999) { $notes.Add(('deadline {0:yyyy-MM-dd HH:mm} UTC' -f $utc)) }
        }
        catch { $null = $_ }
    }
    if ($notes.Count -gt 0) { return ('{0} ({1})' -f $GroupName, ($notes.ToArray() -join ', ')) }
    return $GroupName
}

function Get-WsusUpdateRow {
    param([Parameter(Mandatory)]$Update, [hashtable]$GroupNames = @{})
    $approved = New-Object System.Collections.Generic.List[string]
    $removal = New-Object System.Collections.Generic.List[string]
    $approvedFor = New-Object System.Collections.Generic.List[string]
    $approvalsRead = $true
    try {
        foreach ($approval in @($Update.GetUpdateApprovals())) {
            $action = [string]$approval.Action
            if ($action -notin @('Install', 'Uninstall')) { continue }
            $groupId = [string]$approval.ComputerTargetGroupId
            $name = $(if ($GroupNames.ContainsKey($groupId)) { $GroupNames[$groupId] } else { $groupId })
            if ($action -eq 'Install') { $approved.Add($name) } else { $removal.Add($name) }
            $approvedFor.Add((Get-WsusApprovalText -GroupName $name -Action $action -Deadline (Get-InputValue $approval 'Deadline')))
        }
    }
    catch { $approvalsRead = $false }
    $revision = Get-WsusUpdateRevisionNumber -Update $Update
    $created = ''
    try { $created = ([datetime]$Update.CreationDate).ToUniversalTime().ToString('o') } catch { $created = '' }
    return [ordered]@{
        PackageId        = [string]$Update.Id.UpdateId
        Title            = [string]$Update.Title
        Description      = [string]$Update.Description
        Created          = $created
        Revision         = $revision
        ApprovedGroups   = @($approved.ToArray())
        RemovalGroups    = @($removal.ToArray())
        ApprovedFor      = ($approvedFor.ToArray() -join '; ')
        ApprovalsRead    = $approvalsRead
        Declined         = [bool]$Update.IsDeclined
        Superseded       = [bool]$Update.IsSuperseded
        PublicationState = [string](Get-InputValue $Update 'PublicationState' '')
    }
}

function Get-WsusGroupNameMap {
    param([Parameter(Mandatory)]$Server)
    $names = @{}
    try { foreach ($group in @(Get-WsusComputerGroupObjects -Server $Server)) { $names[[string]$group.Id] = [string]$group.Name } } catch { $names = @{} }
    return $names
}

# ---------------------------------------------------------------------------
# Operations: each takes the request and returns the Data object.
# ---------------------------------------------------------------------------

function Invoke-WsusStatusOperation {
    param([Parameter(Mandatory)]$Request)
    $settings = Get-InputValue $Request 'Settings'
    $api = [ordered]@{ Available = $false; Version = ''; Location = ''; Reason = '' }
    try {
        $assembly = Import-WsusAdministrationAssembly
        $api.Available = $true; $api.Version = [string]$assembly.GetName().Version; $api.Location = [string]$assembly.Location
    }
    catch { $api.Reason = Get-WsusErrorMessage -ErrorRecord $_ }
    $data = [ordered]@{
        Api = $api; Connected = $false; ServerName = [string](Get-InputValue $settings 'ServerName' ''); Version = ''; Role = ''
        RoleError = ''; SecureConnection = $false; SigningCertificate = $null; CertificateError = ''; ConnectErrorKind = ''; ConnectError = ''
    }
    try { $server = Get-WsusServerConnection -Settings $settings }
    catch {
        $data.ConnectErrorKind = Get-WsusErrorKind -ErrorRecord $_
        $data.ConnectError = Get-WsusErrorMessage -ErrorRecord $_
        return $data
    }
    $data.Connected = $true
    $data.ServerName = [string]$server.Name
    $data.Version = [string]$server.Version
    try { $data.Role = Get-WsusUserRoleName -Server $server } catch { $data.RoleError = Get-WsusErrorMessage -ErrorRecord $_ }
    try { $data.SigningCertificate = ConvertTo-WsusCertificateInfo -Certificate (Get-WsusSigningCertificateObject -Server $server) }
    catch { $data.CertificateError = Get-WsusErrorMessage -ErrorRecord $_ }
    try { $data.SecureConnection = [bool]$server.IsConnectionSecureForApiRemoting } catch { $data.SecureConnection = $false }
    return $data
}

function Invoke-WsusCreateSelfSignedOperation {
    param([Parameter(Mandatory)]$Request)
    $server = Get-WsusServerConnection -Settings (Get-InputValue $Request 'Settings')
    Assert-WsusAdministrator -Server $server
    $configuration = $server.GetConfiguration()
    try { $configuration.SetSigningCertificate() }
    catch { throw [WsusAdapterError]::new('SelfSignedRefused', (Get-WsusErrorMessage -ErrorRecord $_)) }
    $configuration.Save()
    return (Invoke-WsusStatusOperation -Request $Request)
}

function Invoke-WsusImportPfxOperation {
    param([Parameter(Mandatory)]$Request)
    $pfxPath = [string](Get-InputValue $Request 'PfxPath' '')
    if (-not (Test-Path -LiteralPath $pfxPath -PathType Leaf)) { throw [WsusAdapterError]::new('Input', ('PFX file not found: {0}' -f $pfxPath)) }
    $password = Read-WsusPfxPassword
    $server = Get-WsusServerConnection -Settings (Get-InputValue $Request 'Settings')
    Assert-WsusAdministrator -Server $server
    # The PFX bytes and the password travel inside the API request.
    if (-not [bool]$server.IsConnectionSecureForApiRemoting) {
        throw [WsusAdapterError]::new('InsecureConnection', 'Importing a PFX sends its private key and password to the server inside the API call, and this connection is not secure. Connect with SSL, or run AppPackager on the WSUS server.')
    }
    $configuration = $server.GetConfiguration()
    $configuration.SetSigningCertificate($pfxPath, $password)
    $configuration.Save()
    $password.Dispose()
    return (Invoke-WsusStatusOperation -Request $Request)
}

function Invoke-WsusExportCerOperation {
    param([Parameter(Mandatory)]$Request)
    $path = [string](Get-InputValue $Request 'CerPath' '')
    if ([string]::IsNullOrWhiteSpace($path)) { throw [WsusAdapterError]::new('Input', 'No certificate file path was given.') }
    $server = Get-WsusServerConnection -Settings (Get-InputValue $Request 'Settings')
    $certificate = Get-WsusSigningCertificateObject -Server $server
    if (-not $certificate) { throw [WsusAdapterError]::new('NoCertificate', ('WSUS server {0} has no signing certificate to export.' -f [string]$server.Name)) }
    [System.IO.File]::WriteAllBytes($path, $certificate.Export([System.Security.Cryptography.X509Certificates.X509ContentType]::Cert))
    return [ordered]@{ CerPath = $path; Thumbprint = [string]$certificate.Thumbprint }
}

function Invoke-WsusGroupsOperation {
    param([Parameter(Mandatory)]$Request)
    $server = Get-WsusServerConnection -Settings (Get-InputValue $Request 'Settings')
    return [ordered]@{ Names = @(Get-WsusComputerGroupObjects -Server $server | ForEach-Object { [string]$_.Name } | Sort-Object -Unique) }
}

function Invoke-WsusListOperation {
    param([Parameter(Mandatory)]$Request)
    $server = Get-WsusServerConnection -Settings (Get-InputValue $Request 'Settings')
    $groupNames = Get-WsusGroupNameMap -Server $server
    return [ordered]@{ Rows = @(Get-WsusLocallyPublishedUpdateObjects -Server $server | ForEach-Object { Get-WsusUpdateRow -Update $_ -GroupNames $groupNames }) }
}

function Invoke-WsusPublishPrepare {
    # Facts the publish decision needs, read before anything is written:
    # the account role, the signing certificate, the cab limit, and the
    # locally published updates whose description names this identity.
    param([Parameter(Mandatory)]$Request)
    $identity = [string](Get-InputValue $Request 'IdentityTag' '')
    $server = Get-WsusServerConnection -Settings (Get-InputValue $Request 'Settings')
    Assert-WsusAdministrator -Server $server
    $data = [ordered]@{ ServerName = [string]$server.Name; CertificateReadable = $true; CertificateError = ''; SigningCertificate = $null; CabLimitMegabytes = 0; Candidates = @() }
    try { $data.SigningCertificate = ConvertTo-WsusCertificateInfo -Certificate (Get-WsusSigningCertificateObject -Server $server) }
    catch { $data.CertificateReadable = $false; $data.CertificateError = Get-WsusErrorMessage -ErrorRecord $_ }
    try { $data.CabLimitMegabytes = [int]$server.GetConfiguration().LocalPublishingMaxCabSize } catch { $data.CabLimitMegabytes = 0 }
    $tags = @(@($identity) + @(Get-InputValue $Request 'FormerIdentityTags' @()) | ForEach-Object { [string]$_ } | Where-Object { $_ })
    $data.Candidates = @(Get-WsusLocallyPublishedUpdateObjects -Server $server |
        Where-Object { $description = [string]$_.Description; $identity -and @($tags | Where-Object { $description.Contains($_) }).Count -gt 0 } |
        ForEach-Object { Get-WsusUpdateRow -Update $_ })
    return $data
}

function Invoke-WsusPublishCommit {
    # Publishes the planned package unless the request names an existing
    # update, then applies the approval and the declines. A failed approval
    # or decline is reported per item; only the publish itself throws.
    param([Parameter(Mandatory)]$Request)
    $plan = Get-InputValue $Request 'Plan'
    $existingId = [string](Get-InputValue $Request 'ExistingPackageId' '')
    $server = Get-WsusServerConnection -Settings (Get-InputValue $Request 'Settings')
    Assert-WsusAdministrator -Server $server
    $packageId = if ($existingId) { [guid]$existingId } else { [guid][string]$plan.PackageId }
    $revise = [bool](Get-InputValue $Request 'Revise' $false)
    if ($revise -and -not $existingId) { throw [WsusAdapterError]::new('Input', 'A revision needs the id of the update to revise.') }
    $data = [ordered]@{ ServerName = [string]$server.Name; PackageId = $packageId.ToString(); Published = $false; Revised = $false; ReviseError = ''; UpdateVisible = $false; UpdateVisibilityError = ''; Approval = $null; Declines = @() }

    if (-not $existingId) {
        $contentFolder = [string](Get-InputValue $Request 'ContentFolder' '')
        $work = [System.IO.Path]::Combine([System.IO.Path]::GetTempPath(), ('apwsus-' + [guid]::NewGuid().ToString('N')))
        $source = [System.IO.Path]::Combine($work, 'content')
        [void](New-Item -ItemType Directory -Path $source -Force)
        try {
            # The stage files can change between the client's integrity check and
            # this copy, so the private copy is what is checked against the hashes.
            $files = @(Get-InputValue $Request 'PayloadFiles' @())
            $hashes = @(Get-InputValue $Request 'PayloadSha256' @())
            for ($index = 0; $index -lt $files.Count; $index++) {
                $file = [string]$files[$index]
                $target = Resolve-WsusPayloadPath -ContentFolder $source -RelativePath $file
                [void](New-Item -ItemType Directory -Path ([System.IO.Path]::GetDirectoryName($target)) -Force)
                Copy-Item -LiteralPath (Resolve-WsusPayloadPath -ContentFolder $contentFolder -RelativePath $file) -Destination $target -Force -ErrorAction Stop
                $expected = $(if ($index -lt $hashes.Count) { [string]$hashes[$index] } else { '' })
                if ([string]::IsNullOrWhiteSpace($expected)) {
                    throw [WsusAdapterError]::new('Input', ("The request carries no SHA-256 for '{0}'." -f $file))
                }
                if ((Get-WsusFileSha256 -Path $target) -ne $expected.ToUpperInvariant()) {
                    throw [WsusAdapterError]::new('Input', ("'{0}' changed after it was staged (SHA-256 mismatch); re-run the Stage phase." -f $file))
                }
            }
            $sdpPath = [System.IO.Path]::Combine($work, 'package.xml')
            New-WsusSoftwareDistributionPackageFile -Plan $plan -SourceFolder $source -Path $sdpPath
            try { Invoke-WsusPublisher -Server $server -SdpPath $sdpPath -SourceFolder $source -PackageId $packageId }
            catch { throw [WsusAdapterError]::new('PublishRejected', (Get-WsusErrorMessage -ErrorRecord $_)) }
            $data.Published = $true
        }
        finally { Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue }
    }

    if ($revise) {
        # The update is published and current; a failed revision is reported, and the approval and the declines still run.
        $revision = Invoke-WsusRevision -Server $server -PackageId $packageId -Title ([string](Get-InputValue $Request 'ReviseTitle' '')) -Description ([string](Get-InputValue $Request 'ReviseDescription' ''))
        $data.Revised = [bool]$revision.Ok
        if (-not $revision.Ok) { $data.ReviseError = if ($revision.Found) { [string]$revision.Message } else { ('WSUS has no update with id {0}.' -f $packageId) } }
    }
    if ([bool](Get-InputValue $Request 'SkipFollowUp' $false)) { return $data }
    $update = $null
    try { $update = Get-WsusUpdateObject -Server $server -PackageId $packageId }
    catch { $data.UpdateVisibilityError = Get-WsusErrorMessage -ErrorRecord $_ }
    $data.UpdateVisible = [bool]$update
    $group = [string](Get-InputValue $Request 'ApprovalGroup' '')
    if ($group) {
        $approval = [ordered]@{ Group = $group; Ok = $false; Message = '' }
        try {
            if ($data.UpdateVisibilityError) { throw $data.UpdateVisibilityError }
            if (-not $update) { throw ('the update is not visible on {0} after publishing' -f [string]$server.Name) }
            Invoke-WsusUpdateApproval -Server $server -Update $update -GroupName $group
            $approval.Ok = $true
        }
        catch { $approval.Message = Get-WsusErrorMessage -ErrorRecord $_ }
        $data.Approval = $approval
    }
    $declines = New-Object System.Collections.Generic.List[object]
    # Earlier versions stay offered until the replacement is approved: a failed
    # approval followed by a decline leaves computers with nothing.
    $approvalFailed = [bool]$group -and -not [bool]$data.Approval.Ok
    $data.DeclinesSkipped = $false
    if ($approvalFailed -and @(Get-InputValue $Request 'DeclinePackageIds' @()).Count -gt 0) { $data.DeclinesSkipped = $true }
    foreach ($id in @(Get-InputValue $Request 'DeclinePackageIds' @())) {
        if ($approvalFailed) { break }
        $entry = [ordered]@{ PackageId = [string]$id; Ok = $false; Message = '' }
        try {
            $old = Get-WsusUpdateObject -Server $server -PackageId ([guid][string]$id)
            if (-not $old) { throw ('WSUS has no update with id {0}.' -f $id) }
            Invoke-WsusUpdateDecline -Update $old
            $entry.Ok = $true
        }
        catch { $entry.Message = Get-WsusErrorMessage -ErrorRecord $_ }
        $declines.Add($entry)
    }
    $data.Declines = @($declines.ToArray())
    return $data
}

function Invoke-WsusSetStateOperation {
    # One connection serves every id. Each id succeeds or fails on its own;
    # only a connection or permission failure throws. Remove declines the
    # update, deletes it from the server database, and then deletes its
    # package folder on the server.
    param([Parameter(Mandatory)]$Request)
    $action = [string](Get-InputValue $Request 'Action' '')
    if ($action -notin @('Approve', 'ApproveRemoval', 'Decline', 'Expire', 'Remove')) { throw [WsusAdapterError]::new('Input', ("Action '{0}' is not Approve, ApproveRemoval, Decline, Expire or Remove." -f $action)) }
    $group = [string](Get-InputValue $Request 'GroupName' '')
    if ($action -in @('Approve', 'ApproveRemoval') -and [string]::IsNullOrWhiteSpace($group)) { throw [WsusAdapterError]::new('Input', 'Approve needs a computer group.') }
    $deadline = ConvertTo-WsusDeadline -Text (Get-InputValue $Request 'DeadlineUtc' '')
    $server = Get-WsusServerConnection -Settings (Get-InputValue $Request 'Settings')
    Assert-WsusAdministrator -Server $server

    $results = New-Object System.Collections.Generic.List[object]
    foreach ($id in @(@(Get-InputValue $Request 'PackageIds' @()) | ForEach-Object { [string]$_ } | Select-Object -Unique)) {
        $entry = [ordered]@{ PackageId = $id; Title = ''; Found = $true; Ok = $false; Message = ''; DeclinedNow = $false; FolderError = '' }
        try {
            $update = Get-WsusUpdateObject -Server $server -PackageId ([guid]$id)
            if (-not $update) { $entry.Found = $false; $results.Add($entry); continue }
            $entry.Title = [string]$update.Title
            switch ($action) {
                'Approve' {
                    if ([string](Get-InputValue $update 'PublicationState' '') -eq 'Expired') {
                        throw 'The update is expired. An expired update cannot be approved for install; publish the new version instead.'
                    }
                    Invoke-WsusUpdateApproval -Server $server -Update $update -GroupName $group -Action 'Install' -DeadlineUtc $deadline
                }
                'ApproveRemoval' {
                    if (-not (Get-WsusUninstallSupported -Update $update)) {
                        throw 'The update does not support removal, so WSUS refuses to approve it for removal. A locally published update that runs an EXE installer carries no uninstall command; remove that software with ConfigMgr, Intune or a script.'
                    }
                    Invoke-WsusUpdateApproval -Server $server -Update $update -GroupName $group -Action 'Uninstall' -DeadlineUtc $deadline
                }
                'Decline' { Invoke-WsusUpdateDecline -Update $update }
                'Expire' { Invoke-WsusUpdateExpiry -Update $update }
                'Remove' {
                    if (-not [bool]$update.IsDeclined) {
                        Invoke-WsusUpdateDecline -Update $update
                        $entry.DeclinedNow = $true
                    }
                    Invoke-WsusUpdateDeletion -Server $server -UpdateId ([guid]$id)
                    try { [void](Remove-WsusPackageFolder -Server $server -PackageId ([guid]$id)) }
                    catch { $entry.FolderError = Get-WsusErrorMessage -ErrorRecord $_ }
                }
            }
            $entry.Ok = $true
        }
        catch { $entry.Message = Get-WsusErrorMessage -ErrorRecord $_ }
        $results.Add($entry)
    }
    return [ordered]@{ Results = @($results.ToArray()) }
}

function Invoke-WsusReviseOperation {
    # Revises the title and the description of one update. The caller sends the
    # complete description, with the identity line and the plan digest line.
    param([Parameter(Mandatory)]$Request)
    $title = ([string](Get-InputValue $Request 'Title' '')).Trim()
    if ([string]::IsNullOrWhiteSpace($title)) { throw [WsusAdapterError]::new('Input', 'The title cannot be empty.') }
    $packageId = [string](Get-InputValue $Request 'PackageId' '')
    $parsed = [guid]::Empty
    if (-not [guid]::TryParse($packageId, [ref]$parsed)) { throw [WsusAdapterError]::new('Input', ("'{0}' is not an update id." -f $packageId)) }
    $server = Get-WsusServerConnection -Settings (Get-InputValue $Request 'Settings')
    Assert-WsusAdministrator -Server $server
    return (Invoke-WsusRevision -Server $server -PackageId $parsed -Title $title -Description ([string](Get-InputValue $Request 'Description' '')))
}

function Invoke-WsusCleanupOperation {
    # Two steps, each reported on its own. The WSUS cleanup deletes unneeded
    # local published files and declines expired updates. Then every package
    # folder whose update is gone from the server is deleted: folders that a
    # failed delete left behind, and folders of older builds (Title_PackageId).
    # Nothing is deleted when the update list cannot be read.
    param([Parameter(Mandatory)]$Request)
    $server = Get-WsusServerConnection -Settings (Get-InputValue $Request 'Settings')
    Assert-WsusAdministrator -Server $server
    $minimumAge = [int](Get-InputValue $Request 'MinimumAgeMinutes' 10)
    $data = [ordered]@{
        ServerName = [string]$server.Name
        Cleanup = [ordered]@{ Ok = $false; Message = ''; DiskSpaceFreed = 0; ExpiredUpdatesDeclined = 0 }
        FoldersRead = $false; FoldersError = ''; Folders = @()
    }
    try {
        $freed = Invoke-WsusServerCleanup -Server $server
        $data.Cleanup.DiskSpaceFreed = [long]$freed.DiskSpaceFreed
        $data.Cleanup.ExpiredUpdatesDeclined = [int]$freed.ExpiredUpdatesDeclined
        $data.Cleanup.Ok = $true
    }
    catch { $data.Cleanup.Message = Get-WsusErrorMessage -ErrorRecord $_ }

    $folders = @()
    $ids = @()
    try {
        $ids = @(Get-WsusLocallyPublishedUpdateObjects -Server $server | ForEach-Object { [string]$_.Id.UpdateId })
        $folders = @(Get-WsusPackageFolderObjects -Server $server)
        $data.FoldersRead = $true
    }
    catch { $data.FoldersError = Get-WsusErrorMessage -ErrorRecord $_ }
    if ($data.FoldersRead) {
        $entries = New-Object System.Collections.Generic.List[object]
        foreach ($orphan in @(Select-WsusOrphanFolders -Folders $folders -UpdateIds $ids -MinimumAgeMinutes $minimumAge)) {
            $entry = [ordered]@{ Name = $orphan.Name; Deleted = $false; Skipped = [bool]$orphan.Young; Message = '' }
            if (-not $orphan.Young) {
                try { Remove-WsusPackageFolderByName -Server $server -FolderName $orphan.Name; $entry.Deleted = $true }
                catch { $entry.Message = Get-WsusErrorMessage -ErrorRecord $_ }
            }
            $entries.Add($entry)
        }
        $data.Folders = @($entries.ToArray())
    }
    return $data
}

function Invoke-WsusCatalogImportOperation {
    # The server downloads the update metadata from the catalog itself; the
    # update files follow the server's Update files setting.
    param([Parameter(Mandatory)]$Request)
    $ids = @(@(Get-InputValue $Request 'UpdateIds' @()) | ForEach-Object { [string]$_ })
    $server = Get-WsusServerConnection -Settings (Get-InputValue $Request 'Settings')
    Assert-WsusAdministrator -Server $server
    $results = New-Object System.Collections.Generic.List[object]
    foreach ($id in $ids) {
        $entry = [ordered]@{ UpdateId = $id; Ok = $false; Message = '' }
        try { Invoke-WsusCatalogImport -Server $server -UpdateId ([guid]$id); $entry.Ok = $true }
        catch { $entry.Message = Get-WsusErrorMessage -ErrorRecord $_ }
        $results.Add($entry)
    }
    return [ordered]@{ Results = @($results.ToArray()) }
}

function Write-WsusAdapterResult {
    param([Parameter(Mandatory)][string]$Path, [Parameter(Mandatory)]$Result)
    $json = ConvertTo-Json -InputObject $Result -Depth 10 -Compress
    [System.IO.File]::WriteAllText($Path, $json, (New-Object System.Text.UTF8Encoding($false)))
}

function Invoke-WsusAdapter {
    param([Parameter(Mandatory)][string]$InputPath)
    $request = [System.IO.File]::ReadAllText($InputPath, [System.Text.Encoding]::UTF8) | ConvertFrom-Json
    $operation = [string](Get-InputValue $request 'Operation' '')
    $resultPath = [string](Get-InputValue $request 'ResultPath' '')
    if ([string]::IsNullOrWhiteSpace($resultPath)) { throw 'The request names no ResultPath.' }
    $result = [ordered]@{ Ok = $true; Operation = $operation; ErrorKind = ''; Error = ''; Data = $null }
    try {
        $result.Data = switch ($operation) {
            'Status' { Invoke-WsusStatusOperation -Request $request }
            'CreateSelfSigned' { Invoke-WsusCreateSelfSignedOperation -Request $request }
            'ImportPfx' { Invoke-WsusImportPfxOperation -Request $request }
            'ExportCer' { Invoke-WsusExportCerOperation -Request $request }
            'Groups' { Invoke-WsusGroupsOperation -Request $request }
            'PublishPrepare' { Invoke-WsusPublishPrepare -Request $request }
            'Publish' { Invoke-WsusPublishCommit -Request $request }
            'List' { Invoke-WsusListOperation -Request $request }
            'SetState' { Invoke-WsusSetStateOperation -Request $request }
            'Cleanup' { Invoke-WsusCleanupOperation -Request $request }
            'Revise' { Invoke-WsusReviseOperation -Request $request }
            'CatalogImport' { Invoke-WsusCatalogImportOperation -Request $request }
            default { throw [WsusAdapterError]::new('Input', ("Operation '{0}' is not known." -f $operation)) }
        }
    }
    catch {
        $result.Ok = $false
        $result.ErrorKind = Get-WsusErrorKind -ErrorRecord $_
        $result.Error = Get-WsusErrorMessage -ErrorRecord $_
    }
    Write-WsusAdapterResult -Path $resultPath -Result $result
}

if ($MyInvocation.InvocationName -ne '.') {
    $ErrorActionPreference = 'Stop'
    Invoke-WsusAdapter -InputPath $InputPath
}
