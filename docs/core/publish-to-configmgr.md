# Publish to ConfigMgr

## What it does

A publish to ConfigMgr takes the staged content of each selected application to a Configuration Manager site. It copies the content to the file share, checks the copy, and creates the ConfigMgr application with its deployment types. Optionally it then distributes the content to a distribution point group and creates an Available deployment to a test collection.

## When to use it

- Use it after [Stage](stage-and-publish.md) to create or update an application in ConfigMgr.
- Use [One Click](one-click.md) to do the same for tracked applications without prompts.
- Use `--target ConfigMgr` in the [command-line build](command-line-build.md) to do the same from a script.

## Requirements

- The Configuration Manager console on this computer. The app reads the module path from the `SMS_ADMIN_UI_PATH` environment variable.
- Windows PowerShell 5.1.
- **ConfigMgr** selected under **Systems in Use** in Settings.
- **Site code** and **SMS Provider host** set in Settings, ConfigMgr.
- **Content share root (UNC)** set in Settings, ConfigMgr. Your account needs write access to the share.
- A ConfigMgr security role for the site that can create applications and deployment types. For the optional steps, the role also needs the rights to distribute content and to create deployments. The minimum role is not verified with a custom role. See [Permissions](../reference/permissions.md).
- Staged content for the application. See [Stage and publish](stage-and-publish.md).

## Steps

1. Open the **App Packager** page.
2. Optional: stage the applications that you want to publish. The publish stages an application first when it has no stage that the publish can use.
3. Select the rows to publish.
4. Optional: select **More**, **Show details**, and type a work order or a note in **Administrative comments**. The app stores it as the description of the ConfigMgr application.
5. Select **Review publish**. It publishes to every system that is on in Settings, Systems in Use. To publish to ConfigMgr only, select **ConfigMgr** only there.
6. Check the **Review publish** window. When the comment is not empty, you can change it there in **Administrative comment**. Select **Publish N applications**. The app reads ConfigMgr again, and it opens the review again when the plan changed. See [Review publish](stage-and-publish.md#review-publish).
7. If the dialog **Application Already Exists** opens, choose an action:
   - **Overwrite** updates the content and the deployment types. The application and its deployments stay.
   - When the stage is an MSIX package and the application on the site detects no MSIX package, **Skip** writes a warning: an earlier installer type made that application. The share folder of that version can hold the installer file of that type, and the publish refuses a share folder with a file that the manifest does not list. Remove that file from the share folder and from the local stage folder first. For AxCrypt the file is `axcrypt-3-appsetup-win_x64.msi`. Then select **Overwrite**, or delete that application and publish again. A new MSIX stage also removes the installer that the earlier MSI or EXE stage of the same local folder recorded.
   - **Skip** leaves the application unchanged. The row shows `Skipped`.
   - **Cancel remaining** stops the rest of the run.
   - Select **Do this for all remaining conflicts in this run** to use the same answer for the next conflicts of this run.
8. Watch the log. The row status changes from `Packaging...` to `Packaged`.
9. Review the **Publish results** window. Select **Done**.

![The Application Already Exists dialog](../images/core-packages-conflict-dialog.png)

![The App Packager log after Publish to ConfigMgr](../images/core-publish-configmgr-log.png)

**Review publish** is disabled while a system in use is not set up. Point at the button to read the tooltip. The tooltip names each such system and the reason.

![A disabled publish button with its tooltip](../images/core-packages-buttons-disabled.png)

## What the publish does

For each selected row, in this order:

1. It checks that the content share is reachable.
2. It looks for an application with the same title on the site. The result decides the existing-application answer.
3. It checks the staged content against `stage-manifest.json`.
4. It checks that the share folder holds no file that the manifest does not list.
5. It copies the content to the share. The copy compares the length and the last write time of each file and overwrites a file that differs. The copy keeps the last write time of the source. The log shows `Content synchronized: <n> copied, <n> refreshed, <n> unchanged.`
6. It checks the copy on the share against the manifest. Each file must be there with its length. With **Verify the content on the file share with SHA-256 after the copy** selected, the check also reads each file once and compares its SHA-256. The log shows one line for each file of 1 MiB or more, and a mismatch fails the publish with the path of the file.
7. It connects to the site (`Connecting to ConfigMgr...`) and creates the application and its deployment types. The log shows `Packaged: <application name>`.
8. It runs the Post Packaging steps that Settings turns on.

A ConfigMgr-only run builds no `.intunewin` file and copies nothing besides the content to the share. Only a publish to Intune builds the file, whether or not the Content Prep Tool is on the computer.

The share folder depends on **Content Layout**:

| Content Layout | Folder |
|---|---|
| `Nested - Applications\Vendor\App\Version` | `<Content share root>\Applications\<Vendor>\<App>\<Version>` |
| `Flat - Applications\Vendor-App-Version` | `<Content share root>\Applications\<Vendor>-<App>-<Version>` |

The requirements of the deployment type come from the Workbench profile (and from the saved conditions of an application without a profile). Each one is a global condition and a rule. The global conditions **Disk space** and **Total physical memory** are the built-in conditions of the site; the rules are `New-CMRequirementRuleFreeDiskSpaceValue` (system drive, at least the value in MB) and `New-CMRequirementRuleCommonValue` with the operator `GreaterEquals`. The requirement for the operating system build uses the global condition **APKG - Operating System Build**, a WQL condition on `Win32_OperatingSystem.Version` with the data type Version. The publish creates it when the site has none of that name, and the value is compared as `10.0.<build>`. The columns **Free disk space (MB)**, **Memory (MB)** and **OS build (minimum)** of Settings, Application Settings set these three requirements.

Deployment types are created in the order of the definition. When the application changes version, the app creates the new deployment types under names that end in `(staging)` first.

## Post Packaging steps

These steps are optional. Turn them on in Settings, Post Packaging.

Supersedence is a setting of each application. It is **Off** for every application until you turn it on, for existing and new applications alike. Settings, Application Settings holds the default. The App Packager page has no Supersedence button. Settings, Application Settings has a grid of all applications with the **Supersedence** column, a **Bulk edit** row and the button **Reset all overrides**. See [Settings](settings-page.md). The version is part of the application title while supersedence is on for it: a run writes the version into the title whatever the title option says, because the new and the older version must be separate applications. Publishing into an existing application (a title without a version) is not changed.

Settings, Application Settings holds the default for all applications:

![Settings, Application Settings: the default mode and the version rule](../images/tools-settings-supersedence.png)

With supersedence on, a package run finds the older version before it creates anything. It asks the site the question that **Check ConfigMgr** asks (the title rule: the words of the title without the version, with release details around them) and keeps the applications of the same vendor (upper and lower case, punctuation and a closing legal suffix such as Inc, LLC, Ltd, Corp or GmbH do not count; an application without a vendor does not match a named vendor) and of the same architecture (an application whose title carries another architecture tag, for example (x86) against (x64), is never the older version). The older version is the highest version below the packaged one among those, with another title. When that application is retired, or its version cannot be read, there is no older version and the log says why; the next lower version is never taken in its place. In a package run, an application that the site already holds is left alone under Skip or Fail, so the window does not ask about it. When none is found, the log says so in one line and nothing is superseded. The program writes nothing into the older application and into its keywords; a hidden identity marker of an earlier release stays where it is and is never read or changed.

When an older version is found, a window asks:

![The confirmation: the older version, the new application, and the three answers](../images/core-packages-supersedence-confirm.png)

| Answer | What happens |
|---|---|
| **Yes** | The package is created, and then one relation for each deployment type pair is set on the **new** application (`Set-CMApplicationSupersedence`, by name; a relation that exists is read first and not written again). `Replace and uninstall` also sets the uninstall option. The older application is not changed. |
| **Skip** | The package is created without the supersedence. This is the default button, so Enter and Escape never stop a run. |
| **No** | The whole run stops before anything is created for this application. |

The check box **Remember this answer** applies the answer to the other applications of the same run and asks no more in that run. The next run asks again. On the command line `--yes` is the answer Yes and a run without it takes Skip.

![The same window with Remember this answer selected](../images/core-packages-supersedence-confirm-remember.png)

The log of a run with the answer Yes names the older version, the confirmation and the relation that was added. The image shows the end of that log:

![The end of the log of a run: packaged, supersedence added](../images/core-packages-supersedence-log.png)

A failure of the step never undoes the application: the result says "Published, supersedence not applied" and why. A line that already holds a higher or an equal version under another title is named in the log and is not superseded. Before the publish the program reads the detection of the older application and writes warnings to the log (`Chain check`), and never blocks: Replace and uninstall with Exact while the older application still has a GreaterEquals version clause (its uninstall will be reported as failed); an older application and a new one that disagree (Exact against Minimum, or the reverse); a new application that keeps a GreaterEquals version clause under Replace and uninstall.

The version rule (Settings, Application Settings) changes the operator of the version clause of the detection that is published: `Exact` writes `IsEquals` instead of `GreaterEquals`, only for a File or Registry value version clause whose operator is `GreaterEquals` and whose expected value is the packaged version, and only when a value read from the installed product equals the expected value (the MSI ProductVersion, or a value that a test install recorded). The definition does not change. The supersedence mode `Replace and uninstall` needs `Exact`; the combination `Minimum` with `Replace and uninstall` is refused before anything is created. The version rule applies to the detection of the application that is packaged (the new version) only; the older applications are never changed. The mode and the confirmation also apply to Intune, see [Supersedence in Intune](publish-to-intune.md#supersedence-in-intune).

The check reads the site once more, so a publish with the mode on takes a little longer.

The two steps run in one Windows PowerShell start, so the ConfigMgr module loads once for both. A distribution that fails ends the script, and the test deployment does not run.

1. **Distribute content after Package** starts content distribution of the new application to the **Distribution point group**. A group that already holds the content counts as done.
2. **Deploy to a test collection after distribution** creates an Available deployment, effective at once, to the **Test collection**. This step runs only after the distribution step. An existing deployment counts as done.
3. The app finds the collection by its exact name. Wildcard matching is off. **Use a user collection** selects user collections. When it is cleared, the app uses device collections. This choice does not change the install context of the application.
4. **Create the collection if it does not exist** creates an empty collection. A user collection is limited to All Users (`SMS00002`). A device collection is limited to All Systems (`SMS00001`). The app does not add members. Add them in ConfigMgr.

A duplicate collection name or a lookup error stops the test-deployment step. When collection creation is off, a missing collection is reported as skipped.

A successful distribution request means that ConfigMgr accepted the content. The app does not wait for the transfer to the distribution points. It does not confirm the installation on clients.

## Options and settings

| Setting (Settings page) | Default | Effect |
|---|---|---|
| Site Code | `MCM` | Site for every ConfigMgr step. Save the site code once. |
| SMS Provider host | empty | Host of the SMS Provider. Empty means this computer. |
| Content share root (UNC) | `\\fileserver\ContentShare$` | Root of the content share. |
| Content Layout | `Nested` | Folder shape under the share. |
| Estimated Runtime (mins) | 15 | Estimated install time on the deployment type. |
| Maximum Runtime (mins) | 30 | Maximum run time on the deployment type. |
| Fallback DPs | `Allow` | `Allow` or `Deny`: the client can use the site default boundary group. |
| Neighbor/default DP | `Download` | `Download` or `DoNothing` when the client uses a neighbor or default boundary group. |
| Include version in application name | off | One ConfigMgr application for each release. |
| Remove version from application name | off | Removes the release version from a vendor product name. Available while the version is not added to the name. |
| Distribute content after Package | off | Distribution step. |
| Distribution point group | empty (placeholder `All DPs`) | Target group for distribution. |
| Deploy to a test collection after distribution | off | Test deployment step. |
| Use a user collection | off | Targets users instead of devices. |
| Test collection | empty | Exact collection name. |
| Create the collection if it does not exist | off | Creates an empty collection. |
| Verify the content on the file share with SHA-256 after the copy | off | Reads each share file once and compares its SHA-256 with the manifest. Slower for large packages. |

A per-application choice in the [Workbench](workbench.md) overrides the application title settings. The app does not rename an existing application.

See [Settings reference](../reference/settings.md).

## Limits

- The lab validated ConfigMgr packaging and deployment on a lab site with client computers.
- The user-collection option and the handling of a failed publication have automated tests only. They are not validated against a live site.
- All lab runs used a Full Administrator account. No run used a least-privilege role.
- The ConfigMgr part of a publish does not stage. Stage first.

## Troubleshooting

| Message | Cause | Fix |
|---|---|---|
| Tooltip: `Needs setup before it publishes. Not ready: ConfigMgr. Open Settings to set it.` Line under the buttons: `Review publish is not ready. ConfigMgr: The Configuration Manager console is required. It is not detected on this workstation.` | The console module is not found. | Install the Configuration Manager console. |
| Tooltip: `Needs setup before it publishes. Not ready: ConfigMgr. Open Settings to set it.` Line under the buttons: `Review publish is not ready. ConfigMgr: SiteCode is required. Open Settings to configure.` | The site code is empty. | Enter the site code. |
| The review and the results have no **ConfigMgr** column. | **ConfigMgr** is not selected. | Select it under **Systems in Use**. Select **Save settings**. |
| `This stage asks for the native MSIX deployment type of ConfigMgr, which App Packager no longer publishes. ...` | The manifest has the detection type `MSIX`: a stage from an older release, or a hand-written definition whose detection rule has the type `MSIX`. App Packager publishes an MSIX as a script deployment type. | Select **Stage** again. For a hand-written definition, change the detection rule to a registry key or a script rule first. |
| `The application icon was not applied: <reason>` or `The application icon was not found: <path>` (in the detail of the ConfigMgr step in Operation History, and as `Application icon not applied` or `Application icon not found` in the log) | The application was created, but the site refused the icon or the icon file is not in the content folder. A missing icon does not stop the packaging, so the run counts as a success. | Check that the icon file is in the content folder and that the account can read it, then publish again with **Overwrite**, or set the icon in the console. |
| `Content share root (UNC) is required. Open Settings to configure.` | The share root is empty. The tooltip of **Review publish** shows the reason, and the run checks it again. | Enter the share in Settings. |
| `Stage manifest not found: <path>. Run Stage for <application> <version> first.` | The application has no staged content for the version. | Select **Stage**. |
| `Content share not accessible: <path>` | The share is missing or your account cannot reach it. | Check the share path and your access. |
| `Staged content does not match its manifest: <list>` | A staged file changed after Stage. | Stage again. |
| `Network content folder holds files the stage manifest does not list; nothing was written to the share: <list>` | The share folder holds extra files. | Remove the listed files from the share folder. |
| `Network content verification failed: <list>` | The copy on the share does not match the manifest. | Check the share, then publish again. |
| `The ConfigurationManager PowerShell module was not found. Install the Configuration Manager console on this computer.` | The module file is missing. | Install the console. |
| `The SMS Provider <name> denied access. The account needs a ConfigMgr security role for site <code>.` | Your account has no role on the site. | Ask the ConfigMgr administrator for a role. |
| `The CMSite drive for site <code> on <provider> could not connect. Check the site code and the SMS Provider in Settings, ConfigMgr.` | The site code or the provider name is wrong. | Correct the values in Settings. |
| `Distribution failed: <reason>` or `Test deployment failed: <reason>` (log), and `ConfigMgr application created, but a step after it failed: <step> to '<target>' failed: <reason>` (run result, exit code 1) | A Post Packaging step failed. The application exists, but clients cannot install it. The inventory shows the ConfigMgr destination as Partial. | Fix the cause. Then distribute the content or deploy the application in the Configuration Manager console, or publish again with Overwrite. A publish with Skip finds the application and does not run the Post Packaging steps again. In One Click, the version counts as published, so a new run skips it: select Force together with Existing ConfigMgr app = Overwrite, or use the console. |
| `Search query parameter 'LocalizedDisplayName' supports wildcards and -DisableWildcardHandling is defined. Search will only return exact matches.` (three times for each publish run) | The ConfigMgr cmdlet writes this warning into the log. It does not mean that the publish failed. | None. The message is a warning of the cmdlet. |

See [Error messages](../reference/error-messages.md) and [Troubleshooting](../troubleshooting.md).

## Links

- [Create applications in Configuration Manager](https://learn.microsoft.com/intune/configmgr/apps/deploy-use/create-applications): Describes how to create an application with deployment types, detection methods and dependencies.
- [Create Windows applications in Configuration Manager](https://learn.microsoft.com/intune/configmgr/apps/get-started/creating-windows-applications): Lists the Windows application types and their options.
- [Deploy and manage content for Configuration Manager](https://learn.microsoft.com/intune/configmgr/core/servers/deploy/configure/deploy-and-manage-content): Explains how to distribute, update, redistribute and validate content.
- [Install and configure distribution points in Configuration Manager](https://learn.microsoft.com/intune/configmgr/core/servers/deploy/configure/install-and-configure-distribution-points): Explains the distribution point settings, the groups and the content validation schedule.
- [Fundamentals of role-based administration for Configuration Manager](https://learn.microsoft.com/intune/configmgr/core/understand/fundamentals-of-role-based-administration): Explains security roles, security scopes and collections for administrative users.
