# Demo recordings

`record.ps1` plays the six demos from the README with real mouse and keyboard input and records each one as an MP4 and a GIF.
It runs on Windows only, and the Demos workflow (`.github/workflows/demos.yml`) runs it on `windows-latest`.

The demos are grouping, switching, new-close, reorder, drag and theme.
The script opens three windows of an `acme` workspace (`storefront`, `docs` and `infra`) once at setup, and the `grouping` demo opens a fourth (`billing-api`) that stays open for the rest.

## Recording in CI

1. Push to `feat/native-aot`, or change the branch in the workflow's `on.push.branches`.
2. The `package` job runs the unit tests and builds the branch's `.vsix`.
3. The two `record` jobs install the v0.20.0 release and the branch build into a portable VS Code each, and record the demos on a 1920x1080 desktop.
4. Download the `demos-release` and `demos-branch` artifacts from the run and compare them.

Each artifact holds the recordings, a screenshot after every demo, and `log.txt` with the VS Code version, the runner image and the bounds of every VS Code window and tab strip.

## Recording on your own machine

Run it from PowerShell 7 with [ffmpeg](https://ffmpeg.org/) on the `PATH`:

```powershell
./tools/demos/record.ps1 -Vsix path\to\vscode-tabs-win32-x64-X.Y.Z.vsix -Out demos
```

`-Scenarios grouping, theme` records only some demos.
The script installs a portable VS Code into the temp folder, so it does not touch your own installation, but it moves the mouse and types into the windows it opens.
The workflow also passes `-CleanDesktop`, which minimises every other window and replaces the wallpaper with a plain colour.
Leave it out on your own machine.
