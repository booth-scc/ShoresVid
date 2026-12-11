# Follow perception spike

Throwaway probes that produced the numbers in [`docs/research/follow-perception.md`](../docs/research/follow-perception.md). They are not production code and are not referenced by the app.

Measured on the livestream PC: Windows 11 Pro 26300, i7-12700KF, 32 GB, RTX 5060 8 GB (driver 610.88, `compute_cap` 12.0), .NET 10.0.404, NDI 6 Tools.

## NdiProbe — talk to the NDI runtime by P/Invoke

Proves that a hand-written P/Invoke façade over `Processing.NDI.Lib.x64.dll` is enough to find sources and receive frames, and measures what the low-bandwidth stream actually delivers.

```powershell
cd spike/NdiProbe
dotnet build -c Release
# the NDI runtime is not on PATH; copy it beside the exe (that is also how the app should ship it)
$out = "bin/Release/net10.0"
Copy-Item "C:\Program Files\NDI\NDI 6 Tools\Runtime\Processing.NDI.Lib.x64.dll" $out
Copy-Item "C:\Program Files\NDI\NDI 6 Tools\Runtime\Processing.NDI.Lib.Licenses.txt" $out

# args: seconds, discoveryTimeoutMs, sourceNameFilter, bandwidth (0=lowest,100=highest), colorFormat (0=BGRX_BGRA,100=fastest)
.\bin\Release\net10.0\NdiProbe.exe 10 5000 "PP FOH" 0 0
```

Output includes resolution/FourCC/stride/fps of the first frames, median frame interval, receive CPU cost, and the sender-timestamp-to-arrival age.

Notes:

- The probe calls `Environment.Exit(0)` after tearing down; without it the process hangs after `NDIlib_recv_destroy`/`NDIlib_find_destroy` on this machine.
- Sender timestamps are not comparable across machines unless both are NTP-synced (the ProPresenter Mac here runs ~0.9 s ahead).
- Run it against a camera when one is powered to record the real HX3 proxy geometry, not the full-NDI proxy measured here.

## PoseBench — ONNX Runtime on this GPU

Measures per-model latency, four concurrent camera streams, and the whole per-frame pipeline (copy out of the NDI buffer → detector preprocess → detector → crop → pose preprocess → pose → SimCC decode).

```powershell
cd spike/PoseBench
dotnet build -c Release
# models are not committed (54 MB + 3.5 MB)
New-Item -ItemType Directory -Force models | Out-Null
curl.exe -L -o models/rtmpose_m_256x192.onnx "https://huggingface.co/AXERA-TECH/RTMPose/resolve/main/rtmpose_m_256x192.onnx"
curl.exe -L -o models/yolox_nano.onnx "https://huggingface.co/hr16/yolox-onnx/resolve/main/yolox_nano.onnx"

# per-model DirectML vs CPU, single stream and four streams
.\bin\Release\net10.0\PoseBench.exe models/rtmpose_m_256x192.onnx 150
# whole pipeline, p50/p95 and breakdown
.\bin\Release\net10.0\PoseBench.exe models/rtmpose_m_256x192.onnx 150 pipeline models/yolox_nano.onnx
```

The RTMPose ONNX is a third-party export of the OpenMMLab RTMPose-M weights; for production, export from `open-mmlab/mmpose` ourselves. The detector decode in `pipeline` mode is a timing stand-in (highest-score anchor), not a correct YOLOX decode — it measures the cost of touching all 3549 anchors, which is the point.
