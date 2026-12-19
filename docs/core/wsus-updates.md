# WSUS Updates and Catalog Import

## What it does

The **WSUS Updates** window lists the locally published updates on your WSUS server. It approves (for install, with a deadline, or for removal), declines, expires and removes the selected updates. It expires all superseded updates, cleans up the server, and exports the list to a CSV file. The **Catalog Import** window imports updates from the Microsoft Update Catalog by update ID.

The WSUS console does not list locally published updates. On a standalone WSUS server this window is the place that manages them for their whole life.

This page is the second part of [WSUS publishing](wsus-publishing.md). That page describes how to set up the server and how to publish.

## When to use

- Approve an update after a publish, when **Approve for Group** in Settings was empty. The WSUS console does not list locally published updates.
- Decline an update to stop WSUS from offering it. You can reverse a decline by approving the update again.
- Expire or remove an update that you no longer need.
- Expire the older versions of an application when a newer version replaced them.
- Clean up the server after you remove updates. The cleanup deletes the package folders that a removed update leaves behind.
- Export the list, with the revision and the approvals, to a CSV file.
- Import a Microsoft update that does not synchronize on its own.

## Requirements

- WSUS selected under **Systems in Use** in Settings, and a **WSUS Server** name. See [WSUS publishing](wsus-publishing.md).
- The WSUS administration API on this computer. The window opens without it, but the list then shows the error text.
- An account in the WSUS Administrators group on the server.
- For Catalog Import: the WSUS server needs internet access. The server downloads the update metadata itself.

## Steps

### Open the window

1. Select **WSUS Updates** in the sidebar. It is under **Add From File**.
2. View the summary line. It shows `<N> update(s) on <server>.`

If no WSUS server is set, the entry shows the message `WSUS Server Required` and the window does not open.

![The WSUS Updates window with the locally published updates of the server](../images/core-wsus-updates-window.png)

### Approve, decline, expire or remove

1. Select one or more rows. The grid takes several rows with Ctrl or Shift.
2. For **Approve for Group** and **Approve for Removal**: enter or select a computer group in the box at the left of the buttons. The list loads from the server. The box starts with the group from Settings.
3. Optional, for an approval: enter a deadline in **Deadline (UTC)**. See [Set a deadline](#set-a-deadline).
4. Select **Approve for Group**, **Approve for Removal**, **Decline**, **Expire** or **Remove**.
5. For **Expire** and **Remove**: read the question and confirm it. The dialogs are **Expire Updates** and **Remove Updates**.
6. View the summary line. It shows `<Action>: <done> of <selected> update(s) done.` A failed update adds its title and the message of the server.

**Approve for Group**, **Approve for Removal** and **Decline** ask for no confirmation.

| Button | Effect |
|---|---|
| **Approve for Group** | Approves the selected updates for install on the computer group. |
| **Approve for Removal** | Approves the selected updates for removal on the computer group. WSUS accepts it only for an update that supports removal. See [Approve for removal](#approve-for-removal). |
| **Decline** | The server does not offer a declined update to any client. Approve the update again to reverse it. |
| **Expire** | Expires the update on the server. Expiry is permanent. Clients stop seeing the update. You cannot approve it again. |
| **Expire Superseded** | Expires every listed update that a newer version replaced and that is not expired yet. See [Expire superseded updates](#expire-superseded-updates). |
| **Remove** | Declines the update and deletes it from the WSUS database. You cannot undo it. Computers that installed the update keep the software. |
| **Refresh** | Reads the list again. |
| **Clean Up Server** | Runs the WSUS cleanup and deletes the package folders that no update owns. See [Clean up the server](#clean-up-the-server). |
| **Export CSV** | Saves the list as a CSV file. See [Export the list](#export-the-list). |

With ConfigMgr, expire the update first. Let the software update point synchronize. Then remove the update. WSUS refuses to remove an update that another update still references. A superseded update is referenced by the update that replaced it, so you cannot remove it while the newer update is on the server. Expire the older update instead, or remove the newer update first.

### Set a deadline

1. Enter the deadline in **Deadline (UTC)**. Use a date and a time, for example `2026-12-31 18:00`, or a full ISO 8601 time such as `2026-12-31T18:00:00Z`.
2. Select **Approve for Group** or **Approve for Removal**.

A time without a zone is UTC. A time with a zone is converted to UTC. A deadline in the past applies at the next time that a client scans. An empty box means no deadline. The column **Approved For** then shows the group with the deadline, for example `All Computers (deadline 2026-12-31 18:00 UTC)`. A deadline does not apply to **Decline**, **Expire** or **Remove**.

### Approve for removal

1. Select the updates.
2. Select the computer group.
3. Select **Approve for Removal**.

WSUS accepts an approval for removal only for an update that supports removal. Removal works only on a computer where the update is installed. In the same group, a new approval replaces the earlier one, so an approval for removal replaces an approval for install. For different groups, an approval for install has priority over an approval for removal. The column **Approved For** shows `(remove)` after the group.

The lab refused it for an update that App Packager Desktop published for an EXE installer: the update has no uninstall command. WSUS answers `Can not create an uninstall deployment to an update that does not support uninstall`, and the window adds that you remove such software with ConfigMgr, Intune or a script. The window does not approve such an update for removal.

### Expire superseded updates

1. Select **Expire Superseded**.
2. Review the question in **Expire Superseded Updates**. It gives the number of updates. Confirm it.
3. View the summary line.

The button takes the rows of the list that have **Superseded** set and **Expired** not set. It does not use the selection. When the list has no such row, the summary line shows `No superseded update is left to expire.` and nothing is asked. Expiry is permanent.

### Clean up the server

1. Select **Clean Up Server**.
2. Review the question in **Clean Up Server**. Confirm it.
3. View the summary line. It names both steps.

The cleanup has two steps. First, the WSUS cleanup runs with the options to delete unneeded local published content files and to decline expired updates. Second, the window deletes each package folder in the `UpdateServicesPackages` share whose update is no longer on the server. Removing an update deletes the folder of that update. A folder stays when a delete failed, for example when a process holds a file in it, and this step deletes it later. The step also deletes the old folders that an earlier release named `<Title>_<PackageId>`.

The step does not delete a folder that changed in the last 10 minutes, because a publish that is running owns its new folder. It does not delete a folder whose name has no package ID. When the server cannot list the updates or the folders, the step deletes nothing and says so. The step cannot be undone.

### Export the list

1. Select **Export CSV**.
2. Select the file name. The suggested name is `wsus-updates-<server>.csv`.

The file has the columns **Title**, **Type**, **Version**, **Revision**, **Created**, **Approved For**, **Declined**, **Superseded**, **Expired**, **Package ID** and **Identity**. **Declined**, **Superseded** and **Expired** show `True` or `False`. It is UTF-8 with a byte order mark, so Excel reads it. A cell that starts with `=`, `+`, `-` or `@` gets a leading apostrophe, so a spreadsheet does not run it as a formula. The file holds the rows that the list shows, with **Show Updates From Other Publishers** as it is set.

### Show updates of other publishers

1. Select **Show Updates From Other Publishers**.

The list then shows every locally published update on the server, not only the ones that App Packager Desktop published.

### Import from the Microsoft Update Catalog

1. In **WSUS Updates**, select **Catalog Import**.
2. Select **Open the Catalog** to open `https://catalog.update.microsoft.com` in your browser.
3. On the page of an update, select the Copy button. It copies the update ID.
4. Paste the update IDs or the catalog links into the large box. Use one or more per line.
5. Optional: select **Load IDs From File...** to read the IDs from a text file.
6. Select **Import**.
7. Review the result box. Each ID has one line: `<id>  imported` or `<id>  FAILED  <message>`.
8. View the status line. It ends with the location of the server log.
9. Select **Close**.

The window finds the IDs in the text. It imports each distinct ID once, in the order of the text. **Cancel** shows while an import runs. It stops before the next ID.

![The Catalog Import window with two update IDs and the result of the import](../images/core-wsus-catalog-import.png)

## Options and settings

The windows have no saved settings of their own. The group box starts with **Approve for Group** from **Settings**, **WSUS**. The server comes from the same page.

| Control | Window | Effect |
|---|---|---|
| **Show Updates From Other Publishers** | WSUS Updates | Lists every locally published update on the server. |
| Computer group box | WSUS Updates | Group for **Approve for Group** and **Approve for Removal**. |
| **Deadline (UTC)** | WSUS Updates | Optional deadline of an approval. |
| **Load IDs From File...** | Catalog Import | Reads the box content from a text file. |
| **Open the Catalog** | Catalog Import | Opens the Microsoft Update Catalog in the browser. App Packager Desktop sends no request to the catalog. |

## Limits

- The list shows the columns **Title**, **Type**, **Revision**, **Created**, **Approved For**, **Declined**, **Superseded**, **Expired** and **Package ID**. **Revision** is the revision number of the update on the server. A new update has revision 1. A revision of the title or the description raises it. See [Repeat a publish](wsus-publishing.md#repeat-a-publish).
- The lab verified Approve, Decline, Expire, Remove and Catalog Import on a ConfigMgr site with a WSUS server. The import of one valid update ID succeeded. The import of an ID that the catalog does not hold showed `FAILED` with the text of the server.
- The lab verified these functions on a standalone WSUS server: an approval with a deadline, the revision, Expire, Remove with the old and the new folder names, and Clean Up Server with the folder rules above. The lab also verified that WSUS refuses an approval for removal of an EXE update.
- Only a title and a description can change on a published update. A new binary, a new command or new rules make a new update. See [Repeat a publish](wsus-publishing.md#repeat-a-publish).
- The lab found no other publisher's update on its server. **Show Updates From Other Publishers** was therefore not verified with a result that differs from the default.
- Details of an import are in `SoftwareDistribution.log` in the `Update Services\LogFiles` folder on the WSUS server.

## Troubleshooting

| Message | Cause | Fix |
|---|---|---|
| `Select one or more updates first.` | No row is selected. | Select a row. |
| `Enter or choose a computer group to approve for.` | The group box is empty. | Enter a group or use the list. |
| `Listing failed: <message>` | The server did not answer, or the API is missing. | Review the message. See [WSUS publishing](wsus-publishing.md). |
| `Computer groups could not be listed: <message>` | The call for the groups failed. The update list loaded. | Type the group name. |
| `... Another update on the server still references this update. Expire this update instead, or remove the update that references it first.` | **Remove** failed because of a reference. | Follow the message. |
| `... Only a locally published update that is not already expired can be expired on this server.` | The server refused **Expire**. | Check that the update was published locally and is not already expired. |
| `... The update is now declined.` | A step failed after the app declined the update. | Approve the update again if you want to undo the decline. |
| `The update is removed; its package folder on the server was not deleted: <message> Clean Up Server deletes the folder later.` | The folder in `UpdateServicesPackages` could not be deleted. | Close what holds the folder. Select **Clean Up Server**. |
| `The deadline '<text>' is not a date and time. Use UTC, for example 2026-12-31 18:00.` | **Deadline (UTC)** holds a text that is not a date. | Enter a date and a time, or clear the box. |
| `... The update does not support removal, so WSUS refuses to approve it for removal. ...` | The update has no uninstall command. | Remove the software with ConfigMgr, Intune or a script. |
| `... The update is expired. An expired update cannot be approved for install; publish the new version instead.` | **Approve for Group** on an expired update. | Publish the new version. |
| `No superseded update is left to expire.` | No listed update is superseded and not expired. | None needed. |
| `Clean Up Server failed: <message>` | The server did not answer. | Review the message. Select **Clean Up Server** again. |
| `WSUS cleanup failed: <message>; ...` | The WSUS cleanup failed. The step for the folders still ran. | Review the message. Run it again later. |
| `... package folders not checked: <message>.` | The window could not read the folders of the share. Nothing was deleted. | Check that this account can read `UpdateServicesPackages` on the server. |
| `There are no updates to export.` | The list is empty. | Refresh the list. |
| `The export failed: <message>` | The file could not be written. | Select another folder. |
| `No update IDs found in the text.` | The box has no update ID. | Paste an update ID or a catalog link. |
| `... The WSUS server could not reach the Microsoft Update Catalog over TLS 1.2...` | The server has no strong cryptography setting. | On the server, set `SchUseStrongCrypto` = 1 (DWORD) under `HKLM\SOFTWARE\Microsoft\.NETFramework\v4.0.30319`. Restart the WSUS service and the World Wide Web Publishing service. |
| `Import canceled before <id>.` or `Import canceled during <id>.` | You selected **Cancel**. | Select **Import** again. |

## Links

- [Local Publishing](https://learn.microsoft.com/en-us/previous-versions/windows/desktop/bb902470%28v=vs.85%29): Explains local publishing, the WSUS API method for custom updates.
- [WSUS and the Microsoft Update Catalog](https://learn.microsoft.com/windows-server/administration/windows-server-update-services/manage/wsus-and-the-catalog-site): Explains how WSUS imports updates from the Microsoft Update Catalog.
- [Updates Operations](https://learn.microsoft.com/windows-server/administration/windows-server-update-services/manage/updates-operations): Explains update approval, decline and the other update operations.
- [Step 2: Configure WSUS](https://learn.microsoft.com/windows-server/administration/windows-server-update-services/deploy/2-configure-wsus): Explains WSUS settings, TLS and the code-signing certificate for local publishing.
- [Manage software updates in Updates Publisher](https://learn.microsoft.com/intune/configmgr/sum/tools/manage-updates-with-updates-publisher): Shows how Updates Publisher publishes updates to an update server.
