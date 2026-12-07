# Keyboard

This page lists the keyboard shortcuts, the dialog keys and the access keys of App Packager Desktop.

## What it does

The page lists every key that the application handles. The application defines no shortcut at window level. The main window has no shortcut.

## When to use it

Use this page to work without the mouse.

## Requirements

None. A shortcut works only in the context that the table names.

## Shortcuts

| Key | Context | Effect |
|---|---|---|
| Ctrl+A | **App Packager** page | Selects every row that the grid shows, or clears them when all are selected. A selected row that the view hides stays selected. In a text box, Ctrl+A selects the text. |
| Tab, Ctrl+Tab | Grid of the **App Packager** page | Leaves the grid for the detail pane, or for the buttons under the grid when the pane is closed. With Shift, goes back to the filter row. The arrow keys move between the cells. |
| F5 | **App Packager** page, while the keyboard focus is on the page | Reloads the application list. |
| Esc | **App Packager** page, while an operation runs | Cancels the operation. |
| Left, Right | The line between the grid and the detail pane on the **App Packager** page, when it has focus | Changes the width of the detail pane. The width is saved. |
| Ctrl+E | **App Packager** page | Exports the shown rows to a CSV file. The save dialog is titled **Export the App Packager grid to CSV**. The file name starts as `AppPackager-Export-yyyyMMdd.csv`. |
| Alt+Up, Alt+Down | A focused sidebar entry | Moves the entry one place among the shown entries of its group. |
| Esc | During a sidebar drag | Cancels the drag. |
| Ctrl+F | **Workbench** window | Shows the Find box. |
| Enter | Find box of the **Workbench** | Finds the next match. |
| Ctrl+Tab, Ctrl+Shift+Tab | Script editor of **Detection Tester** | Leaves the editor. The hint text is "Ctrl+Tab, or Ctrl+Shift+Tab, leaves the editor." |
| Tab, Shift+Tab | Editors of **Pivots and Scripts**, with the text not changed in this visit | Leaves the editor. |
| Tab | Editors of **Pivots and Scripts**, after a change of the text | Types a tab. |
| Ctrl+Tab, Ctrl+Shift+Tab | Editors of **Pivots and Scripts** | Leaves the editor. |
| Esc, then Tab or Shift+Tab | Editors of **Pivots and Scripts** | Leaves the editor. |
| Ctrl+Space | Editors of **Pivots and Scripts** | Shows the starter list at the caret. |
| Enter | **Collection ID** box on the **Collections** tab | Runs **Open by ID**. |
| Enter | Path box of **Installer Analysis** | Analyzes the typed path. |
| Space | Grid of the **Discover unmanaged software** window | Toggles the selected state of the selected row. |
| Space | Pairs grid of the DP Content Manager pair picker; objects grid of the Site Hygiene findings picker | Toggles the selected state of the selected row. |
| Left, Up, Right, Down, Home, End | Trends chart of **Site Hygiene**, when it has focus | Moves the selected point. |

The **Relationships** tab of **Site Hygiene** has a tree. The tree works from the keyboard with the standard tree keys.

## Dialog keys

In a dialog, Enter selects the default button and Esc selects the cancel button.

| Window | Enter | Esc |
|---|---|---|
| **Review publish** | **Publish N applications** | **Back** |
| **Publish results** | **Done** | **Done** |
| **One Click run history** | **Open report** | **Close** |
| **Discover unmanaged software** | **Enable selected** | **Not now** |
| Catalog deploy dialog of **Collection and Compliance** | **Show plan** | **Cancel** |
| Collection editor of **Collection and Compliance** | **Show plan** | **Cancel** |
| Parameters and comment dialogs of **Pivots and Scripts** | **OK** | **Cancel** |
| **Certificate Password** | **OK** | **Cancel** |
| **Remove deployment** | **Cancel** | **Cancel** |
| Import dialog of **Site Hygiene** | **Cancel** | **Cancel** |
| **WSUS Updates**, **Catalog Import** | No default button | Closes the window. |

The change plan window, the collection picker, the template editors, the pair picker, the findings picker, the maintenance window editor, the ring plan editor and the text prompt have a cancel button only. Esc selects it.

## Access keys

An access key is a letter that is underlined in a label. Press Alt and the letter.

| Window | Keys |
|---|---|
| Change plan window | **Undo** Alt+U, **Close without waiting** Alt+W, **Cancel** Alt+C, **Close** Alt+L |
| **Discover unmanaged software** | **Enable selected** Alt+E, **Enable all** Alt+A, **Not now** Alt+N, **Don't ask again for selected** Alt+D |
| **Remove deployment** | **Remove deployment** Alt+R, **Cancel** Alt+C |
| Pair picker, findings picker, Site Hygiene import dialog, comment dialog and parameters dialog | **Cancel** Alt+C |

## Limits

- The list comes from the code. The application does not list shortcuts in a help window.
- Tools have more keyboard rules in their own pages. Maintenance Windows can create a window with the keyboard only.

## Troubleshooting

| Problem | Cause | Fix |
|---|---|---|
| Esc does nothing on the **App Packager** page. | No operation runs. | Esc cancels only a running operation. |
| Alt+Up and Alt+Down do not move an entry. | The sidebar entry has no focus, or the entry is **App Packager** or **Settings**, which cannot move. The entry is already first or last in its group. | Focus the entry. An entry moves only inside its group. |
