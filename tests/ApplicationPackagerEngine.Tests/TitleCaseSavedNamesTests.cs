using ApplicationPackagerEngine.Services;
using ApplicationPackagerUI.Helpers;
using ApplicationPackagerUI.Models;
using ApplicationPackagerUI.Services;

namespace ApplicationPackagerEngine.Tests;

/// <summary>Names that release 2026.1215.79 saved still load after the labels changed to Title Case.</summary>
public sealed class TitleCaseSavedNamesTests
{
    private static readonly string[] SavedShown = ["Vendor", "ConfigMgr version", "Latest version", "CVE check", "In latest", "NVD updated", "CVEs checked (UTC)"];

    [Fact]
    public void ASavedColumnChoiceShowsTheSameColumnsAndKeepsTheSavedNames()
    {
        var shown = PackagesColumns.Shown(SavedShown);
        Assert.Equal(["Vendor", "ConfigMgr Version", "Latest Version", "CVE Check", "In Latest", "NVD Updated", "CVEs Checked (UTC)"], shown);

        var settings = new AppSettings();
        PackagesColumns.Store(settings, shown);
        Assert.Equal(SavedShown, settings.PackagesShownColumns);
    }

    [Fact]
    public void ASavedGridLayoutLoadsAndSavesUnderTheSavedNames()
    {
        var saved = new PackagesColumnLayout
        {
            Columns = [new PackagesColumnState { Id = "Current (ConfigMgr)", Width = 200 }, new PackagesColumnState { Id = "CVE check", Width = 140 }],
            SortId = "Latest"
        };

        var read = PackagesColumns.ReadLayout(saved)!;
        Assert.Equal(["ConfigMgr Version", "CVE Check"], read.Columns.Select(c => c.Id));
        Assert.Equal("Latest Version", read.SortId);

        var stored = PackagesColumns.StoredLayout(read)!;
        Assert.Equal(["Current (ConfigMgr)", "CVE check"], stored.Columns.Select(c => c.Id));
        Assert.Equal("Latest", stored.SortId);
    }

    [Fact]
    public void TheApplicationSettingsGridKeepsTheSavedColumnNames()
    {
        Assert.Equal("Install scope", ApplicationColumns.LayoutName("Install Scope"));
        Assert.Equal("Free disk space (MB)", ApplicationColumns.LayoutName("Free Disk Space (MB)"));
        Assert.Equal("OS build (minimum)", ApplicationColumns.LayoutName("OS Build (minimum)"));
        foreach (var column in ApplicationColumns.All)
            Assert.Equal(column.Header.ToLowerInvariant(), ApplicationColumns.LayoutName(column.Header).ToLowerInvariant());
    }

    [Fact]
    public void AStoredScanShowsTheCurrentCheckNames()
    {
        var folder = Directory.CreateTempSubdirectory("apd-titlecase-");
        try
        {
            var store = new HygieneScanStore(Path.Combine(folder.FullName, HygieneScanStore.FileName));
            store.Save(new HygieneScanResult([], [new HygieneCheckStatus("UPD-01", "Update group with high expired-update ratio", "Updates", "Ran", 0, null)],
                DateTime.UtcNow, false, null));

            var loaded = store.Load()!;
            Assert.Equal(HygieneCatalog.Checks.Single(c => c.Id == "UPD-01").Title, Assert.Single(loaded.Checks).Name);
        }
        finally { folder.Delete(recursive: true); }
    }
}
