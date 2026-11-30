# Notes for agents
Nella chat parla in italiano

## Structure
- `MpbkpuLib/`: logic (jobs in `Jobs/`, file managers in `FileManagers/`, EF Core SQLite database in `BackupFile.cs`,
  jobs and settings of the GUI in `Settings/`, shared with the CLI `runJob`).
- `Mpbkpu/`: CLI (`Arguments.cs`, `Actions/`).
- `MpbkpuGUI/`: Avalonia 12 + AvaloniaSingleWindow GUI (pages in `Pages/`, theme in `App.axaml`, texts in `Assets/i18n/`).
- `Tests/`: NUnit; `Regressions.cs` holds the regression tests of the backup logic.

## Commands
- Build: `dotnet build Mpbkpu.sln` (the `Tests` project does not reference the GUI: after GUI changes build the
  solution, not only the tests)
- Tests (~8 min): `dotnet test Tests/Tests.csproj`
- The `FileManagers` tests are explicit and need `filemanagers-settings.json` with real credentials: do not run them
  (`--filter "FullyQualifiedName~FileManagers"`) without asking.
- CI: `.github/workflows/tests.yml` runs the tests on windows-latest for every push to `main`. The runner can create
  file symbolic links, this PC cannot (no Developer Mode): tests guarded by that run only on CI.
- NUnit 5: `Assert.ThrowsAsync` returns a `Task` and must be awaited, otherwise the test asserts nothing.
- Installer: `Setup\build.bat`, then `%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe Setup\Mpbkpu.iss`.
- Linux: `Setup/publish.sh [runtime]` (default `linux-x64`) publishes to `Setup/publish-linux/<runtime>` and packs
  `Setup/Output/Mpbkpu-<version>-<runtime>.tar.gz`; it also runs from Git Bash on Windows.

## Rules
- JSON serialization uses **Newtonsoft**: to exclude a field use `Newtonsoft.Json.JsonIgnore`, never the
  `System.Text.Json` one. Passwords must never end up in logs, databases or `settings.json`.
- GUI: no compiled bindings and no generated name fields; use `FindControl` and reflection bindings.
- GUI: every new text goes in **both** `it-IT.json` and `en-US.json`; icon-only buttons have `ToolTip.Tip` and
  `AutomationProperties.Name`.
- GUI: options are `ToggleSwitch` (label in `OnContent` and `OffContent`), not `CheckBox`.
- GUI: colors only from the theme dictionaries of `App.axaml`, referenced with `DynamicResource` (light and dark
  theme); use the styles and resources of `App.axaml` (classes `card`, `chip`, `h1`, `h2`, `muted`, `mono`, `hint`,
  `accent`, `danger`, `dangerHover`, `icon`, `nav`, `log`) instead of local colors.
- CRLF line endings (`.gitattributes`).
- Always write comments and documentation in English.
- Do not duplicate code. Reuse common functions and use OOP patterns.
- File managers: uploads from APIs that read a stream go through `Utility/UploadStream`; full paths returned by
  `GetDirectoryContent` must keep the form of the requested path (jobs compute relative paths from them).
  A file written with an unknown size (`OpenFile` with `size` null) is committed only after
  `FileSystemStream.EndOfData()`; closing it without that call cancels the upload.
- Editing from Git Bash: `sed -i` turns CRLF into LF and heredocs mangle backslashes; prefer the Edit tool or Python
  scripts written to a file, then restore CRLF. Git Bash sometimes fails to start (`add_item ... errno 1`): use
  PowerShell then.

## GUI verification
Computer use cannot control the development exe. What works: start `MpbkpuGUI\bin\Debug\net10.0\mpbkpugui.exe`,
capture the window with `PrintWindow` (flag 2) and click the buttons with UI Automation (`InvokePattern` by name or
AutomationId, `TogglePattern` for Expanders, `ScrollPattern` to scroll). Settings live in
`%LOCALAPPDATA%\MpbkpuGUI\settings.json` and the secrets in `%LOCALAPPDATA%\MpbkpuGUI\secrets`: save a copy of
both before using test data and restore them afterwards. In UI Automation look for buttons by `ControlType` too
(text blocks share the names); Windows PowerShell 5.1 reads `.ps1` files without BOM as ANSI, so avoid non-ASCII
literals (e.g. "Sì") in scripts.
The test settings replace the ones the user's own GUI is using: ask the user to close the GUI first. Do the copy,
restore and cleanup of files outside the repository with a script run from the same terminal that starts the GUI
(agent shell tools may see a sandboxed copy of those files). A hand-written `settings.json` needs `$type` as the first
property of every object (Newtonsoft; use `[ordered]@{}` with `ConvertTo-Json`, otherwise the GUI exits at start); "Run"
opens a confirmation dialog ("Yes" button).

## CLI verification
The CLI runs with redirected output too (no progress lines) and returns 0 success, 1 error, 2 cancelled, -1 invalid
arguments; check the results on disk or in the `--log` file as well.
