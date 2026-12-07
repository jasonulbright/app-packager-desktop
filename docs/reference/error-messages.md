# Error messages

This page lists the messages that App Packager Desktop shows, grouped by area. Each row gives the message, where it appears, the cause, and the fix.

- `<x>` marks a value that the app inserts.
- Where the table says "The code names no fix", the app gives no fix. Review the message text for the cause.
- For the most common messages, see also [Troubleshooting](../troubleshooting.md).

Areas:

1. [Command line](#command-line)
2. [Publish gates and App Packager page](#publish-gates-and-app-packager-page)
3. [Settings and data folders](#settings-and-data-folders)
4. [ConfigMgr connection](#configmgr-connection)
5. [Discover](#discover)
6. [WSUS](#wsus)
7. [Deployment Helper](#deployment-helper)
8. [DP Content Manager](#dp-content-manager)
9. [Pivots and Scripts](#pivots-and-scripts)
10. [Site Hygiene](#site-hygiene)
11. [Collections, Maintenance Windows and Compliance](#collections-maintenance-windows-and-compliance)
12. [Installer Analysis](#installer-analysis)
13. [Add from web, Add from file and Workbench](#add-from-web-add-from-file-and-workbench)
14. [Network, CVE, download and signing](#network-cve-download-and-signing)
15. [Other message families](#other-message-families)

## Command line

These messages come from `AppPackagerBuild.exe`. See [Command-line build](../core/command-line-build.md). Exit code 1 follows a refusal.

| Message | Cause | Fix |
|---|---|---|
| Unexpected argument '<arg>'. Run AppPackagerBuild --help for usage. | An argument does not start with `--`, or it is only `--`. | Use `--name value`. Run `--help`. |
| Option '--x' takes no value, or =true or =false. | A switch got a value other than true or false. | Give no value, `=true` or `=false`. |
| Option '--x' is given more than once. | The same option appears twice. | Give each option one time. |
| Unknown option '--x'. Run AppPackagerBuild --help for usage. | The name is in no option list. | Run `--help`. |
| Option '--x' needs a value. | A valued option is last, or another option follows it. | Add a value. |
| Option '--x' was given an empty value; pass a value or leave the option out. | A path, root, server or site option is empty. An unset variable in a scheduled task can cause this. | Pass a value, or leave the option out. |
| --application is required. Run AppPackagerBuild --help for usage. | A build has no `--application`. | Add `--application`. |
| Unknown target 'x'; expected ContentOnly, ConfigMgr, ConfigMgrAndIntune, IntuneOnly, ConfigMgrAndWSUS, WSUSOnly, IntuneAndWSUS, ConfigMgrAndIntuneAndWSUS. | The `--target` value is empty or not in the list. | Use a target from the Targets table of the [command-line build](../core/command-line-build.md#targets). |
| Unknown --on-existing value 'x'; expected Skip, Overwrite or Fail. | The value is not in the list. | Use a listed value. |
| Unknown --version-rule value 'x'; expected exact or minimum. | The value is not in the list. | Use a listed value. |
| restore writes the old operator back on the site. Run it again with --yes. | restore without the confirmation. | View the list that it printed, then run it again with --yes. |
| The deployments of 'x' were not read to the end, so the plan does not know whether it has a required deployment. | The deployment query printed no end marker. | Run the plan again; check the connection to the site. |
| --record-installed-value and --accept-exact-block need --version: the value belongs to one version. | No `--version`. | Add `--version`. |
| --record-installed-value and --accept-exact-block run alone: they do not stage or package. | Given with `--stage` or `--package`. | Run it alone. |
| --record-installed-value and --accept-exact-block are separate runs; give one. | Both options were given. | Run them one after the other. |
| --version '…' is empty, longer than 64 characters, or holds a control character, a space at an end, or '\|'. | The version is not usable as a key. | Give the version of the title. |
| --profile does not apply to --record-installed-value and --accept-exact-block … | `--profile` was given. | Remove it. |
| --record-installed-value '…' is not a version (…) | The value or the version does not start with a digit, is longer than 64 characters or holds another character. | Give the text that the installed product shows. |
| Unknown --supersedence value 'x'; expected off, replace or replace-uninstall. | The value is not in the list. | Use a listed value. |
| Replace and uninstall needs the version rule Exact. With Minimum, the detection of the old application still finds the new version after the uninstall, and the uninstall is reported as failed. Set the version rule to Exact, or set the supersedence mode to Replace or Off. | The supersedence mode is Replace and uninstall and the ConfigMgr version rule is Minimum, after the command line, the title override and the site default are resolved. | Set the version rule to Exact, or set the mode to Replace or Off. Nothing was created. |
| The version rule Exact cannot be applied for ConfigMgr: No installed value exists for ... | The Exact guard has no installed value for the clause and version (an MSI has its ProductVersion; any other title needs a recorded value), or the value differs from the expected value. | Set the version rule of the title to Minimum, record the installed value with a test install, or accept the block for this version. Nothing was created. |
| Option '--wsus-port' takes a port number from 1 to 65535. | The value is not a number from 1 to 65535. | Give a valid port. |
| Specify --stage, --package, or both. | The command has neither phase switch. | Add a switch. |
| A `<target>` package publishes the build staged in the same run; pass --stage together with --package. | `--package` without `--stage` for a target that names WSUS and one more destination. | Pass both. |
| Option '--x' takes a whole number of minutes. | `--estimated-minutes` or `--maximum-minutes` is not an integer. | Give a whole number. |
| Option '--x' does not apply to --cve-report. | A build-only option is used with `--cve-report`. | Remove the option. |
| Option '--x' applies to --cve-report only. | A CVE-only option is used in a build. | Remove the option. |
| Unknown report format 'x'; expected Html, Csv, Json, Xlsx, Markdown. | `--report-formats` has an unknown name. | Use the listed names. |
| Option '--webhook-url' takes an https URL. | The URL is not https. | Use https. |
| The monitor configuration is not valid JSON: <path>: <detail> | `monitor-config.json` cannot be parsed. | The code names no fix. Correct the file. |
| DownloadRoot is not configured: pass --download-root or set it in Settings. | No staging root exists. | Pass `--download-root`, or set it in Settings. |
| --version does not apply to staging a definition: a definition stages its latest version. Use --version with --package alone to publish the sealed build of that version. | `--version` with `--stage` on a definition. | Do as the message says. |
| <app> stages from a local installer folder, and no folder exists for it: pass --local-source-folder <folder>, or set the folder in Settings. | The definition has a local source and no folder is set. | Do as the message says. |
| No definition or packager script for application '<id>' under <searched>. | The application ID is unknown. | The code names no fix. Check the ID. |
| No sealed build of version '<v>' exists for this profile. Stage it first. A publish takes an exact build id, not the newest manifest on disk. | `--package --version` with no sealed build. | Stage the version first. |
| No WSUS server: pass --wsus-server or set the server in Settings, WSUS. | A WSUS target has no server. | Do as the message says. |
| WSUS publishing is unavailable: <reason> | The WSUS administration API was not found. | The code names no fix. The reason text comes from the probe. |
| --estimated-minutes and --maximum-minutes do not apply to build <id>: its sealed manifest records ... Stage with them, or leave them out. | Run overrides were given for a package of a sealed build. | Do as the message says. |
| Package refused: <reason> | A package run was refused. | The code names no fix. Review the reason. |

## Publish gates and App Packager page

See [App Packager page](../core/packages.md) and [Stage and publish](../core/stage-and-publish.md).

| Message | Where it appears | Cause | Fix |
|---|---|---|---|
| Publish requires Intune credentials. Open Settings, Intune, to configure Tenant ID, Client ID, and Client Secret. | App Packager page, at the start of a run | An Intune publish runs without credentials. | Do as the message says. |
| Publish requires a WSUS server. Open Settings, WSUS, to configure it. | App Packager page, at the start of a run | A WSUS publish runs without a server. | Do as the message says. |
| 'x' is not a publish target; nothing was packaged. Valid names: ConfigMgr, ConfigMgrAndIntune, IntuneOnly, ConfigMgrAndWSUS, WSUSOnly, IntuneAndWSUS, ConfigMgrAndIntuneAndWSUS. | Package step | The target name is empty or not one of the seven publish names. It is never read as ConfigMgr. | Use a valid name. |
| The Configuration Manager console is required. It is not detected on this workstation. | App Packager page, at the start of a run, for a ConfigMgr publish only | The variable `SMS_ADMIN_UI_PATH` or the module file is missing. | Install the console. See Tools in Settings. |
| SiteCode is required. Open Settings to configure. | App Packager page, at the start of a run | The site code is empty. | Do as the message says. |
| Content share root (UNC) is required. Open Settings to configure. | App Packager page, at the start of a run | The share root is empty. | Do as the message says. |
| The Configuration Manager console is not on this computer. | Tooltip of `Check ConfigMgr` | The console was not found. | Install the console. |
| <System> is not in use. Select it under Systems in Use in Settings. | Tooltip or message of a disabled button | The system is off in Systems in Use. | Select the system in Settings. |
| Intune credentials are required. Open Settings and set Tenant ID, Client ID, and Client Secret. | App Packager page | A target publishes to Intune without credentials. | Do as the message says. |
| No packagers selected. | App Packager page log | A button was pressed with no selected row. | Select at least one row. |
| SiteCode is required. Open Settings. | App Packager page log, `Check ConfigMgr` | The site code is empty. | Do as the message says. |
| Could not connect to site <code>. <reason> | App Packager page notice and log | The connection test at launch failed. The reason is one of the sentences of the site query: the console and its PowerShell module are not available, the site drive could not be opened, the SMS Provider does not serve the site code, the site refused or did not complete the query, or the site did not answer. A log line `ConfigMgr: Connection failed (<test>, <site>). <reason>` has the same reason. | Do as the reason says. |
| Stage: DownloadRoot is not configured. Open Settings. | App Packager page log | A stage of an installer drop or of a bring-your-own application ran with no download root. | Do as the message says. |
| Absent from ConfigMgr | Status column | The site has no application with that title. | None. This is a status, not a failure. |
| Application name is required. | Installer drop dialog | The field is empty. | Fill the field. |
| Version is required. | Installer drop dialog | The field is empty. | Fill the field. |
| Install args are required for a non-MSI installer. | Installer drop dialog | A non-MSI drop has no install arguments. | Fill the field. |
| Package refused: <reason> | App Packager page, bring-your-own run | The run was refused. | The code names no fix. Review the reason. |
| Skipped <app>: no installer source folder chosen. | App Packager page log | You cancelled the folder prompt. The prompt says: "Choose the folder that holds the <app> installer. A script cannot download it, so it stages from the copy that you put in this folder." and, for some applications, one more sentence that names the file. | Choose a folder. |

## Settings and data folders

| Message | Where it appears | Cause | Fix |
|---|---|---|---|
| Settings file could not be read: <path> (<reason>). Defaults are in use and nothing is written to that file until Settings is saved; that save first keeps the unreadable file as settings.json.unreadable-<timestamp>. | At start | `settings.json` is not valid or not readable. | Save the Settings page. The old file is kept. |
| The Deployment Target 'x' in the settings file is not valid, so the app publishes to no destination. Valid names: ConfigMgr, ConfigMgrAndIntune, IntuneOnly, ConfigMgrAndWSUS, WSUSOnly, IntuneAndWSUS, ConfigMgrAndIntuneAndWSUS. Select destinations in Settings, One Click. | At start | The stored value `Intune.DeploymentTarget` is not a valid name. | Select the default destinations in Settings, One Click, and save. |
| The Deployment Target in the settings file is empty. The app uses the default of that setting, ConfigMgr, until you select destinations in Settings, One Click. | At start | The stored value is empty and no default destinations are saved. | Select the default destinations in Settings, One Click, and save. |
| The staging folder changed from C:\temp\ap to <path>: other accounts can write under the old folder. Content staged earlier stays in the old folder; stage again before the next publish. | At start | The app moved the old default staging root. | Stage again. |
| These settings carry run overrides for this process and are not written. | Command line | A save was tried in a run that has overrides. | None. This is by design. |
| Staging folder '<f>' can be changed by other accounts (<list>). Use a folder that only your account and administrators can write, such as '<default>'. | Stage | The access list of the staging root is too wide. | Do as the message says. |
| APD user data cannot be stored under Program Files. | At start | The data root or the Workbench root is under Program Files. | Choose another root. |
| The user data folder cannot be a junction or symbolic link: <path> | At start | The data folder is a reparse point. | Use a normal folder. |
| The sidebar layout could not be saved. The change lasts until the application closes. | Main window | The app could not write the sidebar choice. | The code names no fix. |

## ConfigMgr connection

| Message | Cause | Fix |
|---|---|---|
| The ConfigurationManager PowerShell module was not found. Install the Configuration Manager console on this computer. | The module file is missing. | Do as the message says. |
| The SMS Provider <p> denied access. The account needs a ConfigMgr security role for site <code>. | The provider denied access. A variant of the text exists for this computer. | Do as the message says. |
| The CMSite drive for site <code> on <provider> could not connect. Check the site code and the SMS Provider in Settings, ConfigMgr. | The drive did not connect. | Do as the message says. |
| The ConfigMgr command <name> did not finish within N seconds. The session was restarted. | The command time limit passed. The default limit is 5 minutes. | The code names no fix. |
| The session did not connect to site <code> on <provider> within N seconds. | The connect limit passed. The default limit is 2 minutes. | The code names no fix. |

## Discover

See [Discover unmanaged software](../core/discover-unmanaged-software.md).

| Message | Cause | Fix |
|---|---|---|
| A site code or SQL overrides are required. Set the site code, or the SQL server and database, in Settings, ConfigMgr. | No site code and no SQL override. | Do as the message says. |
| The site code <x> is not three letters or digits. Correct it in Settings, ConfigMgr. | The site code is not valid. | Do as the message says. |
| The SQL Server for site <x> is not known (<reason>). Enter the SQL Server name in Settings, ConfigMgr. | The provider did not return the site definition, or it has no definition for the code, or it has no SQL Server name. | Do as the message says. |
| The choice was saved, but the lists could not be refreshed. Select Catalog on the App Packager page to see them. | After **Enable selected**, **Enable all** or **Don't ask again for selected**, the grid or the Catalog could not reload. | Select **Catalog** on the App Packager page. |
| Windows PowerShell could not start. Discover needs Windows PowerShell 5.1 (powershell.exe). | `powershell.exe` is missing. | Do as the message says. |
| SQL Server on <s> denied the Windows login. The account needs the db_datareader role on <db>. | The SQL login was denied. | Do as the message says. |
| Windows authentication to SQL Server <s> failed. Run the app as a domain account on a domain-joined computer, and check the SQL Server service principal name. | Windows authentication failed. | Do as the message says. |
| Cannot reach SQL Server <s>. Check the server name, the network path and the SQL Server firewall port. | No connection. | Do as the message says. |
| No password is stored for <account> on SQL Server <s>. A stored password is for one account and one SQL Server only. Enter it in Settings, ConfigMgr. Nothing was read: the signed-in account is not used instead. | Another [site database account](../core/discover-unmanaged-software.md#site-database-account): no password, or the account, the user name or the server changed. | Do as the message says. |
| The settings cannot be read (<reason>), so the account of the site database connection is not known. Nothing was read from the site database. Close the program that holds the file or repair it. Save settings replaces the file and keeps a copy of it. | A settings file is damaged or locked. | Do as the message says. |
| The site settings name the site database account kind '<kind>', which this version does not know. Nothing was read from the site database. The stored account and password stay. Use the version that saved them, or select a Site database account in Settings, ConfigMgr and save. | A later version, or an edit of the file, stored the account. | Do as the message says. |
| Another site database account needs the Discovery SQL Server or the SMS Provider host: enter one of the two boxes in Settings, ConfigMgr. The password is stored for that name. Nothing was read from the site database. | Both boxes are empty. | Do as the message says. |
| Not read: the last sign-in of <account> failed. The timed refresh did not try the sign-in again, so that a wrong password cannot lock the account. The cause can be a wrong password, a locked or expired account, or a domain controller that did not answer. Check the account, and change the account or the password in Settings, ConfigMgr. Select Test SQL or Refresh all to try the sign-in again, for example when the SQL Server was only starting or the domain controller is back. | A timed refresh of Site Hygiene Live after Windows or SQL Server refused the sign-in, or the Windows sign-in handshake failed. | Do as the message says. |
| Windows did not accept the sign-in of the Windows account <user> (Windows error <n>). Check the user name and the password in Settings, ConfigMgr. | Windows refused to prepare the sign-in. | Do as the message says. |
| The sign-in of the Windows account <user> to SQL Server <s> failed. Check the user name and the password, and that SQL Server admits the account with the db_datareader role on <db>. Wrong passwords count toward the account lockout of the domain. | Wrong password, no access for the account, or Windows authentication failed. | Do as the message says. |
| SQL Server on <s> denied the SQL Server login <name>. Check the SQL Server login name and the password, and that SQL Server permits SQL Server authentication. The SQL Server login needs the db_datareader role on <db>. | Wrong password, no such SQL Server login, or mixed mode is off. | Do as the message says. |
| SQL Server <s> saw the account <account>, not the Windows account <user>. Windows did not use that account for this connection, and SQL Server saw the signed-in account. Nothing was read. Check the user name, the password and the SQL Server name, use a SQL Server login, or run the app as that account. | The connection did not use the other account, for example because of a wrong password. | Do as the message says. |
| The sign-in of <account> could not be prepared: <detail>. Check that application control allows Windows PowerShell to compile code. | Windows PowerShell could not load the sign-in code. | Do as the message says. |
| A site code is required for the administration service. Set the site code in Settings, ConfigMgr. | Administration service source: no site code. | Do as the message says. |
| The SMS Provider host of site <site> is not known. Enter the FQDN of the SMS Provider in SMS Provider host in Settings, ConfigMgr. | Administration service source: no provider. | Do as the message says. |
| The SMS Provider <host> serves site <site>, but the site code in the settings is <site>. The scan has no result. Correct the SMS Provider host or the site code in Settings, ConfigMgr. | The provider belongs to another site. | Do as the message says. |
| The administration service on <host> did not name its site (<address>, class SMS_Identification). The scan has no result. <check> | The answer holds no site code. | Do as the message says. |
| The administration service on <host> gave no HTTP answer for <class> (<address>). <cause> | No connection, or a certificate problem. | The cause says what to check. |
| The administration service on <host> answered HTTP <status> for <class> (<address>). <check> | The service refused or failed the request. | Do as the message says. |
| A part of the class <class> cannot be read, also in the smallest range. The scan has no result. <failure> | Every range size failed. | Check the files AdminService.log and SMSProv.log of the SMS Provider. |
| The scan stopped after N seconds. | The scan time limit passed. The limit is 600 seconds. | The code names no fix. |
| SQL Server on <s> received an anonymous login. Windows credentials do not pass through a second remoting hop without Kerberos delegation. Run the scan from a session that holds your own logon. | Second-hop credentials. | Do as the message says. |

## WSUS

See [WSUS publishing](../core/wsus-publishing.md).

| Message | Cause | Fix |
|---|---|---|
| Connecting to WSUS <server>:<port> failed: <message>. <hint> | The connection failed. The hint says "The WSUS console on this computer must match the server version." or gives a TLS hint. | Follow the hint. |
| The account must be a member of the WSUS Administrators group on the server. | The server answered "not a WSUS Administrator" or "Unauthorized". | Do as the message says. |
| This computer must trust the WSUS signing certificate: import it into the Local Computer Trusted Publishers store, and into Trusted Root Certification Authorities when it is self-signed. In Settings, WSUS, Export certificate... saves it. | The server answered "Verification of file signature failed". | Do as the message says. In the window, the button is `Export certificate...` in Settings, WSUS. |
| The UpdateServicesPackages or WSUSContent share on the server is missing, not shared, or not writable. | The server answered "CreateDirectory failed". | Check the share. |
| WSUS rejected the package: <server text> <hint> | The server refused the publish. Other hints cover signing, a SQL timeout, too many categories, the console version and the cab size. | Follow the hint. |
| This application installs for the signed-in user. WSUS installs as SYSTEM, so a per-user installer would land in the wrong profile. | Refusal code PerUserInstall. | None. The app does not publish this application to WSUS. |
| This build installs through a custom command or script. WSUS runs the vendor installer with its silent arguments, so the customization would not reach the client. | Refusal code CustomInstall. | None. The app does not publish it. |
| This application has deployment-type variants. A WSUS update carries one installer, so the variant set cannot be published as one update. | Refusal code MultipleDeploymentTypes. | None. The app does not publish it. |
| The installer payload is N MB. A locally published update is one signed cab, and a cab cannot exceed 2047 MB. | Refusal code PayloadTooLarge. | The code names no fix. |
| WSUS server name '<x>' is not a host name. | The server name is malformed. | Correct the name. |

## Deployment Helper

See [Deployment Helper](../tools/deployment-helper.md) and [Deployment rings](../tools/deployment-rings.md).

| Message | Cause | Fix |
|---|---|---|
| A Required deployment installs on every device of the collection and needs its own confirmation, so nothing was created. | A Required deployment without the extra confirmation box. | Select the box. |
| Collection <id> is a built-in collection. Deployments to built-in collections are blocked. | The collection ID starts with `SMS`. | Choose another collection. |
| <object> is now deployed to collection <id> (deployment ID <x>), so no duplicate was created. | The same object is already deployed to the collection. | None. The app created nothing. |
| the audit log cannot be written, so the deployment was not created. <probe text> | The audit file is not writable. | Fix the audit path. Use `Check` on the Options tab. |
| another session of this product is creating a deployment of the same object to this collection now, or the lock file next to the audit log cannot be made. Nothing was created. Try again when that session finishes. | A target lock exists. | Do as the message says. |
| The change has no captured state, so it was not applied. Validate again. | The plan has no captured state. | Validate again. |

## DP Content Manager

See [DP Content Manager](../tools/dp-content-manager.md).

| Message | Cause | Fix |
|---|---|---|
| a removal needs the second confirmation. Nothing was removed. | A removal without the confirmation boxes. | Select the boxes. |
| N content would have no distribution point with the content installed (<names>). Select the box that accepts this. Nothing was removed. | The removal takes the last installed copy. | Do as the message says. |
| the audit log cannot be written, so nothing was removed. <probe text> | The audit file is not writable. | Fix the audit path. |

## Pivots and Scripts

See [Pivots and Scripts](../tools/pivots-and-scripts.md).

| Message | Cause | Fix |
|---|---|---|
| The administration service returned more data than the page reads. Narrow the query. | The answer is larger than 64 MB. | Narrow the query. |
| The SMS Provider name in Settings is not a host name. Enter the provider name without https:// or a path, normally the FQDN that its certificate carries. | `ProviderMachine` is malformed. | Do as the message says. |
| the plan was used already: a plan runs once. Prepare the plan again. | The plan was reused. | Prepare the plan again. |
| the plan is older than N minutes. The site can have changed since. Prepare the plan again. Nothing was sent. | The plan is older than 30 minutes. | Prepare the plan again. |
| Skipped: the script text on the site changed after the plan was made ... | The script hash changed. | Prepare the plan again. |

## Site Hygiene

See [Site Hygiene](../tools/site-hygiene.md) and [Site Hygiene Live](../tools/site-hygiene-live.md).

| Message | Cause | Fix |
|---|---|---|
| the plan is older than 15 minutes. Prepare it again on fresh data. | A fix plan is older than 15 minutes. | Prepare the plan again. |
| SQL is not set up. Enter the SQL Server of the site database in Options, or set the site code and SMS Provider so the SQL Server can be found. | No SQL Server is known. | Do as the message says. |
| The ConfigMgr session is connected to another site or SMS Provider than the settings name. Refresh again. | The settings changed after the connect. | Refresh again. |
| The SMS Provider did not answer the search for the site database in time. Refresh again, or enter the SQL Server in Options. | The search limit of 120 seconds passed. | Do as the message says. |

## Collections, Maintenance Windows and Compliance

See [Collection and Compliance](../tools/collection-and-compliance.md), [Collections and queries](../tools/collections-queries.md), [Maintenance Windows](../tools/maintenance-windows.md) and [Compliance](../tools/compliance.md).

| Message | Cause | Fix |
|---|---|---|
| Only a select query can be used here. The query must start with select. | The WQL text is not a select query. | Start with `select`. |
| The query can hold only one statement. Remove the semicolon. | The WQL text has a semicolon. | Remove it. |
| The query cannot hold a comment. Remove -- and the text after it. | The WQL text has a comment. A variant exists for `/*`. | Remove the comment. |
| Collection <c> has more than one window named <w>, so the window to change is not certain. Refresh the list and select the window again. | Two windows have the same name. | Do as the message says. |
| On a second run a builder creates a second configuration item and baseline with the same names ... so the page does not run it while objects with these names exist. Remove or rename them first. | The catalog entry is already deployed. | Do as the message says. |
| Remediation changes client settings and needs its own confirmation, so nothing was changed. | The remediation box is not selected. | Select the box. |
| The extracted builder does not match the shipped catalog, so it was not started. | A SHA-256 mismatch. | The code names no fix. |
| The change has no captured state, so it was not applied. Refresh the list and try again. | The change was not prepared. | Refresh the list and try again. |

## Installer Analysis

See [Installer Analysis](../tools/installer-analysis.md).

| Message | Cause | Fix |
|---|---|---|
| The path is a folder; open one installer file. | You gave a folder. | Open a file. |
| The file is larger than the analysis limit of <size>. | The file is over the limit of 8 GiB. | The code names no fix. |
| The file could not be analyzed; it may be damaged or not an installer. | The read failed. A second text, "The analysis stopped at the time limit.", covers the time limit. | The code names no fix. |
| 7-Zip <v> (<path>) is older than <min>; extraction is refused. Install 7-Zip <min> or newer. | The 7-Zip version is too old or cannot be read. | Install 7-Zip 25.01 or newer. |

## Add from web, Add from file and Workbench

| Message | Where it appears | Cause | Fix |
|---|---|---|---|
| Type the vendor and the application name on step 1. | Add from web, `Save Definition` | The fields are empty. | Fill them. |
| A user definition named <file> already exists. Existing definitions are never overwritten. | Add from web, `Save Definition` | The file name collides. | Use another application name. |
| A definition file named <file> already exists. Change the application name and save again. | Add from web (with step 4 values) and Add from file, save | The file name collides. | Change the application name. |
| Type the scraper URL and the pattern. | Add from web, `Test Scrape` | The fields are empty. | Fill them. |
| No version was found. Check the URL and the pattern. | Add from web, `Test Scrape` | The scrape returned nothing. | Do as the message says. |
| Set the download root in Settings. The installer is downloaded to the download root. | Add from web, step 4 | **Download Root (local staging)** is empty. | Set the folder in Settings. |
| Type the download URL on step 3. | Add from web, step 4 | The download URL is empty. | Fill the field. |
| Select Test Scrape on step 2 first. The download URL needs the version. | Add from web, step 4 | The address or the file name has a version token and no test ran. | Select **Test Scrape**. |
| The download is larger than the limit of <n> bytes. | Add from web, step 4 | The file is over 8 GiB. | The code names no fix. |
| The download is not an installer: <reason> | Add from web, step 4 | The file content does not match its extension. | Check the download URL. |
| The analysis was cancelled. / The analysis failed: <reason> | Add from web, step 4, and Add from file | You cancelled, or the reader failed. | Review the reason. |
| <n> files were dropped. Drop one installer at a time. | Add from file | You dropped several files. | Drop one file. |
| The path is a folder. Add from file takes one installer file. | Add from file | You dropped a folder. | Drop a file. |
| Add from file does not take <ext> files. Use an .msi, .exe, .msp, .msix, .appx, .msixbundle or .appxbundle file. | Add from file | The extension is not supported. | Use a supported file. |
| The result of the last added file is open. Select Done, then add the next file. | Add from file | A file was dropped while the result panel is open. | Select **Done**. |
| Type the application name. / Enter the application name. / Enter the version. | Add from file, `Save` | A required row is empty. | Fill the row. |
| Enter the silent install arguments. No silent switch could be derived. | Add from file, `Save`, and Add from web, save | A non-MSI installer has no install arguments. | Type the arguments. |
| The installer file changed after the analysis: <path>. Open the installer file again. | Add from file, `Save` | The file changed after the analysis. | Open the file again. |
| The definition was not saved: <reason> | Add from file, `Save` | The write failed. | Review the reason. |
| The new row is not in the App Packager. Press F5 on the App Packager to load it. | Result panel, `Stage now` | The grid does not list the new definition. | Select the grid, then press F5. |
| Another operation is running. Select Stage now again when it ends. | Result panel, `Stage now` | An operation runs on the App Packager page. | Wait, then select **Stage now** again. |
| <name> has no download source and no saved installer. Add the installer again with Add from file, or set a version source and a download URL in the Workbench. | Stage | The definition has no saved installer record. | Do as the message says. |
| The installer that Add from file saved for <name> is not found: <path>. Put the file back in that folder, or add the installer again with Add from file. | Stage | The saved file moved or was deleted. | Do as the message says. |
| The installer <path> changed after Add from file saved it: its SHA-256 is <a>, the saved SHA-256 is <b>. <outcome> Add the installer again with Add from file. | Stage | The saved file has another hash. | Do as the message says. |
| No applications were found. Load packagers or save a bring-your-own installer first. | Workbench | The Workbench opened with an empty list. | Do as the message says. |
| A replacement installer must be an .msi or an .exe file. Add other installer types with Add from file. | Workbench, `Replace installer...` | The file has another extension. | Choose an `.msi` or `.exe` file. |

## Network, CVE, download and signing

| Message | Cause | Fix |
|---|---|---|
| Request refused: not an https URL: <url> | A non-https request in the CVE path. | The code names no fix. |
| WARNING: Webhook URL is not https; not sent: <host> | The webhook in the configuration is not https. | Use https. |
| The timestamp server URL must begin with http:// or https://. | The timestamp URL is not valid. | Correct it. |
| Refused download URL '<url>': it is not an absolute http or https URL. | A definition has a bad URL. | Correct the definition. |
| GitHub API rate limit reached for <url> (HTTP <status>, <anonymous requests or token source>); it resets at <time>. Save a token in Settings, set GITHUB_TOKEN, or sign in with the GitHub CLI, to raise the limit; Settings shows the current budget. | Anonymous requests are limited to 60 each hour. | Do as the message says. |

## Other message families

These messages are fixed text in the code. They are not repeated above.

- A tool refuses a reports folder that is a junction or a symbolic link. Pivots and Scripts, Site Hygiene, DP Content Manager and the compliance builder have a message of this kind.
- Pivots and Scripts results and sending: the page has fixed texts for a failed wait, a stopped run, a partial result, nothing to export, an export that does not fit the view, and no results yet. The service has texts for a sent script, a running script and a script that changed during the send.
- WSUS hints: console version, TLS, and database timeout.
- Detection Tester: fixed texts in the Detection Tester contract.
- Inno Setup payload and 7-Zip version-read texts in Installer Analysis.
