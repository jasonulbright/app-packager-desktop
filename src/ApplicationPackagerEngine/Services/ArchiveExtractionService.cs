using System.Diagnostics;

namespace ApplicationPackagerEngine.Services;

/// <summary>
/// Extracts archives and installer payloads using 7z.exe.
/// Core service — required for installer manifest extraction (NSIS, WiX Burn, InnoSetup, ZIP).
/// </summary>
public sealed class ArchiveExtractionService
{
    private readonly string? _configuredSevenZipPath;
    private readonly IAnalysisSandbox _sandbox;
    private readonly AnalysisLimits _limits;

    /// <summary>
    /// The path of 7z.exe is looked up when an archive is read, not when the service is made. The service is a dependency of the App Packager
    /// page, so a PC without 7-Zip must still open the page; an archive then fails with the message that names the missing tool.
    /// </summary>
    public ArchiveExtractionService(string? sevenZipPath = null, IAnalysisSandbox? sandbox = null, AnalysisLimits? limits = null)
    {
        _configuredSevenZipPath = sevenZipPath;
        _sandbox = sandbox ?? new AnalysisSandbox();
        _limits = limits ?? AnalysisLimits.Default;
    }

    /// <summary>The tool that reads archives: the path that the caller gave, else the installed 7-Zip; null when there is none.</summary>
    private string? SevenZipPathOrNull => _configuredSevenZipPath ?? FindTool();

    /// <summary>Where an installed 7-Zip is looked up; a seam for a test of a PC without 7-Zip.</summary>
    internal Func<string?> FindTool { get; init; } = FindSevenZip;

    private string _sevenZipPath => SevenZipPathOrNull ?? throw new FileNotFoundException(MissingSevenZipMessage);

    public const string MissingSevenZipMessage = "7z.exe not found. Install 7-Zip or set the path in Settings.";

    /// <summary>
    /// Extracts the whole payload into a new analysis sandbox session with the Installer Analysis limits
    /// (size, entries, compression ratio, time), its 7-Zip version gate and its link rules. A refused or
    /// failed extraction returns Success false with a plain message; nothing is written outside the session.
    /// Dispose the result to delete the session.
    /// </summary>
    public async Task<BoundedExtractionResult> ExtractAsync(string archivePath, CancellationToken ct = default)
    {
        if (!File.Exists(archivePath))
            return new BoundedExtractionResult(Success: false, Extraction: null, ErrorMessage: "The installer file does not exist.");
        if (SevenZipPathOrNull is not { } sevenZip)
            return new BoundedExtractionResult(Success: false, Extraction: null, ErrorMessage: MissingSevenZipMessage);
        var analysis = new InstallerAnalysisService(_sandbox, () => sevenZip);
        try
        {
            var extraction = await analysis.ExtractToSandboxAsync(archivePath, _limits, ct).ConfigureAwait(false);
            return new BoundedExtractionResult(Success: true, Extraction: extraction, ErrorMessage: null);
        }
        catch (InstallerAnalysisException ex)
        {
            return new BoundedExtractionResult(Success: false, Extraction: null, ErrorMessage: ex.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new BoundedExtractionResult(Success: false, Extraction: null, ErrorMessage: "The analysis sandbox folder could not be created.");
        }
    }
    /// <summary>
    /// Lists archive contents without extracting. Returns file entries with names and sizes.
    /// </summary>
    public async Task<ArchiveListResult> ListAsync(string archivePath, CancellationToken ct = default)
    {
        if (!File.Exists(archivePath))
            return new ArchiveListResult { Success = false, ErrorMessage = $"Archive not found: {archivePath}" };
        if (SevenZipPathOrNull is null)
            return new ArchiveListResult { Success = false, ErrorMessage = MissingSevenZipMessage };

        var run = await RunAsync(ListStartInfo(_sevenZipPath, archivePath), ListTimeout, ct).ConfigureAwait(false);
        if (run.TimedOut)
            return new ArchiveListResult { Success = false, ErrorMessage = $"7z did not finish listing within {(int)ListTimeout.TotalSeconds} seconds." };

        var (exitCode, stdout) = (run.ExitCode, run.StdOut);

        if (exitCode != 0)
            return new ArchiveListResult { Success = false, ErrorMessage = $"7z exit code {exitCode}" };

        var lines = stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var entries = ParseListEntries(stdout);

        string? subType = null;
        var typeHeader = lines.FirstOrDefault(l => l.Contains("SubType =") || l.Contains("Type ="));
        if (typeHeader is not null)
        {
            if (typeHeader.Contains("NSIS")) subType = "NSIS";
            else if (typeHeader.Contains("Cab")) subType = "Cab";
            else if (typeHeader.Contains("PE")) subType = "PE";
        }

        return new ArchiveListResult
        {
            Success = true,
            Entries = entries.ToArray(),
            DetectedSubType = subType
        };
    }

    /// <summary>
    /// Entry names from "7z l" output. The name column starts at a fixed
    /// offset; a row of a PE listing can end before that column, and such a
    /// row carries no name.
    /// </summary>
    public static List<string> ParseListEntries(string listOutput)
    {
        const int NameColumn = 53;
        var entries = new List<string>();
        var inFileList = false;

        foreach (var line in listOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.TrimStart().StartsWith("---"))
            {
                inFileList = !inFileList;
                continue;
            }
            if (!inFileList || line.Length <= NameColumn) continue;

            var name = line.Substring(NameColumn).Trim();
            if (!string.IsNullOrEmpty(name))
                entries.Add(name);
        }
        return entries;
    }

    /// <summary>
    /// Identifies the installer framework by examining archive contents.
    /// Returns: NSIS, InnoSetup, WixBurn, MSIX, WrappedMSI, ZIP, or null if unknown.
    /// </summary>
    public async Task<string?> IdentifyFrameworkAsync(string installerPath, CancellationToken ct = default)
    {
        var listResult = await ListAsync(installerPath, ct);
        if (!listResult.Success)
            return null;

        var entries = listResult.Entries ?? [];

        if (listResult.DetectedSubType == "NSIS")
            return "NSIS";

        if (entries.Any(e => e.StartsWith("$PLUGINSDIR", StringComparison.OrdinalIgnoreCase)
                         || e.StartsWith("$INSTDIR", StringComparison.OrdinalIgnoreCase)))
            return "NSIS";

        if (entries.Any(e => e.StartsWith("{app}", StringComparison.OrdinalIgnoreCase))
            || (entries.Any(e => e.EndsWith("unins000.exe", StringComparison.OrdinalIgnoreCase))
                && entries.Any(e => e.EndsWith("unins000.dat", StringComparison.OrdinalIgnoreCase))))
            return "InnoSetup";

        if (entries.Any(e => e.EndsWith(".msi", StringComparison.OrdinalIgnoreCase))
            && (entries.Any(e => e.Contains("BootstrapperCore", StringComparison.OrdinalIgnoreCase))
                || entries.Any(e => e.EndsWith(".wixburn", StringComparison.OrdinalIgnoreCase))
                || entries.Any(e => e.Contains("WixBundleManifest", StringComparison.OrdinalIgnoreCase))))
            return "WixBurn";

        if (entries.Any(e => e.Equals("AppxManifest.xml", StringComparison.OrdinalIgnoreCase)
                         || e.EndsWith("AppxManifest.xml", StringComparison.OrdinalIgnoreCase)))
            return "MSIX";

        if (entries.Any(e => e.EndsWith(".msi", StringComparison.OrdinalIgnoreCase)))
            return "WrappedMSI";

        // Pure ZIP (7z reports Type = zip)
        if (listResult.DetectedSubType == null && entries.Length > 0)
            return "ZIP";

        return null;
    }

    /// <summary>The longest a listing may run. A listing of a vendor installer that does not end is stopped and fails.</summary>
    internal TimeSpan ListTimeout { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>
    /// The start info of a listing. The archive path is its own argument after <c>--</c>, so a name that starts with a hyphen
    /// is never read as a switch. Standard input is redirected and closed, so a password prompt gets end of input.
    /// </summary>
    internal static ProcessStartInfo ListStartInfo(string sevenZipPath, string archivePath)
    {
        var startInfo = new ProcessStartInfo(sevenZipPath) { RedirectStandardInput = true };
        foreach (var argument in new[] { "l", "--", archivePath }) startInfo.ArgumentList.Add(argument);
        return startInfo;
    }

    /// <summary>
    /// Runs 7-Zip with both streams drained, a time limit, and the child tracked. A cancel and the time limit
    /// end the child and its tree.
    /// </summary>
    private static Task<ProcessRunResult> RunAsync(ProcessStartInfo startInfo, TimeSpan timeout, CancellationToken ct) =>
        BoundedProcessRunner.RunAsync(startInfo, timeout, ct);

    public static string? FindSevenZip()
    {
        var candidates = new[]
        {
            @"C:\Program Files\7-Zip\7z.exe",
            @"C:\Program Files (x86)\7-Zip\7z.exe",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "7-Zip", "7z.exe")
        };

        return candidates.FirstOrDefault(File.Exists);
    }
}

/// <summary>The result of a bounded extraction. Dispose deletes the sandbox session of a successful extraction.</summary>
public sealed record BoundedExtractionResult(bool Success, SandboxExtraction? Extraction, string? ErrorMessage) : IDisposable
{
    public string? OutputDirectory => Extraction?.Folder;

    public void Dispose() => Extraction?.Dispose();
}

public sealed class ArchiveListResult
{
    public bool Success { get; init; }
    public string[]? Entries { get; init; }
    public string? DetectedSubType { get; init; }
    public string? ErrorMessage { get; init; }
}
