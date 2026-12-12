# NDI runtime for ShoresVid

This folder is where `build\pack.ps1` looks for the NDI runtime before it falls back to the NDI 6
installation on the build machine. Its contents are **not** in the repository: the NDI runtime and
SDK are licensed by Vizrt NDI AB, not open source, and are not redistributed here.

Place exactly these two files in this folder:

| File | What it is |
| --- | --- |
| `Processing.NDI.Lib.x64.dll` | The NDI 6 runtime, 64-bit. |
| `Processing.NDI.Lib.Licenses.txt` | The licence text that must sit next to the DLL in the shipped application folder. |

Both come from the NDI 6 Tools installation, in the runtime folder:

```
C:\Program Files\NDI\NDI 6 Tools\Runtime\
```

Copy them here, or leave this folder empty and let `pack.ps1` copy from that path, or pass the
source folder explicitly:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File build\pack.ps1 -NdiSource "D:\NDI 6 Tools\Runtime"
```

The pack fails if either file is missing. Do not ship an application folder without the licence
text, and never install these files into the system path or ship the NDI Tools themselves — see
[`docs/distribution/ndi-licence.md`](../../docs/distribution/ndi-licence.md).

`vendor/ndi/*` is git-ignored (only this README is tracked).
