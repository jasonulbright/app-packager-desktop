<#
.SYNOPSIS
    Names the class of every region of Find-Regions.ps1 from what stands in it, and writes the class into the csv files.
.DESCRIPTION
    Run it after Measure-GlyphCause.ps1. It reads the element boxes that the render writes (<screen>-<theme>.elements.txt) beside the images.
    The classes, in the order of the test:
      window-corner   a corner of a window over the main window (-Windows).
      known-content   a box of -Content: a place where the application shows other words than the mock on purpose.
      curve           at most -CurveSize pixels on each side, wholly in a corner box of a round shape, and not changed by the quarter run: the
                      smoothing of a curve.
      text-position   no pixel of the box differs in the best quarter run: the positions of the glyphs are the whole difference.
      title           it stands on a heading that the application draws as a glyph run.
      text            it stands on text and the quarter run leaves a part of it.
      icon            it stands on a glyph of the icon font and the quarter run leaves a part of it.
      shape           it stands on a drawn shape, a dashed border or an image.
      other           none of these. Each such region needs a look.
    The class is a help for the review. The sheets show every region.
.PARAMETER Content
    Entries "screen=x,y,width,height" in the coordinates of the region list.
#>
param(
    [Parameter(Mandatory)][string]$Regions,
    [Parameter(Mandatory)][string]$Rendered,
    [string[]]$Windows = @(),
    [string[]]$Content = @(),
    [int]$CurveSize = 7
)
$ErrorActionPreference = 'Stop'
$boxes = @{}
foreach ($entry in $Windows) { $name, $box = $entry.Split('='); $boxes[$name] = @($box.Split(',') | ForEach-Object { [int]$_ }) }
$known = @{}
foreach ($entry in $Content) { $name, $box = $entry.Split('='); if (-not $known[$name]) { $known[$name] = @() }; $known[$name] += , @($box.Split(',') | ForEach-Object { [int]$_ }) }

function Test-Touch($a, $b) { $a[0] -lt $b[0] + $b[2] -and $b[0] -lt $a[0] + $a[2] -and $a[1] -lt $b[1] + $b[3] -and $b[1] -lt $a[1] + $a[3] }
function Test-Inside($a, $b) { $a[0] -ge $b[0] -and $a[1] -ge $b[1] -and $a[0] + $a[2] -le $b[0] + $b[2] -and $a[1] + $a[3] -le $b[1] + $b[3] }

foreach ($file in Get-ChildItem -LiteralPath $Regions -Filter regions-*.csv | Sort-Object Name) {
    $name = $file.BaseName -replace '^regions-'
    $screen = $name -replace '-(light|dark)$'
    $window = $boxes[$screen]
    $left = if ($window) { $window[0] } else { 0 }
    $top = if ($window) { $window[1] } else { 0 }
    $elements = @(Get-Content (Join-Path $Rendered "$name.elements.txt") | ForEach-Object {
            $p = $_.Split("`t")
            [pscustomobject]@{ Kind = $p[0]; Box = @(([int]$p[1] - $left), ([int]$p[2] - $top), [int]$p[3], [int]$p[4]); Text = $p[5] }
        })
    $byKind = @{}
    foreach ($group in $elements | Group-Object Kind) { $byKind[$group.Name] = $group.Group }
    $rows = Import-Csv $file.FullName
    foreach ($row in $rows) {
        $box = @([int]$row.X, [int]$row.Y, [int]$row.W, [int]$row.H)
        $touching = { param($kinds) foreach ($kind in $kinds) { foreach ($e in $byKind[$kind]) { if (Test-Touch $box $e.Box) { return $e } } } }
        $stands = ''
        $class = $null
        if ($window -and $box[2] -le 6 -and $box[3] -le 6 -and ($box[0] -le 1 -or $box[0] + $box[2] -ge $window[2] - 1) -and ($box[1] -le 1 -or $box[1] + $box[3] -ge $window[3] - 1)) { $class = 'window-corner' }
        if (-not $class) { foreach ($k in $known[$screen]) { if (Test-Touch $box $k) { $class = 'known-content' } } }
        if (-not $class -and $box[2] -le $CurveSize -and $box[3] -le $CurveSize -and [int]$row.Left -ge [int]$row.Pixels * 0.9) {
            foreach ($e in $byKind['corner']) { if (Test-Inside $box @(($e.Box[0] - 1), ($e.Box[1] - 1), ($e.Box[2] + 2), ($e.Box[3] + 2))) { $class = 'curve'; break } }
        }
        if (-not $class -and [int]$row.Left -eq 0) { $class = 'text-position'; $e = & $touching @('text', 'textbox', 'icon', 'title'); if ($e) { $stands = $e.Text } else { $class = 'other' } }
        if (-not $class) {
            foreach ($pair in @(@('title', @('title')), @('icon', @('icon')), @('text', @('text', 'textbox')), @('shape', @('shape', 'dashed', 'image')))) {
                $e = & $touching $pair[1]
                if ($e) { $class = $pair[0]; $stands = $e.Text; break }
            }
        }
        if (-not $class) { $class = 'other' }
        $row | Add-Member -Force NoteProperty Class $class
        $row | Add-Member -Force NoteProperty On $stands
    }
    $rows | Export-Csv $file.FullName -NoTypeInformation
    $counts = $rows | Group-Object Class | Sort-Object Name | ForEach-Object { "$($_.Name)=$($_.Count)" }
    "$name total=$($rows.Count) $($counts -join ' ')"
}
