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
        string[] values = ["3.7.4", "3.15.2", "31", "3.15", "3.15.2-x64", "11.0.30+7", "140.17.0esr", "21.0.12.1.1", "3.15.2.2150.0", " 3.9.13 ", "v3.15.2", "3.15.2 (64-bit)", "unknown", ""];
        var script = Path.Combine(Path.GetTempPath(), "apkg-vercmp-" + Guid.NewGuid().ToString("N") + ".ps1");
        File.WriteAllText(script, VersionCompare.PowerShellFunction + Environment.NewLine
            + "foreach ($v in @(" + string.Join(",", values.Select(v => $"'{v}'")) + ")) { [string](ConvertTo-ComparableVersion $v) }");
        try
        {
            var start = new ProcessStartInfo("powershell.exe") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
            foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", script }) start.ArgumentList.Add(a);
            using var process = Process.Start(start)!;
            var lines = process.StandardOutput.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim());
            process.WaitForExit();

            Assert.Equal(values.Select(v => VersionCompare.Comparable(v)?.ToString() ?? "0.0.0.0"), lines);
        }
        finally { File.Delete(script); }
    }
}
