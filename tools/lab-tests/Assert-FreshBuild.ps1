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

# The commit that the folder is on, the id of the tree of its files, and whether the files differ from the commit. The tree id is the id that git gives to the folder as it stands (a temporary index,
# the repository index is not touched, ignored files and the manifest are left out), so after the commit of these files the id equals the id of the tree of that commit. A folder with no history
# (a copy on a lab machine) or a computer with no git gives empty values.
function Get-RepositoryState([string]$Root) {
    $state = [ordered]@{ CommitId = ''; TreeId = ''; Dirty = $null }
    # git writes notes to stderr (for example about ignored paths); with Stop a native error would end the function.
    $ErrorActionPreference = 'Continue'
    if (-not (Get-Command git -ErrorAction SilentlyContinue) -or -not (Test-Path -LiteralPath (Join-Path $Root '.git'))) { return $state }
    $commit = @(& git -C $Root rev-parse HEAD 2>$null)
    if ($LASTEXITCODE -ne 0 -or $commit.Count -ne 1) { return $state }
    $state.CommitId = "$($commit[0])".Trim()
    $index = Join-Path ([IO.Path]::GetTempPath()) ('apd-index-' + [guid]::NewGuid().ToString('N'))
    $old = $env:GIT_INDEX_FILE
    try {
        $env:GIT_INDEX_FILE = $index
        $null = & git -C $Root add -A -- . 2>$null
        $null = & git -C $Root rm --cached -q --ignore-unmatch -- $script:BuildManifestName 2>$null
        $tree = @(& git -C $Root write-tree 2>$null)
        if ($LASTEXITCODE -eq 0 -and $tree.Count -eq 1) { $state.TreeId = "$($tree[0])".Trim() }
    }
    finally {
        if ($null -eq $old) { Remove-Item Env:\GIT_INDEX_FILE -ErrorAction SilentlyContinue } else { $env:GIT_INDEX_FILE = $old }
        Remove-Item -LiteralPath $index -Force -ErrorAction SilentlyContinue
    }
    $head = @(& git -C $Root rev-parse 'HEAD^{tree}' 2>$null)
    $state.Dirty = ($state.TreeId -ne "$($head[0])".Trim())
    $state
}

# Writes run-info.json next to the TRX files of a lab run: the commit and tree of the files that were built, the hash of the build manifest that the run checked, the computer, and the tests of the
# fixture class that builds a small git repository (the git fixtures) with their outcome. With git on the computer each of them must have passed: a skipped or missing fixture is a failure, so a reader
# of the result sees that they ran. Returns the info object (Failures lists what is wrong).
function Write-LabRunInfo {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Root,
        [Parameter(Mandatory)][string]$Results,
        [string]$FixtureClass = 'ApplicationPackagerEngine.Tests.GuideImages.GuideImageStalenessTests',
        # The one test of that class that reads the history of the real repository: skipped where the folder has no .git.
        [string]$HistoryTest = 'TheStaleImagesOfTheRepositoryAreReported',
        [switch]$RequireGitFixtures,
        # Whether the program git is on this computer (a test names it to prove each case).
        [bool]$GitProgram = [bool](Get-Command git -ErrorAction SilentlyContinue),
        # Whether the program pwsh is on this computer (the git fixtures run the stale-image script with it).
        [bool]$PowerShell7 = [bool](Get-Command pwsh -ErrorAction SilentlyContinue),
        [string]$Name = 'run-info.json'
    )
    $manifestFile = Join-Path $Root $script:BuildManifestName
    $manifest = if (Test-Path -LiteralPath $manifestFile) { Get-Content -LiteralPath $manifestFile -Raw | ConvertFrom-Json } else { $null }
    $repository = if ($manifest -and $manifest.Repository) { $manifest.Repository } else { [pscustomobject]@{ CommitId = ''; TreeId = ''; Dirty = $null } }
    $fixtures = New-Object System.Collections.Generic.List[object]
    foreach ($trx in @(Get-ChildItem -LiteralPath $Results -Filter '*.trx' -File -Recurse -ErrorAction SilentlyContinue)) {
        [xml]$x = Get-Content -LiteralPath $trx.FullName -Raw
        $defs = @{}
        foreach ($u in @($x.TestRun.TestDefinitions.UnitTest | Where-Object { $_ })) { $defs[[string]$u.id] = [pscustomobject]@{ Class = [string]$u.TestMethod.className; Method = [string]$u.TestMethod.name } }
        foreach ($r in @($x.TestRun.Results.UnitTestResult | Where-Object { $_ })) {
            $d = $defs[[string]$r.testId]
            if ($d -and $d.Class -eq $FixtureClass -and $d.Method -ne $HistoryTest) { $fixtures.Add([pscustomobject]@{ Name = $d.Method; Outcome = [string]$r.outcome }) }
        }
    }
    # A group that ran again (an incomplete group runs in halves) can list a test twice: the test counts as passed when one of its results passed.
    $unique = @($fixtures | Group-Object Name | ForEach-Object { [pscustomobject]@{ Name = $_.Name; Outcome = $(if (@($_.Group | Where-Object { $_.Outcome -eq 'Passed' }).Count -gt 0) { 'Passed' } else { $_.Group[0].Outcome }) } })
    $fixtures = New-Object System.Collections.Generic.List[object]
    foreach ($u in $unique) { $fixtures.Add($u) }
    $failures = New-Object System.Collections.Generic.List[string]
    if ($RequireGitFixtures -and $GitProgram) {
        if ($fixtures.Count -eq 0) { $failures.Add('No git fixture is in the result, and git is on this computer.') }
        foreach ($f in $fixtures) {
            if ($f.Outcome -eq 'Passed') { continue }
            # A fixture that was skipped (NotExecuted) names the program that it needs and that this computer lacks.
            $why = if ($f.Outcome -eq 'NotExecuted' -and -not $PowerShell7) { ' The program pwsh (PowerShell 7) is not on this computer.' } else { '' }
            $failures.Add("The git fixture $($f.Name) did not pass: $($f.Outcome).$why")
        }
    }
    $info = [ordered]@{
        Computer = $env:COMPUTERNAME
        Written = (Get-Date -Format s)
        CommitId = [string]$repository.CommitId
        TreeId = [string]$repository.TreeId
        Dirty = $repository.Dirty
        ManifestSha256 = $(if (Test-Path -LiteralPath $manifestFile) { (Get-FileHash -LiteralPath $manifestFile -Algorithm SHA256).Hash } else { '' })
        GitProgram = $GitProgram
        GitFixtures = @($fixtures | Sort-Object Name)
        GitFixturesPassed = @($fixtures | Where-Object { $_.Outcome -eq 'Passed' }).Count
        Failures = @($failures)
    }
    [System.IO.File]::WriteAllText((Join-Path $Results $Name), (($info | ConvertTo-Json -Depth 5) -replace "`r`n", "`n") + "`n", (New-Object System.Text.UTF8Encoding $false))
    [pscustomobject]$info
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
