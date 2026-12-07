<#
.SYNOPSIS
    The lab capture run of the windows and settings views of the core pages (decision D-21): the Catalog window, the Convert from ConfigMgr window, the Discovery
    settings and prompt, the CVE columns, the CVEs window and the CVE report. The real app is driven with UI Automation, one theme after the other.

.DESCRIPTION
    Run it in the interactive session of the lab user under the capture lock (Run-VisibleProbe.ps1 takes it), from the folder of the published app:
        Run-VisibleProbe.ps1 -Worktree <published folder with these scripts> -ProbeArgs "& .\Capture-CoreWindows.ps1 -Run C:\guide\apd-pending\core"
    The images are <Run>\images\<theme>\<id>.png. Nothing is written to the site: the checks read, Convert only previews, Discover only reads the site database.
    A step that fails says FAIL for its image and the run goes on. The lab needs internet access for Check Latest and for the CVE lookup.
    The first application of -Checked is the guide definition zzapd-firefox: the site must hold the application "ZZAPD Firefox" with version 140.0, and the
    application of -ConvertApplication (tools/guide-capture/lab-seed, part Core).
    The run leaves the browser of the CVE report open, and input to the app is refused while the browser is in front: run one theme at a time (-Themes).
#>
param(
    [Parameter(Mandatory)][string]$Run,
    [string[]]$Themes = @('Light', 'Dark'),
    [string]$AppFolder = $PSScriptRoot,
    [string[]]$Checked = @('ZZAPD Mozilla Firefox', 'Audacity'),
    [string]$FileShareRoot = '\\cm01.contoso.com\ContentShare$',
    [string]$ConvertApplication = 'ZZAPD Sample Viewer 1.0'
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'ApdUiDriver.ps1')
. (Join-Path $PSScriptRoot 'GuideLib.ps1')
Initialize-Run $Run
$exe = Join-Path $AppFolder 'ApplicationPackagerUI.exe'

function Real-Click($El) { Click-El $El; Start-Sleep -Milliseconds 800 }
function Status-Text($w) { Get-ApdStatusText $w }
function Wait-Idle($w, [int]$Seconds) {
    Start-Sleep 4
    $deadline = (Get-Date).AddSeconds($Seconds)
    while ((Get-Date) -lt $deadline -and (Test-ApdBusy $w)) { Start-Sleep 2 }
}
function Check-Row($w, [string]$Name) {
    Set-ElText (Find-El $w 'txtAppPackagerSearch') $Name
    Start-Sleep 2
    $grid = Find-El $w 'PackagerGrid'
    $box = Get-ApdRowBoxes $grid | Select-Object -First 1
    if (-not $box) { throw "The search '$Name' shows no row." }
    if ($box.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState -ne 'On') { Real-Click $box }
    Set-ElText (Find-El $w 'txtAppPackagerSearch') ''
    Start-Sleep 1
}

foreach ($theme in $Themes) {
    # The CVE images need the CVE columns, which a new install does not show.
    $columns = @('Vendor', 'ConfigMgr version', 'Latest version', 'Status', 'CVE check', 'CVEs', 'Max CVSS', 'KEV', 'In latest', 'Newest CVE')
    $data = Start-RunApp $exe $theme @{ PackagesShownColumns = $columns; PackagesHiddenColumns = @(); FileShareRoot = $FileShareRoot; Systems = @{ ConfigMgr = $true; Intune = $false; Wsus = $true }; Wsus = @{ ServerName = 'cm01.contoso.com'; PortNumber = 8530 } } @() @('zzapd-firefox')
    try {
        $w = Main-Window
        # ---- The Catalog window with its vendor groups expanded
        Step 'core-catalog' {
            $null = Click-Nav 'App Packager'; Start-Sleep 4
            Real-Click (Need-El 'btnCatalog')
            $null = Need-El 'txtCatalogTitle'
            Start-Sleep 2
            # Expand the vendor groups at the top of the list: every group that has the expand pattern.
            $list = Need-El 'lstCatalogVendors'
            $n = 0
            foreach ($e in $list.FindAll($script:TS::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) {
                if ($n -ge 6) { break }
                $p = $null
                if ($e.TryGetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern, [ref]$p) -and $p.Current.ExpandCollapseState -eq 'Collapsed') { $p.Expand(); $n++; Start-Sleep -Milliseconds 400 }
            }
            "expanded groups: $n"
            Start-Sleep 2
            Shot 'core-catalog'
            Real-Click (Need-El 'btnCatalogClose')
        }
        # ---- The Convert from ConfigMgr window after a preview
        Step 'core-convert-window' {
            $null = Click-Nav 'App Packager'; Start-Sleep 3
            Open-ApdMenuItem (Main-Window) 'btnAddOrImport' 'miConvertFromCm'
            $name = Need-El 'txtCmApplicationName'
            Set-ElText $name $ConvertApplication
            Invoke-El (Need-El 'btnConvertPreview')
            $deadline = (Get-Date).AddSeconds(90)
            do { Start-Sleep 2; $s = (Need-El 'txtConvertStatus').Current.Name } while ((Get-Date) -lt $deadline -and $s -notmatch 'Preview:|rror|not found|No application')
            "convert status: $s"
            Shot 'core-convert-window'
            Real-Click (Need-El 'btnConvertClose')
        }
        # ---- Settings: the Discovery fields, then the Discover prompt
        Step 'core-discover-settings' {
            $null = Click-Nav 'Settings'; Start-Sleep 4
            Real-Click (Need-El 'nav_configmgr')
            Start-Sleep 2
            $null = Scroll-ToId 'txtDiscoverySqlServer'
            Start-Sleep 2
            Shot 'core-discover-settings'
        }
        Step 'core-discover-prompt' {
            Real-Click (Need-El 'btnDiscoverAll')
            $prompt = Wait-El 'txtDiscoverPrompt' 120
            if (-not $prompt) { throw "no prompt: $(Get-ApdStatusText (Main-Window))" }
            Start-Sleep 2
            "prompt: $($prompt.Current.Name)"
            Shot 'core-discover-prompt'
            Real-Click (Need-El 'btnNotNow')
        }
        # ---- App Packager: the checks, the CVE columns, the CVEs window and the CVE report
        Step 'core-packages-cve-columns' {
            $null = Click-Nav 'App Packager'; Start-Sleep 4
            $w = Main-Window
            foreach ($name in $Checked) { Check-Row $w $name }
            Invoke-ApdButton $w 'btnCheckLatest'
            Wait-Idle $w 240
            Invoke-ApdButton $w 'btnCheckConfigMgr'
            Wait-Idle $w 240
            Invoke-ApdButton $w 'btnCheckCves'
            Wait-Idle $w 600
            "status after Check CVEs: $(Status-Text $w)"
            # The CVE columns are at the right of the grid and show without scrolling at 1920 px; the search shows the row of the application that has CVEs.
            Set-ElText (Need-El 'txtAppPackagerSearch') $Checked[0]
            Start-Sleep 3
            Shot 'core-packages-cve-columns'
        }
        Step 'core-cve-window' {
            $cells = @((Main-Window).FindAll($script:TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition ($script:AE::AutomationIdProperty), 'btnCveCell')) | Where-Object { -not $_.Current.IsOffscreen -and $_.Current.Name -cmatch '^CVEs of .+: [1-9]\d* found$' })
            if (-not $cells) { throw 'no row with CVEs on screen' }
            Real-Click $cells[0]
            $null = Need-El 'txtCveTitle' 30
            Start-Sleep 3
            Shot 'core-cve-window'
        }
        Step 'core-cve-report-html' {
            # Export report writes the report of the application and opens the HTML page in the default browser.
            Real-Click (Need-El 'btnCveExport')
            Start-Sleep 12
            # The Edge address bar shows the path of the report, which has the SID of the signed-in account in the Reports folder. The picture starts under the
            # address bar (the top 84 px of the work area: the tabs and the address bar), so the path is not in it. The UI Automation scan covers the app only.
            $screen = Get-ApdScreen
            Shot 'core-cve-report-html' @([int]$screen.X, ([int]$screen.Y + 84), [int]$screen.Width, ([int]$screen.Height - 84))
            # The browser is left as it is: it can hold windows of the person who is signed in. The CVEs window closes through its button element,
            # which sends no input.
            $c = Find-El $null 'btnCveClose' -Timeout 3
            if ($c) { Invoke-El $c; Start-Sleep 2 }
        }
    }
    finally { Stop-Apd }
}
