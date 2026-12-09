# Export and recovery

The change in `camera-lock.md` is reversible only if the current configuration is
snapshotted first. That has been done, read-only, without touching Companion's live files.

**No change has been applied**, so the "pre-lock" snapshot below is still the live
configuration.

## Where the snapshot lives

Outside the repo, on the booth PC:

```
%APPDATA%\companion\exports\shoresvid-2026-12-09\
  MANIFEST.txt
  shoresvid-2026-12-09-pre-lock.companionconfig
  db.sqlite
  db.sqlite-wal
  db.sqlite-shm
```

`%APPDATA%` on the booth PC is `C:\Users\SHORES VIDEO\AppData\Roaming`.

## What is in it

| File | Size | SHA-256 | Source |
| --- | --- | --- | --- |
| `shoresvid-2026-12-09-pre-lock.companionconfig` | 20,837 | `35FB4E45C1382E8311E0DA1325B8ACB25CD80865AC2BFF353D1871BF68C35227` | `GET http://192.168.10.101:8000/int/export/full` |
| `db.sqlite` | 462,848 | `86613CD1CB9194FA374ECF2191B4C5E5A472A1FD56FA77D1BD67D68F6F551116` | copy of `%APPDATA%\companion\v4.2\db.sqlite` |
| `db.sqlite-wal` | 0 | `E3B0C44298FC1C149AFBF4C8996FB92427AE41E4649B934CA495991B7852B855` | copy of the live WAL |
| `db.sqlite-shm` | 32,768 | `FD4C9FDA9CD3F9AE7C962B0DDF37232294D55580E1AA165AA06129B8549389EB` | copy of the live SHM (transient) |
| `MANIFEST.txt` | — | — | the same list, written next to the files |

The DB was copied with Companion left running. The live `db.sqlite-wal` was **0 bytes** at
the time, so the main DB file is the whole database; nothing is pending in the WAL. The
copy passes `PRAGMA integrity_check` (`ok`) and still contains 11 pages and 260 controls.

The `.companionconfig` is the export Companion's own UI produces: a gzip-compressed JSON
document (`version`, `pages`, `instances`, `surfaces`, `triggers`, …), named
`.companionconfig` so Companion's importer accepts it.

**It contains connection secrets in clear text** (for example the OBS password and the
ProPresenter/OSC details). Do not commit it, do not attach it to an issue, do not put it
in a synced or shared folder. Only the manifest and checksums belong in the repo.

## How to export from the UI (do this again after the change)

1. Companion → **Settings** → **Import / Export**.
2. Under **Export**, click **Export configuration**.
3. File format: the default (`.companionconfig`); file name:
   `shoresvid-<date>-post-lock`.
4. **Include secrets**: leave it on if this is a recovery archive kept on the booth PC;
   turn it off if the file will leave the machine.
5. Export.
6. Move the file into a dated folder next to the pre-lock one, e.g.
   `%APPDATA%\companion\exports\shoresvid-2026-12-13\`, and record its SHA-256 in this
   document's table (or in `MANIFEST.txt` beside it).

From the shell, the same artifact is:

```powershell
Invoke-WebRequest "http://192.168.10.101:8000/int/export/full" `
  -OutFile "$env:APPDATA\companion\exports\shoresvid-<date>\shoresvid-<date>-post-lock.companionconfig"
Get-FileHash "<that file>" -Algorithm SHA256
```

`/int/export/full` is the complete export. The UI dialog uses `/int/export/custom` with
format/secret options; both are produced by the same exporter.

## How to restore

Two routes. Both require stopping Companion first, because the running instance owns the
database.

### A. Restore the database file (byte-for-byte)

1. Quit Companion from its tray/launcher. Confirm no `Companion.exe` remains.
2. Copy `db.sqlite` from the snapshot over `%APPDATA%\companion\v4.2\db.sqlite`.
3. Delete `db.sqlite-wal` and `db.sqlite-shm` if they exist (the snapshot's WAL is empty;
   leaving a stale WAL would replay writes that do not belong to the restored DB).
4. Start Companion.
5. Check the page count (11) and that page 2 is `Cam-1 Control`.

### B. Import the `.companionconfig`

1. Settings → Import / Export → Import.
2. Choose `shoresvid-2026-12-09-pre-lock.companionconfig`.
3. On the Full import tab, select all components; either "Import, Preserving unselected
   components" or "Full Reset then Import".
4. Import. This replaces the whole configuration.

Route A is exact and is the one to use to abort the lock change. Route B is for moving
the configuration to another machine or rebuilding after a reset.

## Recover only the camera buttons

The change is confined to pages 2–9 and 11. If the rest of the config has moved on since
the snapshot, do not restore the whole DB. Use the export's page-level import (Buttons
tab) to bring back only the affected pages, or undo the per-button changes by hand using
the inventory. Record which route was used.

## After the change — required

- [ ] Export post-change to a new dated folder.
- [ ] Record the new `.companionconfig` SHA-256 in this file.
- [ ] Record the post-change `db.sqlite` SHA-256.
- [ ] Confirm the pre-lock files are still present and unchanged (re-hash them).
- [ ] Do not delete the pre-lock snapshot until a Sunday service has run on the new one.

## What is committed to this repo

Only this document and the checksums above. The DB and the `.companionconfig` stay in
`%APPDATA%\companion\exports\`. `.gitignore` does not need to change because nothing is
written into the repo.
