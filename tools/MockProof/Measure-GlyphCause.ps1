<#
.SYNOPSIS
    For each region that Find-Regions.ps1 lists, counts the differing pixels that stay when the text is drawn with its glyphs on quarter
    pixels (Run-MockProof.ps1 -QuarterGlyphs), and writes the result into the csv file of the region list.
.DESCRIPTION
    -Variants are the folders of the runs with -QuarterGlyphs, one for each shift of the line starts. For each region the script takes the
    box of the region and counts in it the pixels that differ from the mock in each run. Left is the smallest of these counts, and LeftShare is
    it in percent of the pixels of the region. Left = 0 shows that the whole region comes from the positions of the glyphs.
#>
param(
    [Parameter(Mandatory)][string]$Regions,
    [Parameter(Mandatory)][string[]]$Variants,
    [string]$Mocks = (Join-Path $HOME 'Downloads\mockup-inputs\apd-redesign\visuals'),
    [string[]]$Windows = @(),
    [int]$Tolerance = 24
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing.Common
if (-not ('GlyphCause' -as [type])) {
    $references = @([System.Drawing.Bitmap].Assembly.Location, [System.Drawing.Rectangle].Assembly.Location, 'System.Runtime', 'System.Runtime.InteropServices') +
        @(Get-ChildItem (Split-Path ([object].Assembly.Location)) -Filter System.Private.Windows*.dll | ForEach-Object FullName)
    Add-Type -ReferencedAssemblies $references -TypeDefinition @'
using System; using System.Drawing; using System.Drawing.Imaging; using System.Runtime.InteropServices;
public sealed class GlyphCause {
    readonly int[] pixels; public readonly int W, H;
    public GlyphCause(string path) {
        using (var b = new Bitmap(path)) {
            W = b.Width; H = b.Height; pixels = new int[W * H];
            var data = b.LockBits(new Rectangle(0, 0, W, H), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            for (int y = 0; y < H; y++) Marshal.Copy(data.Scan0 + y * data.Stride, pixels, y * W, W);
            b.UnlockBits(data);
        }
    }
    public int Count(GlyphCause other, int left, int top, int x, int y, int w, int h, int tolerance) {
        int n = 0;
        for (int j = y; j < y + h; j++) for (int i = x; i < x + w; i++) {
            int a = pixels[(top + j) * W + left + i], b = other.pixels[(top + j) * W + left + i];
            if (Math.Max(Math.Abs(((a >> 16) & 255) - ((b >> 16) & 255)), Math.Max(Math.Abs(((a >> 8) & 255) - ((b >> 8) & 255)), Math.Abs((a & 255) - (b & 255)))) > tolerance) n++;
        }
        return n;
    }
}
'@
}
$boxes = @{}
foreach ($entry in $Windows) { $name, $box = $entry.Split('='); $boxes[$name] = @($box.Split(',') | ForEach-Object { [int]$_ }) }
foreach ($file in Get-ChildItem -LiteralPath $Regions -Filter regions-*.csv) {
    $name = $file.BaseName -replace '^regions-'
    $screen = $name -replace '-(light|dark)$'
    $left = 0; $top = 0
    if ($boxes[$screen]) { $left, $top = $boxes[$screen][0, 1] }
    $mock = [GlyphCause]::new((Join-Path $Mocks "$name.png"))
    $runs = @($Variants | ForEach-Object { [GlyphCause]::new((Join-Path $_ "$name.png")) })
    $rows = Import-Csv $file.FullName
    foreach ($row in $rows) {
        $best = [int]::MaxValue
        foreach ($run in $runs) { $best = [Math]::Min($best, $mock.Count($run, $left, $top, [int]$row.X, [int]$row.Y, [int]$row.W, [int]$row.H, $Tolerance)) }
        $row | Add-Member -Force NoteProperty Left $best
        $row | Add-Member -Force NoteProperty LeftShare ([int][Math]::Round(100.0 * $best / [int]$row.Pixels))
    }
    $rows | Export-Csv $file.FullName -NoTypeInformation
    '{0}: {1} regions, {2} gone, {3} with at most a tenth left, {4} with more left' -f $name, $rows.Count, @($rows | Where-Object { $_.Left -eq 0 }).Count,
        @($rows | Where-Object { $_.Left -gt 0 -and $_.LeftShare -le 10 }).Count, @($rows | Where-Object { $_.LeftShare -gt 10 }).Count
}
