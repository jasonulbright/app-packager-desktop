namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// The lines of src that still write the text of an exception and that are not routed through SiteQueryFailure.SafeFailureLine. One line each: file | member |
/// count | folder | the text of the line. The sweep of PackagesConnectionTests pins each line, so a new line, a moved line and a line that goes away stop the test.
/// </summary>
internal static class ExceptionTextAllowlist
{
    public const string Entries = """""
        AddAppViewModel.cs | AddAppViewModel | 1 | ApplicationPackagerUI/ViewModels/Pages | private static string Marker(Evidence? evidence) => evidence is { } e ? EvidenceMarkers.Text(e) : "";
        AddAppViewModel.cs | AnalyzeAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | catch (AddFromInstallerRefusedException ex) { failure = ex.Message; }
        AddAppViewModel.cs | AnalyzeAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | catch (Exception ex) { failure = "The analysis failed: " + ex.Message; }
        AddAppViewModel.cs | SaveAnalyzedAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Warn("Save Failed", ex.Message);
        AddAppViewModel.cs | SaveAnalyzedAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Warn("Save Refused", ex.Message);
        AddAppViewModel.cs | SaveManual | 2 | ApplicationPackagerUI/ViewModels/Pages | Warn("Save Failed", ex.Message);
        AddAppViewModel.cs | TestScrapeAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | TestVersionResult = $"Error: {ex.Message}";
        AddFilePage.xaml.cs | OnPreviewDragOver | 1 | ApplicationPackagerUI/Views/Pages | e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        AddFilePage.xaml.cs | OnPreviewDrop | 1 | ApplicationPackagerUI/Views/Pages | if (e.Data.GetData(DataFormats.FileDrop) is not string[] paths) return;
        AddFileViewModel.cs | AnalyzeFileAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | catch (AddFromInstallerRefusedException ex) { failure = ex.Message; }
        AddFileViewModel.cs | AnalyzeFileAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | catch (Exception ex) { failure = "The analysis failed: " + ex.Message; }
        AddFileViewModel.cs | DialogFilter | 1 | ApplicationPackagerUI/ViewModels/Pages | var patterns = string.Join(";", extensions.Select(e => "*" + e));
        AddFileViewModel.cs | SaveAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | catch (AddFromInstallerRefusedException ex) { failure = ex.Message; }
        AddFileViewModel.cs | SaveAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | catch (Exception ex) { failure = "The definition was not saved: " + ex.Message; }
        AddFromInstallerService.cs | FetchToAsync | 1 | ApplicationPackagerEngine/Services/AddFromInstaller | throw new AddFromInstallerRefusedException("The download is not an installer: " + ex.Message);
        AddFromInstallerService.cs | InstallerDefinition | 1 | ApplicationPackagerEngine/Services/AddFromInstaller | catch (InvalidOperationException ex) { throw new AddFromInstallerRefusedException(ex.Message); }
        AddFromInstallerService.cs | LocalProposalAsync | 1 | ApplicationPackagerEngine/Services/AddFromInstaller | return (null, $"The deployment fields could not be read: {ex.Message}");
        AddFromInstallerService.cs | PatchDetectionConfig | 1 | ApplicationPackagerEngine/Services/AddFromInstaller | "    [Console]::Error.WriteLine('The Windows Installer patch query failed: ' + $_.Exception.Message)",
        AddFromInstallerService.cs | SaveAsync | 1 | ApplicationPackagerEngine/Services/AddFromInstaller | catch (InvalidOperationException ex) { throw new AddFromInstallerRefusedException(ex.Message); }
        AddResultViewModel.cs | ShowAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | StageStatus = $"{added.DisplayName} was saved. The grid could not select the new row: {ex.Message}";
        AdminServiceClient.cs | Message | 1 | ApplicationPackagerEngine/Services/PivotsScripts | if (ex.InnerException is AuthenticationException || ex.HttpRequestError == HttpRequestError.SecureConnectionError)
        AdminServiceClient.cs | ReadBoundedAsync | 1 | ApplicationPackagerEngine/Services/PivotsScripts | private static string Kind(HttpRequestException ex) => ex.InnerException is { } inner ? inner.GetType().Name : ex.HttpRequestError.ToString();
        AdminServiceClient.cs | SendAsync | 1 | ApplicationPackagerEngine/Services/PivotsScripts | _log?.Warning(LogArea, $"An administration service request failed: {Kind(ex)}.");
        AdminServiceClient.cs | SendAsync | 1 | ApplicationPackagerEngine/Services/PivotsScripts | catch (OperationCanceledException ex) when (!sent && !timeout.IsCancellationRequested && ex.InnerException is TimeoutException)
        AdminServiceClient.cs | SendAsync | 1 | ApplicationPackagerEngine/Services/PivotsScripts | throw new AdminServiceUnreachableException(Message(ex, host, _lastCertificateErrors), mayHaveReachedSite: sent || MayHaveReached(ex));
        AdminServiceInventoryReader.cs | GetAsync | 1 | ApplicationPackagerEngine/Services | return Failed($"The administration service on {Host} gave no HTTP answer for {className} ({BaseUrl}). {ex.Message}{check}", ex.MayHaveReachedSite);
        AdminServiceInventoryReader.cs | GetAsync | 1 | ApplicationPackagerEngine/Services | return Failed(ex.Message);
        App.xaml.cs | OnExit | 1 | ApplicationPackagerUI | base.OnExit(e);
        App.xaml.cs | OnStartup | 1 | ApplicationPackagerUI | AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        App.xaml.cs | OnStartup | 1 | ApplicationPackagerUI | DispatcherUnhandledException += (_, args) =>
        App.xaml.cs | OnStartup | 1 | ApplicationPackagerUI | TaskScheduler.UnobservedTaskException += (_, args) =>
        App.xaml.cs | OnStartup | 1 | ApplicationPackagerUI | base.OnStartup(e);
        ApplicationGridSettings.cs | Copy | 1 | ApplicationPackagerUI/Services | foreach (var (key, e) in source ?? [])
        ApplicationGridSettings.cs | CopyCommands | 1 | ApplicationPackagerUI/Services | foreach (var (key, e) in source ?? []) copy[key] = new CommandOverrideEntry { Install = e.Install, Uninstall = e.Uninstall };
        ApplicationHostService.cs | MigrateLegacyPreferences | 1 | ApplicationPackagerUI/Services | System.Diagnostics.Debug.WriteLine($"Legacy preference migration skipped: {ex.Message}");
        ApplicationHostService.cs | StartAsync | 1 | ApplicationPackagerUI/Services | $"The saved application inventory could not be moved from settings.json into the local database. The settings file was kept unchanged.\n\n{ex.Message}",
        ApplicationHostService.cs | StartAsync | 1 | ApplicationPackagerUI/Services | System.Diagnostics.Debug.WriteLine($"Imported definitions recovery skipped: {ex.Message}");
        ArchiveExtractionService.cs | ExtractAsync | 1 | ApplicationPackagerEngine/Services | return new BoundedExtractionResult(Success: false, Extraction: null, ErrorMessage: ex.Message);
        AuthenticodeNative.cs | VerifyFile | 1 | ApplicationPackagerEngine/Services/Signing | return (error, signer, timestamper);
        BareStaging.cs | StageToNetworkAsync | 1 | ApplicationPackagerEngine/Services | ErrorMessage = ex.Message
        BitRockProjectReader.cs | FromProject | 1 | ApplicationPackagerEngine/Services/InstallerAnalysis | && (Value(e, "default").Length > 0 || Value(e, "value").Length > 0));
        BitRockProjectReader.cs | FromProject | 1 | ApplicationPackagerEngine/Services/InstallerAnalysis | && Value(e, "text") == "${installer_ui}" && Value(e, "value") == "unattended"),
        BitRockProjectReader.cs | FromProject | 1 | ApplicationPackagerEngine/Services/InstallerAnalysis | var parameter = root.Descendants().FirstOrDefault(e => e.Name.LocalName == "directoryParameter" && Value(e, "name") == "installdir"
        BuildArguments.cs | WsusVerbArguments | 1 | ApplicationPackagerBuild | internal static ParsedArguments Fail(string error) => new(null, error);
        BuildOutput.cs | OpenLog | 1 | ApplicationPackagerBuild | Console.Error.WriteLine($"Run log not written: {ex.Message}");
        BuildRunner.cs | GateRefusal | 1 | ApplicationPackagerBuild | catch (WsusSettingsException ex) { return ex.Message; }
        BuildRunner.cs | PublishWsusAsync | 1 | ApplicationPackagerBuild | output.Error($"ERROR: {ex.Message}");
        BuildRunner.cs | PublishWsusAsync | 1 | ApplicationPackagerBuild | result.Wsus = new BuildWsusOutcome(false, "", "Failed", [], ex.Message);
        BuildRunner.cs | Refuse | 1 | ApplicationPackagerBuild | throw new BuildRefusal(prefix + ex.Message);
        BuildRunner.cs | RefuseAsync | 1 | ApplicationPackagerBuild | throw new BuildRefusal(prefix + ex.Message);
        BuildRunner.cs | RunAsync | 1 | ApplicationPackagerBuild | output.Error(ex.Message);
        BuildRunner.cs | RunWsusVerbAsync | 1 | ApplicationPackagerBuild | output.Error($"WSUS {verb} failed: {ex.Message}");
        CancellableStageRun.cs | RunAsync | 1 | ApplicationPackagerUI/Services | return new Outcome(null, tally, tally.Cancelled ? null : ex.Message);
        CatalogDeployWindow.xaml.cs | OnClosing | 1 | ApplicationPackagerUI/Views/Windows | base.OnClosing(e);
        ChainedJsonlFile.cs | Append | 1 | ApplicationPackagerEngine/Services/AuditLogs | log?.Warning(logArea, $"An audit record could not be written ({ex.GetType().Name}).", ex);
        ChainedJsonlFile.cs | Open | 1 | ApplicationPackagerEngine/Services/AuditLogs | catch (IOException ex) when (IsSharing(ex))
        ChangePlanViewModel.cs | RunAsync | 1 | ApplicationPackagerUI/ViewModels/Windows | _log?.Error(LogArea, $"{prefix}{_plan.LogName ?? "A change plan"} failed: {SecretMask.Apply(ex.ToString())}");
        ChangePlanWindow.xaml.cs | OnClosing | 1 | ApplicationPackagerUI/Views/Windows | base.OnClosing(e);
        CiSettingEditorWindow.xaml.cs | OnClosing | 1 | ApplicationPackagerUI/Views/Windows | base.OnClosing(e);
        CmApplicationDigestReader.cs | Read | 1 | ApplicationPackagerEngine/Services/CmImport | exitCodes = Children(Child(custom, "ExitCodes"), "ExitCode").Select(e => new CmExitCode(ToInt(Attr(e, "Code")), Attr(e, "Class"))).ToList();
        CmApplicationDigestReader.cs | Read | 1 | ApplicationPackagerEngine/Services/CmImport | var order = Children(Child(app, "DeploymentTypes"), "DeploymentType").Select(e => Attr(e, "LogicalName")).ToList();
        CmApplicationDigestReader.cs | ReadExpression | 1 | ApplicationPackagerEngine/Services/CmImport | return new DetectionGroup(op, Children(operands, "Expression").Select(e => ReadExpression(e, settings)).ToList());
        CmApplicationDigestReader.cs | ReadRequirement | 1 | ApplicationPackagerEngine/Services/CmImport | var ids = Children(Child(os, "Operands"), "RuleExpression").Select(e => Attr(e, "RuleId")).ToList();
        CmApplicationSiteReader.cs | ResolveRelationshipNamesAsync | 1 | ApplicationPackagerEngine/Services/CmImport | onWarning?.Invoke($"Could not resolve the name of {relationship.TargetApplication}: {ex.Message}");
        CmDetectionConverter.cs | Convert | 1 | ApplicationPackagerEngine/Services/CmImport | catch (InvalidOperationException ex) { return Blocked("ExpressionScript", "DetectionNotConvertible", ex.Message); }
        CmImportPublisher.cs | CmImportPartialException | 1 | ApplicationPackagerEngine/Services/CmImport | : base(Describe(completed, failedName, inner), inner)
        CmImportPublisher.cs | Describe | 1 | ApplicationPackagerEngine/Services/CmImport | : $"'{failedName}' failed: {inner.Message} Done before it: {string.Join(", ", completed.Select(c => c.AppId.Length > 0 ? $"{c.Name} (published, {c.AppId})" : $"{c.Name} (built)"))}.";
        CmImportPublisher.cs | Describe | 1 | ApplicationPackagerEngine/Services/CmImport | ? $"'{failedName}' failed: {inner.Message}"
        CmImportPublisher.cs | PackageEachAsync | 1 | ApplicationPackagerEngine/Services/CmImport | throw new CmImportPartialException(results, item.Name, ex);
        CmImportStage.cs | CopyContent | 1 | ApplicationPackagerEngine/Services/CmImport | if (e.Data is null) return;
        CmImportStage.cs | CopyContent | 1 | ApplicationPackagerEngine/Services/CmImport | lock (output) output.AppendLine(e.Data);
        CollectionComplianceViewModel.Operations.cs | AddDirectMembersAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | _services.Log.Warning(LogArea, $"The device names could not be looked up ({FailureName(ex)}).", ex);
        CollectionComplianceViewModel.Operations.cs | AddDirectMembersAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | prompt.ShowMessage(PlainMessage(ex, LookupFailed));
        CollectionComplianceViewModel.Operations.cs | LoadDetailAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | if (generation == _detailGeneration) _services.Log.Warning(LogArea, $"The details of a collection could not be read ({FailureName(ex)}).", ex);
        CollectionComplianceViewModel.Operations.cs | LoadDetailAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | problem = PlainMessage(ex, DetailFailed);
        CollectionComplianceViewModel.Operations.cs | LoadQueriesAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | _services.Log.Warning(LogArea, $"The saved queries could not be read ({FailureName(ex)}).", ex);
        CollectionComplianceViewModel.Operations.cs | LoadQueriesAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | problem = PlainMessage(ex, QueriesFailed);
        CollectionComplianceViewModel.Operations.cs | LoadTemplatesAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | _services.Log.Warning(LogArea, $"The templates could not be read ({ex.GetType().Name}).", ex);
        CollectionComplianceViewModel.Operations.cs | LoadWqlRulesAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | WqlMessage = PlainMessage(ex, DetailFailed);
        CollectionComplianceViewModel.Operations.cs | LoadWqlRulesAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | _services.Log.Warning(LogArea, $"The rules of a collection could not be read ({FailureName(ex)}).", ex);
        CollectionComplianceViewModel.Operations.cs | PreviewWql | 1 | ApplicationPackagerUI/ViewModels/Pages | _services.Log.Warning(LogArea, $"A query preview failed ({FailureName(ex)}).", ex);
        CollectionComplianceViewModel.Operations.cs | PreviewWql | 1 | ApplicationPackagerUI/ViewModels/Pages | if (generation == _generation) WqlMessage = PlainMessage(ex, WqlFailed);
        CollectionComplianceViewModel.Operations.cs | ValidateWql | 1 | ApplicationPackagerUI/ViewModels/Pages | WqlMessage = PlainMessage(ex, WqlFailed);
        CollectionComplianceViewModel.Operations.cs | ValidateWql | 1 | ApplicationPackagerUI/ViewModels/Pages | _services.Log.Warning(LogArea, $"A query could not be checked ({FailureName(ex)}).", ex);
        CollectionComplianceViewModel.cs | AfterWriteAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | _services.Log.Warning(LogArea, $"The collection could not be read again ({FailureName(ex)}).", ex);
        CollectionComplianceViewModel.cs | ApplyFilter | 1 | ApplicationPackagerUI/ViewModels/Pages | : _collections.Where(Matches).OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).Select(c => new CollectionGridRow(c)).ToList();
        CollectionComplianceViewModel.cs | ApplyFilter | 1 | ApplicationPackagerUI/ViewModels/Pages | var wanted = _partialList ? _collections.Select(c => new CollectionGridRow(c)).ToList()
        CollectionComplianceViewModel.cs | ApplyPreferencesAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | _services.Log.Warning(LogArea, $"The page choices could not be read ({ex.GetType().Name}).", ex);
        CollectionComplianceViewModel.cs | ConnectSite | 1 | ApplicationPackagerUI/ViewModels/Pages | ConnectionMessage = PlainMessage(ex, ConnectFailed);
        CollectionComplianceViewModel.cs | ConnectSite | 1 | ApplicationPackagerUI/ViewModels/Pages | _services.Log.Warning(LogArea, $"The connection test failed ({FailureName(ex)}).", ex);
        CollectionComplianceViewModel.cs | ExportAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | StatusMessage = ex is CollectionServiceException c ? SecretMask.Apply(c.Message) : ReportFailed(format);
        CollectionComplianceViewModel.cs | ExportAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | _services.Log.Warning(LogArea, $"The {format} report could not be written ({ex.GetType().Name}).", ex);
        CollectionComplianceViewModel.cs | LoadCoreAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | connection = PlainMessage(ex, LoadFailed);
        CollectionComplianceViewModel.cs | LoadCoreAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | if (IsCurrentList(generation, listGeneration)) _services.Log.Warning(LogArea, $"The collections could not be read ({FailureName(ex)}).", ex);
        CollectionComplianceViewModel.cs | OpenById | 1 | ApplicationPackagerUI/ViewModels/Pages | StatusMessage = PlainMessage(ex, LoadFailed);
        CollectionComplianceViewModel.cs | OpenById | 1 | ApplicationPackagerUI/ViewModels/Pages | _services.Log.Warning(LogArea, $"A collection could not be opened by ID ({FailureName(ex)}).", ex);
        CollectionComplianceViewModel.cs | PlainMessage | 1 | ApplicationPackagerUI/ViewModels/Pages | => SecretMask.Apply(s.Message) + SiteHint,
        CollectionComplianceViewModel.cs | PlainMessage | 1 | ApplicationPackagerUI/ViewModels/Pages | CollectionServiceException c => SecretMask.Apply(c.Message),
        CollectionComplianceViewModel.cs | PlainMessage | 1 | ApplicationPackagerUI/ViewModels/Pages | ConfigMgrSessionException s => SecretMask.Apply(s.Message),
        CollectionComplianceViewModel.cs | PlainMessage | 1 | ApplicationPackagerUI/ViewModels/Pages | ConfigMgrSessionException { Failure: ConfigMgrFailure.AccessDenied } s => SecretMask.Apply(s.Message) + AccessHint,
        CollectionComplianceViewModel.cs | PlainMessage | 1 | ApplicationPackagerUI/ViewModels/Pages | ConfigMgrSessionException { Failure: ConfigMgrFailure.InvalidSiteCode or ConfigMgrFailure.DriveNotConnected or ConfigMgrFailure.ModuleNotFound } s
        CollectionComplianceViewModel.cs | PlainMessage | 1 | ApplicationPackagerUI/ViewModels/Pages | ConfigMgrSessionException { Failure: ConfigMgrFailure.Unexpected } => fallback,
        CollectionComplianceViewModel.cs | RunPlanAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | catch (Exception ex) { list.Add((request, null, ex)); }
        CollectionComplianceViewModel.cs | SavePreferencesAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | _services.Log.Warning(LogArea, $"The page choices could not be saved ({ex.GetType().Name}).", ex);
        CollectionComplianceViewModel.cs | WaitForBackgroundRunAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | _services.Log.Warning(LogArea, $"A run that continued in the background failed ({FailureName(ex)}).", ex);
        CollectionEditorWindow.xaml.cs | OnClosing | 1 | ApplicationPackagerUI/Views/Windows | base.OnClosing(e);
        CollectionPickerWindow.xaml.cs | OnClosing | 1 | ApplicationPackagerUI/Views/Windows | base.OnClosing(e);
        CollectionService.cs | ApplyAsync | 1 | ApplicationPackagerEngine/Services/Collections | _log?.Warning(LogArea, $"{change.Kind} stopped with an unexpected error: {ex.GetType().Name}.", ex);
        CollectionService.cs | ReadAsync | 1 | ApplicationPackagerEngine/Services/Collections | _log?.Warning(LogArea, $"Reading collections failed in the ConfigMgr session: {ex.Failure}, {FailureKinds(ex.Message)}.");
        CollectionService.cs | Rows | 1 | ApplicationPackagerEngine/Services/Collections | _log?.Warning(LogArea, $"ConfigMgr returned output that could not be read ({ex.GetType().Name}).", ex);
        CollectionService.cs | RunWriteAsync | 1 | ApplicationPackagerEngine/Services/Collections | return new WriteRun(null, Fail(change, WriteFailureMessage(ex, change)), true);
        CollectionService.cs | WriteFailureMessage | 1 | ApplicationPackagerEngine/Services/Collections | _log?.Warning(LogArea, $"A change failed in the ConfigMgr session: {ex.Failure}, {FailureKinds(ex.Message)}.");
        ComplianceAuditingViewModel.cs | ApplyFilter | 1 | ApplicationPackagerUI/ViewModels/Pages | .Select(c => new ComplianceGridRow(c)).ToList());
        ComplianceAuditingViewModel.cs | ExportAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(ComplianceShared.LogArea, $"The {format} report could not be written ({ex.GetType().Name}).", ex);
        ComplianceAuditingViewModel.cs | ExportAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Shared.StatusMessage = ex is ComplianceServiceException c ? SecretMask.Apply(c.Message) : ReportFailed(format);
        ComplianceCatalogViewModel.cs | ApplyFilter | 1 | ApplicationPackagerUI/ViewModels/Pages | .ThenBy(e => e.DisplayName, StringComparer.OrdinalIgnoreCase).Select(e => new CatalogGridRow(e)).ToList();
        ComplianceEditorViewModel.cs | LoadSettingsAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(ComplianceShared.LogArea, $"The settings of a configuration item could not be read ({ComplianceShared.FailureName(ex)}).", ex);
        ComplianceEditorViewModel.cs | LoadSettingsAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | SettingsMessage = ComplianceShared.PlainMessage(ex, SettingsFailed);
        ComplianceService.Apply.cs | ApplyRemoveObjectsAsync | 1 | ApplicationPackagerEngine/Services/Compliance | return Refused(change, ex.Message);
        ComplianceService.Apply.cs | RunWriteAsync | 1 | ApplicationPackagerEngine/Services/Compliance | _log?.Warning(LogArea, $"A change failed in the ConfigMgr session: {ex.Failure}, {CollectionService.FailureKinds(ex.Message)}.");
        ComplianceService.Catalog.cs | ApplyCatalogAsync | 1 | ApplicationPackagerEngine/Services/Compliance | return Refused(change, ex.Message + " Nothing was changed.") with { Steps = steps.ToList() };
        ComplianceService.Catalog.cs | ApplyCatalogAsync | 2 | ApplicationPackagerEngine/Services/Compliance | return Refused(change, ex.Message);
        ComplianceService.cs | ApplyAsync | 1 | ApplicationPackagerEngine/Services/Compliance | _log?.Warning(LogArea, $"{change.Kind} stopped with an unexpected error: {ex.GetType().Name}.", ex);
        ComplianceService.cs | ReadAsync | 1 | ApplicationPackagerEngine/Services/Compliance | _log?.Warning(LogArea, $"Reading compliance data failed in the ConfigMgr session: {ex.Failure}, {CollectionService.FailureKinds(ex.Message)}.");
        ComplianceService.cs | Rows | 1 | ApplicationPackagerEngine/Services/Compliance | _log?.Warning(LogArea, $"ConfigMgr returned output that could not be read ({ex.GetType().Name}).", ex);
        ComplianceShared.cs | DeviceCollectionsAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(LogArea, $"The device collections could not be read ({FailureName(ex)}).", ex);
        ComplianceShared.cs | DeviceCollectionsAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | StatusMessage = PlainMessage(ex, CollectionsFailed);
        ComplianceShared.cs | PlainMessage | 1 | ApplicationPackagerUI/ViewModels/Pages | => SecretMask.Apply(s.Message) + CollectionComplianceViewModel.SiteHint,
        ComplianceShared.cs | PlainMessage | 1 | ApplicationPackagerUI/ViewModels/Pages | CollectionServiceException c => SecretMask.Apply(c.Message),
        ComplianceShared.cs | PlainMessage | 1 | ApplicationPackagerUI/ViewModels/Pages | ComplianceServiceException c => SecretMask.Apply(c.Message),
        ComplianceShared.cs | PlainMessage | 1 | ApplicationPackagerUI/ViewModels/Pages | ConfigMgrSessionException s => SecretMask.Apply(s.Message),
        ComplianceShared.cs | PlainMessage | 1 | ApplicationPackagerUI/ViewModels/Pages | ConfigMgrSessionException { Failure: ConfigMgrFailure.AccessDenied } s => SecretMask.Apply(s.Message) + AccessHint,
        ComplianceShared.cs | PlainMessage | 1 | ApplicationPackagerUI/ViewModels/Pages | ConfigMgrSessionException { Failure: ConfigMgrFailure.InvalidSiteCode or ConfigMgrFailure.DriveNotConnected or ConfigMgrFailure.ModuleNotFound } s
        ComplianceShared.cs | PlainMessage | 1 | ApplicationPackagerUI/ViewModels/Pages | ConfigMgrSessionException { Failure: ConfigMgrFailure.Unexpected } => fallback,
        ComplianceShared.cs | RunPlanAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | catch (Exception ex) { list.Add((request, null, ex)); }
        ComplianceShared.cs | WaitForBackgroundRunAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(LogArea, $"A run that continued in the background failed ({FailureName(ex)}).", ex);
        ComplianceTabViewModel.cs | RunLoadAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(ComplianceShared.LogArea, $"{GetType().Name.Replace("ViewModel", "", StringComparison.Ordinal)}: a read failed ({ComplianceShared.FailureName(ex)}).", ex);
        ComplianceTabViewModel.cs | RunLoadAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Shared.StatusMessage = ComplianceShared.PlainMessage(ex, ReadFailed);
        ComplianceViewModel.cs | ApplyPreferencesAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Shared.Services.Log.Warning(ComplianceShared.LogArea, $"The section choices could not be read ({ex.GetType().Name}).", ex);
        ComplianceViewModel.cs | SaveAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Shared.Services.Log.Warning(ComplianceShared.LogArea, $"The section choices could not be saved ({ex.GetType().Name}).", ex);
        ConditionTemplateService.cs | Load | 1 | ApplicationPackagerEngine/Services | onWarning?.Invoke($"Condition templates file unreadable; using built-in defaults: {ex.Message}");
        ConfigMgrSessionHost.cs | ExchangeAsync | 1 | ApplicationPackagerEngine/Services/ConfigMgrSession | if (line is null) return new Exchange(ExchangeStatus.Ended, output, warnings, error);
        ConfigMgrSessionHost.cs | ExchangeAsync | 1 | ApplicationPackagerEngine/Services/ConfigMgrSession | return new Exchange(ExchangeStatus.Completed, output, warnings, error);
        ConfigMgrSessionHost.cs | ExchangeAsync | 1 | ApplicationPackagerEngine/Services/ConfigMgrSession | return new Exchange(ExchangeStatus.TimedOut, output, warnings, error);
        ConfigMgrSessionHost.cs | Fail | 1 | ApplicationPackagerEngine/Services/ConfigMgrSession | return new ConfigMgrSessionException(failure, message);
        ConfigMgrSessionHost.cs | RunAsync | 1 | ApplicationPackagerEngine/Services/ConfigMgrSession | var detail = SecretMask.Apply(error.Message, secrets).Trim();
        ConfigMgrSessionHost.cs | RunWorkerAsync | 1 | ApplicationPackagerEngine/Services/ConfigMgrSession | _log?.Error(LogArea, $"{work.Script.Name} failed unexpectedly: {SecretMask.Apply(ex.ToString(), work.Parameters.SecretValues)}");
        ConfigMgrSessionHost.cs | RunWorkerAsync | 1 | ApplicationPackagerEngine/Services/ConfigMgrSession | work.Completion.TrySetException(ex);
        ContentSyncService.cs | VerifyShare | 1 | ApplicationPackagerEngine/Services | problems.Add($"unreadable: {relative} ({ex.Message})");
        ConvertFromCmViewModel.cs | ConvertAsync | 1 | ApplicationPackagerUI/ViewModels/Windows | catch (Exception ex) { StatusText = $"The Intune settings cannot be read: {ex.Message}"; return; }
        ConvertFromCmViewModel.cs | RunAsync | 1 | ApplicationPackagerUI/ViewModels/Windows | StatusText = $"Failed: {ex.Message}";
        CveMonitor.cs | RunAsync | 1 | ApplicationPackagerEngine/Services/Vulnerability | RecordEnvironment(row, environment, operationId, null, InventoryOutcome.Failed, ex.Message);
        CveMonitor.cs | RunAsync | 2 | ApplicationPackagerEngine/Services/Vulnerability | RecordVendor(row, operationId, null, InventoryOutcome.Failed, ex.Message);
        CveMonitor.cs | RunAsync | 1 | ApplicationPackagerEngine/Services/Vulnerability | log?.Invoke($"WARNING: [cve] CVE lookup failed for {row.App.Application}: {ex.Message}");
        CveMonitor.cs | RunAsync | 1 | ApplicationPackagerEngine/Services/Vulnerability | log?.Invoke($"WARNING: [cve] ConfigMgr failed for {row.App.Application}: {ex.Message}");
        CveMonitor.cs | RunAsync | 1 | ApplicationPackagerEngine/Services/Vulnerability | log?.Invoke($"WARNING: [cve] Latest failed for {row.App.Application}: {ex.Message}");
        CveMonitor.cs | RunAsync | 1 | ApplicationPackagerEngine/Services/Vulnerability | log?.Invoke($"[cve] No vendor version for {row.App.Application}: {ex.Message}");
        CveMonitor.cs | SendAsync | 1 | ApplicationPackagerEngine/Services/Vulnerability | catch (VulnerabilityRequestException ex) { log?.Invoke($"WARNING: Webhook failed: {ex.Message}"); }
        CveMonitor.cs | SendAsync | 1 | ApplicationPackagerEngine/Services/Vulnerability | log?.Invoke($"WARNING: Drop folder copy failed for {path}: {ex.Message}");
        CveReport.cs | Load | 1 | ApplicationPackagerBuild | throw new InvalidDataException($"The monitor configuration is not valid JSON: {path}: {ex.Message}", ex);
        CveRows.cs | CheckAsync | 1 | ApplicationPackagerUI/Services | log($"ERROR: {ex.Message}");
        CveRows.cs | CheckAsync | 1 | ApplicationPackagerUI/Services | log($"Inventory write failed for {row.Application}: {ex.Message}");
        CveRows.cs | OpenHttps | 1 | ApplicationPackagerUI/Services | log?.Invoke($"Link failed: {ex.Message}");
        CveWindow.xaml.cs | Copy_Click | 1 | ApplicationPackagerUI/Views/Windows | _packages.AppendLog($"CVE ids not copied: {ex.Message}");
        CveWindow.xaml.cs | Refresh_Click | 1 | ApplicationPackagerUI/Views/Windows | _packages.AppendLog($"CVE window update failed: {ex.Message}");
        DellCatalogScraper.cs | DownloadAndExpandCatalogAsync | 1 | ApplicationPackagerEngine/Scrapers | if (!await ExpandAsync(inner, stage2, ct)) return null;
        DellCatalogScraper.cs | DownloadAndExpandCatalogAsync | 1 | ApplicationPackagerEngine/Scrapers | if (IsCabinet(inner))
        DeploymentAuditLog.cs | Read | 1 | ApplicationPackagerEngine/Services/Deployments | _log?.Warning(LogArea, $"The audit log could not be read ({ex.GetType().Name}).", ex);
        DeploymentAuditLog.cs | Write | 1 | ApplicationPackagerEngine/Services/Deployments | _log?.Warning(LogArea, $"An audit record could not be written ({ex.GetType().Name}).", ex);
        DeploymentFormViewModel.cs | LoadDetailsAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(DeploymentShared.LogArea, $"The DP groups or programs could not be read ({DeploymentShared.FailureName(ex)}).", ex);
        DeploymentFormViewModel.cs | LoadDetailsAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | SetDpMessage(DeploymentShared.PlainMessage(ex, DetailsFailed), action: false);
        DeploymentFormViewModel.cs | ReloadObjectsAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(DeploymentShared.LogArea, $"The objects could not be read ({DeploymentShared.FailureName(ex)}).", ex);
        DeploymentFormViewModel.cs | ReloadObjectsAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Shared.StatusMessage = DeploymentShared.PlainMessage(ex, ReadFailedText);
        DeploymentFormViewModel.cs | SaveTemplateAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(DeploymentShared.LogArea, $"A template could not be saved ({ex.GetType().Name}).", ex);
        DeploymentFormViewModel.cs | SaveTemplateAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | prompt.ShowMessage(ex is DeploymentServiceException d ? d.Message : TemplateSaveFailed);
        DeploymentFormViewModel.cs | Validate | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(DeploymentShared.LogArea, $"The checks could not run ({DeploymentShared.FailureName(ex)}).", ex);
        DeploymentFormViewModel.cs | Validate | 1 | ApplicationPackagerUI/ViewModels/Pages | ValidationMessage = DeploymentShared.PlainMessage(ex, ValidateFailed);
        DeploymentHelperViewModel.cs | ApplyPreferencesAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Shared.Services.Log.Warning(DeploymentShared.LogArea, $"The page choices could not be read ({ex.GetType().Name}).", ex);
        DeploymentHelperViewModel.cs | SaveAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Shared.Services.Log.Warning(DeploymentShared.LogArea, $"The page choices could not be saved ({ex.GetType().Name}).", ex);
        DeploymentHistoryViewModel.cs | ExportAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(DeploymentShared.LogArea, $"The {format} report could not be written ({ex.GetType().Name}).", ex);
        DeploymentHistoryViewModel.cs | ExportAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Shared.StatusMessage = ex is DeploymentServiceException d ? SecretMask.Apply(d.Message) : ReportFailed(format);
        DeploymentHistoryViewModel.cs | UpdateCountAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(DeploymentShared.LogArea, $"The update count of a group could not be read ({DeploymentShared.FailureName(ex)}).", ex);
        DeploymentOptionsViewModel.cs | DeleteTemplate | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(DeploymentShared.LogArea, $"A template could not be deleted ({ex.GetType().Name}).", ex);
        DeploymentOptionsViewModel.cs | DeleteTemplate | 1 | ApplicationPackagerUI/ViewModels/Pages | TemplateMessage = ex is DeploymentServiceException d ? d.Message : TemplateDeleteFailed;
        DeploymentOptionsViewModel.cs | SaveTemplateAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(DeploymentShared.LogArea, $"A template could not be saved ({ex.GetType().Name}).", ex);
        DeploymentOptionsViewModel.cs | SaveTemplateAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | editor.ShowMessage(ex is DeploymentServiceException d ? d.Message : DeploymentFormViewModel.TemplateSaveFailed);
        DeploymentRingsViewModel.Run.cs | Expand | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(DeploymentShared.LogArea, $"Rings: the rings could not be expanded ({DeploymentShared.FailureName(ex)}).", ex);
        DeploymentRingsViewModel.Run.cs | Expand | 1 | ApplicationPackagerUI/ViewModels/Pages | ValidationMessage = DeploymentShared.PlainMessage(ex, ExpandFailed);
        DeploymentRingsViewModel.Run.cs | RunRingPlanAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(DeploymentShared.LogArea, $"Rings: the state before a write could not be read ({DeploymentShared.FailureName(ex)}).", ex);
        DeploymentRingsViewModel.Run.cs | RunRingPlanAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | if (generation == Shared.Generation) Refuse(DeploymentShared.PlainMessage(ex, DeploymentShared.PrepareFailed));
        DeploymentRingsViewModel.Run.cs | Validate | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(DeploymentShared.LogArea, $"Rings: the checks could not run ({DeploymentShared.FailureName(ex)}).", ex);
        DeploymentRingsViewModel.Run.cs | Validate | 1 | ApplicationPackagerUI/ViewModels/Pages | ValidationMessage = DeploymentShared.PlainMessage(ex, ValidateFailed);
        DeploymentRingsViewModel.Run.cs | WaitForBackgroundRunAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(DeploymentShared.LogArea, $"Rings: a run that continued in the background failed ({DeploymentShared.FailureName(ex)}).", ex);
        DeploymentRingsViewModel.Runs.cs | LoadCountsAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | RunsMessage = DeploymentShared.PlainMessage(ex, CountsFailedText);
        DeploymentRingsViewModel.Runs.cs | LoadCountsAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(DeploymentShared.LogArea, $"Rings: the live counts could not be read ({DeploymentShared.FailureName(ex)}).", ex);
        DeploymentRingsViewModel.Runs.cs | LoadRunsAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | RunsMessage = DeploymentShared.PlainMessage(ex, RunsFailedText);
        DeploymentRingsViewModel.Runs.cs | LoadRunsAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(DeploymentShared.LogArea, $"Rings: the runs could not be read ({DeploymentShared.FailureName(ex)}).", ex);
        DeploymentRingsViewModel.Runs.cs | Reconcile | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(DeploymentShared.LogArea, $"Rings: a run could not be reconciled ({DeploymentShared.FailureName(ex)}).", ex);
        DeploymentRingsViewModel.Runs.cs | Reconcile | 1 | ApplicationPackagerUI/ViewModels/Pages | problems.Add($"{id}: {DeploymentShared.PlainMessage(ex, ReconcileFailedText)}");
        DeploymentRingsViewModel.cs | DeletePlan | 1 | ApplicationPackagerUI/ViewModels/Pages | PlansMessage = ex is DeploymentServiceException d ? SecretMask.Apply(d.Message) : PlanDeleteFailed;
        DeploymentRingsViewModel.cs | DeletePlan | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(DeploymentShared.LogArea, $"Rings: a plan could not be deleted ({ex.GetType().Name}).", ex);
        DeploymentRingsViewModel.cs | FileChangedSinceAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(DeploymentShared.LogArea, $"Rings: the plans could not be read after a refused save ({ex.GetType().Name}).", ex);
        DeploymentRingsViewModel.cs | LoadProgramsAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | FormMessage = DeploymentShared.PlainMessage(ex, DeploymentFormViewModel.DetailsFailed);
        DeploymentRingsViewModel.cs | LoadProgramsAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(DeploymentShared.LogArea, $"Rings: the programs could not be read ({DeploymentShared.FailureName(ex)}).", ex);
        DeploymentRingsViewModel.cs | ReloadObjectsAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(DeploymentShared.LogArea, $"Rings: the objects could not be read ({DeploymentShared.FailureName(ex)}).", ex);
        DeploymentRingsViewModel.cs | ReloadObjectsAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Shared.StatusMessage = DeploymentShared.PlainMessage(ex, ObjectsFailedText);
        DeploymentRingsViewModel.cs | SavePlanAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | DeploymentServiceException d => SecretMask.Apply(d.Message),
        DeploymentRingsViewModel.cs | SavePlanAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(DeploymentShared.LogArea, $"Rings: a plan could not be saved ({ex.GetType().Name}).", ex);
        DeploymentRingsViewModel.cs | SavePlanAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(DeploymentShared.LogArea, $"Rings: the plan under its old name could not be deleted ({ex.GetType().Name}).", ex);
        DeploymentRows.cs | EventLabel | 1 | ApplicationPackagerUI/ViewModels/Pages | var e when string.Equals(e, AuditEvents.Abandon, StringComparison.OrdinalIgnoreCase) => "Abandon ring",
        DeploymentRows.cs | EventLabel | 1 | ApplicationPackagerUI/ViewModels/Pages | var e when string.Equals(e, AuditEvents.CancelRing, StringComparison.OrdinalIgnoreCase) => "Cancel ring",
        DeploymentRows.cs | EventLabel | 1 | ApplicationPackagerUI/ViewModels/Pages | var e when string.Equals(e, AuditEvents.Close, StringComparison.OrdinalIgnoreCase) => "Close run",
        DeploymentScheduleRules.cs | Check | 1 | ApplicationPackagerEngine/Services/Deployments | return new ScheduleVerdict(error, backdated, warnings);
        DeploymentService.Apply.cs | CreateAfterDistributionAsync | 1 | ApplicationPackagerEngine/Services/Deployments | outcome = AfterCreateFailure(planned, current, collectionId, options, run, steps, ex);
        DeploymentService.Apply.cs | CreateAfterDistributionAsync | 1 | ApplicationPackagerEngine/Services/Deployments | return Refused(change, $"the current state could not be read, so nothing was created. {ex.Message}") with { Steps = steps };
        DeploymentService.Apply.cs | CreateAfterDistributionAsync | 1 | ApplicationPackagerEngine/Services/Deployments | return Refused(change, ex.Message) with { Steps = steps };
        DeploymentService.Apply.cs | DistributeAsync | 1 | ApplicationPackagerEngine/Services/Deployments | return new DistributionRun(false, ex.Message, [], []);
        DeploymentService.Apply.cs | RunWriteAsync | 1 | ApplicationPackagerEngine/Services/Deployments | _log?.Warning(LogArea, $"A change failed in the ConfigMgr session: {ex.Failure}, {CollectionService.FailureKinds(ex.Message)}.");
        DeploymentService.Prepare.cs | PrepareCreateAsync | 1 | ApplicationPackagerEngine/Services/Deployments | readProblem = ex.Message;
        DeploymentService.Prepare.cs | PrepareDistributeAsync | 1 | ApplicationPackagerEngine/Services/Deployments | checks.Add(Check(DeploymentCheckNames.TargetExists, DeploymentCheckResults.Unknown, ex.Message));
        DeploymentService.Prepare.cs | SigningCheck | 1 | ApplicationPackagerEngine/Services/Deployments | return (Check(name, DeploymentCheckResults.Unknown, ex.Message), null);
        DeploymentService.cs | ApplyAsync | 1 | ApplicationPackagerEngine/Services/Deployments | _log?.Warning(LogArea, $"{change.Kind} stopped with an unexpected error: {ex.GetType().Name}.", ex);
        DeploymentService.cs | ListCollectionsAsync | 1 | ApplicationPackagerEngine/Services/Deployments | throw new DeploymentServiceException(ex.Message);
        DeploymentService.cs | ReadAsync | 1 | ApplicationPackagerEngine/Services/Deployments | _log?.Warning(LogArea, $"Reading deployment data failed in the ConfigMgr session: {ex.Failure}, {CollectionService.FailureKinds(ex.Message)}.");
        DeploymentService.cs | Rows | 1 | ApplicationPackagerEngine/Services/Deployments | _log?.Warning(LogArea, $"ConfigMgr returned output that could not be read ({ex.GetType().Name}).", ex);
        DeploymentShared.cs | PlainMessage | 1 | ApplicationPackagerUI/ViewModels/Pages | => SecretMask.Apply(s.Message) + CollectionComplianceViewModel.SiteHint,
        DeploymentShared.cs | PlainMessage | 1 | ApplicationPackagerUI/ViewModels/Pages | CollectionServiceException c => SecretMask.Apply(c.Message),
        DeploymentShared.cs | PlainMessage | 1 | ApplicationPackagerUI/ViewModels/Pages | ConfigMgrSessionException s => SecretMask.Apply(s.Message),
        DeploymentShared.cs | PlainMessage | 1 | ApplicationPackagerUI/ViewModels/Pages | ConfigMgrSessionException { Failure: ConfigMgrFailure.AccessDenied } s => SecretMask.Apply(s.Message) + AccessHint,
        DeploymentShared.cs | PlainMessage | 1 | ApplicationPackagerUI/ViewModels/Pages | DeploymentServiceException d => SecretMask.Apply(d.Message),
        DeploymentShared.cs | Release | 1 | ApplicationPackagerUI/ViewModels/Pages | try { visit.Cancel(); } catch (AggregateException ex) { Services.Log.Warning(LogArea, $"A read did not stop cleanly ({ex.InnerException?.GetType().Name}).", ex); }
        DeploymentShared.cs | RunPlanAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(LogArea, $"The state before a write could not be read ({FailureName(ex)}).", ex);
        DeploymentShared.cs | RunPlanAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | if (generation == Generation) Refuse(PlainMessage(ex, PrepareFailed));
        DeploymentShared.cs | WaitForBackgroundRunAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(LogArea, $"A run that continued in the background failed ({FailureName(ex)}).", ex);
        DeploymentTabViewModel.cs | RunLoadAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(DeploymentShared.LogArea, $"{GetType().Name.Replace("ViewModel", "", StringComparison.Ordinal)}: a read failed ({DeploymentShared.FailureName(ex)}).", ex);
        DeploymentTabViewModel.cs | RunLoadAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Shared.StatusMessage = DeploymentShared.PlainMessage(ex, ReadFailed);
        DeploymentTemplateEditorWindow.xaml.cs | OnClosing | 1 | ApplicationPackagerUI/Views/Windows | base.OnClosing(e);
        DeploymentTemplateStore.cs | All | 1 | ApplicationPackagerEngine/Services/Deployments | Message = ex.Message;
        DeploymentTemplateStore.cs | All | 1 | ApplicationPackagerEngine/Services/Deployments | _log?.Warning(LogArea, $"The templates folder could not be listed ({ex.GetType().Name}).", ex);
        DeploymentTemplateStore.cs | All | 1 | ApplicationPackagerEngine/Services/Deployments | _log?.Warning(LogArea, $"The templates folder could not be read ({ex.GetType().Name}).", ex);
        DeploymentTemplateStore.cs | All | 2 | ApplicationPackagerEngine/Services/Deployments | catch (Exception ex) when (IsStorageFailure(ex))
        DeploymentTemplateStore.cs | Delete | 1 | ApplicationPackagerEngine/Services/Deployments | _log?.Warning(LogArea, $"A template could not be deleted ({ex.GetType().Name}).", ex);
        DeploymentTemplateStore.cs | Delete | 1 | ApplicationPackagerEngine/Services/Deployments | catch (Exception ex) when (IsStorageFailure(ex))
        DeploymentTemplateStore.cs | Read | 1 | ApplicationPackagerEngine/Services/Deployments | _log?.Warning(LogArea, $"A template file could not be read ({ex.GetType().Name}).", ex);
        DeploymentTemplateStore.cs | Read | 1 | ApplicationPackagerEngine/Services/Deployments | catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException || IsStorageFailure(ex))
        DeploymentTemplateStore.cs | Save | 1 | ApplicationPackagerEngine/Services/Deployments | _log?.Warning(LogArea, $"A template could not be saved ({ex.GetType().Name}).", ex);
        DeploymentTemplateStore.cs | Save | 1 | ApplicationPackagerEngine/Services/Deployments | catch (Exception ex) when (IsStorageFailure(ex))
        DetectionEditorViewModel.cs | OnPropertyChanged | 1 | ApplicationPackagerUI/ViewModels/Pages | base.OnPropertyChanged(e);
        DetectionEvaluator.cs | FailureDetail | 1 | ApplicationPackagerEngine/Services | DetectionScriptRefusedException => ex.Message,
        DetectionEvaluator.cs | TraceClause | 1 | ApplicationPackagerEngine/Services | return Leaf(det, DetectionEvaluation.Error, FailureDetail(ex));
        DetectionHistoryStore.cs | Loaded | 1 | ApplicationPackagerEngine/Services/DetectionTester | _log?.Warning(LogArea, $"The detection history file could not be opened; it is not changed until it can be read ({ex.GetType().Name}).", ex);
        DetectionHistoryStore.cs | Loaded | 1 | ApplicationPackagerEngine/Services/DetectionTester | _log?.Warning(LogArea, $"The detection history file could not be parsed and is set aside at the next save ({ex.GetType().Name}).", ex);
        DetectionHistoryStore.cs | Loaded | 1 | ApplicationPackagerEngine/Services/DetectionTester | _log?.Warning(LogArea, $"The detection history folder could not be resolved ({ex.GetType().Name}).", ex);
        DetectionHistoryStore.cs | Loaded | 2 | ApplicationPackagerEngine/Services/DetectionTester | catch (Exception ex) when (IsStorageFailure(ex))
        DetectionHistoryStore.cs | Save | 1 | ApplicationPackagerEngine/Services/DetectionTester | _log?.Warning(LogArea, $"The detection history could not be saved ({ex.GetType().Name}).", ex);
        DetectionHistoryStore.cs | Save | 1 | ApplicationPackagerEngine/Services/DetectionTester | catch (Exception ex) when (IsStorageFailure(ex))
        DetectionTesterViewModel.cs | ApplyPreferencesAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | _services.Log.Warning(LogArea, $"The page choices could not be read ({ex.GetType().Name}).", ex);
        DetectionTesterViewModel.cs | ClearHistory | 1 | ApplicationPackagerUI/ViewModels/Pages | StatusMessage = ex is DetectionFolderRefusedException ? ex.Message : "The history could not be cleared.";
        DetectionTesterViewModel.cs | ClearHistory | 1 | ApplicationPackagerUI/ViewModels/Pages | _services.Log.Warning(LogArea, $"The history could not be cleared ({ex.GetType().Name}).", ex);
        DetectionTesterViewModel.cs | ExportAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | StatusMessage = ex is DetectionFolderRefusedException ? ex.Message : $"The {format} report could not be written.";
        DetectionTesterViewModel.cs | ExportAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | _services.Log.Warning(LogArea, $"The {format} report could not be written ({ex.GetType().Name}).", ex);
        DetectionTesterViewModel.cs | ImportManifest | 1 | ApplicationPackagerUI/ViewModels/Pages | _services.Log.Warning(LogArea, $"Import failed ({ex.GetType().Name}).", ex);
        DetectionTesterViewModel.cs | LoadApplicationsCoreAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | _services.Log.Warning(LogArea, $"The installed applications could not be read ({ex.GetType().Name}).", ex);
        DetectionTesterViewModel.cs | LoadHistoryAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | StatusMessage = ex is DetectionFolderRefusedException ? ex.Message : "The history could not be read.";
        DetectionTesterViewModel.cs | LoadHistoryAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | _services.Log.Warning(LogArea, $"The history could not be read ({ex.GetType().Name}).", ex);
        DetectionTesterViewModel.cs | RecordAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | StatusMessage = ex is DetectionFolderRefusedException ? ex.Message : "The test result could not be saved to the history.";
        DetectionTesterViewModel.cs | RecordAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | _services.Log.Warning(LogArea, $"The history could not be saved ({ex.GetType().Name}).", ex);
        DetectionTesterViewModel.cs | Run | 1 | ApplicationPackagerUI/ViewModels/Pages | else _services.Log.Error(LogArea, $"Test failed: kind={detection.Type}.", failure);
        DetectionTesterViewModel.cs | Run | 1 | ApplicationPackagerUI/ViewModels/Pages | var (detection, error) = BuildDetection();
        DetectionTesterViewModel.cs | SavePreferencesAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | _services.Log.Warning(LogArea, $"The page choices could not be saved ({ex.GetType().Name}).", ex);
        DiscoveryRunner.cs | ScanAsync | 1 | ApplicationPackagerUI/Services | return new DiscoveryScanOutcome(null, ex.Message);
        DiscoveryRunner.cs | TestConnectionAsync | 1 | ApplicationPackagerUI/Services | catch (DiscoveryException ex) { return new DiscoveryScanOutcome(null, ex.Message); }
        DownloadAddresses.cs | TryInOrderAsync | 1 | ApplicationPackagerEngine/Services | var reason = SecretRedactor.Redact(SecretRedactor.WithoutQueries(ex.Message));
        DownloadService.cs | DownloadAsync | 1 | ApplicationPackagerEngine/Services | catch (InvalidOperationException ex) when (attempt < maxAttempts && !ex.Message.Contains("refused the credential", StringComparison.Ordinal))
        DownloadService.cs | DownloadAsync | 1 | ApplicationPackagerEngine/Services | onProgress?.Invoke($"Download failed (attempt {attempt}): {SecretRedactor.Redact(SecretRedactor.WithoutQueries(ex.Message))}. Retrying in {retryDelaySec}s...");
        DpContentAuditLog.cs | Read | 1 | ApplicationPackagerEngine/Services/DpContent | _log?.Warning(LogArea, $"The DP content audit log could not be read ({ex.GetType().Name}).", ex);
        DpContentAuditLog.cs | Write | 1 | ApplicationPackagerEngine/Services/DpContent | _log?.Warning(LogArea, $"An audit record could not be written ({ex.GetType().Name}).", ex);
        DpContentManagerViewModel.Actions.cs | ExportAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(LogArea, $"The {format} report could not be written ({ex.GetType().Name}).", ex);
        DpContentManagerViewModel.Actions.cs | PlanAndRunAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(LogArea, $"The state before a write could not be read ({FailureName(ex)}).", ex);
        DpContentManagerViewModel.Actions.cs | PlanAndRunAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | if (generation == Generation) StatusMessage = PlainMessage(ex, PrepareFailed);
        DpContentManagerViewModel.Actions.cs | WaitForBackgroundRunAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(LogArea, $"A run that continued in the background failed ({FailureName(ex)}).", ex);
        DpContentManagerViewModel.History.cs | LoadHistoryAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(LogArea, $"The audit log read failed ({ex.GetType().Name}).", ex);
        DpContentManagerViewModel.cs | ApplyPreferencesAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(LogArea, $"The page choices could not be read ({ex.GetType().Name}).", ex);
        DpContentManagerViewModel.cs | PlainMessage | 1 | ApplicationPackagerUI/ViewModels/Pages | => SecretMask.Apply(s.Message) + CollectionComplianceViewModel.SiteHint,
        DpContentManagerViewModel.cs | PlainMessage | 1 | ApplicationPackagerUI/ViewModels/Pages | ConfigMgrSessionException s => SecretMask.Apply(s.Message),
        DpContentManagerViewModel.cs | PlainMessage | 1 | ApplicationPackagerUI/ViewModels/Pages | ConfigMgrSessionException { Failure: ConfigMgrFailure.AccessDenied } s => SecretMask.Apply(s.Message) + AccessHint,
        DpContentManagerViewModel.cs | Release | 1 | ApplicationPackagerUI/ViewModels/Pages | try { visit.Cancel(); } catch (AggregateException ex) { Services.Log.Warning(LogArea, $"A read did not stop cleanly ({ex.InnerException?.GetType().Name}).", ex); }
        DpContentManagerViewModel.cs | RunLoadAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(LogArea, $"The DP content read failed ({FailureName(ex)}).", ex);
        DpContentManagerViewModel.cs | RunLoadAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | StatusMessage = PlainMessage(ex, LoadFailed);
        DpContentManagerViewModel.cs | SaveAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(LogArea, $"The page choices could not be saved ({ex.GetType().Name}).", ex);
        DpContentPlan.cs | DpContentPlan | 1 | ApplicationPackagerUI/Services | if (entries.Count != plan.Items.Count || entries.Where((e, i) => !ReferenceEquals(e.Item, plan.Items[i])).Any())
        DpContentService.Apply.cs | ApplyAsync | 1 | ApplicationPackagerEngine/Services/DpContent | _log?.Warning(LogArea, $"{change.Kind} stopped with an unexpected error: {ex.GetType().Name}.", ex);
        DpContentService.Apply.cs | ApplyOneAsync | 1 | ApplicationPackagerEngine/Services/DpContent | return Refused(change, "the current copies of the content could not be read before the removal, so nothing was removed. " + ex.Message);
        DpContentService.Apply.cs | ApplyOneAsync | 1 | ApplicationPackagerEngine/Services/DpContent | stopped = "the current copies of the content could not be read before this part, so nothing more was removed. " + ex.Message;
        DpContentService.Apply.cs | ReportProgress | 1 | ApplicationPackagerEngine/Services/DpContent | _log?.Warning(LogArea, $"A progress report failed ({ex.GetType().Name}).", ex);
        DpContentService.cs | Parse | 1 | ApplicationPackagerEngine/Services/DpContent | _log?.Warning(LogArea, $"ConfigMgr returned DP content data that could not be read ({ex.GetType().Name}).", ex);
        DpContentSiteRead.cs | Parse | 1 | ApplicationPackagerEngine/Services/DpContent | I(e, "BeforeMessage", -1), S(e, "BeforeMessageTime")));
        DpContentSiteRead.cs | Parse | 1 | ApplicationPackagerEngine/Services/DpContent | nals[I(e, "Index")] = S(e, "Nal");
        DpContentSiteRead.cs | Parse | 1 | ApplicationPackagerEngine/Services/DpContent | read.AppliedRows.Add(new Applied(S(e, "PackageId").ToUpperInvariant(), S(e, "Nal"), S(e, "Status"), S(e, "Failure"), I(e, "StateNow", -1), S(e, "BeforeRefresh"),
        DpContentSiteRead.cs | Parse | 1 | ApplicationPackagerEngine/Services/DpContent | read.Contents.Add(new Content(S(e, "PackageId").ToUpperInvariant(), S(e, "Name"), S(e, "Type"), D(e, "SizeKb"), S(e, "ObjectId")));
        DpContentSiteRead.cs | Parse | 1 | ApplicationPackagerEngine/Services/DpContent | read.DeploymentsRead = B(e, "Read");
        DpContentSiteRead.cs | Parse | 1 | ApplicationPackagerEngine/Services/DpContent | read.Deployments[S(e, "PackageId")] = I(e, "Count");
        DpContentSiteRead.cs | Parse | 1 | ApplicationPackagerEngine/Services/DpContent | read.Dps.Add(new Dp(S(e, "Nal"), S(e, "Name"), S(e, "SiteCode"), B(e, "IsPullDp"), S(e, "ResourceType")));
        DpContentSiteRead.cs | Parse | 1 | ApplicationPackagerEngine/Services/DpContent | read.PullSources.Add((S(e, "Nal"), S(e, "Source")));
        DpContentSiteRead.cs | Parse | 1 | ApplicationPackagerEngine/Services/DpContent | read.StateRead = B(e, "Read");
        DpContentSiteRead.cs | Parse | 1 | ApplicationPackagerEngine/Services/DpContent | read.TotalPairs = I(e, "Pairs", -1);
        DpContentSiteRead.cs | S | 1 | ApplicationPackagerEngine/Services/DpContent | private static double D(JsonElement e, string name) => double.TryParse(S(e, name), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 0;
        DpContentSiteRead.cs | S | 1 | ApplicationPackagerEngine/Services/DpContent | private static int I(JsonElement e, string name, int fallback = 0) => Int(S(e, name), fallback);
        ExceptionText.cs | Append | 1 | ApplicationPackagerEngine/Services/Logging | foreach (var inner in aggregate.InnerExceptions) Append(text, inner, depth + 1);
        ExceptionText.cs | Append | 1 | ApplicationPackagerEngine/Services/Logging | if (ex is AggregateException aggregate)
        ExceptionText.cs | Append | 1 | ApplicationPackagerEngine/Services/Logging | if (ex.InnerException is { } next) Append(text, next, depth + 1);
        ExceptionText.cs | Append | 1 | ApplicationPackagerEngine/Services/Logging | var message = ScriptPosition().Replace(ex.Message ?? "", "(script position left out)");
        ExceptionText.cs | Describe | 1 | ApplicationPackagerEngine/Services/Logging | Append(text, ex, 0);
        ExceptionText.cs | Describe | 1 | ApplicationPackagerEngine/Services/Logging | var stack = (ex.StackTrace ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(MaxFrames).ToList();
        FeedAccess.cs | EntriesStrict | 1 | ApplicationPackagerEngine/Services/VendorImport | catch (JsonException ex) { throw new InvalidOperationException($"The file of the feed credentials ({Path.GetFileName(settingsPath)}) cannot be read ({ex.Message}). Nothing was changed; repair or delete the file.", ex); }
        FeedAuthTransports.cs | GetAsync | 1 | ApplicationPackagerEngine/Services/VendorImport | catch (HttpRequestException ex) { throw new FeedFetchException("The connection to the token host broke.", ex); }
        FeedAuthTransports.cs | GetAsync | 1 | ApplicationPackagerEngine/Services/VendorImport | catch (HttpRequestException ex) { throw new FeedFetchException($"The token host {tokenAddress.Host} could not be reached: {ex.HttpRequestError}.", ex); }
        FeedFetcher.cs |  | 1 | ApplicationPackagerEngine/Services/VendorImport | public sealed class FeedFetchException(string message, Exception? inner = null) : Exception(SecretRedactor.Redact(message), inner);
        FeedFetcher.cs | FetchCoreAsync | 1 | ApplicationPackagerEngine/Services/VendorImport | : $"{Host(current)} could not be reached: {ex.HttpRequestError}.", ex);
        FeedFetcher.cs | FetchCoreAsync | 1 | ApplicationPackagerEngine/Services/VendorImport | ? $"The certificate of {Host(current)} was refused: {ex.InnerException!.Message}"
        FeedFetcher.cs | FetchCoreAsync | 1 | ApplicationPackagerEngine/Services/VendorImport | var certificate = ex.InnerException is System.Security.Authentication.AuthenticationException;
        FeedFetcher.cs | FetchCoreAsync | 1 | ApplicationPackagerEngine/Services/VendorImport | { throw new FeedFetchException($"The connection to {Host(current)} broke while the document was read.", ex); }
        FeedSignatureVerifier.cs | Verify | 1 | ApplicationPackagerEngine/Services/VendorImport | catch (CryptographicException ex) { return Fail("The signature could not be checked: " + ex.Message); }
        FeedSignatureVerifier.cs | VerifyCore | 1 | ApplicationPackagerEngine/Services/VendorImport | SignatureResult Result(bool valid, string? error) => new(valid, subject, issuer, keyHash, error);
        FeedSignatureVerifier.cs | VerifyCore | 1 | ApplicationPackagerEngine/Services/VendorImport | private static SignatureResult Fail(string error) => new(false, null, null, null, error);
        FeedValidator.cs | Validate | 1 | ApplicationPackagerEngine/Services/VendorImport | result = new ValidatedDefinition("(unreadable)", new AppDefinition(), "", [Block("Unreadable", $"The definition cannot be checked: {ex.Message}", "(unreadable)")], [], []);
        FeedValidator.cs | Validate | 1 | ApplicationPackagerEngine/Services/VendorImport | return Refuse($"The document is not valid JSON or is nested deeper than {MaxDepth} levels (line {ex.LineNumber + 1}, position {ex.BytePositionInLine + 1}): {ex.Message}");
        FeedValidator.cs | ValidateDefinition | 1 | ApplicationPackagerEngine/Services/VendorImport | Add("Unreadable", $"The definition cannot be read; a property that the format does not know, or a value of the wrong kind: {ex.Message}");
        FileRetry.cs | MoveReplacing | 1 | ApplicationPackagerEngine/Services | catch (IOException ex) when (IsSharingViolation(ex) && DateTime.UtcNow < deadline)
        FileRetry.cs | ReadAllText | 1 | ApplicationPackagerEngine/Services | catch (IOException ex) when (IsSharingViolation(ex) && DateTime.UtcNow < deadline)
        FileVersionScraper.cs | EnsureCacheDir | 1 | ApplicationPackagerEngine/Scrapers | $"The FileVersion cache folder cannot be used: {dir}. Check that the folder exists and that this Windows user can read and write it. {ex.Message}", ex);
        FileVersionScraper.cs | MoveIntoPlace | 1 | ApplicationPackagerEngine/Scrapers | System.Diagnostics.Trace.WriteLine($"The move of '{partPath}' onto '{outFile}' was refused ({ex.GetType().Name}: {ex.Message}); a whole file from another run is in place.");
        GitHubApiStatusService.cs | QueryAsync | 1 | ApplicationPackagerEngine/Services | return new GitHubApiStatus(authenticated, GitHubAuth.TokenSource, null, null, null, ex.Message);
        HygieneAuditLog.cs | Read | 1 | ApplicationPackagerEngine/Services/SiteHygiene | _log?.Warning(LogArea, $"The Site Hygiene audit log could not be read ({ex.GetType().Name}).", ex);
        HygieneAuditLog.cs | Write | 1 | ApplicationPackagerEngine/Services/SiteHygiene | _log?.Warning(LogArea, $"An audit record could not be written ({ex.GetType().Name}).", ex);
        HygieneChecks.Relationships.cs | Inventory | 1 | ApplicationPackagerEngine/Services/SiteHygiene | var isCircular = circular.Contains(e);
        HygieneChecks.Relationships.cs | RelationshipChecks | 2 | ApplicationPackagerEngine/Services/SiteHygiene | Add(F("DEP-01", "Dependency", Key(e), Pair(e),
        HygieneChecks.Relationships.cs | RelationshipChecks | 1 | ApplicationPackagerEngine/Services/SiteHygiene | Add(F("DEP-02", "Dependency", Key(e), Pair(e),
        HygieneChecks.Relationships.cs | RelationshipChecks | 1 | ApplicationPackagerEngine/Services/SiteHygiene | Add(F("DEP-03", "Dependency", Key(e), Pair(e),
        HygieneChecks.Relationships.cs | RelationshipChecks | 1 | ApplicationPackagerEngine/Services/SiteHygiene | Add(F("DEP-04", "Dependency", Key(e), Pair(e),
        HygieneChecks.Relationships.cs | RelationshipChecks | 1 | ApplicationPackagerEngine/Services/SiteHygiene | Add(F("DEP-05", "Dependency", Key(e), Pair(e),
        HygieneChecks.Relationships.cs | RelationshipChecks | 1 | ApplicationPackagerEngine/Services/SiteHygiene | Add(F("SUP-02", "Supersedence", Key(e), Pair(e),
        HygieneChecks.Relationships.cs | RelationshipChecks | 1 | ApplicationPackagerEngine/Services/SiteHygiene | Add(F("SUP-03", "Supersedence", Key(e), Pair(e),
        HygieneChecks.Relationships.cs | RelationshipChecks | 1 | ApplicationPackagerEngine/Services/SiteHygiene | Add(F("SUP-04", "Supersedence", Key(e), Pair(e),
        HygieneEngine.cs | Run | 1 | ApplicationPackagerEngine/Services/SiteHygiene | log?.Warning(SiteHygieneService.LogArea, $"The check family {string.Join(", ", family.CheckIds)} failed ({ex.GetType().Name}): {ex.Message}", ex);
        HygieneSiteRead.cs | Parse | 1 | ApplicationPackagerEngine/Services/SiteHygiene | Detail = S(e, "Detail")
        HygieneSiteRead.cs | Parse | 1 | ApplicationPackagerEngine/Services/SiteHygiene | Failure = S(e, "Failure"),
        HygieneSiteRead.cs | Parse | 1 | ApplicationPackagerEngine/Services/SiteHygiene | State = S(e, "State") switch
        HygieneSiteRead.cs | Parse | 1 | ApplicationPackagerEngine/Services/SiteHygiene | Total = I(e, "Total"),
        HygieneSiteRead.cs | Parse | 1 | ApplicationPackagerEngine/Services/SiteHygiene | if (!B(e, "Same")) read.OtherConnection = true;
        HygieneSiteRead.cs | Parse | 1 | ApplicationPackagerEngine/Services/SiteHygiene | read.Applied.Add((S(e, "Status"), S(e, "Failure")));
        HygieneSiteRead.cs | Parse | 1 | ApplicationPackagerEngine/Services/SiteHygiene | read.AppliedDetails.Add(S(e, "Detail"));
        HygieneSiteRead.cs | Parse | 1 | ApplicationPackagerEngine/Services/SiteHygiene | read.AppliedNotes.Add(S(e, "Note"));
        HygieneSiteRead.cs | Parse | 1 | ApplicationPackagerEngine/Services/SiteHygiene | read.Coverage[S(e, "Set")] = (I(e, "Done"), I(e, "Total"));
        HygieneSiteRead.cs | Parse | 1 | ApplicationPackagerEngine/Services/SiteHygiene | read.Queries += I(e, "Count");
        HygieneSiteRead.cs | Parse | 1 | ApplicationPackagerEngine/Services/SiteHygiene | read.SiteCode = S(e, "Code").Trim().ToUpperInvariant();
        HygieneSiteRead.cs | Parse | 1 | ApplicationPackagerEngine/Services/SiteHygiene | read.StateDetail = S(e, "Detail");
        HygieneSiteRead.cs | Parse | 1 | ApplicationPackagerEngine/Services/SiteHygiene | read.StateFailure = S(e, "Failure");
        HygieneSiteRead.cs | Parse | 1 | ApplicationPackagerEngine/Services/SiteHygiene | read.StateRead = B(e, "Read");
        HygieneSiteRead.cs | Parse | 2 | ApplicationPackagerEngine/Services/SiteHygiene | var set = S(e, "Set");
        HygieneSiteRead.cs | Text | 1 | ApplicationPackagerEngine/Services/SiteHygiene | private static int I(JsonElement e, string name) => int.TryParse(S(e, name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0;
        HygieneStores.cs | Read | 1 | ApplicationPackagerEngine/Services/SiteHygiene | log?.Warning(SiteHygieneService.LogArea, $"The {what} file could not be read ({ex.GetType().Name}); it is ignored.", ex);
        HygieneStores.cs | ReadForChange | 1 | ApplicationPackagerEngine/Services/SiteHygiene | log?.Warning(SiteHygieneService.LogArea, $"The {what} file could not be read before a change ({ex.GetType().Name}); it was not changed.", ex);
        IAppLog.cs |  | 1 | ApplicationPackagerEngine/Services/Logging | public static void Error(this IAppLog log, string area, string message, Exception? ex) => log.Write(AppLogLevel.Error, area, message + " " + ExceptionText.Describe(ex));
        IAppLog.cs |  | 1 | ApplicationPackagerEngine/Services/Logging | public static void Info(this IAppLog log, string area, string message, Exception? ex) => log.Write(AppLogLevel.Info, area, message + " " + ExceptionText.Describe(ex));
        IAppLog.cs |  | 1 | ApplicationPackagerEngine/Services/Logging | public static void Warning(this IAppLog log, string area, string message, Exception? ex) => log.Write(AppLogLevel.Warning, area, message + " " + ExceptionText.Describe(ex));
        IconExtractionService.cs | ExtractFromExe | 1 | ApplicationPackagerEngine/Services | return new IconResult { Success = false, ErrorMessage = ex.Message };
        IconExtractionService.cs | ReadMsiIcon | 1 | ApplicationPackagerEngine/Services | onLog?.Invoke($"MSI icon PE read failed      : {ex.Message}");
        IconExtractionService.cs | ReadPeIcon | 1 | ApplicationPackagerEngine/Services | onLog?.Invoke($"Icon fallback failed         : {ex.Message}");
        IconExtractionService.cs | StageIcon | 1 | ApplicationPackagerEngine/Services | onLog?.Invoke($"Icon staging failed          : {ex.Message}");
        IconPackStartup.cs | RunAsync | 1 | ApplicationPackagerUI/Services | Trace.WriteLine($"The icon pack check at startup failed: {ex.Message}");
        InstalledApplicationsService.cs | Enumerate | 1 | ApplicationPackagerEngine/Services/DetectionTester | catch (Exception ex) when (IsReadFailure(ex))
        InstalledApplicationsService.cs | TryRead | 1 | ApplicationPackagerEngine/Services/DetectionTester | catch (Exception ex) when (IsReadFailure(ex))
        InstalledValueRunner.cs | Run | 1 | ApplicationPackagerBuild | output.Error(ex.Message);
        InstallerAnalysisContract.cs |  | 1 | ApplicationPackagerEngine/Services/InstallerAnalysis | public class InstallerAnalysisException(string message, Exception? inner = null) : Exception(message, inner);
        InstallerAnalysisPage.xaml.cs | OnPreviewDragOver | 1 | ApplicationPackagerUI/Views/Pages | e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        InstallerAnalysisPage.xaml.cs | OnPreviewDrop | 1 | ApplicationPackagerUI/Views/Pages | _log?.Warning(InstallerAnalysisViewModel.LogArea, $"A drop could not be handled ({ex.GetType().Name}).", ex);
        InstallerAnalysisPage.xaml.cs | OnPreviewDrop | 1 | ApplicationPackagerUI/Views/Pages | if (DroppedPaths(e.Data) is not { } paths) return;
        InstallerAnalysisPrompts.cs | Guard | 1 | ApplicationPackagerUI/Services | log.Warning(InstallerAnalysisViewModel.LogArea, $"{what} ({ex.GetType().Name}).", ex);
        InstallerAnalysisService.Metadata.cs | ReadZipPackage | 1 | ApplicationPackagerEngine/Services/InstallerAnalysis | notes.Add(ex.Message);
        InstallerAnalysisService.Payload.cs | ListPayloadCoreAsync | 1 | ApplicationPackagerEngine/Services/InstallerAnalysis | if (BoundedZip.IsSymbolicLink(e)) return new PayloadEntry(e.FullName, e.Length, false, "Link", "") { Description = LinkDescription };
        InstallerAnalysisService.Payload.cs | ListPayloadCoreAsync | 1 | ApplicationPackagerEngine/Services/InstallerAnalysis | var isDirectory = BoundedZip.IsDirectory(e);
        InstallerAnalysisService.cs | Bounded | 1 | ApplicationPackagerEngine/Services/InstallerAnalysis | throw new InstallerAnalysisException(TooLargeNote, ex);
        InstallerAnalysisService.cs | Bounded | 1 | ApplicationPackagerEngine/Services/InstallerAnalysis | throw new InstallerAnalysisException(failureMessage, ex);
        InstallerAnalysisService.cs | ComputeSha256Async | 1 | ApplicationPackagerEngine/Services/InstallerAnalysis | throw new InstallerAnalysisException("The file could not be read to compute its SHA-256; another program may hold it open.", ex);
        InstallerAnalysisService.cs | ReadSignature | 1 | ApplicationPackagerEngine/Services/InstallerAnalysis | var (error, signer, timestamper) = AuthenticodeNative.VerifyFile(path, cacheOnly: true);
        InstallerAnalysisSessions.cs | StopAndWait | 1 | ApplicationPackagerUI/Services | catch (AggregateException) { return false; }
        InstallerAnalysisViewModel.cs | AnalyzeCoreAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | StatusMessage = PlainMessage(failure, FailedMessage);
        InstallerAnalysisViewModel.cs | AnalyzeCoreAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | _services.Log.Warning(LogArea, $"Analysis failed: {subject} error={failure?.GetType().Name}.", failure);
        InstallerAnalysisViewModel.cs | ApplyPreferencesAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | _services.Log.Warning(LogArea, $"The page choices could not be read ({ex.GetType().Name}).", ex);
        InstallerAnalysisViewModel.cs | CopyJson | 1 | ApplicationPackagerUI/ViewModels/Pages | _services.Log.Warning(LogArea, $"The JSON could not be built ({ex.GetType().Name}).", ex);
        InstallerAnalysisViewModel.cs | CopySummary | 1 | ApplicationPackagerUI/ViewModels/Pages | _services.Log.Warning(LogArea, $"The summary could not be built ({ex.GetType().Name}).", ex);
        InstallerAnalysisViewModel.cs | ExportAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | StatusMessage = PlainMessage(failure, $"The {format} report could not be written. The log has the details.");
        InstallerAnalysisViewModel.cs | ExportAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | _services.Log.Warning(LogArea, $"The {format} report could not be written ({failure?.GetType().Name}).", failure);
        InstallerAnalysisViewModel.cs | ExtractInner | 1 | ApplicationPackagerUI/ViewModels/Pages | StatusMessage = PlainMessage(failure, ExtractFailedMessage) + PartialText(partial);
        InstallerAnalysisViewModel.cs | ExtractInner | 1 | ApplicationPackagerUI/ViewModels/Pages | _services.Log.Warning(LogArea, $"An inner installer could not be copied ({failure?.GetType().Name}).", failure);
        InstallerAnalysisViewModel.cs | ExtractInner | 1 | ApplicationPackagerUI/ViewModels/Pages | var (result, failure, cancelled, partial) = await ExtractToFolderAsync(frame, [row.Entry], folder, $"Copying {row.Name}.");
        InstallerAnalysisViewModel.cs | ExtractPayload | 1 | ApplicationPackagerUI/ViewModels/Pages | StatusMessage = PlainMessage(failure, PayloadExtractFailedMessage) + PartialText(partial);
        InstallerAnalysisViewModel.cs | ExtractPayload | 1 | ApplicationPackagerUI/ViewModels/Pages | _services.Log.Warning(LogArea, $"The payload could not be extracted ({failure?.GetType().Name}).", failure);
        InstallerAnalysisViewModel.cs | ExtractPayload | 1 | ApplicationPackagerUI/ViewModels/Pages | var (result, failure, cancelled, partial) = await ExtractToFolderAsync(frame, null, folder, $"Extracting the payload of {frame.Name}.");
        InstallerAnalysisViewModel.cs | ExtractToFolderAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | return (cancelled ? null : result, failure, cancelled, partial);
        InstallerAnalysisViewModel.cs | ExtractToSessionAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | StatusMessage = PlainMessage(failure, ExtractFailedMessage);
        InstallerAnalysisViewModel.cs | ExtractToSessionAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | _services.Log.Warning(LogArea, $"An entry could not be extracted ({failure?.GetType().Name}).", failure);
        InstallerAnalysisViewModel.cs | Hash | 1 | ApplicationPackagerUI/ViewModels/Pages | StatusMessage = PlainMessage(failure, "The SHA-256 could not be computed. The log has the details.");
        InstallerAnalysisViewModel.cs | Hash | 1 | ApplicationPackagerUI/ViewModels/Pages | _services.Log.Warning(LogArea, $"The SHA-256 could not be computed ({failure?.GetType().Name}).", failure);
        InstallerAnalysisViewModel.cs | LoadPayloadAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | _services.Log.Warning(LogArea, $"The payload could not be listed ({ex.GetType().Name}).", ex);
        InstallerAnalysisViewModel.cs | LoadPayloadAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | frame.PayloadLeftOutReason = ex switch { SevenZipNotFoundException => SevenZipNotFoundReason, PayloadNotListedException => ex.Message.TrimEnd('.'), _ => null };
        InstallerAnalysisViewModel.cs | LoadPayloadAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | frame.PayloadMessage = PlainMessage(ex, "The payload could not be listed. The log has the details.");
        InstallerAnalysisViewModel.cs | LoadRegistryAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | _services.Log.Warning(LogArea, $"The registry settings could not be read ({ex.GetType().Name}).", ex);
        InstallerAnalysisViewModel.cs | LoadRegistryAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | frame.RegistryMessage = PlainMessage(ex, "The registry settings could not be read. The log has the details.");
        InstallerAnalysisViewModel.cs | LoadStringsAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | _services.Log.Warning(LogArea, $"The strings could not be read ({ex.GetType().Name}).", ex);
        InstallerAnalysisViewModel.cs | LoadStringsAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | frame.StringsMessage = PlainMessage(ex, "The strings could not be read. The log has the details.");
        InstallerAnalysisViewModel.cs | ReleaseAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | _services.Log.Warning(LogArea, $"The analysis session could not be removed ({ex.GetType().Name}).", ex);
        InstallerAnalysisViewModel.cs | SavePreferencesAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | _services.Log.Warning(LogArea, $"The page choices could not be saved ({ex.GetType().Name}).", ex);
        InstallerAnalysisViewModel.cs | SessionAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | _services.Log.Warning(LogArea, $"The analysis session could not be created ({ex.GetType().Name}).", ex);
        InstallerAnalysisViewModel.cs | SessionAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | _services.Log.Warning(LogArea, $"The analysis session owner could not be written ({ex.GetType().Name}).", ex);
        InstallerAnalysisViewModel.cs | ShowPayload | 1 | ApplicationPackagerUI/ViewModels/Pages | var rows = payload.Select(e => new PayloadRow(e)).ToList();
        InstallerSignatureScanner.cs | IdentifyByArchiveLayout | 1 | ApplicationPackagerEngine/Services | && zipEntries.Any(e => LeafOf(e) == "AppDeployToolkitMain.ps1"))
        InstallerSignatureScanner.cs | IdentifyByArchiveLayout | 1 | ApplicationPackagerEngine/Services | if (!nupkgEntries.Any(e => IsRootEntry(e) && e.EndsWith(".nuspec", StringComparison.OrdinalIgnoreCase)))
        InstallerSignatureScanner.cs | IdentifyByArchiveLayout | 1 | ApplicationPackagerEngine/Services | if (zipEntries.Any(e => LeafOf(e) == "Deploy-Application.ps1")
        InstallerSignatureScanner.cs | IdentifyByArchiveLayout | 1 | ApplicationPackagerEngine/Services | if (zipEntries.Any(e => LeafOf(e) is "PSAppDeployToolkit.psm1" or "PSAppDeployToolkit.psd1" or "Invoke-AppDeployToolkit.ps1"))
        InstallerSignatureScanner.cs | IdentifyByArchiveLayout | 1 | ApplicationPackagerEngine/Services | return nupkgEntries.Any(e => LeafOf(e).StartsWith("{pkg}", StringComparison.OrdinalIgnoreCase)
        IntuneCompatibilityFindings.cs | Build | 1 | ApplicationPackagerEngine/Services | findings.Add(new(Blocking, "DetectionNotMappable", ex.Message));
        IntuneDeploymentService.cs | BuildAndPublishAsync | 1 | ApplicationPackagerUI/Services | PublicationRecords.TryAppend(manifest, PublicationRecords.Intune, PublicationRecords.Failed, null, options.TenantId, ex.Message, log);
        IntuneDeploymentService.cs | BuildAndPublishAsync | 1 | ApplicationPackagerUI/Services | return IntuneRunOutcome.BuildFailed($"build failed: {ex.Message}");
        IntuneDeploymentService.cs | BuildAndPublishAsync | 1 | ApplicationPackagerUI/Services | return IntuneRunOutcome.PublishFailed(winNote, $"publish failed: {ex.Message}") with { ArtifactPath = intuneWinPath, TenantId = tenantId, Cloud = cloud };
        IntuneDeploymentService.cs | BuildAndPublishAsync | 1 | ApplicationPackagerUI/Services | return IntuneRunOutcome.PublishFailed(winNote, ex.Message) with { ArtifactPath = intuneWinPath, TenantId = tenantId, Cloud = cloud };
        OneClickRowRunner.cs | RunAsync | 1 | ApplicationPackagerUI/Services | var message = $"The pending Intune package copy failed: {ex.Message}";
        OneClickRowRunner.cs | RunAsync | 1 | ApplicationPackagerUI/Services | shareCopyError = $"The Intune package was not copied to the ConfigMgr share: {copyError.Message}";
        PackagerExecutionService.cs | CopyIntuneArtifactToShare | 1 | ApplicationPackagerUI/Services | var message = $"The Intune package was not copied to the ConfigMgr share: {ex.Message}";
        IntunePublishService.cs | ApplySupersedenceAsync | 1 | ApplicationPackagerEngine/Services | return Fail($"the relation could not be written: {ex.Message}");
        IntunePublishService.cs | ApplySupersedenceAsync | 1 | ApplicationPackagerEngine/Services | return Fail(ex.Message);
        IntunePublishService.cs | ApplySupersedenceAsync | 1 | ApplicationPackagerEngine/Services | { return Fail($"the relations of the new app could not be read, so nothing was written: {ex.Message}"); }
        IntunePublishService.cs | SendWithRetryAsync | 1 | ApplicationPackagerEngine/Services | catch (Exception ex) when (attempt < _maxRetries && !throttleOnly && IntuneRetry.IsTransient(ex, repeatable, ct.IsCancellationRequested))
        IntuneRequirementRules.cs | Build | 1 | ApplicationPackagerEngine/Services | throw new IntuneRequirementSigningException(ex.Message);
        IntuneRequirementRules.cs | Translate | 1 | ApplicationPackagerEngine/Services | result.Add(new(spec, null, ex.Message));
        IntuneSupersedenceFlow.cs | PrepareAsync | 1 | ApplicationPackagerEngine/Services/Supersedence | log?.Invoke($"Supersedence not applied   : the lookup of the older Intune app failed: {ex.Message}");
        IntuneWinPackageReader.cs | OpenPackage | 1 | ApplicationPackagerEngine/Services | throw new InvalidDataException($"{path} is not a valid .intunewin package (not a zip archive).", ex);
        JsonQueryScraper.cs | ParseSegments | 1 | ApplicationPackagerEngine/Scrapers | else if (int.TryParse(inner, out var idx))
        LegacyDashboardImport.cs | Apply | 1 | ApplicationPackagerEngine/Services/SiteHygiene | _log?.Warning(SiteHygieneService.LogArea, $"The dashboard history could not be copied ({ex.GetType().Name}).", ex);
        LegacyDashboardImport.cs | Apply | 1 | ApplicationPackagerEngine/Services/SiteHygiene | _log?.Warning(SiteHygieneService.LogArea, $"The dashboard import failed ({ex.GetType().Name}).", ex);
        LegacyDashboardImport.cs | Apply | 1 | ApplicationPackagerEngine/Services/SiteHygiene | historyProblem = ex.Message.Replace(" Nothing was imported.", " The history was not copied.", StringComparison.Ordinal);
        LegacyDashboardImport.cs | Plan | 1 | ApplicationPackagerEngine/Services/SiteHygiene | _log?.Warning(SiteHygieneService.LogArea, "The dashboard import was refused: " + ex.Message);
        LegacyDashboardImport.cs | Plan | 1 | ApplicationPackagerEngine/Services/SiteHygiene | _log?.Warning(SiteHygieneService.LogArea, $"The dashboard import was refused: the files could not be read ({ex.GetType().Name}).", ex);
        LegacyDashboardImport.cs | Plan | 1 | ApplicationPackagerEngine/Services/SiteHygiene | return new LegacyImportPlan(folder, [], 0, false, ex.Message);
        LegacyDashboardImport.cs | ReadHistory | 1 | ApplicationPackagerEngine/Services/SiteHygiene | catch (InvalidDataException ex) when (ex.Message == MetricsHistoryStore.NoKnownColumns)
        LegacyDashboardImport.cs | SuiteFolders | 1 | ApplicationPackagerEngine/Services/SiteHygiene | log?.Warning(SiteHygieneService.LogArea, $"A suite install folder could not be resolved ({ex.GetType().Name}).", ex);
        LegacyDashboardImport.cs | SuiteFolders | 1 | ApplicationPackagerEngine/Services/SiteHygiene | log?.Warning(SiteHygieneService.LogArea, $"The suite install folder could not be read from the registry ({ex.GetType().Name}).", ex);
        LiveAlerts.cs | Append | 1 | ApplicationPackagerEngine/Services/SiteHygiene | ArgumentNullException.ThrowIfNull(e);
        LiveAlerts.cs | Append | 1 | ApplicationPackagerEngine/Services/SiteHygiene | log?.Warning(SiteHygieneService.LogArea, $"The alerts log could not be written ({ex.GetType().Name}).", ex);
        LiveAlerts.cs | Append | 1 | ApplicationPackagerEngine/Services/SiteHygiene | var bytes = Encoding.UTF8.GetBytes(Line(e) + "\r\n");
        LiveAlerts.cs | Line | 1 | ApplicationPackagerEngine/Services/SiteHygiene | DateTime.SpecifyKind(e.TimeUtc, DateTimeKind.Utc).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture) + "\t" + Clean(e.Metric, 40) + "\t" + Clean(e.Message, MaxMessage);
        LocalSourceResolver.cs |  | 1 | ApplicationPackagerEngine/Services | public sealed class NoWebVersionSourceException(string message, Exception inner) : InvalidOperationException(message, inner);
        MainWindow.Chrome.cs | OnSourceInitialized | 1 | ApplicationPackagerUI/Views/Windows | base.OnSourceInitialized(e);
        MaintenanceApplyTemplateWindow.xaml.cs | OnClosing | 1 | ApplicationPackagerUI/Views/Windows | base.OnClosing(e);
        MaintenanceTemplateStore.cs | Delete | 1 | ApplicationPackagerEngine/Services/MaintenanceWindows | _log?.Warning(LogArea, $"A template could not be deleted ({ex.GetType().Name}).", ex);
        MaintenanceTemplateStore.cs | Delete | 1 | ApplicationPackagerEngine/Services/MaintenanceWindows | catch (Exception ex) when (IsStorageFailure(ex))
        MaintenanceTemplateStore.cs | ReadUserTemplates | 1 | ApplicationPackagerEngine/Services/MaintenanceWindows | _log?.Warning(LogArea, $"A user template file could not be read and is skipped ({ex.GetType().Name}).", ex);
        MaintenanceTemplateStore.cs | ReadUserTemplates | 1 | ApplicationPackagerEngine/Services/MaintenanceWindows | _log?.Warning(LogArea, $"The templates folder could not be read ({ex.GetType().Name}).", ex);
        MaintenanceTemplateStore.cs | ReadUserTemplates | 1 | ApplicationPackagerEngine/Services/MaintenanceWindows | catch (Exception ex) when (IsStorageFailure(ex))
        MaintenanceTemplateStore.cs | ReadUserTemplates | 1 | ApplicationPackagerEngine/Services/MaintenanceWindows | catch (Exception ex) when (ex is JsonException or NotSupportedException || IsStorageFailure(ex))
        MaintenanceTemplateStore.cs | Save | 1 | ApplicationPackagerEngine/Services/MaintenanceWindows | _log?.Warning(LogArea, $"A template could not be saved ({ex.GetType().Name}).", ex);
        MaintenanceTemplateStore.cs | Save | 1 | ApplicationPackagerEngine/Services/MaintenanceWindows | catch (Exception ex) when (IsStorageFailure(ex))
        MaintenanceWindowEditorViewModel.cs | CheckSchedule | 1 | ApplicationPackagerUI/ViewModels/Windows | var (schedule, error) = BuildSchedule();
        MaintenanceWindowEditorViewModel.cs | UpdatePreview | 1 | ApplicationPackagerUI/ViewModels/Windows | var (schedule, error) = BuildSchedule();
        MaintenanceWindowEditorWindow.xaml.cs | OnClosing | 1 | ApplicationPackagerUI/Views/Windows | base.OnClosing(e);
        MaintenanceWindowService.cs | ApplyAsync | 1 | ApplicationPackagerEngine/Services/MaintenanceWindows | _log?.Warning(LogArea, $"{change.Kind} stopped with an unexpected error: {SecretMask.Apply($"{ex.GetType().Name}: {ex.Message}", [])}", ex);
        MaintenanceWindowService.cs | LoggedReadFailure | 1 | ApplicationPackagerEngine/Services/MaintenanceWindows | _log?.Warning(LogArea, $"Reading maintenance windows failed in the ConfigMgr session: {ex.Message}");
        MaintenanceWindowService.cs | ReadAsync | 1 | ApplicationPackagerEngine/Services/MaintenanceWindows | ConfigMgrFailure.AccessDenied => $"{ex.Message} {AccessHint}",
        MaintenanceWindowService.cs | ReadAsync | 1 | ApplicationPackagerEngine/Services/MaintenanceWindows | ConfigMgrFailure.ScriptFailed => LoggedReadFailure(ex),
        MaintenanceWindowService.cs | ReadAsync | 1 | ApplicationPackagerEngine/Services/MaintenanceWindows | _ => ex.Message
        MaintenanceWindowService.cs | ReadAsync | 1 | ApplicationPackagerEngine/Services/MaintenanceWindows | _log?.Warning(LogArea, $"The maintenance window list could not be read ({ex.GetType().Name}).", ex);
        MaintenanceWindowService.cs | RunWriteAsync | 1 | ApplicationPackagerEngine/Services/MaintenanceWindows | _log?.Warning(LogArea, $"{change.Kind} returned output that could not be read ({ex.GetType().Name}).", ex);
        MaintenanceWindowService.cs | RunWriteAsync | 1 | ApplicationPackagerEngine/Services/MaintenanceWindows | return new WriteRun(null, Fail(change, WriteFailureMessage(ex, collection, windowName)), writes);
        MaintenanceWindowService.cs | WriteFailureMessage | 1 | ApplicationPackagerEngine/Services/MaintenanceWindows | _log?.Warning(LogArea, $"A change failed in the ConfigMgr session: {ex.Message}");
        MaintenanceWindowService.cs | WriteFailureMessage | 1 | ApplicationPackagerEngine/Services/MaintenanceWindows | return $"The result of the change to window {windowName} on {collection} is not known: {ex.Message} Refresh the list to see the current state.";
        MaintenanceWindowService.cs | WriteFailureMessage | 1 | ApplicationPackagerEngine/Services/MaintenanceWindows | return ex.Message;
        MaintenanceWindowsViewModel.cs | ApplyPreferencesAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | _services.Log.Warning(LogArea, $"The page choices could not be read ({ex.GetType().Name}).", ex);
        MaintenanceWindowsViewModel.cs | ApplyWindowFilter | 1 | ApplicationPackagerUI/ViewModels/Pages | var stillShown = _selectedWindows.Select(s => Rows.FirstOrDefault(r => SameRow(r, s))).OfType<MaintenanceWindowRow>().ToList();
        MaintenanceWindowsViewModel.cs | DeleteTemplate | 1 | ApplicationPackagerUI/ViewModels/Pages | StatusMessage = ex is MaintenanceWindowException m ? SecretMask.Apply(m.Message) : TemplateDeleteFailed;
        MaintenanceWindowsViewModel.cs | DeleteTemplate | 1 | ApplicationPackagerUI/ViewModels/Pages | _services.Log.Warning(LogArea, $"A template could not be deleted ({ex.GetType().Name}).", ex);
        MaintenanceWindowsViewModel.cs | ExportAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | StatusMessage = ex is MaintenanceWindowException m ? SecretMask.Apply(m.Message) : ReportFailed(format);
        MaintenanceWindowsViewModel.cs | ExportAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | _services.Log.Warning(LogArea, $"The {format} report could not be written ({ex.GetType().Name}).", ex);
        MaintenanceWindowsViewModel.cs | LoadCoreAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | connection = PlainMessage(ex, LoadFailed);
        MaintenanceWindowsViewModel.cs | LoadCoreAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | if (generation == _generation) _services.Log.Warning(LogArea, $"The maintenance windows could not be read ({FailureName(ex)}).", ex);
        MaintenanceWindowsViewModel.cs | LoadTemplatesAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | _services.Log.Warning(LogArea, $"The templates could not be read ({ex.GetType().Name}).", ex);
        MaintenanceWindowsViewModel.cs | PlainMessage | 1 | ApplicationPackagerUI/ViewModels/Pages | => SecretMask.Apply(s.Message) + SiteHint,
        MaintenanceWindowsViewModel.cs | PlainMessage | 1 | ApplicationPackagerUI/ViewModels/Pages | ConfigMgrSessionException s => SecretMask.Apply(s.Message),
        MaintenanceWindowsViewModel.cs | PlainMessage | 1 | ApplicationPackagerUI/ViewModels/Pages | ConfigMgrSessionException { Failure: ConfigMgrFailure.AccessDenied } s => SecretMask.Apply(s.Message) + AccessHint,
        MaintenanceWindowsViewModel.cs | PlainMessage | 1 | ApplicationPackagerUI/ViewModels/Pages | ConfigMgrSessionException { Failure: ConfigMgrFailure.InvalidSiteCode or ConfigMgrFailure.DriveNotConnected or ConfigMgrFailure.ModuleNotFound } s
        MaintenanceWindowsViewModel.cs | PlainMessage | 1 | ApplicationPackagerUI/ViewModels/Pages | ConfigMgrSessionException { Failure: ConfigMgrFailure.Unexpected } => fallback,
        MaintenanceWindowsViewModel.cs | PlainMessage | 1 | ApplicationPackagerUI/ViewModels/Pages | MaintenanceWindowException m => SecretMask.Apply(m.Message),
        MaintenanceWindowsViewModel.cs | RunPlanAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | catch (Exception ex) { list.Add((request, null, ex)); }
        MaintenanceWindowsViewModel.cs | SavePreferencesAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | _services.Log.Warning(LogArea, $"The page choices could not be saved ({ex.GetType().Name}).", ex);
        MaintenanceWindowsViewModel.cs | SaveTemplateAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | _services.Log.Warning(LogArea, $"A template could not be saved ({ex.GetType().Name}).", ex);
        MaintenanceWindowsViewModel.cs | SaveTemplateAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | var message = ex is MaintenanceWindowException m ? SecretMask.Apply(m.Message) : TemplateSaveFailed;
        MaintenanceWindowsViewModel.cs | ShowDetails | 1 | ApplicationPackagerUI/ViewModels/Pages | foreach (var line in Project(s, MaintenanceWindowEditorViewModel.PreviewCount)) NextOccurrences.Add(line);
        MaintenanceWindowsViewModel.cs | WaitForBackgroundRunAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | _services.Log.Warning(LogArea, $"A run that continued in the background failed ({FailureName(ex)}).", ex);
        MecmScriptSigningPs.cs | DetectionFunctions | 1 | ApplicationPackagerEngine/Services/Signing | catch { Write-Host "Detection read-back unavailable: $($_.Exception.Message)" }
        MecmScriptSigningPs.cs | DetectionFunctions | 1 | ApplicationPackagerEngine/Services/Signing | catch { throw ("The detection script '{0}' carries no intact signature from the build's certificate and was not sent: {1} Re-run the Stage phase with signing enabled." -f $ScriptFile, $_.Exception.Message) }
        MecmScriptSigningPs.cs | ReadBackHelpers | 1 | ApplicationPackagerEngine/Services/Signing | Write-Host "A stored script carried an encoded block that is not valid base64: $($_.Exception.Message)"
        MecmScriptSigningPs.cs | ReadBackHelpers | 1 | ApplicationPackagerEngine/Services/Signing | catch { Write-Host "Could not parse SDMPackageXML for a script read-back: $($_.Exception.Message)"; return $null }
        MecmTarget.cs | AppendDistributionBody | 1 | ApplicationPackagerEngine/Services | sb.AppendLine("  if ($_.Exception.Message -match 'already been targeted|already distributed|already been distributed|No content destination was found') {");
        MecmTarget.cs | AppendTaskSequenceRepair | 1 | ApplicationPackagerEngine/Services | catch { Write-Host "Cleanup could not return to the site drive: $($_.Exception.Message)"; return }
        MecmTarget.cs | AppendTaskSequenceRepair | 1 | ApplicationPackagerEngine/Services | catch { Write-Host "The deployment type '$name' of this run was not removed: $($_.Exception.Message)" }
        MecmTarget.cs | AppendTaskSequenceRepair | 1 | ApplicationPackagerEngine/Services | catch { Write-Host "The incomplete application was not removed: $($_.Exception.Message)" }
        MecmTarget.cs | AppendTestDeploymentBody | 1 | ApplicationPackagerEngine/Services | sb.AppendLine("  if ($_.Exception.Message -match 'already (exists|deployed|been deployed)') {");
        MecmTarget.cs | BuildPackageScript | 1 | ApplicationPackagerEngine/Services | sb.AppendLine("  } catch { Write-Host \"Application icon not applied : $($_.Exception.Message)\" }");
        MecmTarget.cs | BuildPackageScript | 1 | ApplicationPackagerEngine/Services | sb.AppendLine("} catch { Write-Host \"Revision cleanup skipped: $($_.Exception.Message)\" }");
        MecmTarget.cs | BuildPackageScript | 1 | ApplicationPackagerEngine/Services | sb.AppendLine($"            try {{ Set-CMApplication -Name '{Esc(appName)}' -IconLocationFile $idemIcon -ErrorAction Stop; Write-Host 'Application icon set         : {Esc(manifest.Icon)}' }} catch {{ Write-Host \"Application icon not applied : $($_.Exception.Message)\" }}");
        MecmTarget.cs | CheckChainAsync | 1 | ApplicationPackagerEngine/Services | return [$"The chain check failed: {ex.Message}"];
        MecmTarget.cs | FindOlderVersionAsync | 1 | ApplicationPackagerEngine/Services | return new(null, [], $"the lookup of the older version failed: {ex.Message}");
        MecmTarget.cs | PackageAsync | 1 | ApplicationPackagerEngine/Services | return new PackagingResult { Success = false, ErrorMessage = ex.Message };
        MecmTarget.cs | RunSupersedenceAsync | 1 | ApplicationPackagerEngine/Services | return new(SupersedenceStepStatus.NotApplied, ex.Message, []);
        MetricsHistoryStore.cs | Append | 1 | ApplicationPackagerEngine/Services/SiteHygiene | _log?.Warning(SiteHygieneService.LogArea, $"The metrics history could not be written ({ex.GetType().Name}); the refresh was not recorded.", ex);
        MetricsHistoryStore.cs | DeleteTemporaryFile | 1 | ApplicationPackagerEngine/Services/SiteHygiene | _log?.Warning(SiteHygieneService.LogArea, $"A temporary metrics history file could not be deleted ({ex.GetType().Name}).", ex);
        MetricsHistoryStore.cs | ImportIfEmpty | 1 | ApplicationPackagerEngine/Services/SiteHygiene | _log?.Warning(SiteHygieneService.LogArea, $"The imported metrics history could not be written ({ex.GetType().Name}).", ex);
        MetricsHistoryStore.cs | PruneIfDue | 1 | ApplicationPackagerEngine/Services/SiteHygiene | _log?.Warning(SiteHygieneService.LogArea, $"The metrics history could not be pruned ({ex.GetType().Name}).", ex);
        MetricsHistoryStore.cs | ReadCounted | 1 | ApplicationPackagerEngine/Services/SiteHygiene | _log?.Warning(SiteHygieneService.LogArea, $"The metrics history could not be read ({ex.GetType().Name}).", ex);
        Mk.cs | OnInitialized | 1 | ApplicationPackagerUI/Controls/Mock | base.OnInitialized(e);
        MsiDatabase.cs | CopyStream | 1 | ApplicationPackagerEngine/Services/InstallerAnalysis | if (error != MsiNative.Success) throw new InvalidDataException($"A stream could not be read (error {error}).");
        MsiDatabase.cs | Open | 1 | ApplicationPackagerEngine/Services/InstallerAnalysis | throw new InvalidDataException($"The file is not a readable Windows Installer {(patch ? "patch" : "database")} (error {error}).");
        MsiDatabase.cs | Query | 2 | ApplicationPackagerEngine/Services/InstallerAnalysis | if (error != MsiNative.Success) throw new InvalidDataException($"A table query failed (error {error}).");
        MsiDatabase.cs | Query | 1 | ApplicationPackagerEngine/Services/InstallerAnalysis | if (error != MsiNative.Success) throw new InvalidDataException($"A table row could not be read (error {error}).");
        MsiIconReader.cs | Read | 1 | ApplicationPackagerEngine/Services | onLog?.Invoke($"MSI icon read failed         : {ex.Message}");
        NsisRegistryReader.cs | Read | 1 | ApplicationPackagerEngine/Services/InstallerScripts | for (var e = 0; e < ctx.EntriesCount; e++)
        NsisRegistryReader.cs | Read | 1 | ApplicationPackagerEngine/Services/InstallerScripts | var sectionName = string.IsNullOrEmpty(section) ? SectionOf(e) : section + ": " + SectionOf(e);
        NsisScriptReader.cs | OnInitEntries | 1 | ApplicationPackagerEngine/Services/InstallerScripts | for (var e = 0; e < count; e++)
        NsisScriptReader.cs | OnInitEntries | 1 | ApplicationPackagerEngine/Services/InstallerScripts | for (var e = start; e < end; e++)
        NsisScriptReader.cs | OnInitEntries | 2 | ApplicationPackagerEngine/Services/InstallerScripts | var target = CallTarget(e);
        NsisScriptReader.cs | Read | 1 | ApplicationPackagerEngine/Services/InstallerScripts | for (var e = 0; e < ctx.EntriesCount; e++)
        NvdRequestPacer.cs | ReserveSlot | 1 | ApplicationPackagerEngine/Services/Vulnerability | Warn("mutex", $"NVD request limit: the shared lock is not available ({ex.Message}); the limit of this process alone is used", log);
        NvdRequestPacer.cs | ReserveSlot | 1 | ApplicationPackagerEngine/Services/Vulnerability | Warn("path", $"NVD request limit: the state folder is not available ({ex.Message}); the limit of this process alone is used", log);
        NvdRequestPacer.cs | ReserveSlot | 1 | ApplicationPackagerEngine/Services/Vulnerability | Warn("write", $"NVD request limit: the state file cannot be written ({ex.Message}); the limit of this process alone is used", log);
        OneClickHistoryWindow.xaml.cs | OneClickHistoryWindow | 1 | ApplicationPackagerUI/Views/Windows | catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { failure = ex.Message; }
        OneClickPlanViewModel.cs | RunAsync | 1 | ApplicationPackagerUI/ViewModels/Windows | _context.Log?.Invoke("One Click run stopped: " + ex.Message);
        OneClickPlanViewModel.cs | RunAsync | 1 | ApplicationPackagerUI/ViewModels/Windows | stopped = ex.Message;
        OperationHistoryWindow.xaml.cs | OnKeyDown | 1 | ApplicationPackagerUI/Views/Windows | base.OnKeyDown(e);
        PackagerDiscoveryService.cs | DiscoverAsync | 1 | ApplicationPackagerUI/Services | Status = $"Read error: {ex.Message}"
        PackagerExecutionService.cs | CreateProfileSnapshot | 1 | ApplicationPackagerUI/Services | catch (Exception ex) when (ex.Message.Contains("SigningCertificateUnavailable", StringComparison.Ordinal)
        PackagerExecutionService.cs | CreateProfileSnapshot | 1 | ApplicationPackagerUI/Services | failure = ex.Message;
        PackagerExecutionService.cs | CreateProfileSnapshot | 1 | ApplicationPackagerUI/Services | refusal = ex.Message;
        PackagerExecutionService.cs | CreateProfileSnapshot | 1 | ApplicationPackagerUI/Services | || ex.Message == NoSigningServiceGate.NotLoadedMessage)
        PackagerExecutionService.cs | CreateRowSnapshot | 1 | ApplicationPackagerUI/Services | catch (Exception ex) when (ex.Message.Contains("SigningCertificateUnavailable", StringComparison.Ordinal)
        PackagerExecutionService.cs | CreateRowSnapshot | 1 | ApplicationPackagerUI/Services | refusal = ex.Message;
        PackagerExecutionService.cs | CreateRowSnapshot | 1 | ApplicationPackagerUI/Services | || ex.Message == NoSigningServiceGate.NotLoadedMessage)
        PackagerExecutionService.cs | PackageAsync | 1 | ApplicationPackagerUI/Services | detail = ex.Message;
        PackagerExecutionService.cs | PackageCoreAsync | 1 | ApplicationPackagerUI/Services | return new PackagerExecutionResult { ExitCode = 1, StdErr = ex.Message };
        PackagerExecutionService.cs | PrepareChildBridge | 1 | ApplicationPackagerUI/Services | catch (Exception ex) when (ex.Message.Contains("SigningCertificateUnavailable", StringComparison.Ordinal)
        PackagerExecutionService.cs | PrepareChildBridge | 1 | ApplicationPackagerUI/Services | refusal = new PackagerExecutionResult { ExitCode = 1, StdErr = ex.Message };
        PackagerExecutionService.cs | PrepareChildBridge | 1 | ApplicationPackagerUI/Services | || ex.Message == NoSigningServiceGate.NotLoadedMessage)
        PackagerExecutionService.cs | RecordExternalStage | 1 | ApplicationPackagerUI/Services | CompleteInventoryOperation(operationId, InventoryOutcome.Failed, ex.Message, onOutputLine);
        PackagerExecutionService.cs | ReviewIntuneCompatibility | 1 | ApplicationPackagerUI/Services | return Unread(ex.Message);
        PackagerExecutionService.cs | ReviewedStageRefusal | 1 | ApplicationPackagerUI/Services | return $"The stage manifest {path} cannot be read, so its version cannot be compared with the reviewed version: {ex.Message} Nothing was published.";
        PackagerExecutionService.cs | StageCoreAsync | 1 | ApplicationPackagerUI/Services | return new PackagerExecutionResult { ExitCode = 1, StdErr = ex.Message };
        PackagerExecutionService.cs | StagedContentRefusal | 1 | ApplicationPackagerUI/Services | return ex.Message;
        PackagerStageSeal.cs | Seal | 1 | ApplicationPackagerEngine/Services/Workbench | message = $"No build record sealed: {ex.Message}";
        PackagesPage.Cve.cs | CopyCveIdsAsync | 1 | ApplicationPackagerUI/Views/Pages | Packages.AppendLog($"CVE ids not copied: {ex.Message}");
        PackagesPage.Cve.cs | OpenCveWindowAsync | 1 | ApplicationPackagerUI/Views/Pages | Packages.AppendLog($"CVE window not opened: {ex.Message}");
        PackagesPage.xaml.cs | Page_DragOver | 1 | ApplicationPackagerUI/Views/Pages | e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        PackagesPage.xaml.cs | Page_Drop | 1 | ApplicationPackagerUI/Views/Pages | if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        PackagesPage.xaml.cs | Page_Drop | 1 | ApplicationPackagerUI/Views/Pages | var paths = e.Data.GetData(DataFormats.FileDrop) as string[];
        PackagesViewModel.Byo.cs | SaveDroppedInstallerAsApplicationAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | AddLogLine($"Save as Application failed: {ex.Message}");
        PackagesViewModel.Byo.cs | SaveDroppedInstallerAsApplicationAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | _snackbarService.Show("Save As Application", ex.Message,
        PackagesViewModel.Cve.cs | WriteCveReportAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | AddLogLine($"CVE report failed: {ex.Message}");
        PackagesViewModel.Cve.cs | WriteCveReportAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | AddLogLine($"CVE report not opened: {ex.Message}");
        PackagingOutcomeComposer.cs | ConfigMgrDetail | 1 | ApplicationPackagerEngine/Services | if (!string.IsNullOrWhiteSpace(error)) return error;
        PivotsAuditLog.cs | Read | 1 | ApplicationPackagerEngine/Services/PivotsScripts | _log?.Warning(LogArea, $"The Pivots and Scripts audit log could not be read ({ex.GetType().Name}).", ex);
        PivotsAuditLog.cs | ReadSession | 1 | ApplicationPackagerEngine/Services/PivotsScripts | _log?.Warning(LogArea, $"The Pivots and Scripts audit log could not be read ({ex.GetType().Name}).", ex);
        PivotsAuditLog.cs | Write | 1 | ApplicationPackagerEngine/Services/PivotsScripts | _log?.Warning(LogArea, $"An audit record could not be written ({ex.GetType().Name}).", ex);
        PivotsLibrary.cs | LoadFolder | 1 | ApplicationPackagerEngine/Services/PivotsScripts | log?.Warning(LogArea, $"The library folder could not be read ({ex.GetType().Name}).", ex);
        PivotsParametersViewModel.cs | Check | 1 | ApplicationPackagerUI/ViewModels/Windows | var (typed, error) = PivotsParameterCheck.Check(Parameter, Value);
        PivotsScriptsPage.xaml.cs | PivotsScriptsPage | 1 | ApplicationPackagerUI/Views/Pages | editor.PreviewKeyDown += (_, e) => OnEditorKey(editor, words, e);
        PivotsScriptsPlan.cs | PivotsPlan | 1 | ApplicationPackagerUI/Services | if (entries.Count != plan.Items.Count || entries.Where((e, i) => !ReferenceEquals(e.Item, plan.Items[i])).Any())
        PivotsScriptsService.Apply.cs | ApplyAsync | 1 | ApplicationPackagerEngine/Services/PivotsScripts | _log?.Warning(LogArea, $"{change.Kind} stopped with an unexpected error: {ex.GetType().Name}.", ex);
        PivotsScriptsService.Apply.cs | ApplyAsync | 1 | ApplicationPackagerEngine/Services/PivotsScripts | outcome = Refused(change, ex.Message);
        PivotsScriptsService.Apply.cs | PivotRow | 1 | ApplicationPackagerEngine/Services/PivotsScripts | if (state == 1 && string.IsNullOrWhiteSpace(error) && (exit ?? 0) == 0)
        PivotsScriptsService.Apply.cs | PivotRow | 1 | ApplicationPackagerEngine/Services/PivotsScripts | if (state is 1 or 2 || !string.IsNullOrWhiteSpace(error))
        PivotsScriptsService.Apply.cs | PivotRow | 1 | ApplicationPackagerEngine/Services/PivotsScripts | return new DeviceResult(id, name, PivotsDeviceStates.Failed, PivotsResults.Cut(string.IsNullOrWhiteSpace(error) ? output : error.Trim()),
        PivotsScriptsService.Apply.cs | RunAsync | 1 | ApplicationPackagerEngine/Services/PivotsScripts | _log?.Warning(LogArea, $"{change.Kind} stopped after its Started audit record with an unexpected error: {ex.GetType().Name}.", ex);
        PivotsScriptsService.Apply.cs | RunAsync | 1 | ApplicationPackagerEngine/Services/PivotsScripts | return Refused(change, ex.Message);
        PivotsScriptsService.Apply.cs | ScriptActionAsync | 1 | ApplicationPackagerEngine/Services/PivotsScripts | : AuthorRefusal(change, now) ?? ex.Message;
        PivotsScriptsService.Apply.cs | ScriptActionAsync | 1 | ApplicationPackagerEngine/Services/PivotsScripts | message = ex.Message.Contains("changed after the plan was made", StringComparison.Ordinal)
        PivotsScriptsService.Apply.cs | SendPivotAsync | 1 | ApplicationPackagerEngine/Services/PivotsScripts | return new SendResult(null, null, "", ex.Message + " Nothing was sent.", false);
        PivotsScriptsService.Apply.cs | SendPivotAsync | 1 | ApplicationPackagerEngine/Services/PivotsScripts | return new SendResult(null, null, "", ex.Message + " The site answered the run, but its answer was not read, so the operation ID is not known.", true);
        PivotsScriptsService.Apply.cs | SendPivotAsync | 1 | ApplicationPackagerEngine/Services/PivotsScripts | return new SendResult(null, null, "", ex.Message, ex.MayHaveReachedSite);
        PivotsScriptsService.Apply.cs | SendScriptAsync | 1 | ApplicationPackagerEngine/Services/PivotsScripts | return new SendResult(null, null, "", SessionMessage(ex, ScriptRights) + (reached ? "" : " Nothing reached a client."), reached);
        PivotsScriptsService.Apply.cs | SubmitAsync | 1 | ApplicationPackagerEngine/Services/PivotsScripts | audit.Append(new PivotsAuditRecord(default, _user(), change.Kind.ToString(), "Finished", "Failed", runId, "", 0, null, hash, null, ex.Message));
        PivotsScriptsService.Apply.cs | SubmitAsync | 1 | ApplicationPackagerEngine/Services/PivotsScripts | defineError = ex.Message;
        PivotsScriptsService.Apply.cs | SubmitAsync | 1 | ApplicationPackagerEngine/Services/PivotsScripts | return new PivotsOutcome(change, false, "The script was not created. " + ex.Message, null, [], false, null);
        PivotsScriptsService.Apply.cs | WaitAsync | 1 | ApplicationPackagerEngine/Services/PivotsScripts | PivotsOutcome End(bool stopped, string error, bool timedOut = false) => Finish(run, audit, stopped, error, timedOut);
        PivotsScriptsService.Apply.cs | WaitAsync | 1 | ApplicationPackagerEngine/Services/PivotsScripts | _log?.Warning(LogArea, $"A status answer could not be read ({ex.GetType().Name}); the wait goes on.", ex);
        PivotsScriptsService.Apply.cs | WaitAsync | 2 | ApplicationPackagerEngine/Services/PivotsScripts | lastError = ex.Message;
        PivotsScriptsService.cs | I | 1 | ApplicationPackagerEngine/Services/PivotsScripts | int.TryParse(S(e, name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : fallback;
        PivotsScriptsService.cs | RunAsync | 1 | ApplicationPackagerEngine/Services/PivotsScripts | throw new PivotsServiceException(SessionMessage(ex, rights));
        PivotsScriptsService.cs | SessionMessage | 1 | ApplicationPackagerEngine/Services/PivotsScripts | ConfigMgrFailure.ScriptFailed => KnownRefusal(ex.Message) ?? "ConfigMgr refused the request. The log has the details." + (rights is null ? "" : " " + rights),
        PivotsScriptsService.cs | TestConnectionAsync | 1 | ApplicationPackagerEngine/Services/PivotsScripts | lines.Add("Administration service: " + ex.Message);
        PivotsScriptsService.cs | TestConnectionAsync | 1 | ApplicationPackagerEngine/Services/PivotsScripts | lines.Add("ConfigMgr session: " + ex.Message);
        PivotsScriptsViewModel.History.cs | LoadHistoryAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(LogArea, $"The audit log read failed ({ex.GetType().Name}).", ex);
        PivotsScriptsViewModel.History.cs | LoadHistoryAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(LogArea, $"The saved sessions could not be listed ({ex.GetType().Name}).", ex);
        PivotsScriptsViewModel.History.cs | LoadHistoryAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | auditProblem = PlainMessage(ex, HistoryReadFailed);
        PivotsScriptsViewModel.History.cs | LoadHistoryAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | sessionProblem = PlainMessage(ex, SessionsReadFailed);
        PivotsScriptsViewModel.History.cs | OnAppClosing | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(LogArea, $"The Finished record of a run could not be written at exit ({ex.GetType().Name}).", ex);
        PivotsScriptsViewModel.History.cs | OpenSession | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(LogArea, $"A saved session could not be read ({ex.GetType().Name}).", ex);
        PivotsScriptsViewModel.History.cs | OpenSession | 1 | ApplicationPackagerUI/ViewModels/Pages | if (generation == Generation) StatusMessage = PlainMessage(ex, SessionGone);
        PivotsScriptsViewModel.History.cs | TestConnection | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(LogArea, $"The connection test failed ({FailureName(ex)}).", ex);
        PivotsScriptsViewModel.History.cs | TestConnection | 1 | ApplicationPackagerUI/ViewModels/Pages | if (generation == Generation) ConnectionResult = PlainMessage(ex, ConnectionFailed);
        PivotsScriptsViewModel.Results.cs | ExportAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(LogArea, $"The {format} report could not be written ({ex.GetType().Name}).", ex);
        PivotsScriptsViewModel.Results.cs | ExportAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | StatusMessage = PlainMessage(ex, $"The {format} report could not be written. The log has the details.");
        PivotsScriptsViewModel.Results.cs | ShowAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(LogArea, $"The raw responses of a session could not be read ({ex.GetType().Name}).", ex);
        PivotsScriptsViewModel.Results.cs | WaitAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(LogArea, $"The results of a run could not be read ({FailureName(ex)}).", ex);
        PivotsScriptsViewModel.Results.cs | WaitAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | note = PlainMessage(ex, WaitFailed);
        PivotsScriptsViewModel.Runs.cs | PlanAndRunAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(LogArea, $"The state before an action could not be read ({FailureName(ex)}).", ex);
        PivotsScriptsViewModel.Runs.cs | PlanAndRunAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | if (generation == Generation) StatusMessage = PlainMessage(ex, PrepareFailed);
        PivotsScriptsViewModel.Runs.cs | WaitForBackgroundRunAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(LogArea, $"An action that continued in the background failed ({FailureName(ex)}).", ex);
        PivotsScriptsViewModel.Scripts.cs | CheckDraft | 1 | ApplicationPackagerUI/ViewModels/Pages | CheckResult = PlainMessage(ex, CheckFailed);
        PivotsScriptsViewModel.Scripts.cs | CheckDraft | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(LogArea, $"The syntax check failed ({FailureName(ex)}).", ex);
        PivotsScriptsViewModel.Scripts.cs | CheckText | 1 | ApplicationPackagerUI/ViewModels/Pages | if (check.Errors.Count > 0) lines.Add($"{PivotsLabels.Count(check.Errors.Count, "syntax error")}: " + string.Join(" ", check.Errors.Take(10).Select(e => SecretMask.Apply(e))));
        PivotsScriptsViewModel.Scripts.cs | LoadLibraryAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(LogArea, $"The library could not be read ({ex.GetType().Name}).", ex);
        PivotsScriptsViewModel.Scripts.cs | LoadLibraryAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | StatusMessage = PlainMessage(ex, LibraryFailed);
        PivotsScriptsViewModel.Scripts.cs | LoadScriptsAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(LogArea, $"The site scripts could not be read ({FailureName(ex)}).", ex);
        PivotsScriptsViewModel.Scripts.cs | LoadScriptsAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | StatusMessage = PlainMessage(ex, ScriptsFailed);
        PivotsScriptsViewModel.Scripts.cs | LoadSelectedScriptAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(LogArea, $"A site script could not be read ({FailureName(ex)}).", ex);
        PivotsScriptsViewModel.Scripts.cs | LoadSelectedScriptAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | _detailProblem = PlainMessage(ex, ScriptReadFailed);
        PivotsScriptsViewModel.Scripts.cs | RunParameters | 1 | ApplicationPackagerUI/ViewModels/Pages | var (_, error) = PivotsParameterCheck.Check(parameter, value);
        PivotsScriptsViewModel.Targets.cs | ImportTargets | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(LogArea, $"A target file could not be read ({ex.GetType().Name}).", ex);
        PivotsScriptsViewModel.Targets.cs | ImportTargets | 1 | ApplicationPackagerUI/ViewModels/Pages | if (generation == Generation) StatusMessage = $"The file was not read: {ex.Message}";
        PivotsScriptsViewModel.Targets.cs | Resolve | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(LogArea, $"A target could not be resolved ({FailureName(ex)}).", ex);
        PivotsScriptsViewModel.Targets.cs | Resolve | 1 | ApplicationPackagerUI/ViewModels/Pages | StatusMessage = PlainMessage(ex, ResolveFailed);
        PivotsScriptsViewModel.cs | ApplyPreferencesAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(LogArea, $"The page choices could not be read ({ex.GetType().Name}).", ex);
        PivotsScriptsViewModel.cs | PlainMessage | 1 | ApplicationPackagerUI/ViewModels/Pages | => SecretMask.Apply(s.Message) + CollectionComplianceViewModel.SiteHint,
        PivotsScriptsViewModel.cs | PlainMessage | 1 | ApplicationPackagerUI/ViewModels/Pages | ConfigMgrSessionException s => SecretMask.Apply(s.Message),
        PivotsScriptsViewModel.cs | PlainMessage | 1 | ApplicationPackagerUI/ViewModels/Pages | ConfigMgrSessionException { Failure: ConfigMgrFailure.AccessDenied } s => SecretMask.Apply(s.Message) + AccessHint,
        PivotsScriptsViewModel.cs | PlainMessage | 1 | ApplicationPackagerUI/ViewModels/Pages | PivotsServiceException p => SecretMask.Apply(p.Message),
        PivotsScriptsViewModel.cs | Release | 1 | ApplicationPackagerUI/ViewModels/Pages | try { visit.Cancel(); } catch (AggregateException ex) { Services.Log.Warning(LogArea, $"A read did not stop cleanly ({ex.InnerException?.GetType().Name}).", ex); }
        PivotsScriptsViewModel.cs | SaveAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(LogArea, $"The page choices could not be saved ({ex.GetType().Name}).", ex);
        PivotsSessionStore.cs | Read | 1 | ApplicationPackagerEngine/Services/PivotsScripts | log?.Warning(LogArea, $"A session file could not be read ({ex.GetType().Name}).", ex);
        PivotsSessionStore.cs | Save | 1 | ApplicationPackagerEngine/Services/PivotsScripts | log?.Warning(LogArea, $"A session file could not be written ({ex.GetType().Name}).", ex);
        PivotsSessionStore.cs | Scrub | 1 | ApplicationPackagerEngine/Services/PivotsScripts | log?.Warning(LogArea, $"A session file of an earlier version could not be written again without its hashes ({ex.GetType().Name}).", ex);
        PivotsSessionStore.cs | Update | 1 | ApplicationPackagerEngine/Services/PivotsScripts | log?.Warning(LogArea, $"A session file could not be updated ({ex.GetType().Name}).", ex);
        PowerShellOptionsImport.cs | Preview | 1 | ApplicationPackagerUI/Services | return new PowerShellImportPreview(null, "The file is not valid JSON: " + ex.Message, [], none);
        PowerShellOptionsImport.cs | PreviewFile | 1 | ApplicationPackagerUI/Services | return new PowerShellImportPreview(path, "The file could not be read: " + ex.Message, [], new Dictionary<string, Action<AppSettings>>());
        PowerShellScriptInspector.cs |  | 1 | ApplicationPackagerEngine/Services/Workbench | Failure is not null ? ["Parser failure: " + Failure] : Errors.Select(e => e.ToString()).ToList();
        PowerShellScriptInspector.cs |  | 1 | ApplicationPackagerEngine/Services/Workbench | [void]$list.Add(@{ Line = $err.Extent.StartLineNumber; Column = $err.Extent.StartColumnNumber; Message = [string]$err.Message })
        PowerShellScriptInspector.cs |  | 1 | ApplicationPackagerEngine/Services/Workbench | catch { $failure = $_.Exception.Message }
        PowerShellScriptInspector.cs | InspectAsync | 1 | ApplicationPackagerEngine/Services/Workbench | return new ScriptInspection([], false, ex.Message);
        PowerShellScriptInspector.cs | ReadOutput | 1 | ApplicationPackagerEngine/Services/Workbench | return new ScriptInspection([], false, "Windows PowerShell returned output the inspector cannot read: " + ex.Message);
        ProductSigningCheck.cs | Publications | 1 | ApplicationPackagerEngine/Services/Deployments | log?.Warning(DeploymentService.LogArea, $"The inventory could not be read ({ex.GetType().Name}).", ex);
        ProductSigningCheck.cs | SigningRecord | 1 | ApplicationPackagerEngine/Services/Deployments | log?.Warning(DeploymentService.LogArea, $"A stage manifest could not be read ({ex.GetType().Name}).", ex);
        ProductSigningCheck.cs | TryLink | 1 | ApplicationPackagerEngine/Services/Deployments | log?.Warning(DeploymentService.LogArea, $"A packaged application could not be linked to its ConfigMgr identity ({ex.GetType().Name}).", ex);
        ProfileSource.cs | Resolve | 1 | ApplicationPackagerEngine/Services/Workbench | return new ProfileSource(applicationId, null, true) { Failure = ex.Message };
        Program.cs | Main | 1 | ApplicationPackagerBuild | output.Error($"ERROR: {ex.Message}");
        PublicationRecords.cs | TryAppend | 1 | ApplicationPackagerEngine/Services/Workbench | onLog?.Invoke($"Publication record not written: {ex.Message}");
        QueryTemplateStore.cs | ReadUserTemplates | 1 | ApplicationPackagerEngine/Services/Collections | _log?.Warning(LogArea, $"A user query template file could not be read ({ex.GetType().Name}).", ex);
        QueryTemplateStore.cs | ReadUserTemplates | 1 | ApplicationPackagerEngine/Services/Collections | _log?.Warning(LogArea, $"The user query templates folder could not be read ({ex.GetType().Name}).", ex);
        QueryTemplateStore.cs | ReadUserTemplates | 2 | ApplicationPackagerEngine/Services/Collections | catch (Exception ex) when (IsStorageFailure(ex))
        RemovedDefinitions.cs | NoticeFor | 1 | ApplicationPackagerEngine/Services | var parts = used.Select(e => $"The settings that named the definition {e.Name} ({e.Id}) now name {e.ReplacementName} ({e.ReplacementId}). {e.Message}");
        RequirementRuleBuilder.cs | ValueAsString | 1 | ApplicationPackagerEngine/Services | JsonElement e => e.ToString(),
        RingFolderOptionsViewModel.cs | ProbeNow | 1 | ApplicationPackagerUI/ViewModels/Pages | Shared.Services.Log.Warning(DeploymentShared.LogArea, $"Rings: the folders could not be checked ({DeploymentShared.FailureName(ex)}).", ex);
        RingPlanBuilding.cs | ApplyToAll | 1 | ApplicationPackagerUI/Services | catch (DeploymentServiceException ex) { return ([], ex.Message); }
        RingPlanBuilding.cs | FillOffsets | 1 | ApplicationPackagerUI/Services | catch (DeploymentServiceException ex) { return ([], ex.Message); }
        RingPlanBuilding.cs | FromCollections | 1 | ApplicationPackagerUI/Services | catch (DeploymentServiceException ex) { return ([], ex.Message); }
        RingPlanEditorWindow.xaml.cs | OnClosing | 1 | ApplicationPackagerUI/Views/Windows | base.OnClosing(e);
        RingPlanStore.cs | Delete | 1 | ApplicationPackagerEngine/Services/Deployments/Rings | _log?.Warning(LogArea, $"A ring plan could not be deleted ({ex.GetType().Name}).", ex);
        RingPlanStore.cs | Delete | 1 | ApplicationPackagerEngine/Services/Deployments/Rings | catch (Exception ex) when (IsStorageFailure(ex))
        RingPlanStore.cs | List | 1 | ApplicationPackagerEngine/Services/Deployments/Rings | Message = ex.Message;
        RingPlanStore.cs | List | 1 | ApplicationPackagerEngine/Services/Deployments/Rings | _log?.Warning(LogArea, $"The ring plans folder could not be read ({ex.GetType().Name}).", ex);
        RingPlanStore.cs | List | 1 | ApplicationPackagerEngine/Services/Deployments/Rings | catch (Exception ex) when (IsStorageFailure(ex))
        RingPlanStore.cs | Read | 1 | ApplicationPackagerEngine/Services/Deployments/Rings | _log?.Warning(LogArea, $"A ring plan file could not be read ({ex.GetType().Name}).", ex);
        RingPlanStore.cs | Read | 1 | ApplicationPackagerEngine/Services/Deployments/Rings | catch (Exception ex) when (IsStorageFailure(ex))
        RingPlanStore.cs | Save | 1 | ApplicationPackagerEngine/Services/Deployments/Rings | _log?.Warning(LogArea, $"A ring plan could not be saved ({ex.GetType().Name}).", ex);
        RingPlanStore.cs | Save | 1 | ApplicationPackagerEngine/Services/Deployments/Rings | catch (Exception ex) when (IsStorageFailure(ex))
        RingPlanStore.cs | StampOf | 1 | ApplicationPackagerEngine/Services/Deployments/Rings | catch (Exception ex) when (IsStorageFailure(ex))
        RingRunStore.cs | Close | 1 | ApplicationPackagerEngine/Services/Deployments/Rings | _log?.Warning(LogArea, $"A ring run could not be moved to the closed folder ({ex.GetType().Name}).", ex);
        RingRunStore.cs | Close | 1 | ApplicationPackagerEngine/Services/Deployments/Rings | catch (Exception ex) when (RingPlanStore.IsStorageFailure(ex))
        RingRunStore.cs | CreateLocked | 1 | ApplicationPackagerEngine/Services/Deployments/Rings | _log?.Warning(LogArea, $"A ring run file could not be written ({ex.GetType().Name}).", ex);
        RingRunStore.cs | CreateLocked | 1 | ApplicationPackagerEngine/Services/Deployments/Rings | catch (Exception ex) when (RingPlanStore.IsStorageFailure(ex))
        RingRunStore.cs | Dispose | 1 | ApplicationPackagerEngine/Services/Deployments/Rings | catch (Exception ex) when (RingPlanStore.IsStorageFailure(ex))
        RingRunStore.cs | IsHeld | 1 | ApplicationPackagerEngine/Services/Deployments/Rings | catch (Exception ex) when (RingPlanStore.IsStorageFailure(ex))
        RingRunStore.cs | List | 1 | ApplicationPackagerEngine/Services/Deployments/Rings | _log?.Warning(LogArea, $"The ring runs folder could not be listed ({ex.GetType().Name}).", ex);
        RingRunStore.cs | List | 1 | ApplicationPackagerEngine/Services/Deployments/Rings | catch (Exception ex) when (RingPlanStore.IsStorageFailure(ex))
        RingRunStore.cs | List | 1 | ApplicationPackagerEngine/Services/Deployments/Rings | skipped.Add($"{Path.GetFileName(file)}: {ex.Message}");
        RingRunStore.cs | Lock | 1 | ApplicationPackagerEngine/Services/Deployments/Rings | catch (Exception ex) when (RingPlanStore.IsStorageFailure(ex))
        RingRunStore.cs | LockInfo | 1 | ApplicationPackagerEngine/Services/Deployments/Rings | catch (Exception ex) when (RingPlanStore.IsStorageFailure(ex))
        RingRunStore.cs | NewLock | 1 | ApplicationPackagerEngine/Services/Deployments/Rings | _log?.Warning(LogArea, $"A ring run lock could not be made ({ex.GetType().Name}).", ex);
        RingRunStore.cs | NewLock | 1 | ApplicationPackagerEngine/Services/Deployments/Rings | catch (Exception ex) when (RingPlanStore.IsStorageFailure(ex))
        RingRunStore.cs | NewLock | 1 | ApplicationPackagerEngine/Services/Deployments/Rings | try { File.Delete(path); } catch (Exception ex) when (RingPlanStore.IsStorageFailure(ex)) { }
        RingRunStore.cs | OwnerText | 1 | ApplicationPackagerEngine/Services/Deployments/Rings | catch (Exception ex) when (RingPlanStore.IsStorageFailure(ex))
        RingRunStore.cs | ReadFile | 1 | ApplicationPackagerEngine/Services/Deployments/Rings | _log?.Warning(LogArea, $"A ring run file could not be read ({ex.GetType().Name}).", ex);
        RingRunStore.cs | ReadFile | 1 | ApplicationPackagerEngine/Services/Deployments/Rings | catch (Exception ex) when (RingPlanStore.IsStorageFailure(ex) && ex is not DeploymentServiceException)
        RingRunStore.cs | Save | 1 | ApplicationPackagerEngine/Services/Deployments/Rings | _log?.Warning(LogArea, $"A ring run file could not be saved ({ex.GetType().Name}).", ex);
        RingRunStore.cs | Save | 1 | ApplicationPackagerEngine/Services/Deployments/Rings | catch (Exception ex) when (RingPlanStore.IsStorageFailure(ex))
        RingRunStore.cs | Touch | 1 | ApplicationPackagerEngine/Services/Deployments/Rings | catch (Exception ex) when (RingPlanStore.IsStorageFailure(ex))
        RingService.cs | ApplyAsync | 1 | ApplicationPackagerEngine/Services/Deployments/Rings | _log?.Warning(LogArea, $"A ring {change.Kind} stopped with an unexpected error: {ex.GetType().Name}.", ex);
        RingService.cs | ApplyAsync | 1 | ApplicationPackagerEngine/Services/Deployments/Rings | outcome = Refused(change, ex.Message);
        RingService.cs | ApplyCreateRunAsync | 1 | ApplicationPackagerEngine/Services/Deployments/Rings | return Refused(change, $"the run file could not be written, so nothing was created. {ex.Message}");
        RingService.cs | ApplyUndoRunAsync | 1 | ApplicationPackagerEngine/Services/Deployments/Rings | $"Removed {Count(removed.Count, "deployment")} of the run, but the run file could not be updated: {ex.Message} The run file still lists the removed deployments as Created; Reconcile marks them Removed.",
        RingService.cs | ApplyUndoRunAsync | 1 | ApplicationPackagerEngine/Services/Deployments/Rings | return new RingOutcome(change, false, $"Undid the run, but it could not be closed: {ex.Message} Close the run when the folder can be written.{notLogged}", outcomes, null, []) { Run = TryRead(updated) };
        RingService.cs | AuditRing | 1 | ApplicationPackagerEngine/Services/Deployments/Rings | _log?.Warning(LogArea, $"A ring audit record could not be written ({ex.GetType().Name}).", ex);
        RingService.cs | CreateRingAsync | 1 | ApplicationPackagerEngine/Services/Deployments/Rings | : $"Deployment {id} was created, but the run file could not be updated ({ex.Message}). The ring stays Creating; Reconcile the run to adopt the deployment. Do not create it again by hand.";
        RingService.cs | CreateRingAsync | 1 | ApplicationPackagerEngine/Services/Deployments/Rings | ? $"The run file could not be updated after the create ({ex.Message}). The ring stays Creating; Reconcile the run."
        RingService.cs | CreateRingAsync | 1 | ApplicationPackagerEngine/Services/Deployments/Rings | var text = $"The run file could not be updated before the create of {label}, so the ring was not attempted. {ex.Message}";
        RingService.cs | ExpandAsync | 1 | ApplicationPackagerEngine/Services/Deployments/Rings | checks.AddRange(rules.Errors.Where(e => e.Index == r.Index || (e.Index == 0 && r.Index == 1)).Select(e => Fail(e.Message)));
        RingService.cs | Locked | 2 | ApplicationPackagerEngine/Services/Deployments/Rings | problem = ex.Message;
        RingService.cs | PrepareCreateRunAsync | 1 | ApplicationPackagerEngine/Services/Deployments/Rings | checks.AddRange(rules.Errors.Where(e => e.Index == 0).Select(e => Fail(e.Message)));
        RingService.cs | PrepareCreateRunAsync | 1 | ApplicationPackagerEngine/Services/Deployments/Rings | var rowChecks = rules.Errors.Where(e => e.Index == row.Index).Select(e => Fail(e.Message))
        RingService.cs | PreparePromoteAsync | 1 | ApplicationPackagerEngine/Services/Deployments/Rings | checks.AddRange(rules.Errors.Select(e => Fail(e.Message)));
        RingService.cs | PrepareRingAsync | 1 | ApplicationPackagerEngine/Services/Deployments/Rings | return change with { Checks = [new PreflightCheck(DeploymentCheckNames.TargetExists, DeploymentCheckResults.Unknown, ex.Message)], Impact = [] };
        RingService.cs | PrepareUndoRunAsync | 1 | ApplicationPackagerEngine/Services/Deployments/Rings | checks.Add(Check(DeploymentCheckResults.Unknown, ex.Message));
        RingService.cs | ProbeFolders | 1 | ApplicationPackagerEngine/Services/Deployments/Rings | catch (Exception ex) when (RingPlanStore.IsStorageFailure(ex))
        RingService.cs | ResolveCreatingAsync | 1 | ApplicationPackagerEngine/Services/Deployments/Rings | return ring with { Note = $"The create could not be resolved: {ex.Message} The ring stays Creating." };
        RingService.cs | Writable | 1 | ApplicationPackagerEngine/Services/Deployments/Rings | catch (Exception ex) when (RingPlanStore.IsStorageFailure(ex))
        ScheduleProjector.cs | NextOccurrences | 1 | ApplicationPackagerEngine/Services/MaintenanceWindows | DateTime? end = schedule.End is { } e ? Wall(e) : null;
        ScriptSignatureVerifier.cs | Verify | 1 | ApplicationPackagerEngine/Services/Signing | if (!intact && signer is not null && IsUntrustedChainError(error))
        ScriptSignatureVerifier.cs | Verify | 1 | ApplicationPackagerEngine/Services/Signing | var (error, signer, timestamper) = AuthenticodeNative.VerifyFile(Path.GetFullPath(path));
        ScriptSignatureVerifier.cs | Verify | 1 | ApplicationPackagerEngine/Services/Signing | var status = StatusFromError(error);
        ScriptSigningEditor.cs | RefreshCertificates | 1 | ApplicationPackagerUI/ViewModels/Pages | catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { failure = ex.Message; }
        ScriptSigningEditor.cs | TestConfigurationAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | TestResult = "Test failed: " + ex.Message;
        ScriptSigningService.cs | SignForCategory | 1 | ApplicationPackagerEngine/Services/Signing | $"Signing {category} script '{path}' failed and a timestamp is required: {reason}", inner);
        ScriptSigningService.cs | SignForCategory | 1 | ApplicationPackagerEngine/Services/Signing | if (timestampConfigured && IsNetworkError(error))
        ScriptSigningService.cs | SignForCategory | 1 | ApplicationPackagerEngine/Services/Signing | return SigningFailed($"The operating system signer returned 0x{error:X8}: {new Win32Exception(unchecked((int)error)).Message}");
        ScriptSigningService.cs | SignForCategory | 2 | ApplicationPackagerEngine/Services/Signing | return SigningFailed(ex.Message, ex);
        ScriptSigningService.cs | TestConfiguration | 1 | ApplicationPackagerEngine/Services/Signing | catch (AggregateException ex)
        ScriptSigningService.cs | TestConfiguration | 1 | ApplicationPackagerEngine/Services/Signing | result.Reason = ex.InnerException?.Message ?? "Signing failed.";
        ScriptSigningService.cs | TestConfiguration | 1 | ApplicationPackagerEngine/Services/Signing | result.Reason = ex.Message;
        SettingsPage.Search.cs | FocusableAfter | 1 | ApplicationPackagerUI/Views/Pages | .SelectMany(e => LogicalDescendants(e).OfType<FrameworkElement>().Prepend(e))
        SettingsPage.Search.cs | FocusableAfter | 1 | ApplicationPackagerUI/Views/Pages | return panel.Children.OfType<FrameworkElement>().SkipWhile(e => !ReferenceEquals(e, label)).Skip(1)
        SettingsPage.Search.cs | ParameterControl | 1 | ApplicationPackagerUI/Views/Pages | ? LogicalDescendants(panel).OfType<FrameworkElement>().FirstOrDefault(e => GetKey(e) == key)
        SettingsPage.Search.cs | PrecedingLabel | 1 | ApplicationPackagerUI/Views/Pages | bool Stops(DependencyObject e) => HoldsTypedValue(e) || e is FrameworkElement { Style: { } style } && headings.Contains(style);
        SettingsService.cs | Load | 1 | ApplicationPackagerUI/Services | MarkUnreadable(ex.Message);
        SettingsService.cs | Load | 1 | ApplicationPackagerUI/Services | settings = new AppSettings { FirstRunCompleted = false, SiteCodeSaved = false, Systems = new SystemsInUse(), StagingRootMigrated = true, ReadProblem = ex.Message };
        SettingsService.cs | ReadSettingsText | 1 | ApplicationPackagerUI/Services | catch (IOException ex) when (FileRetry.IsSharingViolation(ex))
        SettingsService.cs | ReadSettingsText | 1 | ApplicationPackagerUI/Services | if (DateTime.UtcNow >= deadline) return (null, ex.Message);
        SettingsService.cs | ReadSettingsText | 1 | ApplicationPackagerUI/Services | return (null, ex.Message);
        SettingsViewModel.Staging.cs | AllowStagingFolder | 1 | ApplicationPackagerUI/ViewModels/Pages | _snackbarService.Show("Staging Folder", "The allowance was not stored. " + ex.Message, Wpf.Ui.Controls.ControlAppearance.Danger,
        SettingsViewModel.Staging.cs | CreateSafeStagingFolder | 1 | ApplicationPackagerUI/ViewModels/Pages | _snackbarService.Show("Staging Folder", "The safe folder could not be made. " + ex.Message, Wpf.Ui.Controls.ControlAppearance.Danger,
        SettingsViewModel.Unsaved.cs | OnPropertyChanged | 1 | ApplicationPackagerUI/ViewModels/Pages | base.OnPropertyChanged(e);
        SetupWindowViewModel.cs | Write | 1 | ApplicationPackagerUI/ViewModels/Windows | throw new System.IO.IOException($"The settings were not saved. {ex.Message} Settings file: {SettingsService.SettingsPath}", ex);
        SharedDownloadCache.cs | AcquireEntryLockAsync | 1 | ApplicationPackagerEngine/Services | $"The shared download cache entry {cached} stayed locked by another stage with no download progress for {Describe(limit)}; this stage stopped waiting.", ex);
        SharedDownloadCache.cs | AcquireEntryLockAsync | 1 | ApplicationPackagerEngine/Services | throw new InvalidOperationException($"The shared download cache entry {cached} could not be locked: {ex.Message}", ex);
        SharedDownloadCache.cs | FetchAsync | 1 | ApplicationPackagerEngine/Services | $"Refresh of the cached download failed for {url}: {error}. The cached copy is dated "
        SharedDownloadCache.cs | FetchAsync | 1 | ApplicationPackagerEngine/Services | _ => $"Cached download kept; refresh failed: {error}"
        SharedDownloadCache.cs | FetchAsync | 1 | ApplicationPackagerEngine/Services | var (succeeded, error, exitCode) = result;
        SharedDownloadCache.cs | RefetchAsync | 1 | ApplicationPackagerEngine/Services | throw new InvalidOperationException($"The shared download cache entry {cached} could not be removed: {ex.Message}", ex);
        SharedDownloadCache.cs | RunCurlAsync | 1 | ApplicationPackagerEngine/Services | return (process.ExitCode == 0, error, process.ExitCode);
        SidebarPresenter.cs | OnPreviewMouseLeftButtonDown | 1 | ApplicationPackagerUI/Views/Windows | Press(item, ReadPointer(e).Position);
        SidebarPresenter.cs | OnPreviewMouseLeftButtonUp | 1 | ApplicationPackagerUI/Views/Windows | Release(ReadPointer(e).Position);
        SidebarPresenter.cs | OnPreviewMouseMove | 1 | ApplicationPackagerUI/Views/Windows | var pointer = ReadPointer(e);
        SigningCertificateService.cs | ReadPrivateKeyInfo | 1 | ApplicationPackagerEngine/Services/Signing | if (ex.Message.Contains("ephemeral", StringComparison.OrdinalIgnoreCase))
        SigningCertificateService.cs | ReadPrivateKeyInfo | 1 | ApplicationPackagerEngine/Services/Signing | info.Reason = $"Private key handle could not be opened: {ex.Message}";
        SigningCertificateService.cs | ReadPrivateKeyInfo | 1 | ApplicationPackagerEngine/Services/Signing | info.Reason = $"Private key metadata could not be read: {ex.Message}";
        SigningCertificateService.cs | Resolve | 1 | ApplicationPackagerEngine/Services/Signing | $"certificate store {storePath} could not be read ({ex.Message}).");
        SiteDataMigration.cs | Execute | 1 | ApplicationPackagerEngine/Services | [new SiteMigrationItem("migration.json", "site", Path.Combine(siteFolder, MarkerFileName), "", "", SiteMigrationStatus.Failed, ex.Message)]);
        SiteDataMigration.cs | Execute | 1 | ApplicationPackagerEngine/Services | items.Add(new SiteMigrationItem("site.json", "site", "(identity)", siteJson, "", SiteMigrationStatus.Failed, ex.Message));
        SiteDataMigration.cs | Merge | 1 | ApplicationPackagerEngine/Services | foreach (var (key, child) in source) Field(inner, key, child, $"{label}.{key}", nested: false);
        SiteDataMigration.cs | ProcessCandidate | 1 | ApplicationPackagerEngine/Services | context.Items.Add(new SiteMigrationItem(c.Id, "site", c.Source, c.Destination, "", SiteMigrationStatus.Failed, ex.Message));
        SiteDataMigration.cs | RestoreHistory | 1 | ApplicationPackagerEngine/Services | return Row(context, c, SiteMigrationStatus.Blocked, srcHash, "the database of the site is in use; it is copied at a later start. " + ex.Message, retry: true);
        SiteDataMigration.cs | TryWriteMarker | 1 | ApplicationPackagerEngine/Services | items.Add(new SiteMigrationItem("migration.json", "site", Path.Combine(siteFolder, MarkerFileName), "", "", SiteMigrationStatus.Failed, ex.Message));
        SiteFile.cs | Export | 1 | ApplicationPackagerEngine/Services | return Fail(ex.Message);
        SiteFile.cs | Read | 1 | ApplicationPackagerEngine/Services | listed[name] = (Text(e, "sha256").ToLowerInvariant(), e["bytes"] is JsonValue b && b.TryGetValue<long>(out var bytes) ? bytes : -1);
        SiteFile.cs | Read | 1 | ApplicationPackagerEngine/Services | return SiteFileReadResult.Refuse(ex is InvalidDataException ? "The file is not a valid zip file." : $"The file cannot be read ({ex.Message}).");
        SiteFile.cs | Read | 1 | ApplicationPackagerEngine/Services | var name = Text(e, "name");
        SiteHygieneLiveService.cs | ErrorMessage | 1 | ApplicationPackagerEngine/Services/SiteHygiene | DiscoveryService.SqlMessage(error, target, SqlCommandTimeoutSeconds, SiteDatabaseSignIn.MaskOf(password))
        SiteHygieneLiveService.cs | ParseSql | 1 | ApplicationPackagerEngine/Services/SiteHygiene | return new SqlOutput(rows, error, ended, test, unreadableLines) { Login = login };
        SiteHygieneLiveService.cs | ReadProviderViewAsync | 1 | ApplicationPackagerEngine/Services/SiteHygiene | _log?.Warning(LogArea, $"ConfigMgr returned {view} data that could not be read ({ex.GetType().Name}).", ex);
        SiteHygieneLiveService.cs | ReadInventoryAsync | 1 | ApplicationPackagerEngine/Services/SiteHygiene | _log?.Warning(LogArea, $"The SMS Provider returned inventory data that could not be read ({ex.GetType().Name}).", ex);
        SiteHygieneLiveService.cs | ReadSqlViewsAsync | 1 | ApplicationPackagerEngine/Services/SiteHygiene | _log?.Warning(LogArea, "The SQL views were not read: " + ex.Message);
        SiteHygieneLiveService.cs | ReadSqlViewsAsync | 1 | ApplicationPackagerEngine/Services/SiteHygiene | _log?.Warning(LogArea, $"Windows PowerShell did not start for the SQL views ({ex.GetType().Name}).", ex);
        SiteHygieneLiveService.cs | ReadSqlViewsAsync | 1 | ApplicationPackagerEngine/Services/SiteHygiene | return All(v => Failed(v, ex.Message));
        SiteHygieneLiveService.cs | ReadSqlViewsAsync | 1 | ApplicationPackagerEngine/Services/SiteHygiene | return All(v => new LiveViewResult(v, LiveAggregator.Columns(v), [], LiveCounts.Unknown(v), Truncated: false, Failed: false, LiveText.SqlNotSetUp + " " + ex.Message, _utcNow()) { Skipped = true });
        SiteHygieneLiveService.cs | ReadSqlViewsAsync | 1 | ApplicationPackagerEngine/Services/SiteHygiene | var message = ErrorMessage(error, target, password);
        SiteHygieneLiveService.cs | ReadSqlViewsAsync | 1 | ApplicationPackagerEngine/Services/SiteHygiene | var signInFailed = target.SignIn is not null && DiscoveryService.IsSignInFailure(error);
        SiteHygieneLiveService.cs | TargetAsync | 1 | ApplicationPackagerEngine/Services/SiteHygiene | throw new SqlNotSetUpException(ex.Message);
        SiteHygieneLiveService.cs | TestSqlAsync | 1 | ApplicationPackagerEngine/Services/SiteHygiene | _log?.Warning(LogArea, $"Test SQL could not run ({ex.GetType().Name}).", ex);
        SiteHygieneLiveService.cs | TestSqlAsync | 1 | ApplicationPackagerEngine/Services/SiteHygiene | return ErrorMessage(error, target, password);
        SiteHygieneLiveService.cs | TestSqlAsync | 1 | ApplicationPackagerEngine/Services/SiteHygiene | return LiveText.SqlNotSetUp + " " + ex.Message;
        SiteHygieneLiveService.cs | TestSqlAsync | 1 | ApplicationPackagerEngine/Services/SiteHygiene | return ex.Message;
        SiteHygienePlan.cs | SiteHygienePlan | 1 | ApplicationPackagerUI/Services | if (entries.Count != plan.Items.Count || entries.Where((e, i) => !ReferenceEquals(e.Item, plan.Items[i])).Any())
        SiteHygienePrompts.cs | OpenFile | 1 | ApplicationPackagerUI/Services | _log?.Warning(SiteHygieneService.LogArea, $"The alerts log could not be opened ({ex.GetType().Name}).", ex);
        SiteHygieneService.Apply.cs | ApplyAsync | 1 | ApplicationPackagerEngine/Services/SiteHygiene | _log?.Error(LogArea, $"{change.Kind} stopped with an unexpected error. {Describe(change.Findings)}", ex);
        SiteHygieneService.Apply.cs | ApplyCoreAsync | 1 | ApplicationPackagerEngine/Services/SiteHygiene | _log?.Error(LogArea, $"{change.Kind} stopped at an object with an unexpected error. {Describe([f])}", ex);
        SiteHygieneService.Apply.cs | ReadBackAsync | 1 | ApplicationPackagerEngine/Services/SiteHygiene | _log?.Warning(LogArea, "A read-back after a fix could not be made.", ex);
        SiteHygieneService.Apply.cs | WriteAsync | 1 | ApplicationPackagerEngine/Services/SiteHygiene | _log?.Error(LogArea, $"A {kind} write failed in the ConfigMgr session ({(ex as ConfigMgrSessionException)?.Failure.ToString() ?? "parse"}). {ObjectText(t)}. The result of the write is not known.", ex);
        SiteHygieneService.cs | Parse | 1 | ApplicationPackagerEngine/Services/SiteHygiene | _log?.Warning(LogArea, $"ConfigMgr returned Site Hygiene data that could not be read ({ex.GetType().Name}): {ex.Message}", ex);
        SiteHygieneService.cs | RunAsync | 1 | ApplicationPackagerEngine/Services/SiteHygiene | _log?.Warning(LogArea, $"A Site Hygiene command failed in the ConfigMgr session ({ex.Failure}).", ex);
        SiteHygieneService.cs | ScanAsync | 1 | ApplicationPackagerEngine/Services/SiteHygiene | _log?.Warning(LogArea, $"The read of {set} failed in the ConfigMgr session ({ex.Failure}).", ex);
        SiteHygieneService.cs | ScanAsync | 1 | ApplicationPackagerEngine/Services/SiteHygiene | _log?.Warning(LogArea, $"The scan stopped: the ConfigMgr session failed ({ex.Failure}).", ex);
        SiteHygieneViewModel.Fixes.cs | ChangeSuppressionsAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(LogArea, $"{action} stopped ({failure.GetType().Name}).", failure);
        SiteHygieneViewModel.Fixes.cs | ChangeSuppressionsAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | StatusMessage = PlainMessage(failure, SuppressFailed) + " No suppression was changed.";
        SiteHygieneViewModel.Fixes.cs | ExportAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(LogArea, $"The {format} report could not be written ({ex.GetType().Name}).", ex);
        SiteHygieneViewModel.Live.cs | ExportInventory | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(LogArea, $"The inventory CSV could not be written ({ex.GetType().Name}).", ex);
        SiteHygieneViewModel.Live.cs | ExportInventory | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(LogArea, $"The inventory read failed ({FailureName(ex)}).", ex);
        SiteHygieneViewModel.Fixes.cs | ExportAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | StatusMessage = ex is HygieneServiceException ? PlainMessage(ex, ReportFailed(format)) : ReportFailed(format);
        SiteHygieneViewModel.Fixes.cs | PlanAndRunAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(LogArea, $"The check before a fix failed ({FailureName(ex)}).", ex);
        SiteHygieneViewModel.Fixes.cs | PlanAndRunAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | StatusMessage = PlainMessage(ex, PrepareFailed);
        SiteHygieneViewModel.Fixes.cs | WaitForBackgroundRunAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(LogArea, $"A fix that continued in the background failed ({FailureName(ex)}).", ex);
        SiteHygieneViewModel.History.cs | LoadHistoryAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(LogArea, $"The audit log read failed ({ex.GetType().Name}).", ex);
        SiteHygieneViewModel.History.cs | LoadHistoryAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | StatusMessage = PlainMessage(ex, HistoryReadFailed);
        SiteHygieneViewModel.Live.cs | ExportLiveAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(LogArea, $"The Live {format} report could not be written ({ex.GetType().Name}).", ex);
        SiteHygieneViewModel.Live.cs | Record | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(LogArea, $"An alert could not be written to the alerts log ({ex.GetType().Name}).", ex);
        SiteHygieneViewModel.Live.cs | Record | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(LogArea, $"The alerts could not be evaluated ({ex.GetType().Name}).", ex);
        SiteHygieneViewModel.Live.cs | Record | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(LogArea, $"The metrics history line could not be written ({ex.GetType().Name}).", ex);
        SiteHygieneViewModel.Live.cs | RefreshOnceAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(LogArea, $"The Live refresh failed ({FailureName(ex)}).", ex);
        SiteHygieneViewModel.Live.cs | RefreshOnceAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | StatusMessage = PlainMessage(ex, RefreshFailed);
        SiteHygieneViewModel.LiveOptions.cs | CheckImportOfferAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(LogArea, $"The Health Dashboard folder could not be checked ({ex.GetType().Name}).", ex);
        SiteHygieneViewModel.LiveOptions.cs | ImportDashboard | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(LogArea, $"The Health Dashboard import failed ({ex.GetType().Name}).", ex);
        SiteHygieneViewModel.LiveOptions.cs | ImportDashboard | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(LogArea, $"The Health Dashboard plan failed ({ex.GetType().Name}).", ex);
        SiteHygieneViewModel.LiveOptions.cs | ReloadLiveAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(LogArea, $"The Live options could not be read after the import ({ex.GetType().Name}).", ex);
        SiteHygieneViewModel.LiveOptions.cs | ReloadSqlAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(LogArea, $"The SQL settings could not be read ({ex.GetType().Name}).", ex);
        SiteHygieneViewModel.LiveOptions.cs | SaveLiveAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(LogArea, $"The Live options could not be saved ({ex.GetType().Name}).", ex);
        SiteHygieneViewModel.LiveOptions.cs | TestSql | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(LogArea, $"The SQL test failed ({ex.GetType().Name}).", ex);
        SiteHygieneViewModel.Relations.cs | RunRelationsAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(LogArea, $"The relationship read failed ({FailureName(ex)}).", ex);
        SiteHygieneViewModel.Relations.cs | RunRelationsAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | StatusMessage = PlainMessage(ex, RelationsFailed);
        SiteHygieneViewModel.Relations.cs | ShowRelations | 1 | ApplicationPackagerUI/ViewModels/Pages | _allEdges = inventory.Edges.Select(e => new RelationEdgeRow(e)).ToList();
        SiteHygieneViewModel.Trends.cs | RunTrendsAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(LogArea, $"The metrics history could not be read ({ex.GetType().Name}).", ex);
        SiteHygieneViewModel.cs | ApplyPreferencesAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(LogArea, $"The page choices could not be read ({ex.GetType().Name}).", ex);
        SiteHygieneViewModel.cs | LoadStoredAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(LogArea, $"The stored scan could not be read ({ex.GetType().Name}).", ex);
        SiteHygieneViewModel.cs | PlainMessage | 1 | ApplicationPackagerUI/ViewModels/Pages | => SecretMask.Apply(s.Message) + CollectionComplianceViewModel.SiteHint,
        SiteHygieneViewModel.cs | PlainMessage | 1 | ApplicationPackagerUI/ViewModels/Pages | ConfigMgrSessionException s => SecretMask.Apply(s.Message),
        SiteHygieneViewModel.cs | PlainMessage | 1 | ApplicationPackagerUI/ViewModels/Pages | ConfigMgrSessionException { Failure: ConfigMgrFailure.AccessDenied } s => SecretMask.Apply(s.Message) + AccessHint,
        SiteHygieneViewModel.cs | PlainMessage | 1 | ApplicationPackagerUI/ViewModels/Pages | HygieneServiceException h => SecretMask.Apply(h.Message),
        SiteHygieneViewModel.cs | ReadLastScan | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(LogArea, $"The last scan could not be read ({ex.GetType().Name}).", ex);
        SiteHygieneViewModel.cs | ReadSuppressions | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(LogArea, $"The suppressions could not be read ({ex.GetType().Name}).", ex);
        SiteHygieneViewModel.cs | RefreshSummary | 1 | ApplicationPackagerUI/ViewModels/Pages | SiteHygieneLabels.SeverityCount(s, shown.Count(r => r.Finding.Severity == s), partial: missing.Any(c => SiteHygieneLabels.CanFind(c, s))))) + ".");
        SiteHygieneViewModel.cs | Row | 1 | ApplicationPackagerUI/ViewModels/Pages | bool Missing(HygieneSeverity s) => missing.Any(c => SiteHygieneLabels.CanFind(c, s));
        SiteHygieneViewModel.cs | RunScanAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(LogArea, $"The scan failed ({FailureName(ex)}).", ex);
        SiteHygieneViewModel.cs | RunScanAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | StatusMessage = PlainMessage(ex, ScanFailed);
        SiteHygieneViewModel.cs | SaveAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(LogArea, $"The page choices could not be saved ({ex.GetType().Name}).", ex);
        SiteHygieneViewModel.cs | SaveScanAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | Services.Log.Warning(LogArea, $"The scan result could not be stored ({ex.GetType().Name}).", ex);
        SiteManager.cs | SiteManager | 1 | ApplicationPackagerUI/Services | public string? Refusal() => _activeRun() is { } run ? string.Format(RunActiveMessage, run) : null;
        SiteOperationHistory.cs | Recent | 1 | ApplicationPackagerEngine/Services | _log?.Warning(LogArea, $"The site operation history could not be read: {ex.Message}");
        SiteOperationHistory.cs | Recent | 1 | ApplicationPackagerEngine/Services | catch (Exception ex) when (IsStorageFailure(ex))
        SiteOperationHistory.cs | Recent | 1 | ApplicationPackagerEngine/Services | catch (Exception ex) when (IsStorageFailure(ex)) { }
        SiteOperationHistory.cs | Record | 1 | ApplicationPackagerEngine/Services | _log?.Warning(LogArea, $"The site operation history could not record {entry.Tool.Trim()} {entry.Action.Trim()} ({entry.Outcome}): {ex.Message}");
        SiteOperationHistory.cs | Record | 1 | ApplicationPackagerEngine/Services | catch (Exception ex) when (IsStorageFailure(ex))
        SitePages.cs | Construct | 1 | ApplicationPackagerUI/Services | System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
        SitePages.cs | Construct | 1 | ApplicationPackagerUI/Services | catch (TargetInvocationException ex) when (ex.InnerException is not null)
        SiteSettingsImport.cs | Execute | 1 | ApplicationPackagerEngine/Services | FailureText(ex) + (changed ? " The target settings file changed; check it and run the import again." : " The old target settings stay in use; run the import again."),
        SiteSettingsImport.cs | Execute | 1 | ApplicationPackagerEngine/Services | var failed = rows.Select(r => r.Outcome is SiteImportOutcome.Copy or SiteImportOutcome.Replace ? r with { Outcome = SiteImportOutcome.Failed, Detail = FailureText(ex) } : r).ToList();
        SiteSettingsImport.cs | Execute | 1 | ApplicationPackagerEngine/Services | warning += $"The SMS Provider could not be added to site.json ({FailureText(ex)}). ";
        SiteSettingsImport.cs | Execute | 1 | ApplicationPackagerEngine/Services | warning += $"The log {LogFileName} could not be written ({FailureText(ex)}). ";
        SiteQueryFailure.cs | RefusalLine | 1 | ApplicationPackagerEngine/Models | exception is AppRefusalException or Services.InstallerAnalysisException ? exception.Message : SafeFailureLine(exception);
        SiteSettingsImport.cs | TryReadObject | 1 | ApplicationPackagerEngine/Services | private static string FailureText(Exception ex) => ex is ImportCheckException ? ex.Message : SiteQueryFailure.SafeFailureLine(ex);
        StageLock.cs | AcquireLocalAsync | 2 | ApplicationPackagerEngine/Services | onProgress?.Invoke($"The stage lock folder is not usable, so this stage runs without a lock: {ex.Message}");
        StagingRootGuard.cs | Check | 1 | ApplicationPackagerEngine/Services | catch (UnauthorizedAccessException ex) { return new FolderStatus(full, FolderState.Unreadable, [], ex.Message, null); }
        StagingRootGuard.cs | Check | 1 | ApplicationPackagerEngine/Services | return new FolderStatus(folder, FolderState.Unreadable, [], $"The folder '{folder}' is not a valid path: {ex.Message}", null);
        StagingRootGuard.cs | OtherWriters | 1 | ApplicationPackagerEngine/Services | throw new UnauthorizedAccessException($"The access list of staging folder '{folder}' could not be read: {ex.Message}", ex);
        StagingService.cs | GetLatestVersionAsync | 1 | ApplicationPackagerEngine/Services | $"{def.Application} has no web version source: its version is read from the installer in the installer source folder. {ex.Message}", ex);
        StagingService.cs | RemoveEarlierInstaller | 1 | ApplicationPackagerEngine/Services | failures.Add($"{name} ({ex.Message.TrimEnd('.')})");
        StagingService.cs | RemoveEarlierInstaller | 1 | ApplicationPackagerEngine/Services | onProgress?.Invoke($"The incomplete stage folder could not be removed: {_content}. Remove it by hand. {ex.Message}");
        StagingService.cs | RequireLocalSignature | 1 | ApplicationPackagerEngine/Services | catch (InvalidOperationException ex) { onProgress?.Invoke($"WARNING: {ex.Message}. The file comes from your installer source folder; staging it as found."); }
        StagingService.cs | SharedCacheRootFor | 1 | ApplicationPackagerEngine/Services | onProgress?.Invoke($"Shared download cache unavailable; caching per download root: {ex.Message}");
        StagingService.cs | StageBootstrapperLayoutAsync | 1 | ApplicationPackagerEngine/Services | return new StagingResult { Success = false, ErrorMessage = ex.Message };
        StagingService.cs | StageCoreAsync | 1 | ApplicationPackagerEngine/Services | File.Move(innerInstaller, destPath);
        StagingService.cs | StageCoreAsync | 1 | ApplicationPackagerEngine/Services | onProgress?.Invoke($"Extracted installer: {innerName}");
        StagingService.cs | StageCoreAsync | 2 | ApplicationPackagerEngine/Services | return new StagingResult { Success = false, ErrorMessage = ex.Message };
        StagingService.cs | StageCoreAsync | 1 | ApplicationPackagerEngine/Services | var destPath = Path.Combine(contentPath, innerName);
        StagingService.cs | StageCoreAsync | 1 | ApplicationPackagerEngine/Services | var innerName = Path.GetFileName(innerInstaller);
        StagingService.cs | StageDroppedInstallerCoreAsync | 1 | ApplicationPackagerEngine/Services | return new StagingResult { Success = false, ErrorMessage = ex.Message };
        StagingService.cs | StageOdtAsync | 1 | ApplicationPackagerEngine/Services | return new StagingResult { Success = false, ErrorMessage = ex.Message };
        SupersedenceConfirmer.cs | ConfirmSafeAsync | 1 | ApplicationPackagerEngine/Services/Supersedence | log?.Invoke($"Supersedence not applied   : the confirmation failed ({ex.Message}); the application is packaged without it.");
        SupersedencePlanner.cs | Plan | 1 | ApplicationPackagerEngine/Services/Supersedence | return new SupersedencePlan(manifest, manifest, null, ex.Message, log);
        SupersedenceStep.cs | BuildStepScript | 1 | ApplicationPackagerEngine/Services/Supersedence | sb.AppendLine("        $writeError = $_.Exception.Message");
        TargetSecretScript.cs | BuildBlock | 1 | ApplicationPackagerEngine/Services | $"    Write-Error (\"Could not create the {label} secret: \" + $_.Exception.Message)",
        TextPromptWindow.xaml.cs | OnClosing | 1 | ApplicationPackagerUI/Views/Windows | base.OnClosing(e);
        TrendChart.cs | OnKeyDown | 1 | ApplicationPackagerUI/Helpers | base.OnKeyDown(e);
        TrendChart.cs | OnMouseLeftButtonDown | 1 | ApplicationPackagerUI/Helpers | base.OnMouseLeftButtonDown(e);
        TrendChart.cs | OnMouseMove | 1 | ApplicationPackagerUI/Helpers | base.OnMouseMove(e);
        UnhandledError.cs | ReportToLog | 1 | ApplicationPackagerUI/Helpers | var text = error is Exception ex ? ex.ToString() : $"An object of type {error?.GetType().Name ?? "none"} was thrown.";
        UnhandledError.cs | Reason | 1 | ApplicationPackagerUI/Helpers | var message = SecretMask.Apply(ex.Message ?? "").Trim();
        UnhandledError.cs | Reason | 1 | ApplicationPackagerUI/Helpers | while (ex is TargetInvocationException or AggregateException or TypeInitializationException && ex.InnerException is { } inner) ex = inner;
        UnhandledError.cs | Report | 1 | ApplicationPackagerUI/Helpers | log.Write(AppLogLevel.Error, LogArea, "Unhandled error. " + SecretMask.Apply(ex.ToString()));
        UnhandledError.cs | Report | 1 | ApplicationPackagerUI/Helpers | return Text(ex, log.SessionFile);
        UnhandledError.cs | Text | 1 | ApplicationPackagerUI/Helpers | return $"The action did not finish.{Environment.NewLine}{Environment.NewLine}{Reason(ex)}{Environment.NewLine}{Environment.NewLine}{where}";
        UpdateCoordinator.cs | RunStartupCheckAsync | 1 | ApplicationPackagerUI/Services | Trace.WriteLine($"The startup update check failed: {ex.Message}");
        UpdateModel.cs | HasCommonName | 1 | ApplicationPackagerEngine/Services/Update | System.Diagnostics.Trace.WriteLine($"The signer subject could not be parsed: {ex.Message}");
        UpdateService.cs | CheckAsync | 1 | ApplicationPackagerEngine/Services/Update | return new UpdateCheck(UpdateStatus.Offline, currentVersion, null, $"GitHub cannot be reached: {ex.Message}");
        UpdateService.cs | ParseRelease | 1 | ApplicationPackagerEngine/Services/Update | System.Diagnostics.Trace.WriteLine($"The release document could not be read: {ex.Message}");
        UpdateService.cs | ReadAsync | 1 | ApplicationPackagerEngine/Services/Update | System.Diagnostics.Trace.WriteLine($"The signature answer could not be read: {ex.Message}");
        UpdateService.cs | TryDelete | 1 | ApplicationPackagerEngine/Services/Update | System.Diagnostics.Trace.WriteLine($"The update folder '{folder}' was not deleted: {ex.Message}");
        UpdateViewModel.cs | CheckAsync | 1 | ApplicationPackagerUI/ViewModels/Windows | StatusText = $"The check failed: {ex.Message}";
        UpdateViewModel.cs | DownloadAsync | 1 | ApplicationPackagerUI/ViewModels/Windows | StatusText = $"The download failed: {ex.Message}";
        UpdateViewModel.cs | DownloadAsync | 1 | ApplicationPackagerUI/ViewModels/Windows | StatusText = $"The update was refused and deleted: {ex.Message}";
        UpdateViewModel.cs | InstallAsync | 1 | ApplicationPackagerUI/ViewModels/Windows | StatusText = ex.Message;
        UpdateWindow.xaml.cs | Notes_Click | 1 | ApplicationPackagerUI/Views/Windows | _viewModel.StatusText = $"The release page did not open: {ex.Message}";
        VelopackMetadataReader.cs | Read | 1 | ApplicationPackagerEngine/Services | return new VelopackMetadata { Note = $"Velopack metadata unavailable: {ex.Message}" };
        VendorFeedImporter.cs | PreviewCoreAsync | 1 | ApplicationPackagerEngine/Services/VendorImport | refusal ??= $"The signature file could not be fetched: {ex.Message} The import is stopped; it does not fall back to \"{FeedTrust.NotVerified}\".";
        VendorFeedUpdater.cs | PreviewAsync | 1 | ApplicationPackagerEngine/Services/VendorImport | throw new InvalidOperationException($"The stored definition {Path.GetFileName(file)} cannot be read ({ex.Message}). Remove the feed and import it again.");
        VendorImportViewModel.cs | AddAccessAsync | 1 | ApplicationPackagerUI/ViewModels/Windows | AccessStatus = "Not saved: " + ex.Message;
        VendorImportViewModel.cs | AddAccessAsync | 1 | ApplicationPackagerUI/ViewModels/Windows | catch (FeedFetchException ex) { AccessStatus = "Saved. Test failed: " + ex.Message; }
        VendorImportViewModel.cs | ApplyUpdateAsync | 1 | ApplicationPackagerUI/ViewModels/Windows | StatusText = "Not updated: " + ex.Message;
        VendorImportViewModel.cs | CheckForUpdateAsync | 1 | ApplicationPackagerUI/ViewModels/Windows | StatusText = "The update could not be checked: " + ex.Message + " Nothing was written.";
        VendorImportViewModel.cs | CheckForUpdateAsync | 1 | ApplicationPackagerUI/ViewModels/Windows | catch (FeedFetchException ex) { StatusText = ex.Message + " Nothing was written."; }
        VendorImportViewModel.cs | FetchAsync | 1 | ApplicationPackagerUI/ViewModels/Windows | StatusText = "The stored definitions could not be read: " + ex.Message + " Nothing was written.";
        VendorImportViewModel.cs | FetchAsync | 1 | ApplicationPackagerUI/ViewModels/Windows | catch (FeedFetchException ex) { StatusText = ex.Message + " Nothing was written."; }
        VendorImportViewModel.cs | ImportAsync | 1 | ApplicationPackagerUI/ViewModels/Windows | StatusText = "Not imported: " + ex.Message;
        VendorImportViewModel.cs | RemoveAccessAsync | 1 | ApplicationPackagerUI/ViewModels/Windows | AccessStatus = "Not removed: " + ex.Message;
        VendorImportViewModel.cs | RemoveFeedAsync | 1 | ApplicationPackagerUI/ViewModels/Windows | StatusText = "Not removed: " + ex.Message;
        VendorImportViewModel.cs | RotateAccess | 1 | ApplicationPackagerUI/ViewModels/Windows | AccessStatus = "Not rotated: " + ex.Message;
        VulnerabilityCache.cs | StoreAsync | 1 | ApplicationPackagerEngine/Services/Vulnerability | throw new IOException($"The CVE cache {path} is held by another process.", ex);
        VulnerabilityLookupService.cs | GetKevCatalogAsync | 1 | ApplicationPackagerEngine/Services/Vulnerability | _log?.Invoke($"WARNING: KEV catalog download failed: {ex.Message}");
        VulnerabilityLookupService.cs | GetProductVulnerabilitiesAsync | 1 | ApplicationPackagerEngine/Services/Vulnerability | : $"NVD and Shodan CVEDB both failed: {shodanError.Message}";
        VulnerabilityLookupService.cs | GetProductVulnerabilitiesAsync | 1 | ApplicationPackagerEngine/Services/Vulnerability | _log?.Invoke($"WARNING: CVE cache write failed: {ex.Message}");
        VulnerabilityLookupService.cs | GetProductVulnerabilitiesAsync | 1 | ApplicationPackagerEngine/Services/Vulnerability | _log?.Invoke($"WARNING: EPSS lookup failed: {ex.Message}");
        VulnerabilityLookupService.cs | GetProductVulnerabilitiesAsync | 1 | ApplicationPackagerEngine/Services/Vulnerability | _log?.Invoke($"WARNING: NVD lookup failed for {cpe}: {nvdError.Message}");
        VulnerabilityLookupService.cs | GetProductVulnerabilitiesAsync | 1 | ApplicationPackagerEngine/Services/Vulnerability | _log?.Invoke($"WARNING: Shodan CVEDB lookup failed for {cpe}: {shodanError.Message}");
        VulnerabilityLookupService.cs | GetProductVulnerabilitiesAsync | 1 | ApplicationPackagerEngine/Services/Vulnerability | result.Error = $"NVD failed and Shodan CVEDB has no record of the product at {unknown}: {nvdError.Message}";
        VulnerabilityLookupService.cs | GetProductVulnerabilitiesAsync | 1 | ApplicationPackagerEngine/Services/Vulnerability | var kind = NvdLimits.Classify(nvdError);
        VulnerabilityLookupService.cs | QueryNvdAsync | 1 | ApplicationPackagerEngine/Services/Vulnerability | var kind = NvdLimits.Classify(ex);
        VulnerabilityTransport.cs |  | 1 | ApplicationPackagerEngine/Services/Vulnerability | : Exception(message, inner)
        VulnerabilityTransport.cs | GetAsync | 1 | ApplicationPackagerEngine/Services/Vulnerability | _log?.Invoke($"GET {logUrl} -> {ex.Message}");
        VulnerabilityTransport.cs | GetAsync | 1 | ApplicationPackagerEngine/Services/Vulnerability | throw new VulnerabilityRequestException($"Request failed: {ex.Message}: {logUrl}", 0, ex);
        WorkbenchBuildLauncher.cs | Launch | 1 | ApplicationPackagerUI/Services | return new WorkbenchLaunchRefusal(title, "Run snapshot not available: " + ex.Message);
        WorkbenchBuildLauncher.cs | LaunchByo | 1 | ApplicationPackagerUI/Services | : "Run snapshot not available: " + ex.Message);
        WorkbenchBuildLauncher.cs | LaunchByo | 1 | ApplicationPackagerUI/Services | ? ex.Message
        WorkbenchBundles.cs | AssertApplicationFile | 1 | ApplicationPackagerEngine/Services/Workbench | catch (JsonException ex) { throw new InvalidOperationException($"Bundle application.json is not readable: {ex.Message}; refusing the import.", ex); }
        WorkbenchBundles.cs | AssertProfiles | 1 | ApplicationPackagerEngine/Services/Workbench | catch (JsonException ex) { throw new InvalidOperationException($"Bundle profile '{folder}' is not readable: {ex.Message}; refusing the import.", ex); }
        WorkbenchBundles.cs | ReadManifest | 1 | ApplicationPackagerEngine/Services/Workbench | catch (JsonException ex) { throw new InvalidOperationException($"Bundle '{path}' has an unreadable bundle.json: {ex.Message}", ex); }
        WorkbenchEditorSession.cs | Load | 1 | ApplicationPackagerEngine/Services/Workbench | LoadWarning = $"Profile '{profileId}' could not be read ({ex.Message}); the packager default is shown. Saving creates a new profile.";
        WorkbenchEditorSession.cs | Save | 1 | ApplicationPackagerEngine/Services/Workbench | catch (InvalidOperationException ex) { return new WorkbenchSaveResult(WorkbenchSaveStatus.Failed, ex.Message); }
        WorkbenchEditorSession.cs | Save | 1 | ApplicationPackagerEngine/Services/Workbench | return new WorkbenchSaveResult(WorkbenchSaveStatus.Failed, ex.Message);
        WorkbenchRunSnapshots.cs | SealedVersion | 1 | ApplicationPackagerUI/Services | return ("", $"The sealed build {snapshot.BuildId} cannot be read: {ex.Message}");
        WorkbenchRunSnapshots.cs | StageAt | 1 | ApplicationPackagerUI/Services | return ("", "", $"The stage manifest {manifestPath} cannot be read: {ex.Message}");
        WorkbenchScriptDiagnostics.cs | ForBuild | 1 | ApplicationPackagerEngine/Services/Workbench | return [new WorkbenchFinding(WorkbenchFinding.Info, NoBuildCode, $"The stage manifest of the selected build could not be read: {ex.Message}")];
        WorkbenchSourceFiles.cs |  | 1 | ApplicationPackagerEngine/Services/Workbench | public string SizeText => string.Format(CultureInfo.CurrentCulture, "{0:N0} bytes", Size);
        WorkbenchStore.Byo.cs | AcquireApplicationLock | 1 | ApplicationPackagerEngine/Services/Workbench | throw new InvalidOperationException($"Application '{applicationId}' is being changed by another writer; try again.", ex);
        WorkbenchStore.Byo.cs | ClaimRevisionFolder | 1 | ApplicationPackagerEngine/Services/Workbench | $"Source revision folder '{revisionFolder}' is being written by another replacement; a stored revision is never overwritten.", ex);
        WorkbenchStore.Profiles.cs | AcquireProfileLock | 1 | ApplicationPackagerEngine/Services/Workbench | throw new InvalidOperationException($"Profile '{profileId}' is being saved by another writer; try again.", ex);
        WorkbenchWindow.xaml.cs | OnContentRendered | 1 | ApplicationPackagerUI/Views/Windows | base.OnContentRendered(e);
        WorkbenchWindowViewModel.Byo.cs | ExportBundleAsync | 1 | ApplicationPackagerUI/ViewModels/Windows | await Prompts.InfoAsync("Export Bundle", ex.Message);
        WorkbenchWindowViewModel.Byo.cs | ImportBundleAsync | 1 | ApplicationPackagerUI/ViewModels/Windows | await Prompts.InfoAsync("Import Bundle", ex.Message);
        WorkbenchWindowViewModel.Byo.cs | LoadByoSources | 1 | ApplicationPackagerUI/ViewModels/Windows | ByoSourceText = "Source revisions could not be read: " + ex.Message;
        WorkbenchWindowViewModel.Byo.cs | ReplaceInstallerAsync | 1 | ApplicationPackagerUI/ViewModels/Windows | await Prompts.InfoAsync("Replace Installer", "Analysis failed: " + ex.Message);
        WorkbenchWindowViewModel.Byo.cs | ReplaceInstallerAsync | 1 | ApplicationPackagerUI/ViewModels/Windows | await Prompts.InfoAsync("Replace Installer", ex.Message);
        WorkbenchWindowViewModel.Presentation.cs | OnPropertyChanged | 1 | ApplicationPackagerUI/ViewModels/Windows | base.OnPropertyChanged(e);
        WorkbenchWindowViewModel.cs | AddSourceEntriesAsync | 1 | ApplicationPackagerUI/ViewModels/Windows | if (Prompts is not null) await Prompts.InfoAsync("Source Files", ex.Message);
        WorkbenchWindowViewModel.cs | RunAsync | 1 | ApplicationPackagerUI/ViewModels/Windows | await Prompts.InfoAsync(title, $"The profile {SelectedProfile?.ToString() ?? activeProfile} could not be made the active profile, so nothing ran: {ex.Message}");
        WrapperGeneratorService.cs | AddProvisionRegions | 1 | ApplicationPackagerEngine/Services | install.Add("try { $os = Get-CimInstance -ClassName Win32_OperatingSystem -ErrorAction Stop } catch { [Console]::Error.WriteLine($_.Exception.Message); Exit-Wrapper 1 }");
        WrapperGeneratorService.cs | AddProvisionWithExtras | 1 | ApplicationPackagerEngine/Services | install.Add($"try {{ Add-AppxProvisionedPackage {string.Join(" ", args)} -ErrorAction Stop @regions | Out-Null }} catch {{ [Console]::Error.WriteLine($_.Exception.Message); Exit-Wrapper 1 }}");
        WrapperGeneratorService.cs | GenerateExtractSetupWrappers | 1 | ApplicationPackagerEngine/Services | $"$setup = Join-Path $extractRoot '{innerSetup}'",
        WrapperGeneratorService.cs | GenerateMsixWrappers | 1 | ApplicationPackagerEngine/Services | install.Add("try { Add-AppxPackage -Path $msixPath -ErrorAction Stop } catch { [Console]::Error.WriteLine($_.Exception.Message); Exit-Wrapper 1 }");
        WrapperGeneratorService.cs | GenerateMsixWrappers | 1 | ApplicationPackagerEngine/Services | install.Add("try { Add-AppxProvisionedPackage -Online -PackagePath $msixPath -SkipLicense -ErrorAction Stop @regions | Out-Null } catch { [Console]::Error.WriteLine($_.Exception.Message); Exit-Wrapper 1 }");
        WrapperGeneratorService.cs | GenerateMsixWrappers | 1 | ApplicationPackagerEngine/Services | uninstall.Add("} catch { $failure = $_.Exception.Message }");
        WrapperGeneratorService.cs | GenerateMsixWrappers | 1 | ApplicationPackagerEngine/Services | uninstall.Add("} catch { if (-not $failure) { $failure = $_.Exception.Message } }");
        WrapperGeneratorService.cs | GenerateMsixWrappers | 1 | ApplicationPackagerEngine/Services | uninstall.Add($"try {{ Get-AppxPackage -Name $identity.Name -PackageTypeFilter $packageType -ErrorAction Stop{installedMatch} | Remove-AppxPackage -ErrorAction Stop }} catch {{ [Console]::Error.WriteLine($_.Exception.Message); Exit-Wrapper 1 }}");
        WrapperGeneratorService.cs | OwnUninstall | 1 | ApplicationPackagerEngine/Services | "    [Console]::Error.WriteLine('The uninstall command failed: ' + $_.Exception.Message)",
        WsusAdapterRunner.cs |  | 1 | ApplicationPackagerEngine/Services/Wsus | public static WsusAdapterResult Failure(string kind, string error) => new(false, kind, error, null);
        WsusAdapterRunner.cs | ReadResult | 1 | ApplicationPackagerEngine/Services/Wsus | return WsusAdapterResult.Failure(WsusErrorKinds.Failed, error);
        WsusAdapterRunner.cs | RunAsync | 1 | ApplicationPackagerEngine/Services/Wsus | return WsusAdapterResult.Failure(WsusErrorKinds.Failed, ex.Message);
        WsusAdminClient.cs | Configured | 1 | ApplicationPackagerEngine/Services/Wsus | catch (WsusSettingsException ex) { throw new WsusOperationException(WsusErrorKinds.Input, ex.Message); }
        WsusAdminClient.cs | GetStatusAsync | 1 | ApplicationPackagerEngine/Services/Wsus | return new WsusServerStatus(false, settings.ServerName ?? "", "", "", false, null, false, ex.Message, new WsusApiStatus(false, "", "", ""));
        WsusAdminClient.cs | ImportCatalogUpdatesAsync | 1 | ApplicationPackagerEngine/Services/Wsus | catch (WsusOperationException ex) { return ids.Select(id => new WsusItemResult(id.ToString(), "", false, ex.Message)).ToList(); }
        WsusCatalogImportViewModel.cs | LoadFile | 1 | ApplicationPackagerUI/ViewModels/Windows | catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { StatusText = ex.Message; }
        WsusCompatibility.cs | Evaluate | 1 | ApplicationPackagerEngine/Services/Wsus | Add(WsusSeverity.Blocking, WsusRefusalCodes.DetectionNotMappable, ex.Message);
        WsusInstallScriptScan.cs | Tokenize | 1 | ApplicationPackagerEngine/Services/Wsus | if (close > i && Regex.IsMatch(inner, @"^[A-Za-z_][\w.`,\[\] ]*$"))
        WsusPfxCheck.cs | Check | 1 | ApplicationPackagerEngine/Services/Wsus | throw Refuse($"The PFX file could not be opened: {ex.Message}");
        WsusPublishingEditor.cs | CreateSelfSignedAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | catch (WsusSettingsException ex) { StatusText = Cross + ex.Message; return; }
        WsusPublishingEditor.cs | ExportCertificateAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | catch (WsusSettingsException ex) { StatusText = Cross + ex.Message; return; }
        WsusPublishingEditor.cs | ImportPfxAsync | 1 | ApplicationPackagerUI/ViewModels/Pages | catch (WsusSettingsException ex) { StatusText = Cross + ex.Message; return; }
        WsusPublishingEditor.cs | RunOnServerAsync | 2 | ApplicationPackagerUI/ViewModels/Pages | StatusText = Cross + ex.Message;
        WsusUpdatesViewModel.cs | CleanUpCoreAsync | 1 | ApplicationPackagerUI/ViewModels/Windows | failure = ex.Message;
        WsusUpdatesViewModel.cs | ExportCsv | 1 | ApplicationPackagerUI/ViewModels/Windows | SummaryText = "The export failed: " + ex.Message;
        WsusUpdatesViewModel.cs | ApplyCoreAsync | 1 | ApplicationPackagerUI/ViewModels/Windows | outcomes = [new WsusItemResult("", "", false, ex.Message)];
        WsusUpdatesViewModel.cs | LoadCoreAsync | 1 | ApplicationPackagerUI/ViewModels/Windows | SummaryText += " Computer groups could not be listed: " + ex.Message;
        WsusUpdatesViewModel.cs | LoadCoreAsync | 1 | ApplicationPackagerUI/ViewModels/Windows | SummaryText = "Listing failed: " + ex.Message;
        ZipCentralDirectory.cs | TooMany | 1 | ApplicationPackagerEngine/Services/InstallerAnalysis | new(string.Format(CultureInfo.InvariantCulture, "The archive has more than {0:N0} entries; it was not {1}.", maxEntries, verb));
        ZipPayload.cs | GenerateWrappers | 2 | ApplicationPackagerEngine/Services | "    Write-Error $_.Exception.Message",
        """"";
}
