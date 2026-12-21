# vscode-tabs

## Commits

- Commit messages follow the `commit` skill (Conventional Commits).
- Scopes (omit the scope when a change spans many areas):
  - `extension`: the VS Code extension in `extension/`.
  - `helper`: the Windows helper in `src/VsCodeTabs`.
- `.githooks/pre-commit` formats the staged C#, project and XAML files with CSharpier and lints the staged extension TypeScript with Oxlint, applying their fixes, but only checks files that also have unstaged changes. CI runs the same checks. Enable the hook once per clone with `git config core.hooksPath .githooks`, and run `npm ci` in `extension/`.

## Releases

- Releases follow the `release` skill.
- The two publishing lanes and the version guard are described under "Releases" in [CONTRIBUTING.md](CONTRIBUTING.md).
- The version lives in `extension/package.json` and its lock file.
  Set it with `npm version <X.Y.Z> --no-git-tag-version` in `extension/`.
  The csproj stamps the exe's FileVersion from that file, and a newly started exe compares it with the running one to hand over.
- Stable releases use even minors only, because odd minors belong to the pre-release lane.
  After `0.2.x` the next feature release is `0.4.0`, never `0.3.0`, and patches within an even minor are unrestricted.
- Every release adds a `## [X.Y.Z] - YYYY-MM-DD` section at the top of `extension/CHANGELOG.md`, plus its `[X.Y.Z]:` link to the GitHub release at the bottom.
  The Marketplace shows this file, and `release.yml` fails a tag without the section.
- Before tagging, `dotnet build src/VsCodeTabs -c Release` must finish without warnings, `npm run lint` and `npm test` in `extension/` must pass, and `npm ci && npm run package` there must build the `.vsix`.
  Delete that `.vsix` afterwards.
  Packaging publishes the helper with Native AOT, which works only on Windows.
  On Linux, skip packaging and rely on the Native AOT publish step that `ci.yml` runs before either lane publishes.
- Pushing the tag starts the Release workflow: it runs the checks of `ci.yml`, then its `release` job creates the GitHub release with `vscode-tabs-win32-x64-X.Y.Z.vsix` and publishes that file to the Marketplace.
  Pushing `main` and the tag together also starts a branch run, so `gh run list --workflow=Release` shows two runs.
- Publishing uses Marketplace Trusted Publishing, so the repository holds no token.
  The trust policy names `.github/workflows/release.yml`: renaming that file or moving a publish step elsewhere breaks publishing until the policy is updated.
