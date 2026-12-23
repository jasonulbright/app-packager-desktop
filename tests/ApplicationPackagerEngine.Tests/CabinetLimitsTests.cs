using System.Diagnostics;
using System.Text;
using ApplicationPackagerEngine.Scrapers;
using ApplicationPackagerEngine.Services;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// A vendor cabinet is checked before expand.exe writes it to disk: the size that its file entries declare must stay within the limit.
/// The size of the output of the process itself has a limit too, so a program that writes without end cannot fill the memory.
/// </summary>
[Collection(TrackedChildrenCollection.Name)]
public sealed class CabinetLimitsTests : IDisposable
{
    private const long Limit = 512L * 1024 * 1024;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "apkg-cab-" + Guid.NewGuid().ToString("N")[..8]);

    public CabinetLimitsTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, true); }
        catch (IOException ex) { System.Diagnostics.Trace.WriteLine($"The test folder was not deleted ({ex.GetType().Name}): {_root}"); }
    }

    /// <summary>A cabinet header with no folder and one file entry for each given size, as the format lays it out.</summary>
    private string Cabinet(params (uint Size, string Name)[] files)
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true))
        {
            writer.Write(0x4643534Du);
            writer.Write(0u);
            writer.Write(0u);
            writer.Write(0u);
            writer.Write(36u);
            writer.Write(0u);
            writer.Write((byte)3);
            writer.Write((byte)1);
            writer.Write((ushort)0);
            writer.Write((ushort)files.Length);
            writer.Write((ushort)0);
            writer.Write((ushort)0);
            writer.Write((ushort)0);
            foreach (var (size, name) in files)
            {
                writer.Write(size);
                writer.Write(0u);
                writer.Write((ushort)0);
                writer.Write((ushort)0);
                writer.Write((ushort)0);
                writer.Write((ushort)0);
                writer.Write(Encoding.ASCII.GetBytes(name));
                writer.Write((byte)0);
            }
        }
        var path = Path.Combine(_root, Guid.NewGuid().ToString("N") + ".cab");
        File.WriteAllBytes(path, stream.ToArray());
        return path;
    }

    [Fact]
    public void TheDeclaredSizeIsTheSumOfTheFileEntries()
    {
        var path = Cabinet((100, "a.xml"), (250, "b.xml"));

        Assert.Equal(350, CabinetLimits.DeclaredUncompressedBytes(path));
    }

    [Fact]
    public void ACabinetThatDeclaresMoreThanTheLimitIsRefusedBeforeItIsExpanded()
    {
        var path = Cabinet((600u * 1024 * 1024, "CatalogPC.xml"));

        var ex = Assert.Throws<FetchFailedException>(() => CabinetLimits.RequireWithin(path, Limit, "Dell catalog cabinet"));

        Assert.Contains("not expanded", ex.Message);
    }

    [Fact]
    public void ACabinetWithinTheLimitPasses() =>
        CabinetLimits.RequireWithin(Cabinet((1024, "CatalogPC.xml")), Limit, "Dell catalog cabinet");

    [Fact]
    public void AFileThatIsNotACabinetHasNoDeclaredSize()
    {
        var path = Path.Combine(_root, "plain.cab");
        File.WriteAllText(path, "This is not a cabinet, only text that is longer than the header of one.");

        Assert.Null(CabinetLimits.DeclaredUncompressedBytes(path));
        CabinetLimits.RequireWithin(path, Limit, "Dell catalog cabinet");
    }

    [Fact]
    public void ACabinetThatEndsInsideAFileEntryHasNoDeclaredSizeAndIsRefused()
    {
        var path = Cabinet((100, "a.xml"), (250, "b.xml"));
        var bytes = File.ReadAllBytes(path);
        File.WriteAllBytes(path, bytes[..(bytes.Length - 8)]);

        Assert.Null(CabinetLimits.DeclaredUncompressedBytes(path));
        var ex = Assert.Throws<FetchFailedException>(() => CabinetLimits.RequireWithin(path, Limit, "Dell catalog cabinet"));
        Assert.Contains("cannot be read", ex.Message);
    }

    [Fact]
    public void ACabinetWithAFileNameThatNeverEndsIsRefusedNotPassed()
    {
        var path = Cabinet((4000u * 1024 * 1024, new string('n', 300)));

        Assert.Null(CabinetLimits.DeclaredUncompressedBytes(path));
        Assert.Throws<FetchFailedException>(() => CabinetLimits.RequireWithin(path, Limit, "Dell catalog cabinet"));
    }

    [Fact]
    public void ACabinetWhoseStartCannotBeReadIsRefusedNotPassed()
    {
        var path = Cabinet((100, "a.xml"));
        using var held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);

        var ex = Assert.Throws<FetchFailedException>(() => CabinetLimits.RequireWithin(path, Limit, "Dell catalog cabinet"));

        Assert.Contains("cannot be read", ex.Message);
    }

    /// <summary>A stream that returns at most the given number of bytes for each Read, as a network or filter stream may.</summary>
    private sealed class ShortReadStream(byte[] data, int perRead, bool seekable = true, long? reportedLength = null) : Stream
    {
        private readonly MemoryStream _inner = new(data);
        public override bool CanRead => true;
        public override bool CanSeek => seekable;
        public override bool CanWrite => false;
        public override long Length => seekable ? reportedLength ?? _inner.Length : throw new NotSupportedException();
        public override long Position { get => _inner.Position; set => _inner.Position = value; }
        public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, Math.Min(count, perRead));
        public override int Read(Span<byte> buffer) => _inner.Read(buffer[..Math.Min(buffer.Length, perRead)]);
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => _inner.Seek(offset, origin);
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    [Fact]
    public void AStartThatArrivesOneByteForEachReadIsStillReadAsACabinet()
    {
        using var stream = new ShortReadStream(File.ReadAllBytes(Cabinet((100, "a.xml"))), perRead: 1);

        Assert.True(CabinetLimits.HasSignature(stream));
    }

    [Fact]
    public void AStartThatArrivesOneByteForEachReadIsStillReadAsAnotherFile()
    {
        using var stream = new ShortReadStream(Encoding.ASCII.GetBytes("<?xml version=\"1.0\"?>"), perRead: 1);

        Assert.False(CabinetLimits.HasSignature(stream));
    }

    [Fact]
    public void AFileShorterThanFourBytesIsNotACabinet()
    {
        using var stream = new ShortReadStream(new byte[] { 0x4D, 0x53 }, perRead: 1);

        Assert.False(CabinetLimits.HasSignature(stream));
    }

    [Fact]
    public void AStreamThatEndsBeforeFourBytesWithoutAKnownLengthIsNotPassed()
    {
        using var stream = new ShortReadStream(new byte[] { 0x4D, 0x53 }, perRead: 1, seekable: false);

        Assert.Null(CabinetLimits.HasSignature(stream));
    }

    [Fact]
    public void AStreamThatEndsBeforeFourBytesOnALongerFileIsNotPassed()
    {
        // Reads that return 0 while the length says more data exists: the start was not read in full.
        using var stream = new ShortReadStream(new byte[] { 0x4D, 0x53, 0x43 }, perRead: 1, reportedLength: 100);

        Assert.Null(CabinetLimits.HasSignature(stream));
    }

    [Fact]
    public async Task TheSizeOfARealCabinetIsTheSizeOfItsFile()
    {
        var source = Path.Combine(_root, "payload.txt");
        File.WriteAllText(source, string.Concat(Enumerable.Repeat("The catalog line that repeats.\r\n", 500)));
        var cab = Path.Combine(_root, "real.cab");
        var run = await BoundedProcessRunner.RunAsync(
            new ProcessStartInfo(SystemPrograms.System32("makecab.exe")) { ArgumentList = { "/D", "RptFileName=nul", "/D", "InfFileName=nul", source, cab } }, TimeSpan.FromSeconds(60));
        Assert.Equal(0, run.ExitCode);

        Assert.Equal(new FileInfo(source).Length, CabinetLimits.DeclaredUncompressedBytes(cab));
    }

    [Fact]
    public async Task AProgramThatWritesMoreThanTheLimitKeepsTheStartOfItsOutputAndEnds()
    {
        var startInfo = new ProcessStartInfo(WindowsPowerShellHost.ExecutableName);
        foreach (var argument in new[] { "-NoProfile", "-NonInteractive", "-Command", "[Console]::Out.Write(('a' * 4096) + ('b' * 3000000)); [Console]::Error.Write(('c' * 4096) + ('d' * 3000000))" })
            startInfo.ArgumentList.Add(argument);

        var run = await BoundedProcessRunner.RunAsync(startInfo, TimeSpan.FromSeconds(90), maxCapturedChars: 4096);

        Assert.False(run.TimedOut);
        Assert.Equal(0, run.ExitCode);
        Assert.Equal(new string('a', 4096), run.StdOut);
        Assert.Equal(new string('c', 4096), run.StdErr);
    }

    [Fact]
    public async Task WithNoLimitTheWholeOutputIsKept()
    {
        var startInfo = new ProcessStartInfo(WindowsPowerShellHost.ExecutableName);
        foreach (var argument in new[] { "-NoProfile", "-NonInteractive", "-Command", "[Console]::Out.Write('x' * 300000)" })
            startInfo.ArgumentList.Add(argument);

        var run = await BoundedProcessRunner.RunAsync(startInfo, TimeSpan.FromSeconds(90));

        Assert.Equal(300000, run.StdOut.Length);
    }
}
