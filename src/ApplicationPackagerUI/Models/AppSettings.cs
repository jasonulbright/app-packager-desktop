using ApplicationPackagerEngine.Models;
using ApplicationPackagerEngine.Services;

namespace ApplicationPackagerUI.Models;

public sealed class AppSettings
{
    /// <summary>The GitHub token of the operator, DPAPI-protected for the current Windows user. Empty: none saved. Never the plaintext.</summary>
    public string GitHubTokenProtected { get; set; } = "";

    public string CompanyName { get; set; } = "";

    /// <summary>Look up the latest GitHub release when the app starts. The manual check is always available.</summary>
    public bool CheckForUpdatesAtStartup { get; set; } = true;

    /// <summary>
    /// The application list shows the icons of the icon pack. Off: it shows two letters of the name, and the app does not download
    /// or update the pack at startup. A staged application takes the icon of an installed pack with either value.
    /// </summary>
    public bool ShowPackIcons { get; set; } = true;

    /// <summary>
    /// Downloads and version checks go through the proxy that Windows uses. Off: curl runs without the Windows proxy; a proxy of the
    /// environment or of a curl config file still applies.
    /// </summary>
    public bool UseWindowsProxy { get; set; } = true;

    public string SiteCode { get; set; } = "MCM";

    /// <summary>
    /// True once the operator saved the site code. Null in a file written before the
    /// flag existed; SettingsService reads such a file's stored SiteCode as saved.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public bool? SiteCodeSaved { get; set; }
    /// <summary>
    /// SMS provider / site server host for the generated CMSite drive.
    /// Empty falls back to the local machine, which only reaches the site
    /// when the console host is itself the provider.
    /// </summary>
    public string ProviderMachine { get; set; } = "";
    /// <summary>The share example that a new settings file holds. It is not a content folder.</summary>
    public const string ExampleShare = ShareExamples.Current;
    /// <summary>The share example of the earlier versions. A settings file that still holds it has no share that the user chose.</summary>
    public const string EarlierExampleShare = ShareExamples.Earlier;
    public string FileShareRoot { get; set; } = ExampleShare;
    /// <summary>
    /// Folder shape under &lt;share&gt;\Applications: Nested is Vendor\App\Version,
    /// Flat is Vendor-App-Version in one level.
    /// </summary>
    public string ContentLayout { get; set; } = ContentLayouts.Nested;
    public string DownloadRoot { get; set; } = DefaultDownloadRoot();

    // Empty when the data root is refused, so settings still load and the stage reports
    // the unset folder.
    private static string DefaultDownloadRoot()
    {
        try { return AppDataPaths.DefaultStagingRoot; }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.IO.IOException or InvalidOperationException) { return ""; }
    }

    /// <summary>
    /// True once the staging default of earlier versions was replaced. Null in a file
    /// written before the flag existed; SettingsService then moves a DownloadRoot still
    /// at that default to the per-user staging folder.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public bool? StagingRootMigrated { get; set; }
    public string PackagersRoot { get; set; } = "";

    public int EstimatedRuntimeMins { get; set; } = 15;
    public int MaximumRuntimeMins { get; set; } = 30;

    /// <summary>Allow or Deny: the deployment type's fallback to the site default boundary group.</summary>
    public string ContentFallback { get; set; } = DeploymentTypeContentOptions.Allow;

    /// <summary>Download or DoNothing for a client on a neighbor or default boundary group.</summary>
    public string SlowNetworkDeploymentMode { get; set; } = DeploymentTypeContentOptions.Download;

    /// <summary>The default title mode IncludeVersion for an application whose profile and per-app entry set none.</summary>
    public bool IncludeVersionInTitle { get; set; }

    /// <summary>The default title mode NoVersion; applies only while IncludeVersionInTitle is off.</summary>
    public bool RemoveVersionFromTitle { get; set; }

    /// <summary>Whether a name that the program builds carries the architecture tag, for example "(x64)". On by default; a tag that the name already has is never repeated.</summary>
    public bool AppendArchitectureToTitle { get; set; } = true;

    public ContentDistributionSettings ContentDistribution { get; set; } = new();

    /// <summary>The version rule and the supersedence mode: site defaults and per-title overrides.</summary>
    public ApplicationPackagerEngine.Services.Supersedence.SupersedenceSettings Supersedence { get; set; } = new();

    public OneClickSettings OneClick { get; set; } = new();

    public string[] HiddenApplications { get; set; } = [];

    /// <summary>
    /// The hidden columns, by the names that a build from before <see cref="PackagesShownColumns"/> reads. This build reads the list once,
    /// then keeps it in step with the shown columns.
    /// </summary>
    public string[] PackagesHiddenColumns { get; set; } = [];

    /// <summary>The columns of the Packages grid that the Columns menu shows. Null until the first start stored the choice.</summary>
    public string[]? PackagesShownColumns { get; set; }

    /// <summary>The order, the widths and the sort of the Packages grid. Null until the operator changes one of them.</summary>
    public ApplicationPackagerUI.Helpers.PackagesColumnLayout? PackagesGridLayout { get; set; }

    /// <summary>The ids of the columns that the Application Settings grid shows, from its Columns menu. Null shows the default columns.</summary>
    public string[]? ApplicationSettingsColumns { get; set; }

    /// <summary>The order, the widths and the sort of the Application Settings grid; the columns it shows are in <see cref="ApplicationSettingsColumns"/>.</summary>
    public ApplicationPackagerUI.Helpers.PackagesColumnLayout? ApplicationSettingsGridLayout { get; set; }

    /// <summary>The detail pane of the Packages page is open. The pane starts closed in a window narrower than 1100 whatever this says.</summary>
    public bool PackagesDetailPaneOpen { get; set; }

    /// <summary>The width of the detail pane that the operator set with the splitter. The page limits it to the room beside the grid.</summary>
    public double PackagesDetailPaneWidth { get; set; } = 350;

    /// <summary>Definition ids that Discover unmanaged software no longer offers. Disjoint from <see cref="DiscoveryEnabled"/>.</summary>
    public string[] DiscoveryDismissed { get; set; } = [];

    /// <summary>
    /// Definition ids that Discover unmanaged software made visible. The first-run hidden-list
    /// import never hides them again. Disjoint from <see cref="DiscoveryDismissed"/>.
    /// </summary>
    public string[] DiscoveryEnabled { get; set; } = [];

    /// <summary>Where Discover reads: "SqlDatabase" or "AdminService". Site Hygiene Live reads the site database whatever this says.</summary>
    public string DiscoverySource { get; set; } = ApplicationPackagerEngine.Services.DiscoverySources.SqlDatabase;

    /// <summary>SQL Server instance of the ConfigMgr site database; empty uses the server of the site.</summary>
    public string DiscoverySqlServer { get; set; } = "";

    /// <summary>ConfigMgr site database name; empty uses CM_ and the site code.</summary>
    public string DiscoverySqlDatabase { get; set; } = "";

    /// <summary>The account of the site database connection. Null is the signed-in Windows account, the default.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public SiteDatabaseSignInSettings? SiteDatabaseSignIn { get; set; }

    /// <summary>
    /// Why the load that made this object could not read a settings file, or null. The values are then defaults or copies, and no site
    /// database connection starts with them. Never written.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? ReadProblem { get; set; }

    /// <summary>The passwords of the site database accounts, DPAPI-protected for the current Windows user, by site folder. Global file only.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, string>? SiteDatabasePasswordsProtected { get; set; }

    // Per-app version check state (Script name → last checked + latest version)
    public Dictionary<string, AppCheckState> AppStates { get; set; } = [];

    /// <summary>
    /// When true, skip the installer settings review dialog before staging.
    /// Individual apps with ReviewBeforeStage=true will still prompt.
    /// </summary>
    public bool SkipConfigReview { get; set; }

    /// <summary>
    /// Chosen install parameters per definition (definition Id → parameter key → value),
    /// edited under Settings. They pre-fill the review dialog and apply as they are when
    /// the dialog is skipped.
    /// </summary>
    public Dictionary<string, Dictionary<string, string>> InstallerSettingValues { get; set; } = [];

    public string M365Channel { get; set; } = "MonthlyEnterprise";

    /// <summary>
    /// Citrix Workspace switch settings in the citrix-workspace-switches.json
    /// shape. Null in a file written before the shape existed; SettingsService
    /// fills it from the legacy Cwa block on load.
    /// </summary>
    public CitrixWorkspaceSwitches? CitrixSwitches { get; set; }

    /// <summary>
    /// Legacy flat Citrix settings, read so an older settings.json keeps its
    /// choices. Dropped from the file on the next save.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public LegacyCwaInstallSettings? Cwa { get; set; }

    /// <summary>Local installer source folder per definition (definition Id → folder).</summary>
    public Dictionary<string, string> LocalSourceFolders { get; set; } = [];

    /// <summary>Chosen side-file paths by side-file key, such as BeyondCompareKeyFile.</summary>
    public Dictionary<string, string> SideFiles { get; set; } = [];

    public IntuneSettings Intune { get; set; } = new();

    /// <summary>The WSUS server for local publishing; an empty server name means not configured.</summary>
    public WsusSettings Wsus { get; set; } = new();

    /// <summary>The CVE lookup preferences.</summary>
    public VulnerabilitySettings Vulnerability { get; set; } = new();

    /// <summary>
    /// The systems the operator publishes to. Null in a file written before the
    /// setting existed; SettingsService infers it on load from the Intune
    /// tenant and the WSUS server.
    /// </summary>
    public SystemsInUse? Systems { get; set; }

    /// <summary>
    /// The global script-signing policy, every switch off by default. A run
    /// snapshot's own policy takes its place for that build.
    /// </summary>
    public ApplicationPackagerEngine.Models.Signing.SigningPolicy ScriptSigning { get; set; } = new();

    // Per-app deployment conditions and command overrides (definition Id → entry)
    public Dictionary<string, DeploymentConditionEntry> DeploymentConditions { get; set; } = [];

    /// <summary>Content distribution of single applications (application identifier to DP group and test collection); an application without an entry follows the site-wide settings.</summary>
    public Dictionary<string, ApplicationDistribution> DistributionOverrides { get; set; } = [];
    public Dictionary<string, CommandOverrideEntry> CommandOverrides { get; set; } = [];

    public string Theme { get; set; } = "Dark";
    public double WindowLeft { get; set; } = -1;
    public double WindowTop { get; set; } = -1;
    public double WindowWidth { get; set; } = 1200;
    public double WindowHeight { get; set; } = 800;
    public bool WindowMaximized { get; set; }
    public bool PaneOpen { get; set; } = true;

    /// <summary>The sidebar order and hidden entries. Null in a file written before the sidebar could change; null gives the default sidebar.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public SidebarLayout? Sidebar { get; set; }

    /// <summary>The Detection Tester page choices. Null in a file written before the page existed; null gives the page defaults.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public DetectionTesterSettings? DetectionTester { get; set; }

    /// <summary>The Maintenance Windows page choices. Null in a file written before the page existed; null gives the page defaults.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public MaintenanceWindowsSettings? MaintenanceWindows { get; set; }

    /// <summary>The Collection and Compliance page choices. Null in a file written before the page existed; null gives the page defaults.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CollectionComplianceSettings? CollectionCompliance { get; set; }

    /// <summary>The Installer Analysis page choices and recent files. Null in a file written before the page existed; null gives the page defaults.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public InstallerAnalysisSettings? InstallerAnalysis { get; set; }

    /// <summary>The Deployment Helper page choices and audit log path. Null in a file written before the page existed; null gives the page defaults.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public DeploymentHelperSettings? DeploymentHelper { get; set; }

    /// <summary>The DP Content Manager page choices. Null in a file written before the page existed; null gives the page defaults.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public DpContentSettings? DpContent { get; set; }

    /// <summary>The Pivots and Scripts page choices. Null in a file written before the page existed; null gives the page defaults.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public PivotsScriptsSettings? PivotsScripts { get; set; }

    /// <summary>The Site Hygiene page choices. Null in a file written before the page existed; null gives the page defaults.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public SiteHygieneSettings? SiteHygiene { get; set; }

    /// <summary>The Site Hygiene Live and Alerts options. Null in a file written before the Live views existed; null gives the defaults.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public SiteHygieneLiveSettings? SiteHygieneLive { get; set; }

    /// <summary>
    /// Null in a file written before the flag existed. SettingsService stamps it true on load so
    /// an already-configured user never meets the setup window.
    /// </summary>
    public bool? FirstRunCompleted { get; set; }

    /// <summary>
    /// Where the first-start checklist is in its life: "Open", "Done" or "Dismissed". Null for an install that never got the checklist, which
    /// includes every install that was set up before the checklist existed. The state of a step is never stored.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? SetupChecklist { get; set; }
}

public sealed class IntuneSettings
{
    public string DeploymentTarget { get; set; } = DeploymentTargets.Mecm;
    public string Cloud { get; set; } = ApplicationPackagerEngine.Services.IntuneCloudEnvironment.Commercial;
    public string TenantId { get; set; } = "";
    public string ClientId { get; set; } = "";

    /// <summary>
    /// Client secret protected with DPAPI for the current Windows user, base64-encoded.
    /// The plaintext secret is never persisted and never logged.
    /// </summary>
    public string ClientSecretProtected { get; set; } = "";

    /// <summary>
    /// The minimum Windows release of every Intune app that is published (Windows10_21H2 until
    /// the setting existed). An empty or malformed value reads as the default.
    /// </summary>
    public string MinimumWindowsRelease { get; set; } = ApplicationPackagerEngine.Services.IntuneWindowsReleases.Default;

    /// <summary>
    /// Requirement rules that may be left out of an Intune app because they have no Intune rule.
    /// Each entry is the application name, a bar and the condition id. A rule that is not listed
    /// blocks the publish. There is no button for it yet; the list is edited in the settings file.
    /// </summary>
    public string[] AcceptedRequirementDrops { get; set; } = [];
}

/// <summary>
/// One Click opens a plan of the tracked applications, then checks them and, per
/// the action, stages or stages and publishes each to its own destinations. A
/// Report run skips an application checked within its cadence unless forced.
/// </summary>
public sealed class OneClickSettings
{
    /// <summary>Report, Stage, or StageAndPackage.</summary>
    public string Action { get; set; } = OneClickActions.Report;
    public bool ForceOnLaunch { get; set; }
    public int DefaultCadenceDays { get; set; } = 7;
    /// <summary>Definition or packager ids.</summary>
    public string[] TrackedApplications { get; set; } = [];
    /// <summary>Per-application cadence in days where it differs from the default (id → days).</summary>
    public Dictionary<string, int> CadenceOverrides { get; set; } = [];

    /// <summary>Applications with destinations of their own (id → set). Any other application follows the default.</summary>
    public Dictionary<string, DestinationSet> Destinations { get; set; } = [];

    /// <summary>
    /// Null in a file written before the default existed; the planner then
    /// reads the saved deployment target.
    /// </summary>
    public DestinationSet? DefaultDestinations { get; set; }

    /// <summary>Skip or Overwrite: a run decides an existing ConfigMgr application by this, without a prompt.</summary>
    public string OnExisting { get; set; } = ApplicationPackagerEngine.Services.OneClick.OneClickOnExisting.Skip;
}

/// <summary>Stored tokens for the One Click action.</summary>
public static class OneClickActions
{
    public const string Report = "Report";
    public const string Stage = "Stage";
    public const string StageAndPackage = "StageAndPackage";

    public static string Normalize(string? value) => value switch
    {
        Stage => Stage,
        StageAndPackage => StageAndPackage,
        _ => Report
    };
}

/// <summary>
/// Optional steps after the MECM application exists: content distribution to a
/// distribution point group, then a deployment to a test collection. The test
/// deployment only runs after a distribution.
/// </summary>
/// <summary>
/// The content distribution of one application, where it differs from the site-wide settings: an empty value follows the site-wide value, a
/// value is used for this application only. A DP group here also turns distribution on for the application; a test collection here also turns
/// the test deployment on for it.
/// </summary>
public sealed class ApplicationDistribution
{
    public string DpGroupName { get; set; } = "";
    public string TestCollectionName { get; set; } = "";
}

/// <summary>Resolves the content distribution settings that one package run uses: the value of the application first, the site-wide value as the fallback.</summary>
public static class ContentDistributionResolver
{
    public static ContentDistributionSettings For(AppSettings settings, string? applicationId)
    {
        var site = settings.ContentDistribution;
        var copy = new ContentDistributionSettings
        {
            AutoDistribute = site.AutoDistribute, DpGroupName = site.DpGroupName, DeployToTestCollection = site.DeployToTestCollection,
            TestCollectionName = site.TestCollectionName, TestCollectionIsUser = site.TestCollectionIsUser,
            CreateTestCollectionIfMissing = site.CreateTestCollectionIfMissing,
            VerifyShareContent = site.VerifyShareContent
        };
        if (string.IsNullOrWhiteSpace(applicationId) || settings.DistributionOverrides is null) return copy;
        var key = settings.DistributionOverrides.Keys.FirstOrDefault(k => string.Equals(k.Trim(), applicationId.Trim(), StringComparison.OrdinalIgnoreCase));
        if (key is null) return copy;
        var own = settings.DistributionOverrides[key];
        if (!string.IsNullOrWhiteSpace(own.DpGroupName))
        {
            copy.DpGroupName = own.DpGroupName.Trim();
            copy.AutoDistribute = true;
        }
        if (!string.IsNullOrWhiteSpace(own.TestCollectionName))
        {
            copy.TestCollectionName = own.TestCollectionName.Trim();
            copy.DeployToTestCollection = true;
        }
        return copy;
    }
}

public sealed class ContentDistributionSettings
{
    public bool AutoDistribute { get; set; }
    public string DpGroupName { get; set; } = "";
    public bool DeployToTestCollection { get; set; }
    public string TestCollectionName { get; set; } = "";
    public bool TestCollectionIsUser { get; set; }
    public bool CreateTestCollectionIfMissing { get; set; }

    /// <summary>True: the publish reads each file on the content share once after the copy and compares its SHA-256 with the stage manifest. False: it compares names, lengths and last write times only.</summary>
    public bool VerifyShareContent { get; set; }
}

/// <summary>
/// One app's deployment condition selections. Architecture and Network
/// carry the stored token, not the display text.
/// </summary>
public sealed class DeploymentConditionEntry
{
    /// <summary>Any, x64, or ARM64.</summary>
    public string Architecture { get; set; } = DeploymentConditionValues.Any;
    public string[] Languages { get; set; } = [];
    /// <summary>Any, VpnOnly, or OnSiteOnly.</summary>
    public string Network { get; set; } = DeploymentConditionValues.Any;
    /// <summary>None, Architecture, Language, or Network.</summary>
    public string Split { get; set; } = DeploymentConditionValues.NoSplit;
    /// <summary>Empty for the installer's own default, else AllUsers or CurrentUser.</summary>
    public string InstallMode { get; set; } = "";
    /// <summary>Empty for the definition's default installer type, else EXE or MSI (only for an application that declares both).</summary>
    public string InstallerType { get; set; } = "";
    /// <summary>Empty for the packager default, else IncludeVersion or NoVersion.</summary>
    public string TitleMode { get; set; } = "";
}

/// <summary>One app's install/uninstall command overrides. Empty keeps the shipped default.</summary>
public sealed class CommandOverrideEntry
{
    public string Install { get; set; } = "";
    public string Uninstall { get; set; } = "";
}

/// <summary>Stored tokens for the deployment condition selections.</summary>
public static class DeploymentConditionValues
{
    public const string Any = "Any";
    public const string X64 = "x64";
    public const string Arm64 = "ARM64";
    public const string VpnOnly = "VpnOnly";
    public const string OnSiteOnly = "OnSiteOnly";
    public const string NoSplit = "None";

    public static readonly string[] Splits = ["Architecture", "Language", "Network"];
    public const string AllUsers = "AllUsers";
    public const string CurrentUser = "CurrentUser";
    public static bool IsInstallMode(string? value) => value is AllUsers or CurrentUser;

    public static bool IsTitleMode(string? value) =>
        value is ApplicationTitle.IncludeVersionToken or ApplicationTitle.NoVersionToken;

    public static bool IsArchitecture(string? value) => value is X64 or Arm64;
    public static bool IsNetwork(string? value) => value is VpnOnly or OnSiteOnly;
    public static bool IsSplit(string? value) => value is not null && Splits.Contains(value);
}

public sealed class AppCheckState
{
    public DateTime? LastChecked { get; set; }
    public string LatestVersion { get; set; } = "";
    public string CurrentVersion { get; set; } = "";

    /// <summary>The last One Click stage of this application.</summary>
    public DateTime? LastStaged { get; set; }

    /// <summary>The version last published to each destination (ConfigMgr, WSUS, Intune).</summary>
    public Dictionary<string, ApplicationPackagerEngine.Services.OneClick.OneClickPublishRecord> Published { get; set; } = [];

    /// <summary>The version each destination last refused; a publish to that destination clears it.</summary>
    public Dictionary<string, ApplicationPackagerEngine.Services.OneClick.OneClickRefusalRecord> NotSupported { get; set; } = [];
}
