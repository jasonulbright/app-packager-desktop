using ApplicationPackagerEngine.Scrapers;

namespace ApplicationPackagerEngine.Tests;

public class GitHubCliSearchTests
{
    private static string? Find(Dictionary<string, string> env, string[] registry, params string[] present) =>
        GitHubAuth.FindGitHubCli(name => env.GetValueOrDefault(name), () => registry,
            path => present.Contains(path, StringComparer.OrdinalIgnoreCase));

    [Fact]
    public void TheProcessPathWins() =>
        Assert.Equal(@"C:\a\gh.exe", Find(new() { ["PATH"] = @"C:\a;C:\b" }, [@"C:\c"], @"C:\a\gh.exe", @"C:\c\gh.exe"));

    [Fact]
    public void TheRegistryPathFindsAnInstallThatTheProcessPathLacks() =>
        Assert.Equal(@"C:\c\gh.exe", Find(new() { ["PATH"] = @"C:\a" }, [@"C:\x;C:\c"], @"C:\c\gh.exe"));

    [Theory]
    [InlineData("ProgramFiles", @"C:\pf", @"C:\pf\GitHub CLI\gh.exe")]
    [InlineData("LOCALAPPDATA", @"C:\u\local", @"C:\u\local\Programs\GitHub CLI\gh.exe")]
    [InlineData("LOCALAPPDATA", @"C:\u\local", @"C:\u\local\Microsoft\WinGet\Links\gh.exe")]
    [InlineData("USERPROFILE", @"C:\u", @"C:\u\scoop\shims\gh.exe")]
    public void TheInstallFoldersFindIt(string variable, string root, string expected) =>
        Assert.Equal(expected, Find(new() { [variable] = root }, [], expected));

    [Fact]
    public void ARelativePathEntryIsNotSearched() =>
        Assert.Null(Find(new() { ["PATH"] = "tools" }, [], @"tools\gh.exe"));

    [Fact]
    public void NoGitHubCliGivesNothing() => Assert.Null(Find(new() { ["PATH"] = @"C:\a" }, []));
}
