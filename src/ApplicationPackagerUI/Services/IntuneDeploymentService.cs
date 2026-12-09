using System.IO;
using ApplicationPackagerEngine.Models;
using ApplicationPackagerEngine.Models.Signing;
using ApplicationPackagerEngine.Services;
using ApplicationPackagerEngine.Services.Signing;
using ApplicationPackagerEngine.Services.Supersedence;
using ApplicationPackagerEngine.Services.Workbench;
using ApplicationPackagerUI.Models;

namespace ApplicationPackagerUI.Services;

/// <summary>
/// Builds a .intunewin from staged content and publishes it as an Intune Win32 app.
/// Failures never throw to the caller: by the time this runs the MECM application (when one
/// was requested) already exists, so the outcome rides back as a status the caller decides
/// on, carrying the notes the operator sees. Cancellation still propagates.
/// </summary>
public sealed class IntuneDeploymentService(SettingsService settingsService)
{
    private static readonly string ToolFolder = Path.Combine(AppDataPaths.LegacyRoot, "Tools");

    private const string SetupFile = "install.bat";

    public async Task<IntuneRunOutcome> BuildAndPublishAsync(
        StageManifest manifest,
        string stagedContentPath,
        Action<string>? log = null,
        string description = "",
        CancellationToken ct = default,
        SigningPolicy? signingPolicy = null,
        IReadOnlyList<StageRequirement>? untranslatedRequirements = null,
        IntuneSupersedenceRequest? supersedence = null)
    {
        string intuneWinPath;
        bool reused;
        try
        {
            (intuneWinPath, reused) = await BuildOrReuseAsync(manifest, stagedContentPath, log, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return IntuneRunOutcome.BuildFailed($"build failed: {ex.Message}");
        }

        var winNote = $"{(reused ? "reused" : "built")} {Path.GetFileName(intuneWinPath)}";
        string? tenantId = null;
        string? cloud = null;

        // Reading settings and resolving options can both fail on stored data; neither is
        // a published app, so both answer through the same failure path.
        IntunePublishOptions? options;
        IntuneRequirementPlan requirementPlan;
        try
        {
            var settings = settingsService.Load();
            tenantId = settings.Intune.TenantId;
            cloud = IntuneCloudEnvironment.Normalize(settings.Intune.Cloud);
            options = BuildOptions(settings.Intune, manifest, description);
            signingPolicy ??= settings.ScriptSigning;
            // The requirement rules of the application: the saved conditions of the run, the condition
            // templates that give them their meaning, the drops the administrator accepted, and the
            // signing policy that a script condition follows.
            requirementPlan = IntuneRequirementPlan.Of(untranslatedRequirements,
                new ConditionTemplateService().Load(w => log?.Invoke(w)), settings.Intune.AcceptedRequirementDrops, signingPolicy);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return IntuneRunOutcome.PublishFailed(winNote, ex.Message) with { ArtifactPath = intuneWinPath, TenantId = tenantId, Cloud = cloud };
        }
        if (options is null)
            return IntuneRunOutcome.PublishRefused(winNote,
                "Intune credentials not configured; set Tenant ID, Client ID, and Client Secret in Settings.") with { ArtifactPath = intuneWinPath, TenantId = tenantId, Cloud = cloud };

        var findings = IntuneCompatibilityFindings.Build(manifest, requirementPlan.Extra, requirementPlan.Templates, requirementPlan.AcceptedDrops);
        foreach (var finding in findings) log?.Invoke(IntuneCompatibilityFindings.LogLine(finding));
        if (IntuneCompatibilityFindings.RefusalMessage(findings) is { } refusal)
            return IntuneRunOutcome.PublishRefused(winNote, refusal) with { ArtifactPath = intuneWinPath, TenantId = tenantId, Cloud = cloud };

        try
        {
            using var publisher = new IntunePublishService();
            // The older version is found and confirmed before anything is published: No stops the run here.
            var plan = supersedence is null ? null : await IntuneSupersedenceFlow.PrepareAsync(publisher, options, supersedence, log, ct).ConfigureAwait(false);
            var appId = await publisher.PublishAsync(intuneWinPath, manifest, options, log, ct,
                IntuneScriptRuleContext.FromManifest(manifest, signingPolicy, stagedContentPath), findings, requirements: requirementPlan).ConfigureAwait(false);
            PublicationRecords.TryAppend(manifest, PublicationRecords.Intune, PublicationRecords.Succeeded, appId, options.TenantId, onLog: log);
            var published = IntuneRunOutcome.Published(winNote, $"published (app id {appId})") with { ArtifactPath = intuneWinPath, TenantId = tenantId, Cloud = cloud };
            // The app is published whatever the relation does; a failed relation is reported, never silent.
            return plan is null ? published
                : published with { SupersedenceFailure = await IntuneSupersedenceFlow.ApplyRelationAsync(publisher, options, plan, appId, log, ct).ConfigureAwait(false) };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            PublicationRecords.TryAppend(manifest, PublicationRecords.Intune, PublicationRecords.Failed, null, options.TenantId, ex.Message, log);
            return IntuneRunOutcome.PublishFailed(winNote, $"publish failed: {ex.Message}") with { ArtifactPath = intuneWinPath, TenantId = tenantId, Cloud = cloud };
        }
    }

    /// <summary>The content prep tool path when it is already present, else null.</summary>
    public static string? InstalledToolPath()
    {
        var toolPath = Path.Combine(ToolFolder, "IntuneWinAppUtil.exe");
        if (File.Exists(toolPath)) return toolPath;
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(dir.Trim(), "IntuneWinAppUtil.exe");
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    /// <summary>
    /// The stored tenant values as publish options, or null when one is missing. The secret is
    /// unprotected here and never shown.
    /// </summary>
    public IntunePublishOptions? LoadPublishOptions()
    {
        return BuildOptions(settingsService.Load().Intune, null, "");
    }

    /// <summary>Downloads the content prep tool into the tool folder; returns its path.</summary>
    public static Task<string> DownloadToolAsync(Action<string>? log = null, CancellationToken ct = default) =>
        EnsureToolAsync(log, ct);

    /// <summary>
    /// Returns publish options, or null when any credential is missing. The secret is
    /// unprotected here and never leaves this call path.
    /// </summary>
    private static IntunePublishOptions? BuildOptions(IntuneSettings stored, StageManifest? manifest, string description)
    {
        var secret = IntuneSecretProtector.Unprotect(stored.ClientSecretProtected);
        if (string.IsNullOrWhiteSpace(stored.TenantId) ||
            string.IsNullOrWhiteSpace(stored.ClientId) ||
            string.IsNullOrWhiteSpace(secret))
        {
            return null;
        }

        var options = new IntunePublishOptions
        {
            Cloud = stored.Cloud,
            TenantId = stored.TenantId.Trim(),
            ClientId = stored.ClientId.Trim(),
            ClientSecret = secret,
            Description = description,
            MinimumSupportedWindowsRelease = IntuneWindowsReleases.Resolve(stored.MinimumWindowsRelease)
        };
        // The payload's own architecture, never the detection's registry view: a
        // per-user x64 product detects through the 32-bit view.
        if (manifest is not null) options.Architecture = InstallerArchitectures.Resolve(manifest);
        return options;
    }

    /// <summary>Resolves the content prep tool, downloading it into the tool folder on first use.</summary>
    private static async Task<string> EnsureToolAsync(Action<string>? log, CancellationToken ct)
    {
        // A copy in the tool folder or on the PATH is used as it is; only a missing tool is downloaded.
        if (InstalledToolPath() is { } installed)
            return installed;

        log?.Invoke("Downloading Microsoft Win32 Content Prep Tool...");
        var service = new IntuneWinToolService();
        return await service.InstallAsync(ToolFolder, onProgress: log, ct: ct).ConfigureAwait(false);
    }

    /// <summary>The entry file the content prep tool records: the manifest's resolved setup file, else install.bat.</summary>
    private static string SetupFileOf(StageManifest manifest) =>
        string.IsNullOrWhiteSpace(manifest.SetupFile) ? SetupFile : manifest.SetupFile;

    /// <summary>The stage's .intunewin when it is newer than the manifest, else a fresh build (downloading the tool on first use).</summary>
    private static async Task<(string Path, bool Reused)> BuildOrReuseAsync(
        StageManifest manifest, string stagedContentPath, Action<string>? log, CancellationToken ct)
    {
        if (IntuneWinArtifact.Reusable(manifest, stagedContentPath) is { } existing)
        {
            log?.Invoke($"Intunewin reused: {existing}");
            return (existing, true);
        }
        var toolPath = await EnsureToolAsync(log, ct).ConfigureAwait(false);
        var build = await new IntuneWinToolService().BuildAsync(
            toolPath, stagedContentPath, SetupFileOf(manifest), IntuneWinArtifact.OutputFolder(stagedContentPath),
            IntuneWinArtifact.FileName(manifest), onProgress: log, ct: ct).ConfigureAwait(false);
        return (build.IntuneWinPath, false);
    }
}
