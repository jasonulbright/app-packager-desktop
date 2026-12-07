using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;
using ApplicationPackagerEngine.Models;
using ApplicationPackagerEngine.Models.Workbench;
using ApplicationPackagerEngine.Services;
using ApplicationPackagerEngine.Services.Workbench;
using ApplicationPackagerUI.Models;
using ApplicationPackagerUI.Services;

namespace ApplicationPackagerUI.ViewModels.Windows;

/// <summary>
/// The Application Workbench window. Every editor property writes straight into a
/// <see cref="WorkbenchEditorSession"/>, which owns the inherited/custom state, dirty
/// tracking, drafts and the Save rules; this class only mirrors that state for binding.
/// </summary>
public partial class WorkbenchWindowViewModel : ObservableObject
{
    public const int ReviewSectionIndex = 6;

    private const string UnsavedText = "Unsaved changes. Save writes the profile; nothing is deployed.";
    private const string CleanText = "No unsaved changes.";
    private const string NoSealedBuilds = "No sealed builds";

    private readonly SettingsService _settingsService;
    private readonly WorkbenchApplicationCatalog _catalog;
    private readonly IWorkbenchBuildLauncher _launcher;
    private readonly DroppedInstallerAnalysisService _analyzer;
    private readonly ConditionTemplateService _templateService = new();
    private ConditionTemplateDocument _templates = ConditionTemplateService.Defaults();
    private WorkbenchStore? _store;
    private WorkbenchEditorSession? _session;
    private AppSettings _settings = new();
    private IReadOnlyList<JsonObject> _buildRecords = [];
    private bool _loading;

    public WorkbenchWindowViewModel(
        SettingsService settingsService, WorkbenchApplicationCatalog catalog, IWorkbenchBuildLauncher launcher,
        DroppedInstallerAnalysisService analyzer)
    {
        _settingsService = settingsService;
        _catalog = catalog;
        _launcher = launcher;
        _analyzer = analyzer;
    }

    /// <summary>Set by the window before <see cref="InitializeAsync"/>.</summary>
    public IWorkbenchPrompts? Prompts { get; set; }

    public event EventHandler? CloseRequested;

    public WorkbenchEditorSession? Session => _session;
    public bool IsDirty => _session?.IsDirty == true;

    public IReadOnlyList<string> Sections { get; } =
        ["Application", "Install and uninstall", "Detection", "Requirements and variants", "Timing and execution", "Source files", "Review and build"];
    public IReadOnlyList<string> TitleModeOptions => WorkbenchFieldMapping.TitleModeOptions;
    public IReadOnlyList<string> ScriptTargetOptions { get; } = ["Install", "Uninstall"];
    public IReadOnlyList<string> InstallModeOptions => WorkbenchFieldMapping.ScriptModeOptions;
    public IReadOnlyList<string> RebootPolicyOptions => WorkbenchFieldMapping.RebootOptions;
    public IReadOnlyList<string> DetectionModeOptions { get; } = ["Inherit", "Custom"];
    public IReadOnlyList<string> DetectionTypeOptions { get; } = ["Registry", "File", "PowerShell", "Compound"];
    public IReadOnlyList<string> HiveOptions { get; } = ["HKLM", "HKCU", "HKCR"];
    public IReadOnlyList<string> ViewOptions { get; } = ["64-bit", "32-bit"];
    public IReadOnlyList<string> OperatorOptions { get; } = ["Exists", "Equals", "NotEquals", "GreaterEqual", "Greater", "LessEqual", "Less", "Contains"];
    public IReadOnlyList<string> VersionBindingOptions { get; } = ["Follows staged version", "Pinned"];
    public IReadOnlyList<string> FilePropertyOptions { get; } = ["Exists", "Version", "Size", "DateModified"];
    public IReadOnlyList<string> LogicOptions { get; } = ["And", "Or", "Two groups"];
    public IReadOnlyList<string> ExecContextOptions { get; } = ["System", "User"];
    public IReadOnlyList<string> ExecLogonOptions { get; } = ["Whether or not a user is logged on", "Only when a user is logged on", "Only when no user is logged on"];
    public IReadOnlyList<string> ExecInteractionOptions { get; } = ["Hidden", "Normal", "Minimized", "Maximized"];
    public IReadOnlyList<string> ExecScriptHostOptions { get; } = ["x64", "x86"];

    [ObservableProperty] private ObservableCollection<WorkbenchApplicationItem> _applications = [];
    [ObservableProperty] private WorkbenchApplicationItem? _selectedApplication;
    [ObservableProperty] private ObservableCollection<WorkbenchProfileChoice> _profiles = [];
    [ObservableProperty] private WorkbenchProfileChoice? _selectedProfile;
    [ObservableProperty] private string _sourceTypeText = "";
    [ObservableProperty] private ObservableCollection<string> _builds = ["No sealed builds"];
    [ObservableProperty] private string _selectedBuild = "No sealed builds";
    [ObservableProperty] private int _selectedSectionIndex;

    [ObservableProperty] private string _displayName = "";
    [ObservableProperty] private string _displayNameSource = "";
    [ObservableProperty] private string _publisher = "";
    [ObservableProperty] private string _publisherSource = "";
    [ObservableProperty] private string _description = "";
    [ObservableProperty] private string _descriptionSource = "";
    [ObservableProperty] private string _titleMode = "Packager default";
    [ObservableProperty] private string _titleModeSource = "";
    [ObservableProperty] private string _profileName = "";
    [ObservableProperty] private string _identityText = "";
    [ObservableProperty] private string _provenanceText = "";
    [ObservableProperty] private string _iconPreviewPath = "";
    [ObservableProperty] private string _iconStateText = "";

    [ObservableProperty] private string _scriptTarget = "Install";
    [ObservableProperty] private string _installModeDisplay = "Generated";
    [ObservableProperty] private string _installModeSource = "";
    [ObservableProperty] private string _effectiveCommand = "";
    [ObservableProperty] private string _commandSource = "";
    [ObservableProperty] private string _returnCodes = "";
    [ObservableProperty] private string _rebootPolicy = "Inherit";
    [ObservableProperty] private string _workingDirectory = "";
    [ObservableProperty] private string _scriptCaption = "Install script";
    [ObservableProperty] private string _scriptText = "";
    [ObservableProperty] private string _scriptGutter = "1";
    [ObservableProperty] private bool _isScriptReadOnly = true;
    [ObservableProperty] private bool _hooksEnabled;
    [ObservableProperty] private string _hookBefore = "";
    [ObservableProperty] private string _hookAfter = "";
    [ObservableProperty] private bool _afterRunsOnFailure;
    [ObservableProperty] private string _scriptNote = "";

    [ObservableProperty] private string _detectionMode = "Inherit";
    [ObservableProperty] private string _detectionType = "Registry";
    [ObservableProperty] private string _detectionSource = "";
    [ObservableProperty] private string _detectionInheritedText = "";
    [ObservableProperty] private bool _isDetectionCustom;
    [ObservableProperty] private bool _isDetectionScript;
    [ObservableProperty] private string _detHive = "HKLM";
    [ObservableProperty] private string _detView = "64-bit";
    [ObservableProperty] private string _detKey = "";
    [ObservableProperty] private string _detValueName = "";
    [ObservableProperty] private string _detOperator = "Exists";
    [ObservableProperty] private string _detExpected = "";
    [ObservableProperty] private string _detVersionBinding = "Follows staged version";
    [ObservableProperty] private string _detFilePath = "";
    [ObservableProperty] private string _detFileName = "";
    [ObservableProperty] private string _detFileProperty = "Exists";
    [ObservableProperty] private string _detLogic = "And";
    [ObservableProperty] private string _detectScript = "";
    [ObservableProperty] private string _detectGutter = "1";
    [ObservableProperty] private bool _intuneScriptConversion;
    [ObservableProperty] private DetectionClauseRow? _selectedClause;
    public ObservableCollection<DetectionClauseRow> Clauses { get; } = [];

    [ObservableProperty] private ObservableCollection<string> _requirementTemplates = [];
    [ObservableProperty] private string? _selectedRequirementTemplate;
    [ObservableProperty] private RequirementOperationRow? _selectedRequirement;
    public ObservableCollection<RequirementOperationRow> Requirements { get; } = [];
    [ObservableProperty] private ObservableCollection<string> _variantSplitOptions = ["None"];
    [ObservableProperty] private string _variantSplit = "None";
    [ObservableProperty] private bool _variantSplitEnabled;
    [ObservableProperty] private ObservableCollection<string> _installForOptions = ["Packager default"];
    [ObservableProperty] private string _installFor = "Packager default";
    [ObservableProperty] private bool _installForEnabled;
    [ObservableProperty] private string _variantSource = "";
    [ObservableProperty] private ObservableCollection<string> _installerTypeOptions = ["Packager default"];
    [ObservableProperty] private string _installerType = "Packager default";
    [ObservableProperty] private bool _installerTypeEnabled;
    [ObservableProperty] private string _installerTypeSource = "";
    public ObservableCollection<VariantOverrideRow> Variants { get; } = [];
    [ObservableProperty] private string _siteArchGc = "";
    [ObservableProperty] private string _siteLangGc = "";
    [ObservableProperty] private string _siteVpnGc = "";
    [ObservableProperty] private string _siteVpnPatterns = "";
    [ObservableProperty] private bool _hasArchTemplate;
    [ObservableProperty] private bool _hasLangTemplate;
    [ObservableProperty] private bool _hasVpnTemplate;

    [ObservableProperty] private bool _estimatedUseDefault = true;
    [ObservableProperty] private string _estimatedMinutes = "";
    [ObservableProperty] private string _estimatedEffective = "";
    [ObservableProperty] private bool _maximumUseDefault = true;
    [ObservableProperty] private string _maximumMinutes = "";
    [ObservableProperty] private string _maximumEffective = "";
    [ObservableProperty] private string _execContext = "System";
    [ObservableProperty] private string _execContextSource = "";
    [ObservableProperty] private string _execLogon = "Whether or not a user is logged on";
    [ObservableProperty] private string _execInteraction = "Hidden";
    [ObservableProperty] private string _execScriptHost = "x64";

    [ObservableProperty] private SourceFileRow? _selectedSourceFile;
    public ObservableCollection<SourceFileRow> SourceFiles { get; } = [];

    [ObservableProperty] private ObservableCollection<WorkbenchDiffRow> _diffRows = [];
    [ObservableProperty] private ObservableCollection<WorkbenchFinding> _findings = [];
    [ObservableProperty] private string _resolvedPlan = "";
    public ObservableCollection<PriorBuildRow> PriorBuilds { get; } = [];

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ValidationLine))] private string _chipContent = "Content build: Not validated";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ValidationLine))] private string _chipConfigMgr = "ConfigMgr: Not validated";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ValidationLine))] private string _chipIntune = "Intune: Not validated";
    [ObservableProperty] private string _saveStateText = CleanText;

    /// <summary>The site and its SMS Provider, as the footer of the main window writes them.</summary>
    [ObservableProperty] private string _siteLine = "";

    /// <summary>The three validation results in one line, for the footer while the side panel is closed.</summary>
    public string ValidationLine => $"{ChipContent} · {ChipConfigMgr} · {ChipIntune}";

    /// <summary>Lists the applications and opens the preselected one, or the first.</summary>
    public async Task InitializeAsync(string? preselectApplicationId = null)
    {
        _settings = _settingsService.Load();
        SiteLine = SiteFooter.Format(_settings.SiteCode, _settings.ProviderMachine);
        ApplyPublishState(Pages.PackagesViewModel.ReadinessOf(_settings));
        _store = WorkbenchStore.Open();
        var applications = await _catalog.LoadAsync(_store);
        if (applications.Count == 0)
        {
            if (Prompts is not null)
                await Prompts.InfoAsync("Workbench", "No applications were found. Load packagers or save a bring-your-own installer first.");
            CloseRequested?.Invoke(this, EventArgs.Empty);
            return;
        }

        LoadSiteConditions();
        var initial = FindDefinition(applications, preselectApplicationId) ?? applications[0];
        _loading = true;
        try
        {
            Applications = new ObservableCollection<WorkbenchApplicationItem>(applications);
            SelectedApplication = initial;
        }
        finally { _loading = false; }
        await OpenApplicationAsync(initial, null);
    }

    /// <summary>The application of the id; the preselect of the window and Open definition both look it up here.</summary>
    public static WorkbenchApplicationItem? FindDefinition(IEnumerable<WorkbenchApplicationItem> applications, string? applicationId) =>
        string.IsNullOrWhiteSpace(applicationId)
            ? null
            : applications.FirstOrDefault(a => string.Equals(a.ApplicationId, applicationId, StringComparison.OrdinalIgnoreCase));

    /// <summary>Opens a definition from the Open definition list. The list is loaded again when the id is new, for example after an add.</summary>
    public async Task OpenDefinitionAsync(string applicationId)
    {
        if (_store is null) return;
        if (FindDefinition(Applications, applicationId) is { } known)
        {
            SelectedApplication = known;
            return;
        }
        if (!await ConfirmDiscardAsync("This application has unsaved changes. Save them before switching?")) return;
        await ReloadApplicationsAsync(applicationId);
    }

    /// <summary>The applications of the store loaded again, for the Open definition list.</summary>
    public async Task<IReadOnlyList<WorkbenchApplicationItem>> LoadDefinitionsAsync() =>
        _store is null ? Applications : await _catalog.LoadAsync(_store);

    private async Task OpenApplicationAsync(WorkbenchApplicationItem application, string? profileId)
    {
        var inherited = WorkbenchInheritedSettings.Build(
            application.DisplayName, application.Publisher, application.Description,
            _settings.EstimatedRuntimeMins, _settings.MaximumRuntimeMins,
            sealedStage: LatestSealedStage(application.ApplicationId, profileId));
        _session = new WorkbenchEditorSession(_store!, application.ApplicationId, inherited);
        _session.Load(profileId);

        _loading = true;
        try
        {
            SourceTypeText = application.SourceType;
            IdentityText = $"Application id {application.ApplicationId}; output folders and vendor discovery keep using the packager identity, not the displayed title.";
            ProvenanceText = string.IsNullOrWhiteSpace(application.SourcePath)
                ? "Manual updates; no vendor discovery source is configured for this application."
                : application.SourcePath;
            VariantSplitOptions = new ObservableCollection<string>(["None", .. application.SupportsVariants]);
            VariantSplitEnabled = application.SupportsVariants.Count > 0;
            InstallForOptions = new ObservableCollection<string>(WorkbenchFieldMapping.InstallForOptions(application.SupportsInstallModes));
            InstallForEnabled = application.SupportsInstallModes.Count > 0;
            InstallerTypeOptions = new ObservableCollection<string>(WorkbenchFieldMapping.InstallerTypeOptions(application.InstallerTypes));
            InstallerTypeEnabled = application.InstallerTypes.Count >= 2;
        }
        finally { _loading = false; }

        LoadProfileList();
        LoadBuilds();
        LoadByoSources();
        RefreshAll();
        SetValidatedState(false);
        SaveStateText = _session.IsDirty ? UnsavedText : CleanText;

        // A profile that could not be read is replaced by the default; the operator is told in a
        // message, because no status line is visible in every section.
        if (_session.LoadWarning is { } loadWarning && Prompts is not null)
            await Prompts.InfoAsync("Profile Not Read", loadWarning);

        // The fields show this application's saved profile while the prompt is open, not the
        // application shown before it.
        if (_session.PendingDraft is not null)
        {
            var recover = Prompts is not null && await Prompts.YesNoAsync("Recover Draft",
                $"Unsaved changes to \"{_session.Profile.Name}\" were found from an earlier session. Recover them?");
            if (recover) _session.RecoverDraft();
            else _session.DiscardPendingDraft();
            RefreshAll();
            SaveStateText = _session.IsDirty ? UnsavedText : CleanText;
        }
    }

    /// <summary>The stage manifest of the newest sealed build of the application, or null when none was sealed or it cannot be read.</summary>
    private StageManifest? LatestSealedStage(string applicationId, string? profileId)
    {
        try
        {
            // The profile that opens decides which build counts: another profile of the application has its own stage.
            var opened = string.IsNullOrWhiteSpace(profileId) ? _store!.GetApplicationDefinition(applicationId).ActiveProfileId : profileId;
            var record = BuildRecords.Latest(_store!.DataRoot, applicationId, string.IsNullOrWhiteSpace(opened) ? ApplicationIds.DefaultProfileId : opened);
            var stageRoot = record is null ? null : WorkbenchJson.AsText(record["StageRoot"]);
            if (string.IsNullOrWhiteSpace(stageRoot)) return null;
            var path = Path.Combine(stageRoot, "stage-manifest.json");
            return File.Exists(path) ? new ManifestService().Read(path) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or System.Text.Json.JsonException)
        {
            return null;
        }
    }

    private void LoadProfileList()
    {
        if (_session is null) return;
        _loading = true;
        try
        {
            var choices = _store!.GetProfiles(_session.ApplicationId)
                .Select(p => new WorkbenchProfileChoice(p.ProfileId, p.Name))
                .ToList();
            choices.Add(new WorkbenchProfileChoice("", "Save as...", IsSaveAs: true));
            Profiles = new ObservableCollection<WorkbenchProfileChoice>(choices);
            SelectedProfile = Profiles.FirstOrDefault(p => string.Equals(p.ProfileId, _session.ProfileId, StringComparison.OrdinalIgnoreCase))
                              ?? Profiles[0];
        }
        finally { _loading = false; }
    }

    /// <summary>The sealed builds of the shown profile, newest first, for the Build picker and the Prior builds grid.</summary>
    private void LoadBuilds()
    {
        if (_session is null || _store is null) return;
        IReadOnlyList<JsonObject> records;
        try { records = BuildRecords.List(_store.DataRoot, _session.ApplicationId, _session.ProfileId); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException) { records = []; }
        _buildRecords = records;
        PriorBuilds.Clear();
        foreach (var record in records)
            PriorBuilds.Add(new PriorBuildRow(
                WorkbenchJson.AsText(record["BuildId"]) ?? "", WorkbenchJson.AsText(record["SoftwareVersion"]) ?? "",
                WorkbenchJson.AsText(record["ProfileRevision"]) ?? "", "Sealed " + SealedAtText(WorkbenchJson.AsText(record["SealedAt"]))));
        Builds = PriorBuilds.Count == 0
            ? new ObservableCollection<string>([NoSealedBuilds])
            : new ObservableCollection<string>(PriorBuilds.Select(b => b.BuildId));
        SelectedBuild = Builds[0];
    }

    /// <summary>The seal time in local minutes; an unparseable value is shown as stored.</summary>
    private static string SealedAtText(string? sealedAt) =>
        DateTimeOffset.TryParse(sealedAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at)
            ? at.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
            : sealedAt ?? "";

    /// <summary>Re-reads every editor from the session.</summary>
    private void RefreshAll()
    {
        if (_session is null) return;
        var s = _session;
        _loading = true;
        try
        {
            DisplayName = s.Get("Application.DisplayName").Text ?? "";
            Publisher = s.Get("Application.Publisher").Text ?? "";
            Description = s.Get("Application.Description").Text ?? "";
            TitleMode = WorkbenchFieldMapping.TitleModeToDisplay(s.Get("Application.TitleMode").Text);
            ProfileName = s.Profile.Name;

            LoadScriptEditor();
            LoadDetectionEditor();

            Requirements.Clear();
            foreach (var operation in WorkbenchRequirementRow.ReadAll(s.Get("Requirements.Operations").Value))
            {
                var row = RequirementOperationRow.From(operation);
                row.Changed = WriteRequirements;
                Requirements.Add(row);
            }
            VariantSplit = WorkbenchFieldMapping.VariantSplitToDisplay(s.Get("Variants.Split").Value);
            if (!VariantSplitOptions.Contains(VariantSplit)) VariantSplit = "None";
            InstallFor = WorkbenchFieldMapping.InstallModeToDisplay(s.Get("InstallMode").Text);
            if (!InstallForOptions.Contains(InstallFor)) InstallFor = "Packager default";
            InstallerType = WorkbenchFieldMapping.InstallerTypeToDisplay(s.Get("InstallerType").Text);
            if (!InstallerTypeOptions.Contains(InstallerType)) InstallerType = "Packager default";
            Variants.Clear();
            if (s.Get("Variants.Overrides").Value is JsonObject overrides)
            {
                foreach (var (suffix, value) in overrides)
                {
                    var row = VariantOverrideRow.From(suffix,
                        WorkbenchJson.Get(value, "InstallCommand").Text ?? "", WorkbenchJson.Get(value, "Detection").Text ?? "",
                        WorkbenchJson.Get(value, "EstimatedMinutes").Text ?? "", WorkbenchJson.Get(value, "MaximumMinutes").Text ?? "");
                    row.Changed = WriteVariants;
                    Variants.Add(row);
                }
            }

            EstimatedUseDefault = !s.IsOverridden("Timing.EstimatedMinutes");
            EstimatedMinutes = EstimatedUseDefault ? s.Inherited.ForPath("Timing.EstimatedMinutes") : s.Get("Timing.EstimatedMinutes").Text ?? "";
            MaximumUseDefault = !s.IsOverridden("Timing.MaximumMinutes");
            MaximumMinutes = MaximumUseDefault ? s.Inherited.ForPath("Timing.MaximumMinutes") : s.Get("Timing.MaximumMinutes").Text ?? "";
            ExecContext = s.Get("Execution.Context").Text ?? s.Inherited.ExecutionContext;
            ExecLogon = s.Get("Execution.LogonRequirement").Text ?? s.Inherited.LogonRequirement;
            ExecInteraction = s.Get("Execution.UserInteraction").Text ?? s.Inherited.UserInteraction;
            ExecScriptHost = s.Get("Execution.ScriptHost").Text ?? s.Inherited.ScriptHost;

            SourceFiles.Clear();
            foreach (var entry in WorkbenchSourceFiles.Read(s.Get("SourceFiles").Value))
                SourceFiles.Add(NewSourceRow(entry));
        }
        finally { _loading = false; }
        RefreshIndicators();
    }

    private void LoadScriptEditor()
    {
        var s = _session!;
        var target = ScriptTarget;
        var mode = s.Get(target + ".Mode").Text;
        var wasLoading = _loading;
        _loading = true;
        try
        {
            InstallModeDisplay = WorkbenchFieldMapping.ScriptModeToDisplay(mode);
            EffectiveCommand = s.Get(target + ".Command").Text is { Length: > 0 } command ? command : s.Inherited.ForPath(target + ".Command");
            ReturnCodes = s.Get(target + ".ReturnCodes").Text ?? "";
            WorkingDirectory = s.Get(target + ".WorkingDirectory").Text ?? "";
            RebootPolicy = s.Get(target + ".RebootPolicy").Text is { Length: > 0 } reboot ? reboot : "Inherit";
            ScriptText = s.Get(target + ".ScriptText").Text ?? "";
            HookBefore = s.Get(target + ".BeforeText").Text ?? "";
            HookAfter = s.Get(target + ".AfterText").Text ?? "";
            AfterRunsOnFailure = WorkbenchJson.IsTruthy(s.Get(target + ".AfterRunsOnFailure").Value);
        }
        finally { _loading = wasLoading; }
        ScriptCaption = target + " script";
        ScriptGutter = WorkbenchFieldMapping.LineNumbers(ScriptText);
        IsScriptReadOnly = mode is not ("Extend" or "Custom");
        HooksEnabled = mode == "Extend";
        ScriptNote = WorkbenchFieldMapping.ScriptNote(mode);
    }

    private void LoadDetectionEditor()
    {
        var s = _session!;
        var custom = string.Equals(s.Get("Detection.Mode").Text, "Custom", StringComparison.OrdinalIgnoreCase);
        var rule = WorkbenchDetectionRule.FromJson(s.Get("Detection.Rule").Value);
        var wasLoading = _loading;
        _loading = true;
        try
        {
            DetectionMode = custom ? "Custom" : "Inherit";
            DetectionType = rule.Type;
            DetHive = rule.Hive;
            DetView = rule.View;
            DetKey = rule.Key;
            DetValueName = rule.ValueName;
            DetOperator = rule.Operator;
            DetExpected = rule.ExpectedValue;
            DetVersionBinding = rule.VersionBinding;
            DetFilePath = rule.FilePath;
            DetFileName = rule.FileName;
            DetFileProperty = rule.FileProperty;
            DetLogic = rule.Logic;
            DetectScript = rule.ScriptText;
            IntuneScriptConversion = WorkbenchJson.IsTruthy(s.Get("Detection.IntuneScriptConversion").Value);
            Clauses.Clear();
            foreach (var clause in rule.Clauses)
            {
                var row = DetectionClauseRow.From(clause);
                row.Changed = WriteDetectionRule;
                Clauses.Add(row);
            }
        }
        finally { _loading = wasLoading; }
        IsDetectionCustom = custom;
        IsDetectionScript = DetectionType == "PowerShell";
        DetectGutter = WorkbenchFieldMapping.LineNumbers(DetectScript);
        DetectionInheritedText = "Inherited rule: " + s.Inherited.DetectionSummary
            + ". Detection establishes installed state; eligibility rules belong in Requirements & variants.";
    }

    /// <summary>Source labels, effective readouts, the icon block and the review pane.</summary>
    private void RefreshIndicators()
    {
        if (_session is null) return;
        var s = _session;
        DisplayNameSource = s.SourceText("Application.DisplayName");
        PublisherSource = s.SourceText("Application.Publisher");
        DescriptionSource = s.SourceText("Application.Description");
        TitleModeSource = s.SourceText("Application.TitleMode");
        InstallModeSource = s.SourceText(ScriptTarget + ".Mode");
        CommandSource = s.SourceText(ScriptTarget + ".Command");
        DetectionSource = s.SourceText("Detection.Mode");
        ExecContextSource = s.SourceText("Execution.Context");
        VariantSource = s.SourceText("InstallMode");
        InstallerTypeSource = s.SourceText("InstallerType");
        EstimatedEffective = $"Default: {s.Inherited.EstimatedMinutes} minutes";
        MaximumEffective = $"Default: {s.Inherited.MaximumMinutes} minutes";
        RefreshIcon();
        RefreshReview();
        OnPropertyChanged(nameof(IsDirty));
    }

    private void RefreshIcon()
    {
        var s = _session!;
        var preview = "";
        if (!s.IsOverridden("Application.Icon"))
        {
            var application = SelectedApplication;
            preview = application is null ? "" : WorkbenchInheritedIcon.Resolve(
                application.IconPackDirectory, application.IconPackBaseName, application.IconSource, application.StageSearchRoot);
            IconStateText = WorkbenchInheritedIcon.InheritedStateText(preview);
            // With the icons of the pack off, the square shows the letters; the line still says what the build takes.
            preview = Helpers.ApplicationMarks.Shown(_settingsService.Load().ShowPackIcons, preview, application?.IconPackDirectory);
        }
        else if (s.Get("Application.Icon").Value is null)
        {
            IconStateText = "Removed: this profile publishes no icon.";
        }
        else
        {
            preview = s.Get("Application.Icon.Path").Text ?? "";
            IconStateText = "Custom icon: " + preview;
        }
        IconPreviewPath = File.Exists(preview) ? preview : "";
    }

    private void RefreshReview()
    {
        if (_session is null) return;
        DiffRows = new ObservableCollection<WorkbenchDiffRow>(WorkbenchReview.Diff(_session));
        ResolvedPlan = WorkbenchReview.Plan(_session, WorkbenchReview.SigningLine(_settingsService.Load().ScriptSigning));
    }

    /// <summary>Every edit ends here: labels, review, chips and the save-state line follow the session.</summary>
    private void AfterEdit()
    {
        RefreshIndicators();
        SetValidatedState(false);
        SaveStateText = IsDirty ? UnsavedText : CleanText;
    }

    private void EditText(string path, string value)
    {
        if (_loading || _session is null) return;
        _session.SetText(path, value);
        AfterEdit();
    }

    partial void OnDisplayNameChanged(string value) => EditText("Application.DisplayName", value);
    partial void OnPublisherChanged(string value) => EditText("Application.Publisher", value);
    partial void OnDescriptionChanged(string value) => EditText("Application.Description", value);

    partial void OnTitleModeChanged(string value)
    {
        if (_loading || _session is null) return;
        var token = WorkbenchFieldMapping.DisplayToTitleMode(value);
        if (token is null) _session.ResetField("Application.TitleMode");
        else _session.SetValue("Application.TitleMode", token);
        AfterEdit();
    }

    partial void OnProfileNameChanged(string value)
    {
        if (_loading || _session is null) return;
        _session.SetProfileName(value);
        AfterEdit();
    }

    partial void OnScriptTargetChanged(string value)
    {
        if (_session is null) return;
        LoadScriptEditor();
        RefreshIndicators();
    }

    partial void OnInstallModeDisplayChanged(string value)
    {
        if (_loading || _session is null) return;
        var token = WorkbenchFieldMapping.DisplayToScriptMode(value);
        if (token is null) _session.ResetField(ScriptTarget + ".Mode");
        else _session.SetValue(ScriptTarget + ".Mode", token);
        LoadScriptEditor();
        AfterEdit();
    }

    partial void OnReturnCodesChanged(string value) => EditText(ScriptTarget + ".ReturnCodes", value);
    partial void OnWorkingDirectoryChanged(string value) => EditText(ScriptTarget + ".WorkingDirectory", value);
    partial void OnHookBeforeChanged(string value) => EditText(ScriptTarget + ".BeforeText", value);
    partial void OnHookAfterChanged(string value) => EditText(ScriptTarget + ".AfterText", value);

    partial void OnScriptTextChanged(string value)
    {
        ScriptGutter = WorkbenchFieldMapping.LineNumbers(value);
        ScheduleParse();
        EditText(ScriptTarget + ".ScriptText", value);
    }

    partial void OnRebootPolicyChanged(string value)
    {
        if (_loading || _session is null) return;
        if (string.IsNullOrEmpty(value) || value == "Inherit") _session.ResetField(ScriptTarget + ".RebootPolicy");
        else _session.SetValue(ScriptTarget + ".RebootPolicy", value);
        AfterEdit();
    }

    partial void OnAfterRunsOnFailureChanged(bool value)
    {
        if (_loading || _session is null) return;
        if (value) _session.SetValue(ScriptTarget + ".AfterRunsOnFailure", true);
        else _session.ResetField(ScriptTarget + ".AfterRunsOnFailure");
        AfterEdit();
    }

    partial void OnDetectionModeChanged(string value)
    {
        if (_loading || _session is null) return;
        if (value == "Custom")
        {
            _session.SetValue("Detection.Mode", "Custom");
            WriteDetectionRule();
        }
        else
        {
            _session.ResetSection(WorkbenchSection.Detection);
        }
        LoadDetectionEditor();
        AfterEdit();
    }

    partial void OnDetectionTypeChanged(string value)
    {
        IsDetectionScript = value == "PowerShell";
        WriteDetectionRule();
    }

    partial void OnDetHiveChanged(string value) => WriteDetectionRule();
    partial void OnDetViewChanged(string value) => WriteDetectionRule();
    partial void OnDetKeyChanged(string value) => WriteDetectionRule();
    partial void OnDetValueNameChanged(string value) => WriteDetectionRule();
    partial void OnDetOperatorChanged(string value) => WriteDetectionRule();
    partial void OnDetExpectedChanged(string value) => WriteDetectionRule();
    partial void OnDetVersionBindingChanged(string value) => WriteDetectionRule();
    partial void OnDetFilePathChanged(string value) => WriteDetectionRule();
    partial void OnDetFileNameChanged(string value) => WriteDetectionRule();
    partial void OnDetFilePropertyChanged(string value) => WriteDetectionRule();
    partial void OnDetLogicChanged(string value) => WriteDetectionRule();

    partial void OnDetectScriptChanged(string value)
    {
        DetectGutter = WorkbenchFieldMapping.LineNumbers(value);
        ScheduleParse();
        WriteDetectionRule();
    }

    partial void OnIntuneScriptConversionChanged(bool value)
    {
        if (_loading || _session is null || !IsDetectionCustom) return;
        _session.SetValue("Detection.IntuneScriptConversion", value);
        AfterEdit();
    }

    /// <summary>A custom rule is stored whole: every typed field and the clauses, as the editor shows them.</summary>
    private void WriteDetectionRule()
    {
        if (_loading || _session is null) return;
        if (!string.Equals(_session.Get("Detection.Mode").Text, "Custom", StringComparison.OrdinalIgnoreCase)) return;
        var rule = new WorkbenchDetectionRule
        {
            Type = DetectionType, Hive = DetHive, View = DetView, Key = DetKey, ValueName = DetValueName,
            Operator = DetOperator, ExpectedValue = DetExpected, VersionBinding = DetVersionBinding,
            FilePath = DetFilePath, FileName = DetFileName, FileProperty = DetFileProperty, Logic = DetLogic,
            ScriptText = DetectScript, Clauses = Clauses.Select(c => c.ToClause()).ToList()
        };
        _session.SetValue("Detection.Rule", rule.ToJson());
        _session.SetValue("Detection.IntuneScriptConversion", IntuneScriptConversion);
        AfterEdit();
    }

    private void WriteRequirements()
    {
        if (_loading || _session is null) return;
        _session.SetValue("Requirements.Operations",
            new JsonArray(Requirements.Select(r => (JsonNode?)r.ToRow().ToJson()).ToArray()));
        AfterEdit();
    }

    private void WriteVariants()
    {
        if (_loading || _session is null) return;
        var overrides = WorkbenchJson.NewObject();
        foreach (var row in Variants)
        {
            var entry = WorkbenchJson.NewObject();
            if (!string.IsNullOrWhiteSpace(row.InstallCommand)) entry["InstallCommand"] = row.InstallCommand;
            if (!string.IsNullOrWhiteSpace(row.Detection)) entry["Detection"] = row.Detection;
            if (int.TryParse(row.Estimated, NumberStyles.Integer, CultureInfo.InvariantCulture, out var estimated)) entry["EstimatedMinutes"] = estimated;
            if (int.TryParse(row.Maximum, NumberStyles.Integer, CultureInfo.InvariantCulture, out var maximum)) entry["MaximumMinutes"] = maximum;
            overrides[row.Suffix] = entry;
        }
        _session.SetValue("Variants.Overrides", overrides);
        AfterEdit();
    }

    partial void OnVariantSplitChanged(string value)
    {
        if (_loading || _session is null) return;
        _session.SetValue("Variants.Split", WorkbenchFieldMapping.DisplayToVariantSplit(value));
        AfterEdit();
    }

    partial void OnInstallerTypeChanged(string value)
    {
        if (_loading || _session is null) return;
        _session.SetValue("InstallerType", WorkbenchFieldMapping.DisplayToInstallerType(value));
        AfterEdit();
    }

    partial void OnInstallForChanged(string value)
    {
        if (_loading || _session is null) return;
        _session.SetValue("InstallMode", WorkbenchFieldMapping.DisplayToInstallMode(value));
        AfterEdit();
    }

    partial void OnEstimatedUseDefaultChanged(bool value) =>
        UseDefaultChanged("Timing.EstimatedMinutes", value, v => EstimatedMinutes = v, () => EstimatedMinutes);

    partial void OnMaximumUseDefaultChanged(bool value) =>
        UseDefaultChanged("Timing.MaximumMinutes", value, v => MaximumMinutes = v, () => MaximumMinutes);

    partial void OnEstimatedMinutesChanged(string value) => MinutesChanged("Timing.EstimatedMinutes", EstimatedUseDefault, value);
    partial void OnMaximumMinutesChanged(string value) => MinutesChanged("Timing.MaximumMinutes", MaximumUseDefault, value);

    private void UseDefaultChanged(string path, bool useDefault, Action<string> setText, Func<string> getText)
    {
        if (_loading || _session is null) return;
        if (useDefault)
        {
            _session.ResetField(path);
            _loading = true;
            try { setText(_session.Inherited.ForPath(path)); }
            finally { _loading = false; }
        }
        else
        {
            _session.SetValue(path, MinutesNode(getText()));
        }
        AfterEdit();
    }

    private void MinutesChanged(string path, bool useDefault, string text)
    {
        if (_loading || _session is null || useDefault) return;
        _session.SetValue(path, MinutesNode(text));
        AfterEdit();
    }

    /// <summary>A whole number is stored as a number; anything else is kept as typed so validation can name it.</summary>
    private static JsonNode MinutesNode(string text) =>
        int.TryParse(text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var minutes)
            ? JsonValue.Create(minutes)
            : JsonValue.Create(text ?? "");

    partial void OnExecContextChanged(string value) => ExecutionChanged("Execution.Context", value);
    partial void OnExecLogonChanged(string value) => ExecutionChanged("Execution.LogonRequirement", value);
    partial void OnExecInteractionChanged(string value) => ExecutionChanged("Execution.UserInteraction", value);
    partial void OnExecScriptHostChanged(string value) => ExecutionChanged("Execution.ScriptHost", value);

    /// <summary>Choosing the inherited value clears the override rather than pinning it.</summary>
    private void ExecutionChanged(string path, string value)
    {
        if (_loading || _session is null) return;
        if (string.IsNullOrEmpty(value) || value == _session.Inherited.ForPath(path)) _session.ResetField(path);
        else _session.SetValue(path, value);
        AfterEdit();
    }

    partial void OnSelectedSectionIndexChanged(int value)
    {
        if (value == ReviewSectionIndex) RefreshReview();
    }

    partial void OnSelectedApplicationChanged(WorkbenchApplicationItem? oldValue, WorkbenchApplicationItem? newValue)
    {
        if (_loading || newValue is null || _session is null) return;
        if (string.Equals(newValue.ApplicationId, _session.ApplicationId, StringComparison.OrdinalIgnoreCase)) return;
        _ = SwitchApplicationAsync(oldValue, newValue);
    }

    private async Task SwitchApplicationAsync(WorkbenchApplicationItem? previous, WorkbenchApplicationItem next)
    {
        if (!await ConfirmDiscardAsync("This application has unsaved changes. Save them before switching?"))
        {
            _loading = true;
            try { SelectedApplication = previous; }
            finally { _loading = false; }
            return;
        }
        await OpenApplicationAsync(next, null);
    }

    partial void OnSelectedProfileChanged(WorkbenchProfileChoice? value)
    {
        if (_loading || value is null || _session is null) return;
        _ = SwitchProfileAsync(value);
    }

    private async Task SwitchProfileAsync(WorkbenchProfileChoice choice)
    {
        // The list reads the profile back only after its own change ends. A value that is set during the change leaves the list on the entry
        // that was taken, such as Save as... after the name prompt is cancelled.
        await Task.Yield();
        RestoreProfileSelection();
        if (choice.IsSaveAs)
        {
            await SaveAsAsync();
            return;
        }
        if (string.Equals(choice.ProfileId, _session!.ProfileId, StringComparison.OrdinalIgnoreCase)) return;
        if (!await ConfirmDiscardAsync("This profile has unsaved changes. Save them before switching?")) return;
        await OpenApplicationAsync(SelectedApplication!, choice.ProfileId);
    }

    private void RestoreProfileSelection()
    {
        _loading = true;
        try
        {
            SelectedProfile = Profiles.FirstOrDefault(p => string.Equals(p.ProfileId, _session?.ProfileId, StringComparison.OrdinalIgnoreCase));
        }
        finally { _loading = false; }
    }

    [RelayCommand]
    private void ResetField(string? path)
    {
        if (_session is null || string.IsNullOrEmpty(path)) return;
        _session.ResetField(path);
        RefreshAll();
        AfterEdit();
    }

    [RelayCommand]
    private void ResetInstallSection()
    {
        _session?.ResetSection(WorkbenchSection.Install, ScriptTarget);
        RefreshAll();
        AfterEdit();
    }

    [RelayCommand]
    private void ResetDetectionSection()
    {
        _session?.ResetSection(WorkbenchSection.Detection);
        RefreshAll();
        AfterEdit();
    }

    [RelayCommand]
    private void ResetTimingSection()
    {
        _session?.ResetSection(WorkbenchSection.Timing);
        RefreshAll();
        AfterEdit();
    }

    [RelayCommand]
    private async Task RenameProfileAsync()
    {
        if (_session is null || Prompts is null) return;
        var refusal = _session.RenameRefusal();
        if (refusal is not null)
        {
            await Prompts.InfoAsync("Rename Profile", refusal);
            return;
        }
        var name = await Prompts.NameAsync("New name for this profile", _session.Profile.Name);
        if (string.IsNullOrWhiteSpace(name)) return;
        ProfileName = name.Trim();
    }

    [RelayCommand]
    private void ChooseIcon()
    {
        if (_session is null || Prompts is null) return;
        var file = Prompts.PickFiles("Choose icon", "Image files|*.png;*.ico;*.jpg;*.jpeg;*.bmp|All files|*.*", multiselect: false).FirstOrDefault();
        if (file is null) return;
        _session.SetValue("Application.Icon", new JsonObject { ["Path"] = file, ["Asset"] = "" });
        AfterEdit();
    }

    [RelayCommand]
    private void ResetIcon() => ResetField("Application.Icon");

    [RelayCommand]
    private void RemoveIcon()
    {
        if (_session is null) return;
        _session.RemoveField("Application.Icon");
        AfterEdit();
    }

    [RelayCommand]
    private void AddClause()
    {
        var row = new DetectionClauseRow { Changed = WriteDetectionRule };
        Clauses.Add(row);
        WriteDetectionRule();
    }

    [RelayCommand]
    private void RemoveClause()
    {
        if (SelectedClause is null) return;
        Clauses.Remove(SelectedClause);
        WriteDetectionRule();
    }

    [RelayCommand]
    private void AddRequirement()
    {
        if (string.IsNullOrWhiteSpace(SelectedRequirementTemplate)) return;
        var row = RequirementOperationRow.From(WorkbenchRequirementRow.ForTemplate(SelectedRequirementTemplate));
        row.Changed = WriteRequirements;
        Requirements.Add(row);
        WriteRequirements();
    }

    [RelayCommand]
    private void ReplaceRequirement()
    {
        if (SelectedRequirement is not null) SelectedRequirement.Op = "Replace";
    }

    /// <summary>A Remove operation is kept: it suppresses a rule the packager would otherwise contribute.</summary>
    [RelayCommand]
    private void RemoveRequirement()
    {
        if (SelectedRequirement is not null) SelectedRequirement.Op = "Remove";
    }

    [RelayCommand]
    private async Task AddSourceFileAsync()
    {
        if (Prompts is null) return;
        foreach (var file in Prompts.PickFiles("Add source file", "All files|*.*", multiselect: true))
            await AddSourceEntriesAsync(file);
    }

    [RelayCommand]
    private async Task AddSourceFolderAsync()
    {
        var folder = Prompts?.PickFolder("Add every file under this folder");
        if (folder is not null) await AddSourceEntriesAsync(folder);
    }

    private async Task AddSourceEntriesAsync(string path)
    {
        IReadOnlyList<WorkbenchSourceFile> entries;
        try { entries = await Task.Run(() => WorkbenchSourceFiles.FromPath(path)); }
        catch (InvalidOperationException ex)
        {
            if (Prompts is not null) await Prompts.InfoAsync("Source Files", ex.Message);
            return;
        }
        foreach (var entry in entries) SourceFiles.Add(NewSourceRow(entry));
        WriteSourceFiles();
    }

    [RelayCommand]
    private void ReplaceSourceFile()
    {
        if (SelectedSourceFile is null || Prompts is null) return;
        var file = Prompts.PickFiles("Replace source file", "All files|*.*", multiselect: false).FirstOrDefault();
        if (file is null) return;
        SelectedSourceFile.Replace(WorkbenchSourceFiles.Replace(SelectedSourceFile.ToEntry(), file));
    }

    [RelayCommand]
    private void RemoveSourceFile()
    {
        if (SelectedSourceFile is null) return;
        SourceFiles.Remove(SelectedSourceFile);
        WriteSourceFiles();
    }

    private SourceFileRow NewSourceRow(WorkbenchSourceFile entry)
    {
        var row = SourceFileRow.From(entry);
        row.Changed = WriteSourceFiles;
        return row;
    }

    private void WriteSourceFiles()
    {
        if (_loading || _session is null) return;
        _session.SetValue("SourceFiles", WorkbenchSourceFiles.ToJson(SourceFiles.Select(r => r.ToEntry())));
        AfterEdit();
    }

    [RelayCommand]
    private async Task UseDefaultsAsync()
    {
        if (_session is null || Prompts is null) return;
        if (!await Prompts.YesNoAsync("Use Defaults",
                "Clear every override in this profile and inherit the packager defaults? Saved builds are not touched.")) return;
        _session.UseDefaults();
        RefreshAll();
        AfterEdit();
    }

    [RelayCommand]
    private Task SaveAsync() => SaveCoreAsync(null);

    [RelayCommand]
    private async Task SaveAsAsync()
    {
        if (_session is null || Prompts is null) return;
        var name = await Prompts.NameAsync("Name for the new profile", _session.Profile.Name + " copy");
        if (!string.IsNullOrWhiteSpace(name)) await SaveCoreAsync(name.Trim());
    }

    private async Task<bool> SaveCoreAsync(string? saveAsName)
    {
        if (_session is null || Prompts is null) return false;
        string? askedName = null;
        if (saveAsName is null && _session.IsDefaultProfile)
        {
            askedName = await Prompts.NameAsync("Name for this profile", WorkbenchEditorSession.DefaultSaveName);
            if (string.IsNullOrWhiteSpace(askedName)) return false;
        }
        var result = _session.Save(saveAsName, (_, _) => askedName);
        switch (result.Status)
        {
            case WorkbenchSaveStatus.Failed:
                await Prompts.InfoAsync("Save Failed", result.Message);
                return false;
            case WorkbenchSaveStatus.Cancelled:
                return false;
        }
        LoadProfileList();
        LoadBuilds();
        RefreshAll();
        SetValidatedState(false);
        SaveStateText = result.Message;
        return true;
    }

    [RelayCommand]
    private async Task ValidateAsync()
    {
        await RunValidationAsync();
        SelectedSectionIndex = ReviewSectionIndex;
        SaveStateText = "Validation inspected the profile without running anything. Results are per target.";
    }

    /// <summary>
    /// Local findings, the parse of a custom detection script, and the Intune compatibility
    /// findings of the selected sealed build, which is what a publish of this profile reads.
    /// </summary>
    private async Task<IReadOnlyList<WorkbenchFinding>> RunValidationAsync()
    {
        if (_session is null) return [];
        ScriptInspection? detection = null;
        if (WorkbenchFindings.HasCustomDetectionScript(_session.Profile))
            detection = await PowerShellScriptInspector.InspectAsync(_session.Get("Detection.Rule.ScriptText").Text);
        var findings = WorkbenchFindings.Local(_session.Profile, _session.Inherited, detection).ToList();
        findings.AddRange(WorkbenchIntuneFindings.ForBuild(SelectedBuildRecord()));
        Findings = new ObservableCollection<WorkbenchFinding>(findings);
        SetValidatedState(true, findings);
        RefreshReview();
        await RefreshDiagnosticsAsync();
        return findings;
    }

    private JsonObject? SelectedBuildRecord() =>
        _buildRecords.FirstOrDefault(r => string.Equals(WorkbenchJson.AsText(r["BuildId"]), SelectedBuild, StringComparison.OrdinalIgnoreCase));

    private static readonly TimeSpan ParseDelay = TimeSpan.FromMilliseconds(500);
    private CancellationTokenSource? _parseCts;

    public ObservableCollection<string> ScriptDiagnostics { get; } = [];
    public ObservableCollection<string> DetectDiagnostics { get; } = [];

    /// <summary>Restarts the parse delay, so the parser runs once typing stops rather than on every keystroke.</summary>
    private void ScheduleParse()
    {
        _parseCts?.Cancel();
        var cts = _parseCts = new CancellationTokenSource();
        _ = ParseAfterDelayAsync(cts.Token);
    }

    private async Task ParseAfterDelayAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(ParseDelay, ct);
            await RefreshDiagnosticsAsync(ct);
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>Parses both editors' scripts with Windows PowerShell 5.1 and lists what the parser reports.</summary>
    public async Task RefreshDiagnosticsAsync(CancellationToken ct = default)
    {
        var scriptText = ScriptText;
        var detectText = DetectScript;
        var results = await Task.WhenAll(
            PowerShellScriptInspector.InspectAsync(scriptText, ct),
            PowerShellScriptInspector.InspectAsync(detectText, ct));
        ct.ThrowIfCancellationRequested();
        Fill(ScriptDiagnostics, WorkbenchScriptDiagnostics.ForScript(scriptText, results[0]));
        Fill(DetectDiagnostics, WorkbenchScriptDiagnostics.ForDetection(detectText, results[1]));
    }

    private static void Fill(ObservableCollection<string> target, IEnumerable<string> lines)
    {
        target.Clear();
        foreach (var line in lines) target.Add(line);
    }

    private void SetValidatedState(bool validated, IEnumerable<WorkbenchFinding>? findings = null)
    {
        var chips = WorkbenchFindings.Chips(findings ?? [], validated);
        ChipContent = "Content build: " + chips.Content;
        ChipConfigMgr = "ConfigMgr: " + chips.ConfigMgr;
        ChipIntune = "Intune: " + chips.Intune;
        if (!validated) Findings = [];
    }

    [RelayCommand]
    private Task StageAsync() => RunAsync(WorkbenchBuildOperation.Stage, null);

    // The one publish button of the footer (D-47): the same enabled state and systems as Review publish of the App Packager page.
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(PublishAllCommand))] private bool _canPublishAll = true;
    [ObservableProperty] private string _publishAllToolTip = "Publishes the selected build to the systems in Settings, Systems in Use.";

    /// <summary>The full reason of each system that blocks Review publish. The footer shows it, because the tip names the systems only. Empty when nothing blocks.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasPublishBlockedText))] private string _publishBlockedText = "";

    public bool HasPublishBlockedText => !string.IsNullOrEmpty(PublishBlockedText);

    /// <summary>Applies the publish readiness of the stored settings to the footer button.</summary>
    public void ApplyPublishState(PublishReadiness readiness)
    {
        var state = PublishAllState.For(readiness);
        CanPublishAll = state.Enabled;
        PublishBlockedText = PublishAllState.BlockedLine(readiness) ?? "";
        PublishAllToolTip = !state.Enabled ? state.ToolTip
            : "Publishes the selected build to " + DestinationSet.FromTarget(state.Target).Describe() + " (Settings, Systems in Use). "
              + "The publish review opens before anything is published.";
    }

    [RelayCommand(CanExecute = nameof(CanPublishAll))]
    private async Task PublishAllAsync()
    {
        // The systems come from the stored settings of this moment, the same ones the review reads.
        var readiness = Pages.PackagesViewModel.ReadinessOf(_settingsService.Load());
        var state = PublishAllState.For(readiness);
        if (!state.Enabled)
        {
            ApplyPublishState(readiness);
            if (Prompts is not null) await Prompts.InfoAsync("Review publish", PublishAllState.BlockedLine(readiness) is { } reasons ? state.ToolTip + " " + reasons : state.ToolTip);
            return;
        }
        await RunAsync(WorkbenchBuildOperation.Package, state.Target);
    }

    /// <summary>
    /// A run uses the saved profile: unsaved edits are saved or discarded first, blocking
    /// findings for the target stop it, and the window closes once the run snapshot exists.
    /// </summary>
    private async Task RunAsync(WorkbenchBuildOperation operation, string? publishTarget)
    {
        if (_session is null || Prompts is null || SelectedApplication is null) return;
        var title = operation == WorkbenchBuildOperation.Stage ? "Stage" : "Publish";
        var chosenBuild = SelectedBuild;
        if (_session.IsDirty && !await ConfirmDiscardAsync("Save the profile before this run? A run uses the saved profile revision.")) return;
        // A save loads the build list again and selects the newest build. The publish keeps the build that the operator chose.
        if (Builds.Contains(chosenBuild)) SelectedBuild = chosenBuild;
        else if (operation == WorkbenchBuildOperation.Package && ChosenBuildIsLost(chosenBuild, Builds))
        {
            // A save as a new profile has no builds. The run does not stage and publish a new build in place of the chosen one.
            await Prompts.InfoAsync(title, LostBuildMessage(chosenBuild));
            return;
        }

        var target = WorkbenchBuildLauncher.TargetFor(operation, publishTarget, _settingsService.Load().Intune.DeploymentTarget);
        var findings = await RunValidationAsync();
        // A stage writes to no system, so with ConfigMgr in its target the Intune findings do not stop it.
        var blocking = operation == WorkbenchBuildOperation.Package
            ? WorkbenchFindings.BlockingFor(findings, target, SelectedStageManifest())
            : WorkbenchFindings.BlockingFor(findings, DeploymentTargets.SkipsMecm(target) ? target : RunTargets.Mecm);
        if (blocking.Count > 0)
        {
            await Prompts.InfoAsync("Blocked", "This profile has blocking findings: " + blocking[0].Message);
            return;
        }
        if (!ApplicationIds.IsByo(SelectedApplication.ApplicationId)
            && (!SelectedApplication.Runnable || string.IsNullOrWhiteSpace(SelectedApplication.SourcePath)))
        {
            await Prompts.InfoAsync(title, "This application has no packager script. Bring-your-own applications run through the installer intake flow.");
            return;
        }

        // The run builds the application's active profile. The window can show a profile
        // that was selected and never saved again, so the shown profile becomes the active
        // one first; the window is still open, so a failure is shown in it.
        var activeProfile = _session.ProfileId;
        try { _store!.EnsureActiveProfile(_session.ApplicationId, activeProfile); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
                                   or ArgumentException or System.Text.Json.JsonException)
        {
            await Prompts.InfoAsync(title, $"The profile {SelectedProfile?.ToString() ?? activeProfile} could not be made the active profile, so nothing ran: {ex.Message}");
            return;
        }
        var refusal = _launcher.Launch(
            new WorkbenchBuildRequest(_session.ApplicationId, activeProfile, operation, target,
                SelectedBuild == NoSealedBuilds ? null : SelectedBuild),
            () => CloseRequested?.Invoke(this, EventArgs.Empty));
        if (refusal is not null) await Prompts.InfoAsync(refusal.Title, refusal.Message);
    }

    /// <summary>True when the operator chose a sealed build and the build list no longer holds it.</summary>
    public static bool ChosenBuildIsLost(string chosenBuild, IEnumerable<string> builds) =>
        chosenBuild != NoSealedBuilds && !builds.Contains(chosenBuild);

    public static string LostBuildMessage(string chosenBuild) =>
        $"The build {chosenBuild} that you chose is not a build of the saved profile. Nothing was published. "
        + "Stage the profile, or select a build, and then select Review publish again.";

    /// <summary>The stage manifest of the selected sealed build; null when none is selected or it cannot be read.</summary>
    private StageManifest? SelectedStageManifest()
    {
        if (_store is null || _session is null || SelectedBuild == NoSealedBuilds) return null;
        try { return ByoStaging.SealedBuild(_store, _session.ApplicationId, _session.ProfileId, SelectedBuild).Manifest; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException
                                   or System.Text.Json.JsonException)
        {
            return null;
        }
    }

    /// <summary>True when the caller may leave the current profile: nothing unsaved, or Save or Discard chosen.</summary>
    public async Task<bool> ConfirmDiscardAsync(string message)
    {
        if (_session is null || !_session.IsDirty || Prompts is null) return true;
        switch (await Prompts.UnsavedAsync(message))
        {
            case WorkbenchUnsavedAnswer.Save:
                return await SaveCoreAsync(null);
            case WorkbenchUnsavedAnswer.Discard:
                _session.DiscardChanges();
                RefreshAll();
                AfterEdit();
                return true;
            default:
                return false;
        }
    }

    private void LoadSiteConditions()
    {
        _templates = _templateService.Load();
        var arch = FindTemplate("cpu-arch");
        var language = FindTemplate("os-language");
        var vpn = FindTemplate("vpn-connected");
        HasArchTemplate = arch is not null;
        HasLangTemplate = language is not null;
        HasVpnTemplate = vpn is not null;
        SiteArchGc = arch?.GlobalConditionName ?? "";
        SiteLangGc = language?.GlobalConditionName ?? "";
        SiteVpnGc = vpn?.GlobalConditionName ?? "";
        SiteVpnPatterns = string.Join(", ", vpn?.AdapterPatterns ?? []);
        RequirementTemplates = new ObservableCollection<string>(_templates.Conditions.Select(c => c.Id));
        SelectedRequirementTemplate = RequirementTemplates.FirstOrDefault();
    }

    private ConditionTemplate? FindTemplate(string id) =>
        _templates.Conditions.FirstOrDefault(c => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Shared by every application and profile, so the names persist when a field loses
    /// focus rather than with Save. The document is written only when a value changed,
    /// leaving the built-in defaults unmaterialized otherwise.
    /// </summary>
    public void SaveSiteConditions()
    {
        var dirty = false;
        void Name(string id, string value)
        {
            var template = FindTemplate(id);
            if (template is null || string.IsNullOrWhiteSpace(value) || template.GlobalConditionName == value.Trim()) return;
            template.GlobalConditionName = value.Trim();
            dirty = true;
        }
        Name("cpu-arch", SiteArchGc);
        Name("os-language", SiteLangGc);
        Name("vpn-connected", SiteVpnGc);
        var vpn = FindTemplate("vpn-connected");
        if (vpn is not null)
        {
            var patterns = SiteVpnPatterns.Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(p => p.Trim()).Where(p => p.Length > 0).ToArray();
            if (patterns.Length > 0 && !patterns.SequenceEqual(vpn.AdapterPatterns ?? []))
            {
                vpn.AdapterPatterns = patterns;
                dirty = true;
            }
        }
        if (dirty) _templateService.Save(_templates);
        LoadSiteConditions();
    }
}
