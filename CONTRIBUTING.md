# Contributing

## Prerequisites

Install the [.NET 11 SDK](https://dotnet.microsoft.com/download) and [Node.js](https://nodejs.org/) with npm.
`global.json` pins the .NET SDK version.
The helper is published with Native AOT, which needs Windows and the
[Visual Studio](https://visualstudio.microsoft.com/downloads/) "Desktop development with C++" workload.
`dotnet build` also works on Linux, because `VsCodeTabs.csproj` sets `EnableWindowsTargeting`, but packaging the extension does not.

## Building and testing

### Building and packaging

Install packaging dependencies and build `extension/bin/vscode-tabs.exe`:

```sh
cd extension
npm install
npm run vscode:prepublish
```

`vscode:prepublish` compiles the extension's TypeScript from `src/` into `out/`
with `tsc`, then runs `dotnet publish ../src/VsCodeTabs`, which compiles the helper
with Native AOT into one native `win-x64` executable whose file version comes
from `extension/package.json`.

Package the `win32-x64` `.vsix` (which runs `vscode:prepublish` first):

```sh
npm run package
```

### Testing and debugging

Lint and test the extension on any platform:

```sh
cd extension
npm run lint
npm test
```

`npm run lint` runs Oxlint with type-aware rules: typescript-eslint's
strict-type-checked and stylistic-type-checked sets, and the bans on `let` and
`delete` from `lint/house-rules.mjs`.

`npm test` compiles and runs the `node:test` suites next to the sources
(`src/**/*.test.ts`). They cover the pipe protocol and connection, the theme
colours and layout values, the JSONC parser and the required settings, and need
no VS Code.

Run the helper's unit tests on Windows:

```sh
dotnet test --project tests/VsCodeTabs.Tests
```

They cover the title parser, theme hints, the saved state, process lookup and
the title bar probe. The probe tests run against captured title bars in
`tests/VsCodeTabs.Tests/Fixtures`. `global.json` switches `dotnet test` to
Microsoft.Testing.Platform, which xUnit v3 needs since the .NET 10 SDK.

To test a custom build of the helper without repackaging, point the
`vscodeTabs.executable` setting at your compiled `vscode-tabs.exe`.
Publish it with `dotnet publish`, which also puts `vscode-tabs-hook.dll` next to
it. Without that library, new windows show up at their own size before they join a group.

Window handling cannot be unit tested, so check changes to it by hand. Use a
portable VS Code (the zip with a `data` folder) with two or three folders open:
its windows form their own group, so a failed step never touches your own
windows.

- Start with a fresh `data` folder and open the Command Palette in two windows.
  Neither window has tabs, and the palette is fully visible. Choose "Apply": both
  windows become tabs, and the palette opens below them in each. Repeat with
  maximized windows, and with `window.menuBarVisibility` already set to
  `compact`.
- Turn `window.commandCenter` back on. The tabs go away and both windows are
  back on the desktop and the taskbar. "Window Tabs: Apply Settings" brings the
  tabs back.
- Switch tabs with `Ctrl+Tab` and by clicking. The strip stays in place and
  the incoming window's title never flashes through.
- Click `+` once. Exactly one new window opens and joins as a tab. It never
  shows up at its own size or with the Windows open animation, and the tab
  strip stays in place. Repeat with `Ctrl+Shift+N` and File > New Window.
- Click `+` five times in quick succession. The new tabs grow smoothly, the
  strip answers hovering meanwhile, and the mouse pointer stays visible over it.
- Drag a tab out of the strip. It floats as its own window with the right
  colours from the first frame. Drop it on a visible strip: it joins. Drop it
  where another app covers a strip: it floats instead.
- Run "Move Editor into New Window". The floated editor stays a separate
  window and does not become a tab. Repeat it with a local HTML file open in
  the built-in browser, whose window title contains a second path.
- Zoom one window in (`Ctrl+=`) and back (`Ctrl+0`). Within about a second the
  tabs scale with it, every layout button stays visible, and VS Code's own
  window title stays hidden.
- Give one folder its own `workbench.sizeCustomizations` `panels.spacing`. The
  gap between tabs changes when its window is active.
- Compare a maximized and a restored window. The space above and below the
  tabs is the same in both.
- Set `window.dialogStyle` to `custom` and `files.hotExit` to `off`, then close
  a tab with unsaved changes from the strip, and close a group whose other tab
  has unsaved changes. The save prompt is visible right away in both cases.

Tab order (up to 100 entries) and the last theme hints of each VS Code
installation are saved in `%LOCALAPPDATA%\vscode-tabs\state.json`. Unhandled
exceptions are logged to `%LOCALAPPDATA%\vscode-tabs\error.log` before the
helper restores all stashed windows and exits.

## Repository layout

- `extension/`: the VS Code extension.
  `src/extension.ts` wires together `pipe/`, `window/`, `theme/`, `settings/` and `helper.ts`.
  `pipe/` holds the protocol and connections to the helper, and `helper.ts` starts the helper.
  Only the modules that call VS Code import `vscode`.
- `src/VsCodeTabs/`: the Windows helper (.NET 11, Native AOT) that groups VS Code windows into tabs and draws the tab strip.
  [docs/design.md](docs/design.md) explains its design decisions.
- `tests/VsCodeTabs.Tests/`: the helper's unit tests, with captured title bars as fixtures.
- `docs/`: [usage](docs/usage.md) and [design decisions](docs/design.md).
- `tools/demos/`: records the demos in the README on a Windows runner ([tools/demos/README.md](tools/demos/README.md)).
- `extension/scripts/publish-version.mts`: the version guard both release lanes run (see [Releases](#releases)).
- `.github/workflows/`: `ci.yml` runs the checks on pull requests, and `release.yml` is the Release workflow (see [Releases](#releases)).

## Releases

The Release workflow (`.github/workflows/release.yml`) starts with the checks in
`ci.yml` that pull requests also run. It then runs either `release` for stable
builds or `pre-release` for commits on `main`. Each job has its own
concurrency group, so publishes within a lane run one at a time and a waiting
pre-release can never cancel a stable release. Both publish to the VS Code
Marketplace with `vsce publish --oidc` via Marketplace Trusted Publishing (OIDC).

Because the Marketplace rejects semver pre-release suffixes, the two lanes are
separated by minor-version parity. Stable releases sit on even minors (such as
`0.2.0` and `0.4.0`), and pre-releases use the odd minor above the current
stable version with the git commit count as the patch number, written as
`<major>.<stable minor + 1>.<commit count>` (for example `0.3.<commit count>`
after `0.2.0`).

To publish a stable release, bump `extension/package.json` to an even minor, add
a matching `## [X.Y.Z]` entry in `extension/CHANGELOG.md`, commit, and push a
`vX.Y.Z` tag. The `release` job runs `extension/scripts/publish-version.mts stable <tag>`,
checks the changelog entry, builds `vscode-tabs.exe` on `windows-latest`,
packages the `win32-x64` `.vsix`, attaches it to a GitHub Release, and publishes
it to the Marketplace.

Every other push to `main` runs the `pre-release` job. It skips tagged commits
and commits that change `version` in `extension/package.json` (release commits).
For all other commits it runs `extension/scripts/publish-version.mts prerelease`, updates
the manifest version in the runner workspace, packages the `win32-x64` `.vsix`
with `vsce package --pre-release`, and publishes it with
`vsce publish --oidc --pre-release`.

Before packaging, `extension/scripts/publish-version.mts` checks the target version and
exits with an error in any of these cases:

- `extension/package.json` has an odd minor version.
- The pushed tag does not match `v<version>` in `extension/package.json`.
- A stable version is behind an existing `v*` tag in git.
- The version is already published on the Marketplace, or is not above the
  highest published version in its `<major>.<minor>.x` lane.
- The Marketplace version list cannot be read via `vsce show --json`.

## Pull requests

Keep each pull request to one topic.
Run the checks from [Building and testing](#building-and-testing) before you open it, since CI runs the same checks on every pull request.
For changes to window handling, also go through the manual checks there on Windows.
Enable the pre-commit hook once per clone with `git config core.hooksPath .githooks`: it formats the staged C# with CSharpier and lints the staged TypeScript with Oxlint.
