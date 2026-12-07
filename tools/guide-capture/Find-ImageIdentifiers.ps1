<#
.SYNOPSIS
    Reads the text of the guide images with the Windows OCR and finds the SID of the capture account in it. With -Mask it covers each SID with the colour of its background.

.DESCRIPTION
    A path that the app writes for a user has the form Users\<SID>. An image that shows such a path shows the SID of the account that ran the capture, and a public
    repository must not hold an identifier of that kind. Run this script on docs\images after every capture and before the commit. It reads each image at twice its
    size, lists each line that holds a SID (or a part of one that the OCR split) and exits with 1 when it finds one.

    With -Mask, each SID that the scan locates is covered by a bar with the background colour of the line, and the image is written again. The path before and after the
    SID stays readable. The OCR does not always give the place of a SID in a long path, so -Mask is a help and no proof: run the scan again after it, open each masked
    image, and cover a SID that is left by hand (a filled rectangle of the background colour). The scan must find nothing.

    Needs Windows PowerShell 5.1 (the Windows OCR is a Windows Runtime class that PowerShell 7 does not load).

.PARAMETER Folder
    The folder of the images. Default: docs\images of the repository.

.PARAMETER Mask
    Cover the SIDs that the scan finds.

.EXAMPLE
    powershell.exe -NoProfile -File .\tools\guide-capture\Find-ImageIdentifiers.ps1
#>
param(
    [string]$Folder = (Join-Path (Split-Path (Split-Path $PSScriptRoot)) 'docs\images'),
    [switch]$Mask
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Runtime.WindowsRuntime
Add-Type -AssemblyName System.Drawing
$null = [Windows.Media.Ocr.OcrEngine, Windows.Foundation, ContentType = WindowsRuntime]
$null = [Windows.Graphics.Imaging.BitmapDecoder, Windows.Foundation, ContentType = WindowsRuntime]
$null = [Windows.Storage.StorageFile, Windows.Foundation, ContentType = WindowsRuntime]
$asTask = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object { $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' })[0]
function Await($Operation, [Type]$Type) { $task = $asTask.MakeGenericMethod($Type).Invoke($null, @($Operation)); $task.Wait(-1) | Out-Null; $task.Result }
$engine = [Windows.Media.Ocr.OcrEngine]::TryCreateFromUserProfileLanguages()
if (-not $engine) { throw 'The Windows OCR has no language for this user.' }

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
$dashGroup = [regex]'^-?(?:[0-9A-Za-z]{3,}-)+[0-9A-Za-z]*$'
$runStamp = [regex]'20\d{6}-\d{6}'
$relativeId = [regex]'^-?1[1Il]06(?=[\\/]|$)'

$found = 0
foreach ($file in Get-ChildItem $Folder -Filter *.png) {
    # The OCR reads other characters at other sizes, so each image is read at six sizes and the findings of all of them count.
    $lines = @(foreach ($scale in 1, 1.5, 2, 2.5, 3, 4) { Read-Words $file.FullName $scale })
    $hits = New-Object System.Collections.Generic.List[object]
    foreach ($words in $lines) {
        $text = ($words | ForEach-Object { $_.Text }) -join ' '
        if (-not $strong.IsMatch($text)) { continue }
        $found++
        "SID  $($file.Name): $text"
        foreach ($w in $words) {
            $m = $prefix.Match($w.Text)
            if ($m.Success -and $strong.IsMatch($w.Text)) {
                # From the prefix to the end of the SID: up to the next backslash or slash.
                $end = $m.Index + $m.Length
                $from = $w.W * $m.Index / [Math]::Max(1, $w.Text.Length)
                $to = $w.W * $end / [Math]::Max(1, $w.Text.Length)
                $hits.Add([pscustomobject]@{ X = $w.X + $from; Y = $w.Y; W = $to - $from; H = $w.H })
            }
            elseif ($relativeId.IsMatch($w.Text)) {
                $hits.Add([pscustomobject]@{ X = $w.X; Y = $w.Y; W = $w.W * 4 / [Math]::Max(4, $w.Text.Length); H = $w.H })
            }
            elseif ($dashGroup.IsMatch($w.Text) -and ($w.Text -match '[0-9]{3}') -and -not $runStamp.IsMatch($w.Text) -and -not ($w.Text -match '^[A-Za-z]+-')) {
                $hits.Add([pscustomobject]@{ X = $w.X; Y = $w.Y; W = $w.W; H = $w.H })
            }
        }
    }
    if ($Mask -and $hits.Count -gt 0) {
        $bytes = [System.IO.File]::ReadAllBytes($file.FullName)
        $ms = New-Object System.IO.MemoryStream (, $bytes)
        $img = New-Object System.Drawing.Bitmap ([System.Drawing.Image]::FromStream($ms))
        $g = [System.Drawing.Graphics]::FromImage($img)
        foreach ($h in $hits) {
            $x = [int][Math]::Max(0, [Math]::Floor($h.X) - 2); $y = [int][Math]::Max(0, [Math]::Floor($h.Y) - 1)
            $w = [int][Math]::Min($img.Width - $x, [Math]::Ceiling($h.W) + 4); $hgt = [int][Math]::Min($img.Height - $y, [Math]::Ceiling($h.H) + 2)
            # The background colour: the pixel above the line, at the middle of the bar.
            $probe = $img.GetPixel([int][Math]::Min($img.Width - 1, $x + $w / 2), [int][Math]::Max(0, $y - 1))
            $brush = New-Object System.Drawing.SolidBrush $probe
            $g.FillRectangle($brush, $x, $y, $w, $hgt)
            $brush.Dispose()
        }
        $g.Dispose()
        $out = $file.FullName
        $img.Save($out + '.new', [System.Drawing.Imaging.ImageFormat]::Png)
        $img.Dispose(); $ms.Dispose()
        Move-Item -LiteralPath ($out + '.new') -Destination $out -Force
        "MASK $($file.Name): $($hits.Count) bar(s)"
    }
}
if ($found -gt 0 -and -not $Mask) { "$found line(s) with a SID."; exit 1 }
if ($found -eq 0) { 'No SID found in the images.' }
