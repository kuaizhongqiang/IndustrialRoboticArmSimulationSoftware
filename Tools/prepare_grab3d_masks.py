"""把 Grab3D 模型导出的金属度/粗糙度贴图合并成 URP Lit 的 MetallicGlossMap。

Grab3D 的 FBX 内嵌贴图经 Unity `ModelImporter.ExtractTextures` 导出后，命名形如：
    <prefix>_metallic-<prefix>_roughness_metallic.jpg
    <prefix>_metallic-<prefix>_roughness_roughness.jpg
    <prefix>_basecolor.jpg
    <prefix>_normal.jpg

本脚本为每个 <prefix> 生成 <prefix>_mask.png：
    R = Metallic，G = 0，B = 0，A = Smoothness（1 - Roughness）
"""
from pathlib import Path

from PIL import Image

ROOT = Path(__file__).resolve().parent.parent
TEXTURE_ROOT = ROOT / "Assets" / "Environment" / "Factory" / "Props" / "Grab3D"


def main() -> None:
    count = 0
    for metallic_path in sorted(TEXTURE_ROOT.glob("*/Textures/*_metallic.jpg")):
        name = metallic_path.name
        marker = "_metallic-"
        if marker not in name:
            continue
        prefix = name.split(marker, 1)[0]
        rough_path = metallic_path.parent / f"{prefix}_metallic-{prefix}_roughness_roughness.jpg"
        if not rough_path.exists():
            print(f"skip {prefix}: roughness missing")
            continue

        metallic = Image.open(metallic_path).convert("L")
        roughness = Image.open(rough_path).convert("L")
        if metallic.size != roughness.size:
            roughness = roughness.resize(metallic.size)

        w, h = metallic.size
        metal_pixels = list(metallic.getdata())
        rough_pixels = list(roughness.getdata())
        mask = Image.new("RGBA", (w, h))
        mask.putdata(
            [(m, 0, 0, 255 - r) for m, r in zip(metal_pixels, rough_pixels)]
        )
        out = metallic_path.parent / f"{prefix}_mask.png"
        mask.save(out)
        count += 1
        print(f"prepared {prefix} ({w}x{h})")

    print(f"done: {count} masks")


if __name__ == "__main__":
    main()
