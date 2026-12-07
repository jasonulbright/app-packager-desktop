<#
.SYNOPSIS
    Stops a lab test run whose build does not match the files that the run reads. The check compares the content of the files with the hashes that the build step recorded.

.DESCRIPTION
    The lab runs use the test output that was built on the development computer and copied with the repository files. A file that changed after that build is not in
    the assembly, so a test would read the old code or the old texts and give a false pass or a false failure.

    Write times are no proof: git checkout, rebase and stash pop set new times on files that did not change (a false stale), and a copy that keeps an old time can hold new
    content (a false fresh). So the build step (Build-ForLab.ps1) records the SHA-256 hash of every input file and of every built assembly in build-manifest.json, and
    Assert-FreshBuild computes the hashes again on the files that the run reads. A file that is new, missing or different stops the run, and the message names it.

    The input files are: everything below src, tests, docs, installer and licenses (without obj, bin and the folders of tools), the scripts and the texts below tools, and the files in
    the root of the repository that change the build or that a test reads (Directory.Build.props, Directory.Packages.props, global.json, nuget.config, *.sln, *.slnx, README.md, CHANGELOG.md, THIRD-PARTY-NOTICES.md,
    .editorconfig, .gitignore, .gitattributes), and the workflow files below .github (ReleaseCiGateTests reads them). The folder .git is no input: it holds the history, which a copy of the
    files cannot carry, and the test that needs it is skipped with that reason (RequiresGitHistoryFactAttribute).
    The built files are the .dll files below the Release folders of src and tests.

    Get-BuildInputFiles, Get-BuildOutputFiles, New-BuildManifest and Assert-FreshBuild work on a folder, so a test can run them on a temporary tree.
#>

$script:BuildManifestName = 'build-manifest.json'
$script:BuildSkipFolders = '(^|/)(obj|bin|\.git|\.vs|\.claude|TestResults|node_modules)(/|$)'
$script:BuildRootFiles = @('Directory.Build.props', 'Directory.Build.targets', 'Directory.Packages.props', 'global.json', 'nuget.config', 'NuGet.Config', 'README.md', 'CHANGELOG.md', 'THIRD-PARTY-NOTICES.md', '.editorconfig', '.gitignore', '.gitattributes')

function Get-RelativeBuildPath([string]$Root, [string]$Path) {
    $Path.Substring($Root.TrimEnd('\').Length + 1).Replace('\', '/')
}

# The input files of the build and of the tests, as full paths.
function Get-BuildInputFiles([string]$Root) {
    $found = New-Object System.Collections.Generic.List[string]
    foreach ($folder in 'src', 'tests', 'docs', '.github', 'installer', 'licenses') {
        $path = Join-Path $Root $folder
        if (-not (Test-Path -LiteralPath $path)) { continue }
        foreach ($f in Get-ChildItem -LiteralPath $path -Recurse -File -Force -ErrorAction SilentlyContinue) {
            if ((Get-RelativeBuildPath $Root $f.FullName) -notmatch $script:BuildSkipFolders) { $found.Add($f.FullName) }
        }
    }
    $tools = Join-Path $Root 'tools'
    if (Test-Path -LiteralPath $tools) {
        foreach ($f in Get-ChildItem -LiteralPath $tools -Recurse -File -Force -Include *.ps1, *.psm1, *.psd1, *.md, *.json, *.cs, *.csproj -ErrorAction SilentlyContinue) {
            if ((Get-RelativeBuildPath $Root $f.FullName) -notmatch $script:BuildSkipFolders) { $found.Add($f.FullName) }
        }
    }
    foreach ($f in Get-ChildItem -LiteralPath $Root -File -Force -ErrorAction SilentlyContinue) {
        if ($script:BuildRootFiles -contains $f.Name -or $f.Extension -in '.sln', '.slnx') { $found.Add($f.FullName) }
    }
    $found
}

# The built assemblies: the .dll files below a Release folder of src and tests.
function Get-BuildOutputFiles([string]$Root) {
    foreach ($folder in 'src', 'tests') {
        $path = Join-Path $Root $folder
        if (-not (Test-Path -LiteralPath $path)) { continue }
        Get-ChildItem -LiteralPath $path -Recurse -File -Filter *.dll -Force -ErrorAction SilentlyContinue |
            Where-Object { $_.FullName -match '\\bin\\Release\\' -and $_.FullName -notmatch '\\obj\\' } | ForEach-Object { $_.FullName }
    }
}

function Get-FileHashTable([string]$Root, $Files) {
    $table = [ordered]@{}
    foreach ($f in ($Files | Sort-Object)) { $table[(Get-RelativeBuildPath $Root $f)] = (Get-FileHash -LiteralPath $f -Algorithm SHA256).Hash }
    $table
}

# The hashes of the inputs (and, with -WithOutput, of the built assemblies) of a folder, as a manifest object.
function New-BuildManifest([string]$Root, [switch]$WithOutput) {
    $manifest = [ordered]@{ Version = 1; Inputs = Get-FileHashTable $Root (Get-BuildInputFiles $Root) }
    if ($WithOutput) { $manifest.Outputs = Get-FileHashTable $Root (Get-BuildOutputFiles $Root) }
    $manifest
}

# The names that differ between two tables of hashes: changed, new in the folder, missing from the folder.
function Compare-HashTables($Recorded, $Current) {
    $diff = New-Object System.Collections.Generic.List[string]
    $recordedNames = @($Recorded.Keys)
    foreach ($name in $recordedNames) {
        if (-not $Current.Contains($name)) { $diff.Add("$name (missing)") }
        elseif ($Current[$name] -ne $Recorded[$name]) { $diff.Add("$name (changed)") }
    }
    foreach ($name in @($Current.Keys)) { if ($recordedNames -notcontains $name) { $diff.Add("$name (new)") } }
    $diff
}

function ConvertTo-HashTable($Object) {
    $table = [ordered]@{}
    if ($Object) { foreach ($p in $Object.PSObject.Properties) { $table[$p.Name] = [string]$p.Value } }
    $table
}

function Assert-FreshBuild {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Root,
        # Kept for the callers that name the test assembly: it must be one of the recorded outputs.
        [string]$Assembly
    )
    $Root = (Resolve-Path -LiteralPath $Root).ProviderPath
    $file = Join-Path $Root $script:BuildManifestName
    if (-not (Test-Path -LiteralPath $file)) {
        throw "No $script:BuildManifestName in $Root. The build was not made with tools\lab-tests\Build-ForLab.ps1. Run that script on the development computer, copy the folder and start the run again."
    }
    $manifest = Get-Content -LiteralPath $file -Raw | ConvertFrom-Json
    $inputs = Compare-HashTables (ConvertTo-HashTable $manifest.Inputs) (Get-FileHashTable $Root (Get-BuildInputFiles $Root))
    $outputs = Compare-HashTables (ConvertTo-HashTable $manifest.Outputs) (Get-FileHashTable $Root (Get-BuildOutputFiles $Root))
    if ($Assembly) {
        $rel = Get-RelativeBuildPath $Root (Resolve-Path -LiteralPath $Assembly).ProviderPath
        if (-not (ConvertTo-HashTable $manifest.Outputs).Contains($rel)) { throw "The test assembly $rel is not an output that the build recorded." }
    }
    if ($inputs.Count -gt 0 -or $outputs.Count -gt 0) {
        $names = (@($inputs) + @($outputs) | Select-Object -First 6) -join ', '
        throw ("The files of the run differ from the build: $(@($inputs).Count) input file(s) and $(@($outputs).Count) built file(s): $names. " +
            "Build again on the development computer (tools\lab-tests\Build-ForLab.ps1), copy the folder and start the run again.")
    }
}
