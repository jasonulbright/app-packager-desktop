using System.IO;
using System.Windows.Media;
using ApplicationPackagerUI.Models;

namespace ApplicationPackagerUI.Helpers;

/// <summary>What the mark before an application name shows: the icon file, or the two letters while there is none.</summary>
public sealed record ApplicationMark(string Letters, string IconPath)
{
    public bool HasIcon => IconPath.Length > 0;

    /// <summary>The icon read fully into memory, so an icon pack update can replace the file; null when there is no icon.</summary>
    public ImageSource? Image => IconImageLoader.Load(IconPath);
}

/// <summary>
/// The one lookup of the mark of an application, for every place that draws one: the grid, the detail pane, the review, the One Click plan, the
/// results and the Workbench. The icon of the icon pack shows while <see cref="AppSettings.ShowPackIcons"/> is on and the pack has one.
/// </summary>
public static class ApplicationMarks
{
    /// <summary>The icon file of the pack for the definition of a row; empty while the switch is off or the pack has none.</summary>
    public static string PackIconPath(bool show, string? definitionPath) =>
        show ? ApplicationPackagerEngine.Services.IconExtractionService.FindExternalIconPathForFile(definitionPath) ?? "" : "";

    /// <summary>The mark of a row of the grid; the letters of the name where there is no row.</summary>
    public static ApplicationMark Of(PackagerInfo? row, string? name) =>
        row is null ? new(PackagesCells.MarkOf(name), "") : new(row.Mark, row.IconPath);

    /// <summary>
    /// An icon file that the Workbench resolved. With the switch off, a file of the icon pack folder does not show; any other file, such as
    /// the icon of a stage, does.
    /// </summary>
    public static string Shown(bool showPackIcons, string iconPath, string? packFolder) =>
        !showPackIcons && !string.IsNullOrWhiteSpace(packFolder) && iconPath.Length > 0
        && string.Equals(Path.GetDirectoryName(Path.GetFullPath(iconPath)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(packFolder)),
            StringComparison.OrdinalIgnoreCase)
            ? "" : iconPath;
}
