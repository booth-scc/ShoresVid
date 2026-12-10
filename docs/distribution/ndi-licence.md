# The NDI runtime and its licence

The binding rules are in [`docs/research/follow-perception.md`](../research/follow-perception.md) §1,
"Licence". They are not advice — the pack enforces the mechanical ones.

## What the licence allows

Redistribution is allowed under Vizrt NDI AB's NDI licence if the application's own EULA covers the
NDI SDK terms. The SDK binaries may ship **inside the application folder**. Specifically:

- `Processing.NDI.Lib.x64.dll` goes next to `ShoresVid.exe`, in the install folder.
- `Processing.NDI.Lib.Licenses.txt` goes next to that DLL. The licence text must travel with it.
- NDI is credited, with the trademark line: **NDI® is a registered trademark of Vizrt NDI AB.**
  `NOTICE` carries it and is shipped in the artifact.
- NDI is linked wherever it is selected and in the documentation: <https://ndi.video>.
- H.264/H.265 licensing, if the app ever encodes with them, is the application's responsibility.

## What the licence forbids

- **Do not install the DLL into the system path** (`System32`, a shared program-files location, a GAC
  or a machine-wide path). It belongs in the application folder, and only there.
- **Do not ship NDI Tools.** The tools are a separate installation; the artifact carries two runtime
  files and nothing else from `C:\Program Files\NDI`.
- Do not present NDI as open source, and do not strip or rename the licence text.

## What `build\pack.ps1` does

1. Finds the runtime in `-NdiSource` (only source if given), else `vendor\ndi\`, else
   `C:\Program Files\NDI\NDI 6 Tools\Runtime`.
2. Copies exactly `Processing.NDI.Lib.x64.dll` and `Processing.NDI.Lib.Licenses.txt` into the
   artifact root.
3. **Fails the pack** if either file is missing, if they do not come from the same folder, or if the
   artifact is incomplete afterwards. There is no application folder without the licence text.
4. Records the DLL's file version in `manifest.json.ndi.fileVersion`, so "which NDI runtime is in the
   booth" has an answer.
5. Ships `NOTICE` (with the trademark line) in the artifact root.

`Processing.NDI.Lib.x86.dll`, the DirectShow and UWP variants, the NDI Tools executables and the
`License Agreement.pdf` are not copied.

## Repository policy

`vendor\ndi\` is git-ignored except its README. The runtime is never committed: it is copied into a
built artifact, where the licence permits it, not into the source repository. The `NOTICE` says the
same thing.

## Current state

This build of `ShoresVid.App` does not call NDI yet — it is the shell only, so nothing loads the DLL
at runtime. The runtime still ships in the artifact because the application folder is the licensed
location and the camera previews in the next build will bind to it. When the P/Invoke façade lands,
it must fail at startup with a clear message if `NDIlib_recv_capture_v3` (the ABI canary named in the
research) is missing, rather than decoding garbage.

Unverified: that the two files copied by the pack are sufficient for the future P/Invoke calls (they
are the runtime, not the SDK headers), and any EULA wording on a future installer, which does not
exist yet.
