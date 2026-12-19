# App Packager Desktop

[![CI](https://github.com/jasonulbright/app-packager-desktop/actions/workflows/ci.yml/badge.svg?branch=main&event=push)](https://github.com/jasonulbright/app-packager-desktop/actions/workflows/ci.yml)
[![Release workflow](https://img.shields.io/github/actions/workflow/status/jasonulbright/app-packager-desktop/release.yml?label=release%20workflow)](https://github.com/jasonulbright/app-packager-desktop/actions/workflows/release.yml)
[![Latest release](https://img.shields.io/github/v/release/jasonulbright/app-packager-desktop?label=release)](https://github.com/jasonulbright/app-packager-desktop/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/jasonulbright/app-packager-desktop/total?label=downloads)](https://github.com/jasonulbright/app-packager-desktop/releases)
[![Platform](https://img.shields.io/badge/platform-Windows-0078D4)](#requirements)
[![.NET](https://img.shields.io/badge/.NET-10-512BD4)](#build-from-source)
[![License](https://img.shields.io/github/license/jasonulbright/app-packager-desktop)](LICENSE)

App Packager Desktop packages third-party Windows applications and publishes them to ConfigMgr, Intune and WSUS. It is a Windows desktop application. It is free and MIT licensed.

![The App Packager page after Check Latest and Check ConfigMgr: the latest version and the status of each application](docs/images/packages.png)

## What it does

For each application, App Packager Desktop does these steps:

1. It reads the current version from the vendor.
2. It downloads the installer of that version, or uses an installer file that you added.
3. It stages the installer and writes the install and uninstall scripts.
4. It builds a detection rule from the installer.
5. It publishes to the destinations you select: an application in ConfigMgr, a Win32 app in Intune, or a locally published update in WSUS. The three destinations are independent and each is optional. ConfigMgr is not required for Intune or WSUS.

The catalog has 327 application definitions ([supported applications](docs/supported-applications.md)). A definition is one JSON file. You can add your own definitions from the web (**Add From Web**) or from an installer file on this computer (**Add From File**).

## Documentation

The user guide is in [docs/index.md](docs/index.md). It has a page for each feature, a reference for every setting, folder, network call and message, and a [troubleshooting](docs/troubleshooting.md) page.

## Requirements

- Windows 10, Windows 11 or Windows Server, 64-bit.
- Windows PowerShell 5.1.
- For ConfigMgr: the Configuration Manager console on this computer and an account with rights to create applications.
- For WSUS: the WSUS console or the RSAT WSUS tools on this computer, at the version of the server, and an account in the WSUS Administrators group.
- For Intune: an app registration with a client secret. App Packager Desktop downloads the Microsoft Win32 Content Prep Tool when it is necessary.
- 7-Zip, for applications whose installer is an archive.
- A window of at least 1024 by 720 pixels. The window opens at 1200 by 800. A smaller size can work and is not supported.

The .NET Windows Desktop Runtime 10.0.14 or newer (x64) must be on the computer. The runtime is not part of the release. The installer checks for it and, when it is missing or older, downloads the latest 10.x runtime from Microsoft, checks its Microsoft signature and installs it. Windows asks for consent. Without the installer, install the runtime yourself from [dotnet.microsoft.com](https://dotnet.microsoft.com/download/dotnet/10.0): choose **Desktop Runtime**, **x64**.

## Install

1. Download the release from the [releases page](https://github.com/jasonulbright/app-packager-desktop/releases).
   - The installer `AppPackagerDesktop-Setup-<version>.exe` installs for the current user without elevation and adds a Start Menu shortcut. `/S` installs silently. When the .NET Desktop Runtime is missing, the installer downloads and installs it first, and Windows asks for consent.
   - The zip `AppPackagerDesktop-<version>.zip` is the same build without an installer. Install the .NET Desktop Runtime first, then extract the zip and run `ApplicationPackagerUI.exe`.
2. Close the application before you install an update by hand. The installer does not replace an executable that is in use.
3. The app checks GitHub for a newer release at start and in **Settings**, **Check for Updates**. It downloads the installer, checks the checksum and the signature, and starts it only after you select **Install and Close**. See [Updates](docs/core/updates.md).

## First run

1. The app starts on the **App Packager** page. On a new installation, a setup checklist opens beside the grid. Its steps are: choose the systems (ConfigMgr, Intune, WSUS), connect to your site, set the content folders and discover unmanaged software. Each step that is not done has a button that opens its page of Settings, or starts the scan. The Setup window asks only for the settings that your systems need. It does not open by itself. Open it with **More**, **Setup...**, or with **Open Setup** in the menu of a checklist step. All settings are also on the **Settings** page.
2. On the **App Packager** page, select one or more applications. Select **Check Latest** to read the current vendor version.
3. Optional: select **Stage** to download and prepare the content. A publish stages an application first when it has no stage that the publish can use.
4. Select **Review Publish**. It publishes to the systems in Settings, Systems in Use. A review opens before the publish, and a results window after it, also for a publish to WSUS only. The button is disabled while a system in use is not set up. Its tooltip names the reason.

[Getting started](docs/getting-started.md) shows these steps in detail.

## Features

The sidebar lists the pages. The first group holds **App Packager**, **Add From Web**, **Add From File**, **WSUS Updates** and **Workbench**. The **TOOLS** group holds eight tools.

Packaging:

- [App Packager page](docs/core/packages.md): the grid, the status list, the version checks, Stage and Review Publish. The [grid reference](docs/core/packages-grid.md) lists the columns, the status values and the context menu.
- [Catalog](docs/core/applications.md): show or hide applications in the grid.
- [Add From Web](docs/core/add-app.md): a seven-step wizard that writes a definition with a version source, an installer analysis and a detection rule.
- [Add From File](docs/core/add-from-file.md): analyzes an installer file (`.msi`, `.exe`, `.msp`, `.msix`, `.appx`, `.msixbundle`, `.appxbundle`) and saves it as a definition. Each proposed value shows its evidence level.
- [Workbench](docs/core/workbench.md): edits one application through profiles, validates it, and builds and publishes from sealed builds.
- [Stage and publish](docs/core/stage-and-publish.md), [Publish to ConfigMgr](docs/core/publish-to-configmgr.md), [Publish to Intune](docs/core/publish-to-intune.md), [WSUS publishing](docs/core/wsus-publishing.md) and [WSUS Updates](docs/core/wsus-updates.md).
- [One Click](docs/core/one-click.md): checks the tracked applications and stages and publishes the ones with a new version.
- [Discover Unmanaged Software](docs/core/discover-unmanaged-software.md): finds applications that clients run, all of them or only the ones that ConfigMgr does not manage.
- [Convert From ConfigMgr](docs/core/convert-from-configmgr.md): turns the deployment types of a ConfigMgr application into Intune Win32 apps.
- [CVE lookup](docs/core/cve-lookup.md): looks up the CVEs that an update fixes.
- [Script Signing](docs/core/script-signing.md), [Definitions](docs/core/definitions.md), [Settings](docs/core/settings-page.md) and the [command-line build](docs/core/command-line-build.md).

Tools:

- [Installer Analysis](docs/tools/installer-analysis.md): reads an installer on this computer without starting it.
- [Detection Tester](docs/tools/detection-tester.md): writes ConfigMgr detection clauses and tests them on this computer.
- [Deployment Helper](docs/tools/deployment-helper.md) and [deployment rings](docs/tools/deployment-rings.md): create a deployment, or a series of deployments, after a plan that you confirm.
- [Pivots and Scripts](docs/tools/pivots-and-scripts.md): runs a CMPivot query or an approved script on client devices.
- [Collection and Compliance](docs/tools/collection-and-compliance.md): shows and changes device collections, query rules, configuration items and baselines.
- [Maintenance Windows](docs/tools/maintenance-windows.md): shows, creates, edits and removes the maintenance windows of device collections.
- [DP Content Manager](docs/tools/dp-content-manager.md): shows which content is on which distribution point and repairs it.
- [Site Hygiene](docs/tools/site-hygiene.md) and [live views](docs/tools/site-hygiene-live.md): scan a site for clutter and drift, and fix a finding after a plan.

Every tool that changes a site shows a plan first. Nothing changes until you read the plan and confirm it.

## Validation

ConfigMgr packaging and deployment, WSUS publishing with a client update, and signed builds on a client that enforces AllSigned are validated on a lab site with client computers. Intune publishing is tested against simulated Graph responses only. [Deployment behavior](docs/deployment-behavior.md) lists the outcomes and the limits.

## Build from source

Prerequisites: the .NET 10 SDK. NSIS (`makensis`) is necessary only for the installer.

```powershell
dotnet test tests\ApplicationPackagerEngine.Tests\ApplicationPackagerEngine.Tests.csproj -c Release
tools\build-release.ps1
```

`tools\build-release.ps1` publishes framework-dependent single-file win-x64 builds of the window and of the command-line build. The .NET Windows Desktop Runtime is not shipped. The minimum version is `DesktopRuntimeMinimum` in `src/DesktopRuntime.props`. It compiles the installer when NSIS is installed. It writes `AppPackagerDesktop-Setup-<version>.exe`, `AppPackagerDesktop-<version>.zip` and `checksums.txt` into `publish\`.

| Project | Content |
|---|---|
| `src\ApplicationPackagerUI` | The window (WPF, WPF-UI, CommunityToolkit.Mvvm) |
| `src\ApplicationPackagerBuild` | The command-line build; it uses the same services as the window |
| `src\ApplicationPackagerEngine` | Scrapers, staging, the ConfigMgr, Intune and WSUS targets, Workbench, installer analysis, signing, One Click, and the definitions |
| `tests\ApplicationPackagerEngine.Tests` | The tests |

The Release workflow makes a release. [RELEASING.md](RELEASING.md) gives the procedure and the version format.

App Packager Desktop is the C# counterpart of [app-packager](https://github.com/jasonulbright/app-packager), the PowerShell packager. The two products are MIT licensed.

## Support

Open an issue in the [GitHub repository](https://github.com/jasonulbright/app-packager-desktop/issues) for a defect or a question. Include the version from **Settings**, **About** and the lines from the log. The release notes are in [CHANGELOG.md](CHANGELOG.md).

## Security

Do not open a public issue for a vulnerability. [SECURITY.md](SECURITY.md) shows how to report it.

## Third-party notices

The release contains third-party components. [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) lists them. The license texts are in the `licenses` folder.

## License

MIT. See [LICENSE](LICENSE).
