<#
.SYNOPSIS
    Creates Configuration Manager CIs + Baselines that enforce the Delivery Optimization download
    mode, with a different expected value for workstations and for servers.

.DESCRIPTION
    Single native registry-value compliance setting per OS class:

        HKLM\SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization
            DODownloadMode = 0   (DWORD)  -- Windows 10 / 11 clients
            DODownloadMode = 99  (DWORD)  -- Windows Server

    No embedded scripts. Configuration Manager handles discovery, comparison, and remediation natively.

    Why two artifacts:
        A single registry value rule can only assert one expected value. Clients and
        servers need different values, so this builds two CIs (one per value) wrapped
        in two baselines, each deployed to its own collection. Deploying a single
        combined baseline would mark every server non-compliant against the client
        rule (and vice versa). This mirrors the Intel SpecExec control, which also
        splits by OS class across separate collections.

    Download mode meanings (per the DeliveryOptimization Policy CSP):
        0  = HTTP only, no peering. Uses DO cloud metadata for a peerless but
             reliable/efficient download. Standard "no P2P" posture for clients.
        99 = HTTP only, no peering, AND no use of the DO cloud service. Plain HTTP
             from the original source / Microsoft. Appropriate for servers, which
             have no business peering and often sit where DO cloud reachability is
             undesirable.
        (Do NOT use 100 / Bypass -- deprecated in Windows 11 and causes some content
         to fail with 0x80d03002.)

    GP-backed value, so it survives gpupdate cycles. No reboot required; takes effect
    on the next DO download.

.PARAMETER SiteCode
    Configuration Manager site code.

.PARAMETER SiteServer
    FQDN of the Configuration Manager SMS Provider computer.

.PARAMETER ClientCollectionName
    If specified, deploys the client baseline (DODownloadMode = ClientDownloadMode)
    to this collection daily with remediation enabled. Target a client-only
    collection (for example "All Workstations").

.PARAMETER ServerCollectionName
    If specified, deploys the server baseline (DODownloadMode = ServerDownloadMode)
    to this collection daily with remediation enabled. Target a server-only
    collection (for example "All Windows Servers").

.PARAMETER ClientDownloadMode
    Expected DODownloadMode value for clients. Default: 0.

.PARAMETER ServerDownloadMode
    Expected DODownloadMode value for servers. Default: 99.

.PARAMETER DetectOnly
    Create the CIs / deploy without remediation (audit mode).

.EXAMPLE
    .\New-DODownloadModeBaseline.ps1 -SiteCode MCM -SiteServer CM01.contoso.local `
        -ClientCollectionName "All Workstations" -ServerCollectionName "All Windows Servers"

.EXAMPLE
    # Audit only, no deployment yet:
    .\New-DODownloadModeBaseline.ps1 -SiteCode MCM -SiteServer CM01.contoso.local -DetectOnly
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidatePattern('^[A-Za-z0-9]{3}$')]
    [string]$SiteCode,

    [Parameter(Mandatory)]
    [string]$SiteServer,

    [string]$ClientCollectionName,

    [string]$ServerCollectionName,

    [ValidateSet('0', '1', '2', '3', '99')]
    [string]$ClientDownloadMode = '0',

    [ValidateSet('0', '1', '2', '3', '99')]
    [string]$ServerDownloadMode = '99',

    [switch]$DetectOnly
)

$ErrorActionPreference = 'Stop'

# ============================================================================
# Connect to Configuration Manager
# ============================================================================

$modulePath = Join-Path (Split-Path $ENV:SMS_ADMIN_UI_PATH -Parent) "ConfigurationManager.psd1"
if (-not (Get-Module ConfigurationManager -ErrorAction SilentlyContinue)) {
    if (Test-Path $modulePath) {
        Import-Module $modulePath -ErrorAction SilentlyContinue
    }
    else {
        throw "ConfigurationManager module not found. Run this from a computer with the Configuration Manager console installed."
    }
}

$OriginalLocation = Get-Location

if (-not (Get-Command -Name Get-CMApplication -ErrorAction SilentlyContinue)) {
    throw 'The ConfigurationManager PowerShell module did not load.'
}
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

function Enter-BuilderSiteDrive {
    # A drive that names another server is replaced; Exit-BuilderSiteDrive puts it back, so that an open console
    # session stays on its own server.
    param([ValidatePattern('^[A-Za-z0-9]{3}$')][string]$Code, [string]$Server)
    $drive = Get-PSDrive -Name $Code -PSProvider CMSite -ErrorAction SilentlyContinue
    if ($drive -and $drive.Root -and -not (Test-SameProviderHost -Left ([string]$drive.Root) -Right $Server)) {
        if ((Get-Location).Drive.Name -eq $Code) { Set-Location -LiteralPath $env:SystemRoot }
        Remove-PSDrive -Name $Code -PSProvider CMSite -Force -ErrorAction Stop
        $script:ReplacedSiteDrive = $drive
        $drive = $null
    }
    # A drive without -Scope Script ends with this function, and the ConfigMgr cmdlets then fail on the location.
    if (-not $drive) {
        # A new CMSite drive fails with "The drive root is not valid" while the location is on a CMSite drive.
        Set-Location -LiteralPath $env:SystemRoot
        New-PSDrive -Name $Code -PSProvider CMSite -Root $Server -Scope Script -ErrorAction Stop | Out-Null
    }
    Set-Location "${Code}:" -ErrorAction Stop
}

function Exit-BuilderSiteDrive {
    param([ValidatePattern('^[A-Za-z0-9]{3}$')][string]$Code, $Location)
    $replaced = $script:ReplacedSiteDrive
    if ($replaced) {
        $script:ReplacedSiteDrive = $null
        try {
            Set-Location -LiteralPath $env:SystemRoot
            if (Get-PSDrive -Name $Code -PSProvider CMSite -ErrorAction SilentlyContinue) { Remove-PSDrive -Name $Code -PSProvider CMSite -Force -ErrorAction Stop }
            $parameters = @{ Name = $Code; PSProvider = 'CMSite'; Root = [string]$replaced.Root; Description = [string]$replaced.Description; Scope = 'Global' }
            if ($replaced.Credential -and $replaced.Credential.UserName) { $parameters.Credential = $replaced.Credential }
            New-PSDrive @parameters -ErrorAction Stop | Out-Null
        }
        catch {
            Write-Warning "The drive ${Code}: named $($replaced.Root) before this script. It was not restored. $($_.Exception.Message)"
            if ($Location.Drive.Name -eq $Code) { return }
        }
    }
    Set-Location -LiteralPath $Location.Path -ErrorAction SilentlyContinue
}

function Assert-BuilderSiteCode {
    # A drive of any name opens on any provider, so its name does not prove which site the script writes.
    param([ValidatePattern('^[A-Za-z0-9]{3}$')][string]$Code)
    $served = ''
    try { $served = [string](Get-PSDrive -Name $Code -PSProvider CMSite -ErrorAction Stop).Connection.NamedValueDictionary['ConnectedSiteCode'] } catch { }
    if ($served -and $served -ne $Code) { throw "The SMS Provider of the drive ${Code}: serves site $served, not site $Code. Nothing was changed." }
}

$script:ReplacedSiteDrive = $null
try { Enter-BuilderSiteDrive -Code $SiteCode -Server $SiteServer }
catch { Exit-BuilderSiteDrive -Code $SiteCode -Location $OriginalLocation; throw }

# ============================================================================
# Helper: build one CI + one Baseline for a given OS class / expected value,
#         and optionally deploy it to a collection.
# ============================================================================

function New-DODownloadModeControl {
    param(
        [string]$OsClass,          # 'Client' or 'Server' -- naming + description only
        [string]$ExpectedValue,    # DODownloadMode value to enforce
        [string]$CollectionName,   # deploy target, or empty to skip deployment
        [bool]  $Detect            # detect-only?
    )

    $KeyPath = 'SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization'
    $CIName  = "Delivery Optimization: DODownloadMode ($OsClass)"
    $CBName  = "Delivery Optimization DODownloadMode ($OsClass)"

    Write-Host "Creating Configuration Item: $CIName"

    $ci = New-CMConfigurationItem `
        -Name $CIName `
        -Description "Enforces HKLM\$KeyPath\DODownloadMode = $ExpectedValue on $OsClass hosts. Controls Delivery Optimization peering / source behavior." `
        -CreationType WindowsOS

    Write-Host "  Adding setting: DODownloadMode = $ExpectedValue"

    $settingParams = @{
        InputObject           = $ci
        Name                  = 'DODownloadMode'
        Description           = "Delivery Optimization download mode. $ExpectedValue enforced for $OsClass."
        Hive                  = 'LocalMachine'
        KeyName               = $KeyPath
        ValueName             = 'DODownloadMode'
        DataType              = 'Integer'
        Is64Bit               = $true
        ValueRule             = $true
        RuleName              = "DODownloadMode equals $ExpectedValue"
        ExpressionOperator    = 'IsEquals'
        ExpectedValue         = $ExpectedValue
        NoncomplianceSeverity = 'Warning'
        ReportNoncompliance   = $true
        RemediateDword        = $true
    }
    if (-not $Detect) { $settingParams.Remediate = $true }

    Add-CMComplianceSettingRegistryKeyValue @settingParams

    Write-Host "  CI created." -ForegroundColor Green

    $ci = Get-CMConfigurationItem -Name $CIName -Fast

    Write-Host "Creating Configuration Baseline: $CBName"

    New-CMBaseline `
        -Name $CBName `
        -Description "Enforces Delivery Optimization DODownloadMode = $ExpectedValue on targeted $OsClass hosts."

    Set-CMBaseline -Name $CBName -AddOSConfigurationItem $ci.CI_ID

    Write-Host "  Baseline created." -ForegroundColor Green

    if ($CollectionName) {
        Write-Host "Deploying baseline to: $CollectionName"

        $schedule = New-CMSchedule -RecurInterval Days -RecurCount 1

        New-CMBaselineDeployment `
            -Name $CBName `
            -CollectionName $CollectionName `
            -EnableEnforcement (-not $Detect) `
            -OverrideServiceWindow $false `
            -GenerateAlert $false `
            -MonitoredByScom $false `
            -Schedule $schedule

        $mode = if ($Detect) { "DETECT ONLY" } else { "DETECT + REMEDIATE" }
        Write-Host "  Deployed daily to '$CollectionName', mode: $mode" -ForegroundColor Green
    }
    else {
        Write-Host "  Baseline created but NOT deployed (no collection supplied for $OsClass)." -ForegroundColor Yellow
    }

    [pscustomobject]@{
        OsClass    = $OsClass
        CI         = $CIName
        Baseline   = $CBName
        Value      = $ExpectedValue
        Collection = if ($CollectionName) { $CollectionName } else { '(not deployed)' }
    }
}

try {
    Assert-BuilderSiteCode -Code $SiteCode
    $results = @(
        New-DODownloadModeControl -OsClass 'Client' -ExpectedValue $ClientDownloadMode `
            -CollectionName $ClientCollectionName -Detect $DetectOnly.IsPresent

        New-DODownloadModeControl -OsClass 'Server' -ExpectedValue $ServerDownloadMode `
            -CollectionName $ServerCollectionName -Detect $DetectOnly.IsPresent
    )

    Write-Host ""
    Write-Host "=== Summary ===" -ForegroundColor Cyan
    Write-Host "Control:  Delivery Optimization Download Mode"
    Write-Host "Reg path: HKLM\SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization\DODownloadMode"
    Write-Host "Mode:     $(if ($DetectOnly) { 'Detect only' } else { 'Detect + remediate' })"
    Write-Host ""
    $results | Format-Table OsClass, Value, CI, Baseline, Collection -AutoSize
}
finally {
    Exit-BuilderSiteDrive -Code $SiteCode -Location $OriginalLocation
}
