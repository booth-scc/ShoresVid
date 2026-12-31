# Perception model licences

Both model files in this folder are exports from open-mmlab projects and are redistributed under
the Apache License 2.0 (the full text is in [`LICENSE-APACHE-2.0.txt`](LICENSE-APACHE-2.0.txt)).
The provenance, checkpoints, export method and SHA-256 of each file are in
[`provenance.json`](provenance.json). No model is downloaded at runtime.

## YOLOX-nano person detector

- File: `yolox_nano_person_416.onnx`
- Upstream projects: [open-mmlab/mmpose](https://github.com/open-mmlab/mmpose) (v1.3.2, the RTMPose
  project's `yolox_nano_8xb8-300e_humanart` config and checkpoint) and
  [open-mmlab/mmdetection](https://github.com/open-mmlab/mmdetection) (v3.3.0, YOLOX model code).
- Licence: Apache License 2.0.
- Copyright: the OpenMMLab contributors.

## RTMPose-M pose estimator

- File: `rtmpose_m_256x192.onnx`
- Upstream project: [open-mmlab/mmpose](https://github.com/open-mmlab/mmpose) (v1.3.2, the RTMPose
  project's `rtmpose-m_8xb256-420e_coco-256x192` config and checkpoint).
- Licence: Apache License 2.0.
- Copyright: the OpenMMLab contributors.
