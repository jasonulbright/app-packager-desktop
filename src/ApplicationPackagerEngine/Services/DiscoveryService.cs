using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ApplicationPackagerEngine.Services;

/// <summary>Where the site database lives, and the account of the connection when it is not the signed-in one.</summary>
internal sealed record DiscoveryDatabaseTarget(string Server, string Database, bool Encrypt = false, bool TrustServerCertificate = false, bool TestOnly = false)
{
    public SiteDatabaseSignIn? SignIn { get; init; }
}

/// <summary>
/// Discover unmanaged software: reads the administration service (<see cref="AdminServiceInventoryReader"/>), or the site database through Windows PowerShell's
/// System.Data.SqlClient (the signed-in account unless <see cref="SiteDatabaseSignIn"/> names another one,
/// read-only intent, bound parameters) and matches hidden packagers in this process. Standard output of the child is never logged,
/// because the inventory lines carry per-scan client ordinals. A failure names the exception
/// type and its text, the server and the database, and what to check (Q-129).
/// </summary>
public sealed partial class DiscoveryService : IDiscoveryService
{
    public const int MaximumTimeoutSeconds = 600;
    public const int ConnectTimeoutSeconds = 30;
    internal const string InventoryResource = "ApplicationPackagerEngine.Services.DiscoveryScripts.DiscoveryInventory.ps1";
    internal const string SiteDefinitionResource = "ApplicationPackagerEngine.Services.DiscoveryScripts.DiscoverySiteDefinition.ps1";
    internal const string SettingsLocation = "Settings, ConfigMgr";

    private static readonly int[] LoginErrors = [18452, 18456, 18470, 18486, 18487, 18488];
    private static readonly int[] DatabaseErrors = [911, 4060];
    private static readonly int[] PermissionErrors = [229, 230];
    private static readonly int[] LoginDroppedErrors = [233];
    private static readonly int[] NetworkErrors = [-1, 2, 26, 40, 53, 64, 121, 1225, 10053, 10054, 10060, 10061, 11001, 11004];
    private static readonly int[] TimeoutErrors = [-2];

    /// <summary>Runs one script in Windows PowerShell and returns its exit code and output.</summary>
    internal delegate Task<(int ExitCode, string StdOut, string StdErr)> ScriptRunner(string script, CancellationToken ct);

    /// <summary>Runs one script and writes one line to its standard input: the only way a password reaches the child.</summary>
    internal delegate Task<(int ExitCode, string StdOut, string StdErr)> InputScriptRunner(string script, string standardInput, CancellationToken ct);

    private readonly ScriptRunner _run;
    private readonly InputScriptRunner _runWithInput;
    private readonly TimeProvider _time;
    private readonly Func<string, IAdminServiceClient> _adminService;

    public DiscoveryService() : this(
        (script, ct) => WindowsPowerShellHost.RunAsync(script, null, ct, "ap-discovery"), TimeProvider.System,
        runWithInput: (script, input, ct) => WindowsPowerShellHost.RunAsync(script, null, ct, "ap-discovery", standardInput: input))
    {
    }

    internal DiscoveryService(ScriptRunner run, TimeProvider time, Func<string, IAdminServiceClient>? adminService = null, InputScriptRunner? runWithInput = null)
    {
        _run = run;
        _runWithInput = runWithInput ?? ((_, _, _) => throw new InvalidOperationException("No runner with standard input is set."));
        _time = time;
        _adminService = adminService ?? (provider => new AdminServiceClient(() => provider));
    }

    [GeneratedRegex(@"certificate|SSL Provider|TLS|SSL Security|trust relationship", RegexOptions.IgnoreCase)]
    private static partial Regex CertificateCause();

    [GeneratedRegex("^[A-Za-z0-9]{3}$")]
    private static partial Regex SiteCodeRegex();

    [GeneratedRegex(@"^(?<instance>[^\\]+)\\(?<db>[^\\]+)$")]
    private static partial Regex NamedInstanceRegex();

    public async Task<DiscoveryResult> ScanAsync(DiscoveryRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();
        var timeout = Math.Clamp(request.TimeoutSeconds, 1, MaximumTimeoutSeconds);
        var packagers = DiscoveryMatcher.Prepare(request.Packagers, request.HiddenIds, request.DismissedIds);

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(timeout));
        var adminService = request.Source == DiscoverySourceKind.AdminService;
        try
        {
            if (adminService)
                return await ScanAdminServiceAsync(request, packagers, limit.Token).ConfigureAwait(false);
            var target = await ResolveTargetAsync(request, limit.Token).ConfigureAwait(false);
            target = target with { Encrypt = request.Encrypt, TrustServerCertificate = request.TrustServerCertificate, TestOnly = request.TestOnly, SignIn = request.SignIn };
            var (snapshot, login) = await ReadSnapshotAsync(target, timeout, limit.Token).ConfigureAwait(false);
            if (request.TestOnly)
            {
                var seen = login.Length > 0 ? $" SQL Server saw the account {login}." : "";
                return new DiscoveryResult([], $"Connected to SQL Server {target.Server}, database {target.Database}.{seen} The account can read the inventory views.");
            }
            var candidates = DiscoveryMatcher.FindCandidates(snapshot, packagers, request.IncludeManaged);
            var status = DiscoveryMatcher.StatusText(snapshot, candidates.Count, _time.GetLocalNow().DateTime);
            return new DiscoveryResult(candidates, status);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            var advice = adminService ? AdminServiceTimeAdvice(request.ProviderMachineName) : "";
            throw new DiscoveryException($"The scan stopped after {timeout.ToString(CultureInfo.InvariantCulture)} seconds.{advice}");
        }
    }

    /// <summary>What to check when the time of a scan through the administration service ends. It starts with a space.</summary>
    public static string AdminServiceTimeAdvice(string? provider)
    {
        var host = provider?.Trim() ?? "";
        var on = host.Length > 0 ? $" on {host}" : "";
        return $" The administration service{on} did not give the complete inventory in this time. The scan has no result. Check the files AdminService.log and SMSProv.log of the SMS Provider.";
    }

    private async Task<DiscoveryResult> ScanAdminServiceAsync(DiscoveryRequest request, IReadOnlyList<MatchablePackager> packagers, CancellationToken ct)
    {
        var code = request.SiteCode?.Trim() ?? "";
        if (code.Length == 0)
            throw new DiscoveryException($"A site code is required for the administration service. Set the site code in {SettingsLocation}.");
        if (!SiteCodeRegex().IsMatch(code))
            throw new DiscoveryException($"The site code {code} is not three letters or digits. Correct it in {SettingsLocation}.");
        code = code.ToUpperInvariant();
        var provider = request.ProviderMachineName?.Trim() ?? "";
        if (provider.Length == 0)
            throw new DiscoveryException($"The SMS Provider host of site {code} is not known. Enter the FQDN of the SMS Provider in SMS Provider host in {SettingsLocation}.");
        var client = _adminService(provider);
        try
        {
            var reader = new AdminServiceInventoryReader(client, code);
            if (request.TestOnly)
            {
                await reader.TestAsync(ct).ConfigureAwait(false);
                return new DiscoveryResult([], $"Connected to the administration service at {reader.BaseUrl}. The SMS Provider serves site {code}. It answered the application query and the inventory queries. A scan covers only what the role of this account can read.");
            }
            var snapshot = await reader.ReadAsync(ct).ConfigureAwait(false);
            var candidates = DiscoveryMatcher.FindCandidates(snapshot, packagers, request.IncludeManaged);
            var status = snapshot.Rows.Count == 0
                ? $"No inventory data: the administration service on {provider} returned no Add or Remove Programs rows. Check that hardware inventory collects Add or Remove Programs, and that the role of this account can read the devices."
                : DiscoveryMatcher.StatusText(snapshot, candidates.Count, _time.GetLocalNow().DateTime);
            return new DiscoveryResult(candidates, status);
        }
        finally
        {
            (client as IDisposable)?.Dispose();
        }
    }

    /// <summary>
    /// Overrides first, then the site definition on the SMS Provider, with CM_&lt;SiteCode&gt;
    /// as the database default. Both overrides together need no site code and no provider.
    /// </summary>
    internal async Task<DiscoveryDatabaseTarget> ResolveTargetAsync(DiscoveryRequest request, CancellationToken ct)
    {
        var server = request.ServerOverride?.Trim() ?? "";
        var database = request.DatabaseOverride?.Trim() ?? "";
        if (server.Length > 0 && database.Length > 0) return new DiscoveryDatabaseTarget(server, database);

        var code = request.SiteCode?.Trim() ?? "";
        if (code.Length == 0)
            throw new DiscoveryException($"A site code or SQL overrides are required. Set the site code, or the SQL server and database, in {SettingsLocation}.");
        if (!SiteCodeRegex().IsMatch(code))
            throw new DiscoveryException($"The site code {code} is not three letters or digits. Correct it in {SettingsLocation}.");
        code = code.ToUpperInvariant();

        var provider = request.ProviderMachineName?.Trim() ?? "";
        string lookupError;
        if (provider.Length == 0)
        {
            lookupError = "no SMS Provider is configured";
        }
        else
        {
            var site = await ReadSiteDefinitionAsync(provider, code, ct).ConfigureAwait(false);
            if (site.Failed)
            {
                lookupError = $"the SMS Provider {provider} did not return the site definition: {site.Reason}. Check that the provider name is the SMS Provider computer, that this account is a ConfigMgr administrator, and that DCOM or WinRM to it is open";
            }
            else if (!site.Found)
            {
                lookupError = $"the SMS Provider {provider} has no site definition for {code}";
            }
            else
            {
                lookupError = "";
                var siteServer = site.Server.Trim();
                var siteDatabase = site.Database.Trim();
                // A named instance is stored as INSTANCE\CM_<code> in SQLDatabaseName.
                var named = NamedInstanceRegex().Match(siteDatabase);
                if (named.Success)
                {
                    siteDatabase = named.Groups["db"].Value;
                    var instance = named.Groups["instance"].Value;
                    if (siteServer.Length > 0 && !string.Equals(instance, "MSSQLSERVER", StringComparison.OrdinalIgnoreCase))
                        siteServer = $@"{siteServer}\{instance}";
                }
                if (siteServer.Length == 0) lookupError = "the site definition has no SQL Server name";
                if (server.Length == 0) server = siteServer;
                if (database.Length == 0) database = siteDatabase;
            }
        }

        if (database.Length == 0) database = $"CM_{code}";
        if (server.Length == 0)
            throw new DiscoveryException($"The SQL Server for site {code} is not known ({lookupError}). Enter the SQL Server name in {SettingsLocation}.");
        return new DiscoveryDatabaseTarget(server, database);
    }

    /// <summary>The output of one script run: standard output, standard error and the exit code.</summary>
    private sealed record ScriptOutput(string StdOut, string StdErr, int ExitCode);

    private async Task<ScriptOutput> RunAsync(string script, CancellationToken ct, string? standardInput = null)
    {
        try
        {
            var run = await (standardInput is null ? _run(script, ct) : _runWithInput(script, standardInput, ct)).ConfigureAwait(false);
            return new ScriptOutput(run.StdOut ?? "", run.StdErr ?? "", run.ExitCode);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new DiscoveryException($"Windows PowerShell could not run the scan ({ex.GetType().Name}: {OneLine(ex.Message)}). Discover needs Windows PowerShell 5.1 (powershell.exe) that can start a script from the temporary folder. Check that it is installed and that application control does not block it.");
        }
    }

    /// <summary>One line of at most 300 characters: the text of an exception or of standard error for a message.</summary>
    public static string OneLine(string? text, int limit = 300)
    {
        var line = Regex.Replace(text ?? "", @"\s+", " ").Trim();
        return line.Length > limit ? line[..limit] : line;
    }

    private async Task<(bool Found, string Server, string Database, string Reason, bool Failed)> ReadSiteDefinitionAsync(string provider, string code, CancellationToken ct)
    {
        var output = await RunAsync(BuildSiteDefinitionScript(provider, code), ct).ConfigureAwait(false);
        var lines = ReadLines(output.StdOut);
        if (lines is null) return (false, "", "", $"the script did not finish{ScriptTail(output)}", true);
        foreach (var line in lines)
        {
            if (Text(line, "t") == "error" && Text(line, "stage") == "site")
                return (false, "", "", Text(line, "detail") is { Length: > 0 } detail ? detail : "no protocol answered", true);
            if (Text(line, "t") != "site") continue;
            var found = line.TryGetProperty("found", out var f) && f.ValueKind == JsonValueKind.True;
            return (found, Text(line, "server"), Text(line, "database"), "", false);
        }
        return (false, "", "", "no answer", true);
    }

    /// <summary>The inventory of the site database, and the login that SQL Server saw when the connection does not use the signed-in account.</summary>
    private async Task<(InventorySnapshot Snapshot, string Login)> ReadSnapshotAsync(DiscoveryDatabaseTarget target, int timeout, CancellationToken ct)
    {
        if (target.SignIn is not { } signIn)
        {
            var own = await RunAsync(BuildInventoryScript(target, timeout), ct).ConfigureAwait(false);
            return (ParseInventory(own.StdOut, target, timeout, ScriptTail(own)), "");
        }
        var password = signIn.ReadPassword(target.Server);
        var mask = SiteDatabaseSignIn.MaskOf(password)!;
        var output = await RunAsync(BuildInventoryScript(target, timeout), ct, SiteDatabaseSignIn.InputLine(password)).ConfigureAwait(false);
        return (ParseInventory(output.StdOut, target, timeout, ScriptTail(output, mask), mask), mask(ReadLogin(output.StdOut)));
    }

    /// <summary>The login of the login line of a run, or an empty text.</summary>
    internal static string ReadLogin(string stdout) =>
        ReadLines(stdout)?.Where(l => Text(l, "t") == "login").Select(l => OneLine(Text(l, "n"))).FirstOrDefault() ?? "";

    /// <summary>The exit code and the start of standard error of a run, for the message of a run that did not finish.</summary>
    private static string ScriptTail(ScriptOutput output, Func<string, string>? mask = null)
    {
        // Masked before the line is cut, so no part of a password stays at the cut.
        var error = OneLine(mask is null ? output.StdErr : mask(output.StdErr ?? ""));
        return $" (exit code {output.ExitCode.ToString(CultureInfo.InvariantCulture)}{(error.Length > 0 ? ", " + error : "")})";
    }

    internal static string ReadResource(string name)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"Embedded script {name} is missing.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    /// <summary>The inventory script with its inputs as escaped single-quoted literals ahead of the embedded text.</summary>
    internal static string BuildInventoryScript(DiscoveryDatabaseTarget target, int commandTimeoutSeconds)
    {
        var sb = new StringBuilder();
        if (target.SignIn is { } signIn) sb.Append(signIn.ScriptPrefix());
        sb.Append("$DiscoveryServer = ").AppendLine(PowerShellLiteral.SingleQuoted(target.Server));
        sb.Append("$DiscoveryDatabase = ").AppendLine(PowerShellLiteral.SingleQuoted(target.Database));
        sb.Append("$DiscoveryConnectTimeout = ").AppendLine(Math.Min(ConnectTimeoutSeconds, commandTimeoutSeconds).ToString(CultureInfo.InvariantCulture));
        sb.Append("$DiscoveryCommandTimeout = ").AppendLine(commandTimeoutSeconds.ToString(CultureInfo.InvariantCulture));
        sb.Append("$DiscoveryEncrypt = ").AppendLine(target.Encrypt ? "$true" : "$false");
        sb.Append("$DiscoveryTrust = ").AppendLine(target.TrustServerCertificate ? "$true" : "$false");
        sb.Append("$DiscoveryTestOnly = ").AppendLine(target.TestOnly ? "$true" : "$false");
        sb.AppendLine("$DiscoveryRun = $true");
        sb.Append(ReadResource(InventoryResource));
        return sb.ToString();
    }

    internal static string BuildSiteDefinitionScript(string provider, string siteCode)
    {
        if (!SiteCodeRegex().IsMatch(siteCode)) throw new ArgumentException("The site code is not three letters or digits.", nameof(siteCode));
        var sb = new StringBuilder();
        sb.Append("$DiscoveryProvider = ").AppendLine(PowerShellLiteral.SingleQuoted(provider));
        sb.Append("$DiscoverySiteCode = ").AppendLine(PowerShellLiteral.SingleQuoted(siteCode));
        sb.AppendLine("$DiscoveryRun = $true");
        sb.Append(ReadResource(SiteDefinitionResource));
        return sb.ToString();
    }

    /// <summary>The JSON lines of a run, or null when the run did not reach its end line.</summary>
    private static List<JsonElement>? ReadLines(string stdout)
    {
        var lines = new List<JsonElement>();
        var ended = false;
        foreach (var raw in stdout.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var text = raw.Trim();
            if (!text.StartsWith("{\"t\":", StringComparison.Ordinal)) continue;
            JsonElement element;
            try { element = JsonDocument.Parse(text).RootElement.Clone(); }
            catch (JsonException) { continue; }
            if (Text(element, "t") == "end") { ended = true; break; }
            lines.Add(element);
        }
        return ended ? lines : null;
    }

    private static string Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";

    /// <summary>Parses the inventory output. Throws a plain <see cref="DiscoveryException"/> for an error line or a broken run.</summary>
    internal static InventorySnapshot ParseInventory(string stdout, DiscoveryDatabaseTarget target, int timeout, string scriptTail = "", Func<string, string>? mask = null)
    {
        var lines = ReadLines(stdout)
            ?? throw new DiscoveryException($"The site database query on {target.Server}, database {target.Database}, did not finish{scriptTail}. Check that Windows PowerShell 5.1 runs on this computer and that application control (Constrained Language Mode, AppLocker) does not block the script.");

        var rows = new List<InventoryRow>();
        var applications = new List<string>();
        var summary = false;
        foreach (var line in lines)
        {
            switch (Text(line, "t"))
            {
                case "error":
                    throw new DiscoveryException(SqlMessage(line, target, timeout, mask));
                case "row":
                    rows.Add(new InventoryRow(Text(line, "n"), Text(line, "v"), Text(line, "a")));
                    break;
                case "summary":
                    summary = true;
                    break;
                case "app":
                    var title = Text(line, "n");
                    if (title.Trim().Length > 0) applications.Add(title);
                    break;
            }
        }
        if (!summary) throw new DiscoveryException($"The site database query on {target.Server} returned an unexpected result.");
        return new InventorySnapshot(rows, applications);
    }

    /// <summary>
    /// The message for an error line: what to check, then the server, the database, the exception type, the SQL error numbers and the
    /// text of the innermost exception, so a cause such as an untrusted SQL Server certificate shows as it is.
    /// </summary>
    internal static string SqlMessage(JsonElement line, DiscoveryDatabaseTarget target, int timeout, Func<string, string>? mask = null)
    {
        // The mask is applied to the text that comes from the child process or the server, never to the words of the application.
        string Child(string name) => mask is null ? Text(line, name) : mask(Text(line, name));
        if (Text(line, "stage") == "signin" && target.SignIn is { } signIn)
            return signIn.Message(line, target.Server, mask);
        var advice = SqlAdvice(line, target, timeout);
        var types = new List<string>();
        if (line.TryGetProperty("types", out var typeArray) && typeArray.ValueKind == JsonValueKind.Array)
            foreach (var t in typeArray.EnumerateArray())
                if (t.ValueKind == JsonValueKind.String && t.GetString() is { Length: > 0 } name) types.Add(mask is null ? name : mask(name));
        var numbers = new List<int>();
        if (line.TryGetProperty("numbers", out var numberArray) && numberArray.ValueKind == JsonValueKind.Array)
            foreach (var n in numberArray.EnumerateArray())
                if (n.TryGetInt32(out var value)) numbers.Add(value);
        var detail = OneLine(Child("detail"));
        // The step of the script that failed and the rows it had read: where a failure such as a read error happened.
        var step = OneLine(Child("step"));
        var rowCount = line.TryGetProperty("rows", out var rowsElement) && rowsElement.TryGetInt32(out var rowsRead) && rowsRead >= 0 ? rowsRead : -1;
        var rowText = rowCount >= 0 ? $", {rowCount.ToString(CultureInfo.InvariantCulture)} rows read" : "";
        // The table and the column index of the cell that was read when it failed (a data set read).
        var table = line.TryGetProperty("table", out var tableElement) && tableElement.TryGetInt32(out var tableIndex) && tableIndex >= 0 ? tableIndex : -1;
        var column = line.TryGetProperty("column", out var columnElement) && columnElement.TryGetInt32(out var columnIndex) && columnIndex >= 0 ? columnIndex : -1;
        var cellText = table >= 0 && column >= 0 ? $", table {table.ToString(CultureInfo.InvariantCulture)}, column {column.ToString(CultureInfo.InvariantCulture)}" : "";
        var where = step.Length > 0 ? $" Step: {step}{rowText}{cellText}." : "";
        // Every exception of the chain with its type: the whole text, not only the innermost one.
        var chain = OneLine(Child("chain"), 900);
        if (chain.Length > detail.Length + 2 && step.Length > 0) where += $" Exceptions: {chain}";
        if (types.Count == 0 && detail.Length == 0) return advice + where;
        var errorType = types.Count > 0 ? types[^1] : "error";
        var codes = numbers.Count > 0 ? " " + string.Join(",", numbers.Select(n => n.ToString(CultureInfo.InvariantCulture))) : "";
        return $"{advice} Server {target.Server}, database {target.Database}. Error: {errorType}{codes}{(detail.Length > 0 ? ": " + detail : "")}{where}";
    }

    /// <summary>
    /// True when an error line of a site database script says that SQL Server or Windows refused the account: Windows refused the account,
    /// SQL Server saw another account, or SQL Server answered with a login error (18456, 18452 and the other login errors). Those repeat
    /// with the same result until the account or the password changes, and a repeat can lock the account. A database that the login cannot
    /// open is not such a failure. A failure of the Windows authentication handshake (SSPI) counts: its causes include a locked or
    /// expired account and a domain controller that did not answer, and the client cannot tell them apart, so a repeat could count against
    /// the account. SQL Server does not tell the client why a login failed (it hides the error state), so a login error always counts too.
    /// </summary>
    internal static bool IsSignInFailure(JsonElement line)
    {
        if (Text(line, "stage") == "signin") return Text(line, "reason") is "logon" or "sameLogin";
        var numbers = new List<int>();
        if (line.TryGetProperty("numbers", out var array) && array.ValueKind == JsonValueKind.Array)
            foreach (var n in array.EnumerateArray())
                if (n.TryGetInt32(out var value)) numbers.Add(value);
        var sspi = line.TryGetProperty("sspi", out var s) && s.ValueKind == JsonValueKind.True;
        return !numbers.Any(DatabaseErrors.Contains) && (sspi || numbers.Any(LoginErrors.Contains));
    }

    private static string Capital(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    private static string SqlAdvice(JsonElement line, DiscoveryDatabaseTarget target, int timeout)
    {
        var numbers = new List<int>();
        if (line.TryGetProperty("numbers", out var array) && array.ValueKind == JsonValueKind.Array)
            foreach (var n in array.EnumerateArray())
                if (n.TryGetInt32(out var value)) numbers.Add(value);
        var sspi = line.TryGetProperty("sspi", out var s) && s.ValueKind == JsonValueKind.True;
        var anonymous = line.TryGetProperty("anonymous", out var a) && a.ValueKind == JsonValueKind.True;
        bool Has(int[] set) => numbers.Any(set.Contains);
        var server = target.Server;
        var database = target.Database;

        var cause = Text(line, "detail");
        // A script that sends no error text, such as the one of Site Hygiene Live, says so with a flag.
        var certificate = line.TryGetProperty("certificate", out var flag) && flag.ValueKind == JsonValueKind.True;
        if ((certificate || CertificateCause().IsMatch(cause)) && !Has(DatabaseErrors) && !Has(LoginErrors))
            return $"The connection to SQL Server {server} was refused during the TLS handshake: the certificate of the SQL Server is not trusted by this computer, or its name does not match {server}. Select Trust server certificate in Settings, ConfigMgr, or install the certificate authority of the SQL Server on this computer, and use the name that the certificate has.";
        if (target.SignIn is { } signIn && !Has(DatabaseErrors) && (Has(LoginErrors) || sspi))
            return signIn.Account == SiteDatabaseAccountKind.SqlLogin
                ? $"SQL Server on {server} denied {signIn.Description}. Check the SQL Server login name and the password, and that SQL Server permits SQL Server authentication. The SQL Server login needs the db_datareader role on {database}."
                : $"The sign-in of {signIn.Description} to SQL Server {server} failed. Check the user name and the password, and that SQL Server admits the account with the db_datareader role on {database}. Wrong passwords count toward the account lockout of the domain.";
        if (target.SignIn is { } other && Has(PermissionErrors))
            return $"{Capital(other.Description)} cannot read the inventory views in {database} on {server}. It needs the db_datareader role on {database}.";
        if (Has(DatabaseErrors))
            return $"Database {database} does not exist on SQL Server {server}, or the {(target.SignIn is null ? "Windows login" : "login")} cannot open it. Check the database name.";
        if (Has(LoginErrors))
        {
            if (anonymous)
                return $"SQL Server on {server} received an anonymous login. Windows credentials do not pass through a second remoting hop without Kerberos delegation. Run the scan from a session that holds your own logon.";
            return $"SQL Server on {server} denied the Windows login. The account needs the db_datareader role on {database}.";
        }
        // A wrong database over the Shared Memory provider (Data Source=localhost) reports
        // 233 instead of 4060: the server drops the pipe during the login.
        if (Has(LoginDroppedErrors))
            return $"SQL Server on {server} closed the connection during the SQL Server login. Check the database name {database}, and that the account has the db_datareader role on it.";
        if (sspi)
            return $"Windows authentication to SQL Server {server} failed. Run the app as a domain account on a domain-joined computer, and check the SQL Server service principal name.";
        if (Has(PermissionErrors))
            return $"The Windows login cannot read the inventory views in {database} on {server}. The account needs the db_datareader role on {database}.";
        if (Has(TimeoutErrors))
            return $"SQL Server {server} did not answer within {timeout.ToString(CultureInfo.InvariantCulture)} seconds.";
        if (Has(NetworkErrors))
            return $"Cannot reach SQL Server {server}. Check the server name, the network path and the SQL Server firewall port.";
        return numbers.Count > 0
            ? $"The site database query on {server} failed with SQL error {numbers[0].ToString(CultureInfo.InvariantCulture)}."
            : $"The site database query on {server} failed.";
    }
}
