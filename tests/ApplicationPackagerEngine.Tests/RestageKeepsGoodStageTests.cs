using System.IO.Compression;
using ApplicationPackagerEngine.Models;
using ApplicationPackagerEngine.Scrapers;
using ApplicationPackagerEngine.Services;
using ApplicationPackagerEngine.Services.Signing;
using ApplicationPackagerEngine.Services.Workbench;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// A stage run over a version folder that already holds a good stage must leave that stage as it was
/// when the run fails. The launchers, the generated scripts and the manifest come back.
/// </summary>
public sealed class RestageKeepsGoodStageTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "apd-restage-" + Guid.NewGuid().ToString("N"));

    public RestageKeepsGoodStageTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
                File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(_root, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private string GoodStage()
    {
        var version = Path.Combine(_root, "Tool-x64", "1.0");
        Directory.CreateDirectory(version);
        File.WriteAllText(Path.Combine(version, "install.ps1"), "old install");
        File.WriteAllText(Path.Combine(version, "uninstall.ps1"), "old uninstall");
        File.WriteAllText(Path.Combine(version, "install.bat"), "old bat");
        File.WriteAllText(Path.Combine(version, "uninstall.bat"), "old bat");
        File.WriteAllText(Path.Combine(version, "Tool-generated.ps1"), "old generated");
        File.WriteAllText(Path.Combine(version, "stage-manifest.json"), "old manifest");
        File.WriteAllText(Path.Combine(version, "tool.exe"), "installer");
        return version;
    }

    private static void ChangeLikeARun(string version)
    {
        foreach (var name in new[] { "install.ps1", "uninstall.ps1", "install.bat", "uninstall.bat", "Tool-generated.ps1" })
            File.Delete(Path.Combine(version, name));
        File.WriteAllText(Path.Combine(version, "stage-manifest.json"), "half written");
    }

    [Fact]
    public void AFailedRunOverAGoodStage_RestoresTheLaunchersTheGeneratedScriptsAndTheManifest()
    {
        var version = GoodStage();
        var partial = new StagingService.PartialStage();
        partial.Track(_root, version);
        partial.WritesManifest = true;

        ChangeLikeARun(version);
        partial.RemoveUnlessCompleted(null);

        Assert.Equal("old install", File.ReadAllText(Path.Combine(version, "install.ps1")));
        Assert.Equal("old uninstall", File.ReadAllText(Path.Combine(version, "uninstall.ps1")));
        Assert.Equal("old bat", File.ReadAllText(Path.Combine(version, "install.bat")));
        Assert.Equal("old bat", File.ReadAllText(Path.Combine(version, "uninstall.bat")));
        Assert.Equal("old generated", File.ReadAllText(Path.Combine(version, "Tool-generated.ps1")));
        Assert.Equal("old manifest", File.ReadAllText(Path.Combine(version, "stage-manifest.json")));
        Assert.Equal("installer", File.ReadAllText(Path.Combine(version, "tool.exe")));
    }

    [Fact]
    public void ACompletedRunOverAGoodStage_KeepsTheNewFilesAndLeavesNoBackup()
    {
        var version = GoodStage();
        var partial = new StagingService.PartialStage();
        partial.Track(_root, version);
        var backup = OwnBackup();

        ChangeLikeARun(version);
        File.WriteAllText(Path.Combine(version, "install.ps1"), "new install");
        partial.Completed = true;
        partial.RemoveUnlessCompleted(null);

        Assert.False(Directory.Exists(backup));

        Assert.Equal("new install", File.ReadAllText(Path.Combine(version, "install.ps1")));
        Assert.Equal("half written", File.ReadAllText(Path.Combine(version, "stage-manifest.json")));
        Assert.DoesNotContain(Directory.GetDirectories(Path.Combine(_root, "Tool-x64"), "*", SearchOption.TopDirectoryOnly),
            d => !string.Equals(d, version, StringComparison.OrdinalIgnoreCase));
        Assert.Single(Directory.GetDirectories(_root));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ARunOverAStageWithAReadOnlyFile_LeavesNoBackup(bool completed)
    {
        var version = GoodStage();
        File.SetAttributes(Path.Combine(version, "install.ps1"), FileAttributes.ReadOnly);
        var partial = new StagingService.PartialStage();
        partial.Track(_root, version);
        var backup = OwnBackup();

        partial.Completed = completed;
        partial.RemoveUnlessCompleted(null);

        Assert.False(Directory.Exists(backup));
    }

    [Theory]
    [InlineData(FileAttributes.ReadOnly)]
    [InlineData(FileAttributes.Hidden)]
    public void AFailedRun_RestoresOverAFileWithAProtectingAttribute_AndKeepsTheAttribute(FileAttributes attribute)
    {
        var version = GoodStage();
        var launcher = Path.Combine(version, "install.bat");
        File.SetAttributes(launcher, attribute);
        var messages = new List<string>();
        var partial = new StagingService.PartialStage();
        partial.Track(_root, version);
        partial.WritesManifest = true;

        File.WriteAllText(Path.Combine(version, "stage-manifest.json"), "half written");
        partial.RemoveUnlessCompleted(messages.Add);

        Assert.DoesNotContain(messages, m => m.Contains("could not be restored"));
        Assert.Equal("old manifest", File.ReadAllText(Path.Combine(version, "stage-manifest.json")));
        Assert.Equal("old bat", File.ReadAllText(launcher));
        Assert.True(File.GetAttributes(launcher).HasFlag(attribute));
    }

    private const int LargeSize = 9 * 1024 * 1024;

    private static string Large(string path, byte fill)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var bytes = new byte[LargeSize];
        Array.Fill(bytes, fill);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static string Small(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    private static bool IsFilledWith(string path, byte fill)
    {
        var bytes = File.ReadAllBytes(path);
        return bytes.Length == LargeSize && bytes.All(b => b == fill);
    }

    private static void Remove(string path)
    {
        File.SetAttributes(path, FileAttributes.Normal);
        File.Delete(path);
    }

    private StagingService.PartialStage Tracked(string version, bool hardLinks = true)
    {
        var partial = new StagingService.PartialStage { UseHardLinks = hardLinks };
        partial.Track(_root, version);
        partial.WritesManifest = true;
        return partial;
    }

    private string[] HoldFolders() => Directory.GetDirectories(_root, ".apd-restage-*");

    // The backup folders a failed restore keeps are removed by the test that made it fail.
    private static void RemoveBackups(IEnumerable<string> folders)
    {
        foreach (var folder in folders)
        {
            foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
                File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void AFailedRun_RestoresTheFilesItDeletedInSubfolders()
    {
        var version = GoodStage();
        var variantInstaller = Large(Path.Combine(version, "ARM64", "tool-arm64.exe"), 7);
        var variantScript = Small(Path.Combine(version, "ARM64", "install.ps1"), "old arm install");
        var detect = Small(Path.Combine(version, "scripts", "detect.ps1"), "old detect");
        var requirement = Small(Path.Combine(version, "scripts", "requirements", "rule1.ps1"), "old rule");
        var notes = Small(Path.Combine(version, "files", "notes.txt"), "old notes");
        var messages = new List<string>();
        var partial = Tracked(version);
        var backup = OwnBackup();

        Remove(variantInstaller);
        Remove(variantScript);
        Directory.Delete(Path.Combine(version, "ARM64"));
        Directory.Delete(Path.Combine(version, "scripts"), recursive: true);
        Remove(notes);
        partial.RemoveUnlessCompleted(messages.Add);

        Assert.DoesNotContain(messages, m => m.Contains("could not be"));
        Assert.True(IsFilledWith(variantInstaller, 7));
        Assert.Equal("old arm install", File.ReadAllText(variantScript));
        Assert.Equal("old detect", File.ReadAllText(detect));
        Assert.Equal("old rule", File.ReadAllText(requirement));
        Assert.Equal("old notes", File.ReadAllText(notes));
        Assert.False(Directory.Exists(backup));
        Assert.Empty(HoldFolders());
    }

    [Fact]
    public void AFailedRun_RestoresALargeInstallerItDeleted()
    {
        var version = GoodStage();
        var installer = Large(Path.Combine(version, "tool.msi"), 3);
        File.SetAttributes(installer, FileAttributes.ReadOnly);
        var partial = Tracked(version);

        Remove(installer);
        partial.RemoveUnlessCompleted(null);

        Assert.True(IsFilledWith(installer, 3));
        Assert.True(File.GetAttributes(installer).HasFlag(FileAttributes.ReadOnly));
        Assert.Empty(HoldFolders());
    }

    [Fact]
    public void AFailedRun_RestoresALargeInstallerThatANewerLocalInstallerReplaced()
    {
        var version = GoodStage();
        var installer = Large(Path.Combine(version, "tool.msi"), 3);
        var source = Large(Path.Combine(_root, "source", "tool.msi"), 4);
        var partial = Tracked(version);

        StagingService.StageLocalInstaller(source, installer, null);
        Assert.True(IsFilledWith(installer, 4));
        partial.RemoveUnlessCompleted(null);

        Assert.True(IsFilledWith(installer, 3));
    }

    [Fact]
    public void AFailedRun_RestoresALargeDependencyThatTheArchiveOverwrote()
    {
        var version = GoodStage();
        var dependencies = Path.Combine(version, "Dependencies");
        var dependency = Large(Path.Combine(dependencies, "x64", "runtime.msix"), 1);
        var zip = Path.Combine(_root, "deps.zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        using (var entry = archive.CreateEntry("x64/runtime.msix").Open())
            entry.Write("newer"u8);
        var partial = Tracked(version);

        ExtraFileService.ExtractDependencies(zip, ["x64"], dependencies);
        Assert.Equal("newer", File.ReadAllText(dependency));
        partial.RemoveUnlessCompleted(null);

        Assert.True(IsFilledWith(dependency, 1));
    }

    [Fact]
    public void ACompletedRun_KeepsAReadOnlyLargeInstallerReadOnlyAndLeavesNoSecondName()
    {
        var version = GoodStage();
        var installer = Large(Path.Combine(version, "tool.msi"), 3);
        File.SetAttributes(installer, FileAttributes.ReadOnly);
        var partial = Tracked(version);

        partial.Completed = true;
        partial.RemoveUnlessCompleted(null);

        Assert.True(File.GetAttributes(installer).HasFlag(FileAttributes.ReadOnly));
        Assert.Empty(HoldFolders());
    }

    [Fact]
    public void AFailedRunThatLostALargeFileWithoutACopy_SaysSoAndKeepsTheBackup()
    {
        var version = GoodStage();
        var installer = Large(Path.Combine(version, "ARM64", "tool.exe"), 5);
        var messages = new List<string>();
        var partial = Tracked(version, hardLinks: false);
        var backup = OwnBackup();

        Remove(installer);
        Remove(Path.Combine(version, "install.ps1"));
        partial.RemoveUnlessCompleted(messages.Add);
        var kept = new[] { backup }.Where(Directory.Exists).ToArray();

        var message = Assert.Single(messages, m => m.Contains("could not be restored"));
        Assert.Contains(@"ARM64\tool.exe", message);
        Assert.DoesNotContain(messages, m => m.Contains("are back"));
        Assert.Contains(Assert.Single(kept), message);
        Assert.Equal("old install", File.ReadAllText(Path.Combine(version, "install.ps1")));
        RemoveBackups(kept);
    }

    [Fact]
    public void AFailedRunThatRewroteALargeFileInPlace_DoesNotClaimTheStageIsBack()
    {
        var version = GoodStage();
        var installer = Large(Path.Combine(version, "tool.msi"), 3);
        var messages = new List<string>();
        var partial = Tracked(version);
        var backup = OwnBackup();

        using (var stream = new FileStream(installer, FileMode.Open, FileAccess.Write))
            stream.SetLength(10);
        partial.RemoveUnlessCompleted(messages.Add);

        Assert.Contains(messages, m => m.Contains("could not be restored") && m.Contains("tool.msi"));
        Assert.DoesNotContain(messages, m => m.Contains("are back"));
        RemoveBackups(new[] { backup }.Where(Directory.Exists).Concat(HoldFolders()).ToArray());
    }

    [Fact]
    public void OneFileThatCannotBeRestored_DoesNotStopTheOthers_AndTheBackupIsKept()
    {
        var version = GoodStage();
        var launcher = Path.Combine(version, "install.bat");
        var messages = new List<string>();
        var partial = Tracked(version);
        var backup = OwnBackup();

        File.WriteAllText(launcher, "new bat");
        File.SetAttributes(launcher, FileAttributes.ReadOnly);
        Remove(Path.Combine(version, "uninstall.ps1"));
        File.WriteAllText(Path.Combine(version, "stage-manifest.json"), "half written");
        // A reader that denies writing: the file can be read and its attributes changed, and the copy onto it fails.
        using (new FileStream(launcher, FileMode.Open, FileAccess.Read, FileShare.Read))
            partial.RemoveUnlessCompleted(messages.Add);
        var kept = new[] { backup }.Where(Directory.Exists).ToArray();

        Assert.Equal("old uninstall", File.ReadAllText(Path.Combine(version, "uninstall.ps1")));
        Assert.Equal("old manifest", File.ReadAllText(Path.Combine(version, "stage-manifest.json")));
        Assert.True(File.GetAttributes(launcher).HasFlag(FileAttributes.ReadOnly));
        Assert.Equal(backup, Assert.Single(kept));
        Assert.Contains(messages, m => m.Contains("install.bat") && m.Contains(backup));
        Assert.Equal("old bat", File.ReadAllText(Path.Combine(backup, "install.bat")));
        RemoveBackups(kept.Concat(HoldFolders()).ToArray());
    }

    [Fact]
    public void AFailedRunOverAGoodStage_RemovesWhatItAdded()
    {
        var version = GoodStage();
        var partial = Tracked(version);

        Large(Path.Combine(version, "ARM64", "tool-arm64.exe"), 7);
        var added = Small(Path.Combine(version, "extra.txt"), "added");
        File.SetAttributes(added, FileAttributes.ReadOnly);
        partial.RemoveUnlessCompleted(null);

        Assert.False(Directory.Exists(Path.Combine(version, "ARM64")));
        Assert.False(File.Exists(added));
    }

    [Fact]
    public void AFailedRunOverAFolderWithNoStage_KeepsWhatItAdded()
    {
        var version = Path.Combine(_root, "Tool-x64", "3.0");
        Directory.CreateDirectory(version);
        var partial = Tracked(version);

        var download = Small(Path.Combine(version, "Office", "Data", "stream.dat"), "downloaded");
        partial.RemoveUnlessCompleted(null);

        Assert.True(File.Exists(download));
    }

    [Fact]
    public void AFailedRunOverAFreshFolderWithAReadOnlyInstaller_RemovesTheFolder()
    {
        var version = Path.Combine(_root, "Tool-x64", "2.0");
        var partial = Tracked(version);
        var installer = Small(Path.Combine(version, "sub", "tool.exe"), "partial");
        File.SetAttributes(installer, FileAttributes.ReadOnly);

        partial.RemoveUnlessCompleted(null);

        Assert.False(Directory.Exists(version));
    }

    private string ReadOnlySource(string content)
    {
        var source = Small(Path.Combine(_root, "source", "setup.exe"), content);
        File.SetAttributes(source, FileAttributes.ReadOnly);
        return source;
    }

    [Fact]
    public void AReadOnlyLocalInstaller_IsStagedWritableAndReplacedAgain_AndStaysReadOnly()
    {
        var source = ReadOnlySource("one");
        var staged = Path.Combine(_root, "stage", "setup.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(staged)!);

        StagingService.StageLocalInstaller(source, staged, null);
        Assert.False(File.GetAttributes(staged).HasFlag(FileAttributes.ReadOnly));
        // An earlier stage can hold a read-only copy.
        File.SetAttributes(staged, FileAttributes.ReadOnly);
        File.SetAttributes(source, FileAttributes.Normal);
        File.WriteAllText(source, "two");
        File.SetAttributes(source, FileAttributes.ReadOnly);
        StagingService.StageLocalInstaller(source, staged, null);

        Assert.Equal("two", File.ReadAllText(staged));
        Assert.True(File.GetAttributes(source).HasFlag(FileAttributes.ReadOnly));
    }

    [Fact]
    public async Task AReadOnlyDroppedInstaller_StagesTwiceOverTheSameVersion()
    {
        var source = ReadOnlySource("installer");
        var service = new StagingService(new ScraperRegistry(), new DownloadService(), new MsiInspectionService(),
            new WrapperGeneratorService(), new ManifestService());
        StageManifest Manifest() => new() { AppName = "Contoso", Publisher = "Contoso", SoftwareVersion = "1.0", InstallerFile = "setup.exe", InstallerType = "EXE" };
        var root = Path.Combine(_root, "staging");
        Directory.CreateDirectory(root);

        var first = await service.StageDroppedInstallerAsync(Manifest(), source, root);
        var second = await service.StageDroppedInstallerAsync(Manifest(), source, root);

        Assert.True(first.Success, first.ErrorMessage);
        Assert.True(second.Success, second.ErrorMessage);
        Assert.True(File.GetAttributes(source).HasFlag(FileAttributes.ReadOnly));
    }

    [Fact]
    public void AReadOnlySavedInstallerThatChanged_IsReportedAsChanged_AndNoCopyStays()
    {
        var source = ReadOnlySource("changed");
        var folder = Path.Combine(_root, "stage");
        Directory.CreateDirectory(folder);
        var saved = new LocalInstallerConfig { Path = source, Sha256 = new string('0', 64), Version = "1.0" };

        var error = Assert.Throws<InvalidOperationException>(() =>
            StagingService.CopySavedInstaller(saved, Path.Combine(folder, "setup.exe"), null));

        Assert.Contains("changed after Add From File saved it", error.Message);
        Assert.Empty(Directory.GetFiles(folder));
    }

    [Fact]
    public void AReadOnlySideFile_CanBePlacedAgain()
    {
        var source = ReadOnlySource("side");
        var stage = Path.Combine(_root, "stage");
        Directory.CreateDirectory(stage);

        StageFileCopier.Copy(stage, source, "side.dat", allowOverwrite: true);
        StageFileCopier.Copy(stage, source, "side.dat", allowOverwrite: true);

        Assert.True(File.GetAttributes(source).HasFlag(FileAttributes.ReadOnly));
    }

    [Fact]
    public void ReadOnlyGeneratedFilesOfAnEarlierBuild_AreRemovedBeforeTheNewOnes()
    {
        var version = GoodStage();
        File.WriteAllText(Path.Combine(version, "stage-manifest.json"), "{\"BuildId\":\"20261003-120000-aaaaaaaa\"}");
        var launcher = Path.Combine(version, "install.ps1");
        var requirement = Small(Path.Combine(version, "scripts", "requirements", "rule1.ps1"), "old rule");
        File.SetAttributes(launcher, FileAttributes.ReadOnly);
        File.SetAttributes(requirement, FileAttributes.ReadOnly);

        StageFinalizer.Begin(null).PrepareStageRoot(version);

        Assert.False(File.Exists(launcher));
        Assert.False(Directory.Exists(Path.Combine(version, "scripts", "requirements")));
    }

    [Fact]
    public void AFailedRun_ClearsAReadOnlyAttributeThatTheRunPutOnAPlainFile()
    {
        var version = GoodStage();
        var launcher = Path.Combine(version, "install.bat");
        File.SetAttributes(launcher, FileAttributes.Normal);
        var messages = new List<string>();
        var partial = Tracked(version);

        File.SetAttributes(launcher, FileAttributes.ReadOnly);
        partial.RemoveUnlessCompleted(messages.Add);

        Assert.DoesNotContain(messages, m => m.Contains("could not be restored"));
        Assert.False(File.GetAttributes(launcher).HasFlag(FileAttributes.ReadOnly));
    }

    // The backup folder of this test's own run. The snapshot names it in the owner file that it writes into this test's root.
    // The temp path is not listed: other test classes run at the same time and make and remove their own backup folders there.
    private string OwnBackup() => File.ReadAllLines(Assert.Single(Directory.GetFiles(_root, ".apd-restage-*" + ".owner")))[1];

    [Fact]
    public void AFailedRunWhoseSnapshotCouldNotBeMade_SaysThatTheEarlierStageIsNotKept()
    {
        var version = GoodStage();
        var messages = new List<string>();
        // A file another process holds open cannot be copied, so the snapshot fails.
        using var held = new FileStream(Path.Combine(version, "install.ps1"), FileMode.Open, FileAccess.Read, FileShare.None);
        var partial = new StagingService.PartialStage();
        partial.Track(_root, version);

        partial.RemoveUnlessCompleted(messages.Add);

        Assert.Contains(messages, m => m.Contains("could not be kept"));
    }

    [Fact]
    public void AFailedRunOverAFreshFolder_StillRemovesTheFolder()
    {
        var version = Path.Combine(_root, "Tool-x64", "2.0");
        var partial = new StagingService.PartialStage();
        partial.Track(_root, version);
        Directory.CreateDirectory(version);
        File.WriteAllText(Path.Combine(version, "tool.exe"), "partial");
        partial.WritesManifest = true;

        partial.RemoveUnlessCompleted(null);

        Assert.False(Directory.Exists(version));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ALinkThatCannotBeRemoved_LeavesTheStageAttributesAndIsReported(bool completed)
    {
        var version = GoodStage();
        var installer = Large(Path.Combine(version, "big.msi"), 3);
        File.SetAttributes(installer, FileAttributes.ReadOnly | FileAttributes.Hidden);
        var messages = new List<string>();
        var partial = Tracked(version);
        var hold = Assert.Single(HoldFolders());

        // A reader of the second name that does not share delete access. A reader of the stage name does not stop its removal.
        using (new FileStream(Path.Combine(hold, "big.msi"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            partial.Completed = completed;
            partial.RemoveUnlessCompleted(messages.Add);
        }

        Assert.Equal(FileAttributes.ReadOnly | FileAttributes.Hidden,
            File.GetAttributes(installer) & (FileAttributes.ReadOnly | FileAttributes.Hidden));
        Assert.True(Directory.Exists(hold));
        Assert.True(File.Exists(hold + ".owner"));
        Assert.Contains(messages, m => m.Contains("could not be removed") && m.Contains(hold));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ALinkHeldWithoutSharing_LeavesTheStageAttributesAndNamesTheFolder(bool completed)
    {
        var version = GoodStage();
        var installer = Large(Path.Combine(version, "big.msi"), 6);
        File.SetAttributes(installer, FileAttributes.ReadOnly | FileAttributes.Hidden);
        var messages = new List<string>();
        var partial = Tracked(version);
        var hold = Assert.Single(HoldFolders());
        var backup = File.ReadAllLines(hold + ".owner")[1];

        using (new FileStream(Path.Combine(hold, "big.msi"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            partial.Completed = completed;
            partial.RemoveUnlessCompleted(messages.Add);
        }

        Assert.Equal(FileAttributes.ReadOnly | FileAttributes.Hidden,
            File.GetAttributes(installer) & (FileAttributes.ReadOnly | FileAttributes.Hidden));
        Assert.True(Directory.Exists(hold));
        Assert.Contains(messages, m => m.Contains(hold));
        if (Directory.Exists(backup)) RemoveBackups([backup]);
    }

    [Fact]
    public void ARestageAfterAnInterruptedOne_NamesTheFolderItLeftAndKeepsIt()
    {
        var version = GoodStage();
        Large(Path.Combine(version, "big.msi"), 4);
        Tracked(version); // never finished, as when the process ends during the run
        var hold = Assert.Single(HoldFolders());
        var backup = File.ReadAllLines(hold + ".owner")[1];
        var messages = new List<string>();
        var partial = new StagingService.PartialStage();

        partial.Track(_root, version, messages.Add);
        partial.Completed = true;
        partial.RemoveUnlessCompleted(messages.Add);

        Assert.Contains(messages, m => m.Contains("did not finish its cleanup") && m.Contains(hold) && m.Contains(backup));
        Assert.Equal(hold, Assert.Single(HoldFolders()));
        Assert.Equal([hold + ".owner"], Directory.GetFiles(_root, ".apd-restage-*"));
    }

    [Fact]
    public void AStagingRootThatRefusesNewFiles_StillRestoresTheEarlierStage()
    {
        var version = GoodStage();
        var root = new DirectoryInfo(_root);
        var user = System.Security.Principal.WindowsIdentity.GetCurrent().User!;
        var rule = new System.Security.AccessControl.FileSystemAccessRule(user, System.Security.AccessControl.FileSystemRights.CreateFiles,
            System.Security.AccessControl.InheritanceFlags.None, System.Security.AccessControl.PropagationFlags.None,
            System.Security.AccessControl.AccessControlType.Deny);
        var acl = root.GetAccessControl();
        acl.AddAccessRule(rule);
        root.SetAccessControl(acl);
        try
        {
            var partial = Tracked(version);
            ChangeLikeARun(version);
            partial.RemoveUnlessCompleted(null);
        }
        finally
        {
            var undo = root.GetAccessControl();
            undo.RemoveAccessRule(rule);
            root.SetAccessControl(undo);
        }

        Assert.Equal("old install", File.ReadAllText(Path.Combine(version, "install.ps1")));
        Assert.Equal("old manifest", File.ReadAllText(Path.Combine(version, "stage-manifest.json")));
    }

    [Fact]
    public void ARestageAfterAnInterruptedOneThatOnlyCopied_NamesTheBackupFolder()
    {
        var version = GoodStage();
        Tracked(version); // never finished
        Assert.Empty(HoldFolders());
        var owner = Assert.Single(Directory.GetFiles(_root, ".apd-restage-*.owner"));
        var backup = File.ReadAllLines(owner)[1];
        var messages = new List<string>();
        var partial = new StagingService.PartialStage();

        partial.Track(_root, version, messages.Add);
        partial.Completed = true;
        partial.RemoveUnlessCompleted(messages.Add);

        Assert.Contains(messages, m => m.Contains("did not finish its cleanup") && m.Contains(backup));
        Assert.Equal([owner], Directory.GetFiles(_root, ".apd-restage-*"));
        RemoveBackups([backup]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AFinishedRun_LeavesNoLinkFolderAndNoOwnerFile(bool completed)
    {
        var version = GoodStage();
        Large(Path.Combine(version, "big.msi"), 5);
        var partial = Tracked(version);
        Assert.Single(Directory.GetFiles(_root, ".apd-restage-*.owner"));

        partial.Completed = completed;
        partial.RemoveUnlessCompleted(null);

        Assert.Empty(HoldFolders());
        Assert.Empty(Directory.GetFiles(_root, ".apd-restage-*"));
    }
}
