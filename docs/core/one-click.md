# One Click

## What it does

One Click checks the applications that you track. For each application with a new version, it does the action that you set: **Report only** lists the new version, **Stage** stages the application, and **Stage and Publish** stages the application and publishes it to the destinations of that application. The destinations are ConfigMgr, WSUS and Intune. They are independent, and each is optional: an application can go to any one of them or to any combination, with no ConfigMgr site. The plan window shows the work before it starts. After a run, One Click writes a report with a rollback section.

You set the tracked applications, the action and the default destinations once in Settings. Each later run needs one window.

## When to use

- Use One Click to keep a fixed set of applications current with one operation.
- Use the action **Report only** to find out which tracked applications have a new version. Nothing is staged or published.
- Use **Review publish** on the [App Packager page](packages.md) to publish a single application or a one-time selection.

## Requirements

- At least one tracked application. See the first steps below. A tracked application must be visible in the App Packager grid.
- For **Stage** and **Stage and Publish**: a **Download Root** in Settings.
- For each publish destination that an application selects: the destination must be in use and set up. A destination that no application selects needs no setup. The plan names a destination that is not ready.

| Destination | Ready when |
|---|---|
| ConfigMgr | ConfigMgr is under **Systems in Use**, the Configuration Manager console is on this computer, and **Site code** and **Content share root (UNC)** are set. |
| WSUS | WSUS is under **Systems in Use** and **WSUS server** is set. See [WSUS publishing](wsus-publishing.md). |
| Intune | Intune is under **Systems in Use** and **Tenant ID**, **Client ID** and **Client Secret** are set. |

The rights of each destination are in [Permissions](../reference/permissions.md).

## Steps

### Set up One Click

1. Select **Settings** in the sidebar.
2. Select the page **One Click** (under **Updates and CVEs**).
3. Select the **Action on update**: **Report only**, **Stage** or **Stage and Publish**.
4. Check **Default destinations**: **ConfigMgr**, **WSUS** and **Intune**.
5. Select **Existing ConfigMgr app**: **Skip the application** or **Overwrite it**.
6. In the grid, check **Track** for each application to track. Use **Track all** or **Track none** to change all rows. Use **Refresh list** to rebuild the list from the applications that the App Packager page shows.
7. Optional: change the check boxes **ConfigMgr**, **WSUS** and **Intune** of one row. A row with its own choice does not follow the default. A row with no box selected is skipped.
8. Optional: enter **Cadence (days)** for one row.
9. Select **Save settings**.

![The One Click page of Settings with the Track and destination boxes of the applications](../images/core-one-click-settings.png)

### Plan and run

1. Select **App Packager** in the sidebar.
2. Optional: select the applications that you want to view in the grid. The plan does not depend on the checks of the grid.
3. Select **One Click**. One Click runs **Check latest**, **Check ConfigMgr** and **Check CVEs** on every tracked application. Then the **One Click** window opens with the selected versions. Select **Cancel** during a check to stop before the plan opens. The window does not stop your work in the main window.
4. View the plan under the heading **Review One Click plan**. See [What the plan shows](#what-the-plan-shows). To change the saved action, select **One Click settings**, or choose another entry of the **Action** list. The plan window closes and **Settings** opens on the page **One Click**. Save the change, then select **One Click** again. Both controls are disabled while a run is active.
5. Optional: before step 3, select **More**, **Show details** on the App Packager page, and enter text in **Administrative comments**. In a plan whose action publishes, the box **Administrative comment** shows when this comment was not empty as the plan opened. You can change it there. A publish uses this text.
6. Optional: clear **Include** for a row. When the action publishes, you can also change the destination boxes of a row. A box is disabled while its system is not in use. These changes apply to this run only.
7. Optional: to see what the run creates in each system for a row, select the row, right-click it and select **Change details**. The entry is disabled when the plan writes nothing for the row.
8. Optional: select **Plan only** to write the plan as a report without a run. The window shows `Plan written: <file>`.
9. Select the run button. It reads **Run One Click** when the action publishes, **Run checks** for a check only, and **Run checks and stage** for a check and a stage.
10. Wait for the run. The window shows `Running: <N> application(s)`. Select **Cancel** to stop the run.
11. When a destination has a result, the window **Publish results** opens. Read it and select **Done**. **Results** in the plan window opens it again. See [The results](stage-and-publish.md#the-results).
12. Review the **Step** column and the result columns. The status line of the window then reads `Complete: <N> published, <N> failed. Report: <file>`. It starts with `Canceled:` after a cancel, or with `Failed: <reason>.` when the run stopped on an error. When a version was superseded, it adds `<N> superseded`.
13. When an application failed, **Review failed application** in the plan window selects the first one in the plan. In the **Publish results** window, the button closes the results and does the same.
14. Select **Open report** to open the report of this window. Select **Run history** to see the earlier runs.
15. Select **Close**. The window cannot close while a run is active.

![The One Click plan window with three tracked applications](../images/core-one-click-plan.png)

After a run, the run button, **Plan only**, the **Action** list, the **Include** boxes and the Force box stay disabled in that window. Close the window and open it again for the next run.

### Run history

**Run history** opens the window **One Click run history**. It lists the runs from the report files, the newest first, with the columns **Started**, **Action**, **Applications**, **Published** and **Failed**. A report from **Plan only** is not listed. Select a run, then **Open report**. **Open report folder** opens the folder of all report files. **Close** closes the window.

## What the plan shows

The heading is **Review One Click plan**. The line under it gives the number of included and skipped applications, and the ConfigMgr site when a site is set, for example `2 applications included · 1 skipped · ConfigMgr Site <code>`.

| Part | Content |
|---|---|
| **Action** list | The saved action: **Check, stage, package and publish** (the setting **Stage and Publish**), **Check only** (**Report only**) or **Check and stage** (**Stage**). |
| Beside the list | When the action publishes: each system as `enabled` or `off`, for example `ConfigMgr enabled` and `Intune off`. Else: `ConfigMgr checks use Site <code>` when a site is set. |
| Steps | `Check latest version`, `Check ConfigMgr` and `Check CVEs`. A stage adds `Stage`. A publish adds `Stage`, `Package` and `Publish`. |
| Notice | When the action publishes and the plan has no warning: `Changes apply to this run. Review destination overrides and application changes before you start.` Else: `Check only. This run checks versions and CVEs. It makes no changes to ConfigMgr, Intune or WSUS.` or `Check and stage. This run checks versions and CVEs and stages the content. It makes no changes to ConfigMgr, Intune or WSUS.` |
| Not ready line | A line that starts with `Not ready:` names a destination that cannot take a publish. |
| Warnings | When the action publishes: a distribution, a test deployment or an approval of the run, the saved setting that overwrites an existing ConfigMgr application, and the applications with supersedence on. For more than three such applications, the warning gives the count, and **Show the application names** lists them. |
| Saved action line | The saved action and its scope. It shows when the plan has a warning, a Not ready line, a comment or a status line, after **Plan only** or the run button, and for **Check and stage**. |
| Foot of the table | When the action publishes: `Intune and WSUS must be enabled in Connections before a run can use them.` Else: `Inclusion applies to this run. Use One Click settings to edit tracking.` At the right, the Force box: **Force recheck and republish eligible applications** when the action publishes, else **Force recheck and ignore cadence**. |

The tooltip of the notice, of the line under the heading and of the **Action** list gives the whole summary: the counts, the saved action, the scope and the systems.

The columns depend on the action:

| Column | Content | Action publishes | Other actions |
|---|---|---|---|
| **Include** | Whether the row takes part in the run. | Yes | Yes |
| **Application** | The application. When the action publishes, the tooltip reads `Destinations from:` and `Saved for this application`, `Default`, or `Changed for this run` when a box differs from the saved choice. | Yes | Yes |
| **Latest** or **Latest version** | The latest version that the app knows. | **Latest** | **Latest version** |
| **ConfigMgr**, **WSUS**, **Intune** | The destinations of the row for this run. | Yes | No |
| **Last published** | The version last published to each destination, for example `ConfigMgr 26.03`, or `None`. | Yes | Yes |
| **Planned action / reason** | The planned steps, or `Skip`, then the reason when there is one. | Yes | No |
| **Planned action** | The planned action, or `Skip`. | No | Yes |
| **Reason** | Why the plan leaves a row out. | No | Yes |

During and after a run the columns change. The destination boxes, **Last published** and the planned columns give way to **Step**, one result column for each destination that an included row selects (**ConfigMgr result**, **WSUS result**, **Intune result**) and **Reason**.

The plan and the run compare each destination with the version that the run publishes. For a stage that takes a local installer, that is the version of the file. The website version only shows whether there is an update.

The plan leaves a row or a destination out for these reasons:

- `no destination selected`.
- `checked within the <N>-day cadence`. Only a **Report only** run without Force applies this rule.
- `<destination>: <reason>`. The destination is not ready.
- `<destination>: not supported`. The definition declares that WSUS cannot take the application, or the destination refused this version before.
- `<destination>: published <version> is newer than <latest>` or `site version <version> is newer than <latest>`. One Click does not publish an older build over a newer one.
- `<destination>: <version> already published`.

## Rules of a run

- After you select the run button, One Click asks no more questions. There are two exceptions: the local installer source below, and the confirmation window of supersedence. See [Supersedence in a run](#supersedence-in-a-run).
- For each application, One Click checks the vendor version first. A failed check gives the status `Check error` and the outcome `Failed`.
- When the vendor reports an older version than the one seen before, the row gets the status `Vendor older than last seen` and the outcome `Skipped`.
- **Report only** ends with the outcome `Checked`. The reason is `update available` or `up to date`.
- **Stage** and **Stage and Publish** stage the application with the saved install parameters. They show no review dialog.
- **Stage and Publish** publishes the version that the plan shows, or nothing. When the check in the run reads another version, or the plan shows no version, the row is skipped. When the stage holds another version, the row fails. Open **One Click** again and review the plan.
- A row publishes only to the destinations it has selected. When it has more than one, the order is ConfigMgr, then WSUS, then Intune.
- When a destination refuses an application, One Click remembers the refusal until the version changes.
- When the ConfigMgr application was created but the content distribution or the test deployment failed, the row is Failed and the inventory shows the ConfigMgr destination as Partial. The application exists, so the version counts as published and the next run skips it. To run the steps again, select the Force box together with **Existing ConfigMgr app** set to Overwrite, or distribute the content in the Configuration Manager console.
- One Click publishes again when the Workbench profile or the signing policy changed after the last publish.
- The Force box ignores the cadence, the refusal memory and the already-published guard. It does not override **Existing ConfigMgr app**. It does not override a destination that is not ready.
- When an application needs a local installer folder and none is set, a prompt asks for the folder before the run starts. The prompt text is `Choose the folder that holds the <application> installer. A script cannot download it, so it stages from the copy that you put in this folder. The definition can add a sentence that names the file to put there.` A cancelled prompt removes the row from the run with the reason `no local source folder`.
- The Workbench profile of an application decides the build. See [Workbench](workbench.md).

### Outcomes

| Outcome | Meaning |
|---|---|
| `Published` | At least one destination published and none failed. A ConfigMgr publish whose supersedence step failed is also `Published`; its ConfigMgr result reads `published <name>, supersedence not applied`. |
| `Staged` | The application is staged. No destination took a publish. |
| `Checked` | A **Report only** run checked the version. |
| `Skipped` | Nothing was published and nothing failed. |
| `Not supported` | Nothing was published and WSUS refused the application. |
| `Failed` | A step failed. |
| `Planned` | The row is in a plan report only. |

The status of the row in the App Packager grid shows `Published`, `Published, partial`, `Publish error`, `WSUS: not supported` or `Skipped`.

## The report

Each run and each **Plan only** writes two files: `one-click-<yyyyMMdd-HHmmss>.md` and `one-click-<yyyyMMdd-HHmmss>.json`. A name clash adds `-2`, `-3` and so on. The folder is `Logs\OneClick` under `%LOCALAPPDATA%\SRLPackr`. See [Data folders](../reference/data-folders.md).

The Markdown report has these parts: a table with Started, Ended, Operator, Computer, Action, the counts of applications, published, not supported, skipped and failed (with the line `Supersedence not applied` when a row has that result); `## Scope`; `## Applications`; `## Details` with the full refusal and failure text, and for a WSUS success the note that the update reaches only a computer that has an older version; `## Rollback`.

The scope text of each destination:

- ConfigMgr: `application only, no distribution, no deployment`. With **Distribute content after Package** and a **Distribution point group**, it names the group. With a test collection, it names the collection.
- WSUS: `published, not approved`, or `approved for group <group>`.
- Intune: `app created, not assigned`.

The rollback text of each destination:

- ConfigMgr: `retire the application named in the ConfigMgr column.`
- WSUS: `expire the package ID in the WSUS column from WSUS Updates.`
- Intune: `unassign the app ID in the Intune column in the Intune admin center.`

## Options and settings

All settings are in **Settings**, **One Click**. See [Settings](../reference/settings.md).

| Control | Default | Effect |
|---|---|---|
| **Action on update** | **Report only** | **Report only** lists newer versions. **Stage** downloads and prepares them. **Stage and Publish** also publishes to the destinations. |
| **Default cadence (days)** | 7 | The days a version check stays fresh. The control accepts 1 to 365. A **Report only** run skips a tracked application whose version the run looked up more recently. |
| **Force on launch (ignore cadence)** | off | The plan opens with Force set. |
| **Default destinations** | **ConfigMgr** | The destinations of every tracked application that has no choice of its own. Rows that keep the default follow it when the default changes. ConfigMgr is selected at first. Each destination is optional. |
| **Existing ConfigMgr app** | **Skip the application** | What a run does when the ConfigMgr application exists with another version. |
| **Track** grid | no application | The tracked applications. |
| **Cadence (days)** (row) | empty | Days for this application only. Empty uses the default cadence. |

In the plan window, **Include**, the destination boxes, **Administrative comment** and the Force box apply to this run only.

### Supersedence in a run

When supersedence is on for an application, the ConfigMgr publish of a run also links the new application to the older one, as a publish from the review does. The confirmation window of supersedence can open during the run. If the step fails, the new application stays on the site. The row is `Published`, and its ConfigMgr result reads `published <name>, supersedence not applied`. A later run does not run the step on its own. See [Post Packaging steps](publish-to-configmgr.md#post-packaging-steps).

## Limits

- The lab validated the skip and republish rules on a lab site. A second run without a change skipped every application. A new profile revision made the next run stage the application again.
- In the lab, a run with Force on sent every row to its destinations again. The ConfigMgr policy **Skip the application** and the state of the WSUS server still decided the result. Nothing new was published.
- One Click publishes to Intune through the same service as **Review publish**. Intune publishing is tested against simulated Graph responses only.
- The plan does not show a pending change of the Workbench profile. It can show `ConfigMgr: <version> already published` for a row that the run then stages again.
- The lab did not verify a run with Force on that publishes to a real WSUS server.

## Troubleshooting

| Message | Cause | Fix |
|---|---|---|
| Dialog **One Click Not Configured**: `No apps are tracked yet.` | No application is tracked. | Track applications in **Settings**, **One Click**. Select **Save settings**. |
| `Download Root is required for action '<action>'. Open Settings.` | The action stages, and **Download Root** is empty. | Set **Download Root** in Settings. |
| `No tracked apps are visible in the grid.` | The tracked applications are hidden in the [Catalog](applications.md). | Show the applications. |
| `Not ready: <destination>: <reason> (<N> application(s) select it)` | A destination is not in use or not set up. | Set up the destination. See the table under Requirements. |
| `WSUS: not supported` in the **Reason** column | The definition declares that WSUS cannot take the application. | See [WSUS publishing](wsus-publishing.md). Clear the **WSUS** box of the row. |
| `skipped: application <name> already exists` with `ConfigMgr: application exists, policy Skip` | The ConfigMgr application exists and **Existing ConfigMgr app** is **Skip the application**. | Select **Overwrite it** to replace the deployment types. |
| `One Click skipped: another operation is running.` | Another operation of the App Packager page is running. | Wait for it. Run One Click again. |
| `failed: WSUS rejected the package: Execution Timeout Expired...` | The WSUS database did not answer in time. | Run the database maintenance of the server. See [WSUS publishing](wsus-publishing.md). |
| `run snapshot not created` or `run snapshot refused: <reason>` | The Workbench cannot resolve the application or the profile. | Open the application in the [Workbench](workbench.md). Review the findings. |

## Links

- [Create applications in Configuration Manager](https://learn.microsoft.com/intune/configmgr/apps/deploy-use/create-applications): Describes how to create an application with deployment types, detection methods and dependencies.
- [Deploy applications with Configuration Manager](https://learn.microsoft.com/intune/configmgr/apps/deploy-use/deploy-applications): Shows how to deploy an application to a collection and set the purpose.
- [Deploy and manage content for Configuration Manager](https://learn.microsoft.com/intune/configmgr/core/servers/deploy/configure/deploy-and-manage-content): Explains how to distribute, update, redistribute and validate content.
- [Add, Assign, and Monitor a Win32 App in Microsoft Intune](https://learn.microsoft.com/intune/app-management/deployment/add-win32): Shows how to add a Win32 app, set its detection rules and assign it.
