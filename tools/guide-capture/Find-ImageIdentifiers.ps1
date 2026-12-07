<#
.SYNOPSIS
    Reads the text of the guide images with the Windows OCR and finds the identifiers that no image may show: a SID of the capture account, an owner name, a name of
    GUIDE_DENY_NAMES, a path under Users\. It fails closed.

.DESCRIPTION
    A path that the app writes for a user has the form Users\<SID>. An image that shows such a path shows the SID of the account that ran the capture, and a public
    repository must not hold an identifier of that kind. Run this script on docs\images after every capture and before the commit. It reads each image at six sizes
    and lists each line that holds an identifier (IdentifierScan.ps1) or a part of a SID that the OCR split.

    The OCR does not read a long small grey line, so a finding is certain and a clean result is not proof. The script therefore exits with 1 in each of these cases:
    - a line holds a SID (or a part of one), an owner name, a name of GUIDE_DENY_NAMES, or a path under Users\ (the app scopes every user path that way);
    - an image cannot be read, or the OCR cannot start (exit 2);
    - no owner name is known (the variable GUIDE_OWNER_NAMES, the names file, or the names of this computer): the scan would check nothing, so it stops with 2;
    - an image has no entry in the manifest text-manifest.json (the texts of the UI Automation tree at the capture, which the capture checks for a SID before it saves the
      image). Give -AllowNoManifest only to look at an image that is not for the guide.
    With -Mask each SID that the scan locates is covered by a bar. The bar has the median colour of the strips above and below the text, and it covers the SID only.
    The exit code after -Mask is the exit code of a new scan of the masked images, so a SID that is left makes it 1. Open each masked image: a mask is the last resort, and a
    new capture (with the data folders moved out of Users\<SID>) is the fix.

    Needs Windows PowerShell 5.1 (the Windows OCR is a Windows Runtime class that PowerShell 7 does not load).

.PARAMETER Folder
    The folder of the images. Default: docs\images of the repository.
.PARAMETER Mask
    Cover the SIDs that the scan finds, then scan again.
.PARAMETER AllowNoManifest
    Do not fail for an image that has no manifest entry.

.EXAMPLE
    powershell.exe -NoProfile -File .\tools\guide-capture\Find-ImageIdentifiers.ps1
#>
param(
    [string]$Folder = (Join-Path (Split-Path (Split-Path $PSScriptRoot)) 'docs\images'),
    [switch]$Mask,
    [switch]$AllowNoManifest
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'IdentifierScan.ps1')
# With no owner name the scan would check nothing: it stops (exit 2) instead.
try { Assert-OwnerNamesConfigured } catch { "FAIL $($_.Exception.Message)"; exit 2 }
Add-Type -AssemblyName System.Runtime.WindowsRuntime
Add-Type -AssemblyName System.Drawing
$null = [Windows.Media.Ocr.OcrEngine, Windows.Foundation, ContentType = WindowsRuntime]
$null = [Windows.Graphics.Imaging.BitmapDecoder, Windows.Foundation, ContentType = WindowsRuntime]
$null = [Windows.Storage.StorageFile, Windows.Foundation, ContentType = WindowsRuntime]
$asTask = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object { $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' })[0]
function Await($Operation, [Type]$Type) { $task = $asTask.MakeGenericMethod($Type).Invoke($null, @($Operation)); $task.Wait(-1) | Out-Null; $task.Result }
$engine = [Windows.Media.Ocr.OcrEngine]::TryCreateFromUserProfileLanguages()
if (-not $engine) { 'FAIL The Windows OCR has no language for this user. The scan cannot run.'; exit 2 }
$patterns = @(Get-IdentifierPatterns -UsersFolder)

# The words of one image as the OCR reads them at a multiple of its size.
function Read-Words([string]$Path, [double]$Scale) {
    $big = Join-Path $env:TEMP ('ocr-' + [guid]::NewGuid().ToString('N') + '.png')
    $src = [System.Drawing.Image]::FromFile($Path)
    try {
        $bmp = New-Object System.Drawing.Bitmap ([int]($src.Width * $Scale)), ([int]($src.Height * $Scale))
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $g.DrawImage($src, 0, 0, $bmp.Width, $bmp.Height)
        $g.Dispose()
        $bmp.Save($big, [System.Drawing.Imaging.ImageFormat]::Png)
        $bmp.Dispose()
    } finally { $src.Dispose() }
    try {
        $file = Await ([Windows.Storage.StorageFile]::GetFileFromPathAsync($big)) ([Windows.Storage.StorageFile])
        $stream = Await ($file.OpenAsync([Windows.Storage.FileAccessMode]::Read)) ([Windows.Storage.Streams.IRandomAccessStream])
        $decoder = Await ([Windows.Graphics.Imaging.BitmapDecoder]::CreateAsync($stream)) ([Windows.Graphics.Imaging.BitmapDecoder])
        $bitmap = Await ($decoder.GetSoftwareBitmapAsync()) ([Windows.Graphics.Imaging.SoftwareBitmap])
        $result = Await ($engine.RecognizeAsync($bitmap)) ([Windows.Media.Ocr.OcrResult])
        $stream.Dispose()
        foreach ($line in $result.Lines) { , @($line.Words | ForEach-Object { [pscustomobject]@{ Text = $_.Text; X = $_.BoundingRect.X / $Scale; Y = $_.BoundingRect.Y / $Scale; W = $_.BoundingRect.Width / $Scale; H = $_.BoundingRect.Height / $Scale } }) }
    } finally { Remove-Item $big -Force -ErrorAction SilentlyContinue }
}

# The SID of an account has the form S-1-5-21-<number>-<number>-<number>-<number>. The OCR changes a character now and then (a 5 for an S, an e for a 9), so the match is
# loose. A line is a SID line when one of its words holds the prefix S-1-5-21, a run of the digits that the lab SIDs start with, or the relative id at the end of a
# path. In such a line each word that looks like a part of a SID is covered: the text from S-1-5-21 up to the next backslash, a group of letters and digits that dashes
# join, and a relative id. The date and the time of a run folder (20261129-203640) are no part of a SID.
$prefix = [regex]'(?i)S[-\s]?[1Il][-\s]?[5S][-\s]?2[1Il](?:-[0-9A-Za-z]{2,})*-?'
$strong = [regex]'(?i)S[-\s]?[1Il][-\s]?[5S][-\s]?2[1Il]|(?<![0-9])(?:1654\d|2800\d{2}|1386\d{2,}|28[0-9a-z]{2,4}3949)|(?<![0-9])1[1Il]06(?=[\\/]|$)|\\S-[1Il]-'
# Only a group of digits (a sub-authority has nine or ten digits) joins the mask: a GUID has letters and shorter groups, and stays readable.
$dashGroup = [regex]'^-?(?:[0-9]{6,}-)+[0-9]*$'
$runStamp = [regex]'20\d{6}-\d{6}'
$relativeId = [regex]'^-?1[1Il]06(?=[\\/]|$)'

# The colour of the background of a bar: the median of each channel over the strips of three pixels above and below the bar (outside the text rows).
function Get-BackgroundColor($Image, [int]$X, [int]$Y, [int]$W, [int]$H) {
    $r = New-Object System.Collections.Generic.List[int]; $g = New-Object System.Collections.Generic.List[int]; $b = New-Object System.Collections.Generic.List[int]
    foreach ($row in (($Y - 3)..($Y - 1)) + (($Y + $H)..($Y + $H + 2))) {
        if ($row -lt 0 -or $row -ge $Image.Height) { continue }
        for ($col = $X; $col -lt $X + $W; $col += 2) {
            if ($col -lt 0 -or $col -ge $Image.Width) { continue }
            $px = $Image.GetPixel($col, $row); $r.Add($px.R); $g.Add($px.G); $b.Add($px.B)
        }
    }
    if ($r.Count -eq 0) { return [System.Drawing.Color]::White }
    $median = { param($list) $s = @($list | Sort-Object); $s[[int][Math]::Floor($s.Count / 2)] }
    [System.Drawing.Color]::FromArgb((& $median $r), (& $median $g), (& $median $b))
}

# One scan of all images. Returns the number of findings; fills $script:Hits (file name to the places of the SIDs that the words give).
function Invoke-Scan {
    $count = 0
    $script:Hits = @{}
    $manifest = $null
    $manifestFile = Join-Path $Folder 'text-manifest.json'
    if (Test-Path -LiteralPath $manifestFile) { $manifest = Get-Content -LiteralPath $manifestFile -Raw | ConvertFrom-Json }
    foreach ($file in Get-ChildItem $Folder -Filter *.png) {
        if (-not $AllowNoManifest -and -not ($manifest -and $manifest.PSObject.Properties[$file.Name])) { $count++; "NOMANIFEST $($file.Name): no entry in text-manifest.json, so the image has no capture text to check"; }
        try {
            # The OCR reads other characters at other sizes, so each image is read at six sizes and the findings of all of them count.
            $lines = @(foreach ($scale in 1, 1.5, 2, 2.5, 3, 4) { Read-Words $file.FullName $scale })
        }
        catch { $count++; "UNREADABLE $($file.Name): $($_.Exception.Message)"; continue }
        if ($lines.Count -eq 0) { $count++; "UNREADABLE $($file.Name): the OCR found no text"; continue }
        $hits = New-Object System.Collections.Generic.List[object]
        foreach ($words in $lines) {
            $text = ($words | ForEach-Object { $_.Text }) -join ' '
            $kinds = @(Find-IdentifierKinds $text $patterns)
            if (-not $strong.IsMatch($text) -and $kinds.Count -eq 0) { continue }
            $count++
            "FOUND $($file.Name): $(if ($kinds.Count) { $kinds -join ', ' } else { 'Sid (loose match)' }) in a line of $($words.Count) words"
            foreach ($w in $words) {
                $m = $prefix.Match($w.Text)
                if ($m.Success -and $strong.IsMatch($w.Text)) {
                    $end = $m.Index + $m.Length
                    $from = $w.W * $m.Index / [Math]::Max(1, $w.Text.Length)
                    $to = $w.W * $end / [Math]::Max(1, $w.Text.Length)
                    $hits.Add([pscustomobject]@{ X = $w.X + $from; Y = $w.Y; W = $to - $from; H = $w.H })
                }
                elseif ($relativeId.IsMatch($w.Text)) { $hits.Add([pscustomobject]@{ X = $w.X; Y = $w.Y; W = $w.W * 4 / [Math]::Max(4, $w.Text.Length); H = $w.H }) }
                elseif ($dashGroup.IsMatch($w.Text) -and -not $runStamp.IsMatch($w.Text)) { $hits.Add([pscustomobject]@{ X = $w.X; Y = $w.Y; W = $w.W; H = $w.H }) }
            }
        }
        if ($hits.Count -gt 0) { $script:Hits[$file.FullName] = $hits }
    }
    $count
}

$found = Invoke-Scan
if ($Mask -and $script:Hits.Count -gt 0) {
    foreach ($path in @($script:Hits.Keys)) {
        $bytes = [System.IO.File]::ReadAllBytes($path)
        $ms = New-Object System.IO.MemoryStream (, $bytes)
        $img = New-Object System.Drawing.Bitmap ([System.Drawing.Image]::FromStream($ms))
        $g = [System.Drawing.Graphics]::FromImage($img)
        foreach ($h in $script:Hits[$path]) {
            $x = [int][Math]::Max(0, [Math]::Floor($h.X) - 2); $y = [int][Math]::Max(0, [Math]::Floor($h.Y) - 1)
            $w = [int][Math]::Min($img.Width - $x, [Math]::Ceiling($h.W) + 4); $hgt = [int][Math]::Min($img.Height - $y, [Math]::Ceiling($h.H) + 2)
            $brush = New-Object System.Drawing.SolidBrush (Get-BackgroundColor $img $x $y $w $hgt)
            $g.FillRectangle($brush, $x, $y, $w, $hgt)
            $brush.Dispose()
        }
        $g.Dispose()
        $img.Save($path + '.new', [System.Drawing.Imaging.ImageFormat]::Png)
        $img.Dispose(); $ms.Dispose()
        Move-Item -LiteralPath ($path + '.new') -Destination $path -Force
        "MASK $(Split-Path $path -Leaf): $($script:Hits[$path].Count) bar(s)"
    }
    'Scan again after the masks:'
    $found = Invoke-Scan
}
if ($found -gt 0) { "$found finding(s). The scan fails." ; exit 1 }
'No identifier found in the images. The OCR does not read every small line; the manifest of the capture covers the rest.'
