# Updates and rollback

v1 updates by **manual pull**. A person with the new artifact folder runs a script on the booth PC.
There is no silent auto-update, no update server and no background check.

## Why manual

- A Sunday update must not start by itself twenty minutes before the service. The volunteer decides
  when the app may close.
- The booth PC is offline except for the church LAN, and an auto-updater is another network service
  to secure, sign and keep alive.
- There is no code-signing certificate yet, so a silent download would be an unsigned executable
  arriving without a person looking at it.
- A failed update must be visible. The script refuses, backs up and reports; a silent updater would
  have to invent all of that.

Watching for a new version is a person's job for now: build the artifact on the dev machine, carry
it over, run the update on a weekday, then confirm the version in the window.

## The update

On the dev machine:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File build\pack.ps1 -Version 0.1.1
```

Copy `artifacts\0.1.1\` to the booth PC, then from an elevated PowerShell in the repository (or with
the artifact folder passed as a path):

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File build\update.ps1 -Artifact artifacts\0.1.1 -WhatIf
powershell -NoProfile -ExecutionPolicy Bypass -File build\update.ps1 -Artifact artifacts\0.1.1
```

`build\update.ps1` does this, in order:

1. Validates the artifact the same way `install.ps1` does (exe, both NDI files, `NOTICE`, templates,
   `version.txt`, `manifest.json`).
2. **Idempotence check.** If the install already has the same version and every file hash matches the
   artifact manifest, it prints `already at <version>; nothing to do` and exits 0 without backing up
   or restarting anything. A re-run after a successful update is harmless.
3. **Refuses while ShoresVid is running**, naming the PID. `-StopApp` is the explicit opt-in: it asks
   the app to close, waits up to 30 seconds, and starts it again after the swap.
4. **Backs up the current folder** to `<DataRoot>\backups\<yyyyMMdd-HHmmss>-<version>\` (default
   `C:\ProgramData\ShoresVid\backups\`). The timestamp makes each backup a new folder; nothing is
   overwritten. The backup is verified by its `manifest.json` before anything is swapped.
5. **Swaps.** Copies the artifact to a staging folder next to the install root, renames the current
   folder aside, renames the staging folder into place, checks `version.txt`, then removes the old
   folder. The config, calibration, shots and install record in the data folder are never touched.
6. Restarts the app only if `-StopApp` stopped it, with `--config <DataRoot>\config.json` when that
   file exists, so a rehearsal into a temporary data root keeps using that config rather than the real
   `%ProgramData%`.

Defaults: install folder `C:\Program Files\ShoresVid`, data folder `C:\ProgramData\ShoresVid`,
backups under the data folder. Use `-Root`, `-DataRoot` and `-BackupRoot` to rehearse elsewhere; the
same parameters work with `-WhatIf`.

## What a failed update leaves behind

- **Failure before the swap** (artifact check, app still running, backup copy fails): the install is
  untouched, still on the old version. Nothing to undo; fix the cause and rerun.
- **Failure during the swap**: the old folder is renamed back into place before the script reports.
  If even that fails, the old folder is still next to the install root as
  `.shoresvid-old-<id>` and the complete backup is under `backups\`. The script prints both paths.
- **Power cut mid-swap**: the install root may be missing while `.shoresvid-old-<id>` or a
  `.shoresvid-staging-<id>` sits beside it. The backup is complete; recover by copying the backup
  over the install root (below). Nothing in the data folder is at risk.

The app never sees a half-copied folder: the artifact is fully staged before the rename, and the
rename is what puts it in place.

## Rollback

Two routes, both offline:

1. **Re-run the update with the old artifact**, if you still have it:
   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File build\update.ps1 -Artifact artifacts\0.1.0
   ```
   The same backup/idempotence/swap rules apply, so this is the least error-prone route.
2. **Restore the backup by hand**: close ShoresVid, remove the install folder, copy the backup folder
   to the install path:
   ```powershell
   Remove-Item 'C:\Program Files\ShoresVid' -Recurse -Force
   Copy-Item 'C:\ProgramData\ShoresVid\backups\20261209-205529-0.1.0\*' 'C:\Program Files\ShoresVid' -Recurse
   ```
   The config and calibration were never part of the install folder, so they stay as they are.

The window's version line, `version.txt` and `manifest.json.version` must all agree after a rollback;
if they do not, the copy was incomplete — restore again.

Backups are never pruned automatically. Delete old folders under `<DataRoot>\backups` by hand after a
successful Sunday.

## What was verified

On this machine, into a temporary folder: pack `0.1.0` and `0.1.1`; install `0.1.0`; update to
`0.1.1`; confirm `version.txt`, the manifest and the window say `0.1.1`, the config was byte-identical
before and after, and the `0.1.0` backup was complete; re-run the same update and confirm
`already at 0.1.1` with no new backup; run an update while the app was running and confirm it refused
without changing anything; run one with `-StopApp` and confirm the app closed, the swap happened and
the app restarted.

Unverified: an update on the booth PC, against the real `C:\Program Files`, and a power-loss recovery
(only reasoned about, not induced).
