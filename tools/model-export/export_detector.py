import sys
import torch
from mmdet.apis import init_detector

cfg_path, ckpt_path, out_path = sys.argv[1], sys.argv[2], sys.argv[3]

model = init_detector(cfg_path, ckpt_path, device='cpu')
model.eval()


class DetectorExport(torch.nn.Module):
    def __init__(self, detector):
        super().__init__()
        self.detector = detector

    def forward(self, images):
        feats = self.detector.extract_feat(images)
        cls_scores, bbox_preds, objectnesses = self.detector.bbox_head(feats)
        outs = []
        for cls, box, obj in zip(cls_scores, bbox_preds, objectnesses):
            b = cls.shape[0]
            cls_flat = cls.permute(0, 2, 3, 1).reshape(b, -1, cls.shape[1]).sigmoid()
            box_flat = box.permute(0, 2, 3, 1).reshape(b, -1, 4)
            obj_flat = obj.permute(0, 2, 3, 1).reshape(b, -1, 1).sigmoid()
            outs.append(torch.cat([box_flat, obj_flat, cls_flat], dim=-1))
        return torch.cat(outs, dim=1)


wrapper = DetectorExport(model).eval()
dummy = torch.zeros(1, 3, 416, 416)

with torch.no_grad():
    torch.onnx.export(
        wrapper,
        dummy,
        out_path,
        opset_version=11,
        input_names=['images'],
        output_names=['output'],
        do_constant_folding=True,
        export_params=True,
    )
print('wrote', out_path)
