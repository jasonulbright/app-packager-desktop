<#
.SYNOPSIS
    Collects the screen texts that the capture wrote beside each image (<image>.png.uia.json) into the manifest docs\images\text-manifest.json.

.DESCRIPTION
    A capture run writes, for each image that it saves, the texts that the UI Automation tree showed inside the image (ApdUiDriver.ps1, Save-Shot). The manifest keeps the
    texts of the Light images that stand in docs\images. A test compares the manifest with the list of banned words (TooltipScanner.Banned), so an image that still shows
    removed wording is found without OCR. The script fails when a text holds an identifier (IdentifierScan.ps1), and it lists a docs image that has no entry.

.PARAMETER Source
    The folders of the capture runs (searched with all subfolders). A sidecar in a Dark folder is ignored.
.PARAMETER Images
    The folder of the images. Default: docs\images of the repository.
.PARAMETER Manifest
    The manifest file. Default: text-manifest.json in the image folder.
#>
param(
    [Parameter(Mandatory)][string[]]$Source,
    [string]$Images = (Join-Path (Split-Path (Split-Path $PSScriptRoot)) 'docs\images'),
    [string]$Manifest
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'IdentifierScan.ps1')
if (-not $Manifest) { $Manifest = Join-Path $Images 'text-manifest.json' }
$patterns = Get-IdentifierPatterns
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
        foreach ($text in @($data.Texts)) {
            $kinds = @(Find-IdentifierKinds $text $patterns)
            if ($kinds.Count -gt 0) { throw "The texts of $name hold an identifier ($($kinds -join ', '))." }
        }
        $entries[$name] = [ordered]@{ Captured = $data.Captured; Texts = @($data.Texts) }
        $added++
    }
}
$sorted = [ordered]@{}
foreach ($k in ($entries.Keys | Sort-Object)) { $sorted[$k] = $entries[$k] }
Set-Content -LiteralPath $Manifest -Value ($sorted | ConvertTo-Json -Depth 5) -Encoding UTF8
"manifest entries: $($sorted.Count) ($added from this run)"
$missing = @(Get-ChildItem -LiteralPath $Images -Filter *.png | Where-Object { -not $sorted.Contains($_.Name) } | ForEach-Object { $_.Name })
if ($missing.Count -gt 0) { "No entry for $($missing.Count) image(s): $($missing -join ', ')"; exit 1 }
