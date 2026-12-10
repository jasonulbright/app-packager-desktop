param(
    [ValidateSet('Deployments', 'Content', 'DistributionPoints', 'SiteHealth', 'Inventory')][string]$Operation,
    [ValidateRange(1, 10000000)][int]$MaxRows = 100000,
    [string]$ExpectSite = '',
    [string]$ExpectProvider = ''
)

# Read only: every provider call is a SELECT through Invoke-CMWmiQuery. No value from the caller
# reaches WQL text. Every value leaves the session as text in a fixed column order; a time leaves
# as the clock value the provider returns, unconverted. A failure leaves as its kind only; the
# provider's error text never leaves the session.

$CMPSSuppressFastNotUsedCheck = $true
$Invariant = [System.Globalization.CultureInfo]::InvariantCulture
$BlockSize = 1000
$script:Queries = 0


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
    if ($Value -is [datetime]) { return $Value.ToString('yyyy-MM-ddTHH:mm:ss', $Invariant) }
    if ($Value -is [bool]) { if ($Value) { return 'True' } else { return 'False' } }
    if ($Value -is [System.Array]) { return (@($Value | ForEach-Object { ConvertTo-Text $_ }) -join '|') }
    return [string]::Format($Invariant, '{0}', $Value)
}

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

# One bulk query. The rows stream through the pipeline: a row past the cap is counted and dropped at
# once, so the session holds at most the cap of converted rows. The provider still enumerates every
# row of the class, so the cap limits the memory and the output, not the provider read.
function Read-Set {
    param([string]$Name, [string]$Class, [string[]]$Columns, [string]$Where = '')
    $query = 'SELECT ' + ($Columns -join ', ') + ' FROM ' + $Class
    if ($Where) { $query += ' WHERE ' + $Where }
    $script:Queries++
    $rows = New-Object System.Collections.Generic.List[object]
    $counter = @{ Total = 0 }
    Invoke-CMWmiQuery -Option Fast -Query $query -ErrorAction Stop | ForEach-Object {
        if ($null -ne $_) {
            $counter.Total++
            if ($rows.Count -lt $MaxRows) { $o = $_; $rows.Add([string[]]@(foreach ($c in $Columns) { ConvertTo-Text (Get-Prop $o $c) })) }
        }
    }
    Write-Set $Name $Columns $rows.ToArray() $counter.Total
}

function Get-FailureKind {
    param([System.Management.Automation.ErrorRecord]$Record)
    $e = $Record.Exception
    while ($null -ne $e.InnerException) { $e = $e.InnerException }
    $text = [string]$Record.Exception.Message
    if ($e -is [System.UnauthorizedAccessException] -or $text -match 'denied|0x80041003|0x80070005') { return 'access' }
    if ($text -match 'Invalid class|Invalid query|Invalid column|not found') { return 'not-found' }
    if ($text -match 'timed out|timeout|Error waiting for query') { return 'timeout' }
    return 'error'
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

# The session can reconnect between two commands, so a caller that names a site and provider gets
# nothing from a session on another one.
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

function Read-Inventory {
    $applications = @(Get-CMApplication -ErrorAction Stop)
    $script:Queries++
    $packages = @(Get-CMPackage -PackageType RegularPackage -Fast -ErrorAction Stop)
    $script:Queries++
    $taskSequences = @(Get-CMTaskSequence -Fast -ErrorAction Stop)
    $script:Queries++
    $contentInfo = @(Invoke-CMWmiQuery -Option Fast -Query 'SELECT ObjectID, ObjectType, SourceSize FROM SMS_ObjectContentInfo WHERE ObjectType = 0 OR ObjectType = 4 OR ObjectType = 512' -ErrorAction Stop)
    $script:Queries++
    $assignments = @(Invoke-CMWmiQuery -Option Fast -Query 'SELECT AppModelID, CollectionName, TargetCollectionID FROM SMS_ApplicationAssignment' -ErrorAction Stop)
    $script:Queries++
    $advertisements = @(Invoke-CMWmiQuery -Option Fast -Query 'SELECT PackageID, CollectionID FROM SMS_Advertisement' -ErrorAction Stop)
    $script:Queries++
    $collections = @(Invoke-CMWmiQuery -Option Fast -Query 'SELECT CollectionID, Name FROM SMS_Collection' -ErrorAction Stop)
    $script:Queries++
    $dependencies = @(Invoke-CMWmiQuery -Option Fast -Query 'SELECT DependentCollectionID, RelationshipType, SourceCollectionID FROM SMS_CollectionDependencies' -ErrorAction Stop)
    $script:Queries++

    $collectionNames = @{}
    foreach ($collection in $collections) {
        $id = [string](Get-Prop $collection 'CollectionID')
        if ($id) { $collectionNames[$id] = [string](Get-Prop $collection 'Name') }
    }
    $sizes = @{}
    foreach ($content in $contentInfo) {
        $id = [string](Get-Prop $content 'ObjectID')
        if (-not $id) { continue }
        $sizes[(('{0}|{1}' -f [int](Get-Prop $content 'ObjectType'), $id))] = [string](Get-Prop $content 'SourceSize')
    }
    $appLocations = @{}
    foreach ($app in $applications) {
        $model = [string](Get-Prop $app 'ModelName')
        $xmlText = [string](Get-Prop $app 'SDMPackageXML')
        if (-not $model -or -not $xmlText) { continue }
        $xml = [xml]$xmlText
        foreach ($node in $xml.SelectNodes('//*[local-name()="Content"]/*[local-name()="Location"]')) {
            $location = [string]$node.InnerText
            if (-not $location) { continue }
            $appLocations[$model] = @($appLocations[$model]) + $location
        }
    }
    $appReferences = @{}
    foreach ($assignment in $assignments) {
        $modelId = Get-Prop $assignment 'AppModelID'
        if ($null -eq $modelId) { continue }
        $modelId = [string]$modelId
        $id = [string](Get-Prop $assignment 'TargetCollectionID')
        $name = [string](Get-Prop $assignment 'CollectionName')
        if (-not $name -and $id) { $name = [string]$collectionNames[$id] }
        $suffix = if ($id) { ' [' + $id + ']' } else { '' }
        $appReferences[$modelId] = @($appReferences[$modelId]) + ('Application deployment: {0}{1}' -f $name, $suffix)
    }
    $packageReferences = @{}
    foreach ($advertisement in $advertisements) {
        $packageId = [string](Get-Prop $advertisement 'PackageID')
        if (-not $packageId) { continue }
        $id = [string](Get-Prop $advertisement 'CollectionID')
        $name = [string]$collectionNames[$id]
        $suffix = if ($id) { ' [' + $id + ']' } else { '' }
        $packageReferences[$packageId] = @($packageReferences[$packageId]) + ('Package deployment: {0}{1}' -f $name, $suffix)
    }

    $rows = New-Object System.Collections.Generic.List[object]
    foreach ($app in $applications) {
        $model = [string](Get-Prop $app 'ModelName')
        $modelId = [string](Get-Prop $app 'ModelID')
        $locations = @($appLocations[$model] | Where-Object { $_ } | Sort-Object -Unique) -join '; '
        $references = @($appReferences[$modelId] | Where-Object { $_ } | Sort-Object -Unique) -join '; '
        $size = [string]$sizes[('512|{0}' -f $model)]
        $rows.Add([string[]]@('Application', [string](Get-Prop $app 'LocalizedDisplayName'), $model, $size,
            'SMS_ObjectContentInfo.SourceSize', $locations, $references))
    }
    foreach ($package in $packages) {
        $packageId = [string](Get-Prop $package 'PackageID')
        $type = 0
        $itemType = 'Package'
        $sizeField = ''
        $size = [string]$sizes[('0|{0}' -f $packageId)]
        if ($size) { $sizeField = 'SMS_ObjectContentInfo.SourceSize' }
        elseif ($null -ne (Get-Prop $package 'PackageSize')) {
            $size = [string](Get-Prop $package 'PackageSize')
            $sizeField = 'SMS_Package.PackageSize'
        }
        $references = @($packageReferences[$packageId] | Where-Object { $_ } | Sort-Object -Unique) -join '; '
        $rows.Add([string[]]@($itemType, [string](Get-Prop $package 'Name'), $packageId, $size, $sizeField,
            [string](Get-Prop $package 'PkgSourcePath'), $references))
    }
    foreach ($package in $taskSequences) {
        $packageId = [string](Get-Prop $package 'PackageID')
        $type = 4
        $itemType = 'Task Sequence'
        $sizeField = ''
        $size = [string]$sizes[(('{0}|{1}' -f $type, $packageId))]
        if ($size) { $sizeField = 'SMS_ObjectContentInfo.SourceSize' }
        elseif ($null -ne (Get-Prop $package 'PackageSize')) {
            $size = [string](Get-Prop $package 'PackageSize')
            $sizeField = 'SMS_TaskSequencePackage.PackageSize'
        }
        $references = @($packageReferences[$packageId] | Where-Object { $_ } | Sort-Object -Unique) -join '; '
        $rows.Add([string[]]@($itemType, [string](Get-Prop $package 'Name'), $packageId, $size, $sizeField,
            [string](Get-Prop $package 'PkgSourcePath'), $references))
    }
    foreach ($dependency in $dependencies) {
        $dependentId = [string](Get-Prop $dependency 'DependentCollectionID')
        $sourceId = [string](Get-Prop $dependency 'SourceCollectionID')
        $relationship = switch ([int](Get-Prop $dependency 'RelationshipType')) {
            1 { 'Limiting' }
            2 { 'Include' }
            3 { 'Exclude' }
            default { 'Type {0}' -f [int](Get-Prop $dependency 'RelationshipType') }
        }
        $dependentName = [string]$collectionNames[$dependentId]
        $sourceName = [string]$collectionNames[$sourceId]
        $rows.Add([string[]]@('Collection Reference', ('{0} -> {1}' -f $dependentName, $sourceName), $dependentId, '', '', '',
            ('{0}: {1} [{2}]' -f $relationship, $sourceName, $sourceId)))
    }
    $total = $rows.Count
    if ($total -gt $MaxRows) {
        # The caller rejects a cut set and writes no CSV. Keep the session output within the row cap.
        $ordered = @($rows.GetRange(0, $MaxRows).ToArray())
    }
    else {
        $ordered = @($rows | Sort-Object { $_[0] }, { $_[1] }, { $_[2] })
    }
    Write-Set 'Inventory' @('ItemType', 'Name', 'ObjectID', 'Size', 'SizeField', 'SourcePath', 'CollectionReferences') $ordered $total
}

if (-not (Test-SessionConnection)) {
    [pscustomobject]@{ Kind = 'Connection'; Same = $false }
    return
}

try {
    switch ($Operation) {
        'Deployments' {
            Read-Set 'Deployments' 'SMS_DeploymentSummary' @('DeploymentID', 'SoftwareName', 'ApplicationName', 'CollectionName', 'CollectionID', 'FeatureType', 'DeploymentIntent',
                'NumberTargeted', 'NumberSuccess', 'NumberErrors', 'NumberInProgress', 'NumberUnknown', 'NumberOther', 'SummarizationTime')
        }
        'Content' {
            Read-Set 'Pairs' 'SMS_PackageStatusDistPointsSummarizer' @('PackageID', 'ServerNALPath', 'State', 'PackageType')
            Read-Set 'Messages' 'SMS_DistributionDPStatus' @('PackageID', 'NalPath', 'MessageState')
            Read-Set 'Names' 'SMS_PackageStatusRootSummarizer' @('PackageID', 'Name')
        }
        'DistributionPoints' {
            Read-Set 'Dps' 'SMS_DistributionPointInfo' @('NALPath', 'ServerName', 'SiteCode', 'IsPullDP', 'IsPXE', 'ResourceType')
            Read-Set 'DpStatus' 'SMS_SiteSystemSummarizer' @('SiteSystem', 'Status') "Role = 'SMS Distribution Point'"
        }
        'SiteHealth' {
            Read-Set 'Components' 'SMS_ComponentSummarizer' @('ComponentName', 'MachineName', 'SiteCode', 'Status', 'State', 'LastStarted') "TallyInterval = '0001128000100008'"
            Read-Set 'SiteSystems' 'SMS_SiteSystemSummarizer' @('SiteSystem', 'SiteCode', 'Role', 'Status', 'ObjectType')
        }
        'Inventory' { Read-Inventory }
    }
}
catch {
    [pscustomobject]@{ Kind = 'Failed'; Failure = (Get-FailureKind $_) }
}
[pscustomobject]@{ Kind = 'Queries'; Count = $script:Queries }
