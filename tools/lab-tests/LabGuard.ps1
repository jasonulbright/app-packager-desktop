<#
.SYNOPSIS
    The host guard of every lab script. Dot-source it. It keeps a test, an app start and a remote session on the lab machines.

.DESCRIPTION
    Three rules:
    1. A remote target is CLIENT01 or CM01 (also with the suffix .contoso.com). A target that is this computer (its name, localhost, '.', 127.0.0.1, ::1) is refused,
       and so is any other name.
    2. A script that runs a test or starts the app on the computer where it runs (Run-LabSuite.ps1, the UI driver) runs only on CLIENT01 or CM01. On the development
       computer it stops before it does anything.
    3. The credential comes only from the lab file C:\projects\app-packager\docs\lab-credentials.local.ps1. The script never asks for a credential, and it throws when the file
       or the credential is missing, before any remote session opens.
    The functions only decide and throw. They print no credential.
#>

$script:LabMachineNames = @('CLIENT01', 'CM01')
$script:LabCredentialFile = 'C:\projects\app-packager\docs\lab-credentials.local.ps1'

# The short name of a computer: no domain suffix, upper case.
function Get-LabShortName([string]$Name) {
    $n = "$Name".Trim().Trim('[', ']')
    if ($n -match '^(?<h>[^.]+)\.contoso\.com$') { $n = $Matches.h }
    $n.ToUpperInvariant()
}

# True when the computer name is a lab machine (the machine where the script runs, for a script that runs a test or the app).
function Test-LabMachine([string]$ComputerName = $env:COMPUTERNAME) {
    $script:LabMachineNames -contains (Get-LabShortName $ComputerName)
}

# True when the target is this computer under any of its names.
function Test-LocalTarget([string]$Target, [string]$LocalName = $env:COMPUTERNAME) {
    $t = "$Target".Trim().Trim('[', ']')
    if ([string]::IsNullOrWhiteSpace($t)) { return $true }
    if ($t -in @('.', 'localhost', '127.0.0.1', '::1', '0:0:0:0:0:0:0:1')) { return $true }
    if ($t -match '^127\.') { return $true }
    $short = ($LocalName -split '\.')[0].ToUpperInvariant()
    if ((($t -split '\.')[0]).ToUpperInvariant() -eq $short) { return $true }
    $false
}

# Stops unless the target is a lab machine other than this computer.
function Assert-LabTarget([string]$Target, [string]$LocalName = $env:COMPUTERNAME) {
    if (Test-LocalTarget $Target $LocalName) { throw "The target '$Target' is this computer. A lab script works on CLIENT01 or CM01 only." }
    if (-not (Test-LabMachine $Target)) { throw "The target '$Target' is not a lab machine. Allowed targets: $($script:LabMachineNames -join ', ')." }
}

# Stops unless this computer is a lab machine. For a script that runs a test or starts the app on the computer where it runs.
function Assert-LabMachine([string]$ComputerName = $env:COMPUTERNAME) {
    if (-not (Test-LabMachine $ComputerName)) { throw "This script runs tests or starts the app on the computer where it runs. This computer is not a lab machine ($($script:LabMachineNames -join ' or ')). Run it on the lab." }
}

# The lab credential, from the lab file only. Never asks. Throws before any remote session when the file or the credential is missing.
function Get-LabCredential([string]$Path = $script:LabCredentialFile) {
    $full = [IO.Path]::GetFullPath($Path)
    if ($full -ne [IO.Path]::GetFullPath($script:LabCredentialFile)) { throw "The credential comes only from $script:LabCredentialFile." }
    if (-not (Test-Path -LiteralPath $full)) { throw "The lab credential file is missing: $full" }
    $LabCredential = $null
    . $full
    if ($LabCredential -isnot [pscredential]) { throw "The lab credential file does not define a credential: $full" }
    $LabCredential
}
