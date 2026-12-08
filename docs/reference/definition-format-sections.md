# Definition format: sections

## What it does

This page lists the nested sections of an application definition: `InstallerSettings`, `PostInstallScript`, `Odt`, `BootstrapperLayout`, `ExtractSetup`, `LocalSource`, `LocalInstaller`, `SideFiles`, `ExtraFiles`, `ZipPayload` and `PayloadVariants`. The top-level fields, `VersionScraper` and `Detection` are on [Definition format](definition-format.md).

## When to use it

Use this page when a definition needs install parameters, a post-install script or a special acquisition method, and when you want to know what such a section in a shipped file does.

## Requirements

A text editor. Read [Definition format](definition-format.md) first.

## InstallerSettings

`InstallerSettings` is a list of install parameters. The **Configure** dialog and the section Install Parameters in Settings show one control for each parameter. At stage, the engine puts the values into the install arguments.

| Field | Type | Meaning | Default |
|---|---|---|---|
| `Key` | string | Unique key of the parameter, for example `Port`. | `""` |
| `Label` | string | Text of the control. | `""` |
| `Tooltip` | string or null | Help text of the control. | `null` |
| `ControlType` | string | `Toggle`, `Dropdown`, `Text`, `Number` or `LocaleList`. | `"Toggle"` |
| `DefaultValue` | string | Start value. `"true"` or `"false"` for a `Toggle`. A number as text for a `Number`. | `"false"` |
| `Options` | string list or null | Choices of a `Dropdown` or a `LocaleList`. | `null` |
| `CommandFragment` | string or null | Text that goes into the install command. A `Toggle` adds it when on. The other types replace `{value}` with the value. Example: `"PORT={value}"`. | `null` |
| `UninstallFragment` | string or null | The same for the uninstall command. | `null` |
| `ValuePattern` | string or null | A regular expression that a `Dropdown`, `Text` or `Number` value must match completely (after trimming). A value that does not match stops the stage with a message, so a typo does not reach the client. An empty value is not passed, and is not checked. Example: `^[a-z]{2}-[a-z]{2}$` for an SSMS language. | `null` |
| `RequiresAnyOf` | string list or null | Keys of `Toggle` settings of the same definition. `CommandFragment` (and `UninstallFragment`) is added only while at least one of them is on. Example: SSMS passes `--includeRecommended` only with a workload that is added. | `null` |
| `Group` | string or null | Section name in the dialog. | `null` |
| `Minimum`, `Maximum` | number or null | Limits of a `Number`. | `null` |
| `ValueMap` | object or null | A table. The chosen value is looked up here before it replaces `{value}`. A value that is not in the table stands for itself. The key `(empty)` stands for an empty value. Do not use an empty property name: Windows PowerShell 5.1 cannot read the file. | `null` |
| `ValueMaps` | object or null | Named tables. `{setting:Key:MapName}` reads one. A value that is not in the table stands for itself. The key `(empty)` stands for an empty value. | `null` |
| `AlwaysInclude` | string or null | `LocaleList` only. A code that every non-empty choice carries, selected or not. | `null` |

The token `{setting:Key}` reads the value of the parameter `Key`. `{setting:Key:MapName}` reads it through the table `MapName` of `ValueMaps`. The tokens work in `PostInstallScript.Script` and in these fields of `Detection`: `RegistryKeyTemplate`, `FilePath`, `FileName`, `ExpectedValue`, `ScriptText`, the clauses and the `ArpEntry` texts.

Settings, Install Parameters stores your values for each application. The check box **Skip the review dialog before staging and use the saved values** controls the **Configure** dialog. `ReviewBeforeStage` overrides the check box.

Example (`mariadb-server.json`):

```json
{ "Key": "Port", "Label": "TCP port", "ControlType": "Number", "DefaultValue": "3306",
  "Group": "Server", "Minimum": 1, "Maximum": 65535, "CommandFragment": "PORT={value}" }
```

### Install parameters in shipped definitions

14 shipped definitions have install parameters. They have 147 parameters: 123 `Toggle`, 8 `Dropdown`, 13 `Text`, 2 `Number` and 1 `LocaleList`.

| File | Application | Parameters (label, control, default, group) |
|---|---|---|
| `adobereader.json` | Adobe Acrobat (64-bit) | Languages, `LocaleList`, empty, Language. 26 locale choices. `AlwaysInclude` is `en_US`. Then four `Toggle` settings, all `false`, each one MSI property after `/msi`: Accept the license agreement (`EULA_ACCEPT=YES`) and No desktop shortcut (`DISABLEDESKTOPSHORTCUT=1`) in First start; Block the Chrome extension (`ENABLE_CHROMEEXT=0`) and No browser plug-in (`DISABLE_BROWSER_INTEGRATION=YES`) in Browser. |
| `beyondcompare5.json` | Beyond Compare 5 | Turn off remote profiles (`/DisableRemoteProfiles`) and Do not save passwords (`/DisableSavedPasswords`), `Toggle`, `false`, Policy. Version 5.2 and later. |
| `dbeaver.json` | DBeaver Community (x64) | Install scope, `Dropdown` (`System`, `User`), `System`, Install. Disable AI features, `Toggle`, `false`, Install. |
| `mariadb-server.json` | MariaDB Server (x64) | Service name, `Text`, `MariaDB`, Server. TCP port, `Number`, `3306`, Server. |
| `sqlserver2022express.json` | SQL Server 2022 Express (x64) | Instance name, `Text`, `SQLEXPRESS`, Instance. Sysadmin accounts, `Text`, `BUILTIN\Administrators`, Instance. |
| `ssms.json` | SQL Server Management Studio 22 (x64) | UI mode, `Dropdown` (`Quiet`, `Passive`), `Quiet`, Install behavior. Install path, `Text`, empty, Install behavior. Download all packages before installing, `Toggle`, `true`, Install behavior. Do not update the Visual Studio Installer, `Toggle`, `false`, Install behavior. Close SSMS if it is running, `Toggle`, `false`, Install behavior. The five workloads (AI assistance, business intelligence, code tools, DevOps, hybrid and migration), `Toggle`, `false`, Components, each `--add <ID>`. Product language, `Text`, empty, Components (`--addProductLang <code>`, one language, pattern `^[a-z]{2}-[a-z]{2}$`). Delete the package cache after the install, `Toggle`, `false`, Install behavior (`--nocache`). Include recommended components and Include optional components, `Toggle`, `false`, Components, passed only while a workload is on. Remove out-of-support components, `Toggle`, `true`, Components. |
| `teamviewerhost.json` | TeamViewer Host (x64) | API token, Custom config ID, Assignment ID and Assignment options, `Text`, empty, Assignment (MSI properties APITOKEN, CUSTOMCONFIGID, ASSIGNMENTID, ASSIGNMENTOPTIONS). Remove the desktop shortcut, `Toggle`, `false`, Options (DESKTOPSHORTCUTS=0). |
| `windowsadmincenter.json` | Windows Admin Center (v2) | HTTPS port, `Number`, `443`, no group. |
| `m365apps-x64.json`, `m365apps-x86.json`, `m365project-x64.json`, `m365project-x86.json`, `m365visio-x64.json`, `m365visio-x86.json` | Microsoft 365 Apps, Project and Visio | The same 21 parameters in each file. Deploy mode, `Dropdown` (`Managed`, `Online`), `Managed`, Deployment. Migrate architecture and Shared computer activation, `Toggle`, `false`, Deployment. Languages, `Text`, `en-us`, Languages (ODT language IDs separated by commas; the pattern is validated). Let ConfigMgr manage Office updates (`OfficeMgmtCOM`), Office updates, Close running Office apps (`FORCEAPPSHUTDOWN`) and Remove installed Office MSI versions (`RemoveMSI`), `Toggle`, `true`, Office behavior; Device-based licensing, `Toggle`, `false`, Office behavior. Then 12 `Toggle` parameters in the group Excluded apps. |

The 12 toggles of the group Excluded apps are: Access, Excel, OneNote, Outlook (classic), Outlook for Windows (new), PowerPoint, Publisher and Word (default `false`), and OneDrive for Business (Groove), Skype for Business (Lync), OneDrive (modern), and Teams (default `true`). The group Deployment also has the toggles **Migrate architecture** (`MigrateArch`) and **Shared computer activation** (`SharedComputerLicensing`), both default `false`. The ID `Bing` is not a documented ExcludeApp ID, so it is not offered.

## PostInstallScript

PowerShell that App Packager Desktop appends to `install.ps1`. It runs only after the installer is considered successful: exit code 0, or a code that `SuccessExitCodes` lists. The script body must give the same result when it runs again, because it runs again on a reinstall.

| Field | Type | Meaning | Default |
|---|---|---|---|
| `WhenSetting` | string or null | The `Key` of an install parameter that gates the script. `null` runs the script every time. | `null` |
| `WhenValue` | string | The value of `WhenSetting` that enables the script. | `"true"` |
| `Script` | string | The script body. `{setting:Key}` and `{setting:Key:MapName}` are replaced at stage. | `""` |

Shipped in 6 files. The script runs only when its gating parameter has the value in `WhenValue`.

## Odt

For Microsoft 365 definitions with `InstallerType` `ODT`. It sets the Office Deployment Tool configuration. Shipped in 6 files: Apps, Project and Visio in x64 and x86.

| Field | Type | Meaning | Default |
|---|---|---|---|
| `ProductIds` | string list | Product IDs of the `Add` element, for example `O365ProPlusRetail`. | `[]` |
| `UninstallProductId` | string or null | Product ID of the `Remove` element (first product only). | `null` |
| `Channel` | string | Channel: `MonthlyEnterprise`, `Current` or `SemiAnnual`. | `"MonthlyEnterprise"` |
| `ExcludeApps` | string list | Applications to exclude. | `["Groove","Lync","OneDrive","Teams"]` |
| `DeploymentMode` | string | `Offline`: the full ODT download with an offline source. `Online`: only `install.xml`, and the client downloads at install time. | `"Offline"` |
| `UpdateChannel` | string or null | Update channel after the install. `null` uses `Channel`. | `null` |
| `EnableUpdates` | bool | Turns on Office updates. | `true` |
| `AcceptEula` | bool | Accepts the license terms without a prompt. | `true` |
| `PinToTaskbar` | bool | Pins the icons to the taskbar. | `false` |
| `SharedComputerLicensing` | bool | Shared computer licensing for RDS and VDI. Written to `install.xml` only when `true` (the Office default is 0). | `false` |
| `Languages` | string list | The Office languages as ODT language IDs; the first is the main one. One `Language` line for each in every product. | `["en-us"]` |
| `OfficeMgmtCom` | bool | `OfficeMgmtCOM="TRUE"` on the `Add` element. | `true` |
| `ForceAppShutdown` | bool | The property `FORCEAPPSHUTDOWN`. | `true` |
| `RemoveMsi` | bool | The element `RemoveMSI`. | `true` |
| `DeviceBasedLicensing` | bool | The property `DeviceBasedLicensing` is 1 when `true`, 0 when `false`. | `false` |
| `MigrateArch` | bool | `MigrateArch="TRUE"` on the `Add` element: changes an installed Office to the architecture of this package. Written only when `true` (the Office default is FALSE). With it on, an x86 package changes an installed 64-bit Office to 32-bit. | `false` |

Example (`m365apps-x64.json`): `{ "ProductIds": ["O365ProPlusRetail"], "UninstallProductId": "O365ProPlusRetail", "Channel": "MonthlyEnterprise", "ExcludeApps": ["Groove","Lync","OneDrive","Teams"] }`.

## BootstrapperLayout

For a vendor bootstrapper that builds an offline layout of its payload (Windows ADK and the Windows PE add-on). Staging downloads the bootstrapper and runs it to make the layout. The layout becomes the package content. Shipped in `windowsadk.json` and `windowspeaddon.json`.

| Field | Type | Meaning | Default |
|---|---|---|---|
| `BootstrapperUrl` | string | Address of the bootstrapper. Empty uses `DownloadUrl`. | `""` |
| `BootstrapperFileName` | string | File name of the bootstrapper. Empty uses `InstallerFileName`. The layout holds a copy of the file at its root. The install wrapper runs this copy. | `""` |
| `LayoutSwitch` | string | Switch that asks for an offline layout. It takes the target folder. | `"/layout"` |
| `QuietSwitch` | string | Switch that hides the bootstrapper UI for the layout and the install. | `"/quiet"` |
| `VersionSourceMsi` | string | Path of the MSI in the layout. Its `ProductVersion` is the version of the kit and its `ProductCode` is the Add/Remove Programs key. A `*` or `?` makes it a pattern. Exactly one file must match. | `""` |
| `InstallPath` | string | Install root. It follows the switch `/installpath`. | `""` |
| `Features` | string list | Feature option IDs. They follow the switch `/features`. | `[]` |
| `UninstallSwitch` | string | Switch that removes the kit. It goes with `QuietSwitch`. | `"/uninstall"` |
| `MaxLayoutPathLength` | number | Longest layout root that the bundle accepts. A longer root gives exit code 2002 (`Invalid download path`). | `120` |

## ExtractSetup

For a self-extracting payload that wraps an inner setup program (the SQL Server Express media box). The wrappers extract the payload and run the inner setup. Shipped in `sqlserver2022express.json`.

| Field | Type | Meaning | Default |
|---|---|---|---|
| `ExtractArgs` | string | Arguments that make the payload extract itself. `{extractdir}` is the extraction root. | `"/Q /X:{extractdir}"` |
| `ExtractDirName` | string | Folder name at the root of the system drive. It must not contain spaces, because setup rejects a path with spaces. | `""` |
| `InnerSetupPath` | string | Path of the inner setup, relative to the extraction root. | `"setup.exe"` |

## LocalSource

For a product whose installer a script cannot download (a vendor sign-in or a bot protection) or whose catalog serves one build only. The installer comes from a folder that you set under Settings, Local Installer Sources. A valid signature is required unless `RequireSignature` is `false`. Shipped in the three `citrixworkspace-ltsr-*.json` files, `teamviewerhost.json` and `tortoisesvn.json`.

| Field | Type | Meaning | Default |
|---|---|---|---|
| `Mode` | string | `Required`: the payload always comes from the folder and is never downloaded. `Optional`: the folder wins when you set one. Otherwise the download runs. | `"Optional"` |
| `Filter` | string | File name wildcard that the installer must match. | `"*.exe"` |
| `Exclude` | string list | Wildcards that disqualify a file that the filter matched. | `[]` |
| `StagedNames` | list | Staged file name for each source name. The first match wins. Each item has `Match` (a wildcard) and `FileName`. `{version}` is the file version of the installer. When nothing matches, the file stages as `InstallerFileName`. | `[]` |
| `Note` | string or null | What the folder must hold, in plain words. The folder prompt and the Settings row show it, and it ends every refusal about the folder. | `null` |
| `VersionFromFile` | bool | `true`: the vendor has no web version source. The version is the version of the file in the folder (the ProductVersion of an MSI file), and Check Latest reports it. Use `"Type": "LocalFile"` in `VersionScraper`. | `false` |
| `RequireSignature` | bool | `false`: an installer without a valid signature is staged and the log says so. | `true` |

Example (`teamviewerhost.json`): `{ "Mode": "Required", "Filter": "TeamViewer_Host*.msi", "Exclude": [], "Note": "Put the TeamViewer Host MSI (TeamViewer_Host.msi) in that folder. ...", "VersionFromFile": true }`.

Example (`citrixworkspace-ltsr-x64.json`): `{ "Mode": "Required", "Filter": "CitrixWorkspace*_x64*.exe", "Exclude": [], "StagedNames": [ { "Match": "*FullInstaller*", "FileName": "CitrixWorkspaceFullInstaller-LTSR-x64-{version}.exe" } ] }`.

## LocalInstaller

A definition that [Add from file](../core/add-from-file.md) saves has this section. The definition has no download address and no version source. The installer is a file on this computer. The stage copies it and checks its SHA-256. No shipped file has this section.

| Field | Type | Meaning | Default |
|---|---|---|---|
| `Path` | string | The full path of the installer file that the analysis read. | `""` |
| `Sha256` | string | The SHA-256 of the file in hexadecimal. The stage refuses a file with another hash. | `""` |
| `Version` | string | The version that you reviewed. It names the staged folder and fills the version tokens. **Check latest** shows it. | `""` |

A definition stages from this section only when it has no `DownloadUrl`, no `VersionScraper.Url` and no `VersionScraper.DownloadUrlQuery`, and no `LocalSource`.

## SideFiles

A list of files that you choose and that Stage copies beside the installer, for example a license key file. Stage refuses to run while a file is not chosen or does not exist. You choose the file under Settings, Packager Files. Shipped in `beyondcompare5.json`.

| Field | Type | Meaning | Default |
|---|---|---|---|
| `Key` | string | Settings key that stores the chosen path. Every definition with the same key shares the path. | `""` |
| `FileName` | string | File name of the copy in the content folder. | `""` |
| `Label` | string | Name of the file in lower case, for the settings row and for the refusal message. | `""` |

Example: `{ "Key": "BeyondCompareKeyFile", "FileName": "BC5Key.txt", "Label": "license key file" }`.

## ExtraFiles

A list of files that Stage downloads beside an MSIX or MSIX bundle: a ZIP of dependency packages and a license file, which the wrapper hands to `Add-AppxProvisionedPackage`, or a bootstrapper of the vendor, which installs the package. Only an MSIX definition takes them, an imported feed cannot carry them, and each file needs a verified SHA-256 when `RequireHash` is `true`. A definition has at most one file of each kind, and a bootstrapper is the only extra file of its definition. Shipped in `appinstaller.json`, `axcrypt.json` and `teams.json`.

The install wrapper picks the dependency packages that apply to the processor of the device from `Dependencies\<folder>` and gives them and the license to one call, which installs the dependencies before the package. On x64 Windows it takes the `x64` and the `x86` folder, as [DISM app package servicing command-line options](https://learn.microsoft.com/windows-hardware/manufacture/desktop/dism-app-package--appx-or-appxbundle--servicing-command-line-options) require. A device with no folder for its processor stops with exit code 1. Without `ExtraFiles` the wrapper provisions the package with `-SkipLicense`. On client Windows, version 1803 or later, both calls pass `-Regions all`: without a region list, Windows provisions a package only if it is pinned to the Start layout.

For a provisioned MSIX package without a bootstrapper, Stage then compares the `PackageDependency` entries of the package manifest with the packages below `Dependencies`. A staged package satisfies an entry when the name and the publisher match, the processor fits, and the version is not lower than `MinVersion`. A required entry that no staged package satisfies is a finding, except for the framework packages that Windows ships: `Microsoft.VCLibs.140.00`, `Microsoft.VCLibs.140.00.UWPDesktop`, `Microsoft.UI.Xaml.2.8`, `Microsoft.NET.Native.Framework.2.2`, `Microsoft.NET.Native.Runtime.2.2` and names that hold `.CBS`. A staged package that is too old is a finding also for these names. For a shipped definition, a finding stops the stage. For a definition of your own, or an imported one, the stage writes a `WARNING` line that names the framework package and goes on. Deploy that package to the devices yourself.

With a `Bootstrapper`, Stage keeps the file only when its Authenticode signature is valid and names the organization of `RequiredSigner`. The install wrapper checks the package signature, and the signature and organization of the bootstrapper, then runs the bootstrapper with `InstallArguments`. `{PackagePath}` becomes the full path of the package. The uninstall wrapper runs it with `UninstallArguments`, unless the definition has an `UninstallCommand`. The exit code of the bootstrapper is the result. `teams.json` runs `teamsbootstrapper.exe -p -o "<full path>"` and `teamsbootstrapper.exe -x`, as Microsoft documents in [Bulk deploy the Microsoft Teams client](https://learn.microsoft.com/microsoftteams/teams-client-bulk-install).

| Field | Type | Meaning | Default |
|---|---|---|---|
| `Kind` | string | `License`, `DependencyArchive` or `Bootstrapper`. | `""` |
| `DownloadUrl` | string | Address template. `{version}` is the raw version. | `""` |
| `DownloadUrlQuery` | string or null | A regular expression over the version answer. The named group `url`, or group 1, is the address. For a file whose name the release does not repeat, such as a license file named with a GUID. | `null` |
| `FileName` | string | Plain ASCII file name. The license keeps this name in the content folder. The archive is removed after the extraction. | `""` |
| `Sha256` | string or null | Fixed SHA-256. It wins over `HashQuery`. | `null` |
| `HashQuery` | string or null | A regular expression over the version answer. The named group `hash`, or group 1, is the SHA-256. | `null` |
| `RequireHash` | bool | Stage refuses the file when no SHA-256 is known. | `false` |
| `RequiredSigner` | string or null | `Bootstrapper` only, required: the organization that the signing certificate must name. | `null` |
| `InstallArguments` | string list or null | `Bootstrapper` only, required: the arguments that install the package. One of them holds `{PackagePath}`. | `null` |
| `UninstallArguments` | string list or null | `Bootstrapper` only, required: the arguments that remove the application. | `null` |
| `ArchiveFolders` | string list or null | `DependencyArchive` only: the architecture folders of the ZIP to extract, for example `x64` and `arm64`. Each folder must hold at least one `.appx` or `.msix`. | `null` |
| `ArchivePath` | string or null | `DependencyArchive` only: the folder inside the ZIP that holds the packages of one architecture, with `/` between the parts. `{folder}` is the name from `ArchiveFolders`, and is required for more than one folder. Absent, the folder is the architecture folder at the top of the ZIP. | `null` |
| `ArchiveFiles` | string list or null | `DependencyArchive` only: the `.appx` or `.msix` files to take from each folder. Each one must exist. Absent, Stage takes every package that lies directly in the folder. | `null` |

Example: `{ "Kind": "License", "FileName": "License1.xml", "DownloadUrlQuery": "...", "HashQuery": "...", "RequireHash": true }`.

Example (`axcrypt.json`, one named framework package from a nested folder): `{ "Kind": "DependencyArchive", "ArchiveFolders": ["x64"], "ArchivePath": "MSIX/win10-{folder}", "ArchiveFiles": ["Microsoft.WindowsAppRuntime.1.7.msix"] }` with the fields of the download.

## ZipPayload

For a ZIP that is the product. The install wrapper extracts the ZIP to a folder and does not run an installer from the ZIP. Shipped in `anypointstudio.json`.

| Field | Type | Meaning | Default |
|---|---|---|---|
| `InstallDir` | string | Folder that the product occupies after extraction. The top folder of the ZIP must have the name of this folder, because extraction targets the parent. | `""` |
| `RequiredEntries` | string list | Entries that the ZIP must hold. Stage refuses a ZIP without one. | `[]` |
| `IconEntry` | string or null | EXE entry whose icon is the application icon. | `null` |
| `EntryTokens` | object | Named tokens. Each expression runs on every entry path. Group 1 of the last match becomes `{zip:Name}`. A token without a match refuses the stage. | `{}` |

## PayloadVariants

A list of extra payloads for other architectures. Staging acquires them only when the operator turns on the Architecture split for a build. The base payload stays the fallback. Shipped in `7zip.json`, with one ARM64 payload.

| Field | Type | Meaning | Default |
|---|---|---|---|
| `NameSuffix` | string | Suffix of the deployment type name. | `""` |
| `Architecture` | string | Architecture of the payload. | `""` |
| `ContentSubpath` | string | One folder name in the stage root, for example `arm64`. | `""` |
| `InstallerType` | string | Installer type of the payload. | `"EXE"` |
| `DownloadUrl` | string | Address of the payload. | `""` |
| `InstallerFileName` | string or null | File name of the payload. | `null` |
| `InstallArgs`, `UninstallArgs` | string | Arguments of the payload. | `""` |
| `UninstallCommand` | string or null | Uninstall command of the payload. | `null` |
| `Detection` | object | Detection rule of the payload. | default detection |
| `PayloadSha256` | string or null | Fixed SHA-256. When absent, `PayloadHashQuery` supplies a digest for the release. | `null` |
| `PayloadHashQuery` | string or null | Expression that captures the digest of this payload in the shared version answer. | `null` |
| `RequirePayloadHash` | bool | Refuses the payload without a verified hash. | `false` |
| `RequireValidSignature` | bool | Requires a valid Authenticode signature. | `false` |

The stage accepts these payloads under these conditions only:

- The base installer has the architecture `x64`.
- The extra payload is the ARM64 deployment type: `Architecture` and `NameSuffix` are both `ARM64`.
- `InstallerType` is `EXE`.
- `ContentSubpath` has 1 to 64 characters. It starts with a letter or a digit. It holds letters, digits, `.`, `_` and `-`.
- `DownloadUrl` resolves to an https address.
- `RequirePayloadHash` is `true`, and `PayloadSha256` or `PayloadHashQuery` is set.

## CompanionPayloads

A list of further EXE installers of the same release that one deployment type installs after the base installer. The .NET 8 Desktop Runtime (x86+x64) definition uses it for the x86 runtime beside the x64 runtime.

| Field | Type | Meaning | Default |
|---|---|---|---|
| `DownloadUrl` | string | Address of the installer, with the tokens of the base `DownloadUrl`. | `""` |

- The content holds every installer. The install wrapper and the uninstall wrapper run them in order, each with `InstallArgs` or `UninstallArgs`.
- The exit codes 0, 3010 and 1641 are successes. Another code stops the wrapper and is its exit code. When all succeed, the first code that is not 0 is the exit code.
- The detection rule must cover every installer.
- `InstallerType` is `EXE`. The definition cannot also use variants, an archive, an extract step, a layout, a local source, a post-install script, an uninstall command, a fixed hash or exit code lists.
- `RequireValidSignature` applies to every installer.
- A definition from an imported feed cannot carry it.

## Limits

- The two pages cover every field of the definition model. A field in a file that the model does not have is ignored.
- The `ControlType` list in the code comment names `Toggle`, `Dropdown`, `Text` and `Number`. The shipped file `adobereader.json` also uses `LocaleList`.

## Troubleshooting

| Message | Cause | Fix |
|---|---|---|
| `Optional architecture payloads currently require an x64 base installer.` | The base installer is not `x64`. | Set the `Architecture` of the base definition to `x64`. Keep the optional payload at `ARM64`. |
| `The additional architecture payload must be the ARM64 deployment type.` | `Architecture` or `NameSuffix` of the payload is not `ARM64`. | Set both to `ARM64`. |
| `Optional ARM64 architecture payloads currently support EXE installers only.` | `InstallerType` of the payload is not `EXE`. | Set it to `EXE`. |
| `An optional architecture payload requires an HTTPS download URL and a mandatory SHA256 verification source.` | The payload has no https address, no hash source, or `RequirePayloadHash` is `false`. | Set an https `DownloadUrl`, a hash source and `RequirePayloadHash` `true`. |
| `Payload variant content subpath '<name>' must be one plain folder name.` | `ContentSubpath` has a character that is not allowed. | Use one plain folder name. |
