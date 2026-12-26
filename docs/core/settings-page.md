# Settings page

The Settings page holds the settings of App Packager Desktop. This page describes each section in the order that the page shows it. The list of sections is on the left. To change the width of the list, drag the handle between the list and the section.

## What it does

The Settings page sets the systems in use, the connection details, the publish options and the signing policy. It stores them in `settings.json` in the data folder `%LOCALAPPDATA%\AppPackager`. The Sidebar page applies at once, and so does the **Columns** choice of the Application Settings page. Every other setting is stored when you select **Save Settings**.

## When to use it

Use the page to finish or change the setup, for example when a site, share, certificate or key changes. [reference/settings.md](../reference/settings.md) lists every setting with its default and storage key.

## Requirements

- A save writes to the data folder of the current Windows user. The folder cannot be a junction or a symbolic link. It cannot be under Program Files.

## Steps

1. Select **Settings**, the last entry of the sidebar.
2. Change the values in the sections below.
3. Review the line below the list of pages. It reads **Unsaved changes** when the page holds an edit that is not saved, and **No unsaved changes** when it holds none. A value that you change back reads as saved. When **Save Settings** cannot store a value as you typed it, for example a port that is not valid, the line keeps **Unsaved changes**.
4. Select **Save Settings** in the page header, at the top right. The snackbar shows "Settings saved."
5. To discard unsaved edits, select **Discard Changes** next to it. The button reloads every setting on the page from the saved settings.

![The General page of Settings, with the tree of pages at the left](../images/core-settings-top.png)

The theme choice **Dark Theme** or **Light Theme** is on the **General** page, under **Appearance**. The window changes at once when you select a theme. **Save Settings** stores the choice. The default theme is **Dark Theme**.

The **General** page also has the groups **Updates**, **Setup**, **Organization** and **Import**. Under **Setup**, the button **Setup Checklist** opens the setup checklist beside the grid of the App Packager page.

## Options and settings of this page

### Search settings

To show the box **Search Settings** above the list of pages, press Ctrl+F, or right-click the list and select **Search Settings**. The box finds pages and the fields on every page.

1. Type one or more words. The results show in place of the list of pages. Each result shows the name of the page or field, and then the path of its page, for example `Use SSL   -   Connections > WSUS`.
2. To open a result, select it with the mouse. You can also press **Enter** in the box to open the first result. Or press the **Down** arrow, use the arrow keys, and press **Enter**.
3. The page opens and scrolls to the field. The keyboard focus goes to the field. A result that is a page puts the focus on that page in the list. The text stays in the box. Press **Enter** or the **Down** arrow in the box to list the results again. If you hold **Enter** down, the repeat does not press the control that gets the focus.
4. Press **Esc** to clear the box and show the list of pages again.

A result must contain every word that you type, in its name, its path or its search words. The search words include names that you know from other places, for example `dpapi` for **Client Secret**. The search does not read tooltips. A name that is equal to your text comes first. Next are names that start with your first word, then names that contain it. The box shows at most 40 results. A line below the box states the number of results. When nothing matches, the list shows `No setting found.`

A field that another setting disables or hides still shows in the results. When the app has a text that says why, the result shows it. Such a field cannot take the focus. The page scrolls to it, and the focus goes to the field before it. When there is no such field, the focus goes to the page in the list. A result puts the focus on a button only when the result is that button.

The grid **Application Overrides** is one result. The name of any of its columns finds it, also a column that the grid does not show. Select **Columns** to show that column. The grid **Tracked Applications** of the One Click page is also one result. Each row of **Sidebar**, **Install Parameters**, **Local Installer Sources** and **Packager Files** is its own result. The path of an install parameter ends with the name of the application.

A search changes no setting.

### Sidebar

Each entry has a check box, a **Move Up** button and a **Move Down** button. **Reset Sidebar** restores the default order and shows every entry. These changes apply at once. **Save Settings** is not necessary. The entries are in two groups, the first group and **TOOLS**. An entry moves only inside its group. **App Packager** stays first and cannot be hidden.

### Updates

| Control | Default | Effect |
|---|---|---|
| **Check for a New Version When the App Starts** | On | The app asks GitHub for the latest release once at start. A newer version opens the update window. Select **Save Settings** to store the choice. |
| **Check for Updates** | - | Opens the update window and checks at once. See [Updates](updates.md). |

### Organization

| Control | Default | Effect |
|---|---|---|
| **Company Name** | Empty | When a Packagers folder exists, App Packager Desktop writes the value to `packager-preferences.json` in that folder, for PS1 packagers. No other part of the application reads it. |

### Systems in Use

| Control | Default | Effect |
|---|---|---|
| **ConfigMgr** | Selected | Enables **Check ConfigMgr**. **Review Publish** publishes to ConfigMgr. |
| **Intune** | Cleared | **Review Publish** publishes to Intune. |
| **WSUS** | Cleared | **Review Publish** publishes to WSUS. The **WSUS Updates** entry of the sidebar is for this system. |

ConfigMgr is selected at first. The three systems are independent, and each one is optional. Clear **ConfigMgr** and select **Intune**, **WSUS** or both to publish with no ConfigMgr site, console or file share. **Review Publish** publishes to every system in use. It does not publish to a system that is not in use. It is disabled when no system is in use, or when a system in use is not ready. A settings file that has no systems value infers Intune from a stored tenant ID and WSUS from a stored server name.

### ConfigMgr

The page heading is **ConfigMgr Connection**. A signal beside the heading shows the saved site and the last connection test, for example `Connected to Site <code>`, `Connection to Site <code> failed`, `Testing the connection to Site <code>`, `Site <code>: connection not tested`, `ConfigMgr not configured` or `ConfigMgr off`. The signal does not test the text that you type.

The page has the groups **Site** and **Discover Unmanaged Software**. Below them, a note says `Change which systems appear in the publish plan in Systems in use.` The link **Systems in Use** in the note opens that page. These settings apply to ConfigMgr only. A run that does not publish to ConfigMgr does not read them. The settings of this page are kept for each site: see [Sites](sites.md).

| Control | Default | Effect |
|---|---|---|
| **Site Code** | `MCM` | The site for every ConfigMgr step. Replace the default with your site code. This box shows the site code of the active site. Another code switches to that site when you save: see [Sites](sites.md). |
| **SMS Provider Host** | Empty | The host that the CMSite drive connects to. Empty means this computer. Leave it empty only when this computer is the SMS Provider. |
| **Content Share Root (UNC)** | `\\fileserver\ContentShare$` | The root of the content share. Content goes under `Applications`. |
| **Discovery Source** | **Site database (SQL)** | Where Discover reads: the site database or the administration service of the SMS Provider. With the administration service, the **Site Code** is required, and the result covers only what the role of your account can read. Site Hygiene Live still needs SQL. See [Discover unmanaged software](discover-unmanaged-software.md). |
| **Discovery SQL Server** | Empty | The SQL Server instance of the site database. Empty means the value from the SMS Provider. |
| **Discovery Database** | Empty | The database name. Empty means `CM_` and the site code. |
| **Site Database Account**, **User Name**, **Password** | **Signed-in Windows account** | The account of every connection to the site database: the signed-in account, another Windows account or a SQL Server login. **Save Settings** stores the password encrypted for your Windows user. See [Site database account](discover-unmanaged-software.md#site-database-account). |
| **Encrypt the Connection**, **Trust Server Certificate**, **Test Connection** | Cleared | The connection to the site database: Discover, Test connection and Site Hygiene Live. To show them, right-click the group and select **Discovery Connection Options**. They also show after a scan or a test, while one of the two check boxes is selected, and while **Discovery Source** is the administration service. See [Discover unmanaged software](discover-unmanaged-software.md). |
| **Discover Not Selected**, **Discover All** | Not applicable | Scan the site inventory for applications that the catalog can package. **Discover Not Selected** scans only the applications that are cleared in the Catalog and were not dismissed. **Discover All** scans every application, also applications that have a ConfigMgr application. A scan changes nothing until you choose in the prompt. The setup checklist also offers the scan. |
| `<N> applications hidden from Discover`, **Clear List** | Empty list | Applications that Discover unmanaged software no longer offers. **Clear List** takes effect on **Save Settings**. |

![The ConfigMgr page of Settings](../images/core-settings-configmgr.png)

### Folders

Every destination uses **Download Root (Local Staging)** and **Packagers Folder**. They are not ConfigMgr settings.

| Control | Default | Effect |
|---|---|---|
| **Content Layout** | **Nested - Applications\Vendor\App\Version** | The folder shape on the content share. The other choice is **Flat - Applications\Vendor-App-Version**. |
| **Download Root (Local Staging)**, **Browse** | `Staging` in the data folder | The local staging folder. The application refuses a folder that other accounts can write to. |
| **Packagers Folder (Leave Empty for Auto-Detect)**, **Browse** | Empty | The folder of PS1 packagers. Empty means the `Packagers` folder next to the executable. |

### Post Packaging

The two steps for distribution are optional. They run after the ConfigMgr application exists. The check of the content on the share runs before it. All controls are cleared at first.

| Control | Effect |
|---|---|
| **Distribute Content After Package** | Distributes the content to the group below. A group that holds the content counts as done. |
| **Distribution Point Group** | The group name. The placeholder is `All DPs`. |
| **Deploy to a Test Collection After Distribution** | Creates an Available deployment, effective at once. An existing deployment counts as done. |
| **Use a User Collection** | Targets users. Cleared means a device collection. This does not change the install context. |
| **Test Collection** | The collection name. The match is literal. |
| **Create the Collection If It Does Not Exist** | Creates an empty collection, limited to All Users or All Systems. Add pilot members in ConfigMgr. |
| **Verify the Content on the File Share with SHA-256 After the Copy** | Reads each file on the content share once, after the copy and before the application is created, and compares its SHA-256 with the stage manifest. The log shows one line with the size for each file of 1 MiB or more, and one line for the smaller files. A file that differs fails the publish, and the message names it. A manifest entry without a SHA-256 is not read, and the log warns. The check is slower for large packages. With the box cleared, the publish compares file names, sizes and last write times, and reads no file on the share. |

The controls for the test deployment are disabled until **Distribute Content After Package** is selected. See [Deployment behavior](../deployment-behavior.md).

### Application Settings

This page holds the defaults for all applications, and one grid with the settings of each application. The signal **Applies to new publishes** is beside the heading. The group **Defaults** holds the three default values, with a help text under each, and a warning: `Replace and uninstall needs Exact in ConfigMgr. Intune supersedence is not proven against a tenant.` The tooltip of the warning says that a publish with **Minimum** and **Replace and uninstall** is refused, and that Intune uses the mode without that rule. The group **Overrides by Application** holds the bulk edit row and the grid. The grid fills the height of the page. The grid replaces the Deployment Conditions page of earlier versions: it lists every application of the App Packager page, and every column is a setting that the package run uses.

![Settings, Application Settings: the grid with the bulk bar](../images/core-settings-application-settings.png)

| Control | Default | Effect |
|---|---|---|
| **ConfigMgr Version Rule**, **Intune Version Rule** | **Minimum** | The operator of the version clause of the detection that is published. **Minimum** is this version or newer. **Exact** is this version only. See [Publish to ConfigMgr](publish-to-configmgr.md). |
| **ConfigMgr Supersedence** | **Off** | The default for every application: **Off**, **Replace** or **Replace and uninstall**. An application that has no setting of its own follows it. **Replace and uninstall** needs the ConfigMgr version rule **Exact**: a ConfigMgr publish with **Minimum** and this mode is refused. An Intune publish uses the same mode and has no such rule. The Intune relation is not proven against a tenant. |

The grid has one row for each application. **Columns** lists every setting that the grid can show; the first five are on at the start, and the others are one click away. The app saves the column choice, the column order, the widths that you set and the sort at once. **Save Settings** is not necessary for them. A setting that does not apply to an application is greyed out, and its tooltip says why. The line under the grid shows the help of the field that has the keyboard focus, or why it is unavailable. It is never ignored without a sign.

| Column | Choices | Effect |
|---|---|---|
| **Select** | Selected or not | Selects the application for **Bulk Edit**. |
| **Application**, **Vendor** | Not applicable | The application. The grid sorts by name. |
| **Architecture** | **Packager default**, **x64 only**, **ARM64 only**, **x64 and ARM64** | The architecture of the package. The choice is offered only for an application that has an architecture choice (a second installer for another architecture). An application with one architecture shows it, for example **x64 (fixed)**. **x64 only** and **ARM64 only** add a requirement to the deployment type. **x64 and ARM64** makes one deployment type for each architecture. |
| **Install Scope** | **Installer default**, **System**, **User** | **System** installs for all users. **User** installs for the signed-in user, and the install command, the uninstall command and the detection follow. The choice is offered only for an installer that supports both. |
| **Installer Type** | **Packager default**, **EXE**, **MSI** | The installer that the application stages and installs with. Each type has its own download, silent switches and detection. The choice is offered only for an application whose vendor ships both: 7-Zip (default MSI), Notepad++ (default EXE) and TeamViewer Host (default MSI from the Local Installer Sources folder; the EXE is downloaded). TeamViewer documents silent install for the MSI only, so the `/S` switch of its EXE is not in the vendor documentation. In the Workbench the same choice is the field **Installer Type** next to **Install For**. |
| **Supersedence** | **Follow the default**, **Off**, **Replace**, **Replace and uninstall** | The supersedence mode of one application. |
| **Version in Title** | **Follow the default**, **Include version**, **No version** | **Include version** adds the version to the name of the application, so each release is its own application. **No version** removes it, so one application carries every release. While supersedence is on for the application the cell is locked to **Include version**, because the new and the older version must be separate applications. |
| **Version Rule** | **Follow the default**, **Minimum**, **Exact** | The version rule of one application. |
| **Network** | **Any network**, **VPN only**, **On site only** | A requirement of the deployment type: the computer is on the VPN, or is not. |
| **Network Split** | **No split**, **VPN and managed** | One deployment type for computers on the VPN and one for the others. Offered only for an application that supports it. |
| **Install Command**, **Uninstall Command** | Text | Replaces the command line of the deployment type. Empty keeps the command of the definition. |
| **Estimated Runtime (Min)**, **Maximum Runtime (Min)** | Number | The runtime of the deployment type in minutes. Empty inherits the default runtime. The value is a field of the Workbench profile of the application (see below). |
| **Reboot after install** | **Inherit**, **No reboot**, **Soft reboot**, **Hard reboot**, **Force restart** | What the deployment type does after the install. **Inherit** uses the behavior of the definition. The value is a field of the Workbench profile of the application. |
| **Free Disk Space (MB)**, **Memory (MB)**, **OS Build (minimum)** | Number | A requirement of the deployment type with a minimum. **Free Disk Space (MB)** is the free space of the system drive in MB (the global condition **Disk space**, at least this value). **Memory (MB)** is the physical memory in MB (the global condition **Total physical memory**, at least this value). **OS Build (minimum)** is the lowest operating system build, for example 19045 or 22631 (a global condition on the version of the operating system, at least 10.0 and the build; it accepts a build from 10240). Empty adds no requirement. A value that is not a whole number above zero is refused. The value is a requirement operation of the Workbench profile of the application (see below). |
| **Distribution Point Group** | Text | The distribution point group that receives the content of this application after Package. Empty uses the group of the Post Packaging page. A group here also turns the distribution on for this application. |
| **Test Collection** | Text | The collection that receives the test deployment of this application. Empty uses the collection of the Post Packaging page. A collection here also turns the test deployment on for this application. |
| **Detection** | **Inherit**, **Custom in Workbench** | Read only. It shows whether the Workbench profile of the application holds its own detection rule. A detection rule is a list of rules, so you edit it in the Workbench. |
| **In One Click** | **No**, **Yes** | Includes the application in a One Click run. |
| **Check Interval (Days)** | Number | How many days a fresh check stays valid. Empty uses the default interval. |
| **Publish to ConfigMgr**, **Publish to Intune**, **Publish to WSUS** | **Follow the default**, **Yes**, **No** | The destinations of the application in One Click. **Follow the default** uses the One Click default destinations. WSUS is greyed out for an application that WSUS cannot publish. |

**Bulk Edit** sets one column for several applications. Choose the column, the value and the applications, then select **Apply**. The applications are the **Selected Applications**, the **Filtered applications** (the rows that the search box shows: type part of a name or of a vendor) or **All Applications**. The first value of a column returns the application to its default. **Reset All Overrides** returns every column of every application to its default. The box **Search applications** filters the grid. **Select All**, **Clear All** and **Refresh List** manage the list. `<N> selected` gives the number of selected rows. An application that a setting does not apply to keeps its value when **Bulk Edit** sets that column.

The overrides and the defaults of this page are written on **Save Settings**. A package run reads the distribution point group and the test collection of the application first, and the settings of the Post Packaging page when the application has none. They are stored in the keys that the package run reads: `Supersedence.Mode`, `Supersedence.TitleOverrides` (the mode and the version rule of an application) `DeploymentConditions` (package source, install scope, version in title, network and network split of an application, keyed by the definition identifier), `CommandOverrides` (the install and uninstall commands) `DistributionOverrides` (the distribution point group and the test collection of an application), and the One Click keys (`OneClick.TrackedApplications`, `OneClick.CadenceOverrides`, `OneClick.Destinations`). A value that an earlier version stored still shows in its cell. The runtime, reboot and requirement columns write fields of the Workbench profile of the application, with the semantics of the Workbench: an empty value or **Inherit** removes the field so the next level supplies the value, and a value is a custom override. A requirement column writes one requirement operation (**Add**, applies to every deployment type) with the rule id `min-disk-space`, `min-memory` or `min-os-build`. An empty cell removes that operation. When the profile already has an operation with that rule id, the column changes its value and keeps its operation and its applies-to list. Every other operation of the profile stays as it is, also after the next Save settings. The grid writes the profile that carries the saved conditions (named Migrated) and creates it when it is missing. It becomes the active profile only while the application is on the default profile. When an application uses another profile that you chose, the cell is greyed out and its tooltip names the profile: set the value in the Workbench. Detection, the other requirements and content distribution have no column, because each is a list of rules, not one value: edit them in the Workbench. Nothing here switches supersedence on by itself, and a package run still asks before it applies a supersedence. A Workbench profile that you made for an application outranks the grid for the package source, the install scope and the version in title of that application. See [Workbench](workbench.md).

### One Click

See [One Click](one-click.md). The page has **Action on Update** (**Report only**, **Stage**, **Stage and Publish**; default **Report only**), **Default Cadence (Days)** (default 7), **Force on Launch (Ignore Cadence)** (default cleared), **Default Destinations** (**ConfigMgr**, **WSUS**, **Intune**), **Existing ConfigMgr App** (**Skip the application** or **Overwrite it**; default **Skip the application**), the buttons **Track None**, **Track All** and **Refresh List**, and a grid with the columns **Track**, **Application**, **Vendor**, **ConfigMgr**, **WSUS**, **Intune** and **Cadence (Days)**.

### Tools

| Item | Effect |
|---|---|
| **Configuration Manager console** | Shows if the console is found. |
| **7-Zip Command Line** | Shows if `7z.exe` is found. Installer analysis and archive extraction need it. |
| **Win32 Content Prep Tool**, **Download** | Fetches `IntuneWinAppUtil.exe` and checks its pinned SHA-256 and its publisher signature before use. |

### Packager Icon Pack and GitHub API

- **Install From File...** and **Download Icon Pack** install application icons. The download checks a SHA-256 value.
- **Show Icons From the Icon Pack** switches the application list between the pack icons and two letters of each name. While it is off, the app does not download or update the pack when it starts.
- **Refresh** under **GitHub API** shows the one status line of the GitHub sign-in: the source of the token (`Signed in via GitHub CLI as <account>`, `Token saved in settings as <account>`, `Environment variable GITHUB_TOKEN as <account>`), or `Not authenticated: 60 requests per hour`, with the requests that are left. A token that GitHub refuses shows `Token rejected (401)`. The **GitHub Token** box below it says which source provides the token now; a token that you save there wins over the environment and the GitHub CLI. Any token raises the limit from 60 to 5,000 requests each hour.

- **Send Downloads and Version Checks Through the Windows Proxy** (on by default) gives curl the proxy that Windows uses, a proxy script included. The app sends no Windows sign-in to that proxy. Clear the box to call curl without the Windows proxy, as the app did before release 2026.1201.67. A proxy variable such as `HTTPS_PROXY`, or a proxy line in a curl config file, wins with either value. Select **Save Settings** to store the choice.

![The GitHub API page with the status line and the token box](../images/core-settings-github-api.png)

![The Tools page with the detected tools and the Packager Icon Pack](../images/core-settings-tools.png)

### Intune and CVE Lookup

The Intune fields are on the page **Intune**. The NVD fields are on the page **CVE Lookup**.

| Control | Effect |
|---|---|
| **Microsoft Cloud** | **Commercial** (default), **GCC High** or **DoD**. Sets the Entra sign-in host and the Microsoft Graph host. |
| **Tenant ID**, **Client ID** | The Entra app registration. The application permission `DeviceManagementApps.ReadWrite.All` must have admin consent. |
| **Client Secret** | Stored encrypted for the current Windows user. An empty box keeps the saved secret. |
| **Minimum Windows Release** | The oldest Windows release that an Intune app is offered to. Every Intune app that is published gets it. Default: `Windows10_21H2`, which every app got before the setting existed. The setting changes nothing in Intune by itself. The next publish of an app sends the new value, also for an app that is already in Intune, and devices below that release then no longer get the app. |
| **NVD API Key** | Stored encrypted for the current Windows user. An empty box keeps the saved key. Without a saved key, the `NVD_API_KEY` variable is used. |
| **Remove the Saved Key on Save** | Deletes the saved key when you select **Save Settings**. |
| **Look Up CVEs After Check ConfigMgr** | Cleared at first. Runs the CVE lookup after **Check ConfigMgr**. |

![The Intune page of Settings](../images/core-settings-intune-cve.png)

### WSUS

| Control | Default | Effect |
|---|---|---|
| **WSUS Server** | Empty | Empty means WSUS is not set up. |
| **Port**, **Use SSL** | 8530; 8531 with SSL | The port follows **Use SSL** until you type a port. |
| **Test Connection**, **Cancel** | | Reads the server version, the account role and the signing certificate. |
| **Create Self-Signed...**, **Import PFX...**, **Export Certificate...** | | Sets or exports the signing certificate. |
| **Classification** | **Updates** | The WSUS classification of every published update. |
| **Approve for Group**, **Load Groups** | Empty | Empty publishes without approval. |
| **Decline Earlier Versions of the Same Application After Publishing** | Cleared | Declines the lower-version updates of the same application. |

See [WSUS publishing](wsus-publishing.md).

![The WSUS page of Settings](../images/core-settings-wsus.png)

### Script Signing

The section has three **Sign** check boxes and three **Require valid ... signatures** check boxes, all cleared at first. It also has **Certificate Store** (**CurrentUser\My** or **LocalMachine\My**), **Certificate**, **Refresh**, **Timestamp Server**, **Timestamp Required** and **Test Signing Configuration**. The timestamp server must start with `http://` or `https://`. See [Script signing](script-signing.md).

### Deployment Type Defaults

| Control | Default | Effect |
|---|---|---|
| **Estimated Runtime (Mins)** | 15 | Range 1 to 120. |
| **Maximum Runtime (Mins)** | 30 | Range 15 to 720. The site refuses other values. |
| **Fallback DPs** | **Allow - use the site default boundary group** | The other choice is **Deny - current and neighbor groups only**. |
| **Neighbor/Default DP** | **Download content and install** | The other choice is **Do not download content**. |
| **Include Version in Application Name** | Cleared | One ConfigMgr application for each release. Existing applications are not renamed. This box and the next one are on the page **Application Title**. |
| **Remove Version From Application Name** | Cleared | Available while the first box is cleared. |

The page **Application Title** also has **Add the Architecture to Application Names**. A choice in the Workbench overrides the title choices. The two content options apply to deployment types that later Package runs create.

### M365 Apps, Install Parameters and sources

- **M365 Apps** page, the channel list: **Monthly Enterprise Channel** (default), **Current Channel** or **Semi-Annual Enterprise Channel (kiosk)**.
- **Install Parameters**: **Skip the Review Dialog Before Staging and Use the Saved Values** (cleared at first). Each application with install parameters has an expander. An application marked for review in its definition still shows the dialog.
- **Local Installer Sources**: one **Browse...** folder for each application whose installer a script cannot download (a vendor sign-in or a bot protection). You put the file in the folder by hand. Stage takes the highest file version in the folder. The installer must carry a valid signature, except where the row says otherwise. See [Installer source folders](#installer-source-folders).
- **Packager Files**: one **Browse...** file for each file that an installer reads from its folder. The file is copied beside the installer and is never read.

![The Deployment Type Defaults page](../images/core-settings-defaults.png)

![The Install Parameters page](../images/core-settings-install-parameters.png)

![The Local Installer Sources page](../images/core-settings-install-parameters-sources.png)

### Installer source folders

Some installers cannot be downloaded by a script. TeamViewer gives the Host MSI only to signed-in Management Console users. The TortoiseSVN site protects its download page against scripts, and App Packager Desktop does not try to get around that protection. For these applications you fill a folder, and Stage takes the installer from it.

| Application | Put in the folder | File name rule |
|---|---|---|
| TeamViewer Host (x64) | The MSI from the Management Console, under Design and Deploy. Unzip the download first when it is a .zip; a .zip is not read. | `TeamViewer_Host*.msi` |
| TortoiseSVN (x64) | The x64 MSI from tortoisesvn.net, downloaded by hand. | `TortoiseSVN-*-x64-*.msi` |
| Citrix Workspace LTSR (x64, ARM64; x86 when you set a folder) | The installer from the Citrix download page. | `CitrixWorkspace*_<architecture>*.exe` |

- **Where the folder is set.** Settings, Local Installer Sources: one folder for each application (the same folder is allowed). Stage and One Click ask for it when it is empty.
- **Which file.** When the folder holds more than one match, the file with the highest version is staged: the ProductVersion of an MSI file, the file version of an EXE. A tie goes to the newest write time.
- **Which version.** For TeamViewer Host and TortoiseSVN the version is the ProductVersion of the MSI file. It names the staged folder, the application and the detection. No web page is read. The TortoiseSVN MSI has three parts (for example `1.14.29743`); its file name has four.
- **No matching file.** The run stops with a message that names the folder and the file to put there.
- **Check Latest.** These two applications have no web version source. Check Latest shows the version of the newest matching MSI in the folder. With no folder or no matching file it fails, and the message says where the version comes from and what to put in the folder. Check ConfigMgr does not depend on it.
- **Signature.** TeamViewer Host stages only an MSI with a valid signature. TortoiseSVN stages the file either way and the log shows the signature status.

### Citrix Workspace App

The page **Citrix Workspace App**, under **Applications** in the page tree, sets the install switches of the Current Release and LTSR definitions: **Store**, **Installation**, **Plugins**, **Components**, **Updates and Telemetry**, **Store Policy**, **HDX Features and Display** and **Preview**. The installer folder for LTSR is on **Local Installer Sources**: see [Installer source folders](#installer-source-folders). A shaded box or an empty choice passes no switch. **Preview** shows the arguments for Current Release and LTSR.

![The Citrix Workspace App install parameters with Preview](../images/core-settings-citrix.png)

### About

The section shows the application name, the version, and the text "MIT License. Settings are stored under %LOCALAPPDATA%\AppPackager." The text does not follow an `APP_PACKAGER_DATA_ROOT` override: with an override, the settings are under the override folder. See [Data folders](../reference/data-folders.md). **Releases** opens the releases page of the project in the browser.

![The About section](../images/core-settings-about.png)

## Limits

- A settings file that cannot be read gives the defaults. Nothing is written to that file until you select **Save Settings**. The save first keeps the unreadable file as `settings.json.unreadable-<timestamp>`. Until then, the app does not open the site database.
- A staging root that is still the old default `C:\temp\ap` moves one time to the per-user folder. A notice states this.
- The setting **Deployment Target** for Intune has no control. It stores the name of the target that matches **Default Destinations** on the **One Click** page, for example `IntuneAndWSUS`. The names are in the [command-line build](command-line-build.md#targets) table. If no default destination is selected, the setting keeps `ConfigMgr`, and the saved **Default Destinations** decide what a run publishes to. A stored value that is empty takes the saved **Default Destinations**. If none are saved, the app uses `ConfigMgr`, the default of this setting, and shows a notice. A value that is not a valid name publishes to no destination, and the log lists the valid names.
- Downloads and version checks use the proxy that Windows uses, unless you clear **Send Downloads and Version Checks Through the Windows Proxy** under **GitHub API**. The app sends no Windows sign-in to the proxy, so a proxy that requires a sign-in refuses the request. A proxy variable such as `HTTPS_PROXY`, or a proxy line in a curl config file, replaces the Windows proxy; the sign-in for such a proxy comes from that setting. The first address of a request selects the proxy.

## Troubleshooting

| Message | Cause | Fix |
|---|---|---|
| Settings file could not be read: `<path>` (`<reason>`). | `settings.json` is not valid or not readable. | Select **Save Settings** to replace it. The old file is kept. |
| Staging folder '`<f>`' can be changed by other accounts. | The access list of the staging root allows other accounts to write. | Use a folder that only your account and administrators can write. |
| The timestamp server URL must begin with http:// or https://. | The **Timestamp Server** value is not a URL. | Correct the value. |
| WSUS server name '`<x>`' is not a host name. | The **WSUS Server** value is malformed. | Correct the name. |

See [Troubleshooting](../troubleshooting.md) and [error messages](../reference/error-messages.md).

## Links

- [Authentication and authorization basics](https://learn.microsoft.com/graph/auth/auth-concepts): Explains how an app gets an access token for Graph.
- [Microsoft Graph permissions reference](https://learn.microsoft.com/graph/permissions-reference): Lists the Graph permissions that each API needs.
- [Fundamentals of role-based administration for Configuration Manager](https://learn.microsoft.com/intune/configmgr/core/understand/fundamentals-of-role-based-administration): Explains security roles, security scopes and collections for administrative users.
- [Plan for the SMS Provider](https://learn.microsoft.com/intune/configmgr/core/plan-design/hierarchy/plan-for-the-sms-provider): Explains the SMS Provider role.
