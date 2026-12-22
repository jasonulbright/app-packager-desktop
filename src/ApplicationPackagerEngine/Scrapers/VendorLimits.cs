using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace ApplicationPackagerEngine.Scrapers;

/// <summary>
/// Limits for text and files that come from a vendor. A pattern from a definition, which can be an imported
/// definition, runs on vendor text; a pattern with heavy backtracking must end, and a cancel does not stop it.
/// A ZIP entry from a vendor package must not fill the disk or the memory.
/// </summary>
public static class VendorLimits
{
    /// <summary>The longest time one pattern runs on one text.</summary>
    public static readonly TimeSpan PatternTimeout = TimeSpan.FromSeconds(5);

    /// <summary>The first match of <paramref name="pattern"/>. A pattern that runs too long throws <see cref="FetchFailedException"/>.</summary>
    public static Match Match(string input, string pattern, RegexOptions options = RegexOptions.None)
    {
        try { return Regex.Match(input, pattern, options, PatternTimeout); }
        catch (RegexMatchTimeoutException) { throw TimedOut(pattern); }
    }

    /// <summary>
    /// Every match of <paramref name="pattern"/>. The list is complete when the call returns, because the matches of a
    /// <see cref="MatchCollection"/> are found while the caller reads it, outside this method.
    /// </summary>
    public static IReadOnlyList<Match> Matches(string input, string pattern, RegexOptions options = RegexOptions.None)
    {
        try { return Regex.Matches(input, pattern, options, PatternTimeout).ToList(); }
        catch (RegexMatchTimeoutException) { throw TimedOut(pattern); }
    }

    /// <summary>The text with every match of <paramref name="pattern"/> replaced.</summary>
    public static string Replace(string input, string pattern, string replacement)
    {
        try { return Regex.Replace(input, pattern, replacement, RegexOptions.None, PatternTimeout); }
        catch (RegexMatchTimeoutException) { throw TimedOut(pattern); }
    }

    private static FetchFailedException TimedOut(string pattern)
    {
        var shown = pattern.Length > 80 ? pattern[..80] + "..." : pattern;
        return new FetchFailedException(
            $"The pattern '{shown}' ran for more than {(int)PatternTimeout.TotalSeconds} seconds on the vendor text. The check stopped.");
    }

    /// <summary>
    /// Writes one ZIP entry to a new file. The bytes that the stream produces are counted, because the declared size
    /// in the central directory can be wrong. Throws <see cref="InvalidDataException"/> when the entry passes
    /// <paramref name="maxBytes"/>; the partial file stays for the caller to delete.
    /// </summary>
    public static void CopyEntry(ZipArchiveEntry entry, string destination, long maxBytes)
    {
        using var source = entry.Open();
        using var target = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        var buffer = new byte[81920];
        long total = 0;
        while (true)
        {
            var read = source.Read(buffer, 0, buffer.Length);
            if (read <= 0) return;
            total += read;
            if (total > maxBytes) throw new InvalidDataException($"The ZIP entry {entry.Name} is larger than {maxBytes} bytes.");
            target.Write(buffer, 0, read);
        }
    }

    /// <summary>The UTF-8 text of a ZIP entry. Throws <see cref="InvalidDataException"/> when the entry passes <paramref name="maxBytes"/>.</summary>
    public static string ReadEntryText(ZipArchiveEntry entry, int maxBytes)
    {
        using var source = entry.Open();
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        while (true)
        {
            var read = source.Read(chunk, 0, chunk.Length);
            if (read <= 0) break;
            if (buffer.Length + read > maxBytes) throw new InvalidDataException($"The ZIP entry {entry.Name} is larger than {maxBytes} bytes.");
            buffer.Write(chunk, 0, read);
        }
        buffer.Position = 0;
        using var reader = new StreamReader(buffer, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }
}
