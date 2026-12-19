<#
.SYNOPSIS
    UI Automation helpers that drive the real App Packager Desktop window on the lab client (decision D-21): start the published app with an isolated data
    folder, find controls by automation id or name, click, type, open a context menu and save a screenshot of the 1080p work area.

.DESCRIPTION
    Dot-source it in the interactive session of the lab user, under the capture lock (Capture-ApdPages.ps1 shows the session and the lock):
        . .\ApdUiDriver.ps1
    The app runs maximized on the work area of 1920 x 1032. The settings of the run are written into the isolated data folder (the variable
    APP_PACKAGER_DATA_ROOT), so the settings of the lab user stay as they are. Clicks go through the mouse for a context menu and through the Invoke pattern
    for a button, so they do not depend on the position of a control.
#>
Add-Type -AssemblyName System.Drawing, System.Windows.Forms, UIAutomationClient, UIAutomationTypes
# The guard of the lab (the app starts on a lab machine only) and the identifiers that no image may show.
$apdGuard = @((Join-Path $PSScriptRoot 'LabGuard.ps1'), (Join-Path $PSScriptRoot '..\lab-tests\LabGuard.ps1')) | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
if (-not $apdGuard) { throw 'LabGuard.ps1 is not beside this script or in ..\lab-tests.' }
. $apdGuard
. (Join-Path $PSScriptRoot 'IdentifierScan.ps1')
if (-not ('ApdW' -as [type])) {
    Add-Type -TypeDefinition 'using System; using System.Runtime.InteropServices; public static class ApdW { [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int c); [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h); [DllImport("user32.dll")] public static extern bool SetProcessDPIAware(); [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint x, uint y, uint d, UIntPtr e); }'
}
if (-not ('ApdOwn' -as [type])) {
    Add-Type -TypeDefinition 'using System; using System.Runtime.InteropServices; public static class ApdOwn { [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowTextW(IntPtr h, System.Text.StringBuilder s, int max); public static string ForegroundTitle() { System.Text.StringBuilder s = new System.Text.StringBuilder(512); GetWindowTextW(GetForegroundWindow(), s, s.Capacity); return s.ToString(); } [StructLayout(LayoutKind.Sequential)] public struct PT { public int X; public int Y; } [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow(); [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(PT p); [DllImport("user32.dll")] static extern bool GetCursorPos(out PT p); [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint id); static int Owner(IntPtr h) { uint id = 0; if (h != IntPtr.Zero) { GetWindowThreadProcessId(h, out id); } return (int)id; } public static int ForegroundProcessId() { return Owner(GetForegroundWindow()); } public static int ProcessIdAtCursor() { PT p; if (!GetCursorPos(out p)) { return 0; } return Owner(WindowFromPoint(p)); } }'
}
[void][ApdW]::SetProcessDPIAware()
$script:AE = [System.Windows.Automation.AutomationElement]
$script:TS = [System.Windows.Automation.TreeScope]
$script:App = $null
# The processes that this run started and still holds a handle for. The person who is signed in may have windows open: key and mouse input goes only to
# a window of one of these processes.
$script:ApdOwned = New-Object System.Collections.Generic.List[System.Diagnostics.Process]

function Add-ApdOwnedProcess([System.Diagnostics.Process]$Process) {
    $null = $Process.Handle
    $script:ApdOwned.Add($Process)
}

# True when the process id belongs to a process of this run that has not ended.
function Test-ApdOwnedId([int]$Id) {
    foreach ($p in $script:ApdOwned) { if (-not $p.HasExited -and $p.Id -eq $Id) { return $true } }
    $false
}

# Throws unless the window in front belongs to this run.
function Assert-ApdForeground([string]$What) {
    $id = [ApdOwn]::ForegroundProcessId()
    if (-not (Test-ApdOwnedId $id)) { throw "$What was not sent: the window in front belongs to process $id, which this run did not start." }
}

# Throws unless the window under the mouse pointer belongs to this run.
function Assert-ApdPointer([string]$What) {
    $id = [ApdOwn]::ProcessIdAtCursor()
    if (-not (Test-ApdOwnedId $id)) { throw "$What was not sent: the window under the pointer belongs to process $id, which this run did not start." }
}

# The one way to send keys. SendKeys goes to the window in front, so that window must belong to this run.
function Send-ApdKeys([string]$Keys) {
    if ($Keys.Contains('%{F4}')) { throw 'Alt+F4 is sent only by Send-ApdCloseKey, which checks the title of the window in front.' }
    Assert-ApdForeground 'The keys'
    [System.Windows.Forms.SendKeys]::SendWait($Keys)
}

# The fallback for a window of the app that UI Automation does not list: Alt+F4, sent only when the window in front belongs to this run and its title
# matches (-like) the title of the expected dialog. So it can not close the main window or a window of another program.
function Send-ApdCloseKey([string]$Title) {
    Assert-ApdForeground 'Alt+F4'
    $front = [ApdOwn]::ForegroundTitle()
    if ($front -notlike $Title) { throw "Alt+F4 was not sent: the window in front is '$front', not '$Title'." }
    [System.Windows.Forms.SendKeys]::SendWait('%{F4}')
}

# The one way to turn the mouse wheel (at the place of the pointer). Windows sends the wheel to the window under the pointer or to the one in front,
# by a setting of the user, so both must belong to this run.
function Send-ApdWheel([uint32]$Delta) {
    Assert-ApdPointer 'The wheel'
    Assert-ApdForeground 'The wheel'
    [ApdW]::mouse_event(0x0800, 0, 0, $Delta, [UIntPtr]::Zero)
}

function Get-ApdScreen { [System.Windows.Forms.Screen]::PrimaryScreen.WorkingArea }

# Saves the work area (1920 x 1032 on the 1080p display) as a PNG; with -Rect (x, y, width, height) only that part. The status bar shows the public names of
# the lab, which are never masked. -MaskFooter is accepted for the scripts that pass it and changes nothing.
# ----------------------------------------------------------------------------------------------------------------------------------- identifiers on the screen

# The texts that the windows of the app show now: the name of each element on the screen, and the value of a text box or a document. Each is (Text, Type, X, Y, W, H).
function Get-ApdScreenTexts {
    $result = New-Object System.Collections.Generic.List[object]
    $cache = New-Object System.Windows.Automation.CacheRequest
    foreach ($p in @($script:AE::NameProperty, $script:AE::BoundingRectangleProperty, $script:AE::IsOffscreenProperty, $script:AE::ControlTypeProperty)) { $cache.Add($p) }
    foreach ($w in (Get-ApdWindows)) {
        $all = $null
        $cache.Activate()
        try { $all = $w.FindAll($script:TS::Descendants, [System.Windows.Automation.Condition]::TrueCondition) } finally { $cache.Pop() }
        foreach ($e in $all) {
            $c = $e.Cached
            if ($c.IsOffscreen) { continue }
            $r = $c.BoundingRectangle
            if ($r.IsEmpty) { continue }
            $type = $c.ControlType.ProgrammaticName.Replace('ControlType.', '')
            $texts = New-Object System.Collections.Generic.List[string]
            if ($c.Name) { $texts.Add($c.Name) }
            if ($type -in 'Edit', 'Document', 'ComboBox') {
                $pattern = $null
                if ($e.TryGetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern, [ref]$pattern)) { $v = $pattern.Current.Value; if ($v) { $texts.Add($v) } }
                $pattern = $null
                if ($e.TryGetCurrentPattern([System.Windows.Automation.TextPattern]::Pattern, [ref]$pattern)) { $v = $pattern.DocumentRange.GetText(20000); if ($v) { $texts.Add($v) } }
            }
            foreach ($t in ($texts | Select-Object -Unique)) { $result.Add([pscustomobject]@{ Text = $t; Type = $type; X = [int]$r.X; Y = [int]$r.Y; W = [int]$r.Width; H = [int]$r.Height }) }
        }
    }
    $result
}

# Stops (throws) when a text on the screen holds an identifier: a SID, a name of GUIDE_DENY_NAMES, an owner name. The message names the kind, the type of the element and its place,
# with the text shown only after each match is taken out. Returns the texts when none matches, so the caller can record them.
function Assert-NoIdentifierOnScreen {
    # A scan with no owner name checks nothing: the run stops instead of passing.
    Assert-OwnerNamesConfigured
    $texts = @(Get-ApdScreenTexts)
    # -UsersFolder: a path under Users\<name> other than the lab account stops the capture even when no owner name is known (the app scopes a user path under Users\<SID>).
    $patterns = Get-IdentifierPatterns -UsersFolder
    foreach ($t in $texts) {
        $kinds = @(Find-IdentifierKinds $t.Text $patterns)
        if ($kinds.Count -gt 0) {
            # The text is shown with each match taken out (<SID>, <Owner>, <Deny>), so the cause can be found and no identifier is written.
            $clean = $t.Text -replace '\s+', ' '
            foreach ($pat in $patterns) { $clean = $pat.Regex.Replace($clean, '<' + $pat.Kind + '>') }
            $shown = " Text with the matches taken out: '" + $clean.Substring(0, [Math]::Min(240, $clean.Length)) + "'."
            throw "An identifier ($($kinds -join ', ')) is on screen in a $($t.Type) at [$($t.X),$($t.Y) $($t.W)x$($t.H)]. No image is saved.$shown"
        }
    }
    $texts
}

# Writes the texts that an image shows beside it as <image>.uia.json (the elements that lie inside the rectangle of the image).
function Write-ImageTexts([string]$Path, $Texts, [int[]]$Rect) {
    $inside = $Texts | Where-Object { $_.X + $_.W -gt $Rect[0] -and $_.X -lt $Rect[0] + $Rect[2] -and $_.Y + $_.H -gt $Rect[1] -and $_.Y -lt $Rect[1] + $Rect[3] } | ForEach-Object { $_.Text -replace '\s+', ' ' }
    # Fail closed: an image with no text that the scan read was not scanned. The image is not kept.
    if (@($inside).Count -eq 0) { Remove-Item -LiteralPath $Path -Force -ErrorAction SilentlyContinue; throw "No text of the screen lies inside the image $(Split-Path $Path -Leaf). The scan for identifiers read nothing, so the image is not kept." }
    # The hash of the PNG ties the record to the bytes that it describes: Update-ImageTextManifest.ps1 and a test compare it with the file in docs\images.
    $hash = (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash
    $sidecar = [ordered]@{ Image = (Split-Path $Path -Leaf); Sha256 = $hash; Captured = (Get-Date -Format s); Texts = @($inside | Select-Object -Unique) }
    Set-Content -LiteralPath ($Path + '.uia.json') -Value ($sidecar | ConvertTo-Json -Depth 4) -Encoding UTF8
}

function Save-Shot([string]$Path, [int[]]$Rect, [switch]$MaskFooter, [string[]]$ConsoleTexts) {
    $null = $MaskFooter
    # No image is saved while a text on the screen holds an identifier (a SID, an owner name, a name of GUIDE_DENY_NAMES). The texts that the image shows are
    # written beside it as <image>.uia.json; Update-ImageTextManifest.ps1 collects them for docs\images.
    $screenTexts = @(Assert-NoIdentifierOnScreen)
    $b = Get-ApdScreen
    if (-not $Rect) { $Rect = @($b.X, $b.Y, $b.Width, $b.Height) }
    if ($ConsoleTexts) {
        # A classic console window gives no UI Automation text. The caller passes the text that the console shows (the output of the command and the prompt); the scan for
        # identifiers reads it as it reads a text of the screen, and the sidecar of the image holds it.
        Assert-OwnerNamesConfigured
        $patterns = Get-IdentifierPatterns -UsersFolder
        foreach ($line in $ConsoleTexts) {
            if (@(Find-IdentifierKinds $line $patterns).Count -gt 0) { throw 'An identifier is in the text of the console. No image is saved.' }
        }
        $screenTexts += @($ConsoleTexts | ForEach-Object { [pscustomobject]@{ Text = $_; Type = 'Console'; X = $Rect[0]; Y = $Rect[1]; W = $Rect[2]; H = $Rect[3] } })
    }
    $bmp = New-Object System.Drawing.Bitmap $Rect[2], $Rect[3]
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($Rect[0], $Rect[1], 0, 0, $bmp.Size)
    $g.Dispose()
    # Bitmap.Save takes a relative path from the folder of the process, not from the location of PowerShell, so the path is made full first.
    $Path = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Path)
    New-Item -ItemType Directory -Force (Split-Path $Path) | Out-Null
    $bmp.Save($Path, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    Write-ImageTexts $Path $screenTexts $Rect
}

# Writes settings.json for the isolated data folder and starts the app maximized. Returns the process.
# ----------------------------------------------------------------------------------------------------------------------------------- the data folders of a run

# With APP_PACKAGER_DATA_ROOT set, the app scopes every path under Users\<SID> of the account that runs it, and the app shows such a path (the staging folder, the
# saved definition, a report folder). The SID of the lab account then shows in an image. The environment variable GUIDE_PROFILE_DATA=1 starts the app as a user
# starts it: with no data root variable, so the data folders are the defaults of the profile (%LOCALAPPDATA%\AppPackager, AppPackagerData, SRLPackr), and a path
# in an image reads C:\Users\<lab account>\AppData\Local\AppPackager\... The lab account name is public. The folders of the profile are saved before the first
# run (renamed to <name>.guide-save) and put back by Restore-ApdProfileData.
function Test-ApdProfileData { $env:GUIDE_PROFILE_DATA -eq '1' }

$script:ProfileFolders = @('AppPackager', 'AppPackagerData', 'SRLPackr')

# GUIDE_PROFILE_BASE replaces the folder (a test of these functions uses a temporary folder).
function Get-ApdProfileBase { if ($env:GUIDE_PROFILE_BASE) { $env:GUIDE_PROFILE_BASE } else { [Environment]::GetFolderPath([Environment+SpecialFolder]::LocalApplicationData) } }

# The folder that holds the files of the user of the app: the user folder below the data root, or the profile folder in the profile mode.
function Get-ApdUserRoot([string]$DataRoot) {
    if (Test-ApdProfileData) { return (Join-Path (Get-ApdProfileBase) 'AppPackager') }
    Join-Path $DataRoot (Join-Path 'Users' ([Security.Principal.WindowsIdentity]::GetCurrent().User.Value))
}

# The folder that holds the site data (sites\<code>, active-site.json).
function Get-ApdSiteRoot([string]$DataRoot) {
    if (Test-ApdProfileData) { return (Join-Path (Get-ApdProfileBase) 'AppPackagerData') }
    Join-Path $DataRoot (Join-Path 'Users' ([Security.Principal.WindowsIdentity]::GetCurrent().User.Value))
}

# Saves the folders of the profile once (a name that has a .guide-save folder is not saved again), then removes them, so a run starts with no data.
# -KeepStaging leaves the folder AppPackager\Staging that the caller made.
function Reset-ApdProfileData([switch]$KeepStaging) {
    if (-not (Test-ApdProfileData)) { return }
    Assert-LabMachine
    $base = Get-ApdProfileBase
    foreach ($name in $script:ProfileFolders) {
        $folder = Join-Path $base $name
        $save = $folder + '.guide-save'
        $mark = $folder + '.guide-none'
        if (-not (Test-Path -LiteralPath $save) -and -not (Test-Path -LiteralPath $mark)) {
            if (Test-Path -LiteralPath $folder) { Move-Item -LiteralPath $folder -Destination $save }
            else { New-Item -ItemType File -Path $mark | Out-Null }
        }
        if (Test-Path -LiteralPath $folder) {
            foreach ($child in @(Get-ChildItem -LiteralPath $folder -Force)) {
                if ($KeepStaging -and $name -eq 'AppPackager' -and $child.Name -eq 'Staging') { continue }
                Remove-Item -LiteralPath $child.FullName -Recurse -Force
            }
        }
    }
}

# Puts the saved folders of the profile back and removes what the runs wrote.
function Restore-ApdProfileData {
    if (-not (Test-ApdProfileData)) { return }
    Assert-LabMachine
    $base = Get-ApdProfileBase
    foreach ($name in $script:ProfileFolders) {
        $folder = Join-Path $base $name
        $save = $folder + '.guide-save'
        $mark = $folder + '.guide-none'
        if (Test-Path -LiteralPath $save) {
            if (Test-Path -LiteralPath $folder) { Remove-Item -LiteralPath $folder -Recurse -Force }
            Move-Item -LiteralPath $save -Destination $folder
        }
        elseif (Test-Path -LiteralPath $mark) {
            if (Test-Path -LiteralPath $folder) { Remove-Item -LiteralPath $folder -Recurse -Force }
            Remove-Item -LiteralPath $mark -Force
        }
    }
}


function Start-Apd([string]$Exe, [string]$DataRoot, [string]$Theme, [hashtable]$Settings = @{}, [string[]]$Arguments = @()) {
    # The app starts on a lab machine only.
    Assert-LabMachine
    if (-not (Test-Path -LiteralPath $Exe)) { throw "no app at $Exe (give -AppFolder)" }
    # In the profile mode the data folders of the run are the defaults of the profile (see Reset-ApdProfileData); the staging folder that a caller made stays.
    if (Test-ApdProfileData) { Reset-ApdProfileData -KeepStaging }
    $userRoot = Get-ApdUserRoot $DataRoot
    New-Item -ItemType Directory -Force $userRoot | Out-Null
    # CheckForUpdatesAtStartup is off: the update window of a newer release must not cover a page in the image (Capture-UpdateAndCli opens it with its own button).
    $all = [ordered]@{ Theme = $Theme; FirstRunCompleted = $true; SiteCode = 'MCM'; ProviderMachine = 'cm01.contoso.com'; UseConfigMgr = $true; CheckForUpdatesAtStartup = $false; ShowPackIcons = $false }
    # The columns of a new install, written so that a run shows the same columns on every build. A caller that needs other columns gives both
    # values in -Settings.
    $all.PackagesShownColumns = @('Vendor', 'ConfigMgr version', 'Latest version', 'Status', 'CVE check')
    $all.PackagesHiddenColumns = @('CVEs', 'Max CVSS', 'KEV', 'In latest', 'Newest CVE')
    foreach ($k in $Settings.Keys) { $all[$k] = $Settings[$k] }
    Set-Content -LiteralPath (Join-Path $userRoot 'settings.json') -Value ($all | ConvertTo-Json -Depth 6) -Encoding Ascii
    # The icon pack (C:\guide\icon-pack.zip, the release asset of app-packager-icons) goes into the user definitions folder of the run, so the grids show the packager icons.
    $pack = 'C:\guide\icon-pack.zip'
    $icons = Join-Path $userRoot 'Workbench\definitions\Icons'
    if ((Test-Path -LiteralPath $pack) -and -not (Test-Path -LiteralPath $icons)) {
        New-Item -ItemType Directory -Force $icons | Out-Null
        Expand-Archive -LiteralPath $pack -DestinationPath $icons -Force
    }
    if (Test-ApdProfileData) { Remove-Item Env:\APP_PACKAGER_DATA_ROOT -ErrorAction SilentlyContinue } else { $env:APP_PACKAGER_DATA_ROOT = $DataRoot }
    if (Test-Path -LiteralPath 'C:\tools\dotnet') { $env:DOTNET_ROOT = 'C:\tools\dotnet' }
    $p = if ($Arguments) { Start-Process -FilePath $Exe -ArgumentList $Arguments -PassThru } else { Start-Process -FilePath $Exe -PassThru }
    Add-ApdOwnedProcess $p
    $deadline = (Get-Date).AddSeconds(45)
    while ((Get-Date) -lt $deadline -and $p.MainWindowHandle -eq 0) { Start-Sleep -Milliseconds 500; $p.Refresh() }
    if ($p.MainWindowHandle -eq 0) { Stop-ApdProcess $p; throw 'no main window' }
    [void][ApdW]::ShowWindow($p.MainWindowHandle, 3)
    [void][ApdW]::SetForegroundWindow($p.MainWindowHandle)
    Start-Sleep -Seconds 4
    $script:App = $p
    $p
}

# Ends a process that this run started, through the handle that Start-Process returned. Never stops a process by name or by id.
function Stop-ApdProcess([System.Diagnostics.Process]$Process) {
    if (-not $Process -or $Process.HasExited) { return }
    try { $Process.Kill(); $null = $Process.WaitForExit(10000) } catch { Write-Warning "the process did not end: $($_.Exception.Message)" }
}

function Stop-Apd {
    if ($script:App -and -not $script:App.HasExited) { Stop-ApdProcess $script:App; Start-Sleep -Seconds 2 }
    $script:App = $null
}

# The top-level windows of the app (the main window, and the windows that it opened; a pop-up menu is one of them).
function Get-ApdWindows {
    if (-not $script:App -or $script:App.HasExited) { return @() }
    $c = New-Object System.Windows.Automation.PropertyCondition ($script:AE::ProcessIdProperty), $script:App.Id
    @($script:AE::RootElement.FindAll($script:TS::Children, $c))
}

function Find-El($Scope, [string]$AutomationId, [string]$Name, [string]$ControlType, [double]$Timeout = 10) {
    $conds = @()
    if ($AutomationId) { $conds += New-Object System.Windows.Automation.PropertyCondition ($script:AE::AutomationIdProperty), $AutomationId }
    if ($Name) { $conds += New-Object System.Windows.Automation.PropertyCondition ($script:AE::NameProperty), $Name }
    if ($ControlType) { $conds += New-Object System.Windows.Automation.PropertyCondition ($script:AE::ControlTypeProperty), ([System.Windows.Automation.ControlType]::($ControlType)) }
    $cond = if ($conds.Count -eq 1) { $conds[0] } else { New-Object System.Windows.Automation.AndCondition ([System.Windows.Automation.Condition[]]$conds) }
    $deadline = (Get-Date).AddSeconds($Timeout)
    do {
        $roots = if ($Scope) { @($Scope) } else { Get-ApdWindows }
        foreach ($r in $roots) { $e = $r.FindFirst($script:TS::Descendants, $cond); if ($e) { return $e } }
        Start-Sleep -Milliseconds 300
    } while ((Get-Date) -lt $deadline)
    $null
}

# Clicks an entry of the sidebar by its name (the sidebar has changed its entries over time, so a click by position goes stale). The entry is the element with the name
# in the left 240 px of the work area. Returns $false when the sidebar has no such entry.
function Click-Nav([string]$Name, [double]$Timeout = 10) {
    $cond = New-Object System.Windows.Automation.PropertyCondition ($script:AE::NameProperty), $Name
    $deadline = (Get-Date).AddSeconds($Timeout)
    do {
        foreach ($w in (Get-ApdWindows)) {
            foreach ($e in $w.FindAll($script:TS::Descendants, $cond)) {
                $r = $e.Current.BoundingRectangle
                if ($r.IsEmpty -or $e.Current.IsOffscreen -or $r.X -gt 240) { continue }
                Click-El $e
                return $true
            }
        }
        Start-Sleep -Milliseconds 300
    } while ((Get-Date) -lt $deadline)
    $false
}

# Scrolls every vertical scroll area below $Root to its end, so that the last controls of a long page show whole.
function Scroll-ApdToEnd($Root) {
    $c = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::IsScrollPatternAvailableProperty), $true
    foreach ($e in $Root.FindAll($script:TS::Descendants, $c)) {
        $p = $e.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern)
        if ($p.Current.VerticallyScrollable) { $p.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, 100) }
    }
    Start-Sleep -Milliseconds 800
}

# Scrolls the nearest vertical scroll area around $El to its end.
function Scroll-ApdAncestorToEnd($El) {
    $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
    for ($e = $walker.GetParent($El); $e -and $e -ne $script:AE::RootElement; $e = $walker.GetParent($e)) {
        $p = $null
        if ($e.TryGetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern, [ref]$p) -and $p.Current.VerticallyScrollable) {
            $p.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, 100)
            break
        }
    }
    Start-Sleep -Milliseconds 800
}

function Invoke-El($El) { $El.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }

function Set-ElText($El, [string]$Text) { $El.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($Text) }

function Get-ElCenter($El) {
    $r = $El.Current.BoundingRectangle
    New-Object System.Drawing.Point ([int]($r.X + $r.Width / 2)), ([int]($r.Y + $r.Height / 2))
}

function Click-At($Point, [switch]$Right) {
    [System.Windows.Forms.Cursor]::Position = $Point
    Start-Sleep -Milliseconds 300
    Assert-ApdPointer "The click at $($Point.X),$($Point.Y)"
    if ($Right) { [ApdW]::mouse_event(8, 0, 0, 0, [UIntPtr]::Zero); [ApdW]::mouse_event(16, 0, 0, 0, [UIntPtr]::Zero) }
    else { [ApdW]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); [ApdW]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero) }
}

# A missing element has no rectangle, so its center would be the corner of the screen and the click would do nothing without a message.
function Click-El($El, [switch]$Right) {
    if (-not $El) { throw 'Click-El: there is no element to click.' }
    # A long menu scrolls: an entry outside its view comes into view when it gets the keyboard.
    if ($El.Current.ControlType -eq [System.Windows.Automation.ControlType]::MenuItem -and $El.Current.IsOffscreen) { $El.SetFocus(); Start-Sleep -Milliseconds 700 }
    Click-At (Get-ElCenter $El) -Right:$Right
}

# Starts a Site Hygiene scan with -Click and waits for its end. The page keeps the summary of an earlier scan while a scan runs, so the end is read from the
# status line under the page: a scan clears it at its start and writes 'The scan ended: ...' at its end. A status that never changed and a Scan button that was
# never disabled do not count, because the click can be lost.
function Invoke-ApdHygieneScan([scriptblock]$Click, [int]$Minutes = 8) {
    $readText = { param($Id) $e = Find-El $null $Id -Timeout 1; if ($e) { [string]$e.Current.Name } else { '' } }
    $statusBefore = & $readText 'txtHygieneStatus'
    & $Click
    $sawStart = $false
    $deadline = (Get-Date).AddMinutes($Minutes)
    do {
        Start-Sleep -Milliseconds 700
        $status = & $readText 'txtHygieneStatus'
        $button = Find-El $null 'btnHygieneScan' -Timeout 1
        $idle = [bool]($button -and $button.Current.IsEnabled)
        if ($status -cne $statusBefore -or ($button -and -not $idle)) { $sawStart = $true }
    } while ((Get-Date) -lt $deadline -and -not ($sawStart -and $idle -and $status))
    [pscustomobject]@{ Ended = [bool]($sawStart -and $idle -and $status -like 'The scan ended*'); Status = $status; Summary = (& $readText 'txtHygieneSummary') }
}

# The window of the app (the main window, or a window that it opened) whose title matches (-like), or $null.
function Find-ApdWindow([string]$Like) {
    $isWindow = New-Object System.Windows.Automation.PropertyCondition ($script:AE::ControlTypeProperty), ([System.Windows.Automation.ControlType]::Window)
    foreach ($top in @(Get-ApdWindows)) {
        if ($top.Current.Name -like $Like) { return $top }
        foreach ($n in $top.FindAll($script:TS::Descendants, $isWindow)) { if ($n.Current.Name -like $Like) { return $n } }
    }
    $null
}

# Closes a window of the app through its own UI Automation element; no key is sent. $false when the app shows no such window or it cannot be closed so.
function Close-ApdWindow([string]$Like) {
    $w = Find-ApdWindow $Like
    if (-not $w -or -not (Test-ApdOwnedId $w.Current.ProcessId)) { return $false }
    $p = $null
    if (-not $w.TryGetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern, [ref]$p)) { return $false }
    $p.Close()
    Start-Sleep -Seconds 2
    $true
}

# For a run whose publish must not meet an existing application: looks for a content dialog with a primary button. 'Application Already Exists' has
# Overwrite as its primary button, so it is looked for first: Skip is clicked and the run fails. A primary button is clicked only in a dialog whose
# title is one of -Expected; for any other dialog nothing is clicked and the run fails.
function Resolve-ApdContentDialog($Window, [string[]]$Expected) {
    $primary = Find-El $null 'PrimaryButton' -Timeout 1
    if (Find-El $null -Name 'Application Already Exists' -Timeout 0.3) {
        $skip = Find-El $Window -Name 'Skip' -ControlType 'Button' -Timeout 5
        if (-not $skip) { throw 'The Application Already Exists dialog is open and shows no Skip button. Nothing was clicked.' }
        Click-El $skip; Start-Sleep -Seconds 3
        throw 'The site already holds the application. Skip was clicked: nothing was overwritten.'
    }
    if (-not $primary -or $primary.Current.IsOffscreen) { return }
    foreach ($title in $Expected) {
        if (Find-El $null -Name $title -Timeout 0.3) { "the dialog '$title': its primary button"; Click-El $primary; Start-Sleep -Seconds 2; return }
    }
    throw "A dialog with a primary button and a title that this run does not expect is open (expected: $($Expected -join ', ')). Nothing was clicked."
}

# A list of the elements below a scope that have a name or an automation id, for finding the right control: type, id, name, position.
function Get-ElList($Scope, [int]$Max = 150) {
    $all = $Scope.FindAll($script:TS::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
    $n = 0
    foreach ($e in $all) {
        $c = $e.Current
        if (-not $c.Name -and -not $c.AutomationId) { continue }
        if ($c.IsOffscreen) { continue }
        $r = $c.BoundingRectangle
        if ($r.IsEmpty) { continue }
        '{0,-12} id={1,-28} name={2} [{3},{4} {5}x{6}]' -f $c.ControlType.ProgrammaticName.Replace('ControlType.', ''), $c.AutomationId, $c.Name, [int]$r.X, [int]$r.Y, [int]$r.Width, [int]$r.Height
        if (++$n -ge $Max) { break }
    }
}

function Move-MouseAway { [System.Windows.Forms.Cursor]::Position = New-Object System.Drawing.Point 1000, 1060; Start-Sleep -Milliseconds 400 }

# Adds or replaces top-level values of the settings file of the isolated data folder (the running app reads the file when it needs a value).
function Update-ApdSettings([string]$DataRoot, [hashtable]$Values) {
    $file = (Get-ChildItem $DataRoot -Recurse -Filter settings.json | Select-Object -First 1).FullName
    $json = Get-Content $file -Raw | ConvertFrom-Json
    foreach ($k in $Values.Keys) { $json | Add-Member -Force -NotePropertyName $k -NotePropertyValue ([pscustomobject]$Values[$k]) }
    $json | ConvertTo-Json -Depth 8 | Set-Content $file -Encoding Ascii
}

# The bounds of the text of the status bar that names the site and the site server (x, y, width, height), or $null.
function Get-FooterRect {
    $e = Find-El $null 'txtSiteFooter' -Timeout 3
    if (-not $e) { return $null }
    $r = $e.Current.BoundingRectangle
    [int[]]@([int]$r.X, [int]$r.Y, [int]$r.Width, [int]$r.Height)
}

# The reports, the ways to add an application and the commands on the selection are menu items: open the menu, then click the item.
function Open-ApdMenuItem($Window, [string]$Menu, [string]$Item) {
    $button = Find-El $Window $Menu -Timeout 5
    if (-not $button) { throw "There is no menu button $Menu." }
    Click-El $button
    Start-Sleep -Milliseconds 600
    $found = Find-El $null $Item -Timeout 5
    if (-not $found) { throw "The menu $Menu shows no item $Item." }
    if (-not $found.Current.IsEnabled) { Send-ApdKeys '{ESC}'; throw "The item $Item of the menu $Menu is disabled." }
    Click-El $found
    Start-Sleep -Milliseconds 800
}

# Clicks a button of the page, such as btnCheckLatest, btnCheckConfigMgr or btnCheckCves. It fails when the button is missing or disabled.
function Invoke-ApdButton($Window, [string]$Id) {
    $button = Find-El $Window $Id -Timeout 10
    if (-not $button) { throw "There is no button $Id." }
    if (-not $button.Current.IsEnabled) { throw "The button $Id is disabled." }
    Click-El $button
    Start-Sleep -Milliseconds 800
}

# Unchecks every application with More, Clear selection. The item is disabled while nothing is checked; the menu is then closed again.
function Clear-ApdSelection($Window) {
    Click-El (Find-El $Window 'btnMore' -Timeout 5)
    Start-Sleep -Milliseconds 600
    $item = Find-El $null 'miClearSelection' -Timeout 5
    if (-not $item) { throw 'The More menu shows no item miClearSelection.' }
    if ($item.Current.IsEnabled) { Click-El $item } else { Send-ApdKeys '{ESC}' }
    Start-Sleep -Milliseconds 800
}

# The detail pane of the selected application: More, Show details. When no row is selected, the first row of the grid is selected first.
function Show-ApdDetails($Window) {
    if (Find-El $Window 'txtDetailTitle' -Timeout 1) { return }
    $grid = Find-El $Window 'PackagerGrid' -Timeout 10
    $isRow = New-Object System.Windows.Automation.PropertyCondition ($script:AE::ControlTypeProperty), ([System.Windows.Automation.ControlType]::DataItem)
    $row = $grid.FindFirst($script:TS::Descendants, $isRow)
    if (-not $row) { throw 'The grid shows no row, so there are no details to show.' }
    $selected = $null
    if ($row.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$selected) -and -not $selected.Current.IsSelected) { $selected.Select(); Start-Sleep -Milliseconds 500 }
    Open-ApdMenuItem $Window 'btnMore' 'miShowDetails'
    if (-not (Find-El $Window 'txtDetailTitle' -Timeout 10)) { throw 'The detail pane did not open.' }
}

# The comment of the next run is typed in the detail pane (txtRunComment). The publish review shows it only when it is not empty.
function Set-ApdRunComment($Window, [string]$Comment) {
    Show-ApdDetails $Window
    $box = Find-El $Window 'txtRunComment' -Timeout 10
    if (-not $box) { throw 'The detail pane has no comment box (txtRunComment).' }
    Set-ElText $box $Comment
    Start-Sleep -Milliseconds 500
    $close = Find-El $Window 'btnDetailPaneClose' -Timeout 5
    if ($close) { Click-El $close; Start-Sleep -Milliseconds 800 }
}

# The line of the last run under the grid.
function Get-ApdStatusText($Window) { $e = Find-El $Window 'txtLogSummary' -Timeout 2; if ($e) { [string]$e.Current.Name } else { '' } }

# Takes an entry of the status list over the grid: 'All applications', 'Updates available', 'Absent from ConfigMgr', 'Up to date', 'Not checked' or
# 'Checked applications'.
function Select-ApdStatusFilter($Window, [string]$Label) {
    $combo = Find-El $Window 'cboStatusFilter' -Timeout 10
    if (-not $combo) { throw 'The page has no status list (cboStatusFilter).' }
    Click-El $combo
    Start-Sleep -Milliseconds 900
    $isItem = New-Object System.Windows.Automation.PropertyCondition ($script:AE::ControlTypeProperty), ([System.Windows.Automation.ControlType]::ListItem)
    $isLabel = New-Object System.Windows.Automation.PropertyCondition ($script:AE::NameProperty), $Label
    foreach ($w in (Get-ApdWindows)) {
        foreach ($item in $w.FindAll($script:TS::Descendants, $isItem)) {
            if ($item.Current.Name -ceq $Label -or $item.FindFirst($script:TS::Descendants, $isLabel)) { Click-El $item; Start-Sleep -Milliseconds 800; return }
        }
    }
    Send-ApdKeys '{ESC}'
    throw "The status list has no entry '$Label'."
}

# The text of one grid cell. A cell of an Application column holds the two letters of the application before its name; the name is returned.
function Get-ApdCellText($Cell) {
    $isText = New-Object System.Windows.Automation.PropertyCondition ($script:AE::ControlTypeProperty), ([System.Windows.Automation.ControlType]::Text)
    $all = @($Cell.FindAll($script:TS::Descendants, $isText))
    # An icon is listed as a text of one glyph.
    $texts = @($all | ForEach-Object { [string]$_.Current.Name } | Where-Object { $_ -and -not (Test-ApdGlyph $_) })
    if ($texts.Count -ge 2 -and $texts[0].Length -le 2) { return $texts[1] }
    if ($texts) { return $texts[0] }
    if ($all) { return '' }
    [string]$Cell.Current.Name
}

# The cells of one grid row, in the order of the columns.
function Get-ApdRowCellElements($Row) {
    $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
    for ($c = $walker.GetFirstChild($Row); $c; $c = $walker.GetNextSibling($c)) {
        if ($c.Current.ControlType -ne [System.Windows.Automation.ControlType]::HeaderItem) { $c }
    }
}

# The check boxes of the rows of the Packages grid, without the check box of the header.
function Get-ApdRowBoxes($Grid) {
    $c = New-Object System.Windows.Automation.PropertyCondition ($script:AE::ControlTypeProperty), ([System.Windows.Automation.ControlType]::CheckBox)
    @($Grid.FindAll($script:TS::Descendants, $c) | Where-Object { $_.Current.AutomationId -notin 'chkSelectAllPackages', 'SelectAllCheckBox' })
}

# ---------------- grids of the Settings page
# The row of a grid whose name starts with -Name. The grid shows only the rows on screen, so it is scrolled from the top in small steps.
function Find-ApdGridRow($Grid, [string]$Name) {
    $scroll = $Grid.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern)
    $items = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::ControlTypeProperty), ([System.Windows.Automation.ControlType]::DataItem)
    foreach ($percent in @(0..50 | ForEach-Object { $_ * 2 })) {
        $scroll.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, $percent)
        Start-Sleep -Milliseconds 400
        foreach ($item in $Grid.FindAll([System.Windows.Automation.TreeScope]::Children, $items)) {
            if ($item.Current.Name -like "$Name*") { return $item }
        }
    }
    $null
}

# Opens a drop-down list with the mouse (at its right edge) and takes the entry of the list with the text.
function Select-ApdItem($Combo, [string]$Text) {
    # Bring the cell into view first: the grid scrolls, and a click on a cell below the visible part misses.
    try { $Combo.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView(); Start-Sleep -Milliseconds 500 } catch { $null = $_ }
    $r = $Combo.Current.BoundingRectangle
    Click-At (New-Object System.Drawing.Point ([int]($r.X + $r.Width - 14)), ([int]($r.Y + $r.Height / 2)))
    Start-Sleep -Milliseconds 900
    $entry = Find-El $null $null $Text 'ListItem' -Timeout 3
    if (-not $entry) {
        $names = foreach ($w2 in (Get-ApdWindows)) { $w2.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::ControlTypeProperty), ([System.Windows.Automation.ControlType]::ListItem))) | ForEach-Object { $_.Current.Name } }
        throw "The list has no entry '$Text'. The list items on screen: $($names -join ' | ')"
    }
    if ($entry.Current.IsOffscreen) {
        # The list opens over the combo and the first entries can sit above the work area, where a mouse click misses: press the keys instead.
        # The list is open: Home goes to its first entry, Down goes to the entry by its place among the entries of the list, Enter takes it.
        $listItems = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::ControlTypeProperty), ([System.Windows.Automation.ControlType]::ListItem)
        $left = $entry.Current.BoundingRectangle.X
        $places = @(foreach ($w2 in (Get-ApdWindows)) { foreach ($li in $w2.FindAll([System.Windows.Automation.TreeScope]::Descendants, $listItems)) { $b2 = $li.Current.BoundingRectangle; if ([Math]::Abs($b2.X - $left) -lt 2 -and $b2.Width -gt 0) { [pscustomobject]@{ Name = $li.Current.Name; Y = $b2.Y } } } }) | Sort-Object Y -Unique
        $index = [Array]::IndexOf(@($places | ForEach-Object { $_.Name }), $Text)
        if ($index -lt 0) { throw "The list has no place for the entry '$Text'." }
        Send-ApdKeys '{HOME}'
        if ($index -gt 0) { Send-ApdKeys ('{DOWN ' + $index + '}') }
        Send-ApdKeys '{ENTER}'
    }
    else { Click-El $entry }
    Start-Sleep -Milliseconds 700
}

# Checks the check box of the row (the first cell) with the mouse, reads it back, and returns the row.
function Set-ApdGridRowCheck($Grid, [string]$Name) {
    $row = Find-ApdGridRow $Grid $Name
    if (-not $row) { throw "The grid has no row for '$Name'." }
    try { $row.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView(); Start-Sleep -Milliseconds 700 } catch { $null = $_ }
    $cell = $row.FindFirst([System.Windows.Automation.TreeScope]::Children, (New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::NameProperty), ('Item: ' + $row.Current.Name + ', Column Display Index: 0')))
    if (-not $cell) { throw "The row of '$Name' has no check box cell." }
    # A click on a row that shows only in part selects it and scrolls the grid, so the box can stay empty. The box is read, and one more click follows.
    $box = $cell.FindFirst([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::ControlTypeProperty), ([System.Windows.Automation.ControlType]::CheckBox)))
    if (-not $box) { throw "The row of '$Name' has no check box." }
    foreach ($attempt in 1, 2) {
        if ($box.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState -eq 'On') { break }
        Click-El $box
        Start-Sleep -Milliseconds 700
    }
    if ($box.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState -ne 'On') { throw "Two clicks did not check the box of '$Name'." }
    $r = $row.Current.BoundingRectangle
    "     clicked the check box of '$Name' at {0},{1}; the page says: {2}" -f [int]$r.X, [int]$r.Y, (Find-El $null 'txtCheckedCount' -Timeout 2).Current.Name
    $row
}

# True while a run of the App Packager page is active. Cancel shows only then: it keeps its room, hidden, while no run is active.
function Test-ApdBusy($Window) {
    $c = Find-El $Window 'btnCancelOperation' -Timeout 1
    [bool]($c -and -not $c.Current.IsOffscreen)
}

# Opens the Logs window with the button under the grid and returns it. Close-ApdLogs closes it with its own Close button.
function Open-ApdLogs($Window) {
    $button = Find-El $Window 'btnLogs' -Timeout 10
    if (-not $button) { throw 'The App Packager page has no Logs button.' }
    Click-El $button
    if (-not (Find-El $null 'lstLog' -Timeout 20)) { throw 'The Logs window did not open.' }
    Start-Sleep -Seconds 2
    Find-ApdWindow 'Log'
}
function Close-ApdLogs {
    $close = Find-El $null 'btnLogClose' -Timeout 5
    if (-not $close) { return }
    Invoke-El $close
    Start-Sleep -Seconds 1
}

# True for a text that is only the glyph of an icon (a character of the private use area), which UI Automation lists as a text.
function Test-ApdGlyph([string]$Text) { [bool]($Text.Length -ge 1 -and $Text.Length -le 2 -and [int][char]$Text[0] -ge 0xD800 -and [int][char]$Text[0] -le 0xF8FF) }

# Throws unless the selection line of the App Packager page says that exactly -Count applications are checked, none of them outside the view. The search
# box of the grid must be empty or show every checked row.
function Assert-ApdSelection($Window, [int]$Count) {
    $e = Find-El $Window 'txtSelectionCount' -Timeout 5
    $text = if ($e) { [string]$e.Current.Name } else { '' }
    if ($text -cne "$Count selected") { throw "The selection line says '$text', not '$Count selected'. Nothing was published." }
}

# The text that the table of one system shows for a cell of the plan: what follows the action is in the notice above the table.
function Get-ApdShortChange([string]$Text) {
    $cut = $Text.Length
    foreach ($mark in '. Then: ', ' (ConfigMgr has ', ' (the last publish of this version did not finish', '. Warning: ') {
        $at = $Text.IndexOf($mark, [StringComparison]::Ordinal)
        if ($at -gt 0 -and $at -lt $cut) { $cut = $at }
    }
    $Text.Substring(0, $cut)
}

# What the open review differs in from the expected publish: exactly the rows of -Applications (the names of the Application column), exactly the
# systems of -Systems, and for each application and system one of the allowed texts of that system. -CellTexts gives the allowed texts of a system
# (the whole text of the plan); without an entry only the plain create action is allowed. So a Skip, a blocked or unsupported system, an application
# on the site or a failed read does not pass unless its text is given. -Retry is the review of a retry, which names its one destination. No output
# means that the review matches.
function Get-ApdReviewProblems([string[]]$Applications, [string[]]$Systems, [hashtable]$CellTexts = @{}, [switch]$Retry) {
    $read = { param($Id) $e = Find-El $null $Id -Timeout 2; if ($e) { [string]$e.Current.Name } else { '' } }
    $dot = [string][char]0x00B7
    $arrow = [string][char]0x2192
    $create = @{ ConfigMgr = 'Create application and deployment type'; Intune = 'Create Win32 app'; WSUS = 'Create software update' }
    # The order of the system columns of the app.
    $ordered = @('ConfigMgr', 'Intune', 'WSUS' | Where-Object { $Systems -contains $_ })
    $n = $ordered.Count
    $count = $Applications.Count
    if ($n -eq 0 -or $n -ne $Systems.Count -or $count -eq 0) { "the caller names $count application(s) and the systems '$($Systems -join ', ')'"; return }

    $heading = & $read 'txtReviewHeading'
    $wantHeading = "Review $count $(if ($count -eq 1) { 'application' } else { 'applications' })"
    if ($heading -cne $wantHeading) { "the heading is '$heading', not '$wantHeading'" }
    $names = if ($n -gt 1) { ($ordered[0..($n - 2)] -join ', ') + ' and ' + $ordered[-1] } else { $ordered[0] }
    # The line under the heading: "ConfigMgr <dot> Site MCM" for one system, "Site MCM <dot> ConfigMgr, Intune and WSUS" for several.
    $scope = & $read 'txtReviewScope'
    $scopeOk = if ($n -eq 1) { $scope -ceq $names -or $scope -clike "$names $dot Site *" } else { $scope -ceq $names -or $scope -clike "Site * $dot $names" }
    if (-not $scopeOk) { "the scope line is '$scope', not a publish to $names" }
    # The banner. A hidden checked application, a skip and a retry each change it.
    $banner = & $read 'txtReviewCounts'
    $writes = $count * $n
    if ($Retry) {
        $bannerOk = $n -eq 1 -and $banner -ceq "Retry of a failed destination: $($ordered[0]) only."
    }
    elseif ($n -eq 1) {
        $off = @('ConfigMgr', 'Intune', 'WSUS' | Where-Object { $ordered -cnotcontains $_ })
        $bannerOk = $banner -ceq "Review the exact changes before you publish. $($off[0]) and $($off[1]) are off."
    }
    else {
        $bannerOk = $banner -ceq "$writes destination $(if ($writes -eq 1) { 'publish is' } else { 'publishes are' }) planned. Review each destination below."
    }
    if (-not $bannerOk) { "the banner is '$banner'" }
    $blocked = & $read 'txtReviewBlocked'
    if ($blocked) { "the review names a blocked system: $blocked" }

    $gridId = if ($n -eq 1) { 'gridReviewLines' } else { 'gridReviewMatrix' }
    $grid = Find-El $null $gridId -Timeout 10
    if (-not $grid) { "the review shows no table $gridId"; return }
    $ofType = { param($Scope, $Type) @($Scope.FindAll($script:TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition ($script:AE::ControlTypeProperty), $Type))) }
    $headers = @(& $ofType $grid ([System.Windows.Automation.ControlType]::HeaderItem) |
        Where-Object { $_.Current.Name -and $_.Current.Name -notlike 'System.*' -and $_.Current.BoundingRectangle.Width -gt 0 } | ForEach-Object { [string]$_.Current.Name })
    # The Checked column shows only while a row has a mark. A system header of the matrix can name the target after a middle dot.
    $checked = [Array]::IndexOf($headers, 'Checked')
    $columns = @($headers | Where-Object { $_ -cne 'Checked' } | ForEach-Object { ($_ -split " $dot ")[0] })
    $wantHeaders = if ($n -eq 1) { @('Application', "Current $arrow Planned", 'System', 'Application Change', 'Deployment') } else { @('Application', 'Latest Version') + $ordered }
    if (($columns -join '|') -cne ($wantHeaders -join '|')) { "the columns are '$($headers -join ' | ')', not '$($wantHeaders -join ' | ')'" }

    $risk = & $read 'txtReviewRisk'
    $width = $wantHeaders.Count + $(if ($checked -ge 0) { 1 } else { 0 })
    $seen = New-Object System.Collections.Generic.List[string]
    foreach ($row in @(& $ofType $grid ([System.Windows.Automation.ControlType]::DataItem) | Where-Object { -not $_.Current.IsOffscreen -and -not $_.Current.BoundingRectangle.IsEmpty })) {
        $elements = @(Get-ApdRowCellElements $row)
        if ($elements.Count -ne $width) { "a row has $($elements.Count) cells, not $width"; $seen.Add('(unreadable row)'); continue }
        $kept = @(for ($i = 0; $i -lt $elements.Count; $i++) { if ($i -ne $checked) { $elements[$i] } })
        $cells = @($kept | ForEach-Object { Get-ApdCellText $_ })
        $application = $cells[0]
        $seen.Add($application)
        $version = if ($n -eq 1) { ($cells[1] -split " $arrow ")[-1] } else { $cells[1] }
        if (-not $version -or $version -ceq 'Not checked') { "the row '$application' has no version" }
        $script:ApdReviewVersion = $version
        for ($i = 0; $i -lt $n; $i++) {
            $system = $ordered[$i]
            $allowed = @(if ($CellTexts.ContainsKey($system)) { $CellTexts[$system] } else { $create[$system] })
            if ($n -eq 1) {
                if ($cells[2] -cne $system) { "the row '$application' is for '$($cells[2])', not $system" }
                $short = @($allowed | ForEach-Object { Get-ApdShortChange $_ })
                if ($short -cnotcontains $cells[3]) { "the $system change of '$application' is '$($cells[3])'; allowed: '$($short -join ''' or ''')'" }
                # The table cuts what follows the action. The notice names it, so a warning that no allowed text has fails the review.
                $about = [regex]::Escape("${application}: ")
                if (-not ($allowed -match '\(ConfigMgr has ') -and $risk -match ($about + 'ConfigMgr has ')) { "the notice says that ConfigMgr has '$application': $risk" }
                if (-not ($allowed -match 'did not finish') -and $risk -match ($about + 'The last publish of this version did not finish')) { "the notice names an unfinished publish: $risk" }
                if (-not ($allowed -match 'Warning: ') -and $risk -match ($about + 'Warning: ')) { "the notice has a warning: $risk" }
            }
            else {
                # The cell is named "application, system, the whole text of the plan".
                $name = [string]$kept[2 + $i].Current.Name
                if (@($allowed | ForEach-Object { "$application, $system, $_" }) -cnotcontains $name) { "the $system cell of '$application' is '$name'; allowed: '$($allowed -join ''' or ''')'" }
            }
        }
    }
    $got = @($seen | Sort-Object -CaseSensitive) -join "', '"
    $want = @($Applications | Sort-Object -CaseSensitive) -join "', '"
    if ($seen.Count -ne $count -or $got -cne $want) { "the review lists $($seen.Count) row(s) '$got'; expected $count row(s) '$want'" }
}

# Confirms the open review only when it matches the expected publish (Get-ApdReviewProblems) and holds the comment. Else it selects Back and throws, so
# nothing is published. This is the one place of these scripts, beside the guard of Probe-ReleaseE2E.ps1, that clicks btnReviewConfirm.
function Confirm-ApdReview {
    param(
        [Parameter(Mandatory)][string[]]$Applications,
        [Parameter(Mandatory)][ValidateSet('ConfigMgr', 'Intune', 'WSUS')][string[]]$Systems,
        [hashtable]$CellTexts = @{},
        [string]$Comment = ''
    )
    Start-Sleep -Seconds 2
    $problems = @()
    $confirm = $null
    try {
        $problems = @(Get-ApdReviewProblems $Applications $Systems $CellTexts)
        # The review has a comment box only when ConfigMgr or Intune is in the plan and the comment was not empty as it opened: the caller types it
        # with Set-ApdRunComment before Publish All.
        if (-not $problems -and $Comment -and @($Systems | Where-Object { $_ -ne 'WSUS' })) {
            $box = Find-El $null 'txtReviewComment' -Timeout 5
            if ($box) { Set-ElText $box $Comment; Start-Sleep -Milliseconds 500 }
            $typed = if ($box) { [string]$box.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value } else { '(no box: Set-ApdRunComment types the comment before Publish All)' }
            if ($typed -cne $Comment) { $problems += "the comment box holds '$typed', not the comment of the run" }
        }
        $confirm = Find-El $null 'btnReviewConfirm' -Timeout 3
        if (-not $confirm -or $confirm.Current.IsOffscreen -or -not $confirm.Current.IsEnabled) { $problems += 'the confirm button is not available' }
    }
    catch { $problems += "the review could not be read: $($_.Exception.Message)" }
    if ($problems) {
        $back = Find-El $null 'btnReviewBack' -Timeout 3
        if ($back) { Click-El $back; Start-Sleep -Seconds 1 }
        $how = if ($back) { 'Back was selected' } else { 'no Back button was found' }
        throw "The publish review is not the expected one; $how and nothing was confirmed. $($problems -join '; ')"
    }
    $line = Find-El $null 'txtReviewCounts' -Timeout 1
    "publish review matches '$($Applications -join ''', ''')' for $($Systems -join ', '): $(if ($line) { $line.Current.Name }) Confirm."
    Click-El $confirm
    Start-Sleep -Seconds 3
}

# Follows a run after Publish All until it ends, and writes what it answered. Every publish opens the review first (it opens again when a fresh read
# differs from the plan) and the results window after the run. The run counts as active while the review is open. Each review is confirmed only through
# Confirm-ApdReview, with the expected -Applications and -Systems (and -CellTexts for a cell that is not the plain create action). -Comment is the
# comment that the review must hold; type it with Set-ApdRunComment before Publish All. -OnConflict Skip answers the Application Already Exists
# dialog with Skip; Return leaves it open and returns. -Expected names the other content dialogs whose primary button may be clicked; the app asks
# none by default.
function Complete-ApdPublish {
    param(
        $Window,
        [int]$Seconds = 420,
        [Parameter(Mandatory)][string[]]$Applications,
        [Parameter(Mandatory)][ValidateSet('ConfigMgr', 'Intune', 'WSUS')][string[]]$Systems,
        [hashtable]$CellTexts = @{},
        [ValidateSet('Skip', 'Return')][string]$OnConflict = 'Skip',
        [string[]]$Expected = @(),
        [string]$Comment = ''
    )
    Start-Sleep -Seconds 3
    $reviews = 0
    $idle = 0
    $deadline = (Get-Date).AddSeconds($Seconds)
    while ((Get-Date) -lt $deadline) {
        $confirm = Find-El $null 'btnReviewConfirm' -Timeout 1
        if ($confirm -and -not $confirm.Current.IsOffscreen) {
            if (-not $confirm.Current.IsEnabled) {
                $blocked = Find-El $null 'txtReviewBlocked' -Timeout 1
                $why = if ($blocked) { $blocked.Current.Name } else { '(no text)' }
                $back = Find-El $null 'btnReviewBack' -Timeout 2
                if ($back) { Click-El $back; Start-Sleep -Seconds 1 }
                throw "The publish review cannot run: $why"
            }
            if (++$reviews -gt 3) {
                $back = Find-El $null 'btnReviewBack' -Timeout 2
                if ($back) { Click-El $back; Start-Sleep -Seconds 1 }
                throw 'The publish review opened more than three times.'
            }
            Confirm-ApdReview -Applications $Applications -Systems $Systems -CellTexts $CellTexts -Comment $Comment
            $idle = 0
            continue
        }
        $done = Find-El $null 'btnResultsDone' -Timeout 1
        if ($done -and -not $done.Current.IsOffscreen) {
            $headline = Find-El $null 'txtResultsHeadline' -Timeout 1
            "publish results: $(if ($headline) { $headline.Current.Name })"
            Click-El $done; Start-Sleep -Seconds 2
            return
        }
        $skip = Find-El $Window -Name 'Skip' -ControlType 'Button' -Timeout 0.1
        if ($skip -and -not $skip.Current.IsOffscreen) {
            if ($OnConflict -eq 'Return') { 'the Application Already Exists dialog is open'; return }
            'the Application Already Exists dialog: Skip'
            Click-El $skip; Start-Sleep -Seconds 3
            $idle = 0
            continue
        }
        # Any other content dialog with a primary button: clicked only when its title is one of -Expected, else the run fails and nothing is clicked.
        $primary = Find-El $null 'PrimaryButton' -Timeout 0.1
        if ($primary -and -not $primary.Current.IsOffscreen) { Resolve-ApdContentDialog $Window $Expected; $idle = 0; continue }
        if (Test-ApdBusy $Window) { $idle = 0 } elseif (++$idle -ge 3) { return }
        Start-Sleep -Seconds 1
    }
    throw "The publish run did not end in $Seconds seconds."
}
