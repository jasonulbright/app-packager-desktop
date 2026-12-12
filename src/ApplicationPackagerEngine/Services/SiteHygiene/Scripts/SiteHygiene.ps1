param(
    [ValidateSet('Read', 'State', 'Apply')][string]$Operation,
    [string[]]$Sets = @(),
    [ValidateRange(1, 10000000)][int]$MaxRows = 200000,
    [ValidateRange(0, 60000)][int]$PacingMs = 0,
    [string[]]$Keys = @(),
    [ValidateRange(1, 100000)][int]$MaxObjects = 2000,
    [string]$Kind = '',
    [string]$ReadScope = '',
    [string]$Target = '',
    [string]$DeleteRevisions = '',
    [string]$ExpectSite = '',
    [string]$ExpectProvider = ''
)

# Values from the caller reach WQL text only after a pattern check (IDs, model names, GUIDs,
# numbers). Names never reach WQL text: an object is found by its identifier and compared in
# PowerShell. Every value leaves the session as text in a fixed column order. A time leaves as the
# clock value the provider returns, unconverted: the provider marks values of both time bases as
# local, so a conversion here would shift some of them.

$CMPSSuppressFastNotUsedCheck = $true
$Invariant = [System.Globalization.CultureInfo]::InvariantCulture
$IdPattern = '^[A-Za-z0-9]{8}$'
$ModelPattern = '^ScopeId_[A-Za-z0-9-]+/[A-Za-z]+_[A-Za-z0-9-]+$'
$GuidPattern = '^\{?[A-Fa-f0-9]{8}-[A-Fa-f0-9]{4}-[A-Fa-f0-9]{4}-[A-Fa-f0-9]{4}-[A-Fa-f0-9]{12}\}?$'
$NumberPattern = '^[0-9]{1,10}$'
$BlockSize = 1000
$script:Queries = 0
$script:Called = $false

function Wait-Pace {
    if ($script:Called -and $PacingMs -gt 0) { Start-Sleep -Milliseconds $PacingMs }
    $script:Called = $true
}

function Invoke-Query {
    param([string]$Query)
    Wait-Pace
    $script:Queries++
    @(Invoke-CMWmiQuery -Option Fast -Query $Query -ErrorAction Stop) | Where-Object { $null -ne $_ }
}

function Get-Prop {
    param([object]$Object, [string]$Property)
    if ($null -eq $Object) { return $null }
    $found = $Object.PSObject.Properties[$Property]
    if ($null -eq $found) { return $null }
    return $found.Value
}

function ConvertTo-Text {
    param([object]$Value)
    if ($null -eq $Value) { return '' }
    if ($Value -is [datetime]) {
        return $Value.ToString('yyyy-MM-ddTHH:mm:ss', $Invariant)
    }
    if ($Value -is [bool]) { if ($Value) { return 'True' } else { return 'False' } }
    if ($Value -is [System.Array]) { return (@($Value | ForEach-Object { ConvertTo-Text $_ }) -join '|') }
    return [string]::Format($Invariant, '{0}', $Value)
}

function ConvertTo-Row {
    param([object]$Object, [string[]]$Columns)
    , [string[]]@(foreach ($c in $Columns) { ConvertTo-Text (Get-Prop $Object $c) })
}

# One set: rows in blocks, then the status line with the total the site holds.
function Write-Set {
    param([string]$Name, [string[]]$Columns, [object[]]$Rows, [int]$Total)
    $block = New-Object System.Collections.Generic.List[object]
    foreach ($r in $Rows) {
        $block.Add($r)
        if ($block.Count -ge $BlockSize) { [pscustomobject]@{ Kind = 'Rows'; Set = $Name; Rows = $block.ToArray() }; $block.Clear() }
    }
    if ($block.Count -gt 0) { [pscustomobject]@{ Kind = 'Rows'; Set = $Name; Rows = $block.ToArray() } }
    [pscustomobject]@{ Kind = 'Set'; Set = $Name; Columns = $Columns; Shown = @($Rows).Count; Total = $Total; State = $(if ($Total -gt @($Rows).Count) { 'Cut' } else { 'Read' }) }
}

function Read-Simple {
    param([string]$Name, [string]$Class, [string[]]$Columns, [string]$Where = '')
    $query = 'SELECT ' + ($Columns -join ', ') + ' FROM ' + $Class
    if ($Where) { $query += ' WHERE ' + $Where }
    $rows = New-Object System.Collections.Generic.List[object]
    $total = 0
    foreach ($o in Invoke-Query $query) {
        $total++
        if ($rows.Count -lt $MaxRows) { $rows.Add((ConvertTo-Row $o $Columns)) }
    }
    Write-Set $Name $Columns $rows.ToArray() $total
}

# A failure is reported by its kind only; the provider's error text never leaves the session.
function Get-FailureKind {
    param([System.Management.Automation.ErrorRecord]$Record)
    $e = $Record.Exception
    while ($null -ne $e.InnerException) { $e = $e.InnerException }
    $text = [string]$Record.Exception.Message
    if ($e -is [System.UnauthorizedAccessException] -or $text -match 'denied|0x80041003|0x80070005') { return 'access' }
    if ($text -match 'No object corresponds|not found|Invalid class|Invalid query|Not found') { return 'not-found' }
    if ($text -match 'Object reference not set') { return 'error' }
    if ($text -match 'cannot delete|is referenced|references it|other applications or task sequences reference|dependent|Failure deleting') { return 'referenced' }
    return 'error'
}

# The full account of a failure for the application log: the step that ran, every exception of the chain with its type and
# message, the error id and category, and the command that raised it. It holds identifiers and provider messages, never a value
# that the caller passed as a secret (the caller masks known secrets again). The provider text stays out of the window text.
$script:Step = ''
$script:Context = ''
function Get-FailureDetail {
    param([System.Management.Automation.ErrorRecord]$Record)
    $parts = New-Object System.Collections.Generic.List[string]
    if ($script:Step) { $parts.Add('Step: ' + $script:Step + '.') }
    if ($script:Context) { $parts.Add('Context: ' + $script:Context + '.') }
    $e = $Record.Exception
    $depth = 0
    while ($null -ne $e -and $depth -lt 8) {
        $m = [string]$e.Message
        if ($m.Length -gt 1500) { $m = $m.Substring(0, 1500) + '...' }
        $parts.Add(('{0}{1}: {2}' -f $(if ($depth -gt 0) { 'Inner exception: ' } else { 'Exception: ' }), $e.GetType().FullName, ($m -replace '\s+', ' ')))
        $e = $e.InnerException
        $depth++
    }
    if ($Record.FullyQualifiedErrorId) { $parts.Add('Error id: ' + [string]$Record.FullyQualifiedErrorId + '.') }
    if ($Record.CategoryInfo) { $parts.Add('Category: ' + ([string]$Record.CategoryInfo -replace '\s+', ' ') + '.') }
    if ($Record.InvocationInfo) {
        $name = [string]$Record.InvocationInfo.MyCommand
        $parts.Add(('Raised by: {0} at line {1}.' -f $name, [int]$Record.InvocationInfo.ScriptLineNumber))
    }
    $text = ($parts -join ' ')
    if ($text.Length -gt 6000) { $text = $text.Substring(0, 6000) + '...' }
    return $text
}

function Resolve-ProviderHostName {
    param([string]$Name)
    [System.Net.Dns]::GetHostEntry($Name).HostName
}

function Test-SameProviderHost {
    param([string]$Left, [string]$Right)
    $a = $Left.Trim().TrimEnd('\').TrimEnd('.')
    $b = $Right.Trim().TrimEnd('\').TrimEnd('.')
    if ($a -eq $b) { return $true }
    # A short name and a full name are one host only when DNS gives the full name for the short one: the DNS suffix of
    # this computer can complete a short name with another domain. A name that DNS does not resolve is another host.
    if ($a.Contains('.') -eq $b.Contains('.') -or ($a -split '\.')[0] -ne ($b -split '\.')[0]) { return $false }
    if ($a.Contains('.')) { $full = $a; $short = $b } else { $full = $b; $short = $a }
    try { $resolved = [string](Resolve-ProviderHostName -Name $short) } catch { return $false }
    return ($resolved.TrimEnd('.') -eq $full)
}

# The session reads its connection settings anew for each command and can reconnect between two
# commands, so a caller that names a site and provider gets nothing from a session on another one.
# A short and a full provider name are compared as the session host compares them.
function Test-SessionConnection {
    if (-not $ExpectSite) { return $true }
    $drive = (Get-Location).Drive
    if ($null -eq $drive -or ([string]$drive.Name) -ne $ExpectSite) { return $false }
    $want = $ExpectProvider.Trim().TrimEnd('\')
    if (-not $want) { $want = $env:COMPUTERNAME }
    $root = ([string]$drive.Root).Trim().TrimEnd('\')
    if (-not $root) { return $false }
    return (Test-SameProviderHost -Left $root -Right $want)
}

# ---- Per-object sets ------------------------------------------------------------------------

# Rule counts and the full-update schedule are lazy properties: one read per collection that
# has a full schedule (RefreshType 2 or 6), the only ones COL-05, COL-06 and COL-09 judge.
function Read-CollectionDetails {
    $columns = 'CollectionID', 'DirectRules', 'QueryRules', 'DaySpan', 'HourSpan', 'MinuteSpan', 'StartTime'
    $targets = @(Invoke-Query 'SELECT CollectionID, RefreshType FROM SMS_Collection' | Where-Object { ([string](Get-Prop $_ 'CollectionID')) -notlike 'SMS*' -and (Get-Prop $_ 'RefreshType') -in 2, 6 })
    $rows = New-Object System.Collections.Generic.List[object]
    $done = 0
    foreach ($t in $targets) {
        if ($done -ge $MaxObjects) { break }
        $done++
        $id = [string](Get-Prop $t 'CollectionID')
        if ($id -notmatch $IdPattern) { continue }
        Wait-Pace
        $script:Queries++
        $c = Get-CMCollection -Id $id -ErrorAction Stop
        if ($null -eq $c) { continue }
        $direct = 0; $query = 0
        foreach ($rule in @($c.CollectionRules)) {
            if ($null -eq $rule) { continue }
            $class = [string](Get-Prop $rule 'ObjectClass')
            if (-not $class) { $class = [string](Get-Prop $rule 'SmsProviderObjectPath') }
            if ($class -match 'Direct') { $direct++ } elseif ($class -match 'Query') { $query++ }
        }
        $s = @($c.RefreshSchedule)[0]
        $rows.Add([string[]]@($id, [string]$direct, [string]$query, (ConvertTo-Text (Get-Prop $s 'DaySpan')), (ConvertTo-Text (Get-Prop $s 'HourSpan')), (ConvertTo-Text (Get-Prop $s 'MinuteSpan')), (ConvertTo-Text (Get-Prop $s 'StartTime'))))
    }
    [pscustomobject]@{ Kind = 'Coverage'; Set = 'CollectionDetails'; Done = $done; Total = $targets.Count }
    Write-Set 'CollectionDetails' $columns $rows.ToArray() $rows.Count
}

# Maintenance windows are a lazy array of the collection settings: one read per collection
# that has settings.
function Get-Windows {
    param([string]$CollectionId)
    $settings = @(Invoke-CMWmiQuery -Query "SELECT * FROM SMS_CollectionSettings WHERE CollectionID = '$CollectionId'" -ErrorAction Stop) | Select-Object -First 1
    if ($null -eq $settings) { return @() }
    $settings.Get()
    @($settings.ServiceWindows) | Where-Object { $null -ne $_ }
}

$WindowColumns = 'CollectionID', 'ServiceWindowID', 'Name', 'RecurrenceType', 'StartTime', 'Duration', 'IsEnabled', 'ServiceWindowType'

function ConvertTo-WindowRow {
    param([string]$CollectionId, [object]$Window)
    , [string[]]@($CollectionId, [string](Get-Prop $Window 'ServiceWindowID'), [string](Get-Prop $Window 'Name'), (ConvertTo-Text (Get-Prop $Window 'RecurrenceType')),
        (ConvertTo-Text (Get-Prop $Window 'StartTime')), (ConvertTo-Text (Get-Prop $Window 'Duration')), (ConvertTo-Text (Get-Prop $Window 'IsEnabled')), (ConvertTo-Text (Get-Prop $Window 'ServiceWindowType')))
}

function Read-MaintenanceWindows {
    $ids = @(Invoke-Query 'SELECT CollectionID FROM SMS_CollectionSettings' | ForEach-Object { [string](Get-Prop $_ 'CollectionID') } | Where-Object { $_ -match $IdPattern } | Sort-Object -Unique)
    $rows = New-Object System.Collections.Generic.List[object]
    $done = 0
    foreach ($id in $ids) {
        if ($done -ge $MaxObjects) { break }
        $done++
        Wait-Pace
        $script:Queries++
        foreach ($w in Get-Windows $id) { $rows.Add((ConvertTo-WindowRow $id $w)) }
    }
    # The total counts collections, not windows: a cut leaves whole collections out.
    [pscustomobject]@{ Kind = 'Coverage'; Set = 'MaintenanceWindows'; Done = $done; Total = $ids.Count }
    Write-Set 'MaintenanceWindows' $WindowColumns $rows.ToArray() $rows.Count
}

function Get-AutoInstall {
    param([string]$Model)
    Wait-Pace
    $script:Queries++
    $app = Get-CMApplication -ModelName $Model -ErrorAction Stop | Select-Object -First 1
    if ($null -eq $app) { return $null }
    [xml]$xml = [string]$app.SDMPackageXML
    $nsm = New-Object System.Xml.XmlNamespaceManager($xml.NameTable)
    $nsm.AddNamespace('d', 'http://schemas.microsoft.com/SystemCenterConfigurationManager/2009/AppMgmtDigest')
    $node = $xml.SelectSingleNode('/d:AppMgmtDigest/d:Application/d:AutoInstall', $nsm)
    return ($null -ne $node -and ([string]$node.InnerText).Trim() -eq 'true')
}

# The References property of a task sequence lists every package and application its steps use. The
# reference classes (SMS_TaskSequencePackageReference_All, SMS_TaskSequenceAppReferencesInfo) leave out
# an application without content. References and Sequence are lazy properties: one read per task
# sequence.
function Get-SequenceIds {
    @(Invoke-Query 'SELECT PackageID FROM SMS_TaskSequencePackage' | ForEach-Object { [string](Get-Prop $_ 'PackageID') } | Where-Object { $_ -match $IdPattern } | Sort-Object -Unique)
}

function Get-TsStep {
    param([string]$Id)
    Wait-Pace
    $script:Queries++
    $ts = @(Invoke-CMWmiQuery -Query "SELECT * FROM SMS_TaskSequencePackage WHERE PackageID = '$Id'" -ErrorAction Stop) | Select-Object -First 1
    if ($null -eq $ts) { return $null }
    $ts.Get()
    $refs = @(foreach ($r in @(Get-Prop $ts 'References')) { if ($null -ne $r -and [string](Get-Prop $r 'Package')) { , [string[]]@($Id, [string](Get-Prop $r 'Package'), (ConvertTo-Text (Get-Prop $r 'Type'))) } })
    [pscustomobject]@{ References = $refs; AutoApply = ([string](Get-Prop $ts 'Sequence') -match 'SMS_TaskSequence_AutoApplyAction') }
}

$TsStepColumns = 'PackageID', 'ObjectID', 'Type'

# A scan read stops at MaxObjects task sequences and marks both sets cut; a -Complete read throws
# instead, so a delete guard never decides on part of the task sequences.
function Read-TsSteps {
    param([switch]$Complete)
    $sequences = @(Get-SequenceIds)
    if ($Complete -and $sequences.Count -gt $MaxObjects) { throw 'The site has more task sequences than one read takes.' }
    $refs = New-Object System.Collections.Generic.List[object]
    $auto = New-Object System.Collections.Generic.List[object]
    $done = 0
    foreach ($id in $sequences) {
        if ($done -ge $MaxObjects) { break }
        $done++
        $step = Get-TsStep $id
        if ($null -eq $step) { continue }
        foreach ($r in $step.References) { $refs.Add($r) }
        if ($step.AutoApply) { $auto.Add([string[]]@($id)) }
    }
    if (-not $Complete) {
        [pscustomobject]@{ Kind = 'Coverage'; Set = 'TsSteps'; Done = $done; Total = $sequences.Count }
        [pscustomobject]@{ Kind = 'Coverage'; Set = 'AutoApplySequences'; Done = $done; Total = $sequences.Count }
    }
    Write-Set 'TsSteps' $TsStepColumns $refs.ToArray() $refs.Count
    Write-Set 'AutoApplySequences' @('PackageID') $auto.ToArray() $auto.Count
}

# True when a step of any task sequence uses the object. Above MaxObjects task sequences it throws, so
# the delete is refused.
function Test-TsStepReference {
    param([string]$ObjectId, [string]$ExceptSequence = '')
    $sequences = @(Get-SequenceIds | Where-Object { -not $ExceptSequence -or $_ -ne $ExceptSequence })
    if ($sequences.Count -gt $MaxObjects) { throw 'The site has more task sequences than one read takes.' }
    foreach ($id in $sequences) {
        $step = Get-TsStep $id
        if ($null -ne $step -and @($step.References | Where-Object { $_[1] -eq $ObjectId }).Count -gt 0) { return $true }
    }
    return $false
}

# The task sequence install setting exists only in the application definition: one read per
# application that a task sequence references. The caller names the applications the References of the
# task sequences hold in Keys; the reference rows add the rest.
function Read-TsAppDefinitions {
    $listed = @(Invoke-Query 'SELECT PackageID, ObjectID FROM SMS_TaskSequencePackageReference_All' | ForEach-Object { [string](Get-Prop $_ 'ObjectID') })
    $models = @(@($listed) + @($Keys) | Where-Object { $_ -match $ModelPattern -and $_ -like '*/Application_*' } | Sort-Object -Unique)
    $rows = New-Object System.Collections.Generic.List[object]
    $done = 0
    foreach ($m in $models) {
        if ($done -ge $MaxObjects) { break }
        $done++
        $auto = Get-AutoInstall $m
        if ($null -eq $auto) { continue }
        $rows.Add([string[]]@($m, (ConvertTo-Text $auto)))
    }
    [pscustomobject]@{ Kind = 'Coverage'; Set = 'TsAppDefinitions'; Done = $done; Total = $models.Count }
    Write-Set 'TsAppDefinitions' @('ModelName', 'AutoInstall') $rows.ToArray() $rows.Count
}

# The supersedence rules of an application definition: the deployment type, the rule and the application
# that the rule points at. The relation table of the site loses the row of a supersedence when the
# superseded application is deleted, so the reference to a deleted application is only in the definition
# of the superseding application.
function Get-SupersedenceRule {
    param([string]$Model)
    Wait-Pace
    $script:Queries++
    $app = @(Get-CMApplication -ModelName $Model -ErrorAction Stop) | Select-Object -First 1
    if ($null -eq $app) { return }
    [xml]$xml = [string]$app.SDMPackageXML
    $nsm = New-Object System.Xml.XmlNamespaceManager($xml.NameTable)
    $nsm.AddNamespace('d', 'http://schemas.microsoft.com/SystemCenterConfigurationManager/2009/AppMgmtDigest')
    $nsm.AddNamespace('r', 'http://schemas.microsoft.com/SystemsCenterConfigurationManager/2009/06/14/Rules')
    foreach ($dt in $xml.SelectNodes('/d:AppMgmtDigest/d:DeploymentType', $nsm)) {
        $title = $dt.SelectSingleNode('d:Title', $nsm)
        foreach ($rule in $dt.SelectNodes('d:Supersedes/r:DeploymentTypeRule', $nsm)) {
            foreach ($intent in $rule.SelectNodes('.//r:DeploymentTypeIntentExpression', $nsm)) {
                $ref = $intent.SelectSingleNode('r:DeploymentTypeApplicationReference', $nsm)
                if ($null -eq $ref) { continue }
                , [string[]]@($Model, [string]$dt.GetAttribute('LogicalName'), $(if ($title) { [string]$title.InnerText } else { '' }), [string]$rule.GetAttribute('id'), ('{0}/{1}' -f $ref.GetAttribute('AuthoringScopeId'), $ref.GetAttribute('LogicalName')))
            }
        }
    }
}

$SupersedenceColumns = 'ApplicationModelName', 'DeploymentTypeLogicalName', 'DeploymentTypeName', 'RuleId', 'ReferencedModelName'

# One provider read per application, under MaxObjects. The caller names every application in Keys. A scan
# read marks the set cut at the cap; a State read throws, so a fix never decides on part of the data.
function Read-SupersedenceRules {
    param([switch]$Complete)
    $models = @($Keys | Where-Object { $_ -match $ModelPattern -and $_ -like '*/Application_*' } | Sort-Object -Unique)
    if ($Complete -and $models.Count -gt $MaxObjects) { throw 'The site has more applications than one read takes.' }
    $rows = New-Object System.Collections.Generic.List[object]
    $done = 0
    foreach ($m in $models) {
        if ($done -ge $MaxObjects) { break }
        $done++
        foreach ($r in @(Get-SupersedenceRule $m)) { if ($null -ne $r) { $rows.Add($r) } }
    }
    if (-not $Complete) { [pscustomobject]@{ Kind = 'Coverage'; Set = 'SupersedenceRules'; Done = $done; Total = $models.Count } }
    Write-Set 'SupersedenceRules' $SupersedenceColumns $rows.ToArray() $rows.Count
}

# The dependencies of an application, from the supported cmdlets: the deployment type, and the application
# that each dependency names. One provider read per application, under MaxObjects, like the supersedence rules.
$DependencyColumns = 'ApplicationModelName', 'DeploymentTypeLogicalName', 'DeploymentTypeName', 'ReferencedModelName'

function Get-DependencyRule {
    param([string]$Model)
    Wait-Pace
    $script:Queries++
    $app = @(Get-CMApplication -ModelName $Model -ErrorAction Stop) | Select-Object -First 1
    if ($null -eq $app) { return }
    foreach ($dt in @(Get-CMDeploymentType -InputObject $app -ErrorAction Stop)) {
        foreach ($g in @(Get-CMDeploymentTypeDependencyGroup -InputObject $dt -ErrorAction Stop)) {
            foreach ($d in @(Get-CMDeploymentTypeDependency -InputObject $g -ErrorAction Stop)) {
                $to = [string]$d.AppModelName
                if ($to) { , [string[]]@($Model, [string]$dt.ModelName, [string]$dt.LocalizedDisplayName, $to) }
            }
        }
    }
}

function Read-DependencyRules {
    $models = @($Keys | Where-Object { $_ -match $ModelPattern -and $_ -like '*/Application_*' } | Sort-Object -Unique)
    if ($models.Count -gt $MaxObjects) { throw 'The site has more applications than one read takes.' }
    $rows = New-Object System.Collections.Generic.List[object]
    foreach ($m in $models) { foreach ($r in @(Get-DependencyRule $m)) { if ($null -ne $r) { $rows.Add($r) } } }
    Write-Set 'DependencyRules' $DependencyColumns $rows.ToArray() $rows.Count
}

# ---- Account scope: is a missing application proof that it was deleted? ------------------------

# True when a security role grants the Read operation on applications. A role lists its operations as pairs of an object type and
# a bit mask: the application object type is 31 and bit 0 is Read. A role that cannot be read throws, so the caller does not guess.
function Test-RoleReadsApplication {
    param([string]$RoleId, [int]$TypeId = 31)
    Wait-Pace
    $script:Queries++
    $role = @(Get-CMSecurityRole -Id $RoleId -ErrorAction Stop) | Select-Object -First 1
    if ($null -eq $role) { throw 'not-found' }
    foreach ($op in @(Get-Prop $role 'Operations')) {
        if ($null -eq $op) { continue }
        # Int64 holds every value of a 32-bit mask, whatever its sign, so the cast cannot throw.
        $granted = [int64](Get-Prop $op 'GrantedOperations')
        if ([int](Get-Prop $op 'ObjectTypeID') -eq $TypeId -and (($granted -band 1) -eq 1)) { return $true }
    }
    return $false
}

# An account with a limited security scope gets no error for an application outside its scope: the query returns nothing, which
# looks the same as a deleted application. Returns an empty text when the administrative user of the account, or a group it belongs
# to, holds the All scope with a role that can read applications; else the reason that it may not. The All scope with a role that
# cannot read applications, for example Asset Manager, does not count. A lookup that fails gives a reason too, never an empty text.
# The provider's error text stays out of the reason: it names the kind of failure only.
#
# The Type parameter picks the object type whose Read right counts: Application (the default), Package or TaskSequencePackage. The
# documentation does not list the ids of the last two. The site lists them in SMS_RbacSecuredObject (ObjectTypeID and ObjectTypeName). The
# names are the class names SMS_Package and SMS_TaskSequencePackage (checked on CM01 on 2026-12-12). The ids are read at run time, never fixed
# in the script. A name that the site does not return gives a reason, so the delete is refused.
function Get-RbacTypeId {
    param([string]$TypeName)
    $found = @(Invoke-Query 'SELECT ObjectTypeID, ObjectTypeName FROM SMS_RbacSecuredObject' | Where-Object { [string](Get-Prop $_ 'ObjectTypeName') -eq $TypeName }) | Select-Object -First 1
    if ($null -eq $found) { throw 'not-found' }
    return [int](Get-Prop $found 'ObjectTypeID')
}

function Get-ScopeLimit {
    param([ValidateSet('Application', 'Package', 'TaskSequencePackage')][string]$Type = 'Application')
    $typeId = 31
    $noun = 'applications'
    if ($Type -ne 'Application') {
        $typeName = if ($Type -eq 'Package') { 'SMS_Package' } else { 'SMS_TaskSequencePackage' }
        $noun = if ($Type -eq 'Package') { 'packages' } else { 'task sequence packages' }
        try { $typeId = Get-RbacTypeId $typeName }
        catch { return ('The object type of {0} could not be read from the site ({1}).' -f $noun, (Get-FailureKind $_)) }
    }
    $names = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
    $users = @()
    try {
        $identity = [System.Security.Principal.WindowsIdentity]::GetCurrent()
        [void]$names.Add([string]$identity.Name)
        foreach ($group in @($identity.Groups)) {
            try { [void]$names.Add([string]$group.Translate([System.Security.Principal.NTAccount]).Value) } catch { $null = $_ }
        }
        Wait-Pace
        $script:Queries++
        $users = @(Get-CMAdministrativeUser -ErrorAction Stop)
    }
    catch { return ('The security scopes of the account could not be read ({0}).' -f (Get-FailureKind $_)) }
    $mine = @($users | Where-Object { $null -ne $_ -and $names.Contains([string](Get-Prop $_ 'LogonName')) })
    if ($mine.Count -eq 0) { return 'The administrative user of the account was not found in the site, so its security scopes are not known.' }
    # Each permission pairs a role with a security scope (CategoryTypeID 29; a collection has another type).
    $pairs = @($mine | ForEach-Object { @(Get-Prop $_ 'Permissions') } | Where-Object { $null -ne $_ -and [int](Get-Prop $_ 'CategoryTypeID') -eq 29 })
    $roleReads = @{}
    foreach ($pair in $pairs) {
        if ([string](Get-Prop $pair 'CategoryID') -ne 'SMS00ALL') { continue }
        $roleId = [string](Get-Prop $pair 'RoleID')
        if (-not $roleReads.ContainsKey($roleId)) {
            try { $roleReads[$roleId] = Test-RoleReadsApplication $roleId $typeId }
            catch { return ('The roles of the account could not be read ({0}).' -f (Get-FailureKind $_)) }
        }
        if ($roleReads[$roleId]) { return '' }
    }
    $scopes = @($pairs | ForEach-Object { '{0} with {1}' -f [string](Get-Prop $_ 'CategoryName'), [string](Get-Prop $_ 'RoleName') } | Sort-Object -Unique)
    return ('The account has a limited security scope, or the All scope only with roles that cannot read {0} ({1}).' -f $noun, ($scopes -join ', '))
}

function Read-AccountScope {
    param([string]$Type = 'Application')
    $limit = [string](Get-ScopeLimit -Type $Type)
    $rows = New-Object System.Collections.Generic.List[object]
    $rows.Add([string[]]@($limit, [string][System.Security.Principal.WindowsIdentity]::GetCurrent().Name))
    Write-Set 'AccountScope' @('Limit', 'Account') $rows.ToArray() 1
}

# ---- Set table ------------------------------------------------------------------------------

$Simple = [ordered]@{
    Applications = @('SMS_Application', @('CI_ID', 'ModelID', 'ModelName', 'LocalizedDisplayName', 'IsDeployed', 'IsExpired', 'IsSuperseded', 'IsSuperseding', 'IsEnabled', 'HasContent', 'Manufacturer', 'SoftwareVersion', 'DateCreated', 'NumberOfDeploymentTypes', 'CIVersion', 'NumberOfDependentTS'), 'IsLatest = 1')
    AppRevisions = @('SMS_Application', @('CI_ID', 'ModelName', 'CIVersion'), 'IsLatest = 0')
    Packages = @('SMS_Package', @('PackageID', 'Name', 'PackageType', 'SourceDate'), '')
    Programs = @('SMS_Program', @('PackageID', 'ProgramName', 'ProgramFlags', 'DependentProgram', 'ActionInProgress'), '')
    TaskSequences = @('SMS_TaskSequencePackage', @('PackageID', 'Name', 'BootImageID', 'ProgramFlags', 'SourceDate'), '')
    TsReferences = @('SMS_TaskSequencePackageReference_All', @('PackageID', 'ObjectID'), '')
    Devices = @('SMS_CM_RES_COLL_SMS00001', @('ResourceID', 'Name', 'IsClient', 'ClientVersion', 'LastActiveTime', 'SMBIOSGUID'), '')
    DeviceAgents = @('SMS_R_System', @('ResourceId', 'AgentName', 'AgentTime'), '')
    Boundaries = @('SMS_Boundary', @('BoundaryID', 'DisplayName', 'Value', 'BoundaryType', 'GroupCount'), '')
    BoundaryGroups = @('SMS_BoundaryGroup', @('GroupID', 'Name', 'SiteSystemCount'), '')
    BootImages = @('SMS_BootImagePackage', @('PackageID', 'Name'), '')
    OsImages = @('SMS_ImagePackage', @('PackageID', 'Name'), '')
    OsUpgradePackages = @('SMS_OperatingSystemInstallPackage', @('PackageID', 'Name'), '')
    DriverPackages = @('SMS_DriverPackage', @('PackageID', 'Name'), '')
    UpdatePackages = @('SMS_SoftwareUpdatesPackage', @('PackageID', 'Name'), '')
    UpdateGroups = @('SMS_AuthorizationList', @('CI_ID', 'LocalizedDisplayName', 'NumberOfUpdates', 'NumberOfExpiredUpdates', 'ContainsSupersededUpdates'), '')
    AutoDeploymentRules = @('SMS_AutoDeployment', @('AutoDeploymentID', 'Name', 'AutoDeploymentEnabled', 'LastRunTime', 'LastErrorCode', 'CollectionID'), '')
    ClientSettingsAssignments = @('SMS_ClientSettingsAssignment', @('ClientSettingsID', 'CollectionID'), '')
    CiAssignments = @('SMS_CIAssignmentBaseClass', @('AssignmentID', 'TargetCollectionID'), '')
    MaintenanceTasks = @('SMS_SCI_SQLTask', @('ItemName', 'SiteCode', 'Enabled'), '')
    CollectionSettings = @('SMS_CollectionSettings', @('CollectionID'), '')
    AppDependencies = @('SMS_AppDependenceRelation', @('FromApplicationCIID', 'FromDeploymentTypeCIID', 'ToApplicationCIID', 'ToDeploymentTypeCIID', 'TypeFlag'), '')
    AppRelations = @('SMS_AppRelation_Flat', @('FromApplicationCIID', 'FromDeploymentTypeCIID', 'ToApplicationCIID', 'ToDeploymentTypeCIID', 'RelationType'), 'Level = 1')
    DeploymentTypes = @('SMS_DeploymentType', @('CI_ID', 'ModelName', 'AppModelName', 'LocalizedDisplayName', 'ContentId', 'IsLatest'), '')
    AppContent = @('SMS_Content', @('ContentUniqueID', 'ContentSource'), "ContentUniqueID LIKE 'Content%'")
    CollectionDependencies = @('SMS_CollectionDependencies', @('DependentCollectionID', 'SourceCollectionID', 'RelationshipType'), '')
    Collections = @('SMS_Collection', @('CollectionID', 'Name', 'MemberCount', 'RefreshType', 'LimitToCollectionID'), '')
    Deployments = @('SMS_DeploymentSummary', @('DeploymentID', 'SoftwareName', 'ProgramName', 'PackageID', 'ModelName', 'CollectionID', 'CollectionName', 'DeploymentIntent', 'FeatureType', 'NumberTargeted', 'NumberSuccess', 'NumberInProgress', 'NumberErrors', 'EnforcementDeadline', 'CreationTime'), '')
    CollectionEvalFull = @('SMS_CollectionEvaluationFull', @('CollectionID', 'CollectionName', 'Length', 'MemberChanges'), '')
    CollectionEvalIncremental = @('SMS_CollectionEvaluationIncremental', @('CollectionID', 'CollectionName', 'Length', 'MemberChanges'), '')
    ContentStatus = @('SMS_ObjectContentInfo', @('ObjectID', 'PackageID', 'SoftwareName', 'ObjectType', 'Targeted', 'NumberSuccess', 'NumberInProgress', 'NumberErrors', 'NumberUnknown', 'SourceSize', 'LastUpdateDate'), '')
    DistributionPoints = @('SMS_DistributionPointInfo', @('NALPath', 'Name'), '')
    BoundaryGroupSiteSystems = @('SMS_BoundaryGroupSiteSystems', @('ServerNALPath'), '')
    DistributionPointGroups = @('SMS_DPGroupInfo', @('GroupID', 'Name', 'MembersCount', 'AssignedContentCount'), '')
    Baselines = @('SMS_ConfigurationBaselineInfo', @('CI_ID', 'ModelName', 'LocalizedDisplayName', 'IsAssigned', 'InUse', 'IsUserDefined'), '')
    ConfigurationItems = @('SMS_ConfigurationItemLatest', @('CI_ID', 'ModelName', 'LocalizedDisplayName', 'InUse', 'IsUserDefined'), 'CIType_ID = 3')
    ClientSettings = @('SMS_ClientSettings', @('SettingsID', 'Name', 'AssignmentCount'), '')
    Drivers = @('SMS_Driver', @('CI_ID', 'LocalizedDisplayName'), '')
    DriverContainers = @('SMS_DriverContainer', @('CI_ID'), '')
    AdminUsers = @('SMS_Admin', @('AdminID', 'LogonName', 'IsDeleted', 'RoleNames'), '')
    ExpiredUpdates = @('SMS_SoftwareUpdate', @('CI_ID'), 'IsExpired = 1')
    UpdateContentMap = @('SMS_CIToContent', @('CI_ID', 'ContentID'), 'ContentDownloaded = 1')
    UpdatePackageContent = @('SMS_PackageToContent', @('PackageID', 'ContentID'), 'PackageType = 5')
    AppDeployments = @('SMS_ApplicationAssignment', @('AssignmentID', 'AssignmentUniqueID', 'ApplicationName', 'AppModelID', 'CollectionName', 'TargetCollectionID', 'ExpirationTime'), '')
}

function Invoke-Read {
    [pscustomobject]@{ Kind = 'Site'; Code = [string](Get-Location).Drive.Name }
    foreach ($name in $Sets) {
        try {
            $ErrorActionPreference = 'Stop'
            switch ($name) {
                'CollectionDetails' { Read-CollectionDetails }
                'MaintenanceWindows' { Read-MaintenanceWindows }
                'TsAppDefinitions' { Read-TsAppDefinitions }
                'SupersedenceRules' { Read-SupersedenceRules }
                'AccountScope' { Read-AccountScope }
                'TsSteps' { Read-TsSteps }
                default {
                    if (-not $Simple.Contains($name)) { [pscustomobject]@{ Kind = 'Set'; Set = $name; State = 'Unknown' }; continue }
                    $d = $Simple[$name]
                    Read-Simple $name $d[0] $d[1] $d[2]
                }
            }
        }
        catch { [pscustomobject]@{ Kind = 'Set'; Set = $name; State = 'Failed'; Failure = (Get-FailureKind $_); Detail = (Get-FailureDetail $_) } }
        finally { $ErrorActionPreference = 'Continue' }
    }
    [pscustomobject]@{ Kind = 'Queries'; Count = $script:Queries }
}

# ---- State: the facts that decide whether a finding still holds ------------------------------

function Get-OrList {
    param([string]$Property, [string[]]$Values, [switch]$Number)
    ($Values | ForEach-Object { if ($Number) { "$Property = $_" } else { "$Property = '$_'" } }) -join ' OR '
}

function Write-Facts {
    param([string]$Name, [string]$Class, [string[]]$Columns, [string]$Where)
    $query = 'SELECT ' + ($Columns -join ', ') + ' FROM ' + $Class + ' WHERE ' + $Where
    $rows = @(foreach ($o in Invoke-Query $query) { ConvertTo-Row $o $Columns })
    Write-Set $Name $Columns $rows $rows.Count
}

# The objects that use a collection outside the deployment summary and the collection rules. The
# collections an administrative user holds are a lazy array of the user: one read per user. A cut or
# failed read throws, so the delete is refused.
function Read-CollectionUsers {
    param([string[]]$CollectionIds)
    $where = Get-OrList 'CollectionID' $CollectionIds
    Write-Facts 'CollectionAssignments' 'SMS_CIAssignmentBaseClass' @('AssignmentID', 'TargetCollectionID') (Get-OrList 'TargetCollectionID' $CollectionIds)
    Write-Facts 'CollectionRules' 'SMS_AutoDeployment' @('AutoDeploymentID', 'CollectionID') $where
    Write-Facts 'CollectionClientSettings' 'SMS_ClientSettingsAssignment' @('ClientSettingsID', 'CollectionID') $where
    $rows = @(Get-AdminCollectionIds $CollectionIds)
    Write-Set 'CollectionAdmins' @('AdminID', 'CategoryID') $rows $rows.Count
}

# An Auto Apply Drivers step leaves no reference row: the steps are in the Sequence XML.
function Get-AutoApplySequenceIds {
    $sequences = @(Get-SequenceIds)
    if ($sequences.Count -gt $MaxObjects) { throw 'The site has more task sequences than one read takes.' }
    foreach ($id in $sequences) {
        $step = Get-TsStep $id
        if ($null -ne $step -and $step.AutoApply) { $id }
    }
}

# The collection IDs administrative users hold in their assigned collections, among the given ones.
function Get-AdminCollectionIds {
    param([string[]]$CollectionIds)
    $admins = @(Invoke-Query 'SELECT AdminID FROM SMS_Admin' | ForEach-Object { [string](Get-Prop $_ 'AdminID') } | Where-Object { $_ -match $NumberPattern } | Sort-Object -Unique)
    if ($admins.Count -gt $MaxObjects) { throw 'The site has more administrative users than one read takes.' }
    foreach ($adminId in $admins) {
        Wait-Pace
        $script:Queries++
        $admin = @(Invoke-CMWmiQuery -Query "SELECT * FROM SMS_Admin WHERE AdminID = $adminId" -ErrorAction Stop) | Select-Object -First 1
        if ($null -eq $admin) { continue }
        $admin.Get()
        foreach ($p in @(Get-Prop $admin 'Permissions')) {
            if ($null -eq $p -or [string](Get-Prop $p 'CategoryTypeID') -ne '1') { continue }
            $category = ([string](Get-Prop $p 'CategoryID')).ToUpperInvariant()
            if ($CollectionIds -contains $category) { , [string[]]@($adminId, $category) }
        }
    }
}

function Invoke-State {
    $ErrorActionPreference = 'Stop'
    [pscustomobject]@{ Kind = 'Site'; Code = [string](Get-Location).Drive.Name }
    $ids = @($Keys | Where-Object { $_ -match $IdPattern } | ForEach-Object { $_.ToUpperInvariant() } | Sort-Object -Unique)
    $models = @($Keys | Where-Object { $_ -match $ModelPattern } | Sort-Object -Unique)
    $numbers = @($Keys | Where-Object { $_ -match $NumberPattern } | Sort-Object -Unique)
    $guids = @($Keys | Where-Object { $_ -match $GuidPattern } | ForEach-Object { '{' + $_.Trim('{', '}').ToUpperInvariant() + '}' } | Sort-Object -Unique)
    try {
        switch ($Kind) {
            { $_ -in 'RemoveApplication', 'RemoveApplicationDeployment', 'RemoveApplicationRevisionHistory', 'SetApplication', 'ResumeApplication', 'RemoveSupersededApplication' } {
                if ($models.Count -gt 0) {
                    $where = Get-OrList 'ModelName' $models
                    Write-Facts 'Applications' 'SMS_Application' $Simple.Applications[1] "IsLatest = 1 AND ($where)"
                    Write-Facts 'AppRevisions' 'SMS_Application' @('CI_ID', 'ModelName', 'CIVersion', 'IsLatest') $where
                    $all = @(Invoke-Query "SELECT CI_ID, ModelID FROM SMS_Application WHERE $where")
                    $ci = @($all | ForEach-Object { [string](Get-Prop $_ 'CI_ID') } | Where-Object { $_ -match $NumberPattern } | Sort-Object -Unique)
                    $modelIds = @($all | ForEach-Object { [string](Get-Prop $_ 'ModelID') } | Where-Object { $_ -match $NumberPattern } | Sort-Object -Unique)
                    if ($modelIds.Count -gt 0) { Write-Facts 'AppDeployments' 'SMS_ApplicationAssignment' $Simple.AppDeployments[1] (Get-OrList 'AppModelID' $modelIds -Number) }
                    else { Write-Set 'AppDeployments' $Simple.AppDeployments[1] @() 0 }
                    Write-Facts 'TsReferences' 'SMS_TaskSequencePackageReference_All' $Simple.TsReferences[1] (Get-OrList 'ObjectID' $models)
                    if ($Kind -in 'RemoveApplication', 'SetApplication', 'RemoveSupersededApplication') { Read-TsSteps -Complete }
                    if ($ci.Count -gt 0) {
                        Write-Facts 'AppDependencies' 'SMS_AppDependenceRelation' $Simple.AppDependencies[1] ((Get-OrList 'ToApplicationCIID' $ci -Number) + ' OR ' + (Get-OrList 'FromApplicationCIID' $ci -Number))
                        Write-Facts 'AppRelations' 'SMS_AppRelation_Flat' $Simple.AppRelations[1] ('Level = 1 AND (' + (Get-OrList 'ToApplicationCIID' $ci -Number) + ' OR ' + (Get-OrList 'FromApplicationCIID' $ci -Number) + ')')
                    }
                    else { Write-Set 'AppDependencies' $Simple.AppDependencies[1] @() 0; Write-Set 'AppRelations' $Simple.AppRelations[1] @() 0 }
                    if ($Kind -eq 'SetApplication') {
                        $rows = @(foreach ($m in $models) { $a = Get-AutoInstall $m; if ($null -ne $a) { , [string[]]@($m, (ConvertTo-Text $a)) } })
                        Write-Set 'TsAppDefinitions' @('ModelName', 'AutoInstall') $rows $rows.Count
                    }
                }
                if ($guids.Count -gt 0) { Write-Facts 'AppDeploymentsById' 'SMS_ApplicationAssignment' $Simple.AppDeployments[1] (Get-OrList 'AssignmentUniqueID' $guids) }
            }
            { $_ -in 'RemovePackage', 'RemoveBootImage', 'RemoveDriverPackage' } {
                if ($ids.Count -gt 0) {
                    $where = Get-OrList 'PackageID' $ids
                    $class = switch ($Kind) { 'RemovePackage' { 'SMS_Package' } 'RemoveBootImage' { 'SMS_BootImagePackage' } default { 'SMS_DriverPackage' } }
                    $columns = if ($Kind -eq 'RemovePackage') { @('PackageID', 'Name', 'PackageType', 'SourceDate') } else { @('PackageID', 'Name') }
                    Write-Facts 'Objects' $class $columns $where
                    if ($Kind -eq 'RemovePackage') {
                        Write-Facts 'Programs' 'SMS_Program' $Simple.Programs[1] $where
                        Write-Facts 'Deployments' 'SMS_DeploymentSummary' $Simple.Deployments[1] $where
                        # A program of another package that runs a program of the package first: the setting holds "<PackageID>;;<ProgramName>".
                        # Only a plan with a PKG-02 finding asks for the next two reads. PKG-02 sees only the programs that the account reads, so the scope of the account is part of the facts.
                        if ($ReadScope -eq 'Package') {
                            $runFirst = (@($ids | ForEach-Object { "DependentProgram LIKE '$_;;%'" })) -join ' OR '
                            Write-Facts 'RunFirstPrograms' 'SMS_Program' $Simple.Programs[1] $runFirst
                            Read-AccountScope -Type Package
                        }
                    }
                    Write-Facts 'TsReferences' 'SMS_TaskSequencePackageReference_All' $Simple.TsReferences[1] (Get-OrList 'ObjectID' $ids)
                    Write-Facts 'TaskSequences' 'SMS_TaskSequencePackage' $Simple.TaskSequences[1] (Get-OrList 'BootImageID' $ids)
                    Read-TsSteps -Complete
                }
            }
            'RemoveTaskSequence' {
                if ($ids.Count -gt 0) {
                    $where = Get-OrList 'PackageID' $ids
                    Write-Facts 'Objects' 'SMS_TaskSequencePackage' @('PackageID', 'Name', 'SourceDate') $where
                    Write-Facts 'Deployments' 'SMS_DeploymentSummary' $Simple.Deployments[1] $where
                    Write-Facts 'TsReferences' 'SMS_TaskSequencePackageReference_All' $Simple.TsReferences[1] (Get-OrList 'ObjectID' $ids)
                    Read-TsSteps -Complete
                    # The delete needs every task sequence that uses this one: the scope of the account is part of the facts.
                    if ($ReadScope -eq 'TaskSequence') { Read-AccountScope -Type TaskSequencePackage }
                }
            }
            { $_ -in 'RemoveCollection', 'SetCollectionRefreshType' } {
                if ($ids.Count -gt 0) {
                    $where = Get-OrList 'CollectionID' $ids
                    Write-Facts 'Collections' 'SMS_Collection' $Simple.Collections[1] $where
                    Write-Facts 'Deployments' 'SMS_DeploymentSummary' $Simple.Deployments[1] $where
                    Write-Facts 'CollectionSettings' 'SMS_CollectionSettings' $Simple.CollectionSettings[1] $where
                    Write-Facts 'CollectionDependencies' 'SMS_CollectionDependencies' $Simple.CollectionDependencies[1] ((Get-OrList 'SourceCollectionID' $ids) + ' OR ' + (Get-OrList 'DependentCollectionID' $ids))
                    if ($Kind -eq 'RemoveCollection') { Read-CollectionUsers $ids }
                    if ($Kind -eq 'SetCollectionRefreshType') {
                        $rows = New-Object System.Collections.Generic.List[object]
                        foreach ($id in $ids) {
                            $c = Get-CMCollection -Id $id -ErrorAction Stop
                            if ($null -eq $c) { continue }
                            $direct = 0; $query = 0
                            foreach ($rule in @($c.CollectionRules)) { if ($null -eq $rule) { continue }; $cl = [string](Get-Prop $rule 'ObjectClass'); if ($cl -match 'Direct') { $direct++ } elseif ($cl -match 'Query') { $query++ } }
                            $s = @($c.RefreshSchedule)[0]
                            $rows.Add([string[]]@($id, [string]$direct, [string]$query, (ConvertTo-Text (Get-Prop $s 'DaySpan')), (ConvertTo-Text (Get-Prop $s 'HourSpan')), (ConvertTo-Text (Get-Prop $s 'MinuteSpan')), (ConvertTo-Text (Get-Prop $s 'StartTime'))))
                            $limit = [string]$c.LimitToCollectionID
                            if ($limit -match $IdPattern) { $ids += $limit }
                        }
                        Write-Set 'CollectionDetails' @('CollectionID', 'DirectRules', 'QueryRules', 'DaySpan', 'HourSpan', 'MinuteSpan', 'StartTime') $rows.ToArray() $rows.Count
                        Write-Facts 'Limiting' 'SMS_Collection' $Simple.Collections[1] (Get-OrList 'CollectionID' @($ids | Sort-Object -Unique))
                    }
                }
            }
            'ClearBrokenSupersedence' {
                Read-AccountScope
                if ($models.Count -gt 0) {
                    Write-Facts 'Applications' 'SMS_Application' $Simple.Applications[1] "IsLatest = 1 AND ($(Get-OrList 'ModelName' $models))"
                    Read-SupersedenceRules -Complete
                }
            }
            { $_ -in 'ClearRetiredRelation', 'ClearRetiredApplicationRules' } {
                if ($models.Count -gt 0) {
                    Write-Facts 'Applications' 'SMS_Application' $Simple.Applications[1] "IsLatest = 1 AND ($(Get-OrList 'ModelName' $models))"
                    Read-SupersedenceRules -Complete
                    Read-DependencyRules
                }
            }
            'RemoveMaintenanceWindow' {
                $rows = New-Object System.Collections.Generic.List[object]
                foreach ($id in $ids) { foreach ($w in Get-Windows $id) { $rows.Add((ConvertTo-WindowRow $id $w)) } }
                Write-Set 'MaintenanceWindows' $WindowColumns $rows.ToArray() $rows.Count
                if ($ids.Count -gt 0) { Write-Facts 'Collections' 'SMS_Collection' $Simple.Collections[1] (Get-OrList 'CollectionID' $ids) }
            }
            'RemoveDevice' {
                if ($numbers.Count -gt 0) {
                    Write-Facts 'Devices' 'SMS_CM_RES_COLL_SMS00001' $Simple.Devices[1] (Get-OrList 'ResourceID' $numbers -Number)
                    Write-Facts 'DeviceAgents' 'SMS_R_System' $Simple.DeviceAgents[1] (Get-OrList 'ResourceId' $numbers -Number)
                }
            }
            { $_ -in 'RemoveAutoDeploymentRule', 'RunAutoDeploymentRule' } {
                if ($numbers.Count -gt 0) { Write-Facts 'AutoDeploymentRules' 'SMS_AutoDeployment' $Simple.AutoDeploymentRules[1] (Get-OrList 'AutoDeploymentID' $numbers -Number) }
            }
            'SetSiteMaintenanceTask' {
                $site = [string](Get-Location).Drive.Name
                $rows = @(foreach ($o in Invoke-Query 'SELECT ItemName, SiteCode, Enabled FROM SMS_SCI_SQLTask') { if ([string](Get-Prop $o 'SiteCode') -eq $site -and $Keys -contains [string](Get-Prop $o 'ItemName')) { ConvertTo-Row $o @('ItemName', 'SiteCode', 'Enabled') } })
                Write-Set 'MaintenanceTasks' @('ItemName', 'SiteCode', 'Enabled') $rows $rows.Count
            }
            default { throw 'unsupported' }
        }
        [pscustomobject]@{ Kind = 'StateRead'; Read = $true }
    }
    catch { [pscustomobject]@{ Kind = 'StateRead'; Read = $false; Failure = $(if ([string]$_.Exception.Message -eq 'unsupported') { 'unsupported' } else { Get-FailureKind $_ }); Detail = (Get-FailureDetail $_) } }
    [pscustomobject]@{ Kind = 'Queries'; Count = $script:Queries }
}

# ---- Apply: one write on one object by its exact identifier ------------------------------------

function Test-Any {
    param([string]$Class, [string]$Column, [string]$Where)
    @(Invoke-Query "SELECT $Column FROM $Class WHERE $Where").Count -gt 0
}

# The references to the object of a delete, read in the same command as the delete, so a reference
# made after the State read of the service still stops it. The site deletes a collection that an
# automatic deployment rule, a client settings deployment or an administrative scope uses. Returns
# the kind of the first use found; empty when nothing uses the object.
function Get-InUse {
    param([string]$Id)
    switch ($Kind) {
        'RemoveCollection' {
            if (Test-Any 'SMS_DeploymentSummary' 'DeploymentID' "CollectionID = '$Id'") { return 'deployments' }
            if (Test-Any 'SMS_CIAssignmentBaseClass' 'AssignmentID' "TargetCollectionID = '$Id'") { return 'deployments' }
            if (Test-Any 'SMS_CollectionDependencies' 'DependentCollectionID' "SourceCollectionID = '$Id'") { return 'collections' }
            if (Test-Any 'SMS_CollectionSettings' 'CollectionID' "CollectionID = '$Id'") { return 'collection-settings' }
            if (Test-Any 'SMS_AutoDeployment' 'AutoDeploymentID' "CollectionID = '$Id'") { return 'rules' }
            if (Test-Any 'SMS_ClientSettingsAssignment' 'ClientSettingsID' "CollectionID = '$Id'") { return 'client-settings' }
            if (@(Get-AdminCollectionIds @($Id.ToUpperInvariant())).Count -gt 0) { return 'admins' }
        }
        'RemoveApplication' {
            $app = @(Invoke-Query "SELECT CI_ID, ModelID, ModelName, IsSuperseded, IsSuperseding, NumberOfDependentTS FROM SMS_Application WHERE CI_ID = $Id") | Select-Object -First 1
            if ($null -eq $app) { return '' }
            $model = [string](Get-Prop $app 'ModelName')
            $modelId = [string](Get-Prop $app 'ModelID')
            if ($model -notmatch $ModelPattern -or $modelId -notmatch $NumberPattern) { throw 'invalid' }
            if ((Get-Prop $app 'IsSuperseded') -eq $true -or (Get-Prop $app 'IsSuperseding') -eq $true) { return 'supersedence' }
            if ([int](Get-Prop $app 'NumberOfDependentTS') -gt 0) { return 'task-sequences' }
            if (Test-Any 'SMS_ApplicationAssignment' 'AssignmentID' "AppModelID = $modelId") { return 'deployments' }
            $ci = @(Invoke-Query "SELECT CI_ID FROM SMS_Application WHERE ModelName = '$model'" | ForEach-Object { [string](Get-Prop $_ 'CI_ID') } | Where-Object { $_ -match $NumberPattern } | Sort-Object -Unique)
            if ($ci.Count -gt 0) {
                if (Test-Any 'SMS_AppDependenceRelation' 'FromApplicationCIID' (Get-OrList 'ToApplicationCIID' $ci -Number)) { return 'dependents' }
                if (Test-Any 'SMS_AppRelation_Flat' 'FromApplicationCIID' ('Level = 1 AND (' + (Get-OrList 'ToApplicationCIID' $ci -Number) + ')')) { return 'dependents' }
            }
            if (Test-Any 'SMS_TaskSequencePackageReference_All' 'PackageID' "ObjectID = '$model'") { return 'task-sequences' }
            if (Test-TsStepReference $model) { return 'task-sequences' }
        }
        'RemoveSupersededApplication' {
            # A superseded application is deleted after the supersedence rules of its replacements are removed, so those rules are not a use. Every
            # other use stops the delete: the nothing-else-refers-to-it rule of APP-08, read again in the same command as the delete.
            $app = @(Invoke-Query "SELECT CI_ID, ModelID, ModelName, IsExpired, NumberOfDependentTS FROM SMS_Application WHERE CI_ID = $Id") | Select-Object -First 1
            if ($null -eq $app) { return '' }
            $model = [string](Get-Prop $app 'ModelName')
            $modelId = [string](Get-Prop $app 'ModelID')
            if ($model -notmatch $ModelPattern -or $modelId -notmatch $NumberPattern) { throw 'invalid' }
            if ((Get-Prop $app 'IsExpired') -eq $true) { return 'retired-state' }
            if ([int](Get-Prop $app 'NumberOfDependentTS') -gt 0) { return 'task-sequences' }
            if (Test-Any 'SMS_ApplicationAssignment' 'AssignmentID' "AppModelID = $modelId") { return 'deployments' }
            $ci = @(Invoke-Query "SELECT CI_ID FROM SMS_Application WHERE ModelName = '$model'" | ForEach-Object { [string](Get-Prop $_ 'CI_ID') } | Where-Object { $_ -match $NumberPattern } | Sort-Object -Unique)
            if ($ci.Count -gt 0) {
                $toCi = Get-OrList 'ToApplicationCIID' $ci -Number
                if (Test-Any 'SMS_AppDependenceRelation' 'FromApplicationCIID' $toCi) { return 'dependents' }
                foreach ($rel in @(Invoke-Query ('SELECT FromApplicationCIID, RelationType FROM SMS_AppRelation_Flat WHERE Level = 1 AND (' + $toCi + ')'))) {
                    # Any relation but a supersedence (a dependency) is a use. A supersedence counts only when its replacement is in the plan.
                    if ([string](Get-Prop $rel 'RelationType') -ne '15') { return 'dependents' }
                    $fromCi = [string](Get-Prop $rel 'FromApplicationCIID')
                    if ($fromCi -notmatch $NumberPattern) { throw 'invalid' }
                    # The relation table holds a row for each revision of the replacement; an older revision is flagged retired by the site.
                    $from = @(Invoke-Query "SELECT ModelName, IsExpired, IsLatest FROM SMS_Application WHERE CI_ID = $fromCi") | Select-Object -First 1
                    if ($null -eq $from -or $script:Replacements -notcontains [string](Get-Prop $from 'ModelName')) { return 'supersedence-other' }
                    if ((Get-Prop $from 'IsLatest') -eq $true -and (Get-Prop $from 'IsExpired') -eq $true) { return 'replacement-retired' }
                }
            }
            if (Test-Any 'SMS_TaskSequencePackageReference_All' 'PackageID' "ObjectID = '$model'") { return 'task-sequences' }
            if (Test-TsStepReference $model) { return 'task-sequences' }
        }
        { $_ -in 'RemovePackage', 'RemoveBootImage', 'RemoveDriverPackage' } {
            if ($Kind -eq 'RemovePackage' -and (Test-Any 'SMS_DeploymentSummary' 'DeploymentID' "PackageID = '$Id'")) { return 'deployments' }
            if (Test-Any 'SMS_TaskSequencePackageReference_All' 'PackageID' "ObjectID = '$Id'") { return 'task-sequences' }
            if (Test-Any 'SMS_TaskSequencePackage' 'PackageID' "BootImageID = '$Id'") { return 'task-sequences' }
            if (Test-TsStepReference $Id) { return 'task-sequences' }
            if ($Kind -eq 'RemoveDriverPackage' -and @(Get-AutoApplySequenceIds).Count -gt 0) { return 'auto-apply-drivers' }
            # A program of another package that runs a program of the package first (the setting holds "<PackageID>;;<ProgramName>").
            if ($Kind -eq 'RemovePackage' -and $null -ne $t.PSObject.Properties['Scope'] -and @(Invoke-Query "SELECT PackageID FROM SMS_Program WHERE DependentProgram LIKE '$Id;;%'" | Where-Object { [string](Get-Prop $_ 'PackageID') -ne $Id }).Count -gt 0) { return 'run-first' }
        }
        'RemoveTaskSequence' {
            if (Test-Any 'SMS_DeploymentSummary' 'DeploymentID' "PackageID = '$Id'") { return 'deployments' }
            # Another task sequence that runs this one (a Run Task Sequence step); the task sequence itself does not count.
            if (@(Invoke-Query "SELECT PackageID FROM SMS_TaskSequencePackageReference_All WHERE ObjectID = '$Id'" | Where-Object { [string](Get-Prop $_ 'PackageID') -ne $Id }).Count -gt 0) { return 'task-sequences' }
            if (Test-TsStepReference $Id -ExceptSequence $Id) { return 'task-sequences' }
        }
        'RemoveAutoDeploymentRule' {
            $rule = @(Invoke-Query "SELECT AutoDeploymentID, AutoDeploymentEnabled FROM SMS_AutoDeployment WHERE AutoDeploymentID = $Id") | Select-Object -First 1
            if ($null -ne $rule -and (Get-Prop $rule 'AutoDeploymentEnabled') -ne $false) { return 'enabled' }
        }
    }
    return ''
}

# The objects behind a use that stops the delete of an application, named for the person who has to remove them first: the
# applications that supersede it or depend on it, its deployments (the collection and the deployment name), the task
# sequences. At most 8 of each kind. Never throws: a failure of this read gives an empty text and the kind of use stays.
function Get-UseDetail {
    param([string]$Use, [string]$Id)
    try {
        $app = @(Invoke-Query "SELECT CI_ID, ModelID, ModelName FROM SMS_Application WHERE CI_ID = $Id") | Select-Object -First 1
        if ($null -eq $app) { return '' }
        $model = [string](Get-Prop $app 'ModelName'); $modelId = [string](Get-Prop $app 'ModelID')
        if ($model -notmatch $ModelPattern -or $modelId -notmatch $NumberPattern) { return '' }
        $ci = @(Invoke-Query "SELECT CI_ID FROM SMS_Application WHERE ModelName = '$model'" | ForEach-Object { [string](Get-Prop $_ 'CI_ID') } | Where-Object { $_ -match $NumberPattern } | Sort-Object -Unique)
        $names = New-Object System.Collections.Generic.List[string]
        function Add-AppName([string]$AppCi, [string]$Label) {
            if ($AppCi -notmatch $NumberPattern) { return }
            $a = @(Invoke-Query "SELECT LocalizedDisplayName, ModelName, IsExpired, IsLatest, CIVersion FROM SMS_Application WHERE CI_ID = $AppCi") | Select-Object -First 1
            if ($null -eq $a) { return }
            if ((Get-Prop $a 'IsLatest') -eq $true) {
                $names.Add(('{0} {1} ({2}){3}' -f $Label, [string](Get-Prop $a 'LocalizedDisplayName'), [string](Get-Prop $a 'ModelName'), $(if ((Get-Prop $a 'IsExpired') -eq $true) { ', retired' } else { '' })))
            }
            else {
                # An old revision still holds the rule that the current revision no longer has. The site refuses the delete until that revision is gone.
                $names.Add(('{0} revision {1} of {2} ({3}), an old revision: delete the old revisions of that application (the fix of check APP-05) first' -f $Label, [string](Get-Prop $a 'CIVersion'), [string](Get-Prop $a 'LocalizedDisplayName'), [string](Get-Prop $a 'ModelName')))
            }
        }
        switch ($Use) {
            { $_ -in 'supersedence', 'supersedence-other', 'dependents', 'replacement-retired' } {
                if ($ci.Count -gt 0) {
                    foreach ($r in @(Invoke-Query ('SELECT FromApplicationCIID, ToApplicationCIID, RelationType FROM SMS_AppRelation_Flat WHERE Level = 1 AND (' + (Get-OrList 'ToApplicationCIID' $ci -Number) + ')') | Select-Object -First 30)) {
                        Add-AppName ([string](Get-Prop $r 'FromApplicationCIID')) $(if ([string](Get-Prop $r 'RelationType') -eq '15') { 'superseded by' } else { 'required by' })
                    }
                    foreach ($r in @(Invoke-Query ('SELECT FromApplicationCIID, ToApplicationCIID FROM SMS_AppRelation_Flat WHERE Level = 1 AND RelationType = 15 AND (' + (Get-OrList 'FromApplicationCIID' $ci -Number) + ')') | Select-Object -First 30)) {
                        Add-AppName ([string](Get-Prop $r 'ToApplicationCIID')) 'supersedes'
                    }
                }
            }
            'deployments' {
                foreach ($d in @(Invoke-Query "SELECT AssignmentName, TargetCollectionID FROM SMS_ApplicationAssignment WHERE AppModelID = $modelId" | Select-Object -First 8)) { $names.Add(('deployment to collection {0}' -f [string](Get-Prop $d 'TargetCollectionID'))) }
            }
            'task-sequences' {
                foreach ($r in @(Invoke-Query "SELECT PackageID FROM SMS_TaskSequencePackageReference_All WHERE ObjectID = '$model'" | Select-Object -First 8)) { $names.Add(('task sequence {0}' -f [string](Get-Prop $r 'PackageID'))) }
            }
        }
        $list = @($names | Select-Object -Unique | Select-Object -First 8)
        if ($list.Count -eq 0) { return '' }
        return ('Blocking objects: ' + ($list -join '; ') + '.')
    }
    catch { return '' }
}

# Where the serializer of application documents was loaded from. It must be the one of the console: the
# folder of the ConfigurationManager module, and the same major and minor version. A serializer from
# anywhere else is not used to edit a document.
function Test-Serializer {
    param($Serializer)
    if ($null -eq $Serializer) { $script:Context = 'the type SccmSerializer is not loaded in this session'; return 'serializer' }
    $path = [string]$Serializer.Assembly.Location
    $modules = @(Get-Module -Name ConfigurationManager)
    if (-not $path -or $modules.Count -eq 0) { $script:Context = ('serializer assembly path [{0}], ConfigurationManager modules loaded: {1}' -f $path, $modules.Count); return 'serializer' }
    $folder = Split-Path -Path $path -Parent
    # The console keeps the serializer in its bin folder. A module that PowerShell loads on its own (a cmdlet name looked up before an
    # import, as the ConfigMgr session does) is the one in bin\ConfigurationManager, one folder below the serializer; the module of an
    # explicit import of bin\ConfigurationManager.psd1 has the bin folder itself. Both are the console.
    $module = $null
    foreach ($candidate in $modules) {
        $base = [string]$candidate.ModuleBase
        $console = if ($base -and (Split-Path -Path $base -Leaf) -eq 'ConfigurationManager') { Split-Path -Path $base -Parent } else { '' }
        if ($folder -eq $base -or ($console -and $folder -eq $console)) { $module = $candidate; break }
    }
    if ($null -eq $module) { $script:Context = ('the serializer was loaded from [{0}], the ConfigurationManager module folder(s): [{1}]' -f $folder, (($modules | ForEach-Object { [string]$_.ModuleBase }) -join '; ')); return 'serializer' }
    $a = ([string](Get-Item -LiteralPath $path).VersionInfo.FileVersion) -split '\.'
    $m = ([string]$module.Version) -split '\.'
    if ($a.Count -lt 2 -or $m.Count -lt 2 -or $a[0] -ne $m[0] -or $a[1] -ne $m[1]) { $script:Context = ('the serializer version is {0}, the module version is {1}' -f ($a -join '.'), ($m -join '.')); return 'serializer' }
    return ''
}

# An application document as a sorted list of one line for each element: path, attributes (the Version
# attribute left out, because each write raises it) and the text of a leaf. Formatting, namespace
# declarations, the order of siblings and an empty Supersedes container do not count.
function ConvertTo-DocumentLine {
    param([string]$Xml, [string[]]$WithoutRuleId = @())
    $doc = New-Object System.Xml.XmlDocument
    $doc.LoadXml($Xml)
    foreach ($id in $WithoutRuleId) {
        foreach ($rule in @($doc.SelectNodes("//*[local-name()='DeploymentTypeRule'][@id='$($id -replace "'", '')']"))) { [void]$rule.ParentNode.RemoveChild($rule) }
    }
    $lines = New-Object System.Collections.Generic.List[string]
    $walk = $null
    $walk = {
        param($node, [string]$path)
        foreach ($child in $node.ChildNodes) {
            if ($child.NodeType -ne 'Element') { continue }
            $attrs = (@($child.Attributes | Where-Object { $_.Name -ne 'Version' -and $_.Name -notlike 'xmlns*' } | ForEach-Object { '{0}={1}' -f $_.Name, $_.Value } | Sort-Object) -join ',')
            $hasChild = $false
            foreach ($g in $child.ChildNodes) { if ($g.NodeType -eq 'Element') { $hasChild = $true } }
            if ($child.LocalName -eq 'Supersedes' -and -not $hasChild) { continue }
            $lines.Add(('{0}/{1}[{2}]={3}' -f $path, $child.LocalName, $attrs, $(if ($hasChild) { '' } else { $child.InnerText.Trim() })))
            & $walk $child ('{0}/{1}' -f $path, $child.LocalName)
        }
    }
    & $walk $doc.DocumentElement ''
    return @($lines | Sort-Object)
}

# The number of differences between two documents once the named supersedence rules are taken out of the
# first one. Zero means the second document is the first one without those rules and nothing else.
function Get-DocumentDifferenceCount {
    param([string]$Before, [string]$After, [string[]]$RemovedRuleId)
    $left = New-Object 'System.Collections.Generic.Dictionary[string,int]'
    foreach ($l in @(ConvertTo-DocumentLine -Xml $Before -WithoutRuleId $RemovedRuleId)) { if ($left.ContainsKey($l)) { $left[$l]++ } else { $left[$l] = 1 } }
    $count = 0
    foreach ($l in @(ConvertTo-DocumentLine -Xml $After)) { if ($left.ContainsKey($l) -and $left[$l] -gt 0) { $left[$l]-- } else { $count++ } }
    foreach ($k in $left.Keys) { $count += $left[$k] }
    return $count
}

# Removes the supersedence rules of one application that point at a deleted application. The cmdlet
# Set-CMApplicationSupersedence -RemoveSupersedence needs the superseded application and its deployment
# type, which a deleted application no longer has, so the application document is edited with the
# serializer of the console and written back. The serializer must be the one of the console, and the
# edited document may differ from the original only by the removed rules: otherwise nothing is written.
# The application is read again afterwards and must read back the same way. No file of the removed data
# is written. Returns the note about the old revisions; empty when they were not asked for.
function Edit-BrokenSupersedence {
    param([string]$Model, [string]$Reference)
    $script:Step = ('Get-CMApplication -ModelName {0}' -f $Model)
    $app = @(Get-CMApplication -ModelName $Model -ErrorAction Stop) | Select-Object -First 1
    if ($null -eq $app) { throw 'not-found' }
    $scope, $logical = $Reference -split '/', 2
    $serializer = 'Microsoft.ConfigurationManagement.ApplicationManagement.Serialization.SccmSerializer' -as [type]
    $script:Step = 'Check the serializer of application documents'
    $problem = Test-Serializer $serializer
    if ($problem -ne '') { throw 'serializer' }
    $script:Step = ('Read the application document of {0} with SccmSerializer.DeserializeFromString' -f $Model)
    $original = [string]$app.SDMPackageXML
    $object = $serializer::DeserializeFromString($original, $true)
    $removed = New-Object System.Collections.Generic.List[string]
    foreach ($dt in $object.DeploymentTypes) {
        # A copy first: the collection changes while a rule is removed. foreach, not @(): an array subexpression over
        # a generic collection of objects can throw "Argument types do not match".
        $copy = New-Object System.Collections.ArrayList
        foreach ($rule in $dt.Supersedes) { [void]$copy.Add($rule) }
        foreach ($rule in $copy) {
            $e = $rule.Expression
            if ($null -ne $e -and $null -ne $e.PSObject.Properties['ApplicationLogicalName'] -and [string]$e.ApplicationAuthoringScopeId -eq $scope -and [string]$e.ApplicationLogicalName -eq $logical) {
                $removed.Add([string]$rule.RuleId)
                [void]$dt.Supersedes.Remove($rule)
            }
        }
    }
    if ($removed.Count -eq 0) { $script:Context = ('the application document of {0} holds no supersedence rule for {1}' -f $Model, $Reference); throw 'not-found' }
    $script:Step = 'SccmSerializer.SerializeToString of the edited document'
    $edited = [string]$serializer::SerializeToString($object, $true)
    $differences = Get-DocumentDifferenceCount -Before $original -After $edited -RemovedRuleId $removed.ToArray()
    if ($differences -gt 0) { $script:Context = ('the edited document differs from the original in {0} lines beyond the {1} removed rule(s)' -f $differences, $removed.Count); throw 'document' }
    $script:Step = ('Write the application document of {0} (IResultObject.Put), {1} rule(s) removed' -f $Model, $removed.Count)
    $app.SDMPackageXML = $edited
    [void]$app.Put()
    $script:Step = ('Read {0} again after the write' -f $Model)
    $after = @(Get-CMApplication -ModelName $Model -ErrorAction Stop) | Select-Object -First 1
    if ($null -eq $after) { $script:Context = 'the application is gone after the write'; throw 'readback' }
    try { if ((Get-DocumentDifferenceCount -Before $original -After ([string]$after.SDMPackageXML) -RemovedRuleId $removed.ToArray()) -gt 0) { $script:Context = 'the document read back differs from the original without the removed rules'; throw 'readback' } }
    catch { throw 'readback' }
    return $after
}

# A retired application cannot be changed: the site accepts the write and keeps the old document (the read-back then differs). The rules of a
# retired application are removed the way APP-07 does it: reinstate the application, change it, retire it again. Invoke-Apply refused an
# application that has a deployment, so nothing deploys while it is active. The retire runs also when the change fails.
function Remove-BrokenSupersedence {
    param([string]$Model, [string]$Reference)
    $script:Step = ('Get-CMApplication -ModelName {0}' -f $Model)
    $current = @(Get-CMApplication -ModelName $Model -ErrorAction Stop) | Select-Object -First 1
    if ($null -eq $current) { throw 'not-found' }
    $reinstated = $false
    if ([bool]$current.IsExpired) {
        $script:Step = ('Resume-CMApplication {0} (reinstate the retired application to change it)' -f $Model)
        Resume-CMApplication -InputObject $current -ErrorAction Stop
        $reinstated = $true
    }
    $failure = $null; $after = $null
    try { $after = Edit-BrokenSupersedence -Model $Model -Reference $Reference }
    catch { $failure = $_ }
    if ($reinstated) {
        try {
            $script:Step = ('Suspend-CMApplication {0} (retire the application again)' -f $Model)
            Suspend-CMApplication -InputObject (@(Get-CMApplication -ModelName $Model -ErrorAction Stop) | Select-Object -First 1) -ErrorAction Stop
            $again = @(Get-CMApplication -ModelName $Model -ErrorAction Stop) | Select-Object -First 1
            if ($null -eq $again -or -not [bool]$again.IsExpired) { throw 'retire' }
        }
        catch { $script:Context = ('retiring the application again failed: ' + [string]$_.Exception.Message); throw 'retire' }
    }
    if ($null -ne $failure) { throw $failure }
    $script:Step = ('Delete the old revisions of {0}' -f $Model)
    return Remove-OldRevision (@(Get-CMApplication -ModelName $Model -ErrorAction Stop) | Select-Object -First 1)
}

# The old revisions of one application, older than its current revision, when the plan asked for it. The site
# refuses a revision that another object still uses: that revision stays, and the run does not fail. Returns the
# note about the revisions; empty when they were not asked for.
function Remove-OldRevision {
    param($After)
    if ($DeleteRevisions -ne '1') { return '' }
    $deleted = 0; $kept = New-Object System.Collections.Generic.List[string]
    $newest = [int]$After.CIVersion
    foreach ($rev in @(Get-CMApplicationRevisionHistory -Id ([int]$After.CI_ID) -ErrorAction SilentlyContinue | ForEach-Object { [int]$_.CIVersion } | Sort-Object -Unique)) {
        if ($rev -ge $newest) { continue }
        try { Remove-CMApplicationRevisionHistory -Id ([int]$After.CI_ID) -Revision $rev -Force -ErrorAction Stop; $deleted++ }
        catch { $kept.Add([string]$rev) }
    }
    if ($kept.Count -eq 0) { return ('{0} old revision(s) deleted.' -f $deleted) }
    return ('{0} old revision(s) deleted. Kept because another object uses them: {1}.' -f $deleted, ($kept -join ', '))
}

# Removes the supersedence rules or the dependencies of one application that name one retired application. Both
# applications exist, so the supported cmdlets do the removal: Set-CMApplicationSupersedence -RemoveSupersedence and
# Remove-CMDeploymentTypeDependency. The application is read again afterwards and must no longer name the target.
function Remove-RetiredRelation {
    param([string]$Model, [string]$Reference, [string]$RelationKind)
    $app = @(Get-CMApplication -ModelName $Model -ErrorAction Stop) | Select-Object -First 1
    $target = @(Get-CMApplication -ModelName $Reference -ErrorAction Stop) | Select-Object -First 1
    if ($null -eq $app -or $null -eq $target) { throw 'not-found' }
    # SUP-04 and DEP-04: the target is retired. APP-07: the application is retired and the target is not.
    if ($Kind -eq 'ClearRetiredApplicationRules') { if (-not [bool]$app.IsExpired -or [bool]$target.IsExpired) { throw 'invalid' } }
    elseif (-not [bool]$target.IsExpired) { throw 'invalid' }
    $removed = 0
    # A retired application cannot be changed: Set-CMApplicationSupersedence and Remove-CMDeploymentTypeDependency run without an error
    # and change nothing. APP-07 reinstates the application, makes the change and retires it again. Invoke-Apply refused an
    # application that has a deployment, so nothing deploys while it is active. The retire runs also when the change fails.
    $reinstated = $false
    if ($Kind -eq 'ClearRetiredApplicationRules') {
        $script:Step = ('Resume-CMApplication {0} (reinstate the retired application to change it)' -f $Model)
        Resume-CMApplication -InputObject $app -ErrorAction Stop
        $reinstated = $true
    }
    $failure = $null
    try {
        if ($RelationKind -eq 'Supersedes') {
            # Each change makes a new revision with new identifiers, so the pair is read again for each removal.
            for ($i = 0; $i -lt 20; $i++) {
                $current = @(Get-CMApplication -ModelName $Model -ErrorAction Stop) | Select-Object -First 1
                $to = @(Get-CMApplication -ModelName $Reference -ErrorAction Stop) | Select-Object -First 1
                if ($null -eq $current -or $null -eq $to) { throw 'not-found' }
                $p = @(Invoke-CMWmiQuery -Query ('SELECT FromDeploymentTypeCIID, ToDeploymentTypeCIID FROM SMS_AppRelation_Flat WHERE Level = 1 AND RelationType = 15 AND FromApplicationCIID = {0} AND ToApplicationCIID = {1}' -f [int]$current.CI_ID, [int]$to.CI_ID) -ErrorAction Stop) | Select-Object -First 1
                if ($null -eq $p) { break }
                $script:Step = ('Set-CMApplicationSupersedence -RemoveSupersedence: {0} (CI {1}) no longer supersedes {2} (CI {3})' -f $Model, [int]$current.CI_ID, $Reference, [int]$to.CI_ID)
                Set-CMApplicationSupersedence -Id ([int]$current.CI_ID) -CurrentDeploymentTypeId ([int](Get-Prop $p 'FromDeploymentTypeCIID')) -SupersededApplicationId ([int]$to.CI_ID) -OldDeploymentTypeId ([int](Get-Prop $p 'ToDeploymentTypeCIID')) -RemoveSupersedence -Force -ErrorAction Stop
                $removed++
            }
        }
        else {
            $current = @(Get-CMApplication -ModelName $Model -ErrorAction Stop) | Select-Object -First 1
            foreach ($dt in @(Get-CMDeploymentType -InputObject $current -ErrorAction Stop)) {
                foreach ($g in @(Get-CMDeploymentTypeDependencyGroup -InputObject $dt -ErrorAction Stop)) {
                    foreach ($d in @(Get-CMDeploymentTypeDependency -InputObject $g -ErrorAction Stop)) {
                        if ([string]$d.AppModelName -ne $Reference) { continue }
                        $script:Step = ('Remove-CMDeploymentTypeDependency: {0} no longer depends on {1}' -f $Model, $Reference)
                        Remove-CMDeploymentTypeDependency -InputObject $g -DeploymentTypeDependency $d -Force -ErrorAction Stop
                        $removed++
                    }
                }
            }
        }
    }
    catch { $failure = $_ }
    if ($reinstated) {
        try {
            $script:Step = ('Suspend-CMApplication {0} (retire the application again)' -f $Model)
            Suspend-CMApplication -InputObject (@(Get-CMApplication -ModelName $Model -ErrorAction Stop) | Select-Object -First 1) -ErrorAction Stop
            $again = @(Get-CMApplication -ModelName $Model -ErrorAction Stop) | Select-Object -First 1
            if ($null -eq $again -or -not [bool]$again.IsExpired) { throw 'retire' }
        }
        catch { $script:Context = ('retiring the application again failed: ' + [string]$_.Exception.Message); throw 'retire' }
    }
    if ($null -ne $failure) { throw $failure }
    if ($removed -eq 0) { $script:Context = ('no {0} of {1} on {2} was found to remove' -f $RelationKind, $Model, $Reference); throw 'not-found' }
    $left = if ($RelationKind -eq 'Supersedes') { @(Get-SupersedenceRule $Model | Where-Object { $_[4] -eq $Reference }).Count } else { @(Get-DependencyRule $Model | Where-Object { $_[3] -eq $Reference }).Count }
    if ($left -gt 0) { $script:Context = ('{0} rule(s) of {1} on {2} still read back' -f $left, $Model, $Reference); throw 'readback' }
    $after = @(Get-CMApplication -ModelName $Model -ErrorAction Stop) | Select-Object -First 1
    if ($null -eq $after) { throw 'readback' }
    return Remove-OldRevision $after
}

# APP-08: removes the supersedence rule of each replacement with the supported cmdlet, deletes the old revisions of each
# replacement when the plan asked for it, and deletes the superseded application. Get-InUse found nothing that refers to the
# application before this runs. A delete that the site refuses after the rules are gone is reported, after the revision cleanup.
function Remove-SupersededApplication {
    param([string]$Id, [string]$Model)
    if ($Model -notmatch $ModelPattern -or $Model -notlike '*/Application_*') { throw 'invalid' }
    $app = @(Get-CMApplication -ModelName $Model -ErrorAction Stop) | Select-Object -First 1
    if ($null -eq $app -or [string]$app.CI_ID -ne $Id) { throw 'not-found' }
    $changed = New-Object System.Collections.Generic.List[string]
    $removed = 0
    # Each change makes a new revision of the replacement with new identifiers, so the pair is read again for each removal.
    for ($i = 0; $i -lt 20; $i++) {
        # The relation table holds a row for each revision of the replacement: only the row of the current revision is changed.
        $p = $null; $from = $null
        foreach ($row in @(Invoke-CMWmiQuery -Query ('SELECT FromApplicationCIID, FromDeploymentTypeCIID, ToDeploymentTypeCIID FROM SMS_AppRelation_Flat WHERE Level = 1 AND RelationType = 15 AND ToApplicationCIID = {0}' -f [int]$app.CI_ID) -ErrorAction Stop)) {
            $candidate = @(Invoke-Query ('SELECT ModelName, IsExpired, IsLatest FROM SMS_Application WHERE CI_ID = {0}' -f [int](Get-Prop $row 'FromApplicationCIID'))) | Select-Object -First 1
            if ($null -ne $candidate -and (Get-Prop $candidate 'IsLatest') -eq $true) { $p = $row; $from = $candidate; break }
        }
        if ($null -eq $p) { break }
        $fromCi = [int](Get-Prop $p 'FromApplicationCIID')
        if ((Get-Prop $from 'IsExpired') -eq $true) { throw 'invalid' }
        $script:Step = ('Set-CMApplicationSupersedence -RemoveSupersedence: replacement CI {0} no longer supersedes {1} (CI {2})' -f $fromCi, $Model, [int]$app.CI_ID)
        Set-CMApplicationSupersedence -Id $fromCi -CurrentDeploymentTypeId ([int](Get-Prop $p 'FromDeploymentTypeCIID')) -SupersededApplicationId ([int]$app.CI_ID) -OldDeploymentTypeId ([int](Get-Prop $p 'ToDeploymentTypeCIID')) -RemoveSupersedence -Force -ErrorAction Stop
        $removed++
        $fromModel = [string](Get-Prop $from 'ModelName')
        if ($fromModel -and -not $changed.Contains($fromModel)) { $changed.Add($fromModel) }
    }
    if ($removed -eq 0) { throw 'not-found' }
    foreach ($row in @(Invoke-CMWmiQuery -Query ('SELECT FromApplicationCIID FROM SMS_AppRelation_Flat WHERE Level = 1 AND RelationType = 15 AND ToApplicationCIID = {0}' -f [int]$app.CI_ID) -ErrorAction Stop)) {
        $left = @(Invoke-Query ('SELECT CI_ID FROM SMS_Application WHERE IsLatest = 1 AND CI_ID = {0}' -f [int](Get-Prop $row 'FromApplicationCIID'))).Count
        if ($left -gt 0) { throw 'readback' }
    }
    $deleteError = $null
    $script:Step = ('Remove-CMApplication -Id {0} ({1}) after the supersedence rules were removed' -f [int]$app.CI_ID, $Model)
    try { Remove-CMApplication -Id ([int]$app.CI_ID) -Force -ErrorAction Stop }
    catch { $deleteError = $_ }
    $notes = New-Object System.Collections.Generic.List[string]
    foreach ($m in $changed) {
        $after = @(Get-CMApplication -ModelName $m -ErrorAction Stop) | Select-Object -First 1
        if ($null -eq $after) { continue }
        $note = Remove-OldRevision $after
        if ($note) { $notes.Add(('{0}: {1}' -f [string]$after.LocalizedDisplayName, $note)) }
    }
    $script:Note = ($notes -join ' ')
    if ($null -ne $deleteError) { throw $deleteError }
}

function Invoke-Apply {
    $t = ConvertFrom-Json -InputObject $Target
    $out = [ordered]@{ Kind = 'Applied'; Status = 'failed'; Failure = ''; Note = ''; Detail = '' }
    $use = ''
    try {
        $ErrorActionPreference = 'Stop'
        $id = [string]$t.Id
        $pattern = switch ($Kind) {
            { $_ -in 'RemoveApplication', 'RemoveAutoDeploymentRule', 'RemoveSupersededApplication' } { $NumberPattern }
            { $_ -in 'RemovePackage', 'RemoveCollection', 'RemoveBootImage', 'RemoveDriverPackage', 'RemoveTaskSequence' } { $IdPattern }
            default { '' }
        }
        if ($Kind -eq 'RemoveSupersededApplication') { $script:Replacements = @(([string]$t.Replacements) -split ',' | Where-Object { $_ -match $ModelPattern }) }
        if ($pattern) {
            if ($id -notmatch $pattern -or ($Kind -eq 'RemoveCollection' -and $id -like 'SMS*')) { throw 'invalid' }
            $script:Step = ('Read what uses the object {0} before the {1} delete (Get-InUse)' -f $id, $Kind)
            $use = Get-InUse $id
        }
        if ($Kind -eq 'ClearBrokenSupersedence') {
            $reference = [string]$t.ReferencedModel
            if ($id -notmatch $ModelPattern -or $reference -notmatch $ModelPattern -or $reference -notlike '*/Application_*') { throw 'invalid' }
            # A missing application is proof of a deletion only when the account sees every application: the scope is asked again here, in the
            # same command as the write. A query that fails throws, so it is never taken as a deleted application. The reference counts as
            # broken only while the referenced application is gone.
            $limit = [string](Get-ScopeLimit)
            if ($limit) { $use = 'scope-limited'; $out.Detail = $limit }
            elseif ($null -ne (@(Get-CMApplication -ModelName $reference -ErrorAction Stop) | Select-Object -First 1)) { $use = 'supersedence-target' }
            else {
                # A retired application is reinstated for a moment to change it, so it is not changed while it has a deployment.
                $self = @(Get-CMApplication -ModelName $id -ErrorAction Stop) | Select-Object -First 1
                if ($null -eq $self) { throw 'not-found' }
                if ([bool]$self.IsExpired) {
                    if ([string]$self.ModelID -notmatch $NumberPattern) { throw 'invalid' }
                    if (Test-Any 'SMS_ApplicationAssignment' 'AssignmentID' ('AppModelID = ' + [string]$self.ModelID)) { $use = 'deployed' }
                }
            }
        }
        if ($Kind -eq 'ClearRetiredApplicationRules') {
            $reference = [string]$t.ReferencedModel
            if ($id -notmatch $ModelPattern -or $reference -notmatch $ModelPattern -or $reference -notlike '*/Application_*' -or [string]$t.RelationKind -notin 'Supersedes', 'DependsOn') { throw 'invalid' }
            # The rules count as those of a retired application only while it is retired and the target is not.
            $self = @(Get-CMApplication -ModelName $id -ErrorAction Stop) | Select-Object -First 1
            $now = @(Get-CMApplication -ModelName $reference -ErrorAction Stop) | Select-Object -First 1
            if ($null -eq $self -or $null -eq $now) { throw 'not-found' }
            if (-not [bool]$self.IsExpired -or [bool]$now.IsExpired) { $use = 'retired-state' }
            elseif ([string]$self.ModelID -notmatch $NumberPattern) { throw 'invalid' }
            elseif (Test-Any 'SMS_ApplicationAssignment' 'AssignmentID' ('AppModelID = ' + [string]$self.ModelID)) { $use = 'deployed' }
        }
        if ($Kind -eq 'ClearRetiredRelation') {
            $reference = [string]$t.ReferencedModel
            if ($id -notmatch $ModelPattern -or $reference -notmatch $ModelPattern -or $reference -notlike '*/Application_*' -or [string]$t.RelationKind -notin 'Supersedes', 'DependsOn') { throw 'invalid' }
            # The relation counts as one to a retired application only while the target is retired.
            $now = @(Get-CMApplication -ModelName $reference -ErrorAction Stop) | Select-Object -First 1
            if ($null -ne $now -and -not [bool]$now.IsExpired) { $use = 'retired-target' }
        }
        if ($Kind -in 'RemovePackage', 'RemoveTaskSequence' -and -not $use -and $null -ne $t.PSObject.Properties['Scope'] -and [string]$t.Scope -in 'Package', 'TaskSequencePackage') {
            # PKG-02 needs every program of every package, and TSQ-07 every task sequence: an account with a limited scope does not see a program
            # or a task sequence that uses the object. Only a write that carries the Scope key asks; the other deletes run as before.
            $limit = [string](Get-ScopeLimit -Type ([string]$t.Scope))
            if ($limit) { $use = 'scope-limited'; $out.Detail = $limit }
        }
        if ($use) { $out.Status = 'in-use'; $out.Failure = $use; if ($Kind -in 'RemoveApplication', 'RemoveSupersededApplication') { $out.Detail = Get-UseDetail $use $id } }
        else {
            $script:Step = ('{0} on {1}' -f $Kind, $id)
            switch ($Kind) {
                'RemoveApplication' { Remove-CMApplication -Id ([int]$id) -Force }
                'RemoveApplicationDeployment' { if ($id -notmatch $GuidPattern) { throw 'invalid' }; Remove-CMApplicationDeployment -DeploymentId $id -Force }
                'RemoveApplicationRevisionHistory' { if ($id -notmatch $NumberPattern -or [string]$t.Revision -notmatch $NumberPattern) { throw 'invalid' }; Remove-CMApplicationRevisionHistory -Id ([int]$id) -Revision ([int]$t.Revision) -Force }
                'RemovePackage' { Remove-CMPackage -Id $id -Force }
                'RemoveCollection' { Remove-CMCollection -Id $id -Force }
                'RemoveDevice' { if ($id -notmatch $NumberPattern) { throw 'invalid' }; Remove-CMDevice -ResourceId ([int]$id) -Force }
                'RemoveBootImage' { Remove-CMBootImage -Id $id -Force }
                'RemoveDriverPackage' { Remove-CMDriverPackage -Id $id -Force }
                'RemoveTaskSequence' { Remove-CMTaskSequence -TaskSequencePackageId $id -Force }
                'RemoveAutoDeploymentRule' { Remove-CMSoftwareUpdateAutoDeploymentRule -Id ([int]$id) -Force }
                'RemoveMaintenanceWindow' {
                    $window = [string]$t.WindowId
                    if ($id -notmatch $IdPattern -or $window -notmatch $GuidPattern) { throw 'invalid' }
                    # Remove-CMMaintenanceWindow matches every window whose name contains the given name,
                    # so the window is removed from the settings instance by its ServiceWindowID. The
                    # embedded array of a result object is replaced only through SetArrayItems; assigning
                    # the property fails in the adapter.
                    $settings = @(Invoke-CMWmiQuery -Query "SELECT * FROM SMS_CollectionSettings WHERE CollectionID = '$id'" -ErrorAction Stop) | Select-Object -First 1
                    if ($null -eq $settings) { throw 'No object corresponds to the specified parameters.' }
                    $settings.Get()
                    $items = @($settings.GetArrayItems('ServiceWindows'))
                    $keep = New-Object 'System.Collections.Generic.List[Microsoft.ConfigurationManagement.ManagementProvider.IResultObject]'
                    foreach ($item in $items) { if (([string]$item['ServiceWindowID'].StringValue).ToUpperInvariant() -ne $window.ToUpperInvariant()) { $keep.Add($item) } }
                    if ($keep.Count -eq $items.Count) { throw 'No object corresponds to the specified parameters.' }
                    $settings.SetArrayItems('ServiceWindows', $keep)
                    $settings.Put() | Out-Null
                }
                'SetCollectionRefreshType' {
                    if ($id -notmatch $IdPattern -or $id -like 'SMS*' -or [string]$t.RefreshType -notin 'Continuous', 'Manual') { throw 'invalid' }
                    Set-CMCollection -CollectionId $id -RefreshType ([string]$t.RefreshType)
                }
                'SetApplication' { if ($id -notmatch $ModelPattern) { throw 'invalid' }; Set-CMApplication -ModelName $id -AutoInstall $true }
                'SetSiteMaintenanceTask' {
                    $site = [string](Get-Location).Drive.Name
                    if (-not $id) { throw 'invalid' }
                    Set-CMSiteMaintenanceTask -SiteCode $site -Name $id -Enabled $true
                }
                'RunAutoDeploymentRule' { if ($id -notmatch $NumberPattern) { throw 'invalid' }; Invoke-CMSoftwareUpdateAutoDeploymentRule -Id ([int]$id) | Out-Null }
                'ClearBrokenSupersedence' { $out.Note = Remove-BrokenSupersedence -Model $id -Reference ([string]$t.ReferencedModel) }
                { $_ -in 'ClearRetiredRelation', 'ClearRetiredApplicationRules' } { $out.Note = Remove-RetiredRelation -Model $id -Reference ([string]$t.ReferencedModel) -RelationKind ([string]$t.RelationKind) }
                'RemoveSupersededApplication' { Remove-SupersededApplication -Id $id -Model ([string]$t.ModelName); $out.Note = [string]$script:Note }
                default { throw 'unsupported' }
            }
            $out.Status = 'done'
        }
    }
    catch {
        $message = [string]$_.Exception.Message
        $out.Failure = if ($message -in 'invalid', 'unsupported', 'not-found', 'serializer', 'document', 'readback', 'retire') { $message } else { Get-FailureKind $_ }
        $out.Detail = Get-FailureDetail $_
        # The site refused a delete because another object refers to the application: name the objects that do, so the result is exact.
        if ($Kind -in 'RemoveApplication', 'RemoveSupersededApplication' -and $out.Failure -eq 'referenced') {
            $blockers = Get-UseDetail 'dependents' ([string]$t.Id)
            if (-not $blockers) { $blockers = Get-UseDetail 'task-sequences' ([string]$t.Id) }
            if (-not $blockers) { $blockers = Get-UseDetail 'deployments' ([string]$t.Id) }
            if ($blockers) { $out.Detail = $out.Detail + ' ' + $blockers }
        }
        if ($Kind -eq 'RemoveSupersededApplication') { $out.Note = [string]$script:Note }
    }
    finally { $ErrorActionPreference = 'Continue' }
    [pscustomobject]$out
}

if (-not (Test-SessionConnection)) {
    [pscustomobject]@{ Kind = 'Connection'; Same = $false }
}
else {
    switch ($Operation) {
        'Read' { Invoke-Read }
        'State' { Invoke-State }
        'Apply' { Invoke-Apply }
    }
}
