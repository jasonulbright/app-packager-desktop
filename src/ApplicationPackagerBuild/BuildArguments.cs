using System.Globalization;
using ApplicationPackagerEngine.Models;
using ApplicationPackagerEngine.Models.Workbench;
using ApplicationPackagerEngine.Services;

namespace ApplicationPackagerBuild;

/// <summary>One command-line build as the arguments ask for it. A null value inherits the saved setting or the profile.</summary>
public sealed record BuildOptions
{
    public string Application { get; init; } = "";
    public string Profile { get; init; } = ApplicationIds.DefaultProfileId;
    public string? Version { get; init; }
    public string Target { get; init; } = RunTargets.Mecm;
    /// <summary>True when --target was given. Without it the run follows the saved Systems in Use of the settings.</summary>
    public bool TargetExplicit { get; init; }
    public bool Stage { get; init; }
    public bool Package { get; init; }
    public string? DownloadRoot { get; init; }
    public int? EstimatedMinutes { get; init; }
    public int? MaximumMinutes { get; init; }
    public string? PackagersRoot { get; init; }
    public string? LogFolder { get; init; }
    public string? SiteCode { get; init; }
    public string? ProviderMachineName { get; init; }
    public string? FileServerPath { get; init; }
    public string Comment { get; init; } = "";
    public string? WsusServer { get; init; }
    public int? WsusPort { get; init; }
    public bool? WsusUseSsl { get; init; }
    public string? WsusClassification { get; init; }
    public string? WsusApprovalGroup { get; init; }
    public bool? WsusDeclineSuperseded { get; init; }
    public OnExistingBehavior OnExisting { get; init; } = OnExistingBehavior.Skip;
    /// <summary>--version-rule: exact or minimum. Outranks the title override and the site default.</summary>
    public string? VersionRule { get; init; }
    /// <summary>--supersedence: off, replace or replace-uninstall. Outranks the title override and the site default.</summary>
    public string? Supersedence { get; init; }
    /// <summary>--yes: the confirmation of apply and restore.</summary>
    public bool Yes { get; init; }
    /// <summary>--record-installed-value: the value read from the installed product of --application and --version.</summary>
    public string? RecordInstalledValue { get; init; }
    /// <summary>--accept-exact-block: accepts the block of the Exact guard for --application and --version.</summary>
    public bool AcceptExactBlock { get; init; }
    /// <summary>True when the run only writes a supersedence setting and neither stages nor packages.</summary>
    public bool IsSupersedenceRecord => RecordInstalledValue is not null || AcceptExactBlock;
    public string? LocalSourceFolder { get; init; }
    public string? DataRoot { get; init; }
    public bool Help { get; init; }
    /// <summary>The CVE report run; null for a build.</summary>
    public CveReportOptions? CveReport { get; init; }
    /// <summary>--wsus: the verb of a run that manages the updates on the WSUS server (list, approve, approve-removal, decline, expire, expire-superseded, remove, clean-up); null for a build.</summary>
    public string? WsusVerb { get; init; }
    /// <summary>--package-id: the updates a WSUS verb acts on.</summary>
    public IReadOnlyList<Guid> PackageIds { get; init; } = [];
    /// <summary>--deadline: the UTC deadline of an approval.</summary>
    public DateTimeOffset? Deadline { get; init; }
    /// <summary>--csv: the file that a list writes.</summary>
    public string? CsvPath { get; init; }
    /// <summary>--all-publishers: list and expire-superseded also take the updates that AppPackager did not publish. A verb with --package-id acts on the named IDs.</summary>
    public bool AllPublishers { get; init; }
}

/// <summary>The WSUS verbs of the command line.</summary>
public static class WsusVerbs
{
    public const string List = "list";
    public const string Approve = "approve";
    public const string ApproveRemoval = "approve-removal";
    public const string Decline = "decline";
    public const string Expire = "expire";
    public const string ExpireSuperseded = "expire-superseded";
    public const string Remove = "remove";
    public const string CleanUp = "clean-up";

    public static readonly IReadOnlyList<string> All = [List, Approve, ApproveRemoval, Decline, Expire, ExpireSuperseded, Remove, CleanUp];

    /// <summary>The verbs that act on updates named by --package-id.</summary>
    public static bool NeedsPackageIds(string verb) => verb is Approve or ApproveRemoval or Decline or Expire or Remove;

    /// <summary>The verbs that cannot be undone; they run only with --yes.</summary>
    public static bool NeedsConfirmation(string verb) => verb is Expire or ExpireSuperseded or Remove or CleanUp;

    public static bool IsApproval(string verb) => verb is Approve or ApproveRemoval;
}

/// <summary>The parsed options, or the reason the arguments were refused.</summary>
public sealed record ParsedArguments(BuildOptions? Options, string? Error)
{
    public bool Ok => Options is not null;
}

/// <summary>
/// Reads <c>--name value</c>, <c>--name=value</c> and bare switches. Names compare
/// without regard to case. A switch takes an optional <c>=true</c> or <c>=false</c>,
/// so a stored WSUS choice can be turned off for one run.
/// </summary>
public static class BuildArguments
{
    public const string HelpHint = "Run AppPackagerBuild --help for usage.";

    private static readonly HashSet<string> Switches = new(StringComparer.OrdinalIgnoreCase)
    {
        "stage", "package", "yes", "accept-exact-block", "wsus-use-ssl", "wsus-decline-superseded", "help",
        "cve-report", "skip-latest", "skip-mecm", "skip-cve", "notify-always", "all-publishers"
    };

    private static readonly HashSet<string> Valued = new(StringComparer.OrdinalIgnoreCase)
    {
        "application", "profile", "version", "target", "download-root", "estimated-minutes", "maximum-minutes",
        "packagers-root", "log-folder", "site-code", "provider-machine-name", "file-server-path", "comment",
        "wsus-server", "wsus-port", "wsus-classification", "wsus-approval-group", "on-existing",
        "local-source-folder", "data-root", "version-rule", "supersedence", "record-installed-value",
        "apps", "report-folder", "report-formats", "webhook-url", "drop-folder", "keep-report-days", "config",
        "wsus", "package-id", "deadline", "csv"
    };

    /// <summary>
    /// Options that name a path, a root, a server or a site. An empty value, such as an unset
    /// variable in a scheduled task, would otherwise fall back to the saved setting and run
    /// against the real profile and site.
    /// </summary>
    private static readonly string[] NonEmpty =
    [
        "data-root", "download-root", "packagers-root", "log-folder", "local-source-folder", "file-server-path",
        "site-code", "provider-machine-name", "wsus-server", "record-installed-value",
        "report-folder", "drop-folder", "webhook-url", "config", "apps", "report-formats", "package-id", "csv"
    ];

    public static ParsedArguments Parse(IReadOnlyList<string> args)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            if (arg is "-h" or "-?" or "/?") arg = "--help";
            if (!arg.StartsWith("--", StringComparison.Ordinal) || arg.Length == 2)
                return Fail($"Unexpected argument '{arg}'. {HelpHint}");

            var name = arg[2..];
            string? inline = null;
            var equals = name.IndexOf('=');
            if (equals >= 0)
            {
                inline = name[(equals + 1)..];
                name = name[..equals];
            }

            if (Switches.Contains(name))
            {
                if (inline is not null && !bool.TryParse(inline, out _))
                    return Fail($"Option '--{name}' takes no value, or =true or =false.");
                if (!values.TryAdd(name, inline ?? "true")) return Fail($"Option '--{name}' is given more than once.");
                continue;
            }
            if (!Valued.Contains(name)) return Fail($"Unknown option '--{name}'. {HelpHint}");

            string value;
            if (inline is not null) value = inline;
            else if (i + 1 < args.Count && !args[i + 1].StartsWith("--", StringComparison.Ordinal)) value = args[++i];
            else return Fail($"Option '--{name}' needs a value.");
            if (!values.TryAdd(name, value)) return Fail($"Option '--{name}' is given more than once.");
        }

        if (Flag(values, "help") == true) return new ParsedArguments(new BuildOptions { Help = true }, null);

        foreach (var name in NonEmpty)
        {
            if (values.TryGetValue(name, out var given) && string.IsNullOrWhiteSpace(given))
                return Fail($"Option '--{name}' was given an empty value; pass a value or leave the option out.");
        }

        if (values.ContainsKey("wsus")) return WsusVerbArguments(values);
        if (WsusVerbOnlyOptions.FirstOrDefault(values.ContainsKey) is { } verbOnly)
            return Fail($"Option '--{verbOnly}' applies to --wsus only.");

        if (Flag(values, "cve-report") == true) return CveReportArguments.Parse(values);
        if (CveReportArguments.OnlyOptions.FirstOrDefault(values.ContainsKey) is { } cveOnly)
            return Fail($"Option '--{cveOnly}' applies to --cve-report only.");

        if (!values.TryGetValue("application", out var application) || string.IsNullOrWhiteSpace(application))
            return Fail($"--application is required. {HelpHint}");

        var target = RunTargets.Mecm;
        var targetExplicit = false;
        if (values.TryGetValue("target", out var targetText))
        {
            targetExplicit = true;
            if (RunTargets.Normalize(targetText.Trim()) is not { } known)
                return Fail($"Unknown target '{targetText}'; expected {string.Join(", ", RunTargets.All)}.");
            target = known;
        }

        var onExisting = OnExistingBehavior.Skip;
        if (values.TryGetValue("on-existing", out var onExistingText))
        {
            var named = Enum.GetValues<OnExistingBehavior>()
                .Where(b => string.Equals(b.ToString(), onExistingText.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
            if (named.Count != 1)
                return Fail($"Unknown --on-existing value '{onExistingText}'; expected Skip, Overwrite or Fail.");
            onExisting = named[0];
        }

        if (values.TryGetValue("version-rule", out var ruleText)
            && !ApplicationPackagerEngine.Services.Supersedence.SupersedenceNames.TryParseRule(ruleText, out _))
            return Fail($"Unknown --version-rule value '{ruleText}'; expected exact or minimum.");
        if (values.TryGetValue("supersedence", out var modeText)
            && !ApplicationPackagerEngine.Services.Supersedence.SupersedenceNames.TryParseMode(modeText, out _))
            return Fail($"Unknown --supersedence value '{modeText}'; expected off, replace or replace-uninstall.");

        if (values.TryGetValue("version-rule", out var ruleGiven) && values.TryGetValue("supersedence", out var modeGiven)
            && ApplicationPackagerEngine.Services.Supersedence.SupersedenceNames.TryParseRule(ruleGiven, out var givenRule)
            && ApplicationPackagerEngine.Services.Supersedence.SupersedenceNames.TryParseMode(modeGiven, out var givenMode)
            && ApplicationPackagerEngine.Services.Supersedence.SupersedenceResolver.BlockedCombination(givenRule, givenMode) is { } blocked)
            return Fail(blocked);

        var record = Text(values, "record-installed-value");
        var accept = Flag(values, "accept-exact-block") == true;
        if (record is not null || accept)
        {
            if (record is not null && accept) return Fail("--record-installed-value and --accept-exact-block are separate runs; give one.");
            if (Flag(values, "stage") == true || Flag(values, "package") == true)
                return Fail("--record-installed-value and --accept-exact-block run alone: they do not stage or package.");
            if (Text(values, "version") is not { } recordVersion)
                return Fail("--record-installed-value and --accept-exact-block need --version: the value belongs to one version.");
            if (!ApplicationPackagerEngine.Services.Supersedence.InstalledValueRecorder.IsValidVersionText(recordVersion))
                return Fail($"--version '{recordVersion}' is empty, longer than 64 characters, or holds a control character, a space at an end, or '|'.");
            if (Text(values, "profile") is not null)
                return Fail("--profile does not apply to --record-installed-value and --accept-exact-block: the value belongs to the title and the version.");
            if (record is not null && !ApplicationPackagerEngine.Services.Supersedence.InstalledValueRecorder.IsValidValue(record))
                return Fail($"--record-installed-value '{record}' is not a version (it starts with a digit and holds letters, digits and . + _ - only).");
        }

        if (!TryMinutes(values, "estimated-minutes", out var estimated, out var error)) return Fail(error!);
        if (!TryMinutes(values, "maximum-minutes", out var maximum, out error)) return Fail(error!);

        int? port = null;
        if (values.TryGetValue("wsus-port", out var portText))
        {
            if (!int.TryParse(portText, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) || parsed is < 1 or > 65535)
                return Fail("Option '--wsus-port' takes a port number from 1 to 65535.");
            port = parsed;
        }

        var options = new BuildOptions
        {
            Application = application.Trim(),
            Profile = Text(values, "profile") ?? ApplicationIds.DefaultProfileId,
            Version = Text(values, "version"),
            Target = target,
            TargetExplicit = targetExplicit,
            Stage = Flag(values, "stage") == true,
            Package = Flag(values, "package") == true,
            DownloadRoot = Text(values, "download-root"),
            EstimatedMinutes = estimated,
            MaximumMinutes = maximum,
            PackagersRoot = Text(values, "packagers-root"),
            LogFolder = Text(values, "log-folder"),
            SiteCode = Text(values, "site-code"),
            ProviderMachineName = Text(values, "provider-machine-name"),
            FileServerPath = Text(values, "file-server-path"),
            Comment = values.TryGetValue("comment", out var comment) ? comment : "",
            WsusServer = values.TryGetValue("wsus-server", out var server) ? server.Trim() : null,
            WsusPort = port,
            WsusUseSsl = Flag(values, "wsus-use-ssl"),
            WsusClassification = Text(values, "wsus-classification"),
            WsusApprovalGroup = values.TryGetValue("wsus-approval-group", out var group) ? group.Trim() : null,
            WsusDeclineSuperseded = Flag(values, "wsus-decline-superseded"),
            OnExisting = onExisting,
            VersionRule = Text(values, "version-rule"),
            Supersedence = Text(values, "supersedence"),
            Yes = Flag(values, "yes") == true,
            RecordInstalledValue = record,
            AcceptExactBlock = accept,
            LocalSourceFolder = Text(values, "local-source-folder"),
            DataRoot = Text(values, "data-root")
        };

        if (!options.Stage && !options.Package && !options.IsSupersedenceRecord) return Fail("Specify --stage, --package, or both.");
        if (options.Package && !options.Stage && DeploymentTargets.PublishesToWsus(options.Target) && DestinationSet.TryFromTarget(options.Target) is { Names.Count: > 1 })
            return Fail($"A {options.Target} package publishes the build staged in the same run; pass --stage together with --package.");
        return new ParsedArguments(options, null);
    }

    private static readonly string[] WsusVerbOnlyOptions = ["package-id", "deadline", "csv", "all-publishers"];

    /// <summary>The options that belong to a build and cannot be used with --wsus.</summary>
    private static readonly string[] BuildOnlyOptions =
    [
        "application", "profile", "version", "target", "stage", "package", "on-existing", "version-rule", "supersedence", "record-installed-value",
        "accept-exact-block", "local-source-folder", "estimated-minutes", "maximum-minutes", "comment", "cve-report",
        "download-root", "packagers-root", "site-code", "provider-machine-name", "file-server-path", "wsus-classification", "wsus-decline-superseded"
    ];

    /// <summary>A run that manages the updates on the WSUS server: one verb, the updates it acts on, and the WSUS options.</summary>
    private static ParsedArguments WsusVerbArguments(Dictionary<string, string> values)
    {
        var verb = values["wsus"].Trim().ToLowerInvariant();
        if (!WsusVerbs.All.Contains(verb))
            return Fail($"Unknown --wsus verb '{values["wsus"]}'; expected {string.Join(", ", WsusVerbs.All)}.");
        if (BuildOnlyOptions.Concat(CveReportArguments.OnlyOptions).FirstOrDefault(values.ContainsKey) is { } buildOnly)
            return Fail($"Option '--{buildOnly}' does not apply to --wsus {verb}: it belongs to a build.");

        var ids = new List<Guid>();
        if (values.TryGetValue("package-id", out var idText))
        {
            foreach (var part in idText.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!Guid.TryParse(part, out var id)) return Fail($"Option '--package-id' takes update IDs (GUIDs) separated by commas; '{part}' is not one.");
                if (!ids.Contains(id)) ids.Add(id);
            }
        }
        if (WsusVerbs.NeedsPackageIds(verb) && ids.Count == 0) return Fail($"--wsus {verb} needs --package-id <id[,id...]>.");
        if (!WsusVerbs.NeedsPackageIds(verb) && values.ContainsKey("package-id"))
            return Fail($"Option '--package-id' does not apply to --wsus {verb}.");

        DateTimeOffset? deadline = null;
        if (values.TryGetValue("deadline", out var deadlineText))
        {
            if (!WsusVerbs.IsApproval(verb)) return Fail($"Option '--deadline' applies to --wsus approve and --wsus approve-removal only.");
            if (!ApplicationPackagerEngine.Services.Wsus.WsusLifecycle.TryParseDeadline(deadlineText, out deadline, out var deadlineError)) return Fail(deadlineError);
            if (deadline is null) return Fail("Option '--deadline' was given an empty value; pass a UTC date and time or leave the option out.");
        }
        if (values.ContainsKey("csv") && verb != WsusVerbs.List) return Fail("Option '--csv' applies to --wsus list only.");
        var yes = Flag(values, "yes") == true;
        if (WsusVerbs.NeedsConfirmation(verb) && !yes)
            return Fail($"--wsus {verb} cannot be undone: add --yes to run it.");

        int? port = null;
        if (values.TryGetValue("wsus-port", out var portText))
        {
            if (!int.TryParse(portText, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) || parsed is < 1 or > 65535)
                return Fail("Option '--wsus-port' takes a port number from 1 to 65535.");
            port = parsed;
        }
        var options = new BuildOptions
        {
            WsusVerb = verb,
            PackageIds = ids,
            Deadline = deadline,
            CsvPath = Text(values, "csv"),
            AllPublishers = Flag(values, "all-publishers") == true,
            Yes = yes,
            LogFolder = Text(values, "log-folder"),
            DataRoot = Text(values, "data-root"),
            WsusServer = values.TryGetValue("wsus-server", out var server) ? server.Trim() : null,
            WsusPort = port,
            WsusUseSsl = Flag(values, "wsus-use-ssl"),
            WsusApprovalGroup = values.TryGetValue("wsus-approval-group", out var group) ? group.Trim() : null
        };
        return new ParsedArguments(options, null);
    }

    internal static ParsedArguments Fail(string error) => new(null, error);

    internal static string? Text(Dictionary<string, string> values, string name) =>
        values.TryGetValue(name, out var value) && !string.IsNullOrWhiteSpace(value) ? value.Trim() : null;

    internal static bool? Flag(Dictionary<string, string> values, string name) =>
        values.TryGetValue(name, out var value) ? bool.Parse(value) : null;

    private static bool TryMinutes(Dictionary<string, string> values, string name, out int? minutes, out string? error)
    {
        minutes = null;
        error = null;
        if (!values.TryGetValue(name, out var text)) return true;
        if (!int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var parsed))
        {
            error = $"Option '--{name}' takes a whole number of minutes.";
            return false;
        }
        minutes = parsed;
        return true;
    }

    public const string Usage = """
        AppPackagerBuild - stage or package one application through a workbench profile, without the window.

        Usage:
          AppPackagerBuild --application <id> [--profile <name or id>] (--stage | --package | --stage --package) [options]
          AppPackagerBuild --cve-report [CVE report options]
          AppPackagerBuild --wsus <verb> [WSUS verb options]

        Application and profile:
          --application <id>          catalog:<id>, custom:<id>, byo:<id>, or a bare definition id, definition
                                      file name or packager file name
          --profile <name or id>      Profile id, then profile name; default (the definition as shipped) when omitted
          --version <version>         BYO: stage this source revision's version. PS1 packager: pinned version.
                                      Package without --stage: the newest sealed build of this version

        Phases and target:
          --stage                     Stage under a new run snapshot
          --package                   Publish to the target. Without --stage, publishes the newest sealed build
                                      of the profile; a WSUS target stages in the same run
          --target <target>           The destinations of the run. Each of ConfigMgr, Intune and WSUS is optional.
                                      ContentOnly (none), ConfigMgr, IntuneOnly, WSUSOnly, ConfigMgrAndIntune,
                                      ConfigMgrAndWSUS, IntuneAndWSUS, ConfigMgrAndIntuneAndWSUS.
                                      Without --target the default is ConfigMgr. The earlier target names still work.
          --on-existing <behavior>    Existing ConfigMgr application: Skip (default), Overwrite, Fail
          --version-rule <rule>       Version clause of the detection: minimum (this version or newer) or exact (this version only).
                                      Outranks the title override and the site default.
          --supersedence <mode>       off, replace or replace-uninstall (needs --version-rule exact). Outranks the title override
                                      and the site default.
          --yes                       Confirms the supersedence of a run that has supersedence on. Without --yes the run does not apply
                                      it (Skip) and says so in the log.
          --record-installed-value <v> Records the version that the installed product of --application and --version shows
                                      (the Exact guard compares it with the expected value). Needs --version. Runs alone.
          --accept-exact-block        Accepts the block of the Exact guard for --application and --version (the clause is then
                                      written as minimum). Needs --version. Runs alone.
          --comment <text>            Administrative comment stored on the application

        Run overrides (this build only, never written to the profile or the settings):
          --estimated-minutes <n>     Estimated installation time
          --maximum-minutes <n>       Maximum allowed run time
          --download-root <folder>    Local staging root; a non-default profile stages under profiles\<ProfileId>
          --site-code <code>          ConfigMgr site code
          --provider-machine-name <n> ConfigMgr SMS Provider
          --file-server-path <unc>    Content share root
          --local-source-folder <f>   Installer folder for a definition whose download requires a sign-in
          --packagers-root <folder>   Folder of PS1 packagers
          --wsus-server <name>        WSUS server for the WSUS targets
          --wsus-port <port>          WSUS port; without it, an SSL change takes the default port of the new scheme
          --wsus-use-ssl[=false]      Connect to WSUS with SSL
          --wsus-classification <c>   Updates, SecurityUpdates, CriticalUpdates, FeaturePacks, ServicePacks, Tools,
                                      UpdateRollups
          --wsus-approval-group <g>   Approve each new update for this computer group
          --wsus-decline-superseded[=false]
                                      Decline the AppPackager updates of the same application with a lower version

        CVE report (--cve-report): the latest and the ConfigMgr version of every application, the CVEs that the
        update of each stale application fixes, the report files and the notification. A value given here
        replaces the value of monitor-config.json for this run:
          --apps <a,b,...>            Application ids, definition file names or packager file names; all when omitted
          --skip-latest               Do not query the vendors; use the latest versions of the application inventory
          --skip-mecm                 Do not query ConfigMgr; use the ConfigMgr versions of the application inventory
          --skip-cve                  Do not look CVEs up. The report shows the results of the CVE cache
                                      and marks each as not looked up in this run
          --report-folder <folder>    Folder of the report files; Reports under the data root when omitted
          --report-formats <f,...>    Html, Csv, Json, Xlsx, Markdown; all when omitted
          --drop-folder <folder>      Copy the report files to this folder
          --webhook-url <https url>   Post the run summary as JSON to this URL
          --notify-always[=false]     Notify also when no application has an update
          --keep-report-days <n>      Delete report files older than n days; 0 keeps every file
          --config <file>             Monitor configuration; monitor-config.json under the data root when omitted.
                                      A missing file is written with default values
          --site-code, --provider-machine-name, --packagers-root, --data-root and --log-folder apply as above

        WSUS updates (--wsus): manage the locally published updates on the WSUS server, without the window. The WSUS console
        never shows them, so these verbs are the way to approve, expire and remove them from a script:
          --wsus list                 List the updates with revision, approvals and state. Add --csv <file> to save the list
          --wsus approve              Approve for install on the group of --wsus-approval-group. Needs --package-id; --deadline optional
          --wsus approve-removal      Approve for removal on that group; WSUS accepts it only for an update that supports removal
          --wsus decline              Decline the updates of --package-id
          --wsus expire               Expire the updates of --package-id (permanent). Needs --yes
          --wsus expire-superseded    Expire every listed update that a newer version replaced. Needs --yes
          --wsus remove               Decline and delete the updates of --package-id and their package folders. Needs --yes
          --wsus clean-up             Run the WSUS cleanup and delete the package folders that have no update. Needs --yes
          --package-id <id[,id...]>   The updates a verb acts on (GUIDs)
          --deadline <utc>            Deadline of an approval in UTC, for example "2026-12-31 18:00"; a past time applies at once
          --csv <file>                File of the list
          --all-publishers            list and expire-superseded also take the updates that AppPackager did not publish
          --wsus-server, --wsus-port, --wsus-use-ssl, --wsus-approval-group, --data-root and --log-folder apply as above

        Locations:
          --data-root <folder>        Settings and workbench data root (sets APP_PACKAGER_DATA_ROOT for this run)
          --log-folder <folder>       Folder of this run's log file

          --help                      Show this text

        Exit codes:
          0  Success
          1  Failure or refusal, or a WSUS approval or decline that failed after a successful publish;
             for --cve-report, a vendor query, a ConfigMgr query or a CVE lookup that failed
          n  A PS1 packager's own non-zero exit code
        """;
}
