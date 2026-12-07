<#
.SYNOPSIS
    Reads PowerShell scripts as syntax trees and lists each command that starts a process, opens a remote session, runs tests, installs, or writes the machine settings with no call of
    the lab guard (LabGuard.ps1) before it. It reads the files only: it runs no script and no command of them.

.DESCRIPTION
    A command is risky when it is one of: Start-Process, Start-Service, Stop-Service, Set-Service, Restart-Computer, Stop-Computer, Add-WindowsCapability, Add-WindowsFeature,
    Install-WindowsFeature, New-PSSession, Enter-PSSession, msiexec, reg, reg.exe; Invoke-Command with -ComputerName; a Set-, New- or Remove- Item or ItemProperty on a HKLM path; a
    call (&) of vstest, of dotnet with the verb test, of a program (a string or an expression that names an .exe, .bat, .cmd or .com file, or any expression that is no script path), or of
    a variable, whatever its name ($Exe, $Cli, $exe, $cmd, $program). A call of a variable is no risk only when the variable holds a script block: each assignment of it in the function (or the
    script) gives a script block, or it is a parameter of the type [scriptblock]. A call of a script of the repository by a path that ends in .ps1 is no risk, and a call of the program dotnet
    with a verb other than test (a build) is none.
    A call of Start-Apd or of another guarded function is not risky: the function holds the guard, and -MustGuard names the functions that must.

    A forbidden command is listed in each case and is never guarded: Start-Job, Wait-Job, Get-Credential, Read-Host, and any command with the parameter -AsSecureString or -Prompt. A lab run
    starts a process in a job object (ProcessJob.ps1) and never asks anybody for a text or a secret.

    A guard is a call of Assert-LabMachine or Assert-LabTarget. It counts for a risky command when it stands before the command in the same function (or, for a command that is
    not in a function, in the same script), outside every if, loop, switch and try with a catch (a guard that may not run is no guard). A guard that stands at script level before the
    definition of a function also counts for the commands of that function.

    The output is one JSON array: { File, Function, Command, Line, Guarded }. A function of -MustGuard that holds no guard gives one entry with Command '(function)' and
    Guarded false. The script exits with 0 in each case; the caller decides.

.PARAMETER Path
    The script files.
.PARAMETER MustGuard
    Names of functions that must hold a guard call whatever they hold (a function that starts the app or changes the profile of the user).
#>
param(
    [Parameter(Mandatory)][string[]]$Path,
    [string[]]$MustGuard = @()
)
$ErrorActionPreference = 'Stop'
$language = 'System.Management.Automation.Language'
$riskyNames = 'Start-Process', 'Start-Service', 'Stop-Service', 'Set-Service', 'Restart-Computer', 'Stop-Computer', 'Add-WindowsCapability', 'Add-WindowsFeature', 'Install-WindowsFeature',
    'New-PSSession', 'Enter-PSSession', 'msiexec', 'msiexec.exe', 'reg', 'reg.exe'
$guardNames = 'Assert-LabMachine', 'Assert-LabTarget'
# Commands that no guard makes safe: a job (the standing rule of the lab runs is a process in a job object, ProcessJob.ps1) and a prompt (a script of a lab run asks nobody).
$forbiddenNames = 'Start-Job', 'Wait-Job', 'Get-Credential', 'Read-Host'
# A parameter that makes any command a prompt for a secret or a text.
$forbiddenParameters = 'AsSecureString', 'Prompt'

function Get-Enclosing($Ast, [type]$Type) {
    $p = $Ast.Parent
    while ($p -and -not ($p -is $Type)) { $p = $p.Parent }
    $p
}

# True when the node is inside the other node (the same node counts).
function Test-Inside($Node, $Outer) {
    $p = $Node
    while ($p) { if ([object]::ReferenceEquals($p, $Outer)) { return $true }; $p = $p.Parent }
    $false
}

# True when the guard call runs whenever the risky command runs: each if, loop, switch and try with a catch that holds the guard (up to the function or the script) holds the command too.
# A guard in an if block guards a command in the same block, and no command outside it.
function Test-Unconditional($Guard, $Scope, $Command) {
    $p = $Guard.Parent
    while ($p -and -not [object]::ReferenceEquals($p, $Scope)) {
        $branching = $p -is [type]"$language.IfStatementAst" -or $p -is [type]"$language.WhileStatementAst" -or $p -is [type]"$language.DoWhileStatementAst" -or $p -is [type]"$language.DoUntilStatementAst" -or
            $p -is [type]"$language.ForStatementAst" -or $p -is [type]"$language.ForEachStatementAst" -or $p -is [type]"$language.SwitchStatementAst" -or
            ($p -is [type]"$language.TryStatementAst" -and $p.CatchClauses.Count -gt 0)
        if ($branching -and ($null -eq $Command -or -not (Test-Inside $Command $p))) { return $false }
        $p = $p.Parent
    }
    $true
}

# True when a call (&) of this variable runs a script block and no program: every assignment of the variable in the file gives a script block, or the variable is a parameter of the type
# [scriptblock]. A variable that is assigned anything else (a path, a string, the result of a command) or that is not assigned in the file can name a program.
function Test-ScriptBlockVariable($Ast, [string]$VariableName, $Scope) {
    # The variable of the function that holds the call; when that function has no such variable, the variable of the whole script.
    $assignments = @(); $parameters = @()
    foreach ($where in @($Scope, $Ast)) {
        if (-not $where) { continue }
        $assignments = @($where.FindAll({ param($n) $n -is [System.Management.Automation.Language.AssignmentStatementAst] -and $n.Left -is [System.Management.Automation.Language.VariableExpressionAst] -and $n.Left.VariablePath.UserPath -eq $VariableName }, $true))
        $parameters = @($where.FindAll({ param($n) $n -is [System.Management.Automation.Language.ParameterAst] -and $n.Name.VariablePath.UserPath -eq $VariableName }, $true))
        if (($assignments.Count + $parameters.Count) -gt 0) { break }
    }
    # A [scriptblock] cast or parameter type.
    foreach ($p in $parameters) {
        if (@($p.Attributes | Where-Object { $_ -is [System.Management.Automation.Language.TypeConstraintAst] -and $_.TypeName.Name -in 'scriptblock', 'System.Management.Automation.ScriptBlock' }).Count -eq 0) { return $false }
    }
    foreach ($a in $assignments) {
        $right = $a.Right
        if ($right -is [System.Management.Automation.Language.CommandExpressionAst]) { $right = $right.Expression }
        $isBlock = $right -is [System.Management.Automation.Language.ScriptBlockExpressionAst] -or
            ($right -is [System.Management.Automation.Language.ConvertExpressionAst] -and $right.StaticType -eq [scriptblock])
        if (-not $isBlock) { return $false }
    }
    ($assignments.Count + $parameters.Count) -gt 0
}

$result = New-Object System.Collections.Generic.List[object]
foreach ($file in $Path) {
    $tokens = $null; $errors = $null
    $ast = [System.Management.Automation.Language.Parser]::ParseFile($file, [ref]$tokens, [ref]$errors)
    if ($errors.Count -gt 0) { throw "$file does not parse: $($errors[0].Message)" }
    $commands = @($ast.FindAll({ param($n) $n -is [System.Management.Automation.Language.CommandAst] }, $true))
    $guards = @($commands | Where-Object { $guardNames -contains $_.GetCommandName() })
    foreach ($c in $commands) {
        $name = $c.GetCommandName()
        $risky = $false
        $forbidden = $false
        $first = if ($c.CommandElements.Count -gt 0) { $c.CommandElements[0] } else { $null }
        if ($forbiddenNames -contains $name) { $forbidden = $true }
        elseif (@($c.CommandElements | Where-Object { $_ -is [System.Management.Automation.Language.CommandParameterAst] -and $forbiddenParameters -contains $_.ParameterName }).Count -gt 0) { $forbidden = $true }
        if ($forbidden) {
            # No guard changes this finding: the entry is never guarded.
            $function = Get-Enclosing $c ([System.Management.Automation.Language.FunctionDefinitionAst])
            $result.Add([pscustomobject]@{ File = $file; Function = $(if ($function) { $function.Name } else { '' }); Command = $(if ($forbiddenNames -contains $name) { $name } else { 'prompt' }); Line = $c.Extent.StartLineNumber; Guarded = $false })
            continue
        }
        if ($name -and $c.InvocationOperator -ne [System.Management.Automation.Language.TokenKind]::Ampersand) {
            if ($riskyNames -contains $name) { $risky = $true }
            elseif ($name -eq 'Invoke-Command' -and @($c.CommandElements | Where-Object { $_ -is [System.Management.Automation.Language.CommandParameterAst] -and $_.ParameterName -eq 'ComputerName' }).Count -gt 0) { $risky = $true }
            elseif ($name -match '^(Set|New|Remove)-(Item|ItemProperty)$' -and $c.Extent.Text -match 'HKLM|HKEY_LOCAL_MACHINE') { $risky = $true }
        }
        elseif ($c.InvocationOperator -eq [System.Management.Automation.Language.TokenKind]::Ampersand) {
            # A call of a program, whatever the variable is named ($Exe, $Cli, $exe, $cmd, $program), or a path in a string or an expression: the target of the call must be a script block, or the call
            # needs the guard. The test host (vstest, or dotnet with the verb test) is risky too; a dotnet build is no test.
            if ($first -is [System.Management.Automation.Language.ScriptBlockExpressionAst]) { }
            elseif ($c.Extent.Text -match '\bvstest\b' -or $c.Extent.Text -match '^&\s+\$DotNet\s+test\b') { $risky = $true }
            elseif ($c.Extent.Text -match '^&\s+\$DotNet\b') { }
            elseif ($first -is [System.Management.Automation.Language.VariableExpressionAst]) {
                if (-not (Test-ScriptBlockVariable $ast $first.VariablePath.UserPath (Get-Enclosing $c ([System.Management.Automation.Language.FunctionDefinitionAst])))) { $risky = $true }
            }
            elseif ($first -is [System.Management.Automation.Language.StringConstantExpressionAst]) {
                if ($riskyNames -contains $name -or $name -match '(?i)\.(exe|bat|cmd|com)$') { $risky = $true }
            }
            # A script of this repository that a path names (Join-Path ... 'x.ps1', ".\x-$Name.ps1") is a script and no program.
            elseif (($first -is [System.Management.Automation.Language.ExpandableStringExpressionAst] -or $first -is [System.Management.Automation.Language.ParenExpressionAst]) -and $first.Extent.Text -match '(?i)\.ps1[''"]?\)?$') { }
            elseif ($first -is [System.Management.Automation.Language.ExpandableStringExpressionAst] -or $first -is [System.Management.Automation.Language.ParenExpressionAst] -or
                $first -is [System.Management.Automation.Language.MemberExpressionAst] -or $first -is [System.Management.Automation.Language.IndexExpressionAst]) { $risky = $true }
        }
        if (-not $risky) { continue }
        $function = Get-Enclosing $c ([System.Management.Automation.Language.FunctionDefinitionAst])
        $scope = if ($function) { $function } else { $ast }
        $guarded = $false
        foreach ($g in $guards) {
            if ($g.Extent.StartOffset -ge $c.Extent.StartOffset) { continue }
            $guardFunction = Get-Enclosing $g ([System.Management.Automation.Language.FunctionDefinitionAst])
            if ($function -and [object]::ReferenceEquals($guardFunction, $function) -and (Test-Unconditional $g $function $c)) { $guarded = $true; break }
            if (-not $function -and -not $guardFunction -and (Test-Unconditional $g $ast $c)) { $guarded = $true; break }
            # A guard at script level before the definition of the function runs before any call of it.
            if ($function -and -not $guardFunction -and $g.Extent.StartOffset -lt $function.Extent.StartOffset -and (Test-Unconditional $g $ast $c)) { $guarded = $true; break }
        }
        $result.Add([pscustomobject]@{ File = $file; Function = $(if ($function) { $function.Name } else { '' }); Command = $(if ($name) { $name } else { 'call' }); Line = $c.Extent.StartLineNumber; Guarded = $guarded })
    }
    foreach ($must in $MustGuard) {
        $function = $ast.Find({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq $must }, $true)
        if (-not $function) { continue }
        $has = @($guards | Where-Object { [object]::ReferenceEquals((Get-Enclosing $_ ([System.Management.Automation.Language.FunctionDefinitionAst])), $function) -and (Test-Unconditional $_ $function $null) }).Count -gt 0
        $result.Add([pscustomobject]@{ File = $file; Function = $must; Command = '(function)'; Line = $function.Extent.StartLineNumber; Guarded = $has })
    }
}
ConvertTo-Json -InputObject $result.ToArray() -Compress
