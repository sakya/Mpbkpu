# Project status

_Updated: 2026-11-30_

## Goal
Mpbkpu: a multi-platform backup utility with encryption and compression, on local and remote file systems
(FTP, SFTP, SMB, OneDrive, Dropbox, MEGA, Nextcloud, MediaFire, pCloud). A backup can be split among more destinations.
Projects: library `MpbkpuLib`, CLI `Mpbkpu`, Avalonia GUI `MpbkpuGUI`, `NextcloudClient`, `Tests` (NUnit), installer
in `Setup/`, CI in `.github/workflows/tests.yml`. MediaFire uses the author's `MediaFireApi` NuGet package (repository
`../MediaFireApi`), the CLI the author's `CmdLineArgsParser` (`../CmdLineArgsParser`).

## Completed and verified
| Area | What | How it was verified |
|---|---|---|
| Platform | .NET 10, Avalonia 12.2, AvaloniaSingleWindow 1.2.0, Material.Icons, EF Core 10 | build, app started |
| Backup logic | Chains, encryption v2 with HMAC, locked/changed files as warnings, `Exclude`, free space in the confirmation, `ForeignDatabaseException`, verification after the backup | `Tests/Regressions.cs` |
| Restore | Free space in the confirmation (CLI warning, GUI question only when short), `--exclude` (neither restored nor deleted), replaced files keep the backed up size | `Regressions.Restore*` |
| Sync / restore names | Matched with the case rule of the destination (`IFileManager.PathComparer`); macOS local = case-insensitive | `Sync`/`Regressions` tests (Windows) |
| Multiple destinations | Library, CLI, GUI; parallel copy engine | regression tests; CLI end to end; GUI on screen |
| CLI | Redirected output, exit codes, `--log`, credentials `N=value`; `runJob -j` runs a job of the GUI with its saved passwords | `Tests/CommandLine.cs`, `Tests/GuiJobs.cs` |
| Jobs of the GUI in the library | `MpbkpuLib/Settings` (`Job`, `AppSettings`, `JobRuns`, `SettingsBinder`); old settings.json type names read | `Tests/GuiJobs.cs` |
| Credentials | OS secure storage, masked in logs/database; clear message for a missing required secret | tests; message on screen by the user |
| MediaFire | Backup and verify with the user's account | user |
| GUI | Scheduled view inside the job list (empty state on screen by the agent); phase list with segmented bar on the running page (on screen: agent with a test backup, user after the thread fix); destinations list in the job settings (used by the user) | on screen |
| Setup | `Setup/build.bat` + `Setup/Mpbkpu.iss`; `Setup/publish.sh` (Linux tar.gz) | build.bat run; publish.sh run from Git Bash on Windows only |

Tests: 126 passed in the last full run (2026-11-30), `GuiJobs` (3) passed after the last change. Clean build of the
solution: 0 warnings. Everything is committed (`main` = `origin/main` = `e27469c`); the CI run of `e27469c` was in
progress at the end of the session, `f0db392` and `a490ae5` passed.

## Changed in the 2026-11-28/30 sessions (not yet verified where noted)
- Scheduled jobs shown in place of the job list (`Pages/JobListPage`); settings button opens the job settings scrolled
  to the schedule card (`JobSettingsPage(job, showSchedule)`): not seen on screen.
- Phases: `Controls/PhaseList`, `Controls/PhaseHeader`, `Models/JobPhase`, `Models/JobProgressModel` (replaces
  `BackupVerifyPageModel`), used by `JobRunningPage` and `DeleteBackupPage`; `DeleteJob.Steps.DeleteFiles` added.
  Delete page not confirmed on screen; failed/cancelled runs and syncs not seen.
- Missing secrets: `Job.Position.GetMissingSecret` (shared with `PositionDetail` validation), check before run/open in
  `JobListPage`, scheduled result names the secret.
- Error reports to GlitchTip (`MpbkpuLib/Utility/ErrorReporting.cs`, Sentry 7.1.0, settings switch, CLI
  `MPBKPU_ERROR_REPORTS=0`): **no event sent, reception not verified**.
- Job settings: destinations in one list on the right (`Controls/DestinationItem`), closed when editing an existing
  job: the last change not confirmed by the user.
- SMB rewritten on SMBLibrary 1.5.8.1 (`FileManagers/Smb.cs`, EzSmb removed): only unit tests, **never tried with a
  real server**.
- MediaFire `IsCaseSensitive = false` (the user's choice, not verified on the service).
- Scheduler entries run the CLI (`mpbkpu runJob -j id -y`, Windows through `conhost --headless`, rewritten by the GUI
  at startup; GUI `--run-job` still used without the CLI next to the GUI). The user saw a Windows scheduled run with an
  empty log: fixed (job log at Info level), **fix not yet seen on a scheduled run**.
- `BaseJob.Dispose` now closes the log file (it stayed locked).

## Open issues and attempts so far
- On Windows conhost returns 0: Task Scheduler always shows success; the GUI shows the real result.
- Remote file managers other than MediaFire never tried with real accounts (SMB now included); remote copies are one
  file at a time.
- pCloud API details are assumptions (`mtime`, case sensitivity, EU server); Nextcloud chunked uploads may be refused
  by some proxies (not tried).
- "Value cannot be null (password)" (2026-11-26 and 2026-11-28): on 2026-11-28 caused by an agent screen test that
  deleted the real `%LOCALAPPDATA%\MpbkpuGUI\secrets` from the sandboxed shell; restored from the copy. Likely the same
  cause on 2026-11-26 (not proven). Rule now in the agent memory: GUI tests with test data run whole from a terminal tab.
- Once saved by this version, settings.json uses the library type names: older versions cannot read it.
- Backups made before old fixes: wrong `RelativePath` for relative source paths (not repairable); modification dates
  restored shifted by the UTC offset (change detection not affected).

## Next step
Publish and install (`Setup\build.bat`, then Inno Setup), let a scheduled job run on Windows and check in the GUI its
result and its log (Info lines); then try SMB on a real share (see `TODO.md`).
