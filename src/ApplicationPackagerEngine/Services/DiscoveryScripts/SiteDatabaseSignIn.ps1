# Site database sign-in with an account that is not the signed-in Windows account. The parent adds
# this text ahead of a site database script only for such an account, and sets $SiteSignInAccount
# ('Windows' or 'Sql') and $SiteSignInUser. The password is not in the script, not on the command line
# and not a cmdlet argument: the parent writes it to standard input as one base64 line of UTF-8 text,
# and this script holds it as a SecureString only.

$script:SiteSignInContext = $null
$script:SiteSignInToken = [System.IntPtr]::Zero
$script:SiteSignInValue = $null
$script:SiteSignInProblem = $null

function ConvertTo-SiteSignInJson {
    # ASCII-only output: the parent decodes standard output in the console code page.
    param([AllowNull()][string]$Text)
    $sb = New-Object System.Text.StringBuilder
    [void]$sb.Append('"')
    foreach ($ch in ([string]$Text).ToCharArray()) {
        $code = [int]$ch
        if ($code -lt 32 -or $code -gt 126 -or $code -eq 34 -or $code -eq 92) { [void]$sb.Append(('\u{0:x4}' -f $code)) }
        else { [void]$sb.Append($ch) }
    }
    [void]$sb.Append('"')
    return $sb.ToString()
}

function Stop-SiteSignIn {
    param([string]$Reason, [int]$Code = 0, [string]$Login = '', [string]$Detail = '')
    $clean = ($Detail -replace '[^ -~]', ' ').Trim()
    if ($clean.Length -gt 300) { $clean = $clean.Substring(0, 300) }
    $script:SiteSignInProblem = '{"t":"error","stage":"signin","reason":' + (ConvertTo-SiteSignInJson $Reason) + ',"code":' + $Code +
        ',"login":' + (ConvertTo-SiteSignInJson $Login) + ',"detail":' + (ConvertTo-SiteSignInJson $clean) + '}'
    throw (New-Object System.InvalidOperationException 'The site database sign-in failed.')
}

function Write-SiteSignInProblem {
    # True when the failure of this run is a sign-in failure and its line is written.
    if ($null -eq $script:SiteSignInProblem) { return $false }
    [Console]::Out.WriteLine($script:SiteSignInProblem)
    return $true
}

function Read-SiteSignInValue {
    $reader = [System.IO.StreamReader]::new([Console]::OpenStandardInput(), [System.Text.UTF8Encoding]::new($false))
    $line = $reader.ReadLine()
    if ([string]::IsNullOrEmpty($line)) { Stop-SiteSignIn -Reason 'read' }
    $bytes = $null
    $chars = $null
    try {
        $bytes = [System.Convert]::FromBase64String($line.Trim())
        $chars = [System.Text.Encoding]::UTF8.GetChars($bytes)
        $value = [System.Security.SecureString]::new()
        foreach ($c in $chars) { $value.AppendChar($c) }
        $value.MakeReadOnly()
    }
    catch {
        # The text of the exception stays in this process: it can name a part of the input.
        Stop-SiteSignIn -Reason 'read'
    }
    finally {
        if ($null -ne $bytes) { [System.Array]::Clear($bytes, 0, $bytes.Length) }
        if ($null -ne $chars) { [System.Array]::Clear($chars, 0, $chars.Length) }
        $line = $null
    }
    if ($value.Length -eq 0) { Stop-SiteSignIn -Reason 'read' }
    return $value
}

function Enter-SiteSignIn {
    # Reads the password. For another Windows account it then signs in with LOGON32_LOGON_NEW_CREDENTIALS
    # and impersonates that token: this process keeps its own local identity, and only network
    # connections (the SQL Server connection) use the other account.
    $script:SiteSignInValue = Read-SiteSignInValue
    if ($SiteSignInAccount -ne 'Windows') { return }
    $script:SiteSignInOwnName = [System.Security.Principal.WindowsIdentity]::GetCurrent().Name
    $script:SiteSignInOwnSid = [System.Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    $pointer = [System.IntPtr]::Zero
    try {
        if (-not ('ApplicationPackager.SiteDatabaseLogon' -as [type])) {
            Add-Type -Namespace ApplicationPackager -Name SiteDatabaseLogon -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("advapi32.dll", EntryPoint = "LogonUserW", SetLastError = true, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
public static extern bool LogonUser(string user, string domain, System.IntPtr secret, int logonType, int logonProvider, out System.IntPtr token);

[System.Runtime.InteropServices.DllImport("kernel32.dll")]
public static extern bool CloseHandle(System.IntPtr handle);
'@
        }
        $user = [string]$SiteSignInUser
        # A user principal name goes with a null domain; DOMAIN\user is split.
        $domain = [System.Management.Automation.Language.NullString]::Value
        $split = $user.IndexOf('\')
        if ($split -ge 0) {
            $domain = $user.Substring(0, $split)
            $user = $user.Substring($split + 1)
        }
        $pointer = [System.Runtime.InteropServices.Marshal]::SecureStringToGlobalAllocUnicode($script:SiteSignInValue)
        $token = [System.IntPtr]::Zero
        # 9 = LOGON32_LOGON_NEW_CREDENTIALS, 3 = LOGON32_PROVIDER_WINNT50.
        $signedIn = [ApplicationPackager.SiteDatabaseLogon]::LogonUser($user, $domain, $pointer, 9, 3, [ref]$token)
        if (-not $signedIn) {
            $code = [System.Runtime.InteropServices.Marshal]::GetLastWin32Error()
            Stop-SiteSignIn -Reason 'logon' -Code $code -Detail ([System.ComponentModel.Win32Exception]::new($code).Message)
        }
        $script:SiteSignInToken = $token
        $identity = [System.Security.Principal.WindowsIdentity]::new($token)
        $script:SiteSignInContext = $identity.Impersonate()
    }
    catch {
        if ($null -ne $script:SiteSignInProblem) { throw }
        Stop-SiteSignIn -Reason 'setup' -Detail ($_.Exception.GetType().Name + ': ' + $_.Exception.Message)
    }
    finally {
        if ($pointer -ne [System.IntPtr]::Zero) { [System.Runtime.InteropServices.Marshal]::ZeroFreeGlobalAllocUnicode($pointer) }
    }
}

function Set-SiteSignInCredential {
    # A SQL Server login goes to the connection as a SqlCredential, never into the connection string.
    param($Connection)
    if ($SiteSignInAccount -ne 'Sql') { return }
    $Connection.Credential = [System.Data.SqlClient.SqlCredential]::new([string]$SiteSignInUser, $script:SiteSignInValue)
}

function Test-SiteSignInSameAccount {
    param([string]$Name, [string]$OwnName, [string]$OwnSid)
    if ([string]::Equals($Name, $OwnName, [System.StringComparison]::OrdinalIgnoreCase)) { return $true }
    try {
        $sid = [System.Security.Principal.NTAccount]::new($Name).Translate([System.Security.Principal.SecurityIdentifier])
        return [string]::Equals($sid.Value, $OwnSid, [System.StringComparison]::OrdinalIgnoreCase)
    }
    catch { return $false }
}

function ConvertTo-SiteSignInSidText {
    # The SID as SQL Server writes a binary value with style 1.
    param([string]$Sid)
    $value = [System.Security.Principal.SecurityIdentifier]::new($Sid)
    $bytes = [byte[]]::new($value.BinaryLength)
    $value.GetBinaryForm($bytes, 0)
    return '0x' + [System.BitConverter]::ToString($bytes).Replace('-', '')
}

function Confirm-SiteSignInLogin {
    # Writes the account that SQL Server authorizes. Windows does not check a new-credentials sign-in, and
    # it uses those credentials only for network authentication. A connection that SQL Server authenticates
    # with the signed-in account is a failure, not a quiet use of that account. The security context
    # (SUSER_SID, SUSER_SNAME) decides this: on such a connection ORIGINAL_LOGIN() can show the typed name.
    param($Connection)
    $command = $Connection.CreateCommand()
    try {
        $command.CommandText = "SELECT ISNULL(CONVERT(nvarchar(200), SUSER_SID(), 1), N'') + N'|' + ISNULL(SUSER_SNAME(), N'')"
        $command.CommandTimeout = 30
        $answer = [string]$command.ExecuteScalar()
    }
    finally { $command.Dispose() }
    $split = $answer.IndexOf('|')
    $sid = $answer.Substring(0, [Math]::Max(0, $split))
    $login = $answer.Substring($split + 1)
    if ($SiteSignInAccount -eq 'Windows' -and
        ([string]::Equals($sid, (ConvertTo-SiteSignInSidText $script:SiteSignInOwnSid), [System.StringComparison]::OrdinalIgnoreCase) -or
            [string]::Equals($login, $script:SiteSignInOwnName, [System.StringComparison]::OrdinalIgnoreCase)) -and
        -not (Test-SiteSignInSameAccount -Name $SiteSignInUser -OwnName $script:SiteSignInOwnName -OwnSid $script:SiteSignInOwnSid)) {
        Stop-SiteSignIn -Reason 'sameLogin' -Login $login
    }
    [Console]::Out.WriteLine('{"t":"login","n":' + (ConvertTo-SiteSignInJson $login) + '}')
}

function Exit-SiteSignIn {
    if ($null -ne $script:SiteSignInContext) {
        $script:SiteSignInContext.Undo()
        $script:SiteSignInContext.Dispose()
        $script:SiteSignInContext = $null
    }
    if ($script:SiteSignInToken -ne [System.IntPtr]::Zero) {
        [void][ApplicationPackager.SiteDatabaseLogon]::CloseHandle($script:SiteSignInToken)
        $script:SiteSignInToken = [System.IntPtr]::Zero
    }
    if ($null -ne $script:SiteSignInValue) {
        $script:SiteSignInValue.Dispose()
        $script:SiteSignInValue = $null
    }
}
