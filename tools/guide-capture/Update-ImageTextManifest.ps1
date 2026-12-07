<#
.SYNOPSIS
    Collects the screen texts that the capture wrote beside each image (<image>.png.uia.json) into the manifest docs\images\text-manifest.json.

.DESCRIPTION
    A capture run writes, for each image that it saves, the texts that the UI Automation tree showed inside the image (ApdUiDriver.ps1, Save-Shot). The manifest keeps the
    texts of the Light images that stand in docs\images. A test compares the manifest with the list of banned words (TooltipScanner.Banned), so an image that still shows
    removed wording is found without OCR. The script fails when a text holds an identifier (IdentifierScan.ps1), and it lists a docs image that has no entry.

    Each entry holds the SHA-256 hash of the PNG that it describes. The sidecar of a capture holds the hash of the image as the capture saved it, and the script takes a sidecar
    only when that hash equals the hash of the file in docs\images. So a PNG that is replaced later, or a sidecar of another run, is found: the script lists each entry whose hash
    differs from its file and exits with 1. A test (EveryGuideImageHasTheTextsThatTheCaptureRecordedAndNoOtherEntryExists) recomputes every hash.

.PARAMETER Source
    The folders of the capture runs (searched with all subfolders). A sidecar in a Dark folder is ignored.
.PARAMETER Images
    The folder of the images. Default: docs\images of the repository.
.PARAMETER Manifest
    The manifest file. Default: text-manifest.json in the image folder.
.PARAMETER Baseline
    Write the hash of the file for each entry that has no hash yet (the entries of the captures that were made before the manifest held hashes). Use it once; a new capture
    always records its own hash. A hash of the file proves that the text belongs to that picture only when both come from the same capture, so the baseline refuses an entry
    that has no capture time, and an entry whose capture time is more than -BaselineToleranceMinutes away from the write time of its image (the text is older or newer than the
    picture). The run then lists these entries and writes nothing. An entry that a baseline hashed holds Origin 'baseline'; an entry from a sidecar holds Origin 'capture'.
.PARAMETER BaselineToleranceMinutes
    The largest distance between the capture time of the texts and the write time of the image for a baseline. Default: 5.
#>
param(
    [string[]]$Source = @(),
    [switch]$Baseline,
    [int]$BaselineToleranceMinutes = 5,
    [string]$Images = (Join-Path (Split-Path (Split-Path $PSScriptRoot)) 'docs\images'),
    [string]$Manifest
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'IdentifierScan.ps1')
# A scan with no owner name checks nothing, so the run stops.
Assert-OwnerNamesConfigured
if (-not $Manifest) { $Manifest = Join-Path $Images 'text-manifest.json' }
$patterns = Get-IdentifierPatterns -UsersFolder
$entries = [ordered]@{}
if (Test-Path -LiteralPath $Manifest) {
    $old = Get-Content -LiteralPath $Manifest -Raw | ConvertFrom-Json
    foreach ($p in $old.PSObject.Properties) { $entries[$p.Name] = $p.Value }
}
$added = 0
foreach ($folder in $Source) {
    foreach ($side in Get-ChildItem -LiteralPath $folder -Recurse -Filter '*.png.uia.json' -File) {
        if ($side.FullName -match '[\\/]dark[\\/]') { continue }
        $name = $side.Name -replace '\.uia\.json$', ''
        if (-not (Test-Path -LiteralPath (Join-Path $Images $name))) { continue }
        $data = Get-Content -LiteralPath $side.FullName -Raw | ConvertFrom-Json
        $fileHash = (Get-FileHash -LiteralPath (Join-Path $Images $name) -Algorithm SHA256).Hash
        if (-not $data.Sha256) { throw "The sidecar of $name holds no hash of the image. Capture the image again." }
        if ($data.Sha256 -ne $fileHash) { throw "The sidecar of $name describes another file than the image in $Images (hash $($data.Sha256) against $fileHash). Copy the image and its sidecar from the same run." }
        foreach ($text in @($data.Texts)) {
            $kinds = @(Find-IdentifierKinds $text $patterns)
            if ($kinds.Count -gt 0) { throw "The texts of $name hold an identifier ($($kinds -join ', '))." }
        }
        $entries[$name] = [ordered]@{ Sha256 = $data.Sha256; Captured = $data.Captured; Origin = 'capture'; Texts = @($data.Texts) }
        $added++
    }
}
$sorted = [ordered]@{}
$refused = New-Object System.Collections.Generic.List[string]
foreach ($k in ($entries.Keys | Sort-Object)) {
    $entry = $entries[$k]
    $file = Join-Path $Images $k
    if ($Baseline -and -not $entry.Sha256 -and (Test-Path -LiteralPath $file)) {
        $written = (Get-Item -LiteralPath $file).LastWriteTime
        $captured = [datetime]::MinValue
        if (-not $entry.Captured -or -not [datetime]::TryParse([string]$entry.Captured, [ref]$captured)) { $refused.Add("$k (no capture time)") }
        elseif ([math]::Abs(($written - $captured).TotalMinutes) -gt $BaselineToleranceMinutes) {
            $refused.Add("$k (texts captured $($captured.ToString('s')), image written $($written.ToString('s')): the text is " + $(if ($captured -lt $written) { 'older' } else { 'newer' }) + ' than the image)')
        }
        else { $entry = [ordered]@{ Sha256 = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash; Captured = $entry.Captured; Origin = 'baseline'; Texts = @($entry.Texts) } }
    }
    # An entry that holds a hash and no origin was baselined (the hash was taken from the file).
    elseif ($entry.Sha256 -and -not $entry.Origin) { $entry = [ordered]@{ Sha256 = $entry.Sha256; Captured = $entry.Captured; Origin = 'baseline'; Texts = @($entry.Texts) } }
    $sorted[$k] = $entry
}
if ($refused.Count -gt 0) {
    "The baseline refuses $($refused.Count) entr$(if ($refused.Count -eq 1) { 'y' } else { 'ies' }); capture these images again so that the text and the hash come from the same capture. Nothing is written."
    $refused | ForEach-Object { "  $_" }
    exit 1
}
# UTF-8 with no byte order mark and LF line ends: the same bytes on every host (Windows PowerShell 5.1 writes a mark and CRLF by default).
[System.IO.File]::WriteAllText($Manifest, (($sorted | ConvertTo-Json -Depth 5) -replace "`r`n", "`n") + "`n", (New-Object System.Text.UTF8Encoding $false))
"manifest entries: $($sorted.Count) ($added from this run)"
$missing = @(Get-ChildItem -LiteralPath $Images -Filter *.png | Where-Object { -not $sorted.Contains($_.Name) } | ForEach-Object { $_.Name })
if ($missing.Count -gt 0) { "No entry for $($missing.Count) image(s): $($missing -join ', ')"; exit 1 }
# An entry whose hash is not the hash of its file describes another image: the image changed after the capture, or the entry never had a hash.
$bad = @($sorted.Keys | Where-Object {
    $file = Join-Path $Images $_
    (Test-Path -LiteralPath $file) -and (-not $sorted[$_].Sha256 -or $sorted[$_].Sha256 -ne (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash)
})
if ($bad.Count -gt 0) { "The hash of $($bad.Count) image(s) differs from the entry (or the entry has no hash): $($bad -join ', ')"; exit 1 }
