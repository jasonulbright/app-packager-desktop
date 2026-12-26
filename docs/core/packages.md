# App Packager page

## What it does

The App Packager page lists every application that App Packager Desktop can package. It is the first entry in the sidebar, it cannot be hidden or moved, and it is the start page. You check rows in the grid, select a button, and read the result in the **Status** column and in the log. The header has the button **Catalog**, which opens the [Catalog](applications.md) window, and the menu **Add or Import**.

This page covers the page layout, the version checks, the menus and the buttons. The columns, the status values, the context menu and the **Operation History** window are in [App Packager grid reference](packages-grid.md).

## When to use it

- To find out which applications have a newer vendor version than the version in ConfigMgr.
- To stage content and to start a publish run for the selected applications.
- To review what App Packager Desktop did for one application earlier.

## Requirements

| Action | Requirement |
|---|---|
| **Check Latest** | Network access from this computer to the vendor hosts. No ConfigMgr setting is necessary. |
| **Check ConfigMgr** | **ConfigMgr** is selected under Settings, Systems in Use. The Configuration Manager console is installed on this computer. **Site Code** is set under Settings, ConfigMgr. The account can read applications in ConfigMgr. |
| **Review Publish** | See [Stage and publish](stage-and-publish.md) and [WSUS publishing](wsus-publishing.md). |

- ConfigMgr work runs in Windows PowerShell 5.1.
- App Packager Desktop did not test a custom ConfigMgr security role. The lab used the Full Administrator role.
- Windows blocks a drag from Explorer to an elevated window. Start App Packager Desktop without elevation if you drop installers on this page. A drop on this page opens [Add from file](add-from-file.md) and starts the analysis of the file.

## The page from top to bottom

| Part | Content |
|---|---|
| Context strip | The strip at the top of the window. It shows on every page. See [The context strip](#the-context-strip). |
| Header | The title, **Catalog** and **Add or Import**. |
| Action row | **Check Latest**, **Check ConfigMgr** and **Check CVEs**, then **Stage**, **Review Publish** and **One Click**. At the right, the number of selected applications. |
| Filter row | The **Search applications** box, the status list and **Select Updates**. At the right, **Columns** and **More**. |
| Grid and detail pane | The applications. When the detail pane is open, it shows the selected row at the right of the grid. |
| Line under the grid | `Last Check`, `Running` or `Run Complete`, then the progress or the result of a run, and the buttons **Operation History** and **Logs**. While an operation runs, **Cancel** shows here. See [App Packager grid reference](packages-grid.md#line-under-the-grid). |

While the [setup checklist](../getting-started.md#the-setup-checklist) is open, it stands beside the filter row and the grid. The heading **All Applications** shows over the grid. The action row and the status list do not show. The line under the grid shows only while an operation runs. In the header, **Skip for Now** takes the place of **Catalog** and **Add or Import**.

## The context strip

The strip shows the site (`Site <code>` or `Site not set`), the SMS Provider host (or `server not set`) and one state for each of ConfigMgr, Intune and WSUS. Each state has a symbol and a word. Point at a state to read the reason when the system is not configured, or when a ConfigMgr test failed.

| Word | Meaning |
|---|---|
| `off` | The system is not selected under Systems in Use. |
| `not configured` | The system is selected, and a requirement is missing. |
| `not verified` | ConfigMgr only. The system is selected and configured, and no connection test has a result, or a query of a run failed after the connection had passed. |
| `enabled` | Intune or WSUS. The system is selected and configured. Intune and WSUS have no connection test. |
| `testing` | The ConfigMgr connection test is running. |
| `connected` | The last ConfigMgr connection test passed. |
| `connection failed` | The last ConfigMgr connection test failed. |

In a narrow window the strip shows less of the host name. It hides the host name when less than 56 px are left, and the tip of the site text names the site and the host. In the main window the strip is the header next to the pane of 216 px, so it is 264 px narrower than the window. The rest of the strip needs 852 px and the host has a margin of 8 px, so the host is hidden in a window narrower than about 1180 px (852 + 8 + 56 + 264). In the default window of 1200 px the host shows with 76 px, trimmed, and its tip holds the whole name. The host shows whole when the window has room for its text. The signals go to a second line when the window is narrower than about 1116 px; the two lines fit in the height of the strip. The strip of a dialog stays on one line.

The button **Connections** at the right opens **Settings**. The strip has no box to edit. To change the site or add a site, use the site switcher at the lower right of the window. See [Sites](sites.md).

### Test the ConfigMgr connection again

The strip shows the button **Test** next to the ConfigMgr state when ConfigMgr is in use and configured. The state reads `not verified`, `testing`, `connected` or `connection failed`. To test the connection to the site again, select **Test**, or focus it with the Tab key and press Enter or Space. Tab goes to **Test** first and then to **Connections**. The state reads `testing` while the test runs, then `connected` or `connection failed`. A press while a test runs waits for that test and starts no second one. A screen reader says the result of a test that you started. Point at the state or at **Test** to read the site and, after a failure, the reason of the last test. The reason is one or two short sentences from a fixed list, for example `The site drive could not be opened. The site code or the SMS Provider in Settings may be wrong.` It is never the text of the error. A reason that the list does not know reads `The reason is not known.`

After a failure, the app tests the connection again without your action. The first test runs 30 seconds after the failure. The waits then grow to 1, 2, 5 and 10 minutes, and stay at 10 minutes. The waits grow only with the tests that the timer starts: a press of **Test**, a switch back to the window and a network change do not use them up. The app also tests once when you switch back to the window and when Windows reports that the network is available again. A test after a switch back to the window does not start less than the current wait after the last test, so during a long outage the gap grows with the waits. A network change waits only 30 seconds after the last test and not the waits, because the return of the network is new information. A network change does not prove that the site answers, so the app tests then, and the state shows the result. When a test is running, or ended less than 30 seconds ago, or the test of a network change fails, the next test comes within 30 seconds. Every test that nobody asked for, whether the timer, a window switch or a network change starts it, begins at least 30 seconds after the end of the last test. When a network change arrives while a test of the timer runs, the next test still comes within 30 seconds of the end of that test.

The app also tests again when the state reads `not verified` because a query of a run failed after the connection had passed. A state that reads `not verified` before any test is not tested by itself: select **Test**.

A failure that no wait can cure is not tested again by itself: the Configuration Manager console is not installed, or the SMS Provider does not serve the site code. Select **Test** after you fix the cause, or change the settings. Every other failure is tested again every 10 minutes at the longest wait, including a site drive that cannot be opened and an answer that the app does not know.

A test that nobody asked for shows no `testing` state and no notice. It writes a log line when it fails. If you select **Test** while such a test runs, that test answers you: the state reads `testing`, and the result shows with a notice and a log line. A failed test writes one line to the log, from every test: yours, the timer, a switch back to the window and a network change. The line holds the kind of the test (`operator` or `background`), the site code, the host, the stable code of the failure (for example `ERROR:QUERY_FAILED`, `ERROR:SITE_DRIVE_FAILED`, `timeout`, `query exited 5`), the type of the exception when there is one, and the same sentence as the strip. A failure that repeats (the same site, the same code and the same type) writes one line from the tests that nobody asked for. It writes a new line after 30 minutes, and when the site answered in between and the failure comes back. Each failure has its own count of the 30 minutes, so a network that changes between two codes does not write a line for every test. The 30 minutes run on a timer that a change of the clock of Windows does not move. A test that you started always writes its line. The same is true for the stored result of a check of a run and for the notes of a publish plan: they hold the code, the type and the sentence, never the text of the error. The log never holds the text of an error message or of an inner exception, because that text can name an account or repeat a value that was sent. A test that does not finish within 90 seconds ends as `connection failed`. The tests stop when the state reads `connected`, when ConfigMgr is not in use or not configured, and when you change the site code or the SMS Provider host. A change of the site code or the host starts again from `not verified`.

## Steps

### Check the vendor versions

1. Select **App Packager** in the sidebar.
2. Select the check box of each application you want to check. To select every row that the grid shows, press Ctrl+A. A selected row that the view hides stays selected.
3. Select **Check Latest**.
4. View the **Latest Version** column. In the **Status** column, a row that was not compared with ConfigMgr reads `Not checked`. The detail pane shows `Latest retrieved` for a row that succeeded.
5. If a row shows **Error**, read the log. The log line starts with `ERROR:`.

Check Latest does not download the installer. It runs the version source that the definition names. See [Definitions](definitions.md).

![The App Packager grid after Check Latest and Check ConfigMgr, with the log and the status line](../images/core-packages-list.png)

### Check the version in ConfigMgr

1. Select the rows you want.
2. Select **Check ConfigMgr**.
3. View the **ConfigMgr Version** column and the **Status** column.
4. To select only the rows that have an update, select **Select Updates**. This button selects every visible row whose status starts with **Update available** and clears the other visible rows. A selected row that the view hides stays selected. The header check box shows a dash while only some applications are selected. The button writes a line to the log.

Check ConfigMgr uses the **CMName** of the definition to find the application. An application counts as found when a current ConfigMgr application title starts with the CMName and the rest of the title is a version or a detail in parentheses. A title with another installer method (EXE or MSI) or another architecture does not count.

![The result of Select Update Available](../images/core-packages-select-update.png)

### Find a row

1. Type text in the **Search applications** box.
2. The grid shows the rows whose **Application**, **Vendor** or CMName contains the text. The comparison ignores case.
3. Before the first run of the session, the line under the grid shows `Showing X of N packager(s).` After a run, it keeps the end line of the run.
4. Clear the box to show every row again.

A row that the box hides stays selected. An operation still includes it. The count at the right of the action row shows how many selected rows the view hides.

### Show one status

Select an entry of the status list in the filter row. The search box and the list work together. The list changes which rows the grid shows. It does not change which rows are selected. The sort of the grid stays.

| Entry | Rows |
|---|---|
| **All Applications** | Every application. |
| **Updates Available** | The status starts with **Update available**. |
| **Absent from ConfigMgr** | The status is **Absent from ConfigMgr**. |
| **Up to date** | The status is **Up to date**. |
| **Not checked** | The row has no ConfigMgr version, and its status is **Ready**, **Cached**, **Latest retrieved** or empty. |
| **Selected Applications** | The selected rows. |

The tooltip of the list gives four numbers: all applications, updates available, absent from ConfigMgr and not checked. Each number counts every application, also the rows that the search box hides. A row with another status, for example **Staged** or **Error**, shows under **All Applications**, and under **Selected Applications** when it is selected.

### Check rows and read the count

- The text at the right of the action row reads `N selected`. When the search box or the status list hides some selected rows, it reads `N selected, M outside this view`.
- **More**, **Show Selected Applications** clears the search box and sets the status list to **Selected Applications**. The entry is disabled when no row is selected.
- **More**, **Clear Selection** clears every row, also the hidden rows. The entry is disabled when no row is selected.
- **Check Latest**, **Check ConfigMgr**, **Check CVEs**, **Stage** and **Review Publish** act on every selected row, also a hidden row.

### Choose the columns

1. Select **Columns**.
2. Clear or select a column. A new installation shows **Vendor**, **ConfigMgr Version**, **Latest Version**, **Status** and **CVE Check**. **Source** shows only while an application has an imported source, and **Intune** only while Intune is in use. **Compact View** shows the columns of a new installation.
3. To restore the columns, the order and the widths of a new installation, with no sort, select **Reset Columns**.

The app saves the choice of columns, the column order, the column widths that you set and the sort. The check box column does not move. **Application** has no entry in the menu and always shows. An installation from an earlier version that hid columns keeps that choice.

### The detail pane

To open the detail pane, select a row, then select **More**, **Show Details**. You can also right-click a row and select **Show Details**. The pane at the right of the grid shows the application name, **Vendor**, **Status**, **ConfigMgr Version**, **Latest Version**, **CVEs** and **Stage**. **Stage** reads `Checking the stage folder`, `Not staged`, `Staged` or `Staged <version>`. **Close** closes the pane. The app saves the open or closed state. In a window narrower than 1100 pixels, the pane starts closed. The setup checklist takes the place of the pane while it is open.

To change the width of the pane, drag the line between the grid and the pane. From the keyboard, press Tab until the focus is on that line, then press the left or right arrow key. The app saves the width. The pane is from 260 to 640 pixels wide, and the grid keeps room for its first columns.

Under **Status**, the pane shows the symbol of the status class. For **Absent from ConfigMgr**, the line **Not found check** says when the check ran. The box **Administrative Comments** holds the comment that the next run writes to each published application. It can stay empty. The line **Publishing** names the systems that **Review Publish** reaches, the site, and the systems that are off. **Change Systems in Use** opens that page of Settings. **Open in Workbench** opens the [Workbench](workbench.md) for the row. **More Actions** opens the actions of the row menu. See [Row context menu](packages-grid.md#row-context-menu).

The detail pane follows the selected row. **Stage** and **Review Publish** act on the selected rows.

When you close the publish review with **Back**, or the publish results, the grid keeps the selected row and the scroll position, and the focus goes to **Review Publish**.

### Reload the list

1. Select the page, for example a cell of the grid. Press F5. The key works only while the keyboard focus is on the page. After you select **App Packager** in the sidebar, the focus can stay in the sidebar.
2. The grid reads the definitions again. The reload clears the search box and the statuses. The status list keeps its entry. A selected application stays selected. When a selected application is not in the new list, the line under the grid and the log name it.
3. The columns **ConfigMgr Version** and **Latest Version** fill again with the last stored values. A row with a stored vendor version has the status **Cached**, which the **Status** column shows as `Not checked`. A row that the last completed **Check ConfigMgr** did not find shows **Absent from ConfigMgr** again. A stored update shows **Update available** again.

Press F5 after you change a file in the user definitions folder. After a save, the result panel of [Add from web](add-app.md) and of [Add from file](add-from-file.md) loads the grid again and selects the new row for you.

### Export the grid to a file

1. Press Ctrl+E.
2. In the **Export the App Packager Grid to CSV** dialog, keep the file name `AppPackager-Export-<yyyyMMdd>.csv` or type another name.
3. Select **Save**.

The file holds the rows that the grid shows. The columns are Application, Vendor, CMName, Current (ConfigMgr), Latest, Status, Last Checked and Script. The page has no button for this action.

### Stop a running operation

1. Select **Cancel** in the line under the grid, or press Esc.
2. The run stops before the next row. A row that was working can show **Cancelled**.

The **Cancel** button shows only while an operation runs. Esc works only while an operation runs. A cancel also ends the programs that the operation started, for example the Win32 Content Prep Tool and 7-Zip.

One operation runs at a time. The app does not start a second one.

If you close the main window during a run, the dialog **Close While Running** asks first. **Yes** stops the run, and a publish can stay unfinished.

## Buttons, menus and boxes

| Control | Place | What it does | Page |
|---|---|---|---|
| **Catalog** | Header | Opens the Catalog window. It shows or hides applications in the grid. | [Catalog](applications.md) |
| **Add or Import** | Header | Menu. See the table below. | This page |
| **Check Latest** | Action row | Reads the current vendor version of each selected row. | This page |
| **Check ConfigMgr** | Action row | Reads the version of each selected application in ConfigMgr. | This page |
| **Check CVEs** | Action row | Looks up the CVEs that an update fixes. | [CVE lookup](cve-lookup.md) |
| **Stage** | Action row | Downloads and prepares the content of the selected applications. | [Stage and publish](stage-and-publish.md) |
| **Review Publish** | Action row | Publishes the selected applications to every system that is on in Settings, Systems in Use (ConfigMgr, Intune, WSUS), in one run. A review opens first. | [Stage and publish](stage-and-publish.md) |
| **One Click** | Action row | Runs the three checks on the tracked applications and opens the One Click plan. | [One Click](one-click.md) |
| **Search applications** | Filter row | Filters the grid. | This page |
| Status list | Filter row | Shows all applications, one status, or the selected applications. | This page |
| **Select Updates** | Filter row | Selects the visible rows with an update and clears the other visible rows. | This page |
| **Columns** | Filter row | Chooses the columns. | [App Packager grid reference](packages-grid.md) |
| **More** | Filter row | Menu. See the table below. | This page |
| **Operation History** | Under the grid | Shows the recorded operations of the selected row, or of the first selected row. With neither, a message asks you to select a row or the check box of an application. | [App Packager grid reference](packages-grid.md#operation-history-window) |
| **Logs** | Under the grid | Opens the log of the session. | [App Packager grid reference](packages-grid.md#log) |
| **Cancel** | Under the grid | Stops the running operation. | This page |
| **Change Systems in Use** | Detail pane | Opens Settings, Systems in Use. | [Settings](settings-page.md) |

There is one publish button. To publish to one system only, select only that system under Settings, Systems in Use, and select **Save Settings**.

| **Add or Import** entry | What it does |
|---|---|
| **Add From Web** | Opens the [Add from web](add-app.md) page. |
| **Add From File** | Opens the [Add from file](add-from-file.md) page. |
| **Convert From ConfigMgr** | Opens the [conversion window](convert-from-configmgr.md). |
| **Import From URL** | Opens the window that [imports vendor definitions](import-vendor-definitions.md). |

| **More** entry | What it does |
|---|---|
| **Convert From ConfigMgr** | Opens the [conversion window](convert-from-configmgr.md). |
| **Import From URL** | Opens the window that [imports vendor definitions](import-vendor-definitions.md). |
| **Show Details** | Opens the detail pane for the selected row. It is disabled until a row is selected. |
| **Show Selected Applications** | Shows the selected rows only. It is disabled when no row is selected. |
| **Clear Selection** | Clears the selection of every application, also those that the search or the status list hides. It is off when no application is selected, and its tip says so. |
| **CVE Report** | Writes the CVE report. See [CVE lookup](cve-lookup.md). |
| **Operation History...** | Opens the recorded operations of the selected row, or of the first selected row (the **Operation History** window). It is off when no row and no application is selected, and its tip says so. |
| **Export Check Results...** | Saves the result of the last **Check ConfigMgr** run. It is disabled until such a run ends. See [App Packager grid reference](packages-grid.md#check-configmgr-result-file). |
| **Setup Checklist** | Opens the setup checklist beside the grid. |
| **Setup...** | Opens the Setup window. It is disabled while an operation runs. |
| **Show Debug Columns** | Shows the **CMName**, **Script**, **Max EPSS**, **NVD Updated** and **CVEs Checked (UTC)** columns. The app does not save this choice. |

**Discover Unmanaged Software**, **Supersedence** and **WSUS Updates** are not on this page. Discover is in [Settings](settings-page.md) and in the setup checklist. WSUS Updates is an entry of the sidebar. Supersedence is described in [Publish to ConfigMgr](publish-to-configmgr.md).

**Review Publish** is disabled, not hidden, when no system is in use, when a system in use is not ready, or while an operation runs. The app does not publish to a smaller set of systems than Settings names. With no system in use, the tooltip reads `Needs setup before it publishes. No system is in use: turn on ConfigMgr, Intune or WSUS in Settings, Systems in Use.` When a system is not ready, the tooltip starts with `Needs setup before it publishes.` and names each such system, for example `Not ready: ConfigMgr and Intune. Open Settings to set each one.` While Review Publish is blocked, a line under the buttons shows the full reason of each system that is not ready, for example `Review Publish is not ready. ConfigMgr: SiteCode is required. Open Settings to configure.` A status line of an operation never replaces it. The Workbench shows the same line in its footer, and the context strip shows the same reasons in its tooltip.

| Reason after the system name | Cause |
|---|---|
| `The Configuration Manager console is required. It is not detected on this workstation.` | The Configuration Manager console is not installed on this computer. |
| `SiteCode is required. Open Settings to configure.` | **Site Code** is empty. |
| `Content share root (UNC) is required. Open Settings to configure.` | **Content Share Root (UNC)** is empty. |
| `Publish requires Intune credentials. Open Settings, Intune, to configure Tenant ID, Client ID, and Client Secret.` | An Intune credential is missing. |
| `Publish requires a WSUS server. Open Settings, WSUS, to configure it.` | The **WSUS Server** box is empty. It is on the **WSUS** page of Settings. |

The tooltip of a disabled **Check ConfigMgr** button starts with `Needs setup before it checks ConfigMgr.` and names the missing setting.

![A disabled publish button with its tooltip](../images/core-packages-buttons-disabled.png)

## Keyboard

| Key | Effect |
|---|---|
| Ctrl+A | Selects every row that the grid shows, or clears them when all are selected. A selected row that the view hides stays selected. |
| Tab, Ctrl+Tab in the grid | Leaves the grid for the detail pane, or for the buttons under the grid when the pane is closed. With Shift, goes back to the filter row. The arrow keys move between the cells. |
| F5 | Reloads the list. |
| Esc | Cancels the running operation. |
| Ctrl+E | Exports the shown rows to a CSV file. |

All keys of the product are in [Keyboard](../reference/keyboard.md).

## Settings that this page reads

| Setting | Where | Effect on this page |
|---|---|---|
| Systems in Use | Settings | Sets the systems of **Review Publish**, enables **Check ConfigMgr** and sets the states of the context strip. Shows the **Intune** column when **Intune** is in use. |
| Site code, SMS Provider host | Settings, ConfigMgr | Target of **Check ConfigMgr** and of the connection test. |
| Download Root (Local Staging) | Settings, Folders | Folder for staged content and for the logs of Stage and Publish runs. |
| Content share root (UNC) | Settings, ConfigMgr | Content share of a ConfigMgr publish run. |
| Show or hide per application | [Catalog](applications.md) | Rows that the grid does not list. |

The full list is in [Settings reference](../reference/settings.md).

## Limits

- Check Latest and Check ConfigMgr process the rows one after the other, in grid order. They do not run in parallel.
- A row that the search box hides stays selected. An operation still includes it. Ctrl+A, the header check box and **Select Updates** change only the rows that the grid shows.
- Check ConfigMgr stops a query for one application after 60 seconds. The log shows `query timed out after 60s`.
- The log of a Publish run holds four kinds of line. First, the output of the packager process, as the process wrote it. Second, the standard error of a stage or a package step, as the step reported it: it can hold the text of an error of a file, a download or the staging folder. Third, sentences that the app wrote: a plan, a skip, a refusal, a status, and the fixed fix of a known WSUS failure. Fourth, for an exception that a step of the run threw (a row, a WSUS step, a stage manifest, a retry, a publish report), the type of the exception and the sentence "The step failed.", never the text of the exception. A failed connection to the site writes its stable code, the type and one sentence.
- The update check at start and the button **Check for Updates** are not on this page. They are on the **General** page of Settings. See [Updates](updates.md).
- The window opens at 1200 by 800 and cannot be smaller than 900 by 600. The supported minimum size is 1024 by 720. A smaller size can work and is not supported.
- The grid scrolls sideways. A long application name ends with an ellipsis. The tooltip shows the full name.

## Troubleshooting

| Message | Cause | Fix |
|---|---|---|
| `No packagers selected.` | You selected a button and no row is selected. | Select at least one row. |
| `SiteCode is required. Open Settings.` | **Site Code** is empty. | Enter the site code under Settings, ConfigMgr. |
| `Could not connect to site <code>. <reason>` | The connection test after the list load failed. The reason is the same sentence as in the log line `ConfigMgr: Connection failed (<test>, <site>). <reason>`: `The Configuration Manager console and its PowerShell module are not available on this computer.`, `The site drive could not be opened. The site code or the SMS Provider in Settings may be wrong.`, `The SMS Provider does not serve this site code. The site code or the SMS Provider in Settings may be wrong.`, `The site refused or did not complete the query.`, `ConfigMgr denied access. Your account may lack rights for the site.`, `The SMS Provider cannot be reached. The network or the host name in Settings may be wrong.` or `The site did not answer.`. | Do as the reason says. |
| `ERROR: Could not determine latest version for <application>` | The version source returned no version. The row shows **Error** and is not selected. | Check the version source of the definition. See [Definitions](definitions.md). |
| `ERROR:CM_CMDLETS_NOT_AVAILABLE` | The ConfigMgr cmdlets were not available in Windows PowerShell. | Install the Configuration Manager console on this computer. |
| `ERROR:SITE_DRIVE_FAILED` | The ConfigMgr site drive could not be opened. | Check **Site Code** and **SMS Provider Host** in Settings. |
| `ERROR:QUERY_FAILED` | The ConfigMgr query for the application failed. | None stated in the code. |
| `query timed out after 60s` | ConfigMgr did not answer in 60 seconds. | None stated in the code. |
| `GitHub API rate limit reached for <url> ...` | The version source reads `api.github.com`. Without a token GitHub permits 60 requests each hour. | Save a token in Settings, set `GITHUB_TOKEN`, or sign in with the GitHub CLI. Settings, GitHub API shows the current budget. |
| `No applications found. Check the Definitions folder beside the executable or set a Packagers folder in Settings.` | No definition file loaded. | Do as the message says. |
| `All applications are hidden. Select Catalog to show applications.` | Every application is hidden. | Select **Catalog**, select **Show All**, then **Save**. See [Catalog](applications.md). |
| `<n> files were dropped. Drop one installer at a time.` (Add from file page) | You dropped more than one file on the grid. | Drop one file. See [Add from file](add-from-file.md). |
| `Add from file does not take <ext> files. Use an .msi, .exe, .msp, .msix, .appx, .msixbundle or .appxbundle file.` (Add from file page) | The dropped file has another extension. | Drop a supported file. |

The status **Absent from ConfigMgr** is a result, not an error. ConfigMgr answered, and no application title matched the CMName.

## Links

- [Introduction to application management in Configuration Manager](https://learn.microsoft.com/intune/configmgr/apps/understand/introduction-to-application-management): Explains how applications, deployment types and deployments relate.
- [Create applications in Configuration Manager](https://learn.microsoft.com/intune/configmgr/apps/deploy-use/create-applications): Describes how to create an application with deployment types, detection methods and dependencies.
- [Deploy and manage content for Configuration Manager](https://learn.microsoft.com/intune/configmgr/core/servers/deploy/configure/deploy-and-manage-content): Explains how to distribute, update, redistribute and validate content.
- [Add, Assign, and Monitor a Win32 App in Microsoft Intune](https://learn.microsoft.com/intune/app-management/deployment/add-win32): Shows how to add a Win32 app, set its detection rules and assign it.
