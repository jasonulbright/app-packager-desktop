<#
.SYNOPSIS
    Creates a Configuration Manager CI + Baseline that requires RDP Network Level Authentication
    and TLS security.

.DESCRIPTION
    Two native registry-value compliance settings (no embedded scripts), both under:

        HKLM\SYSTEM\CurrentControlSet\Control\Terminal Server\WinStations\RDP-Tcp
            UserAuthentication = 1 (DWORD)   -- require NLA (CredSSP before session)
            SecurityLayer      = 2 (DWORD)   -- require TLS for the RDP transport

    Configuration Manager handles discovery, comparison, and remediation natively.

    NLA forces authentication before a session (and its logon screen) is created,
    blocking pre-auth RDP attack surface and a class of DoS / exploit vectors. SecurityLayer
    = 2 forces TLS rather than the legacy RDP Security Layer. Both are standard hardening
    items that are easy to miss because RDP "works" without them.

    The RDP-Tcp WinStation key exists on all Windows hosts even when RDP is disabled, so
    enforcing these values is harmless on non-RDP devices and pre-hardens them if RDP is
    ever enabled -- which is why this targets all Windows devices rather than a scoped
    RDP-enabled collection.

    No reboot required (Terminal Services picks up the change on next connection / service
    refresh).

.PARAMETER SiteCode
    Configuration Manager site code.

.PARAMETER SiteServer
    FQDN of the Configuration Manager SMS Provider computer.

.PARAMETER CollectionName
    If specified, deploys the baseline to this collection daily with remediation enabled.

.PARAMETER DetectOnly
    Create / deploy without remediation (audit mode).

.EXAMPLE
    .\New-RDPHardeningBaseline.ps1 -SiteCode MCM -SiteServer CM01.contoso.local -CollectionName "All Windows Devices"
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidatePattern('^[A-Za-z0-9]{3}$')]
    [string]$SiteCode,

    [Parameter(Mandatory)]
    [string]$SiteServer,

    [string]$CollectionName,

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

try {
    Assert-BuilderSiteCode -Code $SiteCode
    $CIName   = "Compliance: RDP NLA + TLS Required"
    $CBName   = "Compliance RDP NLA TLS Required"
    $Severity = 'Critical'
    $KeyPath  = 'SYSTEM\CurrentControlSet\Control\Terminal Server\WinStations\RDP-Tcp'

    $settings = @(
        @{ Name = 'UserAuthentication'
           KeyName = $KeyPath
           ValueName = 'UserAuthentication'
           Expected = '1'
           Description = 'Require Network Level Authentication (CredSSP) before an RDP session. 1 = required.' }

        @{ Name = 'SecurityLayer'
           KeyName = $KeyPath
           ValueName = 'SecurityLayer'
           Expected = '2'
           Description = 'RDP transport security. 2 = require TLS (SSL).' }
    )

    Write-Host "Creating Configuration Item: $CIName"
    $ci = New-CMConfigurationItem `
        -Name $CIName `
        -Description "Requires RDP Network Level Authentication (UserAuthentication = 1) and TLS (SecurityLayer = 2). Removes pre-auth RDP attack surface and legacy RDP Security Layer." `
        -CreationType WindowsOS

    foreach ($s in $settings) {
        Write-Host "  Adding setting: $($s.ValueName) = $($s.Expected)"
        $p = @{
            InputObject = $ci; Name = $s.Name; Description = $s.Description; Hive = 'LocalMachine'
            KeyName = $s.KeyName; ValueName = $s.ValueName; DataType = 'Integer'; Is64Bit = $true
            ValueRule = $true; RuleName = "$($s.ValueName) equals $($s.Expected)"
            ExpressionOperator = 'IsEquals'; ExpectedValue = $s.Expected
            NoncomplianceSeverity = $Severity; ReportNoncompliance = $true; RemediateDword = $true
        }
        if (-not $DetectOnly) { $p.Remediate = $true }
        Add-CMComplianceSettingRegistryKeyValue @p
    }
    Write-Host "  CI created." -ForegroundColor Green

    $ci = Get-CMConfigurationItem -Name $CIName -Fast

    Write-Host "Creating Configuration Baseline: $CBName"
    New-CMBaseline -Name $CBName -Description "Enforces RDP NLA + TLS on targeted Windows hosts."
    Set-CMBaseline -Name $CBName -AddOSConfigurationItem $ci.CI_ID
    Write-Host "  Baseline created." -ForegroundColor Green

    if ($CollectionName) {
        Write-Host "Deploying baseline to: $CollectionName"
        $schedule = New-CMSchedule -RecurInterval Days -RecurCount 1
        New-CMBaselineDeployment `
            -Name $CBName -CollectionName $CollectionName `
            -EnableEnforcement (-not $DetectOnly) -OverrideServiceWindow $false `
            -GenerateAlert $false -MonitoredByScom $false -Schedule $schedule
        $mode = if ($DetectOnly) { "DETECT ONLY" } else { "DETECT + REMEDIATE" }
        Write-Host "  Deployed daily, mode: $mode" -ForegroundColor Green
    }
    else {
        Write-Host "  Baseline created but NOT deployed. Re-run with -CollectionName." -ForegroundColor Yellow
    }

    Write-Host ""
    Write-Host "=== Summary ===" -ForegroundColor Cyan
    Write-Host "CI:       $CIName"
    Write-Host "Baseline: $CBName"
    Write-Host "Severity: $Severity"
    Write-Host "Mode:     $(if ($DetectOnly) { 'Detect only' } else { 'Detect + remediate' })"
    $settings | ForEach-Object { Write-Host ("Setting:  HKLM\{0}\{1} = {2}" -f $_.KeyName, $_.ValueName, $_.Expected) }
}
finally {
    Exit-BuilderSiteDrive -Code $SiteCode -Location $OriginalLocation
}
