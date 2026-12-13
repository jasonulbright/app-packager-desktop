using System.Collections.Concurrent;
using System.ComponentModel;
using System.Globalization;
using System.Reflection;

namespace ApplicationPackagerEngine.Services;

/// <summary>
/// The text of a Windows, Windows Installer, Windows Update or ConfigMgr error code. Use it for error codes only: an exit code of
/// a program that is not an installer (a script, curl, 7-Zip) has its own meaning, and this text would be wrong for it.
/// </summary>
/// <param name="libraryText">
/// The text that the ConfigMgr console library has for a signed decimal code, or null when there is no library. The default loads
/// SrsResources.dll of the console.
/// </param>
public sealed class ErrorTextService(Func<string, string?>? libraryText = null)
{
    private static readonly Lazy<MethodInfo?> ConsoleMethod = new(() => FindConsoleMethod(Environment.GetEnvironmentVariable("SMS_ADMIN_UI_PATH")));

    private readonly Func<string, string?> _libraryText = libraryText ?? ConsoleText;

    public static ErrorTextService Default { get; } = new();

    // One lookup per code. The console library keeps unguarded static state and writes a log line per call, so its calls run one at a time.
    private static readonly object ConsoleGate = new();
    private readonly ConcurrentDictionary<int, string> _known = new();

    /// <summary>The text of a signed or unsigned 32-bit code. Empty for 0 and for a code that has no known text.</summary>
    public string Text(long code)
    {
        if (code == 0 || code < int.MinValue || code > uint.MaxValue) return "";
        // The library and Windows take the signed form of a 32-bit code.
        var number = unchecked((int)code);
        return _known.GetOrAdd(number, Look);
    }

    private string Look(int number)
    {
        var message = LibraryText(number);
        if (message.Length > 0) return message;

        // A Windows error code, or the same code as an HRESULT (0x8007nnnn).
        var win32 = number is > 0 and <= 0xFFFF ? number
            : (number & unchecked((int)0xFFFF0000)) == unchecked((int)0x80070000) ? number & 0xFFFF
            : 0;
        if (win32 == 0) return "";
        message = new Win32Exception(win32).Message.Trim();
        return message.StartsWith("Unknown error", StringComparison.OrdinalIgnoreCase) ? "" : message;
    }

    private string LibraryText(int number)
    {
        try
        {
            var message = _libraryText(number.ToString(CultureInfo.InvariantCulture))?.Trim() ?? "";
            // The texts that the library gives when it does not know the code.
            return message.StartsWith("Unknown Error (", StringComparison.OrdinalIgnoreCase)
                || message.StartsWith("Script execution failed with error code ", StringComparison.OrdinalIgnoreCase) ? "" : message;
        }
        catch (Exception)
        {
            // A console library that fails leaves the Windows text.
            return "";
        }
    }

    private static string? ConsoleText(string code)
    {
        if (ConsoleMethod.Value is not { } method) return null;
        lock (ConsoleGate) return method.Invoke(null, [code, "en-US"]) as string;
    }

    private static MethodInfo? FindConsoleMethod(string? adminUiPath)
    {
        if (string.IsNullOrWhiteSpace(adminUiPath)) return null;
        try
        {
            var library = Path.GetFullPath(Path.Combine(adminUiPath, "..", "SrsResources.dll"));
            if (!File.Exists(library)) return null;
            return Assembly.LoadFrom(library).GetType("SrsResources.Localization")?
                .GetMethod("GetErrorMessage", BindingFlags.Public | BindingFlags.Static, [typeof(string), typeof(string)]);
        }
        catch (Exception)
        {
            // An unreadable or incompatible library counts as no console.
            return null;
        }
    }
}
