namespace ApplicationPackagerEngine.Services;

/// <summary>
/// Full paths of the Windows programs the engine starts. A start by bare name searches the application
/// folder and the current folder before System32, so a planted file of the same name would run in its place.
/// </summary>
public static class SystemPrograms
{
    /// <summary>A program in the System32 folder.</summary>
    public static string System32(string fileName) => Path.Combine(Environment.SystemDirectory, fileName);

    /// <summary>Windows PowerShell 5.1.</summary>
    public static string WindowsPowerShell => Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");

    public static string Curl => System32("curl.exe");

    public static string Robocopy => System32("robocopy.exe");

    public static string Cmd => System32("cmd.exe");

    /// <summary>File Explorer, which lives in the Windows folder and not in System32.</summary>
    public static string Explorer => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
}
