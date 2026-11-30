<#
.SYNOPSIS
    Finds the connected regions of differing pixels of each pair of a mock image and a rendered image, enlarges each region into contact
    sheets and measures it, so that a reviewer can classify every region.
.DESCRIPTION
    A pixel differs when a color channel differs by more than -Tolerance, the same rule as the overlay of Compare-Mock.ps1. Differing pixels
    that are at most -Merge pixels apart make one region.

    Output in -OutDir: regions-<screen>-<theme>.csv with one line per region, and sheet-<screen>-<theme>-<page>.png. A sheet shows for each
    region the mock above and the rendered image below, enlarged, with its number and its measures.

    The measures, over the box of the region with a rim of 3 pixels:
      Shift     the whole-pixel move (x,y) of the rendered image that brings its luminance closest to the mock; 0,0 when no move helps.
      Gain      the part of the luminance difference that this move removes, in percent.
      Flat      the number of differing pixels that stand in an area of one color in both images (3 x 3 neighbors within 6 levels).
      FlatDiff  the largest channel difference among those pixels: a fill or a color that is not the same.
      Ink       how the box of the drawn pixels (those that differ from the most frequent color of the crop) differs: left, top, right,
                bottom in pixels, rendered minus mock.
      Weight    the drawn darkness of the rendered crop in percent of the mock crop (sum of the luminance distance from the main color).
      Hint      the class that the measures suggest. It is a help for the review and not the verdict.

    -Only takes a pattern of hints: the sheets then hold only the regions whose hint matches; the csv files always hold every region.

    For a window over the main window, give -Windows "screen=left,top,width,height": only the window is compared. A fifth and sixth number
    give another left and top in the mock.
#>
param(
    [Parameter(Mandatory)][string]$Rendered,
    [Parameter(Mandatory)][string]$OutDir,
    [string]$Mocks = (Join-Path $HOME 'Downloads\mockup-inputs\apd-redesign\visuals'),
    [string[]]$Screens,
    [string[]]$Themes = @('light', 'dark'),
    [string[]]$Windows = @(),
    [int]$Tolerance = 24,
    [int]$Merge = 4,
    [int]$Zoom = 4,
    [string]$Only,
    [switch]$NoSheets
)
$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Force $OutDir | Out-Null
Add-Type -AssemblyName System.Drawing.Common
if (-not ('MockRegions' -as [type])) {
    $references = @([System.Drawing.Bitmap].Assembly.Location, [System.Drawing.Rectangle].Assembly.Location, [System.Drawing.Color].Assembly.Location,
            'System.Runtime', 'System.Runtime.InteropServices', 'System.Collections', 'System.Linq') +
        @(Get-ChildItem (Split-Path ([object].Assembly.Location)) -Filter System.Private.Windows*.dll | ForEach-Object FullName)
    Add-Type -ReferencedAssemblies $references -TypeDefinition @'
using System; using System.Collections.Generic; using System.Drawing; using System.Drawing.Drawing2D; using System.Drawing.Imaging;
using System.Drawing.Text; using System.Runtime.InteropServices; using System.Text;
public class Region_ {
    public int Id, X, Y, W, H, Pixels, ShiftX, ShiftY, Gain, Flat, FlatDiff, InkL, InkT, InkR, InkB, Weight, MaxDiff;
    public string Hint;
}
public sealed class Picture {
    public int W, H; public int[] P;
    public static Picture Load(string path, int x, int y, int w, int h) {
        using (var b = new Bitmap(path)) {
            if (w <= 0) { w = b.Width; h = b.Height; x = 0; y = 0; }
            var all = new int[b.Width * b.Height];
            var data = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            for (int row = 0; row < b.Height; row++) Marshal.Copy(data.Scan0 + row * data.Stride, all, row * b.Width, b.Width);
            b.UnlockBits(data);
            var p = new Picture { W = w, H = h, P = new int[w * h] };
            for (int j = 0; j < h; j++) for (int i = 0; i < w; i++) {
                int sx = x + i, sy = y + j;
                p.P[j * w + i] = sx >= 0 && sy >= 0 && sx < b.Width && sy < b.Height ? all[sy * b.Width + sx] : unchecked((int)0xffff00ff);
            }
            return p;
        }
    }
    public int At(int x, int y) { x = Math.Max(0, Math.Min(W - 1, x)); y = Math.Max(0, Math.Min(H - 1, y)); return P[y * W + x]; }
}
public static class MockRegions {
    static int Diff(int a, int b) { return Math.Max(Math.Abs(((a >> 16) & 255) - ((b >> 16) & 255)), Math.Max(Math.Abs(((a >> 8) & 255) - ((b >> 8) & 255)), Math.Abs((a & 255) - (b & 255)))); }
    static int Lum(int a) { return (((a >> 16) & 255) * 3 + ((a >> 8) & 255) * 6 + (a & 255)) / 10; }
    static bool IsFlat(Picture p, int x, int y) { int c = p.At(x, y); for (int j = -1; j <= 1; j++) for (int i = -1; i <= 1; i++) if (Diff(c, p.At(x + i, y + j)) > 6) return false; return true; }

    public static List<Region_> Find(Picture m, Picture r, int tolerance, int merge) {
        int w = m.W, h = m.H; var diff = new bool[w * h]; var label = new int[w * h];
        for (int i = 0; i < w * h; i++) diff[i] = Diff(m.P[i], r.P[i]) > tolerance;
        var regions = new List<Region_>(); var stack = new Stack<int>();
        for (int start = 0; start < w * h; start++) {
            if (!diff[start] || label[start] != 0) continue;
            int id = regions.Count + 1, x0 = w, y0 = h, x1 = 0, y1 = 0, count = 0;
            label[start] = id; stack.Push(start);
            while (stack.Count > 0) {
                int at = stack.Pop(), x = at % w, y = at / w; count++;
                x0 = Math.Min(x0, x); y0 = Math.Min(y0, y); x1 = Math.Max(x1, x); y1 = Math.Max(y1, y);
                for (int j = -merge; j <= merge; j++) for (int i = -merge; i <= merge; i++) {
                    int nx = x + i, ny = y + j; if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                    int n = ny * w + nx; if (diff[n] && label[n] == 0) { label[n] = id; stack.Push(n); }
                }
            }
            regions.Add(new Region_ { Id = id, X = x0, Y = y0, W = x1 - x0 + 1, H = y1 - y0 + 1, Pixels = count });
        }
        regions.Sort((a, b) => a.Y / 24 != b.Y / 24 ? a.Y.CompareTo(b.Y) : a.X.CompareTo(b.X));
        for (int k = 0; k < regions.Count; k++) { regions[k].Id = k + 1; Measure(m, r, regions[k], tolerance); }
        return regions;
    }

    static void Measure(Picture m, Picture r, Region_ g, int tolerance) {
        const int rim = 3;
        int x0 = g.X - rim, y0 = g.Y - rim, x1 = g.X + g.W + rim, y1 = g.Y + g.H + rim;
        long zero = 0, best = long.MaxValue; int bx = 0, by = 0;
        for (int dy = -3; dy <= 3; dy++) for (int dx = -3; dx <= 3; dx++) {
            long sum = 0;
            for (int y = y0; y < y1; y++) for (int x = x0; x < x1; x++) sum += Math.Abs(Lum(m.At(x, y)) - Lum(r.At(x - dx, y - dy)));
            if (dx == 0 && dy == 0) zero = sum;
            if (sum < best) { best = sum; bx = dx; by = dy; }
        }
        // A move counts only when it removes a clear part of the difference; the move is the one that the rendered image needs.
        g.Gain = zero == 0 ? 0 : (int)Math.Round(100.0 * (zero - best) / zero);
        if (g.Gain < 15) { bx = 0; by = 0; }
        g.ShiftX = bx; g.ShiftY = by;
        for (int y = g.Y; y < g.Y + g.H; y++) for (int x = g.X; x < g.X + g.W; x++) {
            int d = Diff(m.At(x, y), r.At(x, y)); g.MaxDiff = Math.Max(g.MaxDiff, d);
            if (d > tolerance && IsFlat(m, x, y) && IsFlat(r, x, y)) { g.Flat++; g.FlatDiff = Math.Max(g.FlatDiff, d); }
        }
        var counts = new Dictionary<int, int>();
        for (int y = y0; y < y1; y++) for (int x = x0; x < x1; x++) { int c = m.At(x, y); int n; counts.TryGetValue(c, out n); counts[c] = n + 1; }
        int ground = 0, most = 0; foreach (var pair in counts) if (pair.Value > most) { most = pair.Value; ground = pair.Key; }
        int[] a = InkBox(m, ground, x0, y0, x1, y1), b = InkBox(r, ground, x0, y0, x1, y1);
        if (a != null && b != null) { g.InkL = b[0] - a[0]; g.InkT = b[1] - a[1]; g.InkR = b[2] - a[2]; g.InkB = b[3] - a[3]; }
        g.Weight = a == null || a[4] == 0 ? 0 : (int)Math.Round(100.0 * (b == null ? 0 : b[4]) / a[4]);
        bool moved = bx != 0 || by != 0;
        g.Hint = moved ? "shift" : g.Flat > 6 && g.FlatDiff > tolerance ? "flat-color" : a == null || b == null ? "missing"
            : Math.Abs(g.InkL) > 1 || Math.Abs(g.InkT) > 1 || Math.Abs(g.InkR) > 1 || Math.Abs(g.InkB) > 1 ? "extent"
            : g.Weight < 85 || g.Weight > 118 ? "weight" : "edge-only";
    }

    static int[] InkBox(Picture p, int ground, int x0, int y0, int x1, int y1) {
        int l = int.MaxValue, t = int.MaxValue, rr = int.MinValue, bb = int.MinValue, sum = 0;
        for (int y = y0; y < y1; y++) for (int x = x0; x < x1; x++) {
            int c = p.At(x, y);
            if (Diff(c, ground) > 40) { l = Math.Min(l, x); t = Math.Min(t, y); rr = Math.Max(rr, x); bb = Math.Max(bb, y); }
            sum += Math.Abs(Lum(c) - Lum(ground));
        }
        return l == int.MaxValue ? null : new[] { l, t, rr, bb, sum };
    }

    static Bitmap Cut(Picture p, int x0, int y0, int w, int h) {
        var pixels = new int[w * h];
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) pixels[y * w + x] = p.At(x0 + x, y0 + y) | unchecked((int)0xff000000);
        var b = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        var data = b.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        for (int y = 0; y < h; y++) Marshal.Copy(pixels, y * w, data.Scan0 + y * data.Stride, w);
        b.UnlockBits(data); return b;
    }

    // Tiles stand from left to right in rows; a new page starts when the next row does not fit.
    public static int Sheets(Picture m, Picture r, List<Region_> regions, string prefix, int zoom) {
        const int width = 1800, height = 1800, label = 14, gap = 6, pad = 5, widest = 220;
        int page = 0, x = gap, y = gap, row = 0; Bitmap sheet = null; Graphics gr = null;
        var font = new Font("Consolas", 8f);
        Action save = () => { if (sheet == null) return; int used = Math.Min(height, y + row + gap); using (var cut = sheet.Clone(new Rectangle(0, 0, width, used), sheet.PixelFormat)) cut.Save(prefix + "-" + page.ToString("00") + ".png", ImageFormat.Png); gr.Dispose(); sheet.Dispose(); sheet = null; };
        foreach (var g in regions) {
            // A wide region is cut into pieces, so that every piece stays enlarged.
            int pieces = (g.W + 2 * pad + widest - 1) / widest;
            for (int piece = 0; piece < pieces; piece++) {
                int cx = g.X - pad + piece * widest, cy = g.Y - pad;
                int cw = Math.Max(24, Math.Min(widest, g.X + g.W + pad - cx)), ch = Math.Min(200, g.H + 2 * pad);
                int z = ch * 2 * zoom + label * 2 + 8 > height - 2 * gap ? 2 : zoom;
                int tw = Math.Max(cw * z, 150), th = label * 2 + ch * z * 2 + 4;
                if (x + tw + gap > width) { x = gap; y += row + gap; row = 0; }
                if (sheet == null || y + th + gap > height) {
                    save(); page++; sheet = new Bitmap(width, height); gr = Graphics.FromImage(sheet); gr.Clear(Color.FromArgb(255, 120, 120, 120));
                    gr.InterpolationMode = InterpolationMode.NearestNeighbor; gr.PixelOffsetMode = PixelOffsetMode.Half; gr.TextRenderingHint = TextRenderingHint.SingleBitPerPixelGridFit;
                    x = gap; y = gap; row = 0;
                }
                gr.DrawString("#" + g.Id + (pieces > 1 ? "." + (piece + 1) : "") + " " + g.X + "," + g.Y + " " + g.W + "x" + g.H, font, Brushes.White, x, y);
                gr.DrawString(g.Hint + " s" + g.ShiftX + "," + g.ShiftY + " g" + g.Gain + " f" + g.FlatDiff + " w" + g.Weight, font, Brushes.Yellow, x, y + label - 2);
                using (var a = Cut(m, cx, cy, cw, ch)) gr.DrawImage(a, new Rectangle(x, y + label * 2, cw * z, ch * z), new Rectangle(0, 0, cw, ch), GraphicsUnit.Pixel);
                using (var b = Cut(r, cx, cy, cw, ch)) gr.DrawImage(b, new Rectangle(x, y + label * 2 + ch * z + 4, cw * z, ch * z), new Rectangle(0, 0, cw, ch), GraphicsUnit.Pixel);
                x += tw + gap; row = Math.Max(row, th);
            }
        }
        save(); font.Dispose(); return page;
    }
}
'@
}
$boxes = @{}
foreach ($entry in $Windows) { $name, $box = $entry.Split('='); $boxes[$name] = @($box.Split(',') | ForEach-Object { [int]$_ }) }
if (-not $Screens) { $Screens = Get-ChildItem -LiteralPath $Rendered -Filter *-light.png | ForEach-Object { $_.BaseName -replace '-light$' } | Where-Object { Test-Path (Join-Path $Mocks "$_-light.png") } }
foreach ($screen in $Screens) {
    foreach ($theme in $Themes) {
        $built = Join-Path $Rendered "$screen-$theme.png"
        $mock = Join-Path $Mocks "$screen-$theme.png"
        if (-not (Test-Path -LiteralPath $built) -or -not (Test-Path -LiteralPath $mock)) { continue }
        $box = $boxes[$screen]
        if ($box) {
            $mx = if ($box.Count -ge 6) { $box[4] } else { $box[0] }
            $my = if ($box.Count -ge 6) { $box[5] } else { $box[1] }
            $a = [Picture]::Load($mock, $mx, $my, $box[2], $box[3]); $b = [Picture]::Load($built, $box[0], $box[1], $box[2], $box[3])
        }
        else { $a = [Picture]::Load($mock, 0, 0, 0, 0); $b = [Picture]::Load($built, 0, 0, 0, 0) }
        $regions = [MockRegions]::Find($a, $b, $Tolerance, $Merge)
        $regions | Select-Object Id, X, Y, W, H, Pixels, ShiftX, ShiftY, Gain, Flat, FlatDiff, InkL, InkT, InkR, InkB, Weight, MaxDiff, Hint |
            Export-Csv (Join-Path $OutDir "regions-$screen-$theme.csv") -NoTypeInformation
        $pages = 0
        Get-ChildItem -LiteralPath $OutDir -Filter "sheet-$screen-$theme-??.png" | Remove-Item
        if (-not $NoSheets) {
            $shown = [System.Collections.Generic.List[Region_]]::new()
            foreach ($region in $regions) { if (-not $Only -or $region.Hint -match $Only) { $shown.Add($region) } }
            $pages = [MockRegions]::Sheets($a, $b, $shown, (Join-Path $OutDir "sheet-$screen-$theme"), $Zoom)
        }
        $hints = $regions | Group-Object Hint | Sort-Object Name | ForEach-Object { "$($_.Name)=$($_.Count)" }
        "$screen-$theme regions=$($regions.Count) pages=$pages $($hints -join ' ')"
    }
}
