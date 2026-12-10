param(
    [Parameter(Mandatory)][ValidateSet('List', 'Devices')][string]$Operation,
    [string]$AssignmentUniqueID = ''
)

$ErrorActionPreference = 'Stop'
$CMPSSuppressFastNotUsedCheck = $true

if ($Operation -eq 'List') {
    $statusRows = @(Invoke-CMWmiQuery -Option Fast -Query 'SELECT AssignmentID, AssignmentUniqueID, AppName, CollectionID, CollectionName, DeploymentIntent FROM SMS_AppDeploymentStatus WHERE StatusType = 5' -ErrorAction Stop)
    if ($statusRows.Count -eq 0) { return }

    # SMS_AppDeploymentStatus has a row for each deployment type and enforcement state.
    # Count unique ConfigMgr machine IDs so each resource is counted once per assignment.
    $assetRows = @(Invoke-CMWmiQuery -Option Fast -Query 'SELECT AssignmentUniqueID, MachineID FROM SMS_AppDeploymentErrorAssetDetails' -ErrorAction Stop)
    $machinesByAssignment = @{}
    foreach ($asset in $assetRows) {
        $assignment = [string]$asset.AssignmentUniqueID
        $machineId = [uint32]$asset.MachineID
        if ([string]::IsNullOrWhiteSpace($assignment) -or $machineId -eq 0) { continue }
        $key = $assignment.ToUpperInvariant()
        if (-not $machinesByAssignment.ContainsKey($key)) {
            $machinesByAssignment[$key] = [System.Collections.Generic.HashSet[uint32]]::new()
        }
        [void]$machinesByAssignment[$key].Add($machineId)
    }

    $seen = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
    foreach ($row in $statusRows) {
        $assignment = [string]$row.AssignmentUniqueID
        if ([string]::IsNullOrWhiteSpace($assignment) -or -not $seen.Add($assignment)) { continue }
        $purpose = switch ([int]$row.DeploymentIntent) {
            1 { 'Required' }
            2 { 'Available' }
            3 { 'Simulate' }
            default { 'Unknown' }
        }
        $key = $assignment.ToUpperInvariant()
        $count = if ($machinesByAssignment.ContainsKey($key)) { $machinesByAssignment[$key].Count } else { 0 }
        [pscustomobject][ordered]@{
            AssignmentId = [int]$row.AssignmentID
            AssignmentUniqueId = $assignment
            Application = [string]$row.AppName
            Collection = [string]$row.CollectionName
            CollectionId = [string]$row.CollectionID
            Purpose = $purpose
            FailedDevices = [int]$count
        }
    }
    return
}

if ([string]::IsNullOrWhiteSpace($AssignmentUniqueID)) { throw 'An application deployment assignment ID is required.' }
$escapedId = $AssignmentUniqueID.Replace('\', '\\').Replace("'", "\'")
$query = "SELECT AssignmentID, AssignmentUniqueID, AppName, CollectionID, CollectionName, DeploymentIntent, DTName, EnforcementState, ErrorCode, MachineID, MachineName, StartTime, UserName FROM SMS_AppDeploymentErrorAssetDetails WHERE AssignmentUniqueID = '$escapedId'"
foreach ($row in @(Invoke-CMWmiQuery -Option Fast -Query $query -ErrorAction Stop)) {
    $failure = switch ([int]$row.EnforcementState) {
        6 { 'General failure' }
        11 { 'Failed to install update' }
        14 { 'Failed to download update' }
        default { 'Error' }
    }
    [pscustomobject][ordered]@{
        Application = [string]$row.AppName
        Collection = [string]$row.CollectionName
        CollectionId = [string]$row.CollectionID
        MachineId = [uint32]$row.MachineID
        MachineName = [string]$row.MachineName
        UserName = [string]$row.UserName
        DeploymentType = [string]$row.DTName
        Failure = $failure
        EnforcementState = [int]$row.EnforcementState
        ErrorCode = [uint32]$row.ErrorCode
        StartTime = $row.StartTime
        AssignmentId = [int]$row.AssignmentID
        AssignmentUniqueId = [string]$row.AssignmentUniqueID
    }
}
