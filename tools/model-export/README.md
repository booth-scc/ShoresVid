# Exporting the perception models

These are the scripts that produced the checked-in files in `src/ShoresVid.App/Models/` from the
open-mmlab checkpoints named in `provenance.json`. They are not part of the app and do not ship.

Environment used for the checked-in files: Python 3.11, PyTorch 2.1.0+cu121, mmcv 2.1.0,
mmengine 0.10.7, mmpose v1.3.2 and mmdetection v3.3.0. mmcv 2.1.0 is required because mmdet 3.3.0
refuses mmcv 2.2.0.

```powershell
# from a checkout of open-mmlab/mmpose at v1.3.2 and open-mmlab/mmdetection at v3.3.0
python tools/model-export/export_detector.py `
    <mmpose>/projects/rtmpose/yolox/humanart/yolox_nano_8xb8-300e_humanart.py `
    <checkpoint>/yolox_nano_8xb8-300e_humanart-40f6f0d0.pth `
    yolox_nano_person_416.onnx

python tools/model-export/export_pose.py `
    <mmpose>/projects/rtmpose/rtmpose/body_2d_keypoint/rtmpose-m_8xb256-420e_coco-256x192.py `
    <checkpoint>/rtmpose-m_simcc-aic-coco_pt-aic-coco_420e-256x192-63eb25f7_20230126.pth `
    rtmpose_m_256x192.onnx
```

After re-exporting, update `provenance.json` with the new SHA-256 values and verify the tensor names
and shapes with `dotnet test tests/ShoresVid.Core.Tests --filter ModelAssetTests`.
