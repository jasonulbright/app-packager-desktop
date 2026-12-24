<#
.SYNOPSIS
    Runs named test classes of the engine tests on a lab client, in the signed-in session of the lab user, and builds the test command itself.

.DESCRIPTION
    Run it on the development computer after Build-ForLab.ps1. It is the run for a change (the classes that cover the change); Run-LabSuite.ps1 is the run of all tests.
    It builds the vstest command, waits until the lock file C:\guide\capture.lock of the target is absent for -LockFreeMinutes without a break (10 minutes by default, also
    when the lab is idle: another run can stand between two of its steps), finds the active session of the lab user, and gives the command to Run-InSession.ps1.
    Run-InSession.ps1 takes the lock, copies the folder, runs the command in a job object, copies the result files back and removes the run folder and its lock. This script
    removes no lock and stops no process.

    After the run it reads the result file classes.trx. The run fails when the file is missing, holds no test, or holds no test of one of the named classes: a name with a
    typing error matches no test, and vstest ends such a run with exit code 0.

    The script builds the command so that nobody writes it by hand. Each argument of vstest that holds a semicolon stands in quotes. Without the quotes PowerShell ends the
    command at the semicolon: for --logger:console;verbosity=normal it starts the tests with the logger name only and then runs verbosity=normal as a command of its own, which
    fails, and the run ends with exit code 1 after tests that passed.

.PARAMETER Class
    The names of the test classes. A short name (StageLockTests) or a full name (ApplicationPackagerEngine.Tests.StageLockTests). Several names: an array, or one text with commas.
.PARAMETER Folder
    The repository folder with the build and its manifest. Default: the repository of this script.
.PARAMETER OutFile
    The file for the output of the run.
.PARAMETER ResultFolder
    The folder for the result files (classes.trx). Default: a folder beside -OutFile with the name of that file and the ending -results.
.PARAMETER ShowCommand
    Writes the command text and ends. It contacts no computer.
.PARAMETER CheckResult
    Reads this TRX file, checks that it holds a test of each named class, writes the counts and ends. It contacts no computer.
#>
param(
    [Parameter(Mandatory)][string[]]$Class,
    [string]$Folder,
    [string]$OutFile,
    [string]$ResultFolder,
    [string]$Owner = 'apd-classes',
    [int]$Minutes = 40,
    [int]$QuietMinutes = 15,
    [int]$LockFreeMinutes = 10,
    [int]$LockWaitMinutes = 60,
    [string]$Target = 'CLIENT01',
    [string]$LogonUser = 'contoso\labadmin',
    [string]$DotNetRoot = 'C:\tools\dotnet',
    [string]$CredentialScript = 'C:\projects\app-packager\docs\lab-credentials.local.ps1',
    [switch]$ShowCommand,
    [string]$CheckResult
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'LabGuard.ps1')
# Not a default value of the parameter: Windows PowerShell 5.1 leaves $PSScriptRoot empty there when the script starts with -File.
if (-not $Folder) { $Folder = Split-Path $PSScriptRoot -Parent | Split-Path -Parent }

$names = @($Class | ForEach-Object { "$_" -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ })
if ($names.Count -eq 0) { throw 'No test class is named.' }
foreach ($name in $names) {
    # A name goes into a quoted argument of the command. Only the characters of a class name are allowed, so a name can never end the quotes or the filter.
    if ($name -notmatch '^[A-Za-z_][A-Za-z0-9_]*(\.[A-Za-z_][A-Za-z0-9_]*)*$') { throw "Not the name of a test class: '$name'" }
}
if ($DotNetRoot -notmatch '^[A-Za-z]:\\[A-Za-z0-9_ .\\-]*$') { throw "Not a folder path for dotnet: '$DotNetRoot'" }
# A short name is one part of the full name of a test (namespace.class.method): the points on its two sides keep a class out whose name only starts or ends with the text.
$filter = ($names | ForEach-Object { if ($_.Contains('.')) { "FullyQualifiedName~$_." } else { "FullyQualifiedName~.$_." } }) -join '|'
$assembly = '.\tests\ApplicationPackagerEngine.Tests\bin\Release\net10.0-windows\ApplicationPackagerEngine.Tests.dll'
# $RunOutput is a variable of the run (Run-InSession.ps1 sets it on the lab), so it stays a variable in the text: the logger argument stands in double quotes.
$command = @(
    "`$env:DOTNET_ROOT = '$DotNetRoot'"
    "& '$DotNetRoot\dotnet.exe' vstest '$assembly' '--TestCaseFilter:$filter' `"--logger:trx;LogFileName=`$RunOutput\classes.trx`" '--logger:console;verbosity=normal'"
) -join "`r`n"
if ($ShowCommand) { $command; return }

# The counts of a TRX file as one line. Throws when the file is missing, holds no test, or holds no test of one of the classes.
function Get-ClassRunSummary([string]$Trx, [string[]]$Names) {
    if (-not (Test-Path -LiteralPath $Trx)) { throw "The run wrote no result file: $Trx" }
    $run = ([xml](Get-Content -LiteralPath $Trx -Raw)).TestRun
    $counters = $run.ResultSummary.Counters
    if (-not $counters -or [int]$counters.total -eq 0) { throw "The result file holds no test: $Trx" }
    $classes = @($run.TestDefinitions.UnitTest | ForEach-Object { $_.TestMethod.className } | Sort-Object -Unique)
    $absent = @($Names | Where-Object { $name = $_; -not ($classes | Where-Object { $_ -eq $name -or $_.EndsWith(".$name") }) })
    if ($absent.Count -gt 0) { throw "No test ran for: $($absent -join ', '). Check the names of the classes." }
    "total $($counters.total), passed $($counters.passed), failed $($counters.failed), not executed $([int]$counters.total - [int]$counters.executed)"
}
if ($CheckResult) { Get-ClassRunSummary $CheckResult $names; return }

Assert-LabTarget $Target
if (-not $OutFile) { throw 'Give -OutFile: the file for the output of the run.' }
$OutFile = [IO.Path]::GetFullPath($OutFile)
if (-not $ResultFolder) { $ResultFolder = Join-Path (Split-Path $OutFile -Parent) ([IO.Path]::GetFileNameWithoutExtension($OutFile) + '-results') }
# A result file of an earlier run must never count for this one.
$trx = Join-Path $ResultFolder 'classes.trx'
if (Test-Path -LiteralPath $trx) { throw "The result folder holds the file of an earlier run: $trx" }
$LabCredential = Get-LabCredential $CredentialScript

# The lock of another run is only read here. The run starts when the lock was absent at each look for the whole time; Run-InSession.ps1 then takes the lock itself.
$deadline = (Get-Date).AddMinutes($LockWaitMinutes)
$freeSince = $null
while ($true) {
    # The file counts, not its text: a lock file with no text is a lock too.
    $lock = Invoke-Command -ComputerName $Target -Credential $LabCredential { if (Test-Path -LiteralPath C:\guide\capture.lock) { "[$(Get-Content C:\guide\capture.lock -ErrorAction SilentlyContinue)]" } }
    if ($lock) { $freeSince = $null; "$(Get-Date -Format s) the lock is held: $lock" }
    else {
        if (-not $freeSince) { $freeSince = Get-Date }
        if (((Get-Date) - $freeSince).TotalMinutes -ge $LockFreeMinutes) { break }
    }
    if ((Get-Date) -ge $deadline) { throw "The capture lock was not absent for $LockFreeMinutes minute(s) within $LockWaitMinutes minute(s). Nothing was run." }
    Start-Sleep -Seconds 30
}

$user = ($LogonUser -split '\\')[-1]
$sessions = @(Invoke-Command -ComputerName $Target -Credential $LabCredential { quser 2>&1 | ForEach-Object { "$_" } })
$line = $sessions | Where-Object { $_ -match "^[\s>]*$([regex]::Escape($user))\s" -and $_ -match '\s(\d+)\s+Active' } | Select-Object -First 1
if (-not $line) { throw "No active session of $user on ${Target}: $($sessions -join ' | ')" }
$sessionId = [int]([regex]::Match($line, '\s(\d+)\s+Active').Groups[1].Value)

$run = @{
    Folder = $Folder; Command = $command; SessionId = $sessionId; OutFile = $OutFile; Minutes = $Minutes; QuietMinutes = $QuietMinutes
    LockWaitMinutes = $LockWaitMinutes; Owner = $Owner; Target = $Target; LogonUser = $LogonUser; CredentialScript = $CredentialScript; ResultFolder = $ResultFolder
}
# Run-InSession.ps1 ends with exit code 1 when the run failed and sets no exit code when it passed, so a value of an earlier command must not stay.
$global:LASTEXITCODE = 0
& (Join-Path $PSScriptRoot 'Run-InSession.ps1') @run
$code = $LASTEXITCODE
# The counts are read after a failed run too: they say which kind of failure it is.
try { Get-ClassRunSummary $trx $names }
catch { Write-Warning $_.Exception.Message; if ($code -eq 0) { $code = 1 } }
exit $code
