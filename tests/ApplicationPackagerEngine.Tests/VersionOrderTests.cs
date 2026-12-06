using System.Diagnostics;
using ApplicationPackagerEngine.Services;
using ApplicationPackagerEngine.Services.Wsus;
using ApplicationPackagerUI.Models;
using ApplicationPackagerUI.Services;

namespace ApplicationPackagerEngine.Tests;

/// <summary>Version texts are ordered by number: "3.7.4" before "3.9.13" before "3.15.2".</summary>
public sealed class VersionOrderTests
{
    [Fact]
    public void ListsAreOrderedByNumberAcrossLengthsAndSuffixes() =>
        Assert.Equal(["", "unknown", "3", "3.7.4", "3.9.13", "3.15", "3.15.2", "3.15.2-x64", "3.15.2.1", "31"],
            new[] { "3.15.2-x64", "31", "3.7.4", "unknown", "3.15.2", "3", "", "3.15.2.1", "3.9.13", "3.15" }.Order(VersionOrder.Instance));

    [Fact]
    public void ANumberAboveInt32SortsByItsSize() =>
        Assert.Equal(["1.0.9", "1.0.2147483647", "1.0.2147483648", "1.0.20261204001", "1.0.20261205001", "1.1"],
            new[] { "1.0.20261205001", "1.1", "1.0.2147483648", "1.0.9", "1.0.20261204001", "1.0.2147483647" }.Order(VersionOrder.Instance));

    [Fact]
    public void TheSortKeyOrdersNumbersOfAnySize()
    {
        string[] ordered = ["0.0", "1.2", "1.10", "1.10.0.1", "1.99", "1.100", "1.2147483648", "1.99999999999999999999", "2.0"];
        var keys = ordered.Select(v => VersionNumber.TryParse(v)!.SortKey).ToList();

        Assert.Equal(keys, keys.Order(StringComparer.Ordinal));
        Assert.Equal(keys.Count, keys.Distinct().Count());
    }

    [Fact]
    public void TheGridColumnsSortByNumber()
    {
        var rows = new[] { "3.15.2", "3.7.4", "3.9.13" }.Select(v => new PackagerInfo { CurrentVersion = v, LatestVersion = v }).ToList();

        Assert.Equal(["3.7.4", "3.9.13", "3.15.2"], rows.OrderBy(r => r.CurrentVersionOrder).Select(r => r.CurrentVersion));
        Assert.Equal(["3.7.4", "3.9.13", "3.15.2"], rows.OrderBy(r => r.LatestVersionOrder).Select(r => r.LatestVersion));
    }

    [Fact]
    public void TheNewestAssemblyCacheFolderComesFirst() =>
        Assert.Equal([@"C:\gac\v4.0_10.0.26100.1__31bf3856ad364e35", @"C:\gac\v4.0_6.3.0.0__31bf3856ad364e35", @"C:\gac\v4.0_4.0.0.0__31bf3856ad364e35"],
            WsusApiProbe.NewestFirst([@"C:\gac\v4.0_4.0.0.0__31bf3856ad364e35", @"C:\gac\v4.0_10.0.26100.1__31bf3856ad364e35", @"C:\gac\v4.0_6.3.0.0__31bf3856ad364e35"]));

    [Fact]
    public void TheWindowsPowerShellReadingEqualsTheComparer()
    {
        string[] values = ["3.7.4", "3.15.2", "31", "3.15", "3.15.2-x64", "11.0.30+7", "140.17.0esr", "21.0.12.1.1", "3.15.2.2150.0", " 3.9.13 ", "v3.15.2", "3.15.2 (64-bit)", "unknown", "",
            "1.0.20261204001", "2147483648.0", "1.007.99999999999999999999999", "1..2", "1.2.3.4x.5",
            "2.5 beta", "2.5 Preview", "2.5  BETA  ", "2.5 beta 2", "2.5 RC1", "2.5 rc.2", "3.1.0 esr", "2.5-64-bit", "2.5 (64-bit)"];
        var script = Path.Combine(Path.GetTempPath(), "apkg-vercmp-" + Guid.NewGuid().ToString("N") + ".ps1");
        File.WriteAllText(script, VersionCompare.PowerShellFunction + Environment.NewLine
            + "foreach ($v in @(" + string.Join(",", values.Select(v => $"'{v}'")) + ")) { ConvertTo-ComparableVersion $v }");
        try
        {
            var start = new ProcessStartInfo("powershell.exe") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
            foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", script }) start.ArgumentList.Add(a);
            using var process = Process.Start(start)!;
            var lines = process.StandardOutput.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim());
            process.WaitForExit();

            var none = VersionNumber.TryParse("0.0")!.SortKey;
            Assert.Equal(values.Select(v => VersionCompare.Comparable(v)?.SortKey ?? none), lines);
        }
        finally { File.Delete(script); }
    }
}
