# Discover unmanaged software

## What it does

**Discover** reads the Add/Remove Programs inventory of the ConfigMgr site and matches it against the catalog. It reads the inventory from the site database over SQL (the default) or from the administration service of the SMS Provider. The setting **Discovery source** selects one of the two for each site. It offers an application when the inventory has its name (and its version, when the definition names one). It has two buttons:

- **Discover not selected** offers only applications that the Catalog hides, that you did not dismiss, and that have no ConfigMgr application.
- **Discover all** offers every match: also applications that the grid already lists, that you dismissed, or that already have a ConfigMgr application.

An application that you accept appears in the App Packager grid with a check mark. You can then use **Check latest**, **Check ConfigMgr**, **Stage** and **Review publish** on it.

Discover reads application names and versions only. It reads no device name, no device identifier, no device count and no publisher. It shows no count of devices.

## When to use

- Use Discover to find the software that the inventory lists and that nobody has packaged for ConfigMgr yet.
- Use it after hardware inventory ran on new clients.
- Use **Discover all** to select every installed application that the catalog supports, packaged or not.
- **Discover not selected** considers only applications that are hidden in the [Catalog](applications.md).

## Requirements

For both sources:

- ConfigMgr selected under **Systems in Use** in Settings.
- Hardware inventory that collects the Add/Remove Programs classes.
- The Configuration Manager console is not needed.

For the source **Site database (SQL)**:

- A **Site code** in Settings, **ConfigMgr**, or both **Discovery SQL Server** and **Discovery database**. The default site code is `MCM`. Save your own site code before you use Discover.
- Windows PowerShell 5.1. Discover runs its query through `powershell.exe`.
- A [site database account](#site-database-account) that can sign in to SQL Server. The default is the signed-in Windows account: a domain account on a domain-joined computer.
- The role `db_datareader` on the site database `CM_<site code>` for that account.

The database views bypass the role-based access of ConfigMgr. The scan reads the inventory of all devices, whatever scope your console role has.

For the source **Administration service (SMS Provider, HTTPS)**:

- The **Site code** of the site.
- The SMS Provider in **SMS Provider host**, as the FQDN that its certificate carries. With an empty box, the app uses the provider that the suite launcher names, or the CMSite drive that has the name of the site code. It does not use the drive of another site.
- The SMS Provider must serve the site of **Site code**. The app checks this before it reads the inventory.
- The account that runs the app must be an administrative user of ConfigMgr that can read applications and inventory. The app signs in with this Windows account. It has no field for other credentials.
- HTTPS port 443 to the SMS Provider.
- This computer must trust the certificate of the administration service, and the name in **SMS Provider host** must be in the certificate. The site uses its self-signed certificate unless you bind a certificate of your PKI. The app has no option to accept a certificate that this computer does not trust.
- No access to the site database is necessary.
- The app does not connect through a proxy or a cloud management gateway.

The result covers only what the role of your account can read. The SMS Provider returns only the devices and the applications that the account can view. An application that the account cannot view can show as not managed.

[Site Hygiene Live](../tools/site-hygiene-live.md) still reads the site database over SQL. The setting **Discovery source** does not change it.

The rights of each page are in [Permissions](../reference/permissions.md).

## Steps

### Set up Discover

1. Select **Settings** in the sidebar.
2. Select the page **ConfigMgr**. The heading is **ConfigMgr connection**. The Discover fields are in the group **Discover unmanaged software**.
3. Check **Site code** and **SMS Provider host**.
4. Select the **Discovery source**: **Site database (SQL)** or **Administration service (SMS Provider, HTTPS)**. For the administration service, do step 8 next. Steps 5 to 7 apply to the site database.
5. Optional: enter **Discovery SQL Server**. Enter the SQL Server instance of the site database, for example `sqlserver.example.com` or `server\instance`.
6. Optional: enter **Discovery database**, for example `CM_MCM`.
7. Optional: select a [site database account](#site-database-account) other than the signed-in account.
8. Select **Save settings**.

With both optional boxes empty, Discover reads the SQL Server name and the database name from the SMS Provider. It uses DCOM first and WinRM second. When you fill both boxes, Discover needs no site code and no provider. When a site code is missing, fill both boxes.

![The ConfigMgr page of Settings with the Discovery fields](../images/core-discover-settings.png)

The **Discovery SQL Server** box takes `name`, `name,port` or `name\instance`. To show **Encrypt the connection**, **Trust server certificate** and **Test connection**, right-click the group and select **Discovery connection options**. They also show after a scan or a test, and while one of the two check boxes is selected. **Encrypt the connection** asks SQL Server for an encrypted connection. **Trust server certificate** accepts a certificate that this computer does not trust (self-signed, or issued by an unknown authority); it is the same option as in Site Hygiene, Live, and it is stored for the site. **Test connection** connects with the values on the page, makes a small test read and shows the result or the error under the buttons. With the site database, it reads one row of the inventory views. With the administration service, it reads the site code of the SMS Provider, one application, and at most one row of each of the two inventory classes for one resource. **Encrypt the connection** and **Trust server certificate** apply to SQL only. With the administration service selected, **Test connection** shows without the right-click. When the **Discovery database** box is empty, Discover reads the database name from the site definition, and uses `CM_<site code>` when the definition has none.

### Site database account

**Site database account** selects the account of every connection to the site database: **Discover not selected**, **Discover all**, the setup checklist scan, **Test connection**, and [Site Hygiene Live](../tools/site-hygiene-live.md) (the two database views and **Test SQL**). The value is kept for each site.

| Value | What SQL Server sees | What you need |
|---|---|---|
| **Signed-in Windows account** (default) | The Windows account that runs the app. | `db_datareader` for that account. |
| **Another Windows account** | The account that you enter in **User name**, as `DOMAIN\user` or `user@domain`. | Its password, and `db_datareader` for it. |
| **SQL Server login** | The SQL Server login that you enter in **User name**. | Its password, `db_datareader` for the login, and SQL Server authentication permitted on the SQL Server. |

**The computer account.** The app has no separate choice for the computer account. Windows presents the computer account to a SQL Server on another computer only when the app itself runs as the local system account or the network service account. Then select **Signed-in Windows account**, and give `db_datareader` to the computer account, `DOMAIN\COMPUTER$`. An app that you start on your desktop with your own account never uses the computer account. The command-line build does not read the site database. See [LocalSystem account](https://learn.microsoft.com/windows/win32/services/localsystem-account).

**Another Windows account.**

- Only the connection to SQL Server uses this account. Files, the SMS Provider and the console steps use the signed-in account.
- When **Discovery SQL Server** or **Discovery database** is empty, the app reads the name from the SMS Provider with the signed-in account. If that account has no ConfigMgr rights, fill both boxes.
- SQL Server checks the password. A wrong password counts toward the account lockout of the domain. Select **Test connection** after a change.
- Windows uses these credentials for network connections only. After the connection opens, the app asks SQL Server which account it authorizes. If that is the signed-in account, the app stops and reads nothing.
- Windows PowerShell must be able to compile code (`Add-Type`). Application control that blocks this stops the sign-in.
- The sign-in uses [LogonUser](https://learn.microsoft.com/windows/win32/api/winbase/nf-winbase-logonuserw) with new credentials, inside the Windows PowerShell process that reads the database.

**SQL Server login.**

- SQL Server must permit [SQL Server authentication](https://learn.microsoft.com/sql/relational-databases/security/choose-an-authentication-mode) (mixed mode). ConfigMgr does not need mixed mode, and mixed mode adds logins that an attacker can try. Prefer a Windows account where you can. The app does not change the SQL Server.
- SQL Server always encrypts the password when the SQL Server login signs in. To encrypt the data also, select **Encrypt the connection**. That check box applies to Discover, **Test connection** and Site Hygiene Live, with every account.
- The SQL Server login name and the password have at most 128 characters.

**The password.**

- **Save settings** stores the password encrypted for your Windows user (DPAPI) in the global `settings.json`. It is never stored as plain text. It is not in the log, in a script file, on a command line, in a site file or in an import from another site. The app sends it to the Windows PowerShell process on its standard input.
- A stored password fits one site, account, user name and **Discovery SQL Server** (the **SMS Provider host** while that box is empty). Another account needs one of these two boxes. After a change of one of these, enter the password again. Also enter it again on another computer or for another Windows user.
- Leave the **Password** box empty to keep the stored password. Select **Signed-in Windows account** and **Save settings** to delete it.
- Without a stored password that fits, a scan fails with a message. The app does not use the signed-in account instead.
- **Test connection** shows the account that SQL Server saw.

**When the app does not open the site database.**

- A settings file of the site, or the global `settings.json`, cannot be read: it is damaged, or another program holds it. The app then does not know the account, and it does not use the signed-in account instead. The same holds when the settings file of the site is missing while a backup or copy of it names another account, and when `settings.json` is missing while the settings file of the site names another account. A writer that replaces a file for a moment does not cause this: the app waits for the file. The same holds when the settings file of a site that was used is missing while a password is stored for the site. A site that was added again has no settings file and no other files yet, and is not refused.
- The site settings name an account kind that this version does not know, for example one that a later version saved. **Save settings** keeps the account and its password until you select a **Site database account**.
- Another account is selected, and **Discovery SQL Server** and **SMS Provider host** are both empty.
- Windows or SQL Server refused a sign-in with another account during Site Hygiene Live: a wrong password or user name, a disabled account, or an account that SQL Server does not admit. The timed refresh then does not read **Client Health** and **Inactive Devices**, and does not try the sign-in again, until you change the account, the password or the SQL server, select **Refresh all**, or **Test SQL** connects. A failure of the Windows sign-in handshake (SSPI) holds the refresh too. Its cause can be a locked or expired account, a wrong SQL Server name, or a domain controller that did not answer, and a repeat can count against the account. SQL Server does not tell the client why it refused a sign-in, so the hold also starts when SQL Server only started or the domain controller was not reachable. Check the account, then select **Test SQL** or **Refresh all**.

### Find the applications

1. For **Discover not selected** only: select **App Packager** in the sidebar. Select **Catalog**. Clear the check box of each application that Discover must consider. Select **Save**.
2. Close the Catalog.
3. Select **Settings**, then **ConfigMgr**. Select **Discover not selected** to scan only the applications that you cleared in the Catalog and did not dismiss. Select **Discover all** to scan every application, also the applications that you selected or dismissed and the applications that have a ConfigMgr application.
4. Wait for the scan. The text under the two buttons shows `Reading Add/Remove Programs inventory from the ConfigMgr site database...`, or `...from the ConfigMgr administration service...`. Select **Cancel** on the App Packager page to stop the scan.
5. View the text under the buttons and the log. They show the number of applications that Discover found, for example `Discovered 3 apps.`, or the error that ended the scan.
6. If Discover found applications, read the prompt. The prompt title is **Discover unmanaged software**. The text is `Discovered <N> apps. Enable console view?`. After **Discover all**, the text is `Found <N> supported apps installed on devices. Enable console view?`.
7. Select the applications in the list. The columns are **Application** and **Vendor**, with a check box in front. After **Discover all**, the columns **In grid** and **In ConfigMgr** also show. The list is sorted by the ConfigMgr name of the application. Press Space to select or clear the row that has the focus.

![The Discover unmanaged software prompt with the list of applications](../images/core-discover-prompt.png)

8. Select one of the four buttons.

| Button | Effect |
|---|---|
| **Enable selected** | Shows the selected applications in the App Packager grid and checks their rows. |
| **Enable all** | Shows every application of the list in the App Packager grid and checks their rows. |
| **Not now** | Closes the prompt and changes nothing. The next scan offers the applications again. |
| **Don't ask again for selected** | Keeps the selected applications hidden. Later scans leave them out. The prompt of **Discover all** does not have this button. |

When you select **Enable selected** or **Don't ask again for selected** and no row is selected, the prompt stays open and changes nothing. The note line shows `Select at least one app, or select Enable all.` or `Select the apps to leave out of later discoveries. Nothing changed.`

After **Enable selected** or **Enable all**, the log shows `<N> app(s) added to the grid. Show or hide them with Catalog on the App Packager page.` Enabling an application shows its row and checks it. Select **Check ConfigMgr** to see its real state.

### Scan from the setup checklist

The step **Discover unmanaged software** of the [setup checklist](../getting-started.md#the-setup-checklist) runs the same scan. **Scan Site Inventory** (or **Scan Again**) reads the applications that the Catalog hides, or every application when the Catalog hides none. The scan of every application is the same as **Discover all**, so it also offers applications that have a ConfigMgr application. The prompt opens with every found application selected. You still select the button. The app keeps the time of the scan, the number of matched products and your choice for each site, in `discovery-scan.json`. **Skip Scan** completes the step for the site without a scan. The scan does not start by itself.

### Offer the dismissed applications again

1. Select **Settings** in the sidebar.
2. Select the page **ConfigMgr**.
3. View the line `<N> applications hidden from Discover`. For one application it reads `1 application hidden from Discover`.
4. Select **Clear list**. The line changes to `0 applications hidden from Discover after Save settings`.
5. Select **Save settings**.

## How the match works

- A definition names its Add/Remove Programs entry with `ArpName`. The value is one or more wildcard patterns, separated by ` | `. The value `none` means that the application has no stable entry. The optional `ArpVersion` and `ArpArch` fields narrow the match by version and by architecture. 299 of the 323 shipped definitions carry a pattern.
- With the site database, Discover reads these database views: `v_GS_ADD_REMOVE_PROGRAMS`, `v_GS_ADD_REMOVE_PROGRAMS_64`, `v_Applications` and `v_ConfigurationItems`. It reads two columns of the inventory, the display name and the version.
- Some applications share one name with a sibling: Citrix Workspace CR and LTSR, QGIS and QGIS LTR, NVIDIA GeForce and RTX Enterprise, and the Microsoft 365 Apps x64 and x86 editions with Project and Visio. Discover cannot tell which variant a client runs. It offers one application of each group and never offers its siblings.
- An application counts as managed when a current ConfigMgr application title starts with its ConfigMgr name, and the rest is a version or a detail in parentheses. A title with another installer method (EXE or MSI) or another architecture does not count. **Check ConfigMgr** uses the same rule.
- Discover offers an application only when it has an `ArpName` other than `none` and matches at least one inventory row (name, and version and architecture when the definition has them). **Discover not selected** also requires that the application is hidden, not dismissed and has no ConfigMgr application.

## Options and settings

| Setting | Default | Effect |
|---|---|---|
| **Discovery source** | **Site database (SQL)** | Where Discover reads: the site database or the administration service. The value is kept for each site (`DiscoverySource`: `SqlDatabase` or `AdminService`). |
| **Discovery SQL Server** | empty | Empty means the SQL Server of the site, read from the SMS Provider. |
| **Discovery database** | empty | Empty means the database of the site, `CM_<site code>`. |
| **Site database account**, **User name**, **Password** | **Signed-in Windows account** | The account of every connection to the site database. See [Site database account](#site-database-account). |
| **Not offered by Discover** | empty | The applications that Discover no longer offers. **Clear list** empties it when you select **Save settings**. |

Discover also changes two lists in `settings.json`: `DiscoveryDismissed` and `DiscoveryEnabled`. Neither list holds a credential. See [Settings](../reference/settings.md).

The SMS Provider for the site lookup comes from these places, in this order: **SMS Provider host**; the environment variable `SUITE_CM_PROVIDER`; the CMSite drive that has the name of the site code; the first CMSite drive.

## How the administration service is read

- The app sends GET requests to `https://<SMS Provider host>/AdminService/wmi/`. First it reads the property `ThisSiteCode` of the class `SMS_Identification`. When the SMS Provider serves another site than **Site code**, the scan ends with an error and reads no inventory. Then it reads three classes: `SMS_ApplicationLatest` (the property `LocalizedDisplayName`, applications that are not expired), `SMS_G_System_ADD_REMOVE_PROGRAMS` and `SMS_G_System_ADD_REMOVE_PROGRAMS_64` (the properties `DisplayName` and `Version`).
- Every query names the properties in `$select`. No query selects `ResourceID` or another client property.
- The SMS Provider can fail on a very large read. The app therefore reads the inventory in ranges. `ResourceID` shows only in the range condition of `$filter`. The app does not read the largest ID of the site.
- When a range fails (HTTP 408 or 5xx, no answer in 30 seconds, a connection that ends before the complete answer arrives, or an answer larger than 64 MB), the app halves the range and reads again. When the smallest range also fails, the scan ends with an error. A scan never gives a partial result.
- The site database and the administration service give the same candidates for the same inventory and the same rights. The match rules are the same.

The administration service is described in [What is the administration service in Configuration Manager?](https://learn.microsoft.com/intune/configmgr/develop/adminservice/overview).

## Limits

- A scan stops after 600 seconds, when you select **Cancel**, and when you close the main window. The connection to SQL Server has a limit of 30 seconds. One request to the administration service has a limit of 30 seconds.
- Discover sends no request to the internet. With the site database, it connects to the SMS Provider (CIM over DCOM, then WinRM) and to the site database (SQL Server, Windows authentication, read-only). With the administration service, it connects to the SMS Provider over HTTPS only.
- Discover reads inventory that clients have reported. When the inventory has no rows, it reports `No inventory data`.
- Discover offers one application of each sibling group. See above.
- With the site database, Discover reads the inventory of all devices, not only the devices in your security scope. With the administration service, it reads only what the role of your account can read. The result holds no device identity.
- The administration service source was not tested with an account that has a limited role, with a central administration site or with application groups.

## Troubleshooting

All messages in the log start with `Discover unmanaged software:`. The same text shows under the two buttons in Settings and in the line under the grid of the App Packager page.

A failure message names what was tried and what failed. A database error ends with `Server <s>, database <db>. Error: <type> <number>: <text>`, where `<type>` is the exception type, `<number>` the SQL Server error number and `<text>` the text of the error, for example `The certificate chain was issued by an authority that is not trusted.` The text before it says what to check. A failed lookup of the SMS Provider names the failure of each protocol (DCOM and WinRM).

| Message | Cause | Fix |
|---|---|---|
| The button is disabled. The tooltip reads `ConfigMgr is not in use...`, `Set the site code, or the SQL server and database, in Settings, ConfigMgr.` or `Set the site code in Settings, ConfigMgr.` | ConfigMgr is not in use, or a required setting of the source is empty. | Fix the setting that the tooltip names. |
| `A site code or SQL overrides are required...` | No site code and no SQL override. | Enter a site code, or both SQL boxes. |
| `The site code <x> is not three letters or digits...` | The site code is not three characters. | Correct the **Site code**. |
| `The SQL Server for site <x> is not known (<reason>). Enter the SQL Server name in Settings, ConfigMgr.` | The provider did not return the site definition, or no provider is set. | Enter **Discovery SQL Server** and **Discovery database**. |
| `Windows PowerShell could not run the scan (<type>: <text>)...` | `powershell.exe` is not available, or application control blocks it. | Install or repair Windows PowerShell 5.1. Allow it to start a script from the temporary folder. |
| `The site database query on <s>, database <db>, did not finish (exit code <n>, <text>)...` | The script ended without a result: Constrained Language Mode, AppLocker or a missing component. | View the exit code and the text. Allow the script to run in Windows PowerShell 5.1. |
| `...did not return the site definition: <reason>. Check that the provider name is the SMS Provider computer...` | DCOM and WinRM to the SMS Provider failed. | Enter the SMS Provider computer in **SMS Provider host**, or enter **Discovery SQL Server** and **Discovery database**. |
| `SQL Server on <s> denied the Windows login. The account needs the db_datareader role on <db>.` | SQL Server denied access to the account. | Give the account `db_datareader` on the database. |
| `Windows authentication to SQL Server <s> failed. Run the app as a domain account on a domain-joined computer...` | Windows authentication failed. | Run the app as a domain account on a domain-joined computer. Check the service principal name of the SQL Server. |
| `SQL Server on <s> received an anonymous login...` | The credentials did not pass a second remoting hop. | Run the scan from a session that holds your own logon. |
| `Cannot reach SQL Server <s>. Check the server name, the network path and the SQL Server firewall port.` | No connection. | Check the name, the network path and the firewall. |
| `Database <db> does not exist on SQL Server <s>, or the Windows login cannot open it. Check the database name.` | Wrong database name or no access. | Correct **Discovery database**. |
| `The Windows login cannot read the inventory views in <db> on <s>...` | The account cannot read the views. | Give the account `db_datareader` on the database. |
| `SQL Server <s> did not answer within <N> seconds.` | The query timed out. | Check the load of the SQL Server. Run Discover again. |
| `The scan stopped after <N> seconds.` or `the query did not finish within 600 seconds and was stopped.` | The scan reached its time limit. With the administration service, the message also names the host. | Run Discover again. With the administration service, check `AdminService.log` and `SMSProv.log` on the SMS Provider. |
| `No inventory data: the site database has no Add or Remove Programs rows...` | Hardware inventory does not collect Add/Remove Programs. | Enable the Add/Remove Programs classes in hardware inventory. |
| `A site code is required for the administration service...` | Administration service: no site code. | Enter **Site code**. |
| `The SMS Provider host of site <x> is not known. Enter the FQDN of the SMS Provider...` | Administration service: no provider is set and no CMSite drive of the site gives one. | Enter **SMS Provider host**. |
| `The SMS Provider <host> serves site <x>, but the site code in the settings is <y>. The scan has no result...` | The provider belongs to another site. | Correct **SMS Provider host** or **Site code**. |
| `The administration service on <host> did not name its site...` | The answer holds no site code. | Check that the host is the SMS Provider of the site, and the account. |
| `The administration service on <host> gave no HTTP answer for <class> (<address>). <cause>` | No connection, or the certificate is not trusted or has another name. | Do as the cause says. Check the name, port 443 and the certificate. |
| `The administration service on <host> answered HTTP 401 for <class>...` | The Windows account was not accepted. | Run the app as a domain account on a domain-joined computer. Use the FQDN of the SMS Provider. |
| `The administration service on <host> answered HTTP 403 for <class>...` | The account is not allowed to read. | Give the account a ConfigMgr security role that reads applications and inventory. |
| `The administration service on <host> answered HTTP 404 for <class>...` | The host is not the SMS Provider, the service does not run, or the class does not exist. | Check the host name and hardware inventory. |
| `A part of the class <class> cannot be read, also in the smallest range. The scan has no result...` | The SMS Provider failed on every range size. | Check `AdminService.log` and `SMSProv.log` on the SMS Provider. |
| `No inventory data: the administration service on <host> returned no Add or Remove Programs rows...` | Hardware inventory does not collect the classes, or the role of the account cannot read the devices. | Check hardware inventory and the role. |
| `the settings could not be saved. Nothing changed.` | `settings.json` could not be written. | Check the data folder. See [Data folders](../reference/data-folders.md). |

## Links

- [Introduction to hardware inventory](https://learn.microsoft.com/intune/configmgr/core/clients/manage/inventory/introduction-to-hardware-inventory): Explains hardware inventory.
- [How to configure hardware inventory in Configuration Manager](https://learn.microsoft.com/intune/configmgr/core/clients/manage/inventory/configure-hardware-inventory): Shows how to configure hardware inventory.
- [Introduction to software inventory in Configuration Manager](https://learn.microsoft.com/intune/configmgr/core/clients/manage/inventory/introduction-to-software-inventory): Explains software inventory.
- [Windows Installer Properties for the Uninstall Registry Key](https://learn.microsoft.com/windows/win32/msi/uninstall-registry-key): Lists the Uninstall registry values that Windows Installer writes.
