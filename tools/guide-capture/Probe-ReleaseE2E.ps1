<#
.SYNOPSIS
    The release end-to-end check of the installed app in its real window: first start, the first discovery scan, the unsaved question of Setup, a wrong
    site code, saved settings, the Settings search, saved columns, the detail pane, the Logs window during a Stage, a publish from the grid to ConfigMgr and WSUS, a publish from the Workbench, a One Click run, a
    publish to WSUS only, a retry of a failed WSUS publish, and the deploy plan of the Deployment Helper. Every step says PASS or FAIL with what it read. The
    last line is "E2E-FAILS=<n>" and the exit code is 0.

.DESCRIPTION
    Run it in the interactive session of the lab user under the capture lock, with ApdUiDriver.ps1 and GuideLib.ps1 beside it:
        .\Probe-ReleaseE2E.ps1 -Run <new folder> -AppFolder "$env:LOCALAPPDATA\Programs\App Packager Desktop"

    What must be true before the run (the script cannot prove all of it):
      - the site MCM on cm01.contoso.com holds no application of -GridApp, -UnstagedApp, -WorkbenchApp or -OneClickApp (each ConfigMgr publish step also runs
        Check ConfigMgr first and does not publish unless the log says "Absent from ConfigMgr");
      - the WSUS server holds no unexpired update of any version of -GridApp, -WsusApp or -RetryApp (a new publish supersedes the older updates);
      - the port -WsusBadPort of the WSUS server is closed (the step retry checks it);
      - the collection -Collection exists and has no member;
      - no release newer than the installed build is on GitHub (an update window would open by itself);
      - the lab client reaches the vendor download sites;
      - the site serves no site code -WrongSiteCode (the step wrong-site publishes nothing).
    A site that holds objects that no image may show: set GUIDE_DENY_NAMES to a pattern of their names; a screenshot with a match is not saved.

    Step names for -Only: first-start, first-scan, setup, wrong-site, settings, settings-search, columns, detail-pane, logs, grid-publish, winmerge,
    workbench-publish, one-click, wsus-only, retry, deployment-helper. Each step has a data folder of its own under -Run. deployment-helper needs the application of -GridApp on the site, so it follows
    grid-publish (also in an earlier run). first-scan, setup, wrong-site, settings-search, columns, detail-pane and logs write nothing to the site or to WSUS.

    What the run writes: grid-publish creates one application on the site, its content on the file share and one WSUS update; winmerge (a publish with no
    stage before it), workbench-publish and one-click each create one application and its content; wsus-only and retry each publish one WSUS update. The run removes none of them. For each publish it prints
    lines that start with RECORD: the title, the version, the content path, the CI_ID and ModelName and the WSUS update id, as the log of the run gives them.
    It deletes no file and no folder. It sends keys and mouse input only to windows of the app that it started. Before every confirm of a publish review it
    checks that the review lists exactly the one application and exactly the expected systems, each with its create action; else it selects Back.
    It never clicks Overwrite: an Application Already Exists dialog gets Skip and the step fails.

    retry: the first publish runs with the WSUS port -WsusBadPort in the settings, so it fails before anything reaches the server. The results window is
    modal, so Settings cannot be opened while it shows, and the window is the only place of the Retry button. The step therefore writes the right port into
    the settings files of its own data folder while the results window is open; the app reads the settings file again when the retry starts. A save of the
    port through the Settings page would need the results window closed, and then no Retry is left.
    The images are <Run>\images\<step>-<name>.png.
#>
param(
    [Parameter(Mandatory)][string]$Run,
    [string]$AppFolder = (Join-Path $env:LOCALAPPDATA 'Programs\App Packager Desktop'),
    [string]$GridApp = 'WizTree',
    [string]$WorkbenchApp = 'Everything',
    [string]$OneClickApp = 'WinSCP',
    # The application of the step winmerge, which is published without a stage before it.
    [string]$UnstagedApp = 'WinMerge',
    [string]$WrongSiteCode = 'XYZ',
    # Applications with WSUS support, for the steps wsus-only and retry; the step logs stages -LogsApp and publishes nothing.
    [string]$WsusApp = 'KeePass',
    [string]$RetryApp = 'CMake',
    [string]$LogsApp = 'WizTree',
    # A port of the WSUS server on which nothing listens.
    [int]$WsusBadPort = 8599,
    [string]$Collection = 'Zone 13',
    [string[]]$Only = @(),
    # For a client without the WSUS administration console: the grid step publishes to ConfigMgr only.
    [switch]$GridWithoutWsus,
    [ValidateSet('Light', 'Dark')][string]$Theme = 'Light',
    [string]$FileShareRoot = '\\cm01.contoso.com\ContentShare$',
    [string]$WsusServer = 'cm01.contoso.com',
    [int]$WsusPort = 8530
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'ApdUiDriver.ps1')
# This script starts the app or its command line: it runs on a lab machine only.
Assert-LabMachine
. (Join-Path $PSScriptRoot 'GuideLib.ps1')

$stepNames = 'first-start', 'first-scan', 'setup', 'wrong-site', 'settings', 'settings-search', 'columns', 'detail-pane', 'logs', 'grid-publish', 'winmerge', 'workbench-publish', 'one-click', 'wsus-only', 'retry', 'deployment-helper'
$script:Fails = 0
$script:Records = New-Object System.Collections.Generic.List[string]
$script:StepName = ''
$exe = Join-Path $AppFolder 'ApplicationPackagerUI.exe'
$Run = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Run)

# ---------------- output and evidence
# Write-Host, so that a function that returns a value can also say what it read.
function Say([string]$Text) { Write-Host $Text }
function Check([string]$Name, [bool]$Ok, [string]$Evidence = '') {
    if ($Ok) { Say "PASS $($script:StepName) $Name | $Evidence" } else { $script:Fails++; Say "FAIL $($script:StepName) $Name | $Evidence" }
}
# A check that the rest of the step depends on: when it fails, the step ends.
function Require([string]$Name, [bool]$Ok, [string]$Evidence = '') {
    Check $Name $Ok $Evidence
    if (-not $Ok) { throw "the step cannot go on after: $Name" }
}
function Snap([string]$Name) {
    # An error of the name check also saves no image, and does not stop the run.
    try {
        if (Test-DeniedNameShows) { Say "INFO screenshot $($script:StepName)-$Name not saved: a name that GUIDE_DENY_NAMES holds is on screen"; return } Move-MouseAway; Save-Shot (Join-Path $Run (Join-Path 'images' "$($script:StepName)-$Name.png")) } catch { Say "INFO screenshot $Name failed: $($_.Exception.Message)" }
}
function Get-Text([string]$Id, [double]$Timeout = 5) { $e = Find-El $null $Id -Timeout $Timeout; if ($e) { [string]$e.Current.Name } else { '' } }
function Real-Click($El) { if (-not $El) { throw 'the element to click was not found' }; Click-El $El; Start-Sleep -Milliseconds 800 }
function Click-Id([string]$Id, [double]$Timeout = 15) {
    $e = Find-El $null $Id -Timeout $Timeout
    if (-not $e) { throw "no element with the id $Id" }
    Real-Click $e
}
function Open-Page([string]$Name) { if (-not (Click-Nav $Name 20)) { throw "the sidebar has no entry $Name" }; Start-Sleep -Seconds 3 }
function Get-ToggleState($El) { "$($El.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState)" }

# The session log of a data folder (the file that every start of the app on that folder appends to).
function Get-SessionLog([string]$Data) {
    @(Get-ChildItem -LiteralPath $Data -Recurse -File -Filter 'packr.log' -ErrorAction SilentlyContinue | ForEach-Object { Get-Content -LiteralPath $_.FullName -Raw }) -join "`n"
}
function Get-LogSince([string]$Data, [int]$Mark) { $log = [string](Get-SessionLog $Data); if ($log.Length -gt $Mark) { $log.Substring($Mark) } else { '' } }
function Get-LogMark([string]$Data) { ([string](Get-SessionLog $Data)).Length }
function Show-Log([string]$Segment, [string]$Pattern, [int]$Max = 25) {
    $lines = @($Segment -split "`r?`n" | Where-Object { $_ -match $Pattern } | Select-Object -Last $Max)
    foreach ($l in $lines) { Say ('  log: ' + $(if ($l.Length -gt 260) { $l.Substring(0, 260) } else { $l })) }
}

# The settings files of a data folder, as objects with their paths.
function Get-SettingsFiles([string]$Data) {
    foreach ($f in @(Get-ChildItem -LiteralPath $Data -Recurse -File -Filter 'settings.json' -ErrorAction SilentlyContinue)) {
        [pscustomobject]@{ Path = $f.FullName; Json = (Get-Content -LiteralPath $f.FullName -Raw | ConvertFrom-Json) }
    }
}
function Get-UserSettings([string]$Data) {
    $sid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    $file = Join-Path $Data (Join-Path 'Users' (Join-Path $sid 'settings.json'))
    if (Test-Path -LiteralPath $file) { Get-Content -LiteralPath $file -Raw | ConvertFrom-Json } else { $null }
}

# ---------------- the app
# Starts the app on a data folder and writes no settings file, for a first start and for a restart (Start-Apd of the driver writes the settings file anew).
function Open-App([string]$Data) {
    Assert-LabMachine
    if (-not (Test-Path -LiteralPath $exe)) { throw "no app at $exe" }
    $env:APP_PACKAGER_DATA_ROOT = $Data
    if (Test-Path -LiteralPath 'C:\tools\dotnet') { $env:DOTNET_ROOT = 'C:\tools\dotnet' }
    $p = Start-Process -FilePath $exe -PassThru
    Add-ApdOwnedProcess $p
    $script:App = $p
    $deadline = (Get-Date).AddSeconds(60)
    while ((Get-Date) -lt $deadline -and $p.MainWindowHandle -eq 0) { Start-Sleep -Milliseconds 500; $p.Refresh() }
    if ($p.MainWindowHandle -eq 0) { Stop-ApdProcess $p; throw 'no main window' }
    [void][ApdW]::ShowWindow($p.MainWindowHandle, 3)
    [void][ApdW]::SetForegroundWindow($p.MainWindowHandle)
    Start-Sleep -Seconds 6
}

# Closes the app as a user does (the window saves its state while it closes); ends the process through its handle when it does not close.
function Close-AppNormally {
    $process = $script:App
    $closed = Close-ApdWindow 'App Packager Desktop'
    if ($closed) { $closed = $process.WaitForExit(30000) }
    Check 'the app closes through its window' $closed "closed: $closed"
    Stop-Apd
}

# A data folder of one step, with the settings that Probe-OverhaulV1 uses, and a staging folder under it.
function New-StepData([string]$Name) {
    $data = Join-Path $Run "data-$Name"
    $null = New-Item -ItemType Directory -Path $data
    $data
}
function New-Settings([string]$Data, [bool]$Wsus) {
    @{
        FileShareRoot = $FileShareRoot; DownloadRoot = (New-RunStaging $Data); SiteCodeSaved = $true
        Systems = @{ ConfigMgr = $true; Intune = $false; Wsus = $Wsus }
        Wsus = @{ ServerName = $WsusServer; PortNumber = $WsusPort; UseSsl = $false }
    }
}
function Start-StepApp([string]$Data, [hashtable]$Settings) {
    $null = Start-Apd $exe $Data $Theme $Settings
    if (-not (Wait-El 'btnMore' 90 -Enabled)) { throw 'the App Packager page did not load' }
    Start-Sleep -Seconds 5
}

# Every window that the app shows: its top-level windows and the windows below them.
function Get-WindowNames {
    $isWindow = New-Object System.Windows.Automation.PropertyCondition ($script:AE::ControlTypeProperty), ([System.Windows.Automation.ControlType]::Window)
    foreach ($top in @(Get-ApdWindows)) {
        [string]$top.Current.Name
        foreach ($n in $top.FindAll($script:TS::Descendants, $isWindow)) { [string]$n.Current.Name }
    }
}

# ---------------- dialogs and waits
# True when the Application Already Exists dialog shows. Its primary button is Overwrite: only Skip is ever clicked.
function Skip-Conflict {
    if (-not (Find-El $null -Name 'Application Already Exists' -Timeout 0.3)) { return $false }
    $skip = Find-El $null -Name 'Skip' -ControlType 'Button' -Timeout 5
    if (-not $skip) { throw 'The Application Already Exists dialog shows no Skip button. Nothing was clicked.' }
    Real-Click $skip
    $true
}
function Assert-NoDialog {
    if (Find-El $null 'PrimaryButton' -Timeout 0.1) {
        $texts = @(foreach ($w in @(Get-ApdWindows)) { Get-ElList $w 250 | Where-Object { $_ -match '^Text' } }) | Select-Object -Last 8
        throw "A dialog that this step does not expect is open. Nothing was clicked. Last texts: $($texts -join ' // ')"
    }
}

# Waits until the condition holds. Says that it waits, so that a runner with a quiet limit sees output. Stops on an unexpected dialog.
function Wait-Until([scriptblock]$Condition, [int]$Seconds, [string]$What) {
    $deadline = (Get-Date).AddSeconds($Seconds)
    $beat = Get-Date
    while ((Get-Date) -lt $deadline) {
        if (& $Condition) { return $true }
        if (((Get-Date) - $beat).TotalSeconds -ge 30) { Say "  waiting: $What"; $beat = Get-Date }
        Start-Sleep -Seconds 2
    }
    $false
}
# Waits until no run of the App Packager page is active, seen three times in a row.
function Wait-RunEnd($Window, [int]$Seconds, [string]$What) {
    Start-Sleep -Seconds 4
    $script:Idle = 0
    $ended = Wait-Until { Assert-NoDialog; if (Test-ApdBusy $Window) { $script:Idle = 0 } else { $script:Idle++ }; $script:Idle -ge 3 } $Seconds $What
    if (-not $ended) { throw "$What did not end in $Seconds seconds" }
}

# ---------------- grids
function Get-Items($Scope, [System.Windows.Automation.ControlType]$Type) {
    @($Scope.FindAll($script:TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition ($script:AE::ControlTypeProperty), $Type)))
}
function Get-RowNames($Row) {
    @(@($Row.Current.Name) + @($Row.FindAll($script:TS::Descendants, [System.Windows.Automation.Condition]::TrueCondition) | ForEach-Object { $_.Current.Name }) | Where-Object { $_ })
}
# The texts of the cells of one row, in the order of the columns.
function Get-RowCells($Row) { , @(Get-ApdRowCellElements $Row | ForEach-Object { Get-ApdCellText $_ }) }
function Get-GridRows([string]$GridId, [double]$Timeout = 10) {
    $grid = Find-El $null $GridId -Timeout $Timeout
    if (-not $grid) { return }
    Get-Items $grid ([System.Windows.Automation.ControlType]::DataItem) | Where-Object { -not $_.Current.IsOffscreen -and -not $_.Current.BoundingRectangle.IsEmpty }
}
function Get-Headers([string]$GridId) {
    $grid = Find-El $null $GridId -Timeout 10
    Get-Items $grid ([System.Windows.Automation.ControlType]::HeaderItem) | Where-Object { $_.Current.Name -and $_.Current.Name -notlike 'System.*' -and $_.Current.BoundingRectangle.Width -gt 0 }
}
function Get-NamePattern([string]$Application) { '^' + [regex]::Escape($Application) + '( \((x64|x86)\))?$' }

# Searches the grid for one application and returns its row and its full name; throws unless exactly one row has that name.
function Find-PackagerRow([string]$Application) {
    $w = Main-Window
    Set-ElText (Find-El $w 'txtAppPackagerSearch') $Application
    Start-Sleep -Seconds 3
    $pattern = Get-NamePattern $Application
    $found = @(foreach ($row in @(Get-GridRows 'PackagerGrid')) {
        $name = @(Get-RowNames $row | Where-Object { $_ -match $pattern } | Select-Object -First 1)
        if ($name) { [pscustomobject]@{ Row = $row; Name = [string]$name[0] } }
    })
    if ($found.Count -ne 1) { throw "the grid shows $($found.Count) rows named like $Application, not 1" }
    $found[0]
}
# Checks the row of one application and no other row. Returns the full name.
function Select-OnlyApplication([string]$Application) {
    $w = Main-Window
    Clear-ApdSelection $w
    $found = Find-PackagerRow $Application
    $box = Get-ApdRowBoxes $found.Row | Select-Object -First 1
    if (-not $box) { throw "the row of $($found.Name) has no check box" }
    if ((Get-ToggleState $box) -ne 'On') { Real-Click $box }
    Set-ElText (Find-El $w 'txtAppPackagerSearch') ''
    Start-Sleep -Seconds 2
    $count = Get-Text 'txtSelectionCount'
    Require 'exactly one application is checked' ($count -ceq '1 selected') "txtSelectionCount='$count', row '$($found.Name)'"
    $found.Name
}

function Invoke-CheckLatest([string]$Data, [string]$FullName) {
    $mark = Get-LogMark $Data
    Invoke-ApdButton (Main-Window) 'btnCheckLatest'
    Wait-RunEnd (Main-Window) 600 'Check Latest'
    $seg = Get-LogSince $Data $mark
    Show-Log $seg 'Latest|ERROR'
    Require 'Check Latest reads a version' ($seg -match 'Latest version: \S+' -and $seg -match [regex]::Escape("Latest: $FullName")) "log lines above"
}
function Test-NotFoundLine([string]$Segment, [string]$FullName) {
    $Segment -match ('ConfigMgr: ' + [regex]::Escape($FullName) + '\s*\r?\n\S+ \S+\s+Absent from ConfigMgr')
}
function Assert-NotOnSite([string]$Data, [string]$FullName) {
    $mark = Get-LogMark $Data
    Invoke-ApdButton (Main-Window) 'btnCheckConfigMgr'
    Wait-RunEnd (Main-Window) 600 'Check ConfigMgr'
    $seg = Get-LogSince $Data $mark
    Show-Log $seg 'ConfigMgr|Absent|match|ERROR'
    Require 'the site does not hold the application before the publish' (Test-NotFoundLine $seg $FullName) "the log must say 'Absent from ConfigMgr' after 'ConfigMgr: $FullName'"
}

# ---------------- the publish review, the results and the removal record
# The matrix of the review or of the results: one object for each row with its cells.
function Read-Matrix([string]$GridId) {
    foreach ($row in @(Get-GridRows $GridId)) { [pscustomobject]@{ Cells = (Get-RowCells $row) } }
}
# True when the open review lists exactly the one application, for exactly these systems, and each system creates its object: no Skip, no blocked system,
# no application on the site and no failed read. -Retry is the review of a retry, which names its one destination.
function Test-Review([string]$FullName, [string[]]$Systems, [switch]$Retry) {
    Start-Sleep -Seconds 2
    $gridId = if ($Systems.Count -eq 1) { 'gridReviewLines' } else { 'gridReviewMatrix' }
    Say "  review: heading='$(Get-Text 'txtReviewHeading')' banner='$(Get-Text 'txtReviewCounts')' scope='$(Get-Text 'txtReviewScope')' changed='$(Get-Text 'txtReviewChanged' 1)' blocked='$(Get-Text 'txtReviewBlocked' 1)' risk='$(Get-Text 'txtReviewRisk' 1)'"
    Say "  review columns: $(@(Get-Headers $gridId | ForEach-Object { $_.Current.Name }) -join ' | ')"
    foreach ($r in @(Read-Matrix $gridId)) { Say "  review row: $($r.Cells -join ' | ')" }
    $script:ApdReviewVersion = ''
    $problems = @(Get-ApdReviewProblems @($FullName) $Systems @{} -Retry:$Retry)
    if ($problems) { Say "  the review does not pass: $($problems -join '; ')" }
    else { $script:ReviewVersion = [string]$script:ApdReviewVersion }
    $confirm = Find-El $null 'btnReviewConfirm' -Timeout 3
    [bool](-not $problems -and $confirm -and $confirm.Current.IsEnabled)
}

# Starts a publish with -Start and follows it: each review passes the guard before it is confirmed, else Back. -Comment is typed in the detail pane
# before the start, and the review must hold it. Reads the results window and returns $true when the one application has -Cell in every system. With -KeepResults the results window stays open.
# Complete-ApdPublish of the driver is not used here: this check also reads the results cells and records each review.
function Invoke-GuardedPublish([scriptblock]$Start, [string]$FullName, [string[]]$Systems, [string]$Comment = '', [string]$Cell = '^Published$', [switch]$Retry, [switch]$KeepResults) {
    $script:ReviewVersion = ''
    if ($Comment) { Set-ApdRunComment (Main-Window) $Comment }
    & $Start
    Start-Sleep -Seconds 4
    $reviews = 0; $idle = 0; $conflict = $false
    $deadline = (Get-Date).AddSeconds(1500); $beat = Get-Date; $started = Get-Date
    while ((Get-Date) -lt $deadline) {
        if (Skip-Conflict) { $conflict = $true; Check 'no application of this title is on the site' $false 'Application Already Exists showed; Skip was clicked, nothing was overwritten'; $idle = 0; continue }
        $confirm = Find-El $null 'btnReviewConfirm' -Timeout 1
        if ($confirm -and -not $confirm.Current.IsOffscreen) {
            $reviews++
            $good = Test-Review $FullName $Systems -Retry:$Retry
            if ($good -and $Comment) {
                $box = Find-El $null 'txtReviewComment' -Timeout 5
                if ($box) { Set-ElText $box $Comment; Start-Sleep -Milliseconds 500 }
                $typed = if ($box) { [string]$box.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value } else { '(no box)' }
                if ($typed -cne $Comment) { $good = $false }
                Check 'the review holds the comment of the run' ($typed -ceq $Comment) "txtReviewComment='$typed'"
            }
            Snap "review-$reviews"
            if (-not $good -or $reviews -gt 2) {
                Click-Id 'btnReviewBack' 5
                Check 'the review lists exactly the one application and may be confirmed' $false "review number $reviews was closed with Back; nothing was published"
                return $false
            }
            Check "review $reviews lists exactly '$FullName' for $($Systems -join ' and ')" $true "version '$($script:ReviewVersion)'"
            Click-Id 'btnReviewConfirm' 5
            Start-Sleep -Seconds 4
            $idle = 0
            continue
        }
        if (Find-El $null 'btnResultsDone' -Timeout 1) {
            Start-Sleep -Seconds 2
            $headline = Get-Text 'txtResultsHeadline'
            $site = Get-Text 'txtResultsSite' 1
            $headers = @(Get-Headers 'gridResultsMatrix' | ForEach-Object { $_.Current.Name })
            $rows = @(Read-Matrix 'gridResultsMatrix')
            foreach ($r in $rows) { Say "  results row: $($r.Cells -join ' | ')" }
            $note = Get-Text 'txtResultsRetryNote' 1
            if ($note) { Say "  results retry note: $note" }
            $details = Find-El $null 'lstResultsFailures' -Timeout 1
            if ($details) { foreach ($t in (Get-Items $details ([System.Windows.Automation.ControlType]::Text))) { Say "  results detail: $($t.Current.Name)" } }
            Snap 'results'
            $published = $Cell -ceq '^Published$'
            $want = if ($published) { '1 application published' } else { 'Publish completed with issues' }
            $cells = if ($rows.Count -eq 1) { @($rows[0].Cells) } else { @() }
            # A header of a system column starts with the name of the system: "ConfigMgr <dot> Site MCM", "WSUS <dot> enabled".
            $columns = @($Systems | ForEach-Object { $system = $_; 0..($headers.Count - 1) | Where-Object { ($headers[$_] -split ' ')[0] -ceq $system } | Select-Object -First 1 })
            $allMatch = $cells.Count -eq $headers.Count -and $cells[0] -ceq $FullName -and $columns.Count -eq $Systems.Count -and @($columns | Where-Object { $cells[$_] -cmatch $Cell }).Count -eq $Systems.Count
            $ok = $reviews -ge 1 -and $headline -ceq $want -and $allMatch -and -not $conflict -and -not $note
            Check "the results show $Cell for $($Systems -join ' and ')" $ok "headline='$headline' ($site); columns: $($headers -join ', '); reviews: $reviews"
            if (-not $KeepResults) {
                Click-Id 'btnResultsDone' 5
                Wait-RunEnd (Main-Window) 300 'the end of the publish'
            }
            return $ok
        }
        Assert-NoDialog
        if (Test-ApdBusy (Main-Window)) { $idle = 0 } else { $idle++ }
        if ($idle -ge 8 -and ((Get-Date) - $started).TotalSeconds -ge 30) { Check 'the publish shows a results window' $false "the run ended with no results window after $reviews review(s)"; return $false }
        if (((Get-Date) - $beat).TotalSeconds -ge 30) { Say '  waiting: the publish'; $beat = Get-Date }
        Start-Sleep -Seconds 2
    }
    Check 'the publish ends' $false 'no end in 1500 seconds'
    $false
}

# The removal record of one publish, from the new part of the log and the stage manifests of the step.
function Write-Record([string]$Data, [int]$Mark, [string]$Application, [string]$ReviewVersion = '') {
    $seg = Get-LogSince $Data $Mark
    $pick = { param($pattern) @([regex]::Matches($seg, $pattern) | ForEach-Object { $_.Groups[1].Value.Trim() } | Select-Object -Unique) -join ' ; ' }
    $versions = @(Get-ChildItem -LiteralPath $Data -Recurse -File -Filter 'stage-manifest.json' -ErrorAction SilentlyContinue |
        ForEach-Object { [string](Get-Content -LiteralPath $_.FullName -Raw | ConvertFrom-Json).SoftwareVersion } | Select-Object -Unique) -join ' ; '
    $title = & $pick '(?m)  Packaged: (.+?)\s*$'
    $content = & $pick '(?m)Network content path: (.+?)\s*$'
    $ciid = & $pick 'Final CI_ID: (\d+)'
    $model = & $pick 'Final ModelName: (\S+)'
    $wsus = @([regex]::Matches($seg, '(published|already on the server) ([0-9a-fA-F]{8}(-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12});') |
        ForEach-Object { "$($_.Groups[2].Value) ($($_.Groups[1].Value))" } | Select-Object -Unique) -join ' ; '
    $created = [bool]($seg -match 'Creating application\.\.\.' -and $seg -match 'Application created successfully')
    $none = { param($v) if ($v) { $v } else { 'none in the log' } }
    $line = "RECORD step=$($script:StepName) application='$Application' title='$(& $none $title)' stagedVersion='$versions' reviewVersion='$ReviewVersion' " +
        "contentPath='$(& $none $content)' createdByThisRun=$created ciId='$(& $none $ciid)' modelName='$(& $none $model)' wsusUpdate='$(& $none $wsus)'"
    $script:Records.Add($line)
    Say $line
    Show-Log $seg 'Stage|Packag|CI_ID|ModelName|content path|Creating application|already|WSUS|FAIL|ERROR' 60
    [pscustomobject]@{ Title = $title; ContentPath = $content; Created = $created; Wsus = $wsus }
}

# ---------------- the steps
$steps = [ordered]@{}

$steps['first-start'] = {
    $data = New-StepData 'first-start'
    $existing = @(Get-ChildItem -LiteralPath $data -Recurse -Force)
    Require 'the profile is empty before the start' ($existing.Count -eq 0) "$($existing.Count) items in $data"
    Open-App $data
    if (-not (Wait-El 'btnMore' 90 -Enabled)) { throw 'the App Packager page did not load' }
    # A tooltip under the pointer is a window of its own.
    Move-MouseAway
    Start-Sleep -Seconds 25
    $windows = @(Get-WindowNames)
    $dialog = [bool](Find-El $null 'PrimaryButton' -Timeout 1)
    Check 'no window and no dialog opens by itself' ($windows.Count -eq 1 -and $windows[0] -ceq 'App Packager Desktop' -and -not $dialog) "windows 25 s after the load: $($windows -join ' | '); dialog: $dialog"
    Snap 'start'
    $headers = @(Get-HeaderNames)
    $compact = @('Vendor', 'ConfigMgr version', 'Latest version', 'Status', 'CVE check')
    Check 'a new install shows the compact columns' (@($compact | Where-Object { $headers -cnotcontains $_ }).Count -eq 0 -and $headers -cnotcontains 'KEV') ($headers -join ', ')

    $progress = Get-Text 'txtSetupProgress' 15
    Check 'the setup checklist shows' ($progress -ceq '1 of 3 complete') "txtSetupProgress='$progress'"
    $expected = [ordered]@{
        txtSetupStepSystems = 'Step 1 of 3, Choose systems: Complete'
        txtSetupStepSite    = 'Step 2 of 3, Connect to your site: To do'
        txtSetupStepFolders = 'Step 3 of 3, Set content folders: To do'
    }
    foreach ($id in $expected.Keys) { $read = Get-Text $id; Check "checklist step $id" ($read -ceq $expected[$id]) "read '$read'" }
    Check 'the checklist lists no discovery step and no scan before the setup is done' (-not (Find-El $null 'txtSetupStepDiscovery' -Timeout 1) -and -not (Find-El $null 'btnSetupOpenDiscovery' -Timeout 1)) 'no txtSetupStepDiscovery, no scan button'
    Say "  context strip: $(Get-Text 'txtStripSite') $(Get-Text 'txtStripHost'); close button: '$(Get-Text 'btnSetupClose')'"

    $seg = Get-SessionLog $data
    Show-Log $seg 'ConfigMgr|WARNING|ERROR'
    Check 'no connection test runs against the example site code' ($seg -match 'ConfigMgr: Site code not configured\. Open Settings\.' -and $seg -notmatch 'Testing connection to site') 'log lines above'
    $settings = Get-UserSettings $data
    Check 'the settings file records a new install with an open checklist' ($settings -and $settings.SetupChecklist -ceq 'Open' -and -not $settings.FirstRunCompleted -and -not $settings.SiteCodeSaved) `
        "SetupChecklist='$($settings.SetupChecklist)' FirstRunCompleted='$($settings.FirstRunCompleted)' SiteCodeSaved='$($settings.SiteCodeSaved)'"

    # The first check: Check Latest reads the vendor and needs no site. The setup view has no row of actions, so the checklist is closed first.
    Click-Id 'btnSetupClose' 10
    Require 'Skip for now shows the actions of the page' ([bool](Wait-El 'btnCheckLatest' 20)) 'btnCheckLatest'
    $full = Select-OnlyApplication $GridApp
    Invoke-CheckLatest $data $full
    Snap 'first-check'
}

$steps['first-scan'] = {
    # A new install whose site and content folders are set: the checklist opens by itself and, after the connection test, lists the discovery step.
    $data = New-StepData 'first-scan'
    $settings = New-Settings $data $false
    $settings.FirstRunCompleted = $false
    $settings.SetupChecklist = 'Open'
    Start-StepApp $data $settings
    $connected = Wait-Until { (Get-Text 'txtSetupProgress' 2) -ceq '3 of 4 complete' } 180 'the connection test of the site'
    Require 'the site and the folders are done and the checklist lists the discovery step' $connected "txtSetupProgress='$(Get-Text 'txtSetupProgress')'"
    $read = Get-Text 'txtSetupStepDiscovery'
    Check 'checklist step txtSetupStepDiscovery' ($read -ceq 'Step 4 of 4, Discover unmanaged software: To do') "read '$read'"
    Snap 'checklist'

    # The first scan: the checklist offers it. A scan that works logs "Discovered <n> apps." and opens the prompt when n is above 0. A failed scan logs its
    # error under the same prefix, so every other line with that prefix fails the check. Without a choice in the prompt the scan changes no application.
    $scan = Find-El $null 'btnSetupOpenDiscovery' -Timeout 10
    Require 'the checklist offers the first scan' ($scan -and $scan.Current.IsEnabled) "button '$(if ($scan) { $scan.Current.Name })'"
    $mark = Get-LogMark $data
    # The scan step can stand below the visible part of the checklist; the focus scrolls it into view.
    $scan.SetFocus(); Start-Sleep -Seconds 1
    Real-Click $scan
    $script:ScanPrompt = $false
    $done = Wait-Until {
        if (Find-El $null 'btnNotNow' -Timeout 0.5) { $script:ScanPrompt = $true; return $true }
        # A line "Discovered <n>" with n above 0 comes just before the prompt, so it does not end the wait.
        $lines = @((Get-LogSince $data $mark) -split "`r?`n" | Where-Object { $_ -match 'Discover unmanaged software: ' -and $_ -notmatch 'reading hardware inventory|Discovered [1-9]\d* apps?\.' })
        $lines.Count -gt 0 -and -not (Test-ApdBusy (Main-Window))
    } 700 'the first scan'
    if ($script:ScanPrompt) { Say "  discovery prompt: $(Get-Text 'txtDiscoverPrompt')"; Snap 'scan-prompt'; Click-Id 'btnNotNow' 5; Start-Sleep -Seconds 3 }
    $seg = Get-LogSince $data $mark
    Show-Log $seg 'Discover'
    $scanLines = @($seg -split "`r?`n" | Where-Object { $_ -match 'Discover unmanaged software: ' } | ForEach-Object { ($_ -replace '^.*?Discover unmanaged software: ', '').Trim() })
    $read = $scanLines -ccontains 'reading hardware inventory from the ConfigMgr site database.'
    $found = @($scanLines | Where-Object { $_ -cmatch '^Discovered \d+ apps?\.$' })
    # "no change." is the line that Not now writes.
    $other = @($scanLines | Where-Object { $_ -cne 'reading hardware inventory from the ConfigMgr site database.' -and $_ -cne 'no change.' -and $_ -cnotmatch '^Discovered \d+ apps?\.$' })
    $result = if ($script:ScanPrompt) { $found.Count -eq 1 -and $found[0] -cmatch '^Discovered [1-9]' } else { $found.Count -eq 1 -and $found[0] -ceq 'Discovered 0 apps.' }
    Check 'the first scan ends with the discovery prompt or with the result of a scan that found no app' ($done -and $read -and $result -and $other.Count -eq 0) `
        "prompt shown: $($script:ScanPrompt); result line: '$($found -join ' / ')'; other lines: '$($other -join ' / ')'"
    # The scan was the last step, so the checklist is finished and its record is in the settings.
    $finished = Wait-Until { $s = Get-UserSettings $data; [bool]($s -and $s.SetupChecklist -ceq 'Done') } 30 'the end of the checklist'
    Check 'the scan finishes the checklist' $finished "SetupChecklist='$((Get-UserSettings $data).SetupChecklist)'"
    Snap 'after-scan'
}

# ---------------- Setup: no way out drops a typed value without the question
$steps['setup'] = {
    $data = New-StepData 'setup'
    $settings = New-Settings $data $false
    $before = [string]$settings.DownloadRoot
    $other = New-RunStaging (Join-Path $data 'second')
    Start-StepApp $data $settings
    $question = 'Setup has unsaved changes. Save them before closing?'
    function Open-SetupDetails {
        Open-ApdMenuItem (Main-Window) 'btnMore' 'miSetup'
        Require 'Setup opens' ([bool](Wait-El 'btnSetupSkip' 20)) 'btnSetupSkip'
        $next = Find-El $null -Name 'Next' -ControlType 'Button' -Timeout 3
        if ($next -and -not $next.Current.IsOffscreen) { Real-Click $next }
        Require 'Setup shows the connection details' ([bool](Wait-El 'txtSetupDownloadRoot' 10)) 'txtSetupDownloadRoot'
    }
    function Setup-IsOpen { [bool](Find-El $null 'btnSetupSkip' -Timeout 2) }
    function Question-Shows { [bool](Find-El $null -Name $question -Timeout 8) }
    function Typed { [string](Need-El 'txtSetupDownloadRoot').GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value }

    Open-SetupDetails
    Check 'Setup names the content share setting as Settings does' ([bool](Find-El $null -Name 'Content share root (UNC)' -Timeout 5)) 'Content share root (UNC)'
    Set-ElText (Need-El 'txtSetupDownloadRoot') $other
    Start-Sleep -Seconds 1
    Click-Id 'btnSetupSkip' 5
    Require 'Skip with a typed value asks first' (Question-Shows) $question
    Snap 'question'
    Click-Id 'CloseButton' 5
    Start-Sleep -Seconds 2
    Check 'Cancel keeps Setup open with the typed value' ((Setup-IsOpen) -and (Typed) -ceq $other) "open: $(Setup-IsOpen)"
    Send-ApdKeys '{ESC}'
    Require 'Escape with a typed value asks first' (Question-Shows) $question
    Click-Id 'SecondaryButton' 5
    Start-Sleep -Seconds 3
    Check 'Discard closes Setup' (-not (Setup-IsOpen)) 'btnSetupSkip is gone'
    $saved = [string](Get-UserSettings $data).DownloadRoot
    Check 'Discard stores nothing' ($saved -ceq $before) "DownloadRoot='$saved'"

    Open-SetupDetails
    Set-ElText (Need-El 'txtSetupDownloadRoot') $other
    Start-Sleep -Seconds 1
    $window = Find-ApdWindow '*Setup*'
    if ($window) { $null = Close-ApdWindow '*Setup*' } else { Send-ApdCloseKey '*Setup*' }
    Require 'the close button with a typed value asks first' (Question-Shows) $question
    Click-Id 'PrimaryButton' 5
    Start-Sleep -Seconds 4
    Check 'Save closes Setup' (-not (Setup-IsOpen)) 'btnSetupSkip is gone'
    $saved = [string](Get-UserSettings $data).DownloadRoot
    Check 'Save stores the typed value' ($saved -ceq $other) "DownloadRoot='$saved'"
    Close-AppNormally
}

# ---------------- a site code that the SMS Provider does not serve
$steps['wrong-site'] = {
    $data = New-StepData 'wrong-site'
    $settings = New-Settings $data $false
    $settings.SiteCode = $WrongSiteCode
    Start-StepApp $data $settings
    $failed = Wait-Until { [bool](Find-El $null -Name 'ConfigMgr connection failed' -Timeout 1) } 240 'the connection test with the wrong site code'
    Check "the context strip says that the connection failed with the site code $WrongSiteCode" $failed 'ConfigMgr connection failed'
    Check 'nothing says that ConfigMgr is connected' (-not (Find-El $null -Name 'ConfigMgr connected' -Timeout 2)) "no 'ConfigMgr connected'"
    Say "  context strip: $(Get-Text 'txtStripSite') $(Get-Text 'txtStripHost')"
    Snap 'strip'
    $full = Select-OnlyApplication $GridApp
    $mark = Get-LogMark $data
    $button = Find-El (Main-Window) 'btnCheckConfigMgr' -Timeout 10
    Require 'Check ConfigMgr can be selected' ([bool]($button -and $button.Current.IsEnabled)) 'btnCheckConfigMgr'
    Real-Click $button
    Wait-RunEnd (Main-Window) 600 'Check ConfigMgr with the wrong site code'
    # Only the lines of this check: the connection test of the start gives the same reason.
    $seg = Get-LogSince $data $mark
    Show-Log $seg 'ConfigMgr|site code|ERROR'
    Check 'Check ConfigMgr ran for the application' ($seg -match [regex]::Escape("ConfigMgr: $full")) 'log lines above'
    Check 'Check ConfigMgr gives the reason' ($seg -match 'The SMS Provider does not serve this site code' -or $seg -match 'SITE_CODE_MISMATCH') 'log lines above'
    Check 'no application is reported as absent or present' (-not (Test-NotFoundLine $seg $full) -and $seg -notmatch 'match\(es\)') 'no Absent line and no match line'
    Check 'the strip still says that the connection failed' ([bool](Find-El $null -Name 'ConfigMgr connection failed' -Timeout 5)) 'ConfigMgr connection failed'
}

# ---------------- a publish of an application that has no stage (WinMerge, whose definition changed)
$steps['winmerge'] = {
    $data = New-StepData 'winmerge'
    Start-StepApp $data (New-Settings $data $false)
    $full = Select-OnlyApplication $UnstagedApp
    Invoke-CheckLatest $data $full
    Assert-NotOnSite $data $full
    $manifests = @(Get-ChildItem -LiteralPath $data -Recurse -File -Filter 'stage-manifest.json' -ErrorAction SilentlyContinue)
    Require 'the application has no stage before the publish' ($manifests.Count -eq 0) "$($manifests.Count) stage manifest(s)"
    $count = Get-Text 'txtSelectionCount'
    Require 'exactly one application is checked before Review publish' ($count -ceq '1 selected') "txtSelectionCount='$count'"
    $mark = Get-LogMark $data
    try { $ok = Invoke-GuardedPublish { Click-Id 'btnPublishAll' } $full @('ConfigMgr') }
    finally { $record = Write-Record $data $mark $full $script:ReviewVersion }
    $seg = Get-LogSince $data $mark
    # The stage of a publish logs these lines; "Staged: " belongs to the Stage button.
    $started = [regex]::Match($seg, 'Stage before publish: ')
    $staged = [regex]::Match($seg, 'Stage complete: ')
    $packaged = [regex]::Match($seg, 'Packaged: ')
    Show-Log $seg 'Stage before publish|Stage complete|Packaged|Not staged'
    Check 'the publish stages first, then packages' ($started.Success -and $staged.Success -and $packaged.Success -and $started.Index -lt $staged.Index -and
        $staged.Index -lt $packaged.Index -and $seg -notmatch 'Not staged, so nothing was published') "stage started at $($started.Index), complete at $($staged.Index), packaged at $($packaged.Index)"
    Check 'the log says that this run created the ConfigMgr application' $record.Created "title '$($record.Title)', content '$($record.ContentPath)'"
    Snap 'grid-after'
}

# The text that a combo box shows.
function Get-ComboText($Combo) {
    $p = $null
    if ($Combo.TryGetCurrentPattern([System.Windows.Automation.SelectionPattern]::Pattern, [ref]$p)) {
        $selected = @($p.Current.GetSelection())
        if ($selected.Count) { return (@(Get-RowNames $selected[0]) -join ' ') }
    }
    @(Get-Items $Combo ([System.Windows.Automation.ControlType]::Text) | ForEach-Object { $_.Current.Name }) -join ' '
}
# Filters the Application Settings grid to one application and returns the Supersedence cell of its only row.
function Get-SupersedenceCell([string]$Application) {
    Set-ElText (Need-El 'txtApplicationFilter') $Application
    Start-Sleep -Seconds 3
    $rows = @(Get-GridRows 'dgSupersedenceApps')
    Require "the filter shows only the row of $Application" ($rows.Count -eq 1 -and (@(Get-RowNames $rows[0]) -join ' ') -match [regex]::Escape($Application)) "$($rows.Count) row(s)"
    $cell = $rows[0].FindFirst($script:TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition ($script:AE::NameProperty), 'Supersedence of the application'))
    if (-not $cell) { throw 'the row has no Supersedence cell' }
    $cell
}
function Get-ReplaceOverrides([string]$Data) {
    foreach ($f in @(Get-SettingsFiles $Data)) {
        if ($f.Json.Supersedence -and $f.Json.Supersedence.TitleOverrides) {
            foreach ($o in $f.Json.Supersedence.TitleOverrides.PSObject.Properties) { if ($o.Value.Mode -eq 'Replace') { "$($o.Name) in $($f.Path)" } }
        }
    }
}

$steps['settings'] = {
    $data = New-StepData 'settings'
    Start-StepApp $data (New-Settings $data $false)

    # A plain setting of Settings, General.
    Open-Page 'Settings'
    Click-Id 'nav_general'
    $box = Need-El 'chkCheckForUpdatesAtStartup'
    Require 'the setting is off at the start' ((Get-ToggleState $box) -eq 'Off') "chkCheckForUpdatesAtStartup=$(Get-ToggleState $box)"
    Set-Check $box $true
    Start-Sleep -Seconds 2
    Check 'the page shows an unsaved change' ((Get-Text 'txtUnsavedChanges') -ceq 'Unsaved changes') "txtUnsavedChanges='$(Get-Text 'txtUnsavedChanges')'"

    # Application Settings: one bulk apply to the filtered row.
    Click-Id 'nav_supersedence'
    $null = Get-SupersedenceCell $GridApp
    Select-Combo (Need-El 'cboBulkColumn') 'Supersedence'
    Select-Combo (Need-El 'cboBulkValue') 'Replace'
    Select-Combo (Need-El 'cboBulkScope') 'Filtered applications'
    Click-Id 'btnBulkApply'
    Start-Sleep -Seconds 2
    $shown = Get-ComboText (Get-SupersedenceCell $GridApp)
    Check 'bulk apply sets the cell' ($shown -match '\bReplace\b') "cell shows '$shown'"
    Snap 'before-save'
    Click-Id 'btnSaveSettings'
    Start-Sleep -Seconds 5
    Check 'Save Settings leaves no unsaved change' ((Get-Text 'txtUnsavedChanges') -ceq 'No unsaved changes') "txtUnsavedChanges='$(Get-Text 'txtUnsavedChanges')'"
    Close-AppNormally

    $saved = Get-UserSettings $data
    Check 'settings.json holds the plain setting' ($saved.CheckForUpdatesAtStartup -eq $true) "CheckForUpdatesAtStartup=$($saved.CheckForUpdatesAtStartup)"
    $overrides = @(Get-ReplaceOverrides $data)
    Check 'settings.json holds one supersedence override Replace' (@($overrides | ForEach-Object { ($_ -split ' in ')[0] } | Select-Object -Unique).Count -eq 1) ($overrides -join ' ; ')

    Open-App $data
    if (-not (Wait-El 'btnMore' 90 -Enabled)) { throw 'the App Packager page did not load after the restart' }
    Start-Sleep -Seconds 5
    Open-Page 'Settings'
    Click-Id 'nav_general'
    $state = Get-ToggleState (Need-El 'chkCheckForUpdatesAtStartup')
    Check 'after the restart the page shows the plain setting' ($state -eq 'On') "chkCheckForUpdatesAtStartup=$state"
    Snap 'general-after-restart'
    Click-Id 'nav_supersedence'
    $shown = Get-ComboText (Get-SupersedenceCell $GridApp)
    Check 'after the restart the grid shows the bulk value' ($shown -match '\bReplace\b') "cell shows '$shown'"
    Snap 'applications-after-restart'
    $saved = Get-UserSettings $data
    Check 'settings.json still holds both after the restart' ($saved.CheckForUpdatesAtStartup -eq $true -and @(Get-ReplaceOverrides $data).Count -ge 1) "CheckForUpdatesAtStartup=$($saved.CheckForUpdatesAtStartup)"
}

# Drags the right edge of a column header. The pointer must be over the app when the button goes down; the button is always released.
function Resize-Column($Header, [int]$By) {
    $r = $Header.Current.BoundingRectangle
    $y = [int]($r.Y + $r.Height / 2); $x = [int]($r.X + $r.Width - 2)
    [System.Windows.Forms.Cursor]::Position = New-Object System.Drawing.Point $x, $y
    Start-Sleep -Milliseconds 500
    Assert-ApdPointer 'The drag'
    [ApdW]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero)
    try {
        foreach ($i in 1..10) { [System.Windows.Forms.Cursor]::Position = New-Object System.Drawing.Point ($x + [int]($By * $i / 10)), $y; Start-Sleep -Milliseconds 60 }
    }
    finally { [ApdW]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero) }
    Start-Sleep -Seconds 2
}
function Get-HeaderNames { @(Get-Headers 'PackagerGrid' | ForEach-Object { $_.Current.Name }) }
function Get-HeaderWidth([string]$Name) { $h = Get-Headers 'PackagerGrid' | Where-Object { $_.Current.Name -ceq $Name } | Select-Object -First 1; if ($h) { [int]$h.Current.BoundingRectangle.Width } else { 0 } }

$steps['columns'] = {
    $data = New-StepData 'columns'
    Start-StepApp $data (New-Settings $data $false)
    $before = Get-HeaderNames
    Require 'the grid shows the compact columns at the start' ($before -ccontains 'CVE check' -and $before -ccontains 'Vendor' -and $before -cnotcontains 'KEV') ($before -join ', ')
    foreach ($id in 'miColumnKEV', 'miColumnCVEcheck') {
        Click-Id 'btnColumns'
        Start-Sleep -Seconds 1
        Click-Id $id 5
        Send-ApdKeys '{ESC}'
        Start-Sleep -Seconds 2
    }
    $changed = Get-HeaderNames
    Check 'Columns shows KEV and hides CVE check' ($changed -ccontains 'KEV' -and $changed -cnotcontains 'CVE check') ($changed -join ', ')
    $widthBefore = Get-HeaderWidth 'Vendor'
    Resize-Column (Get-Headers 'PackagerGrid' | Where-Object { $_.Current.Name -ceq 'Vendor' } | Select-Object -First 1) 60
    $widthSet = Get-HeaderWidth 'Vendor'
    Check 'a drag of the header edge widens Vendor' ($widthSet -ge $widthBefore + 30) "width $widthBefore -> $widthSet px"
    Snap 'changed'
    Close-AppNormally

    $saved = Get-UserSettings $data
    $layout = @($saved.PackagesGridLayout.Columns | Where-Object { $_.Id -eq 'Vendor' }) | Select-Object -First 1
    Check 'settings.json holds the choice of columns' (@($saved.PackagesShownColumns) -ccontains 'KEV' -and @($saved.PackagesShownColumns) -cnotcontains 'CVE check') "PackagesShownColumns=$(@($saved.PackagesShownColumns) -join ',')"
    Check 'settings.json holds the width of Vendor' ($layout -and $layout.Width -gt 0) "PackagesGridLayout Vendor width=$($layout.Width)"

    Open-App $data
    if (-not (Wait-El 'btnMore' 90 -Enabled)) { throw 'the App Packager page did not load after the restart' }
    Start-Sleep -Seconds 5
    $after = Get-HeaderNames
    Check 'after the restart the choice of columns stays' ($after -ccontains 'KEV' -and $after -cnotcontains 'CVE check') ($after -join ', ')
    $widthAfter = Get-HeaderWidth 'Vendor'
    Check 'after the restart Vendor keeps its width' ([math]::Abs($widthAfter - $widthSet) -le 3) "width set $widthSet px, after restart $widthAfter px"
    Snap 'after-restart'
}

# ---------------- settings search
function Get-Focused {
    $f = [System.Windows.Automation.AutomationElement]::FocusedElement
    [pscustomobject]@{ Id = [string]$f.Current.AutomationId; Name = [string]$f.Current.Name; Own = [bool](Test-ApdOwnedId $f.Current.ProcessId) }
}
function Test-TreeSelected([string]$Id) {
    $item = Find-El $null $Id -Timeout 3
    if (-not $item) { return $false }
    $item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected
}

$steps['settings-search'] = {
    $data = New-StepData 'settings-search'
    # WSUS is in use, so the WSUS server box can take the focus.
    Start-StepApp $data (New-Settings $data $true)
    Open-Page 'Settings'
    # Settings opens on General. No other page of the tree is opened by hand in this step, so each result opens a page that was never shown.
    $cases = @(
        @{ Query = 'file share root'; Result = 'Content share root (UNC)'; Page = 'nav_configmgr'; Field = 'txtFileShareRoot'; Way = 'Enter' },
        @{ Query = 'wsus server'; Result = 'WSUS server'; Page = 'nav_wsus'; Field = 'txtWsusServer'; Way = 'Arrow' },
        @{ Query = 'action on update'; Result = 'Action on update'; Page = 'nav_oneclick'; Field = 'cboOneClickAction'; Way = 'Mouse' }
    )
    foreach ($c in $cases) {
        $case = "'$($c.Query)' ($($c.Way))"
        $opened = Test-TreeSelected $c.Page
        Check "$case starts on another page" (-not $opened) "$($c.Page) selected: $opened"
        # The search box shows on request and leaves when it is empty and loses the keyboard.
        if (-not (Find-El $null 'txtSettingsSearch' -Timeout 1)) { Send-ApdKeys '^f'; Start-Sleep -Seconds 1 }
        $box = Need-El 'txtSettingsSearch'
        Real-Click $box
        Set-ElText $box ''
        Start-Sleep -Milliseconds 500
        Set-ElText $box $c.Query
        Start-Sleep -Seconds 2
        $first = Find-El $null 'settingsResult0' -Timeout 10
        $count = Get-Text 'txtSettingsSearchCount'
        Require "$case lists the expected first result" ($first -and $first.Current.Name -like "$($c.Result)*") "first result '$(if ($first) { $first.Current.Name })'; count '$count'"
        Snap "search-$($c.Page)"
        switch ($c.Way) {
            'Enter' { $box.SetFocus(); Start-Sleep -Milliseconds 500; Send-ApdKeys '{ENTER}' }
            'Arrow' {
                $box.SetFocus(); Start-Sleep -Milliseconds 500
                Send-ApdKeys '{DOWN}'; Start-Sleep -Seconds 1
                $at = Get-Focused
                Check "$case Down moves the focus to the first result" ($at.Own -and $at.Id -ceq 'settingsResult0') "focus id='$($at.Id)' name='$($at.Name)'"
                Send-ApdKeys '{ENTER}'
            }
            'Mouse' { Real-Click $first }
        }
        $script:Focus = $null
        $null = Wait-Until { $script:Focus = Get-Focused; $script:Focus.Id -ceq $c.Field } 15 "the focus of $case"
        Check "$case gives the field the keyboard focus" ($script:Focus.Own -and $script:Focus.Id -ceq $c.Field) "focus id='$($script:Focus.Id)' name='$($script:Focus.Name)'"
        $field = Find-El $null $c.Field -Timeout 5
        Check "$case shows its page and field" ((Test-TreeSelected $c.Page) -and $field -and -not $field.Current.IsOffscreen) "$($c.Page) selected: $(Test-TreeSelected $c.Page); field on screen: $([bool]($field -and -not $field.Current.IsOffscreen))"
        $kept = [string](Need-El 'txtSettingsSearch').GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value
        Check "$case keeps the search text" ($kept -ceq $c.Query) "box '$kept'"
        Snap "opened-$($c.Page)"
    }
}

# ---------------- the detail pane
# A drag with the real mouse from the middle of an element, to the side. The button is always released.
function Move-Splitter([int]$By) {
    $r = (Need-El 'splDetailPane').Current.BoundingRectangle
    $y = [int]($r.Y + $r.Height / 2); $x = [int]($r.X + $r.Width / 2)
    [System.Windows.Forms.Cursor]::Position = New-Object System.Drawing.Point $x, $y
    Start-Sleep -Milliseconds 500
    Assert-ApdPointer 'The drag of the splitter'
    [ApdW]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero)
    try { foreach ($i in 1..10) { [System.Windows.Forms.Cursor]::Position = New-Object System.Drawing.Point ($x + [int]($By * $i / 10)), $y; Start-Sleep -Milliseconds 60 } }
    finally { [ApdW]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero) }
    Start-Sleep -Seconds 2
}
function Get-SplitterX { [int](Need-El 'splDetailPane').Current.BoundingRectangle.X }
# Selects the row of one application, which fills the detail pane.
function Select-DetailRow([string]$Application) {
    $found = Find-PackagerRow $Application
    $cell = Find-El $found.Row -Name $found.Name -Timeout 5
    Real-Click $(if ($cell) { $cell } else { $found.Row })
    Show-ApdDetails (Main-Window)
    Require 'the detail pane shows the application' ((Get-Text 'txtDetailTitle' 10) -ceq $found.Name) "txtDetailTitle='$(Get-Text 'txtDetailTitle')'"
}

$steps['detail-pane'] = {
    $data = New-StepData 'detail-pane'
    Start-StepApp $data (New-Settings $data $false)
    Select-DetailRow $GridApp
    $start = Get-SplitterX
    Snap 'pane-start'
    # To the left makes the pane wider.
    Move-Splitter -90
    $moved = Get-SplitterX
    Check 'a drag of the splitter widens the detail pane' (($start - $moved) -ge 60) "splitter x $start -> $moved"
    $width = [double](Get-UserSettings $data).PackagesDetailPaneWidth
    Check 'the settings file holds the new width' ($width -ge 380 -and $width -le 640) "PackagesDetailPaneWidth=$width"

    Click-Id 'btnDetailMoreActions' 10
    Start-Sleep -Seconds 1
    $kinds = 'History', 'EditApplication', 'OpenLogFolder', 'OpenStagedFolder', 'OpenNetworkShare', 'CopyLatestVersion', 'OpenVendorUrl', 'ShowCves', 'OpenCveSources', 'CopyCveIds'
    $read = foreach ($kind in $kinds) {
        $item = Find-El $null "miRow$kind" -Timeout 3
        [pscustomobject]@{ Kind = $kind; Shown = [bool]($item -and -not $item.Current.IsOffscreen); Text = $(if ($item) { "$($item.Current.Name) enabled=$($item.Current.IsEnabled)" }) }
    }
    foreach ($r in $read) { Say "  menu item miRow$($r.Kind): shown=$($r.Shown) $($r.Text)" }
    Snap 'row-actions'
    Check 'More actions opens with its ten items' (@($read | Where-Object { -not $_.Shown }).Count -eq 0) "missing: $(@($read | Where-Object { -not $_.Shown } | ForEach-Object { $_.Kind }) -join ', ')"
    # No item is chosen: Escape closes the menu.
    Send-ApdKeys '{ESC}'
    Start-Sleep -Seconds 1
    Check 'Escape closes the menu' (-not (Find-El $null 'miRowHistory' -Timeout 1)) 'miRowHistory is gone'
    Close-AppNormally

    Open-App $data
    if (-not (Wait-El 'btnMore' 90 -Enabled)) { throw 'the App Packager page did not load after the restart' }
    Start-Sleep -Seconds 5
    Select-DetailRow $GridApp
    $after = Get-SplitterX
    Check 'after the restart the detail pane keeps its width' ([math]::Abs($after - $moved) -le 3) "splitter x before the restart $moved, after $after"
    Snap 'pane-after-restart'
}

# ---------------- the Logs window while a Stage downloads
# Every line of the Logs window: the list shows only the lines on screen, so it is read at every scroll position.
function Read-LogWindow {
    $list = Need-El 'lstLog'
    $isItem = New-Object System.Windows.Automation.PropertyCondition ($script:AE::ControlTypeProperty), ([System.Windows.Automation.ControlType]::ListItem)
    $lines = [ordered]@{}
    $scroll = $null
    $canScroll = $list.TryGetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern, [ref]$scroll) -and $scroll.Current.VerticallyScrollable
    $positions = if ($canScroll) { @(0..50 | ForEach-Object { $_ * 2 }) } else { @(-1) }
    foreach ($position in $positions) {
        if ($position -ge 0) { $scroll.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, $position); Start-Sleep -Milliseconds 150 }
        foreach ($item in $list.FindAll($script:TS::Descendants, $isItem)) { if ($item.Current.Name) { $lines[[string]$item.Current.Name] = $true } }
    }
    @($lines.Keys)
}

$steps['logs'] = {
    $data = New-StepData 'logs'
    Start-StepApp $data (New-Settings $data $false)
    $full = Select-OnlyApplication $LogsApp
    Invoke-CheckLatest $data $full
    $null = Open-ApdLogs (Main-Window)
    Require 'the Logs window opens' ([bool](Find-El $null 'lstLog' -Timeout 5)) "note '$(Get-Text 'txtLogNote')'"
    $mark = Get-LogMark $data
    # The Logs window can cover the button, so the button is invoked and not clicked.
    $stage = Find-El (Main-Window) 'btnStage' -Timeout 10
    Require 'Stage is enabled while the Logs window is open' ($stage -and $stage.Current.IsEnabled) 'btnStage'
    Invoke-El $stage
    Wait-RunEnd (Main-Window) 900 'Stage'
    $seg = Get-LogSince $data $mark
    Show-Log $seg 'Download|cached|Stage|Staged|ERROR'
    Require 'the Stage downloads and ends with a staged version' ($seg -match '(?m)Downloading(:| {3,}:)' -and $seg -match 'Staged: ' -and $seg -notmatch 'Stage FAILED') 'log lines above'
    $window = @(Read-LogWindow)
    Say "  lines in the Logs window: $($window.Count)"
    Snap 'logs-window'
    $wanted = @($seg -split "`r?`n" | Where-Object { $_ -match 'Downloading|Staged: ' })
    $missing = @($wanted | Where-Object { $line = $_.Trim(); -not @($window | Where-Object { $_.Trim() -ceq $line }) })
    Check 'the Logs window holds the download and result lines of the Stage' ($wanted.Count -ge 2 -and $missing.Count -eq 0) "wanted $($wanted.Count), missing $($missing.Count): $($missing -join ' // ')"
    $session = @(Get-ChildItem -LiteralPath $data -Recurse -File -Filter 'packr-*.log' | Sort-Object LastWriteTime -Descending | Select-Object -First 1)
    $text = if ($session) { Get-Content -LiteralPath $session[0].FullName -Raw } else { '' }
    $notInFile = @($wanted | Where-Object { -not $text.Contains($_.Trim()) })
    Check 'the session log file holds the same lines' ($session.Count -eq 1 -and $notInFile.Count -eq 0) "file '$(if ($session) { $session[0].Name })'; missing $($notInFile.Count)"
    Close-ApdLogs
    Check 'Close closes the Logs window' (-not (Find-El $null 'lstLog' -Timeout 2)) 'lstLog is gone'
}

# Check Latest and Stage of one application from the page, then the check that the site does not hold it.
function Invoke-StageFromGrid([string]$Data, [string]$FullName) {
    Invoke-CheckLatest $Data $FullName
    Assert-NotOnSite $Data $FullName
    $count = Get-Text 'txtSelectionCount'
    Require 'still exactly one application is checked' ($count -ceq '1 selected') "txtSelectionCount='$count'"
    $mark = Get-LogMark $Data
    Real-Click (Find-El (Main-Window) 'btnStage' -Timeout 10)
    Wait-RunEnd (Main-Window) 900 'Stage'
    $seg = Get-LogSince $Data $mark
    Show-Log $seg 'Stage|Staged|ERROR'
    Require 'Stage ends with a staged version' ($seg -match 'Staged: ' -and $seg -notmatch 'Stage FAILED') 'log lines above'
}

$steps['grid-publish'] = {
    $data = New-StepData 'grid-publish'
    Start-StepApp $data (New-Settings $data (-not $GridWithoutWsus))
    $systems = if ($GridWithoutWsus) { @('ConfigMgr') } else { @('ConfigMgr', 'WSUS') }
    Say "  scope: $((Find-El (Main-Window) 'btnPublishAll' -Timeout 10).Current.HelpText)"
    $full = Select-OnlyApplication $GridApp
    Invoke-StageFromGrid $data $full
    $count = Get-Text 'txtSelectionCount'
    Require 'exactly one application is checked before Review publish' ($count -ceq '1 selected') "txtSelectionCount='$count'"
    $publish = Find-El (Main-Window) 'btnPublishAll' -Timeout 10
    Require 'Review publish is enabled' ($publish -and $publish.Current.IsEnabled) "help: $($publish.Current.HelpText)"
    $mark = Get-LogMark $data
    try {
        # ConfigMgr is in the plan and the comment is not empty, so the review shows the comment box.
        $ok = Invoke-GuardedPublish { Click-Id 'btnPublishAll' } $full $systems -Comment 'Release end-to-end check'
    }
    finally { $record = Write-Record $data $mark $full $script:ReviewVersion }
    Check 'the log says that this run created the ConfigMgr application' $record.Created "title '$($record.Title)', content '$($record.ContentPath)'"
    if (-not $GridWithoutWsus) { Check 'the log says that this run published the WSUS update' ($record.Wsus -match '\(published\)') "wsus '$($record.Wsus)'" }
    Snap 'grid-after'
}

$steps['workbench-publish'] = {
    $data = New-StepData 'workbench-publish'
    Start-StepApp $data (New-Settings $data $false)
    $full = Select-OnlyApplication $WorkbenchApp
    Invoke-CheckLatest $data $full
    Assert-NotOnSite $data $full

    # Opens the Workbench on the row of the application and checks that it shows that application.
    function Open-RowInWorkbench {
        $found = Find-PackagerRow $WorkbenchApp
        $cell = Find-El $found.Row -Name $full -Timeout 5
        Real-Click $(if ($cell) { $cell } else { $found.Row })
        Show-ApdDetails (Main-Window)
        Click-Id 'btnDetailWorkbench' 10
        Require 'the Workbench opens' ([bool](Wait-El 'btnWorkbenchPublishAll' 60)) 'btnWorkbenchPublishAll'
        Start-Sleep -Seconds 5
        $combo = Need-El 'cboApplication'
        $edit = Find-El $combo 'PART_EditableTextBox' -Timeout 5
        $value = if ($edit) { $edit.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value } else { '' }
        Require 'the Workbench shows the application' ($value -like "*$WorkbenchApp*") "application box: '$value'"
    }

    # A publish from the Workbench takes a sealed build, so the Workbench stages first.
    Open-RowInWorkbench
    $mark = Get-LogMark $data
    Real-Click (Find-El (Find-ApdWindow 'Workbench') 'btnStage' -Timeout 10)
    Start-Sleep -Seconds 8
    Assert-NoDialog
    Require 'the Workbench closes for the stage' (-not (Find-ApdWindow 'Workbench')) 'the Workbench window is gone'
    Wait-RunEnd (Main-Window) 900 'the Workbench stage'
    $seg = Get-LogSince $data $mark
    Show-Log $seg 'Workbench|Stage|Staged|ERROR'
    Require 'the Workbench stage ends with a staged version' ($seg -match 'Staged: ' -and $seg -notmatch 'Stage FAILED') 'log lines above'

    Open-RowInWorkbench
    $build = Get-ComboText (Need-El 'cboBuild')
    Require 'the Workbench selects a sealed build' ($build -and $build -notmatch 'No sealed builds') "cboBuild '$build'"
    $button = Need-El 'btnWorkbenchPublishAll'
    Require 'Publish All of the Workbench is enabled' $button.Current.IsEnabled "help: $($button.Current.HelpText)"
    Snap 'workbench'
    $mark = Get-LogMark $data
    try {
        $ok = Invoke-GuardedPublish { Click-Id 'btnWorkbenchPublishAll' } $full @('ConfigMgr')
    }
    finally { $record = Write-Record $data $mark $full $script:ReviewVersion }
    Check 'the log says that this run created the ConfigMgr application' $record.Created "title '$($record.Title)', content '$($record.ContentPath)'"
    Snap 'grid-after'
}

$steps['one-click'] = {
    $data = New-StepData 'one-click'
    $settings = New-Settings $data $false
    # The id of the definition of the tracked application, from the definitions of the installed app.
    $definitions = @(Get-ChildItem -LiteralPath (Join-Path $AppFolder 'Definitions') -Filter *.json -File |
        ForEach-Object { try { Get-Content -LiteralPath $_.FullName -Raw | ConvertFrom-Json } catch { $null = $_ } } | Where-Object { $_.Application -match (Get-NamePattern $OneClickApp) })
    Require 'one definition has the name of the One Click application' ($definitions.Count -eq 1) "$($definitions.Count) definition(s)"
    $full = [string]$definitions[0].Application
    $settings.OneClick = @{ Action = 'StageAndPackage'; TrackedApplications = @([string]$definitions[0].Id); DefaultDestinations = @{ ConfigMgr = $true; WSUS = $false; Intune = $false } }
    Start-StepApp $data $settings
    $mark = Get-LogMark $data
    Click-Id 'btnOneClick'
    $planShown = Wait-Until { [bool](Find-El $null 'btnPlanOnly' -Timeout 1) } 900 'the checks of One Click'
    Require 'the One Click plan opens' $planShown 'btnPlanOnly'
    Start-Sleep -Seconds 3
    $header = Get-Text 'txtPlanHeader'
    # Each system beside the action is a text of its own.
    $systems = @(foreach ($text in 'ConfigMgr enabled', 'ConfigMgr off', 'Intune enabled', 'Intune off', 'WSUS enabled', 'WSUS off') { if (Find-El $null -Name $text -Timeout 0.3) { $text } }) -join ', '
    $rows = @(Get-GridRows 'gridPlan')
    foreach ($r in $rows) { Say "  plan row: $((Get-RowCells $r) -join ' | ')" }
    Say "  plan: header='$header' systems='$systems'"
    $boxes = @{}
    if ($rows.Count -eq 1) { foreach ($b in (Get-Items $rows[0] ([System.Windows.Automation.ControlType]::CheckBox))) { $boxes[[string]$b.Current.Name] = Get-ToggleState $b } }
    Say "  plan boxes: $(@($boxes.Keys | ForEach-Object { "$_=$($boxes[$_])" }) -join ', ')"
    Snap 'plan'
    $seg = Get-LogSince $data $mark
    Show-Log $seg 'One Click|ConfigMgr|Not found|Latest version|ERROR'
    $onlyThis = $rows.Count -eq 1 -and (Get-RowNames $rows[0]) -ccontains $full -and $header -like '1 application included * 0 skipped*' -and
        $boxes["Include $full"] -eq 'On' -and $boxes["ConfigMgr for $full"] -eq 'On' -and $boxes["WSUS for $full"] -ne 'On' -and $boxes["Intune for $full"] -ne 'On' -and
        $systems -ceq 'ConfigMgr enabled, Intune off, WSUS off'
    $absent = Test-NotFoundLine $seg $full
    $runButton = Find-El $null 'btnRun' -Timeout 5
    if (-not ($onlyThis -and $absent -and $runButton -and $runButton.Current.IsEnabled)) {
        $null = Close-ApdWindow 'One Click'
        Require "the plan includes exactly '$full' for ConfigMgr, which the site does not hold" $false "only this application: $onlyThis; not found on the site: $absent. The plan was closed without Run."
    }
    Check "the plan includes exactly '$full' for ConfigMgr, which the site does not hold" $true "header '$header'"
    $version = [string]((Get-RowCells $rows[0]) | Where-Object { $_ -match '^\d+(\.\d+)+' } | Select-Object -First 1)

    $mark = Get-LogMark $data
    try {
        Real-Click $runButton
        $ended = Wait-Until {
            if (Find-El $null 'btnResultsDone' -Timeout 0.5) { return $true }
            Assert-NoDialog
            if (Find-El $null 'btnSupersedeYes' -Timeout 0.1) { throw 'The supersedence confirmation opened; this run expects none. Nothing was clicked.' }
            (Get-Text 'txtPlanSummary' 1) -match '^(Complete|Canceled|Failed)'
        } 1500 'the One Click run'
        Require 'the One Click run ends' $ended "txtPlanSummary='$(Get-Text 'txtPlanSummary')'"
        Start-Sleep -Seconds 3
        if (Find-El $null 'btnResultsDone' -Timeout 10) {
            $headline = Get-Text 'txtResultsHeadline'
            $matrix = @(Read-Matrix 'gridResultsMatrix')
            foreach ($r in $matrix) { Say "  results row: $($r.Cells -join ' | ')" }
            Snap 'results'
            # The columns of a One Click run: Application, Version, ConfigMgr, Intune, WSUS, Details.
            Check 'the results say Published for ConfigMgr' ($headline -ceq 'One Click completed' -and $matrix.Count -eq 1 -and $matrix[0].Cells[0] -ceq $full -and $matrix[0].Cells[2] -ceq 'Published') "headline='$headline'"
            Click-Id 'btnResultsDone' 5
        }
        else { Check 'a results window shows after the run' $false 'no btnResultsDone' }
        $summary = Get-Text 'txtPlanSummary'
        Check 'the plan window says one published and none failed' ($summary -match '^Complete: 1 published, 0 failed') "txtPlanSummary='$summary'"
        Snap 'plan-after-run'
        Click-Id 'btnHistory' 10
        $history = Wait-El 'btnHistoryClose' 20
        Require 'Run history opens' ([bool]$history) 'btnHistoryClose'
        Start-Sleep -Seconds 2
        $historySummary = Get-Text 'txtHistorySummary'
        $runs = @(Read-Matrix 'gridRunHistory')
        foreach ($r in $runs) { Say "  history row: $($r.Cells -join ' | ')" }
        Snap 'history'
        Check 'Run history lists the run' ($historySummary -ceq '1 run, newest first.' -and $runs.Count -eq 1 -and $runs[0].Cells[2] -ceq '1' -and $runs[0].Cells[3] -ceq '1' -and $runs[0].Cells[4] -ceq '0') "txtHistorySummary='$historySummary'"
        Click-Id 'btnHistoryClose' 5
        $null = Close-ApdWindow 'One Click'
    }
    finally { $record = Write-Record $data $mark $full $version }
    Check 'the log says that this run created the ConfigMgr application' $record.Created "title '$($record.Title)', content '$($record.ContentPath)'"
    $report = [regex]::Match((Get-LogSince $data $mark), '(?m)One Click report: (.+?)\.md\s*$')
    if ($report.Success -and (Test-Path -LiteralPath ($report.Groups[1].Value + '.json'))) {
        foreach ($a in (Get-Content -LiteralPath ($report.Groups[1].Value + '.json') -Raw | ConvertFrom-Json).Applications) { Say "  report: $($a | ConvertTo-Json -Compress -Depth 4)" }
    }
}

# ---------------- WSUS only, and the retry of a failed destination
# Requires that the definition of the application declares WSUS support, so that the plan can create a software update.
function Assert-WsusSupport([string]$Application) {
    $found = @(Get-ChildItem -LiteralPath (Join-Path $AppFolder 'Definitions') -Filter *.json -File |
        ForEach-Object { try { Get-Content -LiteralPath $_.FullName -Raw | ConvertFrom-Json } catch { $null = $_ } } | Where-Object { $_.Application -match (Get-NamePattern $Application) })
    Require "one definition of $Application declares WSUS support" ($found.Count -eq 1 -and $found[0].WsusSupport -eq 'Yes') "$($found.Count) definition(s), WsusSupport='$(if ($found.Count -eq 1) { $found[0].WsusSupport })'"
}
function New-WsusOnlySettings([string]$Data, [int]$Port) {
    $settings = New-Settings $Data $true
    $settings.Systems = @{ ConfigMgr = $false; Intune = $false; Wsus = $true }
    $settings.Wsus = @{ ServerName = $WsusServer; PortNumber = $Port; UseSsl = $false }
    $settings
}
function Get-WsusPublished([string]$Segment) {
    @([regex]::Matches($Segment, '(published|already on the server) ([0-9a-fA-F]{8}(-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12});') | ForEach-Object { "$($_.Groups[2].Value) ($($_.Groups[1].Value))" } | Select-Object -Unique)
}

$steps['wsus-only'] = {
    $data = New-StepData 'wsus-only'
    Assert-WsusSupport $WsusApp
    Start-StepApp $data (New-WsusOnlySettings $data $WsusPort)
    $full = Select-OnlyApplication $WsusApp
    Invoke-CheckLatest $data $full
    $publish = Find-El (Main-Window) 'btnPublishAll' -Timeout 10
    Require 'Review publish is enabled' ($publish -and $publish.Current.IsEnabled) "help: $($publish.Current.HelpText)"

    # Back first: the review shows for WSUS alone, and Back writes nothing.
    $mark = Get-LogMark $data
    Click-Id 'btnPublishAll'
    Require 'the review opens for a publish to WSUS only' ([bool](Wait-El 'btnReviewBack' 120)) 'btnReviewBack'
    $good = Test-Review $full @('WSUS')
    Snap 'review-before-back'
    Check "the review lists exactly '$full' for WSUS" $good 'see the review above'
    Check 'the review of a WSUS publish has no comment box' (-not (Find-El $null 'txtReviewComment' -Timeout 1)) 'txtReviewComment is not there'
    Click-Id 'btnReviewBack' 5
    Start-Sleep -Seconds 8
    $seg = Get-LogSince $data $mark
    Show-Log $seg 'Publish|WSUS|Stage|ERROR'
    $wrote = $seg -match 'Publishing to WSUS|Publish to WSUS:' -or (Get-WsusPublished $seg).Count -gt 0
    Require 'Back writes nothing' ($seg -match 'Publish review: closed with Back\. Nothing was published\.' -and -not $wrote -and -not (Find-El $null 'btnResultsDone' -Timeout 2) -and -not (Find-El $null 'btnReviewConfirm' -Timeout 1)) 'log lines above'
    $count = Get-Text 'txtSelectionCount'
    Require 'exactly one application stays checked after Back' ($count -ceq '1 selected') "txtSelectionCount='$count'"

    $mark = Get-LogMark $data
    try { $ok = Invoke-GuardedPublish { Click-Id 'btnPublishAll' } $full @('WSUS') }
    finally { $record = Write-Record $data $mark $full $script:ReviewVersion }
    Check 'the log says that this run published the WSUS update' ($record.Wsus -match '\(published\)') "wsus '$($record.Wsus)'"
    Snap 'grid-after'
}

# True when something listens on the port.
function Test-Port([string]$Server, [int]$Port) {
    $client = New-Object System.Net.Sockets.TcpClient
    try { $task = $client.ConnectAsync($Server, $Port); try { return ($task.Wait(5000) -and $client.Connected) } catch { return $false } }
    finally { $client.Close() }
}
# Writes the WSUS port into every settings file of a data folder that names the wrong one: the global file and the file of the active site, which the app
# reads first. Only the number changes; the rest of each file stays byte for byte.
function Set-StepWsusPort([string]$Data, [int]$From, [int]$To) {
    $changed = @()
    foreach ($f in @(Get-ChildItem -LiteralPath $Data -Recurse -File -Filter 'settings.json')) {
        $text = [IO.File]::ReadAllText($f.FullName)
        $new = [regex]::Replace($text, '("PortNumber"\s*:\s*)' + $From + '(?!\d)', ('${1}' + $To))
        if ($new -cne $text) { [IO.File]::WriteAllText($f.FullName, $new, (New-Object System.Text.UTF8Encoding $false)); $changed += $f.FullName }
    }
    $changed
}

$steps['retry'] = {
    $data = New-StepData 'retry'
    Assert-WsusSupport $RetryApp
    Require 'the WSUS server answers on its port' (Test-Port $WsusServer $WsusPort) "$($WsusServer):$WsusPort"
    Require 'nothing listens on the wrong port' (-not (Test-Port $WsusServer $WsusBadPort)) "$($WsusServer):$WsusBadPort"
    Start-StepApp $data (New-WsusOnlySettings $data $WsusBadPort)
    $full = Select-OnlyApplication $RetryApp
    Invoke-CheckLatest $data $full

    $mark = Get-LogMark $data
    try {
        $failed = Invoke-GuardedPublish { Click-Id 'btnPublishAll' } $full @('WSUS') -Cell '^Failed' -KeepResults
        $seg = Get-LogSince $data $mark
        Show-Log $seg 'WSUS|Publish|ERROR'
        Require 'the publish to the wrong port fails and publishes nothing' ($failed -and (Get-WsusPublished $seg).Count -eq 0) 'results and log above'
        $open = {
            $row = @(Get-GridRows 'gridResultsMatrix') | Select-Object -First 1
            if (-not $row) { throw 'the results show no row' }
            Real-Click $row
            Send-ApdKeys '+{F10}'
            Start-Sleep -Seconds 1
        }
        & $open
        $cond = New-Object System.Windows.Automation.PropertyCondition ($script:AE::AutomationIdProperty), 'btnResultsRetry'
        $items = @(foreach ($top in @(Get-ApdWindows)) { $top.FindAll($script:TS::Descendants, $cond) })
        $names = @($items | ForEach-Object { $_.Current.Name })
        Require 'the menu of the result row offers one retry, for WSUS' ($items.Count -eq 1 -and $names[0] -ceq "Retry WSUS for $full" -and $items[0].Current.IsEnabled) "menu items: $($names -join ' ; ')"
        Send-ApdKeys '{ESC}'
        Start-Sleep -Seconds 1

        $changed = @(Set-StepWsusPort $data $WsusBadPort $WsusPort)
        Require 'the right port is in the settings files' ($changed.Count -ge 1) "changed: $($changed -join ' ; ')"
        $retryMark = Get-LogMark $data
        $ok = Invoke-GuardedPublish { & $open; Click-Id 'btnResultsRetry' 5 } $full @('WSUS') -Retry
        $seg = Get-LogSince $data $retryMark
        Show-Log $seg 'Retry|WSUS|ERROR'
        Check 'the retry publishes through the review for WSUS alone' ($ok -and $seg -match [regex]::Escape("Retry: WSUS for $full")) 'results and log above'
    }
    finally {
        # A failed check can leave the results window open; Done closes it and publishes nothing.
        $done = Find-El $null 'btnResultsDone' -Timeout 2
        if ($done) { Real-Click $done }
        $record = Write-Record $data $mark $full $script:ReviewVersion
    }
    Check 'the log says that this run published the WSUS update once' ($record.Wsus -match '\(published\)') "wsus '$($record.Wsus)'"
    Snap 'grid-after'
}

# Filters a list of the Deploy tab and selects its only row that has exactly one of the names.
function Select-DeployRow([string]$FilterId, [string]$GridId, [string]$Text, [string]$Pattern) {
    Set-ElText (Need-El $FilterId) $Text
    Start-Sleep -Seconds 3
    # The list of a site can still load when the filter is typed, so the row is waited for.
    $deadline = (Get-Date).AddSeconds(120)
    do {
        $rows = @(Get-GridRows $GridId 30 | Where-Object { (Get-RowCells $_) -match $Pattern })
        if ($rows.Count -ne 1) { Start-Sleep -Seconds 5 }
    } while ($rows.Count -ne 1 -and (Get-Date) -lt $deadline)
    if ($rows.Count -ne 1) { foreach ($r in @(Get-GridRows $GridId 30)) { Say "  row seen: $((Get-RowCells $r) -join ' | ')" } }
    Require "$GridId has exactly one row for '$Text'" ($rows.Count -eq 1) "$($rows.Count) row(s)"
    Say "  selected: $((Get-RowCells $rows[0]) -join ' | ')"
    Click-El $rows[0]
    Start-Sleep -Milliseconds 800
    $rows[0].GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Start-Sleep -Seconds 3
}
# Select Validate, then read the checks.
function Invoke-Validate {
    Invoke-El (Need-El 'btnValidate')
    Start-Sleep -Seconds 3
    $ended = Wait-Until { $m = Get-Text 'txtValidationMessage' 1; ($m -and $m -cne 'Running the checks.') -or (Get-Text 'txtFormMessage' 0.5) } 300 'Validate'
    foreach ($r in @(Read-Matrix 'dgChecks')) { Say "  check: $($r.Cells -join ' | ')" }
    Say "  validation='$(Get-Text 'txtValidationMessage' 1)' form='$(Get-Text 'txtFormMessage' 1)'"
    Say "  to review: $(Get-Text 'txtDeploymentReview')"
    $ended
}
# Select Deploy and return $true when the plan window opens. Nothing is created before its confirm button, which this script never selects.
function Open-DeployPlan {
    Invoke-El (Need-El 'btnDeploy')
    Start-Sleep -Seconds 3
    [bool](Wait-El 'btnChangePlanCancel' 90)
}

$steps['deployment-helper'] = {
    $data = New-StepData 'deployment-helper'
    Start-StepApp $data (New-Settings $data $false)
    Open-Page 'Deployment Helper'
    Start-Sleep -Seconds 12
    Select-DeployRow 'txtObjectFilter' 'dgObjects' $GridApp ('^' + [regex]::Escape($GridApp) + '( .*)?$')
    Select-DeployRow 'txtCollectionFilter' 'dgCollections' $Collection ('^' + [regex]::Escape($Collection) + '$')
    Require 'Validate ends' (Invoke-Validate) 'see the checks above'
    $message = Get-Text 'txtValidationMessage'
    $review = Get-Text 'txtDeploymentReview'
    Check 'Validate gives a result for the application and the empty collection' ($message -and $review -like "*$GridApp*" -and $review -like "*$Collection*" -and $review -match '\b0 members\b') "validation '$message'; review '$review'"
    Snap 'checks'
    $plan = Open-DeployPlan
    if (-not $plan -and $message -match 'did not pass') {
        # A new application has no content on a distribution point: the plan can distribute it first. The plan is only read.
        Say "  no plan while a check blocks; asking for a plan that distributes first. form='$(Get-Text 'txtFormMessage' 1)'"
        $groups = Need-El 'dgDpGroups'
        $groupBox = Get-Items $groups ([System.Windows.Automation.ControlType]::CheckBox) | Select-Object -First 1
        Require 'there is a distribution point group' ([bool]$groupBox) 'dgDpGroups'
        Set-Check $groupBox $true
        Set-Check (Need-El 'chkDistributeFirst') $true
        Start-Sleep -Seconds 2
        $null = Invoke-Validate
        $plan = Open-DeployPlan
    }
    Require 'the deploy plan opens' $plan "form='$(Get-Text 'txtFormMessage' 1)'"
    Start-Sleep -Seconds 2
    $summary = Get-Text 'txtChangePlanSummary'
    $notes = Find-El $null 'txtChangePlanNotes' -Timeout 2
    $notesText = if ($notes) { [string]$notes.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value } else { '' }
    $changes = @(Read-Matrix 'gridChangePlan' | ForEach-Object { $_.Cells -join ' | ' })
    Say "  plan summary: $summary"
    foreach ($c in $changes) { Say "  plan change: $c" }
    Say "  plan notes: $notesText"
    Snap 'plan'
    $all = "$summary $notesText $($changes -join ' ')"
    Check 'the plan names the application and the collection' ($all -like "*$GridApp*" -and $all -like "*$Collection*") 'see the plan above'
    Click-Id 'btnChangePlanCancel' 10
    Start-Sleep -Seconds 3
    Check 'the plan is closed without a deployment' (-not (Find-El $null 'btnChangePlanCancel' -Timeout 2)) 'Cancel was selected; the confirm button was never selected'
}

# ---------------- the run
try {
    # A run by the suite launcher would hand a site to the app: the check wants the app as a user starts it.
    foreach ($v in @(Get-ChildItem Env: | Where-Object { $_.Name -like 'APP_PACKAGER_*' })) { [Environment]::SetEnvironmentVariable($v.Name, $null) }
    $unknown = @($Only | Where-Object { $stepNames -notcontains $_ })
    if ($unknown) { throw "unknown step name(s) in -Only: $($unknown -join ', '). The names are: $($stepNames -join ', ')" }
    if ((Test-Path -LiteralPath $Run) -and @(Get-ChildItem -LiteralPath $Run -Force).Count -gt 0) { throw "-Run must be a new or empty folder: $Run" }
    $null = New-Item -ItemType Directory -Force $Run
    if (-not (Test-Path -LiteralPath $exe)) { throw "no app at $exe (give -AppFolder)" }
    $item = Get-Item -LiteralPath $exe
    Say "app: $exe, version $($item.VersionInfo.ProductVersion)"
    foreach ($name in $stepNames) {
        if ($Only.Count -and $Only -notcontains $name) { continue }
        $script:StepName = $name
        Say "---- step $name"
        try { & $steps[$name] }
        catch {
            $script:Fails++
            Say "FAIL $name stopped | $($_.Exception.Message)"
            Say "  at $($_.InvocationInfo.ScriptName):$($_.InvocationInfo.ScriptLineNumber)"
            try { Say "  windows: $(@(Get-WindowNames) -join ' | ')" } catch { }
            Snap 'failed'
        }
        finally { Stop-Apd }
    }
}
catch { $script:Fails++; Say "FAIL run | $($_.Exception.Message)" }
finally {
    Stop-Apd
    Say '---- removal record (the run removes nothing)'
    if ($script:Records.Count) { foreach ($r in $script:Records) { Say $r } } else { Say 'RECORD none: no publish was started' }
    Say "E2E-FAILS=$script:Fails"
}
exit 0
