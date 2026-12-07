<#
.SYNOPSIS
    Stops a lab test run whose test assembly is older than the sources that it tests.

.DESCRIPTION
    The lab runs use the test output that was built on the development computer and copied with the repository files. A source file that changed after that
    build is not in the assembly, so a test would read the old code or the old texts and give a false pass or a false failure. Assert-FreshBuild compares the write
    time of the test assembly with the write time of every source file of the product and of the tests, and throws when a source file is newer.

    The copy keeps the write times (robocopy and the zip of the run do). The check runs on the lab client, on the files that the run reads.

.PARAMETER Root
    The folder with the repository files and the built test output.
.PARAMETER Assembly
    The test assembly. Default: the Release build of the engine tests below the root.
#>
function Assert-FreshBuild {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Root,
        [string]$Assembly = (Join-Path $Root 'tests\ApplicationPackagerEngine.Tests\bin\Release\net10.0-windows\ApplicationPackagerEngine.Tests.dll')
    )
    if (-not (Test-Path -LiteralPath $Assembly)) { throw "No test assembly at $Assembly" }
    $built = (Get-Item -LiteralPath $Assembly).LastWriteTimeUtc
    $sources = foreach ($folder in 'src', 'tests') {
        $path = Join-Path $Root $folder
        if (Test-Path -LiteralPath $path) {
            Get-ChildItem -LiteralPath $path -Recurse -File -Include *.cs, *.xaml, *.json, *.ps1, *.resx, *.cmpivot, *.csproj, *.props, *.targets -ErrorAction SilentlyContinue |
                Where-Object { $_.FullName -notmatch '\\(obj|bin)\\' }
        }
    }
    $newer = @($sources | Where-Object { $_.LastWriteTimeUtc -gt $built.AddSeconds(2) } | Sort-Object LastWriteTimeUtc -Descending)
    if ($newer.Count -gt 0) {
        $names = ($newer | Select-Object -First 5 | ForEach-Object { $_.FullName.Substring($Root.TrimEnd('\').Length + 1) }) -join ', '
        throw ("The test assembly is older than $($newer.Count) source file(s): $names. Build it again on the development computer " +
            "(dotnet build -c Release) and copy it, then start the run again.")
    }
}
