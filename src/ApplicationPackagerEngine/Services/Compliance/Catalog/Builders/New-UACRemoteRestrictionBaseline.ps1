<#
.SYNOPSIS
    Creates a Configuration Manager CI + Baseline that blocks the remote local-admin token
    (LocalAccountTokenFilterPolicy).

.DESCRIPTION
    Single native registry-value compliance setting:

        HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System
            LocalAccountTokenFilterPolicy = 0 (DWORD)

    No embedded scripts. Configuration Manager handles discovery, comparison, and remediation natively.

    When LocalAccountTokenFilterPolicy = 1, local administrator accounts receive a full
    (non-filtered) elevated token over the network -- enabling Pass-the-Hash and lateral
    movement using local admin credentials against remote management interfaces. Pinning
    it to 0 keeps UAC remote token filtering on. This is a classic lateral-movement
    hardening item that gets silently flipped to 1 by old "make remote admin work" guides
    and then never audited.

    No reboot required.

.PARAMETER SiteCode
    Configuration Manager site code.

.PARAMETER SiteServer
    FQDN of the Configuration Manager SMS Provider computer.

.PARAMETER CollectionName
    If specified, deploys the baseline to this collection daily with remediation enabled.

.PARAMETER DetectOnly
    Create / deploy without remediation (audit mode).

.EXAMPLE
    .\New-UACRemoteRestrictionBaseline.ps1 -SiteCode MCM -SiteServer CM01.contoso.local -CollectionName "All Windows Devices"
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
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
$drive = Get-PSDrive -Name $SiteCode -PSProvider CMSite -ErrorAction SilentlyContinue
if ($drive -and $drive.Root -and $SiteServer) {
    $have = ([string]$drive.Root).Trim().TrimEnd('\')
    $want = $SiteServer.Trim().TrimEnd('\')
    # The short and the fully qualified name of one host are the same provider.
    $same = $have -eq $want -or ($have.Contains('.') -ne $want.Contains('.') -and ($have -split '\.')[0] -eq ($want -split '\.')[0])
    if (-not $same) {
        Remove-PSDrive -Name $SiteCode -Force
        $drive = $null
    }
}
if (-not $drive) {
    New-PSDrive -Name $SiteCode -PSProvider CMSite -Root $SiteServer | Out-Null
}
Set-Location "${SiteCode}:"

try {
    $CIName   = "Compliance: UAC Remote Restriction (LocalAccountTokenFilterPolicy)"
    $CBName   = "Compliance UAC Remote Restriction"
    $Severity = 'Critical'

    $settings = @(
        @{ Name = 'LocalAccountTokenFilterPolicy'
           KeyName = 'SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System'
           ValueName = 'LocalAccountTokenFilterPolicy'
           Expected = '0'
           Description = 'Remote UAC token filtering. 0 = local admins get a filtered token over the network.' }
    )

    Write-Host "Creating Configuration Item: $CIName"
    $ci = New-CMConfigurationItem `
        -Name $CIName `
        -Description "Keeps UAC remote token filtering enabled (LocalAccountTokenFilterPolicy = 0). Blocks Pass-the-Hash and lateral movement that use local administrator accounts over the network." `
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
    New-CMBaseline -Name $CBName -Description "Enforces UAC remote token filtering (LocalAccountTokenFilterPolicy = 0) on targeted Windows hosts."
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
    Set-Location $OriginalLocation
}
