namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// A test that reads the history of the repository (git log) runs only where the folder .git is. A copy of the files on a lab machine carries no history, so the test is reported as
/// skipped with the reason, and not as a failure that the lab cannot fix. A clone (the CI job, the development computer) has the folder, and there the test runs.
/// </summary>
public sealed class RequiresGitHistoryFactAttribute : FactAttribute
{
    public const string Reason = "The folder .git is not in this copy of the repository (a lab stage carries the files and no history), so the history of the guide images cannot be read. The test runs in a clone.";

    /// <summary>The reason to skip for this root, or null when the root has the folder .git (or the file .git of a worktree).</summary>
    public static string? SkipReason(string root) =>
        Directory.Exists(Path.Combine(root, ".git")) || File.Exists(Path.Combine(root, ".git")) ? null : Reason;

    public RequiresGitHistoryFactAttribute()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "src", "ApplicationPackagerEngine"))) dir = dir.Parent;
        if (dir is not null) Skip = SkipReason(dir.FullName);
        Skip ??= GitProgram.SkipReason(Environment.GetEnvironmentVariable("PATH"));
    }
}

/// <summary>The program git. The lab client (CLIENT01) has none, the lab server (CM01) and the CI runner have it.</summary>
internal static class GitProgram
{
    public const string Reason = "The program git is not on the path of this computer (the lab client has none), so a test that builds a small repository cannot run here. It runs on the lab server and in CI.";

    public static bool IsOn(string? path) =>
        (path ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries).Any(d =>
        {
            try { return File.Exists(Path.Combine(d.Trim('"'), "git.exe")) || File.Exists(Path.Combine(d.Trim('"'), "git")); }
            catch (ArgumentException) { return false; }
        });

    public static string? SkipReason(string? path) => IsOn(path) ? null : Reason;
}

/// <summary>A test that starts the program git (a small repository that the test builds) runs only where git is installed; elsewhere it is skipped with the reason.</summary>
public sealed class RequiresGitProgramFactAttribute : FactAttribute
{
    public RequiresGitProgramFactAttribute() => Skip = GitProgram.SkipReason(Environment.GetEnvironmentVariable("PATH"));
}

/// <summary>
/// A test that needs the names of the owner (the profile name and the computer name of the person who builds the product). They are never in the repository, so a run needs them from the
/// environment variable GUIDE_OWNER_NAMES or from the names file (<see cref="OwnerNames"/>). On a hosted CI runner nobody has those names, and the test is reported as skipped there with the
/// reason; everywhere else a run with no name fails.
/// </summary>
public sealed class RequiresOwnerNamesFactAttribute : FactAttribute
{
    public const string Reason = "A hosted CI runner holds no owner name (the names are never in the repository), so the owner check of the recorded image texts cannot run there. The development computer scan and the lab run do it.";

    public RequiresOwnerNamesFactAttribute()
    {
        if (string.Equals(Environment.GetEnvironmentVariable("GITHUB_ACTIONS"), "true", StringComparison.OrdinalIgnoreCase)) Skip = Reason;
    }
}

/// <summary>The owner names of the machine where the test runs, read like the scan script reads them (tools\guide-capture\IdentifierScan.ps1, Get-OwnerNames).</summary>
internal static class OwnerNames
{
    private static readonly string[] PublicNames = ["CM01", "DC01", "CLIENT01", "CONTOSO", "LABADMIN", "ADMINISTRATOR", "SYSTEM", "PUBLIC", "DEFAULT", "USER", "USERS"];

    /// <summary>The names file of a lab machine: GUIDE_OWNER_NAMES_FILE, else C:\guide\owner-names.local.txt.</summary>
    public static string FilePath() => Environment.GetEnvironmentVariable("GUIDE_OWNER_NAMES_FILE") is { Length: > 0 } f ? f : @"C:\guide\owner-names.local.txt";

    public static string[] Read()
    {
        var names = new List<string>();
        void Add(string? text) { foreach (var n in (text ?? "").Split('|', ';', '\r', '\n')) if (n.Trim().Length > 0) names.Add(n.Trim()); }
        Add(Environment.GetEnvironmentVariable("GUIDE_OWNER_NAMES"));
        if (File.Exists(FilePath())) Add(File.ReadAllText(FilePath()));
        if (!(Environment.MachineName is "CM01" or "CLIENT01" or "DC01"))
        {
            Add(Environment.UserName);
            Add(Environment.MachineName);
        }
        return names.Where(n => n.Length >= 3 && !PublicNames.Contains(n.ToUpperInvariant(), StringComparer.Ordinal)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }
}
