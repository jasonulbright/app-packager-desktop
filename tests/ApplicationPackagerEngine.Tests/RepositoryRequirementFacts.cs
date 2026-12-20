namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// A test that reads the history of the repository (git log) runs only where the folder .git is. A copy of the files on a lab machine carries no history (the build manifest leaves .git out
/// on purpose, and the run copies the files and nothing else), so the test is reported as skipped with the reason, and not as a failure that the lab cannot fix. A clone (the CI job) has the
/// folder, and there the test runs. The tests with this attribute (Q-247): GuideImageStalenessTests.TheStaleImagesOfTheRepositoryAreReported and
/// TooltipReview12Tests.AnEntryThatABaselineHashedHoldsTextsThatWereNotCapturedAfterTheLastCommitOfItsImage. A full lab run lists both as not run, and that is the expected result.
/// </summary>
public sealed class RequiresGitHistoryFactAttribute : FactAttribute
{
    public const string Reason = "The folder .git is not in this copy of the repository (a lab stage carries the files and no history, by design), so the history of the guide images cannot be read. The test runs only in a clone: the CI job.";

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

/// <summary>
/// The programs that a test of a small repository starts: git, and for the tests of the stale-image script PowerShell 7 (pwsh). The lab client (CLIENT01) and the lab server (CM01) have
/// both since Q-247 (installed on the client: git for Windows and the PowerShell 7 MSI, the same builds as on the server); the CI runner has both. A computer with neither runs no such test.
/// </summary>
internal static class GitProgram
{
    public const string Reason = "The program git is not on the path of this computer, so a test that builds a small repository cannot run here. It runs where git is installed: the lab computers (CLIENT01 since Q-247) and CI.";

    public const string PowerShell7Reason = "The programs git and pwsh (PowerShell 7) are not both on the path of this computer, so a test that runs the stale-image script on a small repository cannot run here. It runs where both are installed: the lab computers (CLIENT01 since Q-247) and CI.";

    public static bool IsOn(string? path) => ProgramIsOn(path, "git");

    public static bool PowerShell7IsOn(string? path) => ProgramIsOn(path, "pwsh");

    private static bool ProgramIsOn(string? path, string name) =>
        (path ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries).Any(d =>
        {
            try { return File.Exists(Path.Combine(d.Trim('"'), name + ".exe")) || File.Exists(Path.Combine(d.Trim('"'), name)); }
            catch (ArgumentException) { return false; }
        });

    public static string? SkipReason(string? path) => IsOn(path) ? null : Reason;

    /// <summary>The reason to skip a test that needs git and pwsh, or null when both are on the path.</summary>
    public static string? SkipReasonWithPowerShell7(string? path) => !IsOn(path) ? Reason : PowerShell7IsOn(path) ? null : PowerShell7Reason;
}

/// <summary>
/// A test that starts the program git (a small repository that the test builds) runs only where git is installed; elsewhere it is skipped with the reason. With NeedsPowerShell7 the test also
/// starts pwsh (the nine tests of the stale-image script do), and it is skipped where either program is missing.
/// </summary>
public sealed class RequiresGitProgramFactAttribute : FactAttribute
{
    public RequiresGitProgramFactAttribute() => Skip = GitProgram.SkipReason(Environment.GetEnvironmentVariable("PATH"));

    public bool NeedsPowerShell7
    {
        get => _needsPowerShell7;
        set
        {
            _needsPowerShell7 = value;
            Skip = value ? GitProgram.SkipReasonWithPowerShell7(Environment.GetEnvironmentVariable("PATH")) : GitProgram.SkipReason(Environment.GetEnvironmentVariable("PATH"));
        }
    }

    private bool _needsPowerShell7;
}
