<#
.SYNOPSIS
    The lab capture run of the App Packager page states (decision D-21, queue rows Q-20a and Q-65c): drives the real app on the lab client with UI Automation, one theme
    after the other, and saves the guide images of the toolbar with its current buttons (grid after the checks, Select Update Available, disabled publish button and its
    tooltip, Configure dialog, Application Already Exists dialog, Operation history window).

.DESCRIPTION
    Run it in the interactive session of the lab user under the capture lock (Run-VisibleProbe.ps1 takes it), from the folder of the published app:
        Run-VisibleProbe.ps1 -Worktree <published folder with these scripts> -ProbeArgs "& .\Capture-PackagesPage.ps1 -Run C:\guide\runs\apd-<timestamp>"
    The images are <Run>\images\<theme>\<id>.png (the work area, 1920 x 1032). Every file lives inside the run folder; the settings of the lab user stay as they are.
    A step that fails says FAIL for its image and the run goes on. Nothing is published: the dialogs are closed with Cancel, and the Stage of the run goes to the
    staging folder of the run.
#>
param(
    [Parameter(Mandatory)][string]$Run,
    [string[]]$Themes = @('Light', 'Dark'),
    [string]$AppFolder = $PSScriptRoot,
    [string[]]$Checked = @('7-Zip', 'Audacity', 'CMTrace Open', '.NET 8 Desktop Runtime', 'Adobe Acrobat', 'AIMP'),
    [string]$FileShareRoot = '\\cm01.contoso.com\ContentShare$'
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'ApdUiDriver.ps1')
# This script starts the app or its command line: it runs on a lab machine only.
Assert-LabMachine
$exe = Join-Path $AppFolder 'ApplicationPackagerUI.exe'
$cli = Join-Path $AppFolder 'AppPackagerBuild.exe'

function Shot([string]$Theme, [string]$Id) {
    Save-Shot (Join-Path $Run (Join-Path 'images' (Join-Path $Theme.ToLower() ($Id + '.png')))) -MaskFooter
    "OK $Theme $Id"
}
function Main-Window { Get-ApdWindows | Where-Object { $_.Current.Name -match 'App Packager' } | Select-Object -First 1 }
function Real-Click($El) { Click-El $El; Start-Sleep -Milliseconds 800 }
function Status-Text($w) { Get-ApdStatusText $w }
function Wait-Idle($w, [int]$Seconds) {
    Start-Sleep 4
    $deadline = (Get-Date).AddSeconds($Seconds)
    while ((Get-Date) -lt $deadline -and (Test-ApdBusy $w)) { Start-Sleep 2 }
}
function Step([string]$Theme, [string]$Id, [scriptblock]$Body) {
    try { & $Body } catch { "FAIL $Theme ${Id}: $($_.Exception.Message)" }
}

foreach ($theme in $Themes) {
    $data = Join-Path $Run "data-$theme"
    if (Test-ApdProfileData) { Reset-ApdProfileData }
    $staging = Join-Path (Get-ApdUserRoot $data) 'Staging'
    New-Item -ItemType Directory -Force $staging | Out-Null
    & icacls $staging /inheritance:r /grant:r "${env:USERNAME}:(OI)(CI)F" '*S-1-5-32-544:(OI)(CI)F' '*S-1-5-18:(OI)(CI)F' | Out-Null
    # One stage of 7-Zip with the command-line build gives the Operation history window an operation to show.
    $ErrorActionPreference = 'Continue'
    $out = & $cli --application '7zip' --stage --data-root $data --download-root $staging 2>&1 | Out-String
    "stage 7-Zip ($theme): exit $LASTEXITCODE"
    $ErrorActionPreference = 'Stop'

    $settings = @{ FileShareRoot = $FileShareRoot; DownloadRoot = $staging; Systems = @{ ConfigMgr = $true; Intune = $false; Wsus = $true } }
    $null = Start-Apd $exe $data $theme $settings
    try {
        $w = Main-Window
        $w.SetFocus()
        Step $theme 'checks' {
            foreach ($name in $Checked) {
                Set-ElText (Find-El $w 'txtAppPackagerSearch') $name
                Start-Sleep 2
                $grid = Find-El $w 'PackagerGrid'
                $box = Get-ApdRowBoxes $grid | Select-Object -First 1
                if ($box -and $box.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState -ne 'On') { Real-Click $box }
            }
            Set-ElText (Find-El $w 'txtAppPackagerSearch') ''
            Start-Sleep 1
            Invoke-ApdButton $w 'btnCheckLatest'
            Wait-Idle $w 240
            Invoke-ApdButton $w 'btnCheckConfigMgr'
            Wait-Idle $w 240
            "status: $(Status-Text $w)"
        }
        Step $theme 'core-packages-list' {
            Move-MouseAway
            Shot $theme 'core-packages-list'
            Shot $theme 'packages'
        }
        Step $theme 'core-packages-select-update' {
            Real-Click (Find-El $w 'btnSelectUpdates' -Timeout 5)
            # The row with the update is below the visible rows: scroll the grid with the wheel until the row is on screen.
            [System.Windows.Forms.Cursor]::Position = New-Object System.Drawing.Point 1000, 500
            for ($i = 0; $i -lt 40; $i++) {
                $row = Find-El (Find-El $w 'PackagerGrid') -Name 'Audacity' -Timeout 1
                if ($row -and -not $row.Current.IsOffscreen -and $row.Current.BoundingRectangle.Y -lt 600) { break }
                Send-ApdWheel ([uint32]4294967176); Start-Sleep -Milliseconds 300
            }
            Move-MouseAway
            Shot $theme 'core-packages-select-update'
        }
        Step $theme 'core-packages-export-check-results' {
            # The Check ConfigMgr run of the 'checks' step wrote the result file in the data folder of the run; the button below the grid is enabled.
            # The file is in the results folder of the site (or in the single-site folder), so it is searched in the data folder of the run.
            $resultFile = [string](Get-ChildItem -LiteralPath @($data, (Get-ApdUserRoot $data), (Get-ApdSiteRoot $data) | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -Unique) -Recurse -File -Filter 'CheckConfigMgrResult.csv' | Sort-Object LastWriteTime -Descending | Select-Object -First 1).FullName
            if (-not $resultFile) { throw "no CheckConfigMgrResult.csv below $data or the profile folders" }
            "result file: $((Get-Content -LiteralPath $resultFile | Measure-Object).Count) lines"
            Get-Content -LiteralPath $resultFile -TotalCount 4
            Click-El (Find-El $w 'btnMore' -Timeout 5)
            Start-Sleep -Milliseconds 600
            $b = Find-El $null 'miExportCheckResults' -Timeout 5
            if (-not $b -or -not $b.Current.IsEnabled) { throw 'Export Check Results is missing or disabled' }
            Move-MouseAway
            Shot $theme 'core-packages-export-check-results'
            Send-ApdKeys '{ESC}'
        }
        Step $theme 'core-packages-buttons-disabled' {
            # WSUS is in use and has no server in this run, so Publish All is disabled and its tooltip names the reason.
            $b = Find-El $w 'btnPublishAll'
            [System.Windows.Forms.Cursor]::Position = Get-ElCenter $b
            Start-Sleep -Milliseconds 400
            $r = $b.Current.BoundingRectangle
            [System.Windows.Forms.Cursor]::Position = New-Object System.Drawing.Point ([int]($r.Right - 3)), ([int]($r.Top + 3))
            Start-Sleep -Seconds 2
            Shot $theme 'core-packages-buttons-disabled'
            Move-MouseAway
        }
        Step $theme 'core-packages-operation-history' {
            # The menu item is enabled only with a selected row: select the 7-Zip row (it has the operation of the command-line stage).
            Set-ElText (Find-El $w 'txtAppPackagerSearch') '7-Zip'
            Start-Sleep 2
            $cell = Find-El (Find-El $w 'PackagerGrid') -Name '7-Zip' -Timeout 8
            if (-not $cell) { throw 'The grid has no row 7-Zip.' }
            Real-Click $cell
            Set-ElText (Find-El $w 'txtAppPackagerSearch') ''
            Start-Sleep 1
            # The window is not in the UI Automation tree of the app, so the shot is cut at its place: the window opens centered over the page of the work area.
            Open-ApdMenuItem $w 'btnMore' 'miOperationHistory'
            Start-Sleep 4
            Move-MouseAway
            Save-Shot (Join-Path $Run (Join-Path 'images' (Join-Path $theme.ToLower() 'core-packages-operation-history.png'))) -Rect @(370, 136, 1181, 760)
            "OK $theme core-packages-operation-history"
            if (-not (Close-ApdWindow 'Operation History*')) { Send-ApdCloseKey 'Operation History*' }
            Start-Sleep 2
        }
        Step $theme 'core-packages-review-dialog' {
            # MariaDB Server is a definition that sets ReviewBeforeStage: Stage shows the Configure dialog. Cancel skips the application.
            Clear-ApdSelection $w
            Set-ElText (Find-El $w 'txtAppPackagerSearch') 'MariaDB Server'
            Start-Sleep 2
            $box = Get-ApdRowBoxes (Find-El $w 'PackagerGrid') | Select-Object -First 1
            Real-Click $box
            Set-ElText (Find-El $w 'txtAppPackagerSearch') ''
            Start-Sleep 1
            Real-Click (Find-El $w 'btnStage' -Timeout 5)
            Start-Sleep 8
            Move-MouseAway
            Shot $theme 'core-packages-review-dialog'
            # The Configure dialog is a dialog inside the main window: its Cancel button has the id CloseButton (Alt+F4 would close the app).
            $cancel = Find-El $w 'CloseButton' -Timeout 5
            if ($cancel) { Real-Click $cancel; Start-Sleep 3 } else { 'No Cancel button of the Configure dialog: the run ends the app.' }
            if (Test-ApdBusy $w) { Real-Click (Find-El $w 'btnCancelOperation'); Start-Sleep 3 }
            Start-Sleep 3
        }
    }
    finally { Stop-Apd }
}
