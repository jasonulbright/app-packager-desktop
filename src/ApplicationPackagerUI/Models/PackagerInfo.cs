using ApplicationPackagerEngine.Models;
using ApplicationPackagerEngine.Models.Workbench;

namespace ApplicationPackagerUI.Models;

public partial class PackagerInfo : ObservableObject, IPackagerExecutionRequest
{
    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private string _currentVersion = "";
    [ObservableProperty] private string _latestVersion = "";
    public Services.VersionSortKey CurrentVersionOrder => new(CurrentVersion);
    public Services.VersionSortKey LatestVersionOrder => new(LatestVersion);
    [ObservableProperty] private string _status = "Ready";
    /// <summary>The full text behind a short status, shown as the status tooltip; null when the status says it all.</summary>
    [ObservableProperty] private string? _statusDetail;
    [ObservableProperty] private DateTime? _lastChecked;

    /// <summary>When the last completed Check ConfigMgr read this application, from this session or from the stored observation.</summary>
    public DateTimeOffset? SiteCheckedAt { get; set; }

    partial void OnStatusChanged(string value) => StatusDetail = null;

    /// <summary>Intune build and publish outcome for the most recent Package run.</summary>
    [ObservableProperty] private string _intuneNote = "";

    /// <summary>Internal unique identifier. Never displayed to user.</summary>
    public string Uid { get; init; } = "";
    public string Vendor { get; init; } = "";
    public string Application { get; init; } = "";
    public string CMName { get; init; } = "";
    /// <summary>The Add/Remove Programs name of the installer; Check ConfigMgr uses it as its last tier.</summary>
    public string ArpName { get; init; } = "";
    /// <summary>Names that earlier releases of the definition published under; Check ConfigMgr asks for them when CMName finds nothing.</summary>
    public IReadOnlyList<string> EarlierNames { get; init; } = [];
    public string Script { get; init; } = "";
    public string FullPath { get; init; } = "";
    public string VendorUrl { get; init; } = "";
    public string Description { get; init; } = "";

    /// <summary>
    /// The refusal codes of an application that declares WSUS cannot take its default
    /// build, joined with '|'; empty when it is supported or declares nothing.
    /// </summary>
    public string WsusNotSupported { get; init; } = "";

    /// <summary>True if backed by a JSON definition (engine DLL). False if PS1 script.</summary>
    public bool IsJsonDefined { get; init; }
    /// <summary>Path to the .json definition file (null for PS1 scripts).</summary>
    public string? DefinitionPath { get; init; }
    private string? _iconPath;

    /// <summary>False while the operator turned the icons of the icon pack off: the row shows its two letters.</summary>
    public bool ShowPackIcon { get; set; } = true;

    /// <summary>The icon file of the packager from the installed icon pack (the lookup of the staging step); empty when the pack has none. A found path is kept; a missing one is looked up again, because the pack installs in the background at startup.</summary>
    public string IconPath
    {
        get
        {
            if (!ShowPackIcon) return "";
            if (_iconPath is not null) return _iconPath;
            if (!IsJsonDefined) return "";
            var found = Helpers.ApplicationMarks.PackIconPath(ShowPackIcon, DefinitionPath);
            if (found.Length > 0) _iconPath = found;
            return found;
        }
    }

    /// <summary>The icon as an address for the grid image; null when there is none (an empty string cannot be an image source).</summary>
    public Uri? IconUri => IconPath.Length > 0 ? new Uri(IconPath) : null;

    /// <summary>The icon as an image read fully into memory (the file is not held open, so an icon pack update can replace it while the grid shows it); null when there is none.</summary>
    public System.Windows.Media.ImageSource? IconImage => ApplicationPackagerUI.Helpers.IconImageLoader.Load(IconPath);

    /// <summary>Looks the icon up again and tells the grid. Called when the icon pack was installed or updated while the grid was showing.</summary>
    public void RefreshIcon()
    {
        _iconPath = null;
        OnPropertyChanged(nameof(IconPath));
        OnPropertyChanged(nameof(IconUri));
        OnPropertyChanged(nameof(IconImage));
        OnPropertyChanged(nameof(IconTooltip));
        OnPropertyChanged(nameof(AppMark));
    }

    public string IconTooltip => !ShowPackIcon ? "Icon pack icons are off in Settings"
        : IconPath.Length > 0 ? "Icon from the icon pack: " + System.IO.Path.GetFileName(IconPath) : "No icon in the icon pack";

    /// <summary>Workbench namespace for a JSON definition: shipped/overridden catalog or user-authored custom.</summary>
    public ApplicationOrigin DefinitionOrigin { get; init; } = ApplicationOrigin.Catalog;
    /// <summary>The grid label of an imported definition ("Imported: vendor (trust state)"); empty for the other origins.</summary>
    public string SourceLabel { get; init; } = "";

    /// <summary>
    /// Stage manifest of an ad-hoc dropped installer. Set, the row packages straight from
    /// that manifest instead of resolving one from a definition and a version folder.
    /// </summary>
    public string? StagedManifestPath { get; set; }

    /// <summary>
    /// Version folder of the last successful definition stage. With no LatestVersion
    /// known, Package publishes this version.
    /// </summary>
    public string? StagedVersion { get; set; }

    /// <summary>
    /// Version folder of the last successful stage in this session when it staged from a
    /// local installer, null otherwise. A local installer stages under its own file
    /// version, which can differ from LatestVersion; Package publishes this version then.
    /// </summary>
    public string? LocalSourceStagedVersion { get; set; }

    private string? _mark;

    /// <summary>The two characters of the mark before the name, which the grid shows while the icon pack has no icon for the application.</summary>
    public string Mark
    {
        get => _mark ?? Helpers.PackagesCells.MarkOf(Application);
        init => _mark = value;
    }

    /// <summary>The mark before the name, as every place draws it.</summary>
    public Helpers.ApplicationMark AppMark => Helpers.ApplicationMarks.Of(this, Application);

    public bool IsRunnable => true;
}
