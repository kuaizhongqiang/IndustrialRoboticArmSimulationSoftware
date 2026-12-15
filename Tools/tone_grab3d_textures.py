"""对 Grab3D CC0 套件贴图做统一处理：降低饱和度以融入写实厂房，并统一缩到 1024。

处理内容：
- `*_basecolor.jpg`：HSV 饱和度 × 0.58、明度 × 0.92，让青绿色机身更接近工业灰蓝；
- 所有 `*_normal.jpg` / `*_roughness.jpg` / `*_metallic.jpg`：仅缩放到 1024，保留细节；
- `*_mask.png`：RGBA 缩放到 1024（保持金属度通道与平滑度 Alpha 通道）。

用法：python Tools/tone_grab3d_textures.py
"""
from pathlib import Path

from PIL import Image, ImageEnhance

ROOT = Path(__file__).resolve().parent.parent
TEXTURE_ROOT = ROOT / "Assets" / "Environment" / "Factory" / "Props" / "Grab3D"
SIZE = 1024
SATURATION = 0.58
VALUE = 0.92


def process_basecolor(path: Path) -> None:
    img = Image.open(path).convert("RGB").resize((SIZE, SIZE), Image.LANCZOS)
    hsv = img.convert("HSV")
    h, s, v = hsv.split()
    s = s.point(lambda x: int(x * SATURATION))
    v = v.point(lambda x: int(x * VALUE))
    out = Image.merge("HSV", (h, s, v)).convert("RGB")
    out.save(path, "JPEG", quality=90, optimize=True)


def process_simple(path: Path) -> None:
    img = Image.open(path)
    img = img.resize((SIZE, SIZE), Image.LANCZOS)
    if path.suffix.lower() == ".png":
        img.save(path, "PNG", optimize=True)
    else:
        img.convert("RGB").save(path, "JPEG", quality=90, optimize=True)


def main() -> None:
    basecolor_count = 0
    simple_count = 0
    for path in sorted(TEXTURE_ROOT.glob("*/Textures/*")):
        name = path.name.lower()
        if name.endswith("_basecolor.jpg"):
            process_basecolor(path)
            basecolor_count += 1
        elif name.endswith("_mask.png"):
            img = Image.open(path).convert("RGBA").resize((SIZE, SIZE), Image.LANCZOS)
            img.save(path, "PNG", optimize=True)
            simple_count += 1
        elif name.endswith(".jpg") or name.endswith(".png"):
            if name.endswith("_normal.jpg") or name.endswith("_roughness.jpg") or name.endswith("_metallic.jpg"):
                process_simple(path)
                simple_count += 1
    print(f"basecolor graded: {basecolor_count}; other textures resized: {simple_count}")


if __name__ == "__main__":
    main()
