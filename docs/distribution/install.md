# Install, autostart and uninstall

`build\install.ps1` and `build\uninstall.ps1` are the installer for v1. They copy a packed artifact
into place, create the data folder the app writes to, and record exactly what they created so the
uninstall can remove it again. They are PowerShell scripts, not an MSI: there is no wizard, no
Start Menu shortcut and no code signing.

Read [`README.md`](README.md) first for what an artifact contains and how to build one.

## What install does

With no arguments it installs the newest `artifacts\<version>\` into `C:\Program Files\ShoresVid`
and prepares `C:\ProgramData\ShoresVid`:

1. Checks the artifact is complete: `ShoresVid.exe`, both NDI files, `NOTICE`, `version.txt`,
   `manifest.json`, the config example and the calibration template. It refuses a partial artifact.
2. Copies the artifact folder into `-Root`, overwriting an earlier copy of the app (an install over
   an install is how a copy is repaired).
3. Creates `-DataRoot` and grants `BUILTIN\Users` Modify, inherited by new files — `%ProgramData%` is
   administrator-owned, and the app must be able to write shots there later.
4. Copies `templates\config.example.json` to `<DataRoot>\config.json` **only when no config exists**.
   An existing booth config is never overwritten.
5. Copies the all-null calibration template to `<DataRoot>\calibration\cameras.json` **only when no
   calibration file exists**.
6. Creates the Startup shortcut **only with `-Autostart`**.
7. Writes `<DataRoot>\install-state.json`, the record uninstall reads. It holds the root, data root,
   whether each folder/file was created by the installer, and the shortcut path.

Nothing else is changed: no service, no registry value, no scheduled task, no firewall rule.

## Try it first

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File build\install.ps1 -WhatIf
```

`-WhatIf` prints every action ("What if: Performing the operation …") and changes nothing.

The first real install needs an elevated PowerShell for `C:\Program Files`:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File build\install.ps1
```

Then edit the booth config — camera NDI names, switcher input mapping, calibration path — and set
`ui.kiosk` to `true` if this PC should start full screen. The app shows a config error in the window
rather than guessing; see [`docs/config/schema.md`](../config/schema.md).

## Kiosk and the operator monitor

`--kiosk` (or `ui.kiosk: true`) opens full screen with no window chrome. On a booth PC with more
than one screen, `--monitor <n>` names the operator monitor, counting from 1 in the same order Windows
shows in Display settings:

```powershell
ShoresVid.exe --kiosk --monitor 2
```

The flag is consumed before the config loader, so it is not a config key. If the number names no
attached monitor, the app logs `kiosk.monitor.invalid`, closes, and exits nonzero rather than opening
on the wrong screen. The autostart shortcut can carry the same arguments; it is a normal shortcut,
so add them in its Target field.

## Autostart

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File build\install.ps1 -Autostart
```

That writes one shortcut to the current user's Startup folder:

```
%APPDATA%\Microsoft\Windows\Start Menu\Programs\Startup\ShoresVid.lnk
```

It is per user, visible, and easy to remove. Do not use a machine-wide `Run` key, a scheduled task or
a service: a per-user shortcut can be inspected and deleted by the volunteer, and shows up in Task
Manager → Startup apps.

To turn it off by hand: delete the shortcut, or disable "ShoresVid" in Task Manager → Startup apps.
`uninstall.ps1` removes the shortcut only when `install-state.json` records that the installer made
it; otherwise it leaves it and says so.

## Reinstalling

Run install again with the same or a newer artifact. It is idempotent: the app files are replaced,
the config and calibration files are left alone, the ACL is re-applied, and the install record keeps
the original "created by the installer" answers. The expected output on the second run is
`keeping the existing config, never overwritten` and the same install record.

## Uninstall

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File build\uninstall.ps1 -WhatIf
powershell -NoProfile -ExecutionPolicy Bypass -File build\uninstall.ps1
```

Uninstall refuses while ShoresVid is running. It removes the files listed in the installed
`manifest.json` (so a file somebody dropped into the install folder is left and reported), then
`manifest.json` itself, the Startup shortcut it recorded, the config and calibration files **only if
the install created them**, the install record, and the data folder if the install created it and it
is now empty.

It does **not** remove `%LocalAppData%\ShoresVid\logs` — the app made those, not the installer — and
it does not remove backups made by `update.ps1` under `<DataRoot>\backups`. Both are printed.

## Rehearsing in a temporary folder

Every option that changes a machine-wide path has a parameter, so the whole thing can be exercised
without touching `C:\Program Files` or `%ProgramData%`:

```powershell
$tmp = "$env:TEMP\shoresvid-rehearsal"
$root = "$tmp\ProgramFiles\ShoresVid"
$data = "$tmp\ProgramData\ShoresVid"
$startup = "$tmp\Startup"
$artifact = 'artifacts\0.1.1'

powershell -NoProfile -ExecutionPolicy Bypass -File build\install.ps1 -Artifact $artifact -Root $root -DataRoot $data -StartupDirectory $startup -Autostart -WhatIf
powershell -NoProfile -ExecutionPolicy Bypass -File build\install.ps1 -Artifact $artifact -Root $root -DataRoot $data -StartupDirectory $startup -Autostart
powershell -NoProfile -ExecutionPolicy Bypass -File build\install.ps1 -Artifact $artifact -Root $root -DataRoot $data -StartupDirectory $startup -Autostart   # idempotent
powershell -NoProfile -ExecutionPolicy Bypass -File build\uninstall.ps1 -Root $root -DataRoot $data -StartupDirectory $startup
```

What was verified this way: `-WhatIf` created nothing; the first install created the install folder,
data folder, config, calibration file and shortcut; the second install kept the config and
calibration (a marker written into `config.json` survived); uninstall removed the install folder,
config, calibration, shortcut and data folder, and left `%LocalAppData%\ShoresVid\logs` alone. A
booth config placed in the data folder before install survived both the install and the uninstall.

Unverified: the same commands elevated against the real `C:\Program Files` and `%ProgramData%`, on
the booth PC.

One rehearsal wrinkle: the example config points `calibrationFile` at
`C:/ProgramData/ShoresVid/calibration/cameras.json`. In a temporary data root that file is not there,
so the app shows its named `config.calibration.missing` error until you edit the copied config to the
temporary path (or put a calibration file at the real path). That is the config error doing its job,
not an install fault.
