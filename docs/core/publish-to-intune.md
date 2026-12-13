# Publish to Intune

## What it does

A publish to Intune builds an `.intunewin` file from the staged content of each selected application. It then publishes the file as a Win32 app through Microsoft Graph. The app does not create assignments. You assign the app in Intune.

## When to use it

- Use it after [Stage](stage-and-publish.md) to create or update a Win32 app in an Intune tenant.
- Use it without ConfigMgr. Intune is an independent destination, and publishing to ConfigMgr is not a requirement for it. A run that does not name ConfigMgr needs no Configuration Manager console, site code or file share. It does not connect to a site.
- Use `--target IntuneOnly`, `--target ConfigMgrAndIntune`, `--target IntuneAndWSUS` or `--target ConfigMgrAndIntuneAndWSUS` in the [command-line build](command-line-build.md#targets) to publish from a script.

## Requirements

- An Entra app registration with the application permission `DeviceManagementApps.ReadWrite.All`. An administrator must consent to the permission.
- A client secret for the app registration.
- **Intune** selected under **Systems in Use** in Settings.
- **Tenant ID**, **Client ID** and **Client Secret** set in Settings, Intune.
- Access to the sign-in host and the Microsoft Graph host of the selected **Microsoft cloud**. Commercial uses `login.microsoftonline.com` and `graph.microsoft.com`. GCC High uses `login.microsoftonline.us` and `graph.microsoft.us`. DoD uses `login.microsoftonline.us` and `dod-graph.microsoft.us`. Graph returns the address of the Azure storage upload. The app uses that address at run time.
- The Win32 Content Prep Tool (`IntuneWinAppUtil.exe`). The first Intune build downloads it. You can also select **Download** in Settings, Tools. The app checks the SHA-256 of the pinned release (1.8.7) and the publisher signature of a file that it downloads, before it installs that file. A copy of the tool that is already in the Tools folder or on the PATH is used as it is and is not checked again.
- Staged content for the application. See [Stage and publish](stage-and-publish.md).
- No ConfigMgr settings. You can leave **ConfigMgr** cleared under **Systems in Use**.

## Steps

1. Open **Settings** and select **Intune** under **Systems in Use**.
2. In the **Intune** section, enter **Tenant ID** and **Client ID**.
3. Enter the **Client Secret**. The app stores it encrypted for the current Windows user. If you leave the box empty, the app keeps the saved secret.
4. Select **Save settings**.
5. Open the **App Packager** page.
6. Optional: stage the applications that you want to publish. The publish stages an application first when it has no stage that the publish can use.
7. Select the rows to publish.
8. Select **Review publish**. It publishes to every system in use. To publish to Intune only, select **Intune** only under **Systems in Use**. Check the **Review publish** window and select **Publish N applications**. See [Review publish](stage-and-publish.md#review-publish).
9. If the dialog **Intune review** opens, read the findings. Select **Continue** to publish. Select **Cancel** to stop the whole run.
10. Watch the log. A successful row shows `Published`. The log shows `Intune publish: published (app id <id>)`.
11. Review the **Publish results** window. Select **Done**.
12. Open the Intune admin center and assign the app.

![The Intune page of Settings](../images/core-settings-intune-cve.png)

If **Review publish** is disabled, point at it. The tooltip names each system that is not ready. For Intune it reads `Needs setup before it publishes. Not ready: Intune. Open Settings to set it.` A line under the buttons holds the reason: `Review publish is not ready. Intune: Publish requires Intune credentials. Open Settings, Intune, to configure Tenant ID, Client ID, and Client Secret.`

## What the publish does

1. It builds the `.intunewin` file from the staged folder. If a current file exists, the app reuses it (`Intunewin reused`).
2. It builds the compatibility findings for the staged manifest. A Blocking finding refuses the publish before any Graph call.
3. It gets a token from the sign-in host of the selected **Microsoft cloud**.
4. It looks for an existing Win32 app. See "Replacement rules".
5. It creates or updates the app, creates a content version, and waits for the storage address.
6. It uploads the encrypted content in blocks and commits it.
7. It waits for the commit, then sends one app update with `committedContentVersion`.

The Win32 app carries these values:

| Value | Source |
|---|---|
| Display name | The application title. |
| Description | The administrative comment of the run. If it is empty, the display name. |
| Publisher | The publisher of the staged manifest. |
| Install and uninstall command | The commands of the staged manifest. |
| Detection rules | The detection rule of the staged manifest. A PowerShell detection script sets `enforceSignatureCheck` when the detection script is signed or when a valid signature is required. A file detection keeps its property: `Version` (file version), `Size` (the definition gives bytes; the Intune rule compares the size in megabytes rounded down, so only a size that is a whole number of megabytes with the operator `GreaterEquals` or `LessThan` is published, and any other size or operator is refused), `DateModified` and `DateCreated` (the value needs a UTC offset and whole seconds, for example `2025-03-01T10:00:00Z`; the rule is sent in UTC) and `Existence`. A file property that the rule cannot carry is refused. It does not publish as "file exists". A registry value detection compares as an integer when its property type is an integer type (`Integer`, `Int`, `Int32`, `Int64`, `DWORD`, `QWORD`; the value must be an integer), with version semantics when it is `Version` (also for a version of one number), and as text or version from the format of the value when it is `String` or absent. `Existence` checks that the value exists. Any other registry property type is refused. |
| Return codes | 0 and 1707 are success. 3010 is soft reboot. 1641 is hard reboot. 1618 is retry. |
| Device restart behavior | From the post-execution behavior of the deployment type: `NoAction` gives `suppress`, `ProgramReboot` gives `allow`, `ForceReboot` gives `force`, and `BasedOnExitCode` or no value gives `basedOnReturnCode`. A forced restart restarts the device after the install, so a definition that sets `ForceReboot` (the two Visual C++ runtime definitions do) restarts devices on Intune as it does on ConfigMgr. |
| Minimum Windows release | The setting **Minimum Windows release** in [Settings](settings-page.md) (default `Windows10_21H2`). |
| Hardware minimums | Only for an app that was converted from ConfigMgr. All four properties of the Graph resource are sent: `minimumMemoryInMB`, `minimumNumberOfProcessors`, `minimumCpuSpeedInMHz` and `minimumFreeDiskSpaceInMB`. A minimum that the plan does not carry is sent as null (no minimum), so a repeat publish clears a value that an earlier publish set, and also a value that someone set by hand in the Intune admin center: the next publish replaces it, as it replaces the rules and the return codes. A negative minimum stops the publish before the first Graph call. |
| Run as account | `user` for a per-user install. Otherwise `system`. |
| Architecture | The architecture of the installer. |
| Icon | The icon of the staged manifest, if it resolves. |
| Notes | An identity tag that starts with `AppPackager:`. |

The estimated and maximum runtime minutes are not sent to Intune. The app records them in the build only.

## Replacement rules

The app looks for the app to update in this order:

1. A Win32 app that carries the current identity tag of the application and the profile.
2. If none, a Win32 app that carries an earlier identity tag of the application. The app adopts exactly one match.
3. If none, one Win32 app without a tag that has the exact display name.

The app refuses to publish when more than one app matches at step 1, 2 or 3. The message names the app ids.

For an existing app, the app uploads the content and waits for the commit before it changes the metadata. An upload failure, a commit failure or a cancel before the final update does not change the metadata or the active content version of the existing app. A new app needs an app object before the upload. A failed first publication can leave an unpublished app object, or an unused content version, in Intune. A connection failure during the final update leaves the result on the server unknown. Check the app in Intune.

A storage error message shows the endpoint path and the HTTP status. It does not show the SAS query credentials or the response body.

## Compatibility findings

| Severity | Code | Meaning |
|---|---|---|
| Blocking | `MultipleDeploymentTypes` | The application has variants. A Win32 app has no priority and fallback model. |
| Blocking | `InteractiveInstall` | The deployment type allows user interaction. Intune runs Win32 installs silently. |
| Blocking | `DetectionNotMappable` | The detection rule has no Intune equivalent. |
| Blocking | `ArchitectureUnsupported` | The architecture is not x86, x64 or arm64. |
| Blocking | `RequirementNotTranslatable` | A requirement rule has no Intune rule (an unknown condition, a value the template does not map, a condition kind that has no script form). The app would install on devices that ConfigMgr skips. Accept the drop of that rule for the application, or remove the requirement. |
| Review | `RequirementDropped` | A requirement rule has no Intune rule and its drop is accepted for this application. The Win32 app is not gated by it. |
| Info | `RequirementTranslated` | A requirement rule is published as a PowerShell requirement rule, or as a minimum of the app (the finding names the Intune setting and its value). |
| Review | `ArchitectureUnresolved` | The manifest has no architecture. |
| Info | `TimingNotApplied` | Runtime minutes are not sent. |
| Info | `SetupFileFromPackage` | The setup file comes from the `.intunewin` metadata. |

## Retries, new tokens and new upload addresses

A publish to Intune talks to Microsoft Graph and to the Azure storage service. Both can answer that they are busy, and a long upload can outlast a token or the upload address. The program handles these cases and does not fail the publish at the first one:

| Case | What the program does |
|---|---|
| Throttling (429) or busy service (503) | Waits and sends the request again. The wait is the value of the `Retry-After` header (up to 5 minutes); without one, 2 s doubled for each retry (2, 4, 8, 16, 32 s) with up to a quarter added at random, never longer than 60 s. Up to 5 retries. The create of the app itself is sent again only after 429: a front end can answer 503 after the app was made, and a second app with the same tag would stop every later publish. |
| Timeout (408), error of the service (500), bad or timed-out gateway (502, 504), a lost connection | The same, but only for a request that can be sent again without harm: a read, an update of the app, a block of the upload. A request that creates something (the app, the content version, the content file, the commit) is not sent again, because it may already have run and a second one could make a second app. The publish fails with the answer, and the next publish picks up the app by its tag. |
| The token is refused (401) during the run | Asks for one new token and sends the request again once. A second refusal fails the publish. |
| The storage service refuses the upload address as expired (403) | Asks Graph for a new address (`renewUpload`; this request is also sent again after a transient failure), waits until the file shows a new address, and continues with the same block. The blocks that are already in the blob stay valid. Up to 3 refusals in a row are answered with a renewal; a request that succeeds resets the count, so a long upload can renew once for each lifetime of the address. |
| Any other answer (for example 400, 404, 409) | Fails at once. A retry cannot change it. |

The log shows each wait: `Intune request retry         : 429 Too Many Requests from <path>; waiting 5 s (retry 1 of 5)`. The log line names the path of the request and never its query, which can carry the credential of a storage address. A cancel stops the wait at once. The values (5 retries, 2 s, 60 s, 3 renewals in a row) are fixed in this release; they are not settings.

## Repeat publish of an unchanged package

The notes of an app that the program publishes carry two lines of its own at the end: the identity tag (`AppPackager:...`) and the digest of the package (`AppPackagerContent:...`). A repeat publish compares the digest of the `.intunewin` file with the digest in the notes of the existing app. When they are the same, and the app has committed content, the program does not upload the package again. It updates only the app (name, description, commands, rules, minimum Windows release, restart behavior, icon) and the log says `Intune content unchanged    : upload skipped`.

The digest is the SHA-256 of the content before encryption (the `FileDigest` of the `.intunewin` file). The upload is skipped whenever the zipped content is byte-for-byte the same: the reused file of an earlier Intune publish (`Intunewin reused`) and some rebuilds. A new stage usually changes the content (the stage manifest is inside it, and the zip records file times), so it uploads. An app that an earlier release published has no digest line, so its next publish uploads once and records the digest. Do not remove or edit the two lines in the notes: without them the next publish uploads again. If you replace the package of the app in the Intune console, remove the `AppPackagerContent:` line, or the next publish of the old package will skip the upload and the app keeps the package that you put there.

## Requirement rules

The ConfigMgr requirement rules of an application (from its manifest and from the saved deployment conditions) go to Intune as PowerShell requirement rules. Each script prints `True` or `False`, and the rule passes when the script prints `True` (or `False` for a rule that expects `False`). The rule runs as the system account in the 64-bit PowerShell. The scripts that the program writes itself (WMI value, language) are not signed. The script of a script condition (for example `vpn-connected`) follows the signing policy of the requirement category: with **Sign requirement scripts** it is signed, and with **Require valid requirement signatures** it must be signed, or the publish stops before the first Graph call, and the rule sets `enforceSignatureCheck`. The setting **Require valid detection signatures** does not apply to requirement scripts.

| Condition | What the script checks |
|---|---|
| `cpu-arch` (and any WQL condition with a value) | Some row of the WMI class has the value, for example `Win32_Processor.Architecture` is 9 for x64 or 12 for ARM64. |
| `os-language` | The installed UI language of the operating system is one of the cultures. |
| `vpn-connected` (and any script condition that gives a boolean) | The script of the condition prints `True`. |

Three requirements are not rules but properties of the Win32 app (Graph v1.0, `win32LobApp`). `min-disk-space` is `minimumFreeDiskSpaceInMB` and `min-memory` is `minimumMemoryInMB`, both whole numbers of MB. `min-os-build` is `minimumSupportedWindowsRelease` when the build is the build of a Windows release that the program knows (19045 is `Windows10_22H2`, 22631 is `Windows11_23H2`); the app never gets a release below the one that Settings gives, so the later of the two is sent. A build that is not the build of a release (19046, for example) is published as a PowerShell requirement rule that passes when the build number of the operating system is at least that number. The program writes one of these properties only when a requirement names it, so a value that you typed in the Intune admin center stays, and a requirement that you remove from the profile does not clear the value in an app that is already published. The three properties are minimums. A condition template with another operator (for example a template that you changed to LessEquals) has no Intune form, and neither has a number above 2147483647. Both block the publish like any other requirement with no Intune form.

A requirement that has no such form blocks the Intune publish before the first Graph call: an unknown condition, a culture code that does not exist, a value that the template does not map, a WQL condition of another rule type, a built-in condition other than the language, a script condition that is not a boolean. The way out is to accept the drop of that rule for that application. The setting `Intune.AcceptedRequirementDrops` in the settings file takes entries of the form `<identity tag of the application>|<condition id>`. The blocking finding prints the exact entry to add. The identity tag is the tag that finds the app again on the next publish, so the entry does not change with the version. For an application of an unprofiled build the tag is made from the application name, so it follows a change of the title settings. The **Intune review** window of the publish has the button **Accept dropped requirements and continue**: it adds the entry of every blocked requirement of the run to the setting and continues the publish. Accept a drop only when the device group of the app makes the rule unnecessary. The saved conditions of a run replace the requirement rules of the manifest, as they do on ConfigMgr. An accepted rule is left out of the app, and the log and the findings say so.

## Options and settings

| Setting (Settings page) | Default | Effect |
|---|---|---|
| Intune (Systems in Use) | off | Enables the button. |
| Microsoft cloud | Commercial | **Commercial**, **GCC High** or **DoD**. Sets the Entra sign-in host and the Microsoft Graph host. |
| Tenant ID | empty | Entra tenant. |
| Client ID | empty | App registration. |
| Client Secret | empty | Stored with DPAPI for the current Windows user. |
| Win32 Content Prep Tool, **Download** | not downloaded | Downloads `IntuneWinAppUtil.exe` to the Tools folder. |

The deployment target is not a setting that you edit. It stores the name of the target that matches the default destinations in Settings, One Click, for example `IntuneAndWSUS`. See [One Click](one-click.md).

See [Settings reference](../reference/settings.md).

## Limits

- The tests use simulated Graph responses. The app is not validated against a live Intune tenant.
- The app does not create assignments.
- A requirement rule is published as a PowerShell requirement rule that the Intune agent runs on the device (see [Requirement rules](#requirement-rules)). The rules were written from the Graph reference and are not validated against a live tenant.
- Graph waits are limited by configured values: the wait for the storage address and the wait for the commit each end after 600 seconds.
- A PS1 packager cannot publish to Intune. The log shows `Intune publishing applies to JSON-defined apps; this PS1 packager runs the ConfigMgr flow only.`

## Troubleshooting

| Message | Cause | Fix |
|---|---|---|
| `Publish requires Intune credentials. Open Settings, Intune, to configure Tenant ID, Client ID, and Client Secret.` | One of the three values is empty. | Enter the values and save. |
| `Stage manifest not found: <path>. Run Stage for <application> <version> first.` | The application has no staged content. | Select **Stage**. |
| `This application cannot be published to Intune: <code>: <message>` | A Blocking finding. | Find the code in the table above. Change the profile in the [Workbench](workbench.md) or publish to another destination. |
| `build failed: <reason>` | The Content Prep Tool failed or could not be downloaded. | Review the reason. Select **Download** in Settings, Tools. |
| `Multiple Intune apps carry the identity tag '<tag>' (ids: ...); resolve the duplicates before publishing.` | More than one app has the current tag. | Remove the duplicates in Intune. |
| `Multiple Intune apps are named '<name>' and none carries this application's identity tag (ids: ...); rename or tag the intended app before publishing.` | More than one untagged app has the name. | Rename or tag the intended app in Intune. |
| `Timed out waiting for the Azure storage upload URI.` | Graph did not return the storage address in time. | Publish again. |
| `Valid detection script signatures are required, but the staged detection reports status '<status>'; re-stage with signing enabled before publishing to Intune.` | **Require valid detection signatures** is on and the staged detection script is not signed. | Stage again with the signing settings on. See [Script signing](script-signing.md). |

See [Error messages](../reference/error-messages.md) and [Troubleshooting](../troubleshooting.md).

## Links

- [Prepare Win32 App Content for Upload](https://learn.microsoft.com/intune/app-management/deployment/create-win32-package): Shows how the Content Prep Tool makes an intunewin file.
- [Add, Assign, and Monitor a Win32 App in Microsoft Intune](https://learn.microsoft.com/intune/app-management/deployment/add-win32): Shows how to add a Win32 app, set its detection rules and assign it.
- [Create win32LobApp](https://learn.microsoft.com/graph/api/intune-apps-win32lobapp-create): Documents the Graph call that creates a Win32 app.
- [Create mobileAppContent](https://learn.microsoft.com/graph/api/intune-apps-mobileappcontent-create): Documents the Graph call that creates a content version for an app.
- [Assign Apps to Groups With Microsoft Intune](https://learn.microsoft.com/intune/app-management/deployment/assign-groups): Explains the assignment types for Intune apps.
- [Microsoft Graph permissions reference](https://learn.microsoft.com/graph/permissions-reference): Lists the Graph permissions that each API needs.

## Supersedence in Intune

When supersedence is on for an application (Settings, Application Settings) and the target includes Intune, the new app can supersede the older version in the tenant. The behavior is the same as for ConfigMgr, see [Publish to ConfigMgr](publish-to-configmgr.md#post-packaging-steps).

- **Older version.** The program reads the Win32 apps of the tenant and takes the apps whose display name holds the words of the title without the version (the title rule of Check ConfigMgr) and whose publisher is the same vendor as the publisher of the new app (upper and lower case, punctuation and a closing legal suffix such as Inc, LLC, Ltd, Corp or GmbH do not count), with the same architecture tag. The version is read from the display name after the title (an architecture tag can stand between them), because Graph v1.0 has no display version on a Win32 app. The older version is the highest version below the packaged one. An app of another title, an older version below it (n-2) and an app whose version cannot be read are not changed. The log names what was skipped. When none is found, the log says so in one line and nothing is superseded.
- **Confirmation.** The same window asks Yes, Skip or No before the app is published, and Remember keeps the answer for the rest of the run. In a run that has both ConfigMgr and Intune as target, an answer that ConfigMgr got is used for Intune and you are asked once. A run with no one to ask (no `--yes` on the command line) takes Skip and the log says so.
- **Relation.** After the app is published, the new app gets one supersedence relation to the older app. `Replace` sets the type **update** (the installer of the new app updates the older app in place, no uninstall command). `Replace and uninstall` sets the type **replace** (the older app is uninstalled first). Assignments of both apps are not changed. Superseding apps are not targeted by this relation: the new app needs its own assignment (Microsoft Learn, Add Win32 app supersedence).
- **Failure.** The app stays published. A relation that fails is written to the log ("Supersedence not applied") and the result is "Published, supersedence not applied" with the reason; it is never silent. Publish again after you fix the cause: a relation that exists is left alone.
- **Permission.** The app registration needs the same permission as the publish, `DeviceManagementApps.ReadWrite.All`. No new permission and no new setting. The Intune version rule (Minimum by default) applies to the detection of the new app only.

> **The one beta call.** Graph v1.0 has no call that writes a supersedence relationship. Only the beta endpoint has one (`updateRelationships` on the new app, with `mobileAppSupersedence`). The program uses beta for that one call and for the read of the relations of the new app that goes with it (a one-time exception, owner decision Q-94b). Every other Intune call uses v1.0. A beta endpoint can change without notice. `updateRelationships` replaces all relationships of the app, so the program reads the existing relations of the new app first and sends them again with the supersedence added; a dependency of the app stays. If the existing relations cannot be read, nothing is written. **Not proven against a tenant:** the lab has no Intune tenant. The code and the requests are tested against a fake Graph only.
