# Changelog

All notable changes to the Window Tabs extension are documented here.
The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and the project uses [semantic versioning](https://semver.org/spec/v2.0.0.html).

## [0.22.1] - 2026-12-24

### Changed
- Updated the extension description, search keywords, and README wording for the Marketplace listing.

## [0.22.0] - 2026-12-19

### Fixed
- A new VS Code window no longer shows up at its own size or with the Windows open animation before it joins as a tab, whatever opened it.
- The tab bar stays responsive and its animations run smoothly while VS Code opens new windows.
- The mouse pointer no longer disappears over the tab bar of a newly opened tab.
- The tab bar no longer shows up at the wrong size after several tabs were opened in a row.
- A click on the `+` button or a tab no longer goes to VS Code while tabs are sliding into place.
- After an update, the new version takes over the tab bar even when VS Code has already removed the previous version's files.
- Uninstalling the extension removes the tab bar right away, and disabling it removes the tab bar within 15 seconds, instead of only once VS Code closes.

## [0.20.0] - 2026-12-16

### Added
- "Window Tabs: Apply Settings" in the Command Palette applies the settings the tabs need, for example after you dismissed the question on first start.

### Changed
- Your windows stay as they are until the settings Window Tabs needs are in place. On first start the extension asks whether to show your windows as tabs, and they appear as soon as you choose "Apply".
- If you chose "Don't Ask Again" and used the tabs without those settings, the tabs are gone after this update. Run "Window Tabs: Apply Settings" to get them back.
- Changing one of those settings back removes the tabs and returns every window to the desktop.

### Fixed
- The tabs no longer cover the Command Palette's input box, neither before nor right after you apply the settings.
- Moving a local HTML page from VS Code's built-in browser into a new window no longer turns that window into a tab.

## [0.18.0] - 2026-12-15

### Changed
- Window Tabs now needs VS Code 1.123 or later. On an older VS Code, the extension stays on 0.16.0.
- The extension includes the licence notice of the Fluent UI icons it uses.

## [0.16.0] - 2026-12-11

### Changed
- The active tab takes its background and text colour from the theme, like VS Code's own tabs. High-contrast themes keep their outline around it.
- A hovered tab takes the theme's hover text colour.
- The + button takes its icon and hover colours from the theme, like the buttons in VS Code's toolbars.

### Fixed
- After you pick another colour theme, the tabs and the hover card switch to its colours.
- While you arrow through themes in the theme picker, the tabs follow the theme on screen instead of the one still saved in your settings.
- Tab labels stay readable when the window loses focus. Inactive tabs take the colour of VS Code's inactive panel tabs, and the folder path next to a name is a slightly faded version of the name's colour.

## [0.14.0] - 2026-12-07

### Added
- Tabs follow VS Code's zoom. Zooming a window in or out scales its tabs with it within about half a second, and every layout button at the right end of the title bar stays visible.
- The gap between tabs follows VS Code's panel spacing (`panels.spacing` in `workbench.sizeCustomizations`) and closes up in compact density.

### Changed
- Each window takes its hover colours and spacing from its own workspace, so windows with different themes or workspace settings no longer share one look.
- The tab bar remembers the last theme details it received, so right after VS Code starts the first tabs already have the right hover colour and spacing.
- The hover card turns opaque in the same cases as VS Code's own hovers, such as high-contrast themes and reduced transparency. With `workbench.reduceTransparency` set to `auto`, it also follows the Windows transparency effects setting.
- The saved tab order moved to a new file, so the order of your tabs starts fresh once after this update.

### Fixed
- Moving an editor into a new window no longer turns that window into a tab.
- A tab dragged out into its own window shows your theme's colours from the first frame instead of a dark bar.
- Switching between windows with different zoom levels sizes the tab bar right away instead of after a moment.
- On a window that is not maximized, the tabs sit centred between the top edge and the bottom of the title bar.
- One click on + opens exactly one window, even when VS Code answers slowly.
- A VS Code window that stops responding no longer freezes the tab bar.
- With `window.dialogStyle` set to `custom`, the save prompt of a window you close is visible right away, both when you close its tab and when you close the whole group.
- Dropping a dragged tab where another app covers a group's tab bar opens the tab as its own window instead of moving it into the hidden group.
- Folder names that contain " - " and a custom `window.titleSeparator` no longer break tab labels or the saved tab order. Folders on network shares (UNC paths) are recognised too.
- A tab order file held open by another program, such as a virus scanner, no longer shuts the tab bar down.
- The tab bar keeps working after an error in its connection to VS Code. Before, `Ctrl+Tab` and the + button could stop working for good.
- After a long session, windows of other apps are no longer mistaken for VS Code windows when Windows reuses a process ID.
- An update no longer leaves inactive tabs hidden off screen when the previous version is slow to hand over.
- When the helper cannot start, VS Code shows a warning with the reason instead of an error in the extension host.

### Security
- `vscodeTabs.executable` is only read from user settings. A value in a workspace's or folder's settings is ignored, so opening a repository can no longer choose which program the extension starts.

## [0.12.0] - 2026-12-02

### Changed
- Hovering a tab highlights it with the colour VS Code uses for a hovered panel tab in the current theme, including your color customizations.
- The tab tooltip is replaced by a hover card that looks like VS Code's own hovers. It shows the window's folder path and follows the `workbench.hover.delay` setting.

## [0.10.0] - 2026-12-02

### Changed
- The active tab looks like VS Code's active panel tab: a thin outline and no fill.
- Tab labels use the same text rendering as VS Code, so they no longer look lighter than the rest of the window.
- A new tab grows into the bar and shimmers while its window loads. With Windows animation effects turned off, a loading tab is shown dimmed and still.

### Fixed
- Clicking + several times in a row opens each window quickly and gives each its own loading tab. The second window used to take more than a second.
- The tab bar no longer stutters while new tabs load.

## [0.8.1] - 2026-11-30

### Changed
- Renamed to Window Tabs. The extension ID and its settings are unchanged, so existing installs update in place.

## [0.8.0] - 2026-11-27

### Changed
- Closing a window with its X, `Alt+F4`, `Ctrl+Shift+W` or File > Close Window closes all tabs in its group, like closing a browser window. The tab's own close button still closes a single tab.
- Windows of different VS Code installations, such as a user install and a portable copy, go into separate groups.
- The + button asks VS Code itself to open the new window, so it opens in the same VS Code installation and profile as the group, including portable copies and other profiles.

### Fixed
- A tab dragged out of a group could land behind the group's window instead of in front of it.

## [0.6.1] - 2026-11-27

### Fixed
- After closing a VS Code window, its tab bar could stay behind as an empty bar at the top of the screen.

## [0.6.0] - 2026-11-27

### Changed
- Tabs follow VS Code's current tab look: rounded tabs, a thin outline around the active tab, faint dividers between the other tabs and a lighter + button.
- Tab colours come from your colour theme, read from the window itself, so the strip matches dark, light and tinted themes without any setting.
- The first tab sits right after the VS Code icon, at the same distance the icon keeps from the window edge.

### Fixed
- After switching colour theme, switching tabs no longer shows the previous theme's colours for a moment.

## [0.4.0] - 2026-11-27

### Added
- Opening a tab with the + button shows the new tab right away and fades it in and out until VS Code has loaded the window. The current tab stays on screen in the meantime, instead of an empty grey window.

### Fixed
- The tab strip no longer covers VS Code's layout buttons at the right end of the title bar.
- Closing a tab switches to the tab next to it instead of one Windows picks, and no longer shows the desktop for a moment.
- A closed tab leaves the strip immediately instead of after VS Code has finished shutting the window down.
- When VS Code asks whether to save changes in a tab you are closing, the tab comes back with the dialog centred on it.

## [0.2.0] - 2026-11-26

### Added
- Pre-release channel. Every change pushed to `main` now publishes a pre-release build to the Marketplace. Select "Switch to Pre-Release Version" on the extension's page in VS Code to opt in, and "Switch to Release Version" to go back to stable builds. Stable releases sit on even minor versions (starting with 0.2.0) and pre-releases use the odd minor above them.

### Changed
- Shortened the Marketplace page to what the extension does and how to use it, with the license at the bottom.

## [0.1.2] - 2026-11-26

### Changed
- Shorter Marketplace page: what the extension does, how to install it and what to do first. Usage details, settings and limitations moved to the repository's docs.

## [0.1.1] - 2026-11-26

### Changed
- Rewrote the Marketplace page: getting started, features, the settings the extension asks for, and known limitations.

## [0.1.0] - 2026-11-25

First Marketplace release.

### Added
- VS Code windows on Windows are grouped into tabs drawn in the title bar. Inactive windows in a group leave the taskbar and come back when their tab is selected.
- Ctrl+Tab and Ctrl+Shift+Tab switch between window tabs, also from the integrated terminal. Holding the key down switches once per repeat burst instead of once per key event.
- Tabs can be reordered, dragged out into a window of their own, or dropped onto another window's tab bar. Tab order is kept across sessions.
- The tab bar takes its colours from the title bar of the current theme and follows focus changes as VS Code repaints.
- On first start the extension offers to set the four VS Code settings the tab bar needs.
- The helper is bundled as a self-contained exe. When the extension updates, the newer exe takes over from the running one without restoring the grouped windows.

[0.22.1]: https://github.com/kevinboss/vscode-tabs/releases/tag/v0.22.1
[0.22.0]: https://github.com/kevinboss/vscode-tabs/releases/tag/v0.22.0
[0.20.0]: https://github.com/kevinboss/vscode-tabs/releases/tag/v0.20.0
[0.18.0]: https://github.com/kevinboss/vscode-tabs/releases/tag/v0.18.0
[0.16.0]: https://github.com/kevinboss/vscode-tabs/releases/tag/v0.16.0
[0.14.0]: https://github.com/kevinboss/vscode-tabs/releases/tag/v0.14.0
[0.12.0]: https://github.com/kevinboss/vscode-tabs/releases/tag/v0.12.0
[0.10.0]: https://github.com/kevinboss/vscode-tabs/releases/tag/v0.10.0
[0.8.1]: https://github.com/kevinboss/vscode-tabs/releases/tag/v0.8.1
[0.8.0]: https://github.com/kevinboss/vscode-tabs/releases/tag/v0.8.0
[0.6.1]: https://github.com/kevinboss/vscode-tabs/releases/tag/v0.6.1
[0.6.0]: https://github.com/kevinboss/vscode-tabs/releases/tag/v0.6.0
[0.4.0]: https://github.com/kevinboss/vscode-tabs/releases/tag/v0.4.0
[0.2.0]: https://github.com/kevinboss/vscode-tabs/releases/tag/v0.2.0
[0.1.2]: https://github.com/kevinboss/vscode-tabs/releases/tag/v0.1.2
[0.1.1]: https://github.com/kevinboss/vscode-tabs/releases/tag/v0.1.1
[0.1.0]: https://github.com/kevinboss/vscode-tabs/releases/tag/v0.1.0
