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
    /// The sum of the uncompressed sizes that the file entries of the cabinet declare. Null when the file is not a cabinet that this
    /// reader can follow: expand.exe then decides, and the size of what it wrote is checked afterward.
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
            return null;
        }
    }

    /// <summary>Throws <see cref="FetchFailedException"/> when the cabinet declares more than <paramref name="maxBytes"/> of file data.</summary>
    public static void RequireWithin(string path, long maxBytes, string what)
    {
        if (DeclaredUncompressedBytes(path) is { } declared && declared > maxBytes)
            throw new FetchFailedException($"The {what} holds {declared} bytes of files, more than {maxBytes / (1024 * 1024)} MiB, so it is not expanded.");
    }
}
