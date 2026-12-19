# App Packager Desktop documentation

App Packager Desktop packages third-party Windows applications and publishes them to ConfigMgr, Intune and WSUS. This page links every page of the documentation.

## Start

- [Getting started](getting-started.md): install, the setup checklist, the Setup window, connect to a site, package one application.

## Core

The core is the packaging function of the application.

- [App Packager page](core/packages.md): the context strip, the action row, the filter row, the grid, the menus, the detail pane and the keyboard.
- [App Packager grid](core/packages-grid.md): the columns, the status values, the context menu and the keyboard in detail.
- [Stage and publish](core/stage-and-publish.md): Stage, Review Publish with its review and results, and the targets.
- [Publish to ConfigMgr](core/publish-to-configmgr.md): the steps, the content layout and the refusals.
- [Publish to Intune](core/publish-to-intune.md): the steps, the targets and the outcomes.
- [Catalog](core/applications.md): the window that shows or hides applications in the App Packager grid.
- [Add From Web](core/add-app.md): the seven-step wizard that writes a new definition, with Test Scrape, an installer analysis and the result panel.
- [Add From File](core/add-from-file.md): analyze an installer file, review the proposed values and their evidence, and save a definition.
- [Import vendor definitions](core/import-vendor-definitions.md): fetch a feed of a vendor from an HTTPS address, read the preview, and import after the confirmation.
- [Definitions](core/definitions.md): shipped and user definitions, scrapers and detection types.
- [Workbench](core/workbench.md): sections, profiles, bundles and builds.
- [Bring your own installer](core/bring-your-own-installer.md): existing bring-your-own applications, installer revisions and the Installer drop dialog.
- [Script Signing](core/script-signing.md): sign and require signatures for generated scripts.
- [WSUS publishing](core/wsus-publishing.md): the server setup, the certificate trust, a publish to WSUS, a repeat publish and the refusal codes.
- [WSUS Updates and Catalog Import](core/wsus-updates.md): the update list, approval with a deadline, expiry, removal, clean up, the CSV export and the catalog import.
- [One Click](core/one-click.md): settings, the plan window, the run, the run history and the report.
- [Discover Unmanaged Software](core/discover-unmanaged-software.md): the prompt, the matching and the SQL access.
- [Convert From ConfigMgr](core/convert-from-configmgr.md): turn a ConfigMgr application into Intune Win32 apps, with a preview, a content copy, a build and a publish.
- [CVE lookup](core/cve-lookup.md): Check CVEs, the CVE window, CVE Report and the NVD key.
- [Command-line build](core/command-line-build.md): `AppPackagerBuild`, the CVE report run and the exit codes.
- [Settings page](core/settings-page.md): every section of the Settings page.
- [Sites](core/sites.md): the footer site switcher, adding a site, importing settings from another site, and what is kept per site.
- [Updates](core/updates.md): the update check, the download checks and Install and close.
- [Deployment behavior](deployment-behavior.md): the test deployment after Package and the Intune outcomes.

## Tools

The tools are the eight entries of the TOOLS group of the sidebar. A tool with many tabs has more than one page below.

- [Detection Tester](tools/detection-tester.md)
- [Maintenance Windows](tools/maintenance-windows.md)
- [Collection and Compliance](tools/collection-and-compliance.md)
- [Collections: queries and templates](tools/collections-queries.md)
- [Compliance](tools/compliance.md)
- [Compliance: editor and auditing](tools/compliance-editor-auditing.md): the Editor and Auditing tabs.
- [Installer Analysis](tools/installer-analysis.md)
- [Deployment Helper](tools/deployment-helper.md)
- [Deployment Helper: History and Options](tools/deployment-helper-history-options.md): the History and Options tabs.
- [Deployment rings](tools/deployment-rings.md)
- [Deployment rings: plans](tools/deployment-ring-plans.md): ring plans and the plan editor.
- [DP Content Manager](tools/dp-content-manager.md)
- [Pivots and Scripts](tools/pivots-and-scripts.md)
- [Pivots and Scripts: site scripts](tools/pivots-site-scripts.md)
- [Site Hygiene](tools/site-hygiene.md)
- [Site Hygiene: live views](tools/site-hygiene-live.md)

## Reference

- [Settings](reference/settings.md): every setting with its default and where it is stored.
- [Permissions](reference/permissions.md): the rights that each page needs.
- [Network](reference/network.md): every outbound call.
- [Data folders](reference/data-folders.md): every folder and file that the application writes.
- [Error messages](reference/error-messages.md): message, cause and fix.
- [Keyboard](reference/keyboard.md): shortcuts, dialog keys and access keys.
- [Glossary](reference/glossary.md): the terms of the application.
- [Definition format](reference/definition-format.md): every field of a definition.
- [Definition format: sections](reference/definition-format-sections.md): the nested sections of a definition.
- [Site Hygiene checks](reference/site-hygiene-checks.md): the checks and the scan areas.
- [Shipped content](reference/shipped-content.md): the templates, plans, catalog entries and library files that ship with the application.
- [Payload verification](reference/payload-verification.md): which definitions check the file that they download, and how.
- [Tests and lab checks](reference/tests-and-lab-checks.md): the tests for the release, trust and update paths, and the checks done on lab VMs.

## External references

- [External references](external-references.md): Microsoft Learn pages and other official sources for each feature.

## Troubleshooting

- [Troubleshooting](troubleshooting.md): the most common messages with cause and fix.
