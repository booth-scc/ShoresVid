import sys
import torch
from mmpose.apis import init_model

cfg_path, ckpt_path, out_path = sys.argv[1], sys.argv[2], sys.argv[3]

model = init_model(cfg_path, ckpt_path, device='cpu')
model.eval()


class PoseExport(torch.nn.Module):
    def __init__(self, estimator):
        super().__init__()
        self.backbone = estimator.backbone
        self.head = estimator.head

    def forward(self, x):
        feats = self.backbone(x)
        return self.head(feats)


wrapper = PoseExport(model).eval()
dummy = torch.zeros(1, 3, 256, 192)

with torch.no_grad():
    torch.onnx.export(
        wrapper,
        dummy,
        out_path,
        opset_version=11,
        input_names=['input'],
        output_names=['simcc_x', 'simcc_y'],
        do_constant_folding=True,
        export_params=True,
    )
print('wrote', out_path)
