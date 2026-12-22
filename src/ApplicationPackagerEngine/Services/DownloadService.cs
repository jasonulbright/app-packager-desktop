using ApplicationPackagerEngine.Services.VendorImport;
using ApplicationPackagerEngine.Scrapers;

namespace ApplicationPackagerEngine.Services;

/// <summary>
/// Downloads files using curl.exe (built into Windows 10+/Server 2019+).
///
/// The transfer writes to a temporary sibling and is moved into place only once it has
/// completed. Staging skips the download when the installer is already present, so a
/// truncated file left at the destination is indistinguishable from a cached payload and
/// would be packaged as one.
/// </summary>
public sealed class DownloadService
{
    /// <summary>The time with no data after which a download counts as stalled.</summary>
    private const int DefaultStallSeconds = 60;

    /// <summary>The curl options that end a stalled transfer; every curl call of a download that has no whole-transfer limit takes them.</summary>
    internal IReadOnlyList<string> StallOptions { get; }

    /// <param name="stallSeconds">The time with no data after which curl ends a transfer; the attempt then fails and can run again.</param>
    public DownloadService(int stallSeconds = DefaultStallSeconds)
    {
        StallOptions = StallArguments(stallSeconds);
    }

    // curl has no time bound of its own: a server that stops sending would hold the download for ever. A whole-transfer limit
    // would cut a large installer on a slow link, so the bound is on a transfer that receives less than one byte in each second.
    internal static IReadOnlyList<string> StallArguments(int stallSeconds = DefaultStallSeconds)
    {
        var seconds = stallSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return ["--connect-timeout", seconds, "--speed-limit", "1", "--speed-time", seconds];
    }

    public async Task DownloadAsync(
        string url, string outFile,
        int retryCount = 1, int retryDelaySec = 5,
        Action<string>? onProgress = null,
        CancellationToken ct = default,
        IReadOnlyList<string>? headers = null,
        IReadOnlyList<string>? extraArguments = null,
        long? maxBytes = null)
    {
        CurlProcess.ValidateUrl(url);
        var headerArguments = CurlHeaders.Arguments(headers).Concat(extraArguments ?? [])
            .Concat(maxBytes is { } limit ? ["--max-filesize", limit.ToString(System.Globalization.CultureInfo.InvariantCulture)] : []).ToList();
        var dir = Path.GetDirectoryName(outFile);
        if (dir is not null && !Directory.Exists(dir))
            Directory.CreateDirectory(dir);

        var maxAttempts = retryCount + 1;
        var lastExitCode = 0;

        // A payload of an authenticated feed: the credential goes through the manual redirect loop below, never through curl -L.
        if (ImportedRunScope.Active && Uri.TryCreate(url, UriKind.Absolute, out var feedUri) && FeedPayloadCredentials.For(feedUri) is { } feedCredential)
        {
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    await DownloadWithCredentialAsync(feedUri, feedCredential, outFile, headerArguments, onProgress, ct, maxBytes).ConfigureAwait(false);
                    return;
                }
                catch (InvalidOperationException ex) when (attempt < maxAttempts && !ex.Message.Contains("refused the credential", StringComparison.Ordinal))
                {
                    // The same attempts as the path without a credential, and no retry for a refused key (401 or 403).
                    onProgress?.Invoke($"Download failed (attempt {attempt}): {SecretRedactor.Redact(SecretRedactor.WithoutQueries(ex.Message))}. Retrying in {retryDelaySec}s...");
                    await Task.Delay(TimeSpan.FromSeconds(retryDelaySec), ct).ConfigureAwait(false);
                }
            }
        }

        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            onProgress?.Invoke($"Downloading: {Path.GetFileName(outFile)} (attempt {attempt}/{maxAttempts})");

            // Unique per attempt, so a leftover from an earlier run is never appended to
            // and a concurrent download of the same payload cannot collide.
            var partFile = $"{outFile}.{Guid.NewGuid():N}.part";
            var completed = false;

            try
            {
                using var process = await CurlProcess.StartAsync(
                    ["-L", "--fail", "--silent", "--show-error", .. StallOptions, .. headerArguments, "-o", partFile], url, ct);

                // Read without the caller's token: an abandoned read leaves the child
                // blocked on a full pipe, and terminating it is what ends the stream.
                var stderrTask = process.StandardError.ReadToEndAsync(CancellationToken.None);
                try
                {
                    await WaitForExitAsync(process, partFile, maxBytes, ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is OperationCanceledException or DownloadTooLargeException)
                {
                    // A cancelled or oversized download has to stop writing. Letting the handle fall out
                    // of scope leaves curl running and the file still growing.
                    BoundedProcessRunner.Terminate(process);
                    // Terminating ends the stream; observing the reader keeps it from
                    // being left as an unobserved task.
                    _ = await SafeRead(stderrTask).ConfigureAwait(false);
                    throw;
                }

                var stderr = await SafeRead(stderrTask).ConfigureAwait(false);

                if (maxBytes is { } cap && (process.ExitCode == CurlMaxFileSizeExceeded
                        || (File.Exists(partFile) && new FileInfo(partFile).Length > cap)))
                    throw new DownloadTooLargeException(cap);

                if (process.ExitCode == 0 && File.Exists(partFile) && new FileInfo(partFile).Length > 0)
                {
                    Promote(partFile, outFile);
                    completed = true;
                    onProgress?.Invoke($"Downloaded: {Path.GetFileName(outFile)}");
                    return;
                }

                lastExitCode = process.ExitCode;
                if (attempt < maxAttempts)
                {
                    onProgress?.Invoke($"Download failed (attempt {attempt}): {SecretRedactor.Redact(SecretRedactor.WithoutQueries(stderr.Trim()))}. Retrying in {retryDelaySec}s...");
                    await Task.Delay(TimeSpan.FromSeconds(retryDelaySec), ct);
                }
            }
            finally
            {
                // Only this attempt's own incomplete file is removed. A destination that
                // was already there stays exactly as it was.
                if (!completed) DeleteQuietly(partFile);
            }
        }

        throw new InvalidOperationException(FailureMessage(maxAttempts, lastExitCode, url));
    }

    /// <summary>The curl exit code for a host name that does not resolve.</summary>
    internal const int CurlCouldNotResolveHost = 6;

    /// <summary>
    /// The error text of a download that failed on every attempt. A host name that does not resolve gets its own
    /// text, because the cause is the vendor (an outage or a removed download host), not the installer or the network path.
    /// </summary>
    internal static string FailureMessage(int attempts, int curlExitCode, string url)
    {
        var safeUrl = SecretRedactor.Redact(SecretRedactor.WithoutQueries(url));
        if (curlExitCode != CurlCouldNotResolveHost)
            return $"Download failed after {attempts} attempts: {safeUrl}";
        var host = Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.Host : safeUrl;
        return $"Download failed: the vendor download host does not resolve ({host}). The vendor site can be down, or the vendor removed the host. Try again later. Download address: {safeUrl}";
    }

    private async Task DownloadWithCredentialAsync(
        Uri start, FeedCredential credential, string outFile, IReadOnlyList<string> headerArguments, Action<string>? onProgress,
        CancellationToken ct, long? maxBytes)
    {
        var partFile = $"{outFile}.{Guid.NewGuid():N}.part";
        var completed = false;
        try
        {
            var current = start;
            var sendCredential = true;
            for (var redirects = 0; ; redirects++)
            {
                ct.ThrowIfCancellationRequested();
                onProgress?.Invoke($"Downloading: {Path.GetFileName(outFile)} from {current.Host}");
                // No -L: the program follows the redirect. The status and the redirect address come back on standard output.
                List<string> options = ["--fail-with-body", "--silent", "--show-error", "--max-redirs", "0", "--write-out", "%{http_code}|%header{location}", .. StallOptions, .. headerArguments, "-o", partFile];
                using var process = sendCredential && credential.Entry.Matches(current)
                    ? CurlProcess.StartWithConfig(options, current.AbsoluteUri, FeedPayloadCredentials.ConfigFor(credential))
                    : await CurlProcess.StartAsync(options, current.AbsoluteUri, ct);
                var stdoutTask = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
                var stderrTask = process.StandardError.ReadToEndAsync(CancellationToken.None);
                try { await WaitForExitAsync(process, partFile, maxBytes, ct).ConfigureAwait(false); }
                catch (Exception ex) when (ex is OperationCanceledException or DownloadTooLargeException)
                {
                    BoundedProcessRunner.Terminate(process);
                    _ = await SafeRead(stdoutTask).ConfigureAwait(false);
                    _ = await SafeRead(stderrTask).ConfigureAwait(false);
                    throw;
                }
                var output = (await SafeRead(stdoutTask).ConfigureAwait(false)).Trim();
                var stderr = await SafeRead(stderrTask).ConfigureAwait(false);
                if (maxBytes is { } cap && (process.ExitCode == CurlMaxFileSizeExceeded || (File.Exists(partFile) && new FileInfo(partFile).Length > cap)))
                    throw new DownloadTooLargeException(cap);
                var parts = output.Split('|', 2);
                var status = int.TryParse(parts[0], out var code) ? code : 0;
                var hop = FeedPayloadCredentials.Next(current, status, parts.Length > 1 ? parts[1] : null, credential, redirects, process.ExitCode);
                if (hop.Done)
                {
                    if (!File.Exists(partFile) || new FileInfo(partFile).Length == 0) throw new InvalidOperationException($"The download from {current.Host} was empty.");
                    Promote(partFile, outFile);
                    completed = true;
                    onProgress?.Invoke($"Downloaded: {Path.GetFileName(outFile)}");
                    return;
                }
                if (hop.Error is not null) throw new InvalidOperationException(SecretRedactor.Redact(hop.Error + (stderr.Length > 0 ? " " + SecretRedactor.WithoutQueries(stderr.Trim()) : "")));
                current = hop.Next!;
                sendCredential = hop.SendCredential;
                if (File.Exists(partFile)) DeleteQuietly(partFile);
            }
        }
        finally
        {
            if (!completed) DeleteQuietly(partFile);
        }
    }

    /// <summary>The curl exit code for a transfer above --max-filesize.</summary>
    private const int CurlMaxFileSizeExceeded = 63;

    private static readonly TimeSpan SizePollInterval = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// Waits for curl to exit. With a size limit, the part file is also checked while curl runs, because a
    /// server that sends no length is not stopped by --max-filesize.
    /// </summary>
    internal static async Task WaitForExitAsync(System.Diagnostics.Process process, string partFile, long? maxBytes, CancellationToken ct)
    {
        if (maxBytes is not { } limit)
        {
            await process.WaitForExitAsync(ct).ConfigureAwait(false);
            return;
        }
        var exited = process.WaitForExitAsync(ct);
        while (await Task.WhenAny(exited, Task.Delay(SizePollInterval, ct)).ConfigureAwait(false) != exited)
        {
            ct.ThrowIfCancellationRequested();
            if (File.Exists(partFile) && new FileInfo(partFile).Length > limit) throw new DownloadTooLargeException(limit);
        }
        await exited.ConfigureAwait(false);
    }

    /// <summary>Moves a finished transfer onto the destination, replacing what was there.</summary>
    private static void Promote(string partFile, string outFile)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                File.Move(partFile, outFile, overwrite: true);
                return;
            }
            catch (IOException) when (attempt < 10)
            {
                Thread.Sleep(50);
            }
        }
    }

    private static void DeleteQuietly(string path)
    {
        for (var attempt = 0; attempt < 10; attempt++)
        {
            try
            {
                if (!File.Exists(path)) return;
                File.Delete(path);
                return;
            }
            catch (IOException) { Thread.Sleep(50); }
            catch (UnauthorizedAccessException) { Thread.Sleep(50); }
        }
    }

    private static async Task<string> SafeRead(Task<string> readTask)
    {
        try { return await readTask.ConfigureAwait(false); }
        catch (Exception) { return ""; }
    }
}

/// <summary>A download that passed the size limit it was given.</summary>
public sealed class DownloadTooLargeException(long maxBytes)
    : InvalidOperationException($"The download is larger than the limit of {maxBytes} bytes.")
{
    public long MaxBytes { get; } = maxBytes;
}
