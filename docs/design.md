# Design decisions

## Separate native helper

VS Code's extension API does not expose Win32 window handles, title bar
rendering, or taskbar state, and each window runs its own extension host. A
single native process (`vscode-tabs.exe`, guarded by the `Local\vscode-tabs`
mutex) watches all top-level `Chrome_WidgetWin_1` windows owned by `Code.exe`
through `SetWinEventHook`, attaches a borderless layered child `TabStrip` to the
active window with `SetParent`, and exits after 10 seconds with no tracked
windows.
A group only holds windows of one `Code.exe`, so a user install, a system install and a portable copy each get their own groups.

## Native AOT instead of WinForms

The helper does without WinForms and GDI+ and is published with Native AOT instead.
WinForms and GDI+ cannot be trimmed, and a self-contained WinForms executable carried them and the .NET runtime, which made the package about 47 MB.
The helper ships inside the `.vsix`, so every extension update downloads it again.

Its windows are plain Win32 windows with their own window procedure, and they draw with Direct2D and DirectWrite.
The bindings for Win32, Direct2D, DirectWrite and WIC come from CsWin32, which generates them at build time with no runtime marshalling.
Vortice was the obvious Direct2D wrapper, but its SharpGen runtime raises trim warnings under Native AOT.

The windows keep the behaviour WinForms gave them, because the rest of the helper relies on it.
A strip whose VS Code window closes loses its handle and gets a new one the next time it is used.
Every window procedure and Win32 callback catches exceptions and ends in the same exit that restores the parked windows.

## No tabs until the settings are in place

The helper leaves an installation's windows alone until the four required settings are in place.
With the command center on, VS Code opens the Command Palette on top of the title bar, where the tab strip would cover its input box.

Each extension host reads the user settings and sends `ready 1` or `ready 0` over its open connection, so that one workspace's setting does not affect every window.
Profiles of one installation can have different settings, so the installation has tabs as long as one of its windows reports `ready 1`.

The helper saves the result in `state.json`, so after a restart the tabs appear before the extension hosts have connected.
A `state.json` without that list comes from a version that gave every installation tabs, so every installation in it keeps them until its windows report otherwise.

"Apply" turns off the command center first and then makes the menu bar compact.
VS Code moves the Command Palette below the title bar only at its next full layout, and removing the menu bar from the title bar causes one, whatever the size or state of the window.
If the menu bar is already compact, "Apply" first brings it back for a second, long enough for the other windows to read both changes from the settings file.

## Closing a window closes its group

When a group's active window hides without the tab strip having closed it (the title bar X, `Alt+F4`, `Ctrl+Shift+W` or File > Close Window), the helper posts `WM_CLOSE` to every other tab in the group.
It reacts to the hide and not to the extension's `deactivate()`, which also runs when a window reloads.
The window closes with the normal Windows animation.
On hide, Windows gives focus to a parked window, and the closed window's destruction would normally bring its neighbour forward, so for the next 15 seconds the group neither follows focus to parked tabs nor replaces the closed tab.
A save prompt from one of the closing windows ends that period, and its window comes back with the dialog.
A tab still open after 15 seconds is brought back as the group's active window.

## Parking inactive windows off-screen and off the taskbar

Each `TabGroup` keeps only its active window at the group's bounds. Inactive
tabs receive `WS_EX_TOOLWINDOW`, are removed from the taskbar through
`ITaskbarList.DeleteTab`, and are parked 1000 pixels below the virtual screen at
`HWND_BOTTOM`. DWM window transitions (`DWMWA_TRANSITIONS_FORCEDISABLED`) are
disabled briefly during switches, opens, and closes so windows swap in place
instead of animating from off-screen.

## The strip sets its own cursor

The strip handles `WM_SETCURSOR` itself, because if it passes the message on, a VS Code window that has not drawn its page yet sets no cursor at all.

## Named pipe per user

The extension and helper communicate over `\\.\pipe\vscode-tabs-<username>` (`PipeOptions.CurrentUserOnly`).
Most commands are one newline-terminated line per connection: `next`, `previous`, `theme`, or `handover`.
Keeping these connectionless lets any VS Code window reach the helper without maintaining sockets.
If connecting fails, `Ctrl+Tab` and `Ctrl+Shift+Tab` fall back to VS Code's built-in recent editor switcher.

The helper also needs to ask an extension host to act, so each extension host keeps one connection open, which it starts with `listen`.
Over it, the host also reports its folder, title format, theme, whether closing would prompt, and whether the required settings are in place.
The `+` button sends `new-window <id> <folder>` to every listener.
The extension host whose first workspace folder or workspace file matches `<folder>` (or, for a window without a local folder, the focused one) replies `accepted <id>` and runs `workbench.action.newWindow`, so the new window opens in the same VS Code instance and profile as the group.
A window that has only just opened often has no folder and no connected extension host yet, so nobody owns the request.
If no listener accepts within 250 ms, the helper sends `new-window-any <id>` to exactly one listener whose extension host runs from the group's `Code.exe` (taken from the pipe client's process), and that host accepts unconditionally.
The new window then opens in that host's profile, which matches the group unless its windows use different profiles.
If still no listener accepts within a second of the click, the helper starts the active window's `Code.exe --new-window` instead.

## Handing over to a newer executable on update

When the extension updates while an older `vscode-tabs.exe` is still running,
the new process compares file versions (injected from `extension/package.json`
at build time). If its own version is newer, it sends `handover` over the pipe
and waits up to 5 seconds for the mutex. The older helper exits via `Release()`
instead of `Dispose()`, leaving stashed windows parked so the new instance
adopts them on startup instead of scattering every grouped window across the
desktop.

## Sampling the title bar colour

`TitleBarProbe` captures the active window with `PrintWindow`, finds the modal
title bar background pixel, and measures the height and left/right insets
occupied by VS Code's own controls. `Palette` derives dark or light tab shades
from that colour, and `TabGroup.FollowFocus` polls a pixel beside the strip
after focus changes so the bar switches between focused and unfocused colours
once VS Code repaints.
