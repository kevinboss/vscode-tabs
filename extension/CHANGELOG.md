# Changelog

All notable changes to the Window Tabs extension are documented here. The
format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and the
project uses [semantic versioning](https://semver.org/spec/v2.0.0.html).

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
