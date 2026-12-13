# Getting started

This page shows how to install App Packager Desktop, finish the setup checklist, connect to a ConfigMgr site, and package one application from the start to the end.

## What it does

App Packager Desktop packages third-party Windows applications. It reads the current version from the vendor, downloads the installer, stages the content, and publishes to ConfigMgr, Intune or WSUS. This page uses ConfigMgr as the destination.

## When to use it

Use this page on a new installation, or when you connect the application to a different site.

## Requirements

- Windows 10, Windows 11 or Windows Server, 64-bit.
- Windows PowerShell 5.1.
- For ConfigMgr: the Configuration Manager console on this computer. You also need an account with rights to create applications.
- For ConfigMgr publishing: a UNC path to a content share. The account must be able to write to it.
- A local folder for staging. The default is the `Staging` folder in the data folder `%LOCALAPPDATA%\AppPackager`. Only your account and administrators can have write rights to it. Stage refuses a folder that other accounts can change, for example `BUILTIN\Users`.
- 7-Zip, for applications whose installer is an archive.
- A window of at least 1024 by 720 pixels. The window opens at 1200 by 800 and cannot be made smaller than 900 by 600. A size below 1024 by 720 can work and is not supported.

The .NET Windows Desktop Runtime 10.0.14 or newer (x64) must be on the computer. The runtime is not part of the release. The installer checks for it and, when it is missing or older, downloads the latest 10.x runtime from Microsoft, checks its Microsoft signature and installs it. Windows asks for consent. Without the installer, install the runtime yourself from [dotnet.microsoft.com](https://dotnet.microsoft.com/download/dotnet/10.0): choose **Desktop Runtime**, **x64**.

For WSUS and Intune requirements, see [Settings page](core/settings-page.md).

## Steps

### Install

1. Download the release from the Releases page of the project.
2. Choose one of the two files:
   - `AppPackagerDesktop-Setup-<version>.exe` installs for the current user without elevation. It adds a Start Menu shortcut. The switch `/S` installs silently. When the .NET Desktop Runtime is missing, the installer downloads it from Microsoft, checks the signature and installs it first. Windows asks for consent.
   - `AppPackagerDesktop-<version>.zip` is the same build without an installer. Install the .NET Desktop Runtime first, then extract it and run `ApplicationPackagerUI.exe`.
3. Close the application before you install an update by hand. The installer does not replace an executable that is in use. The app can also update itself: see [Updates](core/updates.md).

The application checks for a new version at start. To check at once, open **Settings** and select **Check for updates**. To read the release page, open **Settings**, go to **About**, and select **Releases**.

### The setup checklist

The app starts on the **App Packager** page with the grid. The Setup window does not open by itself. On a new installation, the panel **Setup checklist** is open at the right of the grid. A new installation is one whose settings file has no completed first run and does not hold a whole setup. In a window narrower than 1100 pixels, the panel does not open by itself. To open it, select **More**, then **Setup checklist**.

While the panel is open, the action row, the status list and the line under the grid do not show. The line under the grid shows only while an operation runs. In the header, **Skip for now** takes the place of **Catalog** and **Add or import**.

The panel shows the progress, for example `1 of 3 complete`. It lists the steps **Choose systems**, **Connect to your site** and **Set content folders**. When these three steps are done, it also lists **Discover unmanaged software**. Each step has a state: `To do`, `Complete`, `Not needed`, `Skipped` or `Failed`. The tooltip of the step title gives the state. A step that is not done has one button.

| Step | Complete when | Button | Step menu |
|---|---|---|---|
| **Choose systems** | At least one system is in use. | **Open system settings** | **Open Setup** |
| **Connect to your site** | The ConfigMgr connection test passed. `Not needed` when ConfigMgr is not in use. | **Open site settings** | **Open Setup**, **Test Connection** |
| **Set content folders** | **Download Root** is set and, with ConfigMgr in use, the content share root is set to a value other than the example `\\fileserver\ContentShare$`. | **Open folder settings** | **Open Setup** |
| **Discover unmanaged software** | A scan of the active site ran, or you skipped it. `Not needed` when ConfigMgr is not in use. | **Scan Site Inventory** | **Scan Site Inventory** or **Scan Again**, **Skip Scan** |

The step menu shows the actions that apply to the state of the step. To open it, right-click the step, or select the step and press Enter, Space, the Apps key or Shift+F10.

- **Skip for now** closes the panel until the next start. It stores nothing.
- **Do Not Show Again**, in the step menu while the checklist has work, stops the checklist from opening at the start. It changes no other setting.
- To open the checklist again, select **More**, then **Setup checklist**, or select **Setup checklist** on the **General** page of Settings.
- When all steps are done, the checklist does not open again. It opens again only for a site that has no scan record.
- An installation that was set up before does not get the checklist. **More**, **Setup checklist** still opens it.

### The Setup window

Open the window with **Open Setup** in the menu of a checklist step, or with **More**, **Setup...** on the **App Packager** page. **Setup...** is disabled while an operation runs.

1. View the first page, **Welcome to App Packager Desktop**.
2. Under **Systems in Use**, select **ConfigMgr**, **Intune** and **WSUS** as needed. **ConfigMgr** is selected on a new installation. Each system is optional: you can use Intune, WSUS or both without ConfigMgr.
3. Select **Next**.
4. On the **Connection details** page, enter the values for the systems that you selected. For ConfigMgr, enter **Site Code**, **Site Server / SMS Provider** and **Content share root (UNC)**. **Download Root** shows for every choice of systems.
   - **Content share root (UNC)** is the share itself, for example `\\fileserver\ContentShare$`. The app adds `Applications\<Vendor>\<App>\<Version>` below it. A root that ends in `\Applications` gives `...\Applications\Applications\...`.
   - **Download Root** shows the `Staging` folder of the data folder at first.
5. Select **Save**.

![The first page of the Setup window with the Systems in Use check boxes](images/start-setup-systems.png)

![The Connection details page of the Setup window with ConfigMgr and WSUS values](images/start-setup-connection.png)

Notes about the Setup window:

- The boxes show the saved values or the defaults. The default **Site Code** is `MCM`, shown as a value. The default **Content share root (UNC)** is `\\fileserver\ContentShare$`, shown as a placeholder. Replace each default value with your own value.
- The window is 620 by 600 pixels. With **ConfigMgr** and **WSUS** selected, the **Port** row of WSUS is cut at the bottom. Scroll to reach **Use SSL**.
- **Back** returns to the first page. **Skip** closes the window and saves nothing.
- If you changed a choice or typed a value, the window asks before it closes. This applies to **Skip**, Esc, the close button and Alt+F4. The dialog **Unsaved Changes** has **Save**, **Discard** and **Cancel**. **Cancel** keeps the window open.
- **Save** cannot store a WSUS port that is not a number from 1 to 65535, or the changed values of a system that is not selected. The dialog names these values. If you select **Save** then, the window stays open.
- The check box **Don't show this again** applies to **Skip**. It marks the first run as completed and stops the setup checklist from opening. No other setting changes. When the window asks about unsaved changes, this takes effect only if you select **Discard** or **Save**.
- When a site is active, **Site Code** is read only. Use the site switcher to add or change a site.
- If you clear **ConfigMgr**, **Save** stores an empty site code.
- If you select no system, the window shows this text: "No system is selected. Save stores that, and Review publish stays disabled until a system is selected in Settings."
- When **Save** changes the systems in use, it makes each selected system a default destination of One Click. It does the same on a new installation that has no saved default destinations. The log of the **App Packager** page then shows a line that starts with "Setup complete." In other cases, **Save** keeps the saved One Click destinations.
- After **Save**, the app tests the ConfigMgr connection again.
- All Setup values are also on the **Settings** page. See [Settings page](core/settings-page.md).

The first start shows the Dark theme. To change it, open **Settings**, select **Light Theme** on the **General** page, then select **Save settings**.

### Connect to a site

1. Open **Settings**.
2. Select the page **ConfigMgr**. Check **Site code**. Enter the three-character site code of your site.
3. In **SMS Provider host**, enter the host name of the SMS Provider. Leave the box empty only when this computer is the SMS Provider.
4. In **Content share root (UNC)**, enter the UNC path of the content share.
5. Select **Save settings**.
6. Open **App Packager**. Select the page, then press F5 to reload the application list. The reload tests the connection to the site.
7. View the ConfigMgr state in the context strip at the top of the window. It reads `connected` when the test passed, `connection failed` when it did not, and `not verified` before a test has a result. The signal beside the heading **ConfigMgr connection** in Settings shows the same result. To test the connection again, select **Test** in the strip. See [Test the ConfigMgr connection again](core/packages.md#test-the-configmgr-connection-again).
8. Review the log for the text of the state. A passed test shows `ConfigMgr: Connected to site <code>`. A failed test shows `ConfigMgr: Connection failed` and the reason.

**Review publish** is disabled, not hidden, when a system in use is not ready. The tooltip names the system and the reason. See [Troubleshooting](troubleshooting.md).

### Package one application

1. Open **App Packager**.
2. In the grid, select the check box of one application. Use **Search applications** to find it.
3. Select **Check latest**. The **Latest version** column shows the vendor version.
4. Select **Check ConfigMgr**. The **ConfigMgr version** column shows the version that the site holds. The **Status** column shows **Update available** when the site version is older than the vendor version. It shows **Absent from ConfigMgr** when the site has no application with that name.
5. Optional: select **Stage**. App Packager Desktop downloads the installer and prepares the content in the download root. The status shows **Staging...** and then **Staged**. If you do not stage here, the publish stages first.
6. If the dialog **Configure: <application>** opens, check the values. Select **Continue**. Select **Cancel** to skip the application.
7. Select **Review publish**. With ConfigMgr as the only system in use, it publishes to ConfigMgr. Check the **Review publish** window and select **Publish 1 application**.
8. The status shows **Packaging...** and then **Packaged**. If the dialog **Application Already Exists** opens, select **Overwrite**, **Skip** or **Cancel remaining**.
9. Review the **Publish results** window and select **Done**.
10. Select **Check ConfigMgr** again. The status shows **Up to date** when the site version equals the vendor version.

![The App Packager grid with one application in the status Up to date after Stage and a publish to ConfigMgr](images/start-first-package-end-to-end.png)

To stop an operation, select **Cancel** in the line under the grid, or press Esc. **Cancel** is visible only while an operation runs.

### Add your own application

The sidebar has two entries for an application that is not in the catalog. The menu **Add or import** of the **App Packager** page also opens them.

- **Add from web** is a wizard for an application with a download address and a version source. See [Add from web](core/add-app.md).
- **Add from file** analyzes an installer file on this computer. Drop the file on the page, or on the **App Packager** page. See [Add from file](core/add-from-file.md).

Both end on a result panel with the buttons **Open in Workbench**, **Stage now** and **Done**. Nothing is staged until you select **Stage now**.

### Use the sidebar

The footer at the lower right of the window shows the site code and the site server ("Site P01", a middle dot and the server; "Site not set" when there is no site code). The footer is the site switcher: select it to switch to another site or to add a site. See [Sites](core/sites.md). You edit the site code and the server in Settings (or in the Setup window). The sidebar on the left lists the pages in two groups. The first group has **App Packager**, **Add from web**, **Add from file**, **WSUS Updates** and **Workbench**. The group **TOOLS** has the eight tools. **Settings** is always the last entry. The application starts on **App Packager**. **App Packager** cannot be hidden or moved. An entry moves only inside its group.

1. Right-click an entry to open its menu.
2. Select **Hide** followed by the entry name, for example **Hide Detection Tester**, to remove the entry from the sidebar.
3. To return a hidden entry, right-click an entry or the empty area of the sidebar. Select **Show tool**, then select the name of the entry. **Show tool** is a submenu. It appears only when an entry is hidden.
4. Select **Reset sidebar** to restore the default order and show every entry.

![The sidebar with the first group, the TOOLS group and the Settings entry](images/start-sidebar-default.png)

![The context menu of an entry with Hide Detection Tester, Show tool and Reset sidebar](images/start-sidebar-context-menu.png)

See [Keyboard](reference/keyboard.md) for the keys that move an entry. See [Settings page](core/settings-page.md) for the Sidebar section.

## Options and settings of this page

The first-run flag, the state of the checklist and the system choices are stored in `settings.json` in the data folder. Every setting that the Setup window changes is also on the **Settings** page.

## Limits

- Lab tests of ConfigMgr publishing used an account with the Full Administrator role. The application was not tested with a custom role.
- The application does not require elevation. A drag from Explorer cannot reach an application that runs elevated. Do not run the application elevated if you use drag and drop.
- The **Setup** window cannot test a connection. Use **Test Connection** in the menu of the checklist step **Connect to your site**, or read the context strip.

## Troubleshooting

| Message | Cause | Fix |
|---|---|---|
| Could not connect to site `<code>`. followed by the reason, for example: The site drive could not be opened. The site code or the SMS Provider in Settings may be wrong. | The connection test failed. | Do as the reason says. If the reason names the Configuration Manager console, install the console on this computer. |
| SiteCode is required. Open Settings to configure. | The site code is empty. | Enter the site code in **Settings**. |
| Content share root (UNC) is required. Open Settings to configure. | The share root is empty. | Enter the UNC path in **Settings**. |

See [Troubleshooting](troubleshooting.md) for more messages.
