# Stage and publish

## What it does

Stage downloads the installer of each selected application. It checks the file, writes the install and uninstall scripts, and records the result in a staged folder on this computer. **Review Publish** then publishes the selected applications to the systems that are on in Settings, Systems in Use: ConfigMgr, Intune and WSUS. The three destinations are independent, and each is optional. You can publish to any one of them or to any combination. Publishing to ConfigMgr is not a requirement for Intune or WSUS.

Each destination has its own page:

| Destination | Result | Page |
|---|---|---|
| ConfigMgr | An application with a deployment type, and the content on the file share | [Publish to ConfigMgr](publish-to-configmgr.md) |
| Intune | A Win32 app in the Intune tenant | [Publish to Intune](publish-to-intune.md) |
| WSUS | A locally published update | [WSUS publishing](wsus-publishing.md) |

The names of the destination combinations (for example `IntuneAndWSUS`) are in the [Targets](command-line-build.md#targets) table of the command-line build. That table lists the destinations of each name.

A publish never creates assignments or approvals on its own. An approval group for WSUS and a deployment to a test collection are optional settings.

## When to use it

- Use **Stage** to prepare content, and to read the staged scripts before you publish.
- Use **Review Publish** to publish the selected applications. To publish to one destination only, select only that system under Settings, Systems in Use.
- Use [One Click](one-click.md) to check, stage and publish many tracked applications in one run.
- Use the [command-line build](command-line-build.md) to stage and publish without the window.

## Requirements

- A folder in **Download Root (Local Staging)** (Settings, Folders). Every destination uses it. Only your account and administrators can write to it.
- Windows PowerShell 5.1.
- Internet access to the vendor download hosts of the selected applications.
- The settings that each destination you use needs, and no others. The destination pages list them. A publish to Intune or WSUS needs no ConfigMgr site.

The app does not need elevation. Do not run the app as administrator if you use drag and drop from Explorer.

## Steps: stage one or more applications

1. Open the **App Packager** page.
2. Select the check box of each application to stage.
3. Optional: select **Check Latest**. Stage reuses the version that **Check Latest** found and does not read the vendor again.
4. Select **Stage**.
5. If the dialog **Configure: `<application>`** opens, set the values and select **Continue**. Select **Cancel** to skip the application. The row then shows `Skipped`.
6. If a folder prompt opens, choose the folder that holds the installer. The prompt appears for an application whose installer a script cannot download. If you cancel the prompt, the log shows `Skipped <application>: no installer source folder chosen.`
7. Watch the row status. It changes from `Staging...` to `Staged`.
8. To stop the run, select **Cancel** or press Esc. The status of the running row changes to `Cancelled`.
9. To read the result, right-click the row and select **Open Staged Folder**.

![The App Packager log after Stage of one application](../images/core-stage-result-log.png)

![The Install Parameters review dialog before Stage](../images/core-packages-review-dialog.png)

If you do not select any row, the page shows `No packagers selected.`

## Review Publish

1. Select the systems under Settings, Systems in Use, and select **Save Settings**.
2. Open the **App Packager** page.
3. Select the check box of each application to publish. A stage before the publish is optional. See [Stage during a publish](#stage-during-a-publish).
4. Optional: select **More**, **Show Details**, and enter a work order or a note in **Administrative Comments**.
5. Select **Review Publish**. For an application with no known version, the app first reads the version, as Check Latest does. The window **Review Publish** opens.
6. Check the review. Select **Back** to close it. Nothing is published, and the checks stay.
7. Select **Publish N applications**. The app reads ConfigMgr again before the first write.
8. Answer the prompts that the run can show: a folder prompt, the dialog **Configure: `<application>`**, the **Intune Review** dialog, the supersedence window and **Application Already Exists**.
9. Review the window **Publish Results**. Select **Done**.

### The review

The review shows these parts:

| Part | Content |
|---|---|
| Context strip | The site, the SMS Provider host and the state of each system. |
| Heading | `Review <N> applications`, and the word **Preview**. The line under the heading names the systems and the site. |
| Banner | With one system: `Review the exact changes before you publish.` and the systems that are off. With several: the number of destination publishes that are planned and skipped. The banner also gives the number of selected applications that are outside the current view. The run publishes them too. For a retry, it reads `Retry of a failed destination: <system> only.` |
| Notices | Why the review opened again, `Nothing to publish: no listed system takes a publish of these applications.`, each system that is not ready with its reason, and the warnings and prompts that the run can have. The confirm button is disabled while a system is not ready. |
| **Administrative Comment** | Shows only when the comment was not empty as the review opened, and a system of the plan takes it (ConfigMgr or Intune). You can change it. It is the comment of the **Administrative Comments** box of the detail pane. |
| Table, one system | One line for each application: **Application**, **Current → planned**, **System**, **Application Change** and **Deployment**. |
| Table, several systems | One row for each application: **Application**, **Latest Version** and one column for each system. |
| **Checked** column | Shows only when a row has a mark: `Changed`, `Outside the view` or both. |
| Cards, one system | **Content and Detection** and **Other Changes**. With ConfigMgr, **Other Changes** shows the existing application, supersedence and distribution. |
| Cards, several systems | One card for each system, with what the publish does there. The tooltip of a card gives each line of the plan. |
| Plan note | The time of the last check of the listed applications, and what the app reads again when you confirm. For ConfigMgr alone or all three systems, with no notice, comment or marked row, the window does not show the note. The tooltip of the confirm button always has it, with the prompts that the run can show. |

A cell of a system column reads `Create app and deployment type` for a new ConfigMgr application, `Create Win32 app` or `Create software update`. A ConfigMgr cell with more to say starts with `Create application and deployment type`. It reads `Blocked: <reason>`, `Not supported: <reason>` or `Skip: <reason>` when the run writes nothing there. With one system, the column **Application Change** holds the short form of this text, and the notices give the warnings.

A cell is skipped when the system has this version or a newer one. It is also skipped when the system refused this version before because of the installer: its type, an install for the signed-in user, or a payload that is too large. Another earlier refusal does not skip the cell. The cell then adds `Warning: this version was refused before` with the reason. The app reads the published version of a record from the sealed build of that publish. For an application with a local installer whose build record is gone, the record does not skip Intune or WSUS. The cell then adds `Warning: the earlier published version cannot be verified`. A ConfigMgr application of this version whose last publish did not finish is not skipped. The review then says to verify it in ConfigMgr. For ConfigMgr, the answer of the site decides what the site has. An application that the site no longer has is not skipped. A build with another profile revision or signing policy is not skipped. The run writes only to the cells that are not skipped. The confirm button counts the applications that the run writes. It is disabled when there is nothing to publish. A ConfigMgr cell can add `Then:` with the steps after the application: distribution, test deployment or supersedence. When the last check found the application in ConfigMgr, the review says which version ConfigMgr has, and that the run asks before it replaces an application with the same title.

A stage made before this change keeps its old record. Stage the application again to get the new matching of older versions for supersedence.

The review comes from the last check. When that check would leave nothing to publish and a ConfigMgr cell is skipped, the app reads ConfigMgr before it shows the review. When you confirm, the app reads again: the systems and their readiness, the version of each application and, with ConfigMgr in the plan, the ConfigMgr application of each application. When the plan differs, the review opens again. It starts with `Nothing was published. The plan changed after you confirmed it. Check it and confirm again.` and then gives each difference. The log shows the same differences. Nothing is published until a fresh read matches the plan that you confirmed.

### Stage during a publish

A publish run first stages each application that has no stage that the publish can use. This applies to a publish from the review and to a retry of a failed destination. A stage is necessary when:

- the application has no stage of the version of the publish,
- the build of the stage is not current for the profile revision or the signing policy,
- the stage does not fit the **Architecture** split of the application,
- the application is a PS1 packager. A publish always stages it.

The run does these stages after you confirm the review, before the **Intune Review** and before the first write. It stages only an application that the plan writes to at least one system. The row shows `Staging...`.

- When a stage fails, nothing of that application is published. The results show `Failed at stage` with the reason, and the other applications continue. The row shows `Stage error` and stays selected.
- The dialog **Configure: `<application>`** can open during the run. **Cancel** skips that application.
- A publish from the Workbench takes its sealed build. It does not stage.
- **One Click** stages before it publishes. See [One Click](one-click.md).
- The [command-line build](command-line-build.md) has its own stage step.

### The results

The window **Publish Results** shows a headline: `N application published` or `N applications published`, `Publish Completed with Issues`, `Nothing Was Published` or `Publish Was Cancelled`. A **One Click** run reads `One Click Completed` or `One Click Completed with Issues`. A plain success with one system shows a banner that says where the application is available. When the run created a ConfigMgr application and asked for no test deployment, the window says `No deployment was created.` Only the results of a **One Click** run show the counts **Published**, **Failed** and **Skipped** as three tiles.

The table has one row for each application:

| Run | Columns |
|---|---|
| One system | **Application**, **Version**, one column for each of ConfigMgr, Intune and WSUS (marked `enabled` or `off`), and **Result** |
| Several systems | **Application**, **Latest Version** and one column for each system of the run |
| **One Click** | **Application**, **Version**, the three system columns and **Details** |

Each cell has a symbol and a text. A cell reads `Published`, `Published, supersedence not applied`, `Failed`, `Failed at <step>`, `Failed, state not known`, `Stopped, state not known`, `Skipped`, `Not supported`, `Blocked` or `Not run`. With several systems, a version that the system had reads `Skipped · already published`. In the table of one system, a system that is off has a dash. A system that fails does not stop the next system of the run. For an application that reached one system and not another, a notice says what the run did. What reached a system stays published. When a state is not known, check that system. The window gives the message of each failure under the table or in the **Result** column (**Details** for a **One Click** run). A long text in this column stops after about five lines with an ellipsis. The tooltip of the text, the report and the log hold the full message. With several systems, select **Show Failure Messages** in the row menu. The tooltip of the application cell and of a system cell has the message of each system.

A failed row stays selected. Select **Done** to close the window. The grid keeps its filter, its sort, the selected row and the scroll position.

| Button | When it shows |
|---|---|
| **Operation History** | After a publish that is not a **One Click** run. It opens the history of the selected application, or of the first failed one. |
| **Run History** | After a **One Click** run. |
| **Open Report** | When the run has a report. On a plain success with one system, it is in the row menu. |
| **Logs** | After a publish that is not a **One Click** run. It opens the log of the session. |
| **Review Failed Application** | After a **One Click** run with a failure. It closes the window and selects that application in the One Click plan. After another publish with a failure, it is in the row menu, and it selects the application in the App Packager grid. |
| **Done** | Always. |

To open the row menu, select a row, then right-click it or press the Apps key or Shift+F10. Each publish from the review writes a report as a Markdown file and a JSON file in the folder `PublishReports` of the log folder.

### Retry a failed destination

For a failed cell, the results give the retry in the row menu. The entry names the system and the application, for example `Retry ConfigMgr for <application>`. A retry runs one system of one application. When there is no retry, the menu entry is disabled and gives the reason. The window also shows a line for each failed cell.

| Failed cell | What the window offers |
|---|---|
| **ConfigMgr** | The retry. Before it, the app reads ConfigMgr. The retry publishes nothing when ConfigMgr has this version, or when ConfigMgr cannot be read. The retry does not replace an application. When ConfigMgr has an application with the same title, the app keeps it and the cell reads `Skipped`. |
| **ConfigMgr**, `Failed at content` | No retry. ConfigMgr has the application and a later step failed. Verify the application in ConfigMgr. |
| **WSUS** | The retry. The publish compares the stage with the update that WSUS has for this version. It does not change that update. It refuses a stage that differs. |
| **Intune** | No retry. The line reads `Verify in Intune before retrying.` The app cannot verify what a failed publish left in Intune. When the cell failed at stage, the line says that nothing reached Intune. Correct the stage problem, then publish the application again. |

The retry opens **Review Publish** for this application and this system only. It reads the plan again when you confirm, as the first publish does. When the application has no stage that the publish can use, the retry stages it first. The retry publishes the same version as the failed publish. When the version is now different, the retry does not run. Select **Review Publish** to review the new version.

After the retry, the results open again. The cell shows the result of the retry. When the retry did not run, the window gives the reason. The results of a **One Click** run have no retry.

### Only the reviewed version is published

A publish uses the version that the review shows. A stage can hold another version, for example when the vendor released a version after the last check, or when a local installer has another file version. The app then publishes nothing for that cell, and the message reads `Staged <version>, reviewed <version>; check the version and review again. Nothing was published.` For a definition whose stage takes a local installer, the review and the **One Click** plan show the version of that file, and that version is published. The website version still decides whether an update is available. For an application with no known version, **Review Publish** reads the version before the review opens. When the version cannot be read, the review shows `Not checked`, the log names the application and gives the reason when there is one, and a stage of that application is not published. A PS1 packager publishes through its own script. For it, the app compares the version of the row before the script runs. The app cannot compare what the script then publishes. The command line has no review, so it does not compare.

### A publish to WSUS only

When WSUS is the only system in use, **Review Publish** opens the same review window and the same results window. The review has the table of one system, with the system **WSUS**. It has no **Administrative Comment** box, because WSUS does not get the comment. When you confirm, the app reads the settings and the versions again. The read does not connect to the WSUS server. The publish itself checks the update that the server has for this version. A row that WSUS cannot take stays selected. A row that fails also stays selected. See [WSUS publishing](wsus-publishing.md).

## What Stage does

Stage runs these steps for each application, in this order:

1. It resolves the signing certificate when a **Sign** or **Require** switch is on. If the certificate is not usable, Stage stops before it writes any file. See [Script signing](script-signing.md).
2. It reads the latest version.
3. It creates the staged folder `<Download Root>\<application name without spaces>-<architecture>\<version>`.
4. It downloads the installer. If the definition uses a local installer, it copies that file. A local installer must carry a valid Authenticode signature.
5. It checks the file:
   - An EXE must start with the bytes `MZ`. A MSI must start with the OLE compound-file bytes. A web page that a vendor sends in place of the installer is refused.
   - If the definition names a vendor SHA-256, the file must match it.
   - The PE machine type must match the architecture of the definition.
6. It reads the product code, the product version and the manufacturer from a MSI file.
7. It extracts the application icon.
8. It applies the install parameters, builds the detection rule, and writes `install.ps1`, `install.bat`, `uninstall.ps1` and `uninstall.bat`.
9. It copies the side files that you set in Settings, Packager Files.
10. It signs the scripts that the signing policy covers.
11. It writes `stage-manifest.json` in the staged folder.

A definition from [Add from file](add-from-file.md) has no version source and no download address. For it, step 2 takes the version that you reviewed. Step 4 copies the saved installer into the staged folder. Before the copy, Stage checks that the file exists and has the saved SHA-256. After the copy, it checks the hash of the copy. A missing or changed file stops the stage with a message that gives the path.

A definition with the installer type `MSIX` (a `.msix`, `.appx`, `.msixbundle` or `.appxbundle` file) is checked for its signature and its architecture. A package with no signature, a signature that is not valid, or an architecture that differs from the definition stops the stage. An MSIX is published to ConfigMgr as a script deployment type, as every other product is: the stage wraps the package and gives it a detection (the provisioning key of the package, or a script). App Packager does not create the native MSIX deployment type of ConfigMgr. A stage that asks for it (a manifest with the detection type `MSIX`, from an older release) is refused at publish with the message to stage the application again. A definition with the installer type `MSP` stages a Windows Installer patch.

Office (ODT) definitions stage through the Office Deployment Tool. They use the channel from Settings, M365 Apps.

The shared download cache is `<Download Root>\_cache`. A profile other than the packager default stages under `<Download Root>\profiles\<ProfileId>`. See [Workbench](workbench.md).

A download that fails is tried a second time after 5 seconds. The log shows `Downloading: <file> (attempt 1/2)`.

### Checks on the downloaded file

- **Signature.** Stage refuses an installer that changed after it was signed, and an installer whose signer is distrusted or revoked. It does so also when the definition does not require a signature. It applies the same check to an installer that you saved and to the installer inside a ZIP file. An unsigned file passes when the definition does not require a signature. When the definition does not require a signature, a signature that this computer cannot chain to a trusted root, or that has an expired certificate, gives a warning, and Stage continues. An installer from a local source folder follows the rule of its application: see [Installer source folders](settings-page.md#installer-source-folders). TortoiseSVN is staged also when the signature is not valid, and the log shows a warning.
- **Office setup.** The Office Deployment Tool file and the layout bootstrapper must have a valid signature before each run, also when the file is in the cache.
- **A change during the stage.** When a signed installer that Stage downloaded changes before Stage writes the manifest, the stage stops.
- **ZIP files.** When Stage extracts an installer from a vendor ZIP, it extracts at most 20,000 entries and 4 GiB. A ZIP that passes a limit, or that holds an entry outside the target folder, stops the stage. A ZIP that is the product itself stays whole, and the client extracts it. These limits do not apply to it.
- **Cache.** Two vendor downloads with the same file name use two separate files in the shared download cache.

### One stage at a time

Only one stage of one application and version runs at a time. This applies to the window, to the command-line build, and to another computer that uses the same download folder. The second stage waits, and the log shows that it waits. It stops after 30 minutes. When the download folder does not accept the lock file, the log says so, and the stage is held off only from other stages of your Windows account on this computer.

## Options and settings

| Setting (Settings page) | Effect on Stage |
|---|---|
| Download Root (Local Staging) | Folder for staged content. |
| Skip the review dialog before staging and use the saved values | Stage uses the saved Install Parameters and does not show **Configure**. An application with `ReviewBeforeStage` in its definition still shows the dialog. |
| Install Parameters | Values for each installer switch, saved per application. |
| Local Installer Sources | Folder that holds the installer of an application that a script cannot download. Stage takes the highest file version in the folder. |
| Packager Files | Files that Stage copies beside the installer. The app never reads them. |
| The channel list of M365 Apps | Update channel for the Microsoft 365 Apps, Project and Visio definitions. |
| Script Signing | Signature policy for the generated scripts. |

See [Settings reference](../reference/settings.md) for defaults.

## Limits

- Stage does not publish anything. It changes no site, tenant or server.
- Each part of a publish uses staged content. A publish stages an application first when it has no stage that the publish can use. See [Stage during a publish](#stage-during-a-publish).
- Stage never builds a `.intunewin` file, and never downloads the Content Prep Tool. The first Intune publish downloads it and builds the file. You can also select **Download** in Settings, Tools.
- The lab validated Stage and ConfigMgr publishing on a lab site with client computers.

## Troubleshooting

| Message | Cause | Fix |
|---|---|---|
| `No packagers selected.` | No row is selected. | Select at least one row. |
| `Could not determine latest version` | The version scraper of the definition returned no version. | Select **Check Latest**, read the log line, and check the scraper settings of the definition. |
| `Download failed after 2 attempts: <url>` | Both download attempts failed. | Check the address and the network path to the vendor host, then stage again. |
| `Downloaded file is not a valid EXE (starts with '...') - the vendor endpoint likely returned an HTML page: <file>` | The vendor host sent a web page. The same message names MSI or ZIP for those types. | Try again later. Check the download address of the definition. |
| `Payload SHA256 '<actual>' does not match the expected value '<expected>': <file>` | The downloaded file differs from the hash that the vendor published. | Stage again. If the message repeats, do not use the file. |
| `Payload architecture is '<actual>', expected '<expected>': <file>` | The installer is for a different architecture than the definition. | Check the architecture of the definition. |
| `Installer signature is <status>, not Valid: <file>` | The signature is necessary and is not valid, or the file changed after it was signed, or the signer is distrusted or revoked. | Get the installer from the vendor again. |
| `Another stage of <application> has run for more than 30 minutes...` | A stage of the same application and version holds the lock. | Wait until that stage ends, then stage again. |
| `Staging folder '<folder>' can be changed by other accounts (<list>). Use a folder that only your account and administrators can write, such as '<default>'.` | Other accounts can write to Download Root. `<default>` is the `Staging` folder of the per-user data folder. With an `APP_PACKAGER_DATA_ROOT` override, its path includes your Windows SID, for example `C:\...\Users\S-1-5-21-...\Staging`. | Choose a folder that only your account and administrators can write. |
| `Skipped <application>: no installer source folder chosen.` | You cancelled the folder prompt. | Stage again and choose the folder. |
| `Stage FAILED (exit 1)` followed by `STDERR:` lines | Stage stopped. The `STDERR` lines name the reason. | Review the lines. |

See [Error messages](../reference/error-messages.md) and [Troubleshooting](../troubleshooting.md).

## Links

- [Create applications in Configuration Manager](https://learn.microsoft.com/intune/configmgr/apps/deploy-use/create-applications): Describes how to create an application with deployment types, detection methods and dependencies.
- [Deploy and manage content for Configuration Manager](https://learn.microsoft.com/intune/configmgr/core/servers/deploy/configure/deploy-and-manage-content): Explains how to distribute, update, redistribute and validate content.
- [Prepare Win32 App Content for Upload](https://learn.microsoft.com/intune/app-management/deployment/create-win32-package): Shows how the Content Prep Tool makes an intunewin file.
- [Add, Assign, and Monitor a Win32 App in Microsoft Intune](https://learn.microsoft.com/intune/app-management/deployment/add-win32): Shows how to add a Win32 app, set its detection rules and assign it.
- [Create win32LobApp](https://learn.microsoft.com/graph/api/intune-apps-win32lobapp-create): Documents the Graph call that creates a Win32 app.
