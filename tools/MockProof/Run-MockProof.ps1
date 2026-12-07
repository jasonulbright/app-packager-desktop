<#
.SYNOPSIS
    Builds the image proof tool, runs it in the signed-in session of the lab user on a lab client and copies the images back.
.DESCRIPTION
    Run it on the development computer. The tool takes the pixels that the desktop compositor holds for each window, so the images carry the
    text smoothing that the screen of that session shows. For this it runs in the active session of the lab user, through
    tools\lab-tests\Run-InSession.ps1: that script takes the lock file C:\guide\capture.lock, runs the tool in a job and removes the run folder.
    Without -SessionId the script takes the one session of the user that quser shows as Active.
.EXAMPLE
    & .\tools\MockProof\Run-MockProof.ps1 -OutDir C:\temp\proof -Screens refine
#>
param(
    [Parameter(Mandatory)][string]$OutDir,
    [string[]]$Screens = @('refine'),
    [string[]]$Themes = @('light', 'dark'),
    [string]$Target = 'CLIENT01',
    [string]$CredentialScript = 'C:\projects\app-packager\docs\lab-credentials.local.ps1',
    [string]$LogonUser = 'contoso\labadmin',
    [int]$SessionId,
    [string]$Owner = 'mockproof',
    [int]$LockWaitMinutes = 90,
    [switch]$NoBuild,
    # A test of one cause of difference, no proof of the app: 'off', or a shift in pixels of each line start (0, 0.25, -0.25, 0.5). With a shift the
    # text is drawn with each glyph on a quarter of a pixel (QuarterGlyphs.cs).
    [string]$QuarterGlyphs = 'off',
    # A test of one cause of difference, no proof of the app: a TextHintingMode for every text of each window.
    [string]$TextHinting = ''
)
$ErrorActionPreference = 'Stop'
$root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
if (-not $NoBuild) {
    $log = dotnet build (Join-Path $PSScriptRoot 'MockProof.csproj') -c Release 2>&1
    if ($LASTEXITCODE -ne 0) { $log | Select-String -Pattern ' error ' | Select-Object -Unique -First 20; throw 'build failed' }
}
if (-not $SessionId) {
    . (Join-Path $root 'tools\lab-tests\LabGuard.ps1')
    Assert-LabTarget $Target
    $LabCredential = Get-LabCredential $CredentialScript
    $name = $LogonUser.Split('\')[-1]
    $active = @(Invoke-Command -ComputerName $Target -Credential $LabCredential { quser } |
        ForEach-Object { if ($_ -match "^[ >]$([regex]::Escape($name))\s.*?\s(\d+)\s+Active\s") { [int]$Matches[1] } })
    if ($active.Count -ne 1) { throw "Expected one active session of $name on $Target, found $($active.Count)." }
    $SessionId = $active[0]
}
$command = @"
`$env:DOTNET_ROOT = 'C:\tools\dotnet'
`$env:MOCKPROOF_QUARTER = '$QuarterGlyphs'
`$env:MOCKPROOF_HINTING = '$TextHinting'
# The data folder and the sample report of the tool go into the temporary folder, so they stand in the run folder, which is removed.
`$env:TEMP = `$env:TMP = "`$PWD\temp"
`$null = New-Item -ItemType Directory -Force `$env:TEMP
`$failed = 0
foreach (`$theme in '$($Themes -join "','")') {
    & C:\tools\dotnet\dotnet.exe .\MockProof.dll `$RunOutput `$theme '$($Screens -join ',')'
    if (`$LASTEXITCODE) { `$failed = `$LASTEXITCODE }
}
`$global:LASTEXITCODE = `$failed
"@
New-Item -ItemType Directory -Force $OutDir | Out-Null
& (Join-Path $root 'tools\lab-tests\Run-InSession.ps1') -Folder (Join-Path $PSScriptRoot 'bin\Release\net10.0-windows') -Command $command -SessionId $SessionId `
    -OutFile (Join-Path $OutDir 'run.log') -ResultFolder $OutDir -Minutes 40 -QuietMinutes 10 -LockWaitMinutes $LockWaitMinutes -Owner $Owner -Target $Target `
    -LogonUser $LogonUser -CredentialScript $CredentialScript
Get-Content (Join-Path $OutDir 'run.log') | Select-String -Pattern '^(saved|window|FAILED|FAIL)'
