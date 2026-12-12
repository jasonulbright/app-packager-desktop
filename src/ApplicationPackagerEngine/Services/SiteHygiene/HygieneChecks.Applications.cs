using System.Text.RegularExpressions;
using static ApplicationPackagerEngine.Services.HygieneSets;

namespace ApplicationPackagerEngine.Services;

internal static partial class HygieneChecks
{
    private static void AddApplications(List<HygieneCheckFamily> list)
    {
        list.Add(new(["APP-01"], ["Applications"], [Applications, AppRevisions, TsReferences, TsSteps, AppDependencies], AppNoReferences));
        list.Add(new(["APP-02", "APP-03"], ["Applications"], [Applications, AppDeployments], AppStillDeployed));
        list.Add(new(["APP-05"], ["Applications"], [Applications, AppRevisions], AppOldRevisions));
        list.Add(new(["PKG-01"], ["Packages"], [Packages, Programs, Deployments, TsReferences, TsSteps], PackageUnused));
        list.Add(new(["PKG-02"], ["Packages"], [Packages, Programs, Deployments, TsReferences, TsSteps], PackageProgramsUnused));
        list.Add(new(["PKG-03"], ["Packages"], [Packages, Programs], ProgramRunFirstChain));
    }

    /// <summary>The ModelName of every application CI_ID, latest and older revisions.</summary>
    internal static Dictionary<int, string> ModelByCiId(HygieneContext c)
    {
        var map = new Dictionary<int, string>();
        foreach (var r in c.Rows(Applications).Concat(c.Rows(AppRevisions)))
            if (r.I("CI_ID") is > 0 and var id && r.S("ModelName") is { Length: > 0 } m) map[id] = m;
        return map;
    }

    /// <summary>The PackageIDs and ModelNames the steps of every task sequence use: the reference rows and the References of each sequence.</summary>
    internal static HashSet<string> TsReferenced(HygieneContext c) => Set(c.Rows(TsReferences).Concat(c.Rows(TsSteps)).Select(r => r.S("ObjectID")));

    private static IEnumerable<HygieneFinding> AppNoReferences(HygieneContext c)
    {
        var tsRefs = TsReferenced(c);
        var models = ModelByCiId(c);
        var depTargets = Set(c.Rows(AppDependencies).Select(r => models.TryGetValue(r.I("ToApplicationCIID"), out var m) ? m : ""));
        var minAge = c.T.AppUnusedMinAgeDays;
        var cutoff = c.Now.AddDays(-minAge);
        foreach (var app in c.Rows(Applications))
        {
            if (app.B("IsDeployed") || app.B("IsSuperseding") || app.B("IsSuperseded")) continue;
            // The site keeps NumberOfDependentTS for some minutes after a task sequence stops using the application and refuses the delete until then.
            if (app.I("NumberOfDependentTS") > 0) continue;
            var model = app.S("ModelName");
            if (depTargets.Contains(model) || tsRefs.Contains(model)) continue;
            var created = app.T("DateCreated");
            if (created is { } d && d > cutoff) continue;
            yield return F("APP-01", "Application", model, app.S("LocalizedDisplayName"),
                $"No deployments, no task sequence references, not part of any supersedence relationship, not a dependency target; created {Day(created)}, older than the {N(minAge)}-day grace window.",
                "Candidate for retirement and removal. Verify no out-of-band use (scripts, documentation) before deleting.",
                HygieneFixKind.RemoveApplication,
                Params((HygieneFixParameters.Id, app.S("CI_ID")), (HygieneFixParameters.ModelName, model), (HygieneFixParameters.Days, N(minAge))));
        }
    }

    /// <summary>The AssignmentUniqueIDs of the application deployments of each ModelID, in AssignmentID order.</summary>
    internal static Dictionary<string, List<string>> DeploymentsByModelId(HygieneContext c) =>
        c.Rows(AppDeployments).GroupBy(r => r.S("AppModelID")).ToDictionary(g => g.Key, g => g.OrderBy(r => r.L("AssignmentID")).Select(r => r.S("AssignmentUniqueID")).ToList());

    private static IEnumerable<HygieneFinding> AppStillDeployed(HygieneContext c)
    {
        var byModelId = DeploymentsByModelId(c);
        foreach (var app in c.Rows(Applications))
        {
            if (!app.B("IsDeployed")) continue;
            var model = app.S("ModelName");
            var ids = byModelId.TryGetValue(app.S("ModelID"), out var l) ? string.Join(",", l) : "";
            var p = Params((HygieneFixParameters.ModelName, model), (HygieneFixParameters.DeploymentIds, ids));
            if (app.B("IsExpired"))
                yield return F("APP-02", "Application", model, app.S("LocalizedDisplayName"),
                    "Application is retired (expired) but still has active deployments; clients targeted by them cannot install it.",
                    "Remove the deployments, or reinstate the application if retiring it was a mistake.",
                    HygieneFixKind.RemoveApplicationDeployment, p);
            else if (app.B("IsSuperseded"))
                yield return F("APP-03", "Application", model, app.S("LocalizedDisplayName"),
                    "Application is superseded by a newer application but its own deployments are still active.",
                    "Deploy the superseding application and retire these deployments so clients converge on the replacement.",
                    HygieneFixKind.RemoveApplicationDeployment, p);
        }
    }

    private static IEnumerable<HygieneFinding> AppOldRevisions(HygieneContext c)
    {
        var old = c.Rows(AppRevisions).Where(r => r.S("ModelName").Length > 0 && r.I("CIVersion") > 0)
            .GroupBy(r => r.S("ModelName"), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Select(r => r.I("CIVersion")).Distinct().Order().ToList(), StringComparer.OrdinalIgnoreCase);
        foreach (var app in c.Rows(Applications))
        {
            var model = app.S("ModelName");
            if (model.Length == 0 || !old.TryGetValue(model, out var revisions) || revisions.Count == 0) continue;
            var text = string.Join(", ", revisions.Select(r => N(r)));
            yield return F("APP-05", "Application", model, app.S("LocalizedDisplayName"),
                $"The application holds {Count(revisions.Count, "old revision")}: {text}. Clients use the current revision only. The site keeps the definition of each old revision.",
                "Delete the old revisions. Keep one only if you plan to restore it.",
                HygieneFixKind.RemoveApplicationRevisionHistory,
                Params((HygieneFixParameters.Id, app.S("CI_ID")), (HygieneFixParameters.ModelName, model), (HygieneFixParameters.Revisions, string.Join(",", revisions.Select(r => N(r))))));
        }
    }

    internal static readonly Regex ClientPackageName = new("^Configuration Manager Client", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Standard packages only: Get-CMPackage returns PackageType 0.</summary>
    internal static IEnumerable<HygieneRow> StandardPackages(HygieneContext c) => c.Rows(Packages).Where(r => r.I("PackageType", 0) == 0);

    private static IEnumerable<HygieneFinding> PackageUnused(HygieneContext c)
    {
        var withPrograms = Set(c.Rows(Programs).Select(r => r.S("PackageID")));
        var deployed = Set(c.Rows(Deployments).Select(r => r.S("PackageID")));
        var tsRefs = TsReferenced(c);
        foreach (var pkg in StandardPackages(c))
        {
            var name = pkg.S("Name");
            if (ClientPackageName.IsMatch(name)) continue;
            var id = pkg.S("PackageID");
            if (withPrograms.Contains(id) || deployed.Contains(id) || tsRefs.Contains(id)) continue;
            yield return F("PKG-01", "Package", id, name,
                "Package has no programs, no deployments, and no task sequence references.",
                "Candidate for deletion; its content still occupies distribution points and the content library.",
                HygieneFixKind.RemovePackage, Params((HygieneFixParameters.Id, id)));
        }
    }

    /// <summary>
    /// The package and the program that a run-another-program-first value names; null when it names none. The site writes
    /// "&lt;PackageID&gt;;;&lt;ProgramName&gt;". An empty package ID is a program of the same package.
    /// </summary>
    internal static (string PackageId, string ProgramName)? RunFirstTarget(string value, string ownPackageId)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var at = value.IndexOf(";;", StringComparison.Ordinal);
        if (at < 0) return (ownPackageId, value.Trim());
        var package = value[..at].Trim();
        if (package.Length == 0) package = ownPackageId;
        return (package, value[(at + 2)..].Trim());
    }

    /// <summary>
    /// The IDs of the packages that a program of another package runs first. A program that runs a program of its own package first
    /// does not make that package used.
    /// </summary>
    internal static HashSet<string> RunFirstPackages(IEnumerable<HygieneRow> programs)
    {
        var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in programs)
        {
            var own = p.S("PackageID");
            if (RunFirstTarget(p.S("DependentProgram"), own) is { } target && target.PackageId.Length > 0 && !string.Equals(target.PackageId, own, StringComparison.OrdinalIgnoreCase))
                targets.Add(target.PackageId);
        }
        return targets;
    }

    /// <summary>
    /// PKG-02: a package with programs that no deployment, no task sequence reference (every reference row, also of a task sequence that
    /// the account cannot read) and no program of another package uses. A package that changed inside the grace window, or has no change date, is left out.
    /// </summary>
    private static IEnumerable<HygieneFinding> PackageProgramsUnused(HygieneContext c)
    {
        var programs = c.Rows(Programs).ToList();
        var namesByPackage = programs.Where(p => p.S("ProgramName").Length > 0).GroupBy(p => p.S("PackageID"), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Select(p => p.S("ProgramName")).ToList(), StringComparer.OrdinalIgnoreCase);
        var runFirst = RunFirstPackages(programs);
        var deployed = Set(c.Rows(Deployments).Select(r => r.S("PackageID")));
        var tsRefs = TsReferenced(c);
        var minAge = c.T.PackageUnusedMinAgeDays;
        var cutoff = c.Now.AddDays(-minAge);
        foreach (var pkg in StandardPackages(c))
        {
            var name = pkg.S("Name");
            if (ClientPackageName.IsMatch(name)) continue;
            var id = pkg.S("PackageID");
            // PKG-01 reports a package with no programs.
            if (!namesByPackage.TryGetValue(id, out var names) || names.Count == 0) continue;
            if (deployed.Contains(id) || tsRefs.Contains(id) || runFirst.Contains(id)) continue;
            // A package with no change date, or a value that is not a date, is not reported: the grace window cannot be checked.
            if (pkg.T("SourceDate") is not { } changed || changed > cutoff) continue;
            yield return F("PKG-02", "Package", id, name,
                $"The package has {Count(names.Count, "program")} ({Sample(names)}). No deployment, no task sequence reference and no program of another package that runs one of its programs first uses it. The content changed last on {Day(changed)}, before the {N(minAge)}-day grace window.",
                "Candidate for deletion. Its content uses space on the distribution points and in the content library. Make sure that no script or document uses it before you delete it.",
                HygieneFixKind.RemovePackage, Params((HygieneFixParameters.Id, id), (HygieneFixParameters.Days, N(minAge))));
        }
    }

    private const long ProgramDisabledFlag = 0x1000;
    private const int ProgramDeleteAction = 3;

    /// <summary>
    /// PKG-03: a program whose run-another-program-first chain is broken: a program in the chain is missing (its package or the program), the
    /// site deletes it, it is disabled, or the chain comes back to a program in it (a loop). One finding for each program that starts a broken
    /// chain, with the chain as evidence. A program that the account cannot read reads as missing. A program that the site deletes is not
    /// reported for its own chain.
    /// </summary>
    private static IEnumerable<HygieneFinding> ProgramRunFirstChain(HygieneContext c)
    {
        var packageNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pkg in c.Rows(Packages)) packageNames[pkg.S("PackageID")] = pkg.S("Name");
        var programs = c.Rows(Programs).ToList();
        var byKey = new Dictionary<string, HygieneRow>(StringComparer.OrdinalIgnoreCase);
        var packagesWithPrograms = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in programs)
        {
            byKey[p.S("PackageID") + "|" + p.S("ProgramName")] = p;
            packagesWithPrograms.Add(p.S("PackageID"));
        }
        static string Label(string packageId, string programName) => $"'{programName}' ({packageId})";
        foreach (var p in programs)
        {
            var own = p.S("PackageID");
            if (RunFirstTarget(p.S("DependentProgram"), own) is not { } first) continue;
            if (p.I("ActionInProgress") == ProgramDeleteAction) continue;
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { own + "|" + p.S("ProgramName") };
            var path = new List<string> { Label(own, p.S("ProgramName")) };
            string? reason = null;
            var target = (first.PackageId, first.ProgramName);
            while (true)
            {
                var key = target.PackageId + "|" + target.ProgramName;
                path.Add(Label(target.PackageId, target.ProgramName));
                if (!visited.Add(key)) { reason = "the chain comes back to a program that is already in it (a loop)"; break; }
                if (!byKey.TryGetValue(key, out var next))
                {
                    reason = packageNames.ContainsKey(target.PackageId) || packagesWithPrograms.Contains(target.PackageId)
                        ? $"package {target.PackageId} has no program '{target.ProgramName}'"
                        : $"package {target.PackageId} does not exist, or the account cannot read it";
                    break;
                }
                if (next.I("ActionInProgress") == ProgramDeleteAction) { reason = $"the site deletes program '{target.ProgramName}' of package {target.PackageId}"; break; }
                if ((next.L("ProgramFlags") & ProgramDisabledFlag) != 0) { reason = $"program '{target.ProgramName}' of package {target.PackageId} is disabled"; break; }
                if (RunFirstTarget(next.S("DependentProgram"), target.PackageId) is not { } following) break;
                target = (following.PackageId, following.ProgramName);
            }
            if (reason is null) continue;
            var packageName = packageNames.TryGetValue(own, out var n) && n.Length > 0 ? n : own;
            yield return F("PKG-03", "Program", own + "|" + p.S("ProgramName"), $"{packageName} / {p.S("ProgramName")}",
                $"The program runs another program first, and the chain is broken: {reason}. Chain: {string.Join(" -> ", path)}. A client that runs this program cannot run the program that must run first, and the deployment fails.",
                "Select a program that exists and is enabled to run first, or clear the setting. Make sure that the chain has no loop.",
                guidance: $"Console: Software Library > Application Management > Packages > '{packageName}' > Programs > '{p.S("ProgramName")}' > Properties > Advanced: change or clear 'Run another program first'");
        }
    }
}
