namespace ApplicationPackagerEngine.Services;

/// <summary>
/// Finds the framework packages that a staged MSIX needs and that the content folder does not supply.
/// Add-AppxProvisionedPackage can report success while such a package is missing, and the application then does not run.
/// </summary>
public static class MsixDependencyGuard
{
    /// <summary>
    /// The framework packages that Windows carries, so a package may need them without shipping them. A name that holds
    /// ".CBS" is a framework package that is part of the operating system.
    /// </summary>
    private static readonly string[] WindowsFrameworks =
    [
        "Microsoft.VCLibs.140.00",
        "Microsoft.VCLibs.140.00.UWPDesktop",
        "Microsoft.UI.Xaml.2.8",
        "Microsoft.NET.Native.Framework.2.2",
        "Microsoft.NET.Native.Runtime.2.2"
    ];

    public static bool ShipsWithWindows(string name) =>
        WindowsFrameworks.Contains(name, StringComparer.OrdinalIgnoreCase)
        || (name + ".").Contains(".CBS.", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Compares the required PackageDependency entries of the package with the packages under Dependencies in
    /// <paramref name="contentPath"/>. For a bundle, the application packages of the definition architecture and of each
    /// architecture with a dependency folder are read. A dependency that is staged too old, or that is neither staged nor
    /// part of Windows, throws when <paramref name="refuse"/> is set and is otherwise reported as a warning, because a site
    /// can deploy a framework package on its own.
    /// </summary>
    public static void Check(string packagePath, string contentPath, string? architecture, Action<string>? onProgress, bool refuse = true)
    {
        var reader = new MsixPackageReader();
        var folder = Path.Combine(contentPath, MsixExtras.DependenciesFolder);
        var folders = Directory.Exists(folder)
            ? Directory.GetDirectories(folder).Select(d => Path.GetFileName(d)).ToList()
            : [];
        bool Wanted(string a) => string.IsNullOrWhiteSpace(architecture)
            || a.Equals("neutral", StringComparison.OrdinalIgnoreCase)
            || a.Equals(architecture, StringComparison.OrdinalIgnoreCase)
            || folders.Contains(a, StringComparer.OrdinalIgnoreCase);

        var packages = reader.ReadDependencies(packagePath, Wanted,
            name => onProgress?.Invoke($"The bundle does not hold {name}; its dependencies are not checked."));
        if (packages.All(p => p.Dependencies.All(d => d.Optional))) return;

        var staged = Directory.Exists(folder)
            ? Directory.GetFiles(folder, "*", SearchOption.AllDirectories)
                .Where(f => Path.GetExtension(f).ToLowerInvariant() is ".appx" or ".msix")
                .Select(reader.ReadIdentity).ToList()
            : [];

        var problems = new List<string>();
        // A bundle can hold several packages of one architecture that name the same dependency.
        var said = new HashSet<string>(StringComparer.Ordinal);
        void Say(string line) { if (said.Add(line)) onProgress?.Invoke(line); }
        foreach (var package in packages)
        {
            foreach (var needed in package.Dependencies.Where(d => !d.Optional))
            {
                var minimum = Version.TryParse(needed.MinVersion, out var m) ? m : new Version(0, 0);
                var same = staged.Where(s => s.Name.Equals(needed.Name, StringComparison.OrdinalIgnoreCase)
                        && (needed.Publisher.Length == 0 || s.Publisher.Length == 0 || s.Publisher.Equals(needed.Publisher, StringComparison.Ordinal))
                        && (Neutral(package.Architecture) || Neutral(s.ProcessorArchitecture)
                            || s.ProcessorArchitecture.Equals(package.Architecture, StringComparison.OrdinalIgnoreCase)))
                    .ToList();
                var what = $"{needed.Name} {needed.MinVersion} ({package.Architecture})";
                var enough = same.FirstOrDefault(s => Version.TryParse(s.Version, out var v) && v >= minimum);
                if (enough is not null)
                    Say($"MSIX dependency staged       : {needed.Name} {enough.Version} ({enough.ProcessorArchitecture}), needs {needed.MinVersion}");
                else if (same.Count > 0)
                    problems.Add($"{what}: the content folder has only version {string.Join(", ", same.Select(s => s.Version))}");
                else if (ShipsWithWindows(needed.Name))
                    Say($"MSIX dependency of Windows   : {what} is not in the content folder; the device must have it.");
                else
                    problems.Add($"{what}: not in the content folder");
            }
        }
        if (problems.Count == 0) return;
        var finding = $"{Path.GetFileName(packagePath)} needs framework packages that the stage does not supply. {string.Join(". ", problems.Distinct())}.";
        if (refuse)
            throw new InvalidOperationException($"{finding} Add the packages to the definition as a DependencyArchive extra file.");
        onProgress?.Invoke($"WARNING: {finding} The stage goes on. Deploy these packages to the devices before this application, " +
            "or add them to the definition as a DependencyArchive extra file.");
    }

    private static bool Neutral(string architecture) =>
        architecture.Length == 0 || architecture.Equals("neutral", StringComparison.OrdinalIgnoreCase);
}
