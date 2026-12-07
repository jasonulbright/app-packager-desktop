<#
.SYNOPSIS
    Moves the last contact time of one lab client back for the capture of the Inactive Devices view, and puts it back. The site database is the only thing it writes.

.DESCRIPTION
    Run it on the development computer. The Inactive Devices view of Site Hygiene lists the clients whose last discovery data record (LastDDR, else the last activity) lies more than the
    inactivity threshold back (14 days by default). The builder lab has one client (CLIENT01) and its heartbeat is newer than that, so the view shows no row. The capture needs real rows of a
    builder default name, and no object of another name may stand in the image, so this script moves the value of CLIENT01 for the length of the capture:

      -Action Apply    reads LastDDR of the client in the table CH_ClientSummary of the site database, saves it in the state file, and writes a time -DaysAgo days back (default 20).
      -Action Restore  writes the saved value back, but only while the value is still the one that Apply wrote. A newer value (the client sent a heartbeat meanwhile) is not touched.

    The change is to one column of one row. It deletes nothing and it creates nothing. The state file stays on the development computer until Restore ends and then holds the word restored.
    The view of the capture lists the client with the status "Past the threshold". The site summary task writes the value again with the next heartbeat of the client.
    The script runs against a lab machine only (LabGuard.ps1) and never prints a credential.

.PARAMETER Action
    Apply or Restore.
.PARAMETER StateFile
    A local file for the saved value.
#>
param(
    [Parameter(Mandatory)][ValidateSet('Apply', 'Restore')][string]$Action,
    [Parameter(Mandatory)][string]$StateFile,
    [string]$Client = 'CLIENT01',
    [int]$DaysAgo = 20,
    [string]$Target = 'CM01',
    [string]$Database = 'CM_MCM',
    [string]$CredentialScript = 'C:\projects\app-packager\docs\lab-credentials.local.ps1'
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '..\..\lab-tests\LabGuard.ps1')
Assert-LabTarget $Target
$LabCredential = Get-LabCredential $CredentialScript
if ($DaysAgo -lt 15 -or $DaysAgo -gt 50) { throw 'DaysAgo must be from 15 to 50: the view lists a client after the threshold (14 days by default), and "Over 60 days" is another status.' }

$sql = {
    param($database, $client, $mode, $value, $expected)
    $ErrorActionPreference = 'Stop'
    $connection = New-Object System.Data.SqlClient.SqlConnection "Server=localhost;Database=$database;Integrated Security=SSPI;TrustServerCertificate=True"
    $connection.Open()
    try {
        $find = $connection.CreateCommand()
        $find.CommandText = 'SELECT ResourceID FROM dbo.v_R_System WHERE Name0 = @n AND ISNULL(Obsolete0,0) = 0 AND ISNULL(Decommissioned0,0) = 0 AND Client0 = 1'
        $null = $find.Parameters.AddWithValue('@n', $client)
        $ids = @(); $r = $find.ExecuteReader(); while ($r.Read()) { $ids += [int]$r.GetValue(0) }; $r.Close()
        if ($ids.Count -ne 1) { throw "The client $client is on the site $($ids.Count) times (one is needed)." }
        $id = $ids[0]
        $read = $connection.CreateCommand()
        $read.CommandText = 'SELECT LastDDR FROM dbo.CH_ClientSummary WHERE MachineID = @id'
        $null = $read.Parameters.AddWithValue('@id', $id)
        $current = $read.ExecuteScalar()
        if ($mode -eq 'read') { return [pscustomobject]@{ ResourceId = $id; LastDDR = $(if ($current -is [datetime]) { $current.ToString('o') } else { $null }) } }
        # The write only changes the row while it holds the value that the caller read (or wrote before), so another writer is never overwritten.
        $write = $connection.CreateCommand()
        $write.CommandText = 'UPDATE dbo.CH_ClientSummary SET LastDDR = @v WHERE MachineID = @id AND ((LastDDR IS NULL AND @e IS NULL) OR LastDDR = @e)'
        $null = $write.Parameters.AddWithValue('@id', $id)
        $null = $write.Parameters.AddWithValue('@v', [datetime]::Parse($value, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::RoundtripKind))
        $expectedParameter = $write.Parameters.Add('@e', [System.Data.SqlDbType]::DateTime)
        $expectedParameter.Value = if ($expected) { [datetime]::Parse($expected, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::RoundtripKind) } else { [DBNull]::Value }
        $rows = $write.ExecuteNonQuery()
        [pscustomobject]@{ ResourceId = $id; Rows = $rows }
    }
    finally { $connection.Close() }
}

$session = New-PSSession -ComputerName $Target -Credential $LabCredential
try {
    if ($Action -eq 'Apply') {
        if ((Test-Path -LiteralPath $StateFile) -and (Get-Content -LiteralPath $StateFile -Raw).Trim() -ne 'restored') { throw "The state file $StateFile holds a value that was not restored. Run -Action Restore first." }
        $before = Invoke-Command -Session $session -ScriptBlock $sql -ArgumentList $Database, $Client, 'read', $null, $null
        $set = (Get-Date).ToUniversalTime().AddDays(-$DaysAgo).ToString('o')
        $state = [ordered]@{ Client = $Client; ResourceId = $before.ResourceId; Original = $before.LastDDR; Set = $set; Database = $Database }
        # The state is saved before the write, so a run that stops after the write still has the value to restore.
        Set-Content -LiteralPath $StateFile -Value ($state | ConvertTo-Json) -Encoding UTF8
        $result = Invoke-Command -Session $session -ScriptBlock $sql -ArgumentList $Database, $Client, 'write', $set, $before.LastDDR
        if ($result.Rows -ne 1) { throw "The write changed $($result.Rows) row(s), not 1. The value was not changed." }
        "set LastDDR of $Client (resource $($before.ResourceId)) from $($before.LastDDR) to $set"
    }
    else {
        if (-not (Test-Path -LiteralPath $StateFile)) { throw "No state file at $StateFile. Nothing to restore." }
        $text = (Get-Content -LiteralPath $StateFile -Raw).Trim()
        if ($text -eq 'restored') { 'already restored'; return }
        $state = $text | ConvertFrom-Json
        $now = Invoke-Command -Session $session -ScriptBlock $sql -ArgumentList $state.Database, $state.Client, 'read', $null, $null
        $currentTime = if ($now.LastDDR) { ([datetime]::Parse($now.LastDDR, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::RoundtripKind)).ToString('o') } else { $null }
        $setTime = ([datetime]::Parse($state.Set, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::RoundtripKind)).ToString('o')
        # SQL datetime has a precision of 3 ms: the values are compared to the second.
        if ($currentTime -and $currentTime.Substring(0, 19) -ne $setTime.Substring(0, 19)) {
            "not restored: the client sent a heartbeat meanwhile (LastDDR is $($now.LastDDR) now). The value was not touched."
        }
        else {
            $result = Invoke-Command -Session $session -ScriptBlock $sql -ArgumentList $state.Database, $state.Client, 'write', $state.Original, $now.LastDDR
            if ($result.Rows -ne 1) { throw "The write changed $($result.Rows) row(s), not 1. The value stays at $($now.LastDDR); the saved value is $($state.Original)." }
            "restored LastDDR of $($state.Client) to $($state.Original)"
        }
        Set-Content -LiteralPath $StateFile -Value 'restored' -Encoding UTF8
    }
}
finally { Remove-PSSession $session -ErrorAction SilentlyContinue }
