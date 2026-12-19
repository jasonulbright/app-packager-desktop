# WSUS publishing

## What it does

A publish to WSUS sends the installer of each selected application to a WSUS server as a locally published update. The update applies only to a computer that has an older version of the application. A computer without the application does not get the update.

App Packager Desktop refuses an application that WSUS cannot carry. The refusal shows a code and a reason. Nothing reaches the server when it refuses.

The page [WSUS Updates](wsus-updates.md) describes the window that approves, declines, expires and removes the published updates, cleans up the server, and the Catalog Import window.

## A standalone WSUS server

A standalone WSUS server is a WSUS server with no ConfigMgr site. It works as a destination, and the app manages the update from its first publish to its removal:

1. **Set up the server.** Enter the server and test the connection. The server needs a signing certificate. See [Connect to the server](#connect-to-the-server) and [Prepare the signing certificate](#prepare-the-signing-certificate).
2. **Trust the certificate on the clients.** See the client requirements below. A client that does not trust the certificate does not install the update.
3. **Publish.** Set **Approve for Group** in Settings to approve the update right after a publish. Without a group, the update stays unapproved.
4. **Manage the update in the app.** The WSUS console does not list locally published updates. Use the [WSUS Updates](wsus-updates.md) window to see the update and its revision, to approve it with a deadline, to decline, to expire and to remove it.
5. **Clean up.** A removed update can leave a package folder on the server. **Clean Up Server** in the WSUS Updates window deletes it. See [Clean up the server](wsus-updates.md#clean-up-the-server).

The same steps work with ConfigMgr. There, ConfigMgr synchronizes the update through its software update point.

An update that App Packager Desktop published for an EXE installer cannot be approved for removal. It carries no uninstall command. See [Approve for removal](wsus-updates.md#approve-for-removal).

## When to use

- Use WSUS publishing to update an application that is already installed on computers. WSUS does not install an application on a computer that does not have it.
- WSUS is an independent destination. Publishing to ConfigMgr is not a requirement for it: a run that does not name ConfigMgr needs no ConfigMgr site, console or file share. You can publish to WSUS alone, with Intune, or with ConfigMgr.
- Use [Publish to ConfigMgr](publish-to-configmgr.md) or Intune to install an application on a new computer.
- Use [One Click](one-click.md) to publish tracked applications to WSUS, ConfigMgr and Intune in one run.

## Requirements

**On the computer that runs App Packager Desktop:**

- The WSUS console, or the RSAT WSUS tools, at the version of the server. The app needs the file `Microsoft.UpdateServices.Administration.dll`.
- An account that is a member of the WSUS Administrators group on the server.
- Access to the file shares of the server (`UpdateServicesPackages` and `WSUSContent`).
- Windows PowerShell 5.1.
- WSUS selected under **Systems in Use** in Settings, and a **WSUS Server** name.
- When the computer is not the WSUS server, the computer must trust the signing certificate of the server.
- With **Use SSL**, the computer must trust the HTTPS certificate of the server and use TLS 1.2. See `SchUseStrongCrypto` in the troubleshooting table.

**On each client:**

- The signing certificate is in the Trusted Publishers store. When the certificate is self-signed, it is also in the Trusted Root Certification Authorities store.
- The policy **Allow signed updates from an intranet Microsoft update service location** is enabled. The value is `AcceptTrustedPublisherCerts` = 1 (DWORD) under `HKLM\SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate`.

The rights of each page are in [Permissions](../reference/permissions.md).

## Steps

### Connect to the server

1. Select **Settings** in the sidebar.
2. Under **Systems in Use**, select **WSUS**.
3. In Settings, on the page **WSUS**, enter the name of the server in **WSUS Server**. Enter a host name. A name with a scheme or a path is refused.
4. Check **Port** and **Use SSL**. The port changes to 8531 when you select **Use SSL**, and to 8530 when you clear it. A port that you type yourself stays.
5. Select **Test Connection**.
6. View the status line. A successful test shows `Connected`, the server name, the WSUS version, your role and `secure` or `unencrypted`.
7. View the line under **Signing Certificate**. It shows the subject, the thumbprint, the end date, the key length and the flags `self-signed` and `EXPIRED`.
8. Select **Save Settings**.

If the buttons of the section are disabled, the WSUS administration API is not on this computer. The status line then shows the text that names the fix. See [Troubleshooting](#troubleshooting).

![The WSUS page of Settings](../images/core-settings-wsus.png)

### Prepare the signing certificate

The server signs each update with its signing certificate. Use one of these buttons when the server has none, or when you want another certificate.

1. To let the server create a self-signed certificate, select **Create Self-Signed...**. Review the question in the **Create Signing Certificate** dialog. Confirm it.
2. To use a certificate from your PKI, select **Import PFX...**. Select the PFX file. Enter its password in the **Certificate Password** window. Confirm the question in the **Import Signing Certificate** dialog.
3. To give the public certificate to clients, select **Export Certificate...**. Save the `.cer` file. The suggested file name is `WSUS-signing-<server>.cer`.
4. Distribute the `.cer` file to the clients. Put it in the Trusted Publishers store, and in the Trusted Root Certification Authorities store when it is self-signed.

**Create Self-Signed...** and **Import PFX...** replace the certificate that the server uses. Clients that trust only the old certificate reject updates that the new certificate signs.

### Set what a publish does after it

1. Select a **Classification**.
2. Optional: enter or select a computer group in **Approve for Group**. Select **Load Groups** to fill the list from the server. When the box is empty, a publish does not approve the update.
3. Optional: select **Decline Earlier Versions of the Same Application After Publishing**.
4. Select **Save Settings**.

### Publish

1. Select **App Packager** in the sidebar.
2. Select the applications to publish.
3. Select **Review Publish**. It publishes to every system that is on in Settings, Systems in Use. The **Review Publish** window opens first, also when WSUS is the only system in use. See [Review Publish](stage-and-publish.md#review-publish).
4. View the **Status** column of each row and the log.

The run stages an application first when it has no stage that the publish can use. See [Stage during a publish](stage-and-publish.md#stage-during-a-publish). The run then checks the staged build against the rules of WSUS and publishes it.

![The App Packager grid with the WSUS Result of a publish in the Status column](../images/core-publish-wsus-row.png)

## Results in the Status column

| Status | Meaning |
|---|---|
| `Staging...` | The run stages the application. |
| `Publishing to WSUS...` | The run publishes to the server. |
| `Published (updates only)` | The update is new on the server. It applies only where the detection finds an older version of the application, so WSUS cannot give a first install of it. |
| `Already on the server (updates only)` | An update of the same identity and version exists. The run applies the approval and the decline again. The same limit applies: only a computer with an older version gets it. |
| `Published (updates only), warning` or `Already on the server (updates only), warning` | The update is on the server. A follow-up step failed. |
| `not supported: <codes>` | WSUS refused the application. The codes are separated by commas. |
| `Publish error` | The stage or a server call failed. |
| `Cancelled` | You cancelled the run. |

Hold the pointer over a `not supported` or `warning` status. The tooltip shows the full text.

The log line `WSUS publish:` ends with the result. The result can contain these parts, separated by `;`: the package ID, the Add/Remove Programs entry that the rules read, the note that the update applies only where the detection finds an older version, the approval group, the number of superseded and declined earlier versions, the note about updates of the retired type Application, and each warning.

## What the update contains

- The vendor is `AppPackager`. The product is `AppPackager Applications`.
- The title is the application name and the version. A title longer than 79 characters is cut before the version.
- The update carries a line `AppPackager identity:` with the identity, the type `Update` and the version. The app uses this line to find earlier versions.
- A lower version of the same identity is superseded. A higher version stays as it is.
- For an MSI, the update keeps only the `PROPERTY=value` arguments of the install arguments. It drops every `/switch`. It turns `/norestart` and `/promptrestart` into `REBOOT=ReallySuppress` when no `REBOOT` property exists. For an EXE, the exit codes 0 and 1707 mean success. The exit codes 3010 and 1641 mean success with a restart.
- The app does not send the estimated runtime or the maximum runtime to WSUS. WSUS publishes the install only. It does not publish the uninstall.

## Refusal codes

A refusal code with the severity Blocking stops the publish. The codes are in the status text and in the log.

| Code | Cause |
|---|---|
| `MultipleDeploymentTypes` | The application has deployment-type variants. An update carries one installer. |
| `InstallerTypeUnsupported` | The installer type is not MSI or EXE. |
| `PerUserInstall` | The application installs for the signed-in user. WSUS installs as SYSTEM. |
| `InteractiveInstall` | The deployment type lets the user interact with the installation. WSUS installs silently. |
| `CustomInstall` | The build installs through a custom command or script, or `install.ps1` does more than run the installer. |
| `PayloadOutsideStage` | The stage manifest names a file that is not inside the content folder. |
| `InstallerMissing` | The manifest names no installer, or the installer is not in the staged content. |
| `InstallerInSubfolder` | The installer is in a subfolder. An update carries its files in one folder. |
| `DetectionNotMappable` | The detection cannot find an older installed version. See below. |
| `PayloadInSubfolder` | A staged file is in a subfolder. |
| `PayloadMissing` | A file that the stage recorded is no longer in the staged content. Run Stage again. |
| `PayloadTooLarge` | The payload is larger than 2047 MB. An update is one signed cab. |

The update carries the return codes 0, 1707, 3010 and 1641 for an EXE. When the definition lists exit codes of its own (`RebootExitCodes`, `SuccessExitCodes`), they are added: a reboot code is a success with a restart, a success code is a success. A code that the fixed list has keeps its meaning. The return codes belong to an update when it is created: an update that is already on the server keeps its old return codes, so expire it in the [WSUS Updates](wsus-updates.md) window and publish again.

### Repeat a publish

A WSUS update cannot change after it is published, except for its title and its description. Each update that App Packager creates carries a digest of its install command, rules, return codes and files in its description. When you publish a version again and its update is on the server (not expired), App Packager compares the digest with your stage. If they are the same, the result is `already on the server`. If they differ, the publish fails and changes nothing on the server; expire the update in [WSUS Updates](wsus-updates.md), then publish again.

When the digest is the same and only the title or the description differs, the app revises the update. The package ID stays, the revision number rises by one, and the approvals move to the new revision. The result is `already on the server, title and description revised`. The revision keeps the identity line and the digest line of the description. A revision does not change the files, the rules or the command. A new binary is a new update.

The server checks the signature of the package when it revises the update. This computer must trust the signing certificate of the server, as for a publish. When the revision fails, the publish keeps the update as it was and adds a warning that starts `the title and description of the update could not be revised`. The approval and the decline of earlier versions still run. An update that an earlier release published has no digest, and a declined update is left as it is, so neither one is revised. An update that an earlier release published has no digest: the result is `already on the server` and the log says that it was not compared. A PowerShell script in the payload is compared without its signature, so signing it again does not make the update differ, and correcting it does. A change of only the signature, such as turning script signing on for a version that is already on the server, is not noticed; expire the update and publish again for that.

Two findings do not stop the publish. `RequirementsNotTranslated` means the app does not translate ConfigMgr requirement rules into WSUS rules. Approve the update only for computer groups that meet them. `RunningProcessNotClosed` means WSUS cannot close a running process before the install.

### Detection rules

WSUS needs to find an older installed version. The app takes the rules from the detection of the application. A detection that only checks that a file or a registry key exists is refused with `DetectionNotMappable`. A detection that reads the product key of an MSI is refused for the same reason, because an MSI registers a new key for each version.

For an MSI the app reads the Add/Remove Programs entry that the staged MSI registers. Then the publish continues. The log shows this as `rules read the Add/Remove Programs entry that the MSI registers`.

A definition can declare the result in advance. The plan of [One Click](one-click.md) shows `WSUS: not supported` for such an application.

## Options and settings

All settings are in **Settings**, **WSUS**. The settings are stored in `settings.json`. See [Settings](../reference/settings.md).

| Control | Default | Effect |
|---|---|---|
| **WSUS Server** | empty | Empty means WSUS is not set up. The value must be a host name. |
| **Port** | 8530 | A value outside 1 to 65535 becomes 8531 with **Use SSL** and 8530 without. |
| **Use SSL** | off | Connects to the administration API over HTTPS. |
| **Classification** | `Updates` | One of `Updates`, `Security Updates`, `Critical Updates`, `Feature Packs`, `Service Packs`, `Tools`, `Update Rollups`. With ConfigMgr, the software update point must synchronize the classification. |
| **Approve for Group** | empty | Group for the approval right after a publish. |
| **Decline Earlier Versions of the Same Application After Publishing** | off | Declines the AppPackager updates of the same application with a lower version. Approving one again reverses it. |

The command line manages the published updates with `--wsus <verb>`. See [WSUS update commands](command-line-build.md#wsus-update-commands). The command line publishes to WSUS with `--target WSUSOnly`, `--target IntuneAndWSUS`, `--target ConfigMgrAndWSUS` or `--target ConfigMgrAndIntuneAndWSUS`. See [Command-line build](command-line-build.md#targets). The exit code is 1 when a publish succeeded and a follow-up step, such as the approval, failed. View the WSUS result and the package ID in the output before you try again.

## Limits

- A published update is not proof of approval or of installation on a client. The client must trust the certificate. The WSUS client policy must allow locally published updates.
- Validated on a lab site with client computers: WSUS publishing with a client update. A lab pass published and refused applications, repeated a publish, and approved, declined, expired and removed the update.
- The lab refused five definitions whose detection reads the product key of an MSI with `DetectionNotMappable`.
- The lab verified on a standalone WSUS server (WID database, port 8530): a publish, a revision of the title and the description, an approval with a deadline, Expire, Remove and Clean Up Server. The revision needs the trust of the signing certificate on the computer that runs the app.
- WSUS does not delete a superseded update while the update that replaced it is on the server. The window then shows `Another update on the server still references this update.` Expire the older update, or remove the newer one first.
- Automated tests cover the generated PowerShell against stand-in WSUS operations. These tests do not replace acceptance tests on live servers.

## Troubleshooting

| Message | Cause | Fix |
|---|---|---|
| `The WSUS administration API is not installed on this computer. Install the WSUS console...` (also the dialog **WSUS API Required** and the status `WSUS administration API not installed.`) | `Microsoft.UpdateServices.Administration.dll` is not on this computer. | Install the RSAT WSUS tools, or on Windows Server `UpdateServices-UI`. |
| `WSUS server required.` and `Publish requires a WSUS server. Open Settings, WSUS, to configure it.` | **WSUS Server** is empty. | Enter the server in **Settings**, **WSUS**. |
| `WSUS server name '<x>' is not a host name.` | The name has a scheme, a path or a character that a host name cannot have. | Enter the host name only. |
| `Connecting to WSUS <server>:<port> failed: ...` | The server did not answer, or the console version does not match. | Install the WSUS console at the version of the server. For SSL, trust the server certificate and set `SchUseStrongCrypto` = 1 as the message shows. |
| `Connecting to WSUS <server>:<port> failed: Request for principal permission failed.. The WSUS console on this computer must match the server version.` | The token of the account lacks the WSUS Administrators right. The lab saw this when the test ran without elevation, as a member of the local Administrators group. The hint about the console version is then not the cause, and the text has a double period. | Give the account the WSUS Administrators right, or start the app elevated for the test. Do not trust the hint about the console version in this case. |
| `The account must be a member of the WSUS Administrators group on the server.` | The account has no administrator rights on WSUS. | Add the account to the WSUS Administrators group. |
| `This computer must trust the WSUS signing certificate...` | The server text says `Verification of file signature failed`. | Export the certificate with **Export Certificate...**. Import it into Trusted Publishers on this computer. Import it into Trusted Root Certification Authorities when it is self-signed. |
| `The UpdateServicesPackages or WSUSContent share on the server is missing, not shared, or not writable.` | The server text says `CreateDirectory failed`. | Check the shares and their permissions. |
| `The WSUS database did not answer in time...` | The server text says `timeout expired`. | Run WSUS database maintenance on the server: update statistics and rebuild the SUSDB indexes. Publish again. The lab saw this error after the indexes had become fragmented. |
| `WSUS rejected the package: <server text>` | The server refused the package. The text can end with a hint. | Review the hint. A payload larger than the cab limit of the server needs a higher `LocalPublishingMaxCabSize` (at most 2047). |
| `WSUS server <x> has no signing certificate. Create or import one...` | The server has no signing certificate. | Use **Create Self-Signed...** or **Import PFX...** on the **WSUS** page of **Settings**. |
| `The WSUS signing certificate <thumbprint> expired on <date>.` | The certificate expired. | Import a new certificate. Clients must then trust it. |
| `WSUS did not create a self-signed certificate: ...` | The server does not create one without the registry value `EnableSelfSignedCertificates` = 1. | Import a code-signing certificate from your PKI with **Import PFX...**. |
| `The update is declined on the server, so its approval and the decline of earlier versions were skipped` | The update on the server is declined. | Approve the update in [WSUS Updates](wsus-updates.md). |
| `the title and description of the update could not be revised: <message>` | The server refused the revision. The message `Verification of file signature failed` means that this computer does not trust the signing certificate. | Trust the certificate as the row for `This computer must trust the WSUS signing certificate...` shows. Publish again. |
| `The update is removed; its package folder on the server was not deleted: <message> Clean Up Server deletes the folder later.` | The folder in `UpdateServicesPackages` could not be deleted. | Select **Clean Up Server** in [WSUS Updates](wsus-updates.md). |

## Links

- [Local Publishing](https://learn.microsoft.com/en-us/previous-versions/windows/desktop/bb902470%28v=vs.85%29): Explains local publishing, the WSUS API method for custom updates.
- [Step 2: Configure WSUS](https://learn.microsoft.com/windows-server/administration/windows-server-update-services/deploy/2-configure-wsus): Explains WSUS settings, TLS and the code-signing certificate for local publishing.
- [Updates Operations](https://learn.microsoft.com/windows-server/administration/windows-server-update-services/manage/updates-operations): Explains update approval, decline and the other update operations.
- [Enable third-party updates](https://learn.microsoft.com/intune/configmgr/sum/deploy-use/third-party-software-updates): Explains how to enable third-party updates in ConfigMgr.
- [Manage certificates and security for Updates Publisher](https://learn.microsoft.com/intune/configmgr/sum/tools/updates-publisher-security): Explains the signing certificates of Updates Publisher.
- [WSUS and the Microsoft Update Catalog](https://learn.microsoft.com/windows-server/administration/windows-server-update-services/manage/wsus-and-the-catalog-site): Explains how WSUS imports updates from the Microsoft Update Catalog.
