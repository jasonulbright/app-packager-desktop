namespace ApplicationPackagerEngine.Scrapers;

/// <summary>
/// The size that a cabinet file declares for the files it holds. expand.exe writes every file to disk before any check of the
/// result can run, so a cabinet that declares more than the limit is refused before it is expanded.
/// </summary>
public static class CabinetLimits
{
    private const uint Signature = 0x4643534D;
    private const int HeaderLength = 36;
    private const int FileEntryFixedLength = 16;
    private const int LongestFileName = 256;

    /// <summary>
    /// The sum of the uncompressed sizes that the file entries of the cabinet declare. Null when the sum cannot be read: the file has no
    /// cabinet signature, or it has the signature but its file list is truncated, too long or cannot be read. <see cref="RequireWithin"/>
    /// passes the first case to expand.exe (the size of what it wrote is checked afterward) and refuses the second.
    /// </summary>
    public static long? DeclaredUncompressedBytes(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length < HeaderLength) return null;
            using var reader = new BinaryReader(stream);
            if (reader.ReadUInt32() != Signature) return null;

            stream.Position = 16;
            var firstFileEntry = reader.ReadUInt32();
            stream.Position = 28;
            var fileCount = reader.ReadUInt16();
            if (firstFileEntry < HeaderLength || firstFileEntry >= stream.Length) return null;

            stream.Position = firstFileEntry;
            long total = 0;
            for (var i = 0; i < fileCount; i++)
            {
                if (stream.Position + FileEntryFixedLength >= stream.Length) return null;
                total += reader.ReadUInt32();
                stream.Position += FileEntryFixedLength - sizeof(uint);
                var nameLength = 0;
                int next;
                while ((next = stream.ReadByte()) > 0)
                    if (++nameLength > LongestFileName) return null;
                if (next < 0) return null;
            }
            return total;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.WriteLine($"The file list of a cabinet could not be read ({ex.GetType().Name}): {path}");
            return null;
        }
    }

    /// <summary>
    /// Throws <see cref="FetchFailedException"/> when the cabinet declares more than <paramref name="maxBytes"/> of file data, and when it
    /// carries the cabinet signature but its file list cannot be read: a damaged list would otherwise skip the check. A file with no cabinet
    /// signature is left to expand.exe.
    /// </summary>
    public static void RequireWithin(string path, long maxBytes, string what)
    {
        if (DeclaredUncompressedBytes(path) is { } declared)
        {
            if (declared > maxBytes)
                throw new FetchFailedException($"The {what} holds {declared} bytes of files, more than {maxBytes / (1024 * 1024)} MiB, so it is not expanded.");
            return;
        }
        // A start that cannot be read (a lock, a denied read) is not a file with another signature: it is refused too.
        if (HasSignature(path) is not false)
            throw new FetchFailedException($"The file list of the {what} cannot be read, so it is not expanded.");
    }

    /// <summary>True for the cabinet signature, false for another start of the file, null when the start cannot be read.</summary>
    private static bool? HasSignature(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            return HasSignature(stream);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.WriteLine($"The start of a cabinet could not be read ({ex.GetType().Name}): {path}");
            return null;
        }
    }

    /// <summary>
    /// Reads until it has four bytes or the stream ends, because one Read may return fewer. The end of the stream before four bytes is
    /// "not a cabinet" only for a stream that is shorter than four bytes; any other short read is "cannot be read" (null).
    /// </summary>
    internal static bool? HasSignature(Stream stream)
    {
        Span<byte> start = stackalloc byte[4];
        var read = stream.ReadAtLeast(start, start.Length, throwOnEndOfStream: false);
        if (read == start.Length) return BitConverter.ToUInt32(start) == Signature;
        return stream.CanSeek && stream.Length < start.Length ? false : null;
    }
}
