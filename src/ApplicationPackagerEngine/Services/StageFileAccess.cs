using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace ApplicationPackagerEngine.Services;

/// <summary>
/// Deletes and replaces files of a stage folder. A copy keeps the read-only and hidden attributes of its
/// source, and Windows refuses to delete a read-only file and to copy over a read-only or hidden one.
/// A replacement moves a finished copy onto the target, so a second hard link of the earlier file keeps
/// its bytes. Attributes change on the stage side only, never on a source.
/// </summary>
internal static class StageFileAccess
{
    private const FileAttributes Protecting = FileAttributes.ReadOnly | FileAttributes.Hidden;

    /// <summary>Removes the read-only and hidden attributes of an existing file or folder.</summary>
    public static void MakeWritable(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path)) return;
        var attributes = File.GetAttributes(path);
        if ((attributes & Protecting) != 0) File.SetAttributes(path, attributes & ~Protecting);
    }

    public static void Delete(string path)
    {
        if (!File.Exists(path)) return;
        MakeWritable(path);
        File.Delete(path);
    }

    /// <summary>Deletes a folder with its content. A junction inside it is removed, not followed.</summary>
    public static void DeleteTree(string folder)
    {
        if (!Directory.Exists(folder)) return;
        var root = new DirectoryInfo(folder);
        if ((root.Attributes & FileAttributes.ReparsePoint) == 0)
            foreach (var entry in Walk(folder))
                MakeWritable(entry.FullName);
        MakeWritable(folder);
        Directory.Delete(folder, recursive: true);
    }

    /// <summary>Every file and folder below <paramref name="folder"/>, hidden ones included; a reparse-point folder is listed and not entered.</summary>
    public static IEnumerable<FileSystemInfo> Walk(string folder)
    {
        foreach (var entry in new DirectoryInfo(folder).EnumerateFileSystemInfos())
        {
            yield return entry;
            if (entry is DirectoryInfo && (entry.Attributes & FileAttributes.ReparsePoint) == 0)
                foreach (var inner in Walk(entry.FullName))
                    yield return inner;
        }
    }

    /// <summary>
    /// Puts a copy of <paramref name="source"/> at <paramref name="target"/>, replacing a file there. The copy
    /// is not read-only. A failed copy leaves the earlier target in place.
    /// </summary>
    public static void ReplaceCopy(string source, string target)
    {
        var side = $"{target}.{Guid.NewGuid():N}.partial";
        try
        {
            File.Copy(source, side);
            ClearReadOnly(side);
            MoveOver(side, target);
        }
        finally { Delete(side); }
    }

    /// <summary>Moves a finished file of the stage folder onto <paramref name="target"/>.</summary>
    public static void MoveOver(string file, string target)
    {
        ClearReadOnly(file);
        MakeWritable(target);
        File.Move(file, target, overwrite: true);
    }

    private static void ClearReadOnly(string path)
    {
        var attributes = File.GetAttributes(path);
        if ((attributes & FileAttributes.ReadOnly) != 0) File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
    }

    /// <summary>
    /// Gives <paramref name="existing"/> the second name <paramref name="link"/> without copying its bytes.
    /// False where the file system has no hard links or the two paths are on different volumes.
    /// </summary>
    public static bool TryHardLink(string link, string existing) =>
        CreateHardLink(Extended(link), Extended(existing), IntPtr.Zero);

    /// <summary>
    /// Attributes, length and last write time of the file itself. The folder entry of one hard link does not
    /// follow a change made through another name, so the values are read from an open handle; a file that
    /// cannot be opened reports its folder entry.
    /// </summary>
    public static (FileAttributes Attributes, long Length, DateTime Written) Stamp(string path)
    {
        try
        {
            using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return (File.GetAttributes(handle), RandomAccess.GetLength(handle), File.GetLastWriteTimeUtc(handle));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            var file = new FileInfo(path);
            return (file.Attributes, file.Length, file.LastWriteTimeUtc);
        }
    }

    /// <summary>True when both paths name one file of one volume; null when that cannot be read, as for a file held without sharing.</summary>
    public static bool? IsSameFile(string first, string second)
    {
        try
        {
            using var a = File.OpenHandle(first, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var b = File.OpenHandle(second, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (!GetFileInformationByHandle(a, out var left) || !GetFileInformationByHandle(b, out var right)) return null;
            return left.VolumeSerialNumber == right.VolumeSerialNumber
                && left.FileIndexHigh == right.FileIndexHigh && left.FileIndexLow == right.FileIndexLow;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    // A path of 260 characters or more reaches the Win32 call only with the extended prefix.
    private static string Extended(string path)
    {
        var full = Path.GetFullPath(path);
        if (full.StartsWith(@"\\?\", StringComparison.Ordinal)) return full;
        return full.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + full[2..] : @"\\?\" + full;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HandleInformation
    {
        public uint FileAttributes;
        public uint CreationTimeLow, CreationTimeHigh;
        public uint LastAccessTimeLow, LastAccessTimeHigh;
        public uint LastWriteTimeLow, LastWriteTimeHigh;
        public uint VolumeSerialNumber;
        public uint FileSizeHigh, FileSizeLow;
        public uint NumberOfLinks;
        public uint FileIndexHigh, FileIndexLow;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateHardLinkW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLink(string fileName, string existingFileName, IntPtr securityAttributes);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out HandleInformation information);
}
