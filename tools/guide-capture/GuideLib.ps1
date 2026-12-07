<#
.SYNOPSIS
    Helpers that the guide capture scripts share (decision D-21): a run with one theme, the shot of the work area under a guide image id, a combo box choice,
    a wait for an element and a dump of the elements for a step that fails.

.DESCRIPTION
    Dot-source it after ApdUiDriver.ps1:
        . (Join-Path $PSScriptRoot 'ApdUiDriver.ps1'); . (Join-Path $PSScriptRoot 'GuideLib.ps1')
    The images are <Run>\images\<theme>\<id>.png (the work area, 1920 x 1032). Every file of a run lives in the run folder.
#>
$script:GuideRun = $null
# The steps that a run leaves out (-Skip of a capture script).
$script:SkipSteps = @()
$script:GuideTheme = 'Light'
$script:Sid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value

function Initialize-Run([string]$Run) {
    $script:GuideRun = $Run
    New-Item -ItemType Directory -Force $Run | Out-Null
}

# The folder that the run uses as the staging folder of a theme: only the user, the administrators and the system can write to it (the staging guard asks for it).
function New-RunStaging([string]$DataRoot) {
    # In the profile mode (GUIDE_PROFILE_DATA=1, see ApdUiDriver.ps1) a run starts with no data in the folders of the profile, and the staging folder is a folder of the profile.
    if (Test-ApdProfileData) { Reset-ApdProfileData }
    $staging = Join-Path (Get-ApdUserRoot $DataRoot) 'Staging'
    New-Item -ItemType Directory -Force $staging | Out-Null
    & icacls $staging /inheritance:r /grant:r "${env:USERNAME}:(OI)(CI)F" '*S-1-5-32-544:(OI)(CI)F' '*S-1-5-18:(OI)(CI)F' | Out-Null
    $staging
}

# A lab site can hold objects that no image may show. The environment variable GUIDE_DENY_NAMES holds a pattern of their names: when an element on
# screen matches it, no image is saved. UI Automation does not list every drawn text, so the images of such a run are read again before they are used.
function Test-DeniedNameShows {
    if (-not $env:GUIDE_DENY_NAMES) { return $false }
    $windows = @(Get-ApdWindows)
    # Without a window of the app the screen cannot be read, so nothing is saved.
    if (-not $windows) { return $true }
    foreach ($w in $windows) {
        foreach ($e in $w.FindAll($script:TS::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) {
            try {
                if ($e.Current.IsOffscreen) { continue }
                if ($e.Current.Name -match $env:GUIDE_DENY_NAMES -or (Get-ElValue $e) -match $env:GUIDE_DENY_NAMES) { return $true }
            } catch [System.Windows.Automation.ElementNotAvailableException] { }
        }
    }
    $false
}

# A line that carries text of the screen or of an error: it is not written when it holds a name that GUIDE_DENY_NAMES matches.
function Hide-DeniedName([string]$Line) {
    if ($env:GUIDE_DENY_NAMES -and $Line -match $env:GUIDE_DENY_NAMES) { return '(a line with a name that GUIDE_DENY_NAMES holds is not written)' }
    $Line
}

# Saves the work area as <Run>\images\<theme>\<id>.png.
function Shot([string]$Id, [int[]]$Rect, [string[]]$ConsoleTexts) {
    Move-MouseAway
    if (Test-DeniedNameShows) { throw 'A name that GUIDE_DENY_NAMES holds is on screen. No image is saved.' }
    $path = Join-Path $script:GuideRun (Join-Path 'images' (Join-Path $script:GuideTheme.ToLower() ($Id + '.png')))
    if ($ConsoleTexts) { Save-Shot $path $Rect -ConsoleTexts $ConsoleTexts }
    elseif ($Rect) { Save-Shot $path $Rect } else { Save-Shot $path }
    "OK $($script:GuideTheme) $Id"
}

# Runs one step. A step that fails writes FAIL with the reason and the elements that the screen holds, and the run goes on.
function Step([string]$Id, [scriptblock]$Body) {
    if ($script:SkipSteps -contains $Id) { "SKIPPED $($script:GuideTheme) $Id"; return }
    try { & $Body }
    catch {
        "FAIL $($script:GuideTheme) ${Id}: $(Hide-DeniedName $_.Exception.Message)"
        # With GUIDE_DENY_NAMES the screen of a failed step is not saved and no line that matches is written.
        if (-not $env:GUIDE_DENY_NAMES) { try { Move-MouseAway; Save-Shot (Join-Path $script:GuideRun (Join-Path 'fail' ($script:GuideTheme.ToLower() + '-' + $Id + '.png'))) } catch { } }
        try { foreach ($w in (Get-ApdWindows)) { Hide-DeniedName ('  WINDOW ' + $w.Current.Name); Get-ElList $w 60 | Where-Object { -not $env:GUIDE_DENY_NAMES -or $_ -notmatch $env:GUIDE_DENY_NAMES } | ForEach-Object { '    ' + $_ } } } catch { }
        try { Close-OtherWindows } catch { }
    }
}

function Main-Window { Get-ApdWindows | Where-Object { $_.Current.Name -match 'App Packager' } | Select-Object -First 1 }

# The element with this automation id; throws when it does not show in time.
function Need-El([string]$Id, [double]$Timeout = 15) {
    $e = Find-El $null $Id -Timeout $Timeout
    if (-not $e) { throw "no element with the id $Id" }
    $e
}

function Need-Name([string]$Name, [string]$ControlType, [double]$Timeout = 15) {
    $e = if ($ControlType) { Find-El $null -Name $Name -ControlType $ControlType -Timeout $Timeout } else { Find-El $null -Name $Name -Timeout $Timeout }
    if (-not $e) { throw "no element named $Name" }
    $e
}

# Waits until the element shows (and is enabled when -Enabled); returns it or $null.
function Wait-El([string]$Id, [double]$Seconds = 60, [switch]$Enabled) {
    $deadline = (Get-Date).AddSeconds($Seconds)
    do {
        $e = Find-El $null $Id -Timeout 1
        if ($e -and -not $e.Current.IsOffscreen -and (-not $Enabled -or $e.Current.IsEnabled)) { return $e }
        Start-Sleep -Milliseconds 700
    } while ((Get-Date) -lt $deadline)
    $null
}

# Waits until the element is gone.
function Wait-Gone([string]$Id, [double]$Seconds = 60) {
    $deadline = (Get-Date).AddSeconds($Seconds)
    while ((Get-Date) -lt $deadline) {
        $e = Find-El $null $Id -Timeout 1
        if (-not $e -or $e.Current.IsOffscreen) { return $true }
        Start-Sleep -Milliseconds 700
    }
    $false
}

# The text of a box (its value), or the name of an element that has no value.
function Get-ElValue($El) {
    $p = $null
    if ($El.TryGetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern, [ref]$p)) { return [string]$p.Current.Value }
    [string]$El.Current.Name
}

# The rows (data items) of a grid that are on screen; call it as @(Get-VisibleRows <id>).
function Get-VisibleRows([string]$GridId) {
    $grid = Find-El $null $GridId -Timeout 3
    if (-not $grid) { return }
    $isRow = New-Object System.Windows.Automation.PropertyCondition ($script:AE::ControlTypeProperty), ([System.Windows.Automation.ControlType]::DataItem)
    $grid.FindAll($script:TS::Descendants, $isRow) | Where-Object { -not $_.Current.IsOffscreen -and -not $_.Current.BoundingRectangle.IsEmpty }
}

# Waits until -Test is true; throws with -What when it does not become true. An image is saved only after the state that its text describes.
function Wait-State([scriptblock]$Test, [int]$Seconds, [string]$What) {
    $deadline = (Get-Date).AddSeconds($Seconds)
    do {
        if (& $Test) { return }
        Start-Sleep -Milliseconds 800
    } while ((Get-Date) -lt $deadline)
    throw "The page does not show this state: $What. No image is saved."
}

# Picks the entry of a combo box whose text matches the pattern (-like).
function Select-Combo($Combo, [string]$Like) {
    $Combo.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    Start-Sleep -Milliseconds 800
    $cond = New-Object System.Windows.Automation.PropertyCondition ($script:AE::ControlTypeProperty), ([System.Windows.Automation.ControlType]::ListItem)
    $item = $null
    $seen = New-Object System.Collections.Generic.List[string]
    foreach ($root in @($Combo) + @(Get-ApdWindows)) {
        foreach ($i in $root.FindAll($script:TS::Descendants, $cond)) {
            $names = @($i.Current.Name) + @($i.FindAll($script:TS::Descendants, [System.Windows.Automation.Condition]::TrueCondition) | ForEach-Object { $_.Current.Name })
            $seen.Add([string]$i.Current.Name)
            if ($names | Where-Object { $_ -like $Like }) { $item = $i; break }
        }
        if ($item) { break }
    }
    if (-not $item) { $Combo.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Collapse(); throw "no combo entry like $Like; the list items: $(@($seen | Select-Object -Unique) -join ' | ')" }
    $item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Start-Sleep -Milliseconds 800
    # The list stays open after Select: close it, or the next click only closes the list.
    try { $Combo.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Collapse() } catch { }
    Start-Sleep -Milliseconds 500
}

function Set-Check($El, [bool]$On) {
    $t = $El.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
    if (($t.Current.ToggleState -eq 'On') -ne $On) { $t.Toggle(); Start-Sleep -Milliseconds 500 }
}

# Types a path into the common file dialog that is open and confirms it.
function Send-DialogPath([string]$Path) {
    Start-Sleep -Seconds 2
    Send-ApdKeys ($Path.Replace('+', '{+}').Replace('^', '{^}').Replace('%', '{%}').Replace('~', '{~}') + '{ENTER}')
    Start-Sleep -Seconds 2
}

# Copies user definitions of the folder definitions (beside this script) into the data folder of a run, before the app starts. The definitions are the
# ZZAPD applications of the guide captures: each one is a copy of a shipped definition under a ZZAPD name, so everything that a run publishes carries that name.
function Install-GuideDefinition([string]$DataRoot, [string[]]$Names) {
    $target = Join-Path (Get-ApdUserRoot $DataRoot) 'Workbench\definitions'
    New-Item -ItemType Directory -Force $target | Out-Null
    foreach ($name in $Names) {
        $source = Join-Path $PSScriptRoot "definitions\$name.json"
        if (-not (Test-Path -LiteralPath $source)) { throw "There is no guide definition $source." }
        Copy-Item -LiteralPath $source -Destination $target -Force
    }
}

# The rows of the open change plan as objects with Action, Object and Detail. A cell of a row is a Custom element with no column in its name (read from the
# live window), so a cell belongs to the column whose header starts at the same horizontal position. As a second proof the name of a row is its action and
# its object, and both must agree with the cells. The grid shows only the rows on screen, so it is read at every scroll position. Throws when a header or
# a cell cannot be read, or when the number of rows read differs from the number that the summary of the plan states.
function Get-ChangePlanRows {
    $grid = Need-El 'gridChangePlan' 30
    $rows = [ordered]@{}
    $ofType = { param($Type) New-Object System.Windows.Automation.PropertyCondition ($script:AE::ControlTypeProperty), $Type }
    $isRow = & $ofType ([System.Windows.Automation.ControlType]::DataItem)
    $isHeader = & $ofType ([System.Windows.Automation.ControlType]::HeaderItem)
    $isCell = & $ofType ([System.Windows.Automation.ControlType]::Custom)
    $isText = & $ofType ([System.Windows.Automation.ControlType]::Text)
    $scroll = $null
    $canScroll = $grid.TryGetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern, [ref]$scroll) -and $scroll.Current.VerticallyScrollable
    $positions = if ($canScroll) { @(0..20 | ForEach-Object { $_ * 5 }) } else { @(-1) }
    foreach ($position in $positions) {
        if ($position -ge 0) { $scroll.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, $position); Start-Sleep -Milliseconds 250 }
        $left = @{}
        foreach ($header in $grid.FindAll($script:TS::Descendants, $isHeader)) {
            $title = [string]$header.Current.Name
            if ($title -cnotin 'Action', 'Object', 'Detail') { continue }
            if ($left.ContainsKey($title)) { throw "The change plan shows the column header '$title' twice. Nothing was confirmed." }
            $left[$title] = [double]$header.Current.BoundingRectangle.X
        }
        if (-not $left.ContainsKey('Action') -or -not $left.ContainsKey('Object')) { throw 'The change plan shows no Action and Object column header. Nothing was confirmed.' }
        foreach ($row in $grid.FindAll($script:TS::Children, $isRow)) {
            if ($row.Current.IsOffscreen) { continue }
            $cells = @($row.FindAll($script:TS::Descendants, $isCell))
            $values = @{}
            foreach ($title in @($left.Keys)) {
                $under = @($cells | Where-Object { [Math]::Abs($_.Current.BoundingRectangle.X - $left[$title]) -lt 4 })
                if ($under.Count -ne 1) { continue }
                $values[$title] = (@($under[0].FindAll($script:TS::Descendants, $isText) | ForEach-Object { [string]$_.Current.Name }) -join ' ').Trim()
            }
            $name = [string]$row.Current.Name
            if (-not $values['Action'] -or -not $values['Object']) { throw "A row of the change plan has no readable Action or Object cell (row '$name'). Nothing was confirmed." }
            if ($name -cne "$($values['Action']) $($values['Object'])") { throw "The cells of a plan row read '$($values['Action'])' and '$($values['Object'])', and the row is named '$name'. Nothing was confirmed." }
            $rows["$name`n$($values['Detail'])"] = [pscustomobject]@{ Action = $values['Action']; Object = $values['Object']; Detail = [string]$values['Detail'] }
        }
    }
    if ($canScroll) { $scroll.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, 0) }
    $summary = [string](Need-El 'txtChangePlanSummary' 10).Current.Name
    if ($summary -notmatch '^\s*(\d[\d,]*) change') { throw "The summary of the change plan states no number of changes: '$summary'. Nothing was confirmed." }
    $stated = [int]($Matches[1] -replace ',', '')
    if ($rows.Count -eq 0 -or $rows.Count -ne $stated) { throw "The plan states $stated change(s) and the run read $($rows.Count) row(s). Nothing was confirmed." }
    @($rows.Values)
}

# Before a confirmation: every row of the plan matches one of the rules on both its action and its object, and its object does not match -Never. A rule is
# @{ Action = '<the exact action>'; Object = '<an anchored pattern>' }; with Count = <n> the plan must hold exactly n rows of that rule. Writes one line
# for each row that passed.
function Assert-ChangePlanRows([hashtable[]]$Rules, [string]$Never) {
    if (-not $Rules) { throw 'No rule is given for the rows of the plan. Nothing was confirmed.' }
    $rows = @(Get-ChangePlanRows)
    $hits = @(0) * $Rules.Count
    foreach ($row in $rows) {
        $match = -1
        for ($i = 0; $i -lt $Rules.Count; $i++) { if ($row.Action -ceq $Rules[$i].Action -and $row.Object -match $Rules[$i].Object) { $match = $i; break } }
        if ($match -lt 0) { throw "A row of the plan is not a change of this run: action '$($row.Action)', object '$($row.Object)'. Nothing was confirmed." }
        if ($Never -and $row.Object -match $Never) { throw "The object of a plan row matches '$Never': $($row.Object). Nothing was confirmed." }
        $hits[$match]++
    }
    for ($i = 0; $i -lt $Rules.Count; $i++) {
        if ($Rules[$i].ContainsKey('Count') -and $hits[$i] -ne $Rules[$i].Count) { throw "The plan holds $($hits[$i]) row(s) with the action '$($Rules[$i].Action)', not $($Rules[$i].Count). Nothing was confirmed." }
    }
    $rows | ForEach-Object { "plan row checked: $($_.Action) | $($_.Object)" }
}

# Starts the app for a theme with the settings of the run; returns the data root.
function Start-RunApp([string]$Exe, [string]$Theme, [hashtable]$Settings = @{}, [string[]]$Arguments = @(), [string[]]$Definitions = @()) {
    $script:GuideTheme = $Theme
    $data = Join-Path $script:GuideRun "data-$Theme"
    Remove-Item $data -Recurse -Force -ErrorAction SilentlyContinue
    $staging = New-RunStaging $data
    # The audit log of the Deployment Helper goes to a folder of the run. The paths of the other data folders come from the profile mode (ApdUiDriver.ps1,
    # GUIDE_PROFILE_DATA), and Save-Shot refuses an image when a text on the screen holds a SID.
    $all = @{ DownloadRoot = $staging; DeploymentHelper = @{ AuditLogPath = (Join-Path $script:GuideRun "audit-$Theme\deployment-audit.jsonl") } }
    foreach ($k in $Settings.Keys) { $all[$k] = $Settings[$k] }
    if ($Definitions) { Install-GuideDefinition $data $Definitions }
    $null = Start-Apd $Exe $data $Theme $all $Arguments
    (Main-Window).SetFocus()
    $data
}

# Scrolls the page with the mouse wheel until the element with this automation id is in the visible part of the window (between the header and the footer).
function Scroll-ToId([string]$Id, [int]$X = 1000, [int]$Y = 600, [int]$Max = 40) {
    [System.Windows.Forms.Cursor]::Position = New-Object System.Drawing.Point $X, $Y
    for ($i = 0; $i -lt $Max; $i++) {
        $e = Find-El $null $Id -Timeout 1
        if ($e) {
            $r = $e.Current.BoundingRectangle
            if (-not $e.Current.IsOffscreen -and $r.Y -gt 180 -and ($r.Y + $r.Height) -lt 900) { return $e }
        }
        Send-ApdWheel ([uint32]4294967176); Start-Sleep -Milliseconds 400
    }
    throw "the element $Id did not come into view"
}

# Closes every window of the app except the main window (a dialog that a failed step left open).
function Close-OtherWindows {
    # The dialogs of the app are owned windows: UI Automation lists them below the main window, not at the top. Close the innermost first.
    $isWindow = New-Object System.Windows.Automation.PropertyCondition ($script:AE::ControlTypeProperty), ([System.Windows.Automation.ControlType]::Window)
    foreach ($top in @(Get-ApdWindows)) {
        $nested = @($top.FindAll($script:TS::Descendants, $isWindow))
        [array]::Reverse($nested)
        foreach ($n in $nested) {
            $p = $null
            if ($n.TryGetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern, [ref]$p)) { try { $p.Close() } catch { } }
            Start-Sleep -Milliseconds 700
        }
    }
    foreach ($w in @(Get-ApdWindows)) {
        if ($w.Current.Name -eq 'App Packager Desktop') { continue }
        $p = $null
        if ($w.TryGetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern, [ref]$p)) { try { $p.Close() } catch { } }
    }
    Start-Sleep 2
}

# Selects the row of a grid or a list whose text matches (-like): the first visible element below the scope with the name, then the row (data item) that holds it. The row is selected
# with the selection pattern and clicked; a click alone loses the selection when the page reloads the list. Returns the element.
function Pick-Row([string]$ScopeId, [string]$Like, [double]$Timeout = 20) {
    $scope = Need-El $ScopeId
    $walker = [System.Windows.Automation.TreeWalker]::RawViewWalker
    $deadline = (Get-Date).AddSeconds($Timeout)
    do {
        foreach ($e in $scope.FindAll($script:TS::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) {
            if ($e.Current.Name -like $Like -and -not $e.Current.IsOffscreen -and -not $e.Current.BoundingRectangle.IsEmpty -and $e.Current.AutomationId -ne $ScopeId) {
                $row = $e
                for ($p = $e; $p -and -not [System.Windows.Automation.Automation]::Compare($p, $scope); $p = $walker.GetParent($p)) {
                    if ($p.Current.ControlType -eq [System.Windows.Automation.ControlType]::DataItem -or $p.Current.ControlType -eq [System.Windows.Automation.ControlType]::ListItem) { $row = $p; break }
                }
                Click-El $row; Start-Sleep -Milliseconds 800
                $sp = $null
                if ($row.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$sp)) { try { $sp.Select() } catch { } }
                Start-Sleep -Milliseconds 800
                return $row
            }
        }
        Start-Sleep 1
    } while ((Get-Date) -lt $deadline)
    throw "no row like '$Like' in $ScopeId"
}

# Selects the n-th visible row (data item) of a grid; throws when the grid has no such row.
function Pick-First([string]$ScopeId, [int]$Index = 0, [double]$Timeout = 20) {
    $scope = Need-El $ScopeId
    $deadline = (Get-Date).AddSeconds($Timeout)
    do {
        $rows = @($scope.FindAll($script:TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition ($script:AE::ControlTypeProperty), ([System.Windows.Automation.ControlType]::DataItem))) |
            Where-Object { -not $_.Current.IsOffscreen -and -not $_.Current.BoundingRectangle.IsEmpty })
        if ($rows.Count -gt $Index) {
            $row = $rows[$Index]
            Click-El $row; Start-Sleep -Milliseconds 800
            $sp = $null
            if ($row.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$sp)) { try { $sp.Select() } catch { } }
            Start-Sleep -Milliseconds 800
            return $row
        }
        Start-Sleep 1
    } while ((Get-Date) -lt $deadline)
    throw "$ScopeId has no row number $Index"
}

# The header check box of the Packages grid cycles through three states (every visible row, the rows with an update, none): clicks until it shows the wanted state ('On' or 'Off').
function Set-HeaderCheck($Window, [string]$State) {
    $box = Find-El $Window 'chkSelectAllPackages' -Timeout 10
    if (-not $box) { throw 'The grid has no header check box.' }
    $toggle = $box.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
    for ($i = 0; $i -lt 4 -and "$($toggle.Current.ToggleState)" -ne $State; $i++) { Click-El $box; Start-Sleep -Milliseconds 800 }
    if ("$($toggle.Current.ToggleState)" -ne $State) { throw "The header check box did not reach the state $State." }
}
