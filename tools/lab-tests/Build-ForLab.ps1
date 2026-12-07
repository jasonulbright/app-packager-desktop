<#
.SYNOPSIS
    Builds the test assembly on the development computer and records the hashes of the inputs and of the built files in build-manifest.json.

.DESCRIPTION
    Run it on the development computer (it builds only; it runs no test). It hashes every input file, runs dotnet build -c Release for the engine tests, hashes the inputs again
    and stops when one changed during the build, then hashes the built assemblies and writes build-manifest.json in the root. Copy the root folder to the lab with the manifest.
    Assert-FreshBuild.ps1 reads the manifest on the lab (Run-LabSuite.ps1) or on the development computer before the copy (Run-InSession.ps1), and stops a run when a file
    differs from the build.

.PARAMETER Root
    The repository folder. Default: the repository of this script.
.PARAMETER Project
    The test project. Default: tests\ApplicationPackagerEngine.Tests\ApplicationPackagerEngine.Tests.csproj below the root.
#>
param(
    [string]$Root = (Split-Path $PSScriptRoot -Parent | Split-Path -Parent),
    [string]$Project,
    [string]$DotNet = 'dotnet'
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Assert-FreshBuild.ps1')
$Root = (Resolve-Path -LiteralPath $Root).ProviderPath
if (-not $Project) { $Project = Join-Path $Root 'tests\ApplicationPackagerEngine.Tests\ApplicationPackagerEngine.Tests.csproj' }
$before = New-BuildManifest $Root
& $DotNet build $Project -c Release --nologo -v q
if ($LASTEXITCODE -ne 0) { throw "The build failed (exit code $LASTEXITCODE). No manifest is written." }
$after = New-BuildManifest $Root -WithOutput
$changed = @(Compare-HashTables $before.Inputs $after.Inputs)
if ($changed.Count -gt 0) { throw "A file changed while the build ran: $(($changed | Select-Object -First 5) -join ', '). Build again." }
# The commit and the tree of the files that were built: the lab result names them (Write-LabRunInfo), so a result is tied to the files that it tested.
$after.Repository = Get-RepositoryState $Root
$file = Join-Path $Root 'build-manifest.json'
Set-Content -LiteralPath $file -Value ($after | ConvertTo-Json -Depth 4) -Encoding UTF8
"build-manifest.json: $($after.Inputs.Count) input file(s), $($after.Outputs.Count) built file(s)"
