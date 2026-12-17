# Troubleshooting

This page lists the most common messages of App Packager Desktop with their cause and their fix. Each entry has three parts: the message, the cause and the fix.

## What it does

The page helps you find the fix for a message that you see on the **App Packager** page, in the log, in a tooltip or in a dialog. [error-messages.md](reference/error-messages.md) lists all messages.

## When to use it

Use this page when a button is disabled, an operation fails, or a message names a setting.

## Requirements

None. Some fixes need rights on the ConfigMgr site or on the SQL Server of the site database.

## Steps

1. Review the message. A message in `<angle brackets>` shows a value that the application inserts.
2. Find the message in the tables below.
3. Do the fix.
4. Select the grid on the **App Packager** page, then press F5 to reload the list and test the ConfigMgr connection again.

## Review Publish and settings

A disabled **Review Publish** button shows a tooltip. It starts with `Needs setup before it publishes.` and names each system in use that is not ready. A line under the buttons holds the full reason of each system, the messages under [Messages when a run starts](#messages-when-a-run-starts). A disabled **Check ConfigMgr** button also names the missing setting. The **WSUS Updates** entry shows a message when no WSUS server is set. While an operation runs, the button is also disabled.

| Message | Cause | Fix |
|---|---|---|
| ConfigMgr is not in use. Select it under Systems in Use in Settings. (The tooltip of a disabled button begins with "Needs setup before it ...", for example "Needs setup before it checks ConfigMgr.") | The system is cleared under **Systems in Use**. The same text applies to Intune and WSUS with the system name. | Select the system under **Systems in Use** in **Settings**. Select **Save Settings**. |
| The Configuration Manager console is not on this computer. | The application did not find the Configuration Manager console. | Install the console. **Settings**, **Tools** shows if the application finds it. |
| Set the site code in Settings, ConfigMgr. | **Site Code** is empty. | Enter the site code on the **ConfigMgr** page of Settings. |
| Needs setup before it publishes. No system is in use: turn on ConfigMgr, Intune or WSUS in Settings, Systems in Use. | No system is selected. | Select a system under **Systems in Use**. Select **Save Settings**. |
| Set the WSUS server in Settings, WSUS. | WSUS is in use, and **WSUS Server** is empty. | Enter the server name on the **WSUS** page of Settings. |

## Messages when a run starts

| Message | Cause | Fix |
|---|---|---|
| Publish requires Intune credentials. Open Settings, Intune, to configure Tenant ID, Client ID, and Client Secret. | An Intune publish started without credentials. | Enter the credentials in **Settings**. |
| Publish requires a WSUS server. Open Settings, WSUS, to configure it. | A WSUS publish started without a server name. | Enter the server in **Settings**. |
| The Configuration Manager console is required. It is not detected on this workstation. | The environment variable `SMS_ADMIN_UI_PATH` is missing, or the module file is missing. | Install the Configuration Manager console on this computer. |
| SiteCode is required. Open Settings to configure. | The site code is empty. | Enter the site code. |
| Content share root (UNC) is required. Open Settings to configure. | The share root is empty. | Enter the UNC path under **Content Share Root (UNC)**. |
| SiteCode is required. Open Settings. | **Check ConfigMgr** ran with an empty site code. | Enter the site code. |
| No packagers selected. | A button was selected and no row is selected. | Select at least one row. |

## Install and start

| Message | Cause | Fix |
|---|---|---|
| You must install .NET Desktop Runtime to run this application. (dialog titled `ApplicationPackagerUI.exe`) | The application started without the .NET Windows Desktop Runtime 10.0.14 or newer (x64). This happens with the zip, or when the runtime was removed later. | Select **Download it now**, install the **Desktop Runtime**, **x64**, and start the application again. Or run the installer: it installs the runtime. |
| The .NET Windows Desktop Runtime 10.0.14 or newer is required and could not be downloaded. | The installer could not reach Microsoft. | Check the internet connection and the proxy. Or install the runtime from [dotnet.microsoft.com](https://dotnet.microsoft.com/download/dotnet/10.0) and run the installer again. |
| The .NET Windows Desktop Runtime download failed a safety check. | The download was not from an https address of Microsoft, was not signed by Microsoft Corporation with a valid signature, or was older than the minimum. The installer did not run it. | Install the runtime from [dotnet.microsoft.com](https://dotnet.microsoft.com/download/dotnet/10.0) and run the installer again. |
| The .NET Windows Desktop Runtime 10.0.14 or newer was not installed. The installation was declined or failed. | You declined the Windows consent window, or the runtime installer failed. | Run the installer again and accept the consent window. Or install the runtime by hand. |

## ConfigMgr connection

| Message | Cause | Fix |
|---|---|---|
| Could not connect to site `<code>`. followed by the reason | The connection test failed when the list loaded. The notice and the log line "ConfigMgr: Connection failed" show the same reason. | Do as the reason says. Check **Site Code** and **SMS Provider Host**. Check that the console is on this computer. |
| The ConfigurationManager PowerShell module was not found. Install the Configuration Manager console on this computer. | The module file is missing. | Install the console. |
| The SMS Provider `<p>` denied access. The account needs a ConfigMgr security role for site `<code>`. | The provider refused the account. | Give the account a ConfigMgr security role for the site. |
| The CMSite drive for site `<code>` on `<provider>` could not connect. Check the site code and the SMS Provider in Settings, ConfigMgr. | The CMSite drive did not connect. | Check **Site Code** and **SMS Provider Host**. |

## Settings file

| Message | Cause | Fix |
|---|---|---|
| Settings file could not be read: `<path>` (`<reason>`). Defaults are in use and nothing is written to that file until Settings is saved. | `settings.json` is not valid or not readable. | Select **Save Settings** to replace the file. The save keeps the unreadable file as `settings.json.unreadable-<timestamp>`. |

## Discover unmanaged software

| Message | Cause | Fix |
|---|---|---|
| A site code or SQL overrides are required. Set the site code, or the SQL server and database, in Settings, ConfigMgr. | No site code and no SQL override. | Enter **Site Code**, or **Discovery SQL Server** and **Discovery Database**. |
| The site code `<x>` is not three letters or digits. Correct it in Settings, ConfigMgr. | The site code is not valid. | Correct **Site Code**. |
| The SQL Server for site `<x>` is not known (`<reason>`). Enter the SQL Server name in Settings, ConfigMgr. | The SMS Provider did not return the SQL Server name. | Enter **Discovery SQL Server**. |
| Windows PowerShell could not start. Discover needs Windows PowerShell 5.1 (powershell.exe). | `powershell.exe` is missing. | Install Windows PowerShell 5.1. |
| SQL Server on `<s>` denied the Windows login. The account needs the db_datareader role on `<db>`. | The SQL login was refused. | Give the account the `db_datareader` role on the database. |
| Windows authentication to SQL Server `<s>` failed. Run the app as a domain account on a domain-joined computer, and check the SQL Server service principal name. | Windows authentication failed. | Run the application as a domain account on a domain-joined computer. |
| Cannot reach SQL Server `<s>`. Check the server name, the network path and the SQL Server firewall port. | The connection failed. | Check the server name, the network path and the firewall port. |
| The scan stopped after `<N>` seconds. | The scan reached its time limit of 600 seconds. | The message names no fix. |
| SQL Server on `<s>` received an anonymous login. Windows credentials do not pass through a second remoting hop without Kerberos delegation. Run the scan from a session that holds your own logon. | A second hop passed no credentials. | Run the scan from a session that holds your own logon. |

## Check Latest

| Message | Cause | Fix |
|---|---|---|
| The **Status** column shows **Error**. The log shows "ERROR: Could not determine latest version for `<application>`". | The vendor lookup returned no version. | Review the log for the reason. The grid shows only **Error**. |

## Limits

- App Packager Desktop does not support Windows contrast themes. Its windows keep their light or dark colors when a contrast theme is on.
This page lists a selection of the messages. The tools show more messages. The Discover scan time limit is 600 seconds.

## Related pages

See [error-messages.md](reference/error-messages.md) for all messages and [Settings page](core/settings-page.md) for every setting.
