# TODO

## Now
- [ ] Raise `MaxParallelTransfers` for OneDrive, Dropbox, Nextcloud once verified with real accounts (local file
  systems done: no limit).
- [ ] Try MEGA, Nextcloud, OneDrive, Dropbox, FTP, SFTP and SMB with real accounts (backup, sync, history, restore),
  also as additional destinations.
  OneDrive: check that `LargeFileUploadTask` reads the upload stream in order (`UploadStream` rejects backward seeks:
  a retried slice fails the upload instead of corrupting it).
- [ ] Check by hand: Windows animations (minimize, maximize, restore), warnings box in the history, windows narrower
  than 1180 px. Pages of 2026-11-27 never seen: settings, schedule, verification card, export/import, restore of a
  whole backup, test connection, download/restore progress.
- [ ] Try a real update from the GUI (an installed older version and a newer release).
- [ ] Automatic runs through the CLI (`runJob`): on an installed build check a Windows scheduled run (result and log
  with Info lines in the GUI); try Linux (systemd user timer, keyring access from the timer) and macOS (launchd agent,
  Keychain). System notification of failed runs (today the GUI reports them when opened).
- [ ] GlitchTip: confirm that an error report arrives (none sent yet).
- [ ] On screen: delete page with phases, failed/cancelled runs and syncs on the running page, schedule scroll from
  the scheduled view, destinations closed when editing a job.

## Mockup features not implemented
- [ ] Job list filters ("With warnings", "Never run").
- [ ] Message dialogs with a title and a detail line (today one message string).

## Fixes and improvements
- [ ] CmdLineArgsParser (own package, github.com/sakya/CmdLineArgsParser) drops repeated values of a list option
  (`-e a -e a`, `--destinationUser bob --destinationUser bob`); the CLI works around it with `N=value`.
- [ ] Compression to Dropbox and Nextcloud (uploads of unknown size): try a compressed backup and restore with real
  accounts; Nextcloud behind some proxies may refuse chunked transfer encoding.
- [ ] pCloud: try with a real account and a registered app (backup, sync, history, restore, verify); check that
  `uploadfile` honours `mtime`, the behaviour of names that differ only in case (`IsCaseSensitive`), and the EU server.
  For the explicit `FileManagers` tests add to `filemanagers-settings.json` an entry with `"Path":
  "pcloud://account/MpbkpuTest"` and `OAuth2Settings` (`AppId`, `AppSecret`, `RedirectUrl`).
- [ ] Try with real accounts the service options added on 2026-11-27 (FTP `?tls=required` and `?fingerprint=`,
  SFTP key passphrase and `?hostkey=`, MEGA modification date on upload and 2FA code, MediaFire session renewal).
- [ ] MediaFire: no modification date in the API (cannot be fixed).
- [ ] SMB on SMBLibrary (2026-11-30): try with a real share (backup with compression, sync, restore, verify, free
  space, hidden items, rename); check SMB 3 encryption with servers that require it.
- [ ] Local file systems cannot log: skipped links are not reported in the job log.
