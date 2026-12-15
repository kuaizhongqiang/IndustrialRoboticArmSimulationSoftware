"""把 Poly Haven 的 ARM 贴图（R=AO，G=Roughness，B=Metallic）转换为 URP Lit 用的贴图。

- <id>_mask.png：R=Metallic，G=0，B=0，A=Smoothness（1 - Roughness），供 _MetallicGlossMap
- <id>_ao.png  ：R=G=B=AO，供 _OcclusionMap

用法：
    python Tools/prepare_polyhaven_masks.py
"""
from pathlib import Path

from PIL import Image

ROOT = Path(__file__).resolve().parent.parent
SRC_ROOT = ROOT / "Assets" / "Environment" / "Factory" / "ThirdParty" / "PolyHaven"
DST_ROOT = ROOT / "Assets" / "Environment" / "Factory" / "Props" / "PolyHaven"


def main() -> None:
    count = 0
    for arm_path in sorted(SRC_ROOT.glob("*/*_arm_1k.jpg")):
        asset_id = arm_path.parent.name
        dst_dir = DST_ROOT / asset_id
        dst_dir.mkdir(parents=True, exist_ok=True)

        arm = Image.open(arm_path).convert("RGB")
        w, h = arm.size
        pixels = list(arm.getdata())

        mask = Image.new("RGBA", (w, h))
        ao = Image.new("RGB", (w, h))
        mask_data = []
        ao_data = []
        for r, g, b in pixels:
            metal = b
            smoothness = 255 - g
            mask_data.append((metal, 0, 0, smoothness))
            ao_data.append((r, r, r))
        mask.putdata(mask_data)
        ao.putdata(ao_data)

        mask.save(dst_dir / f"{asset_id}_mask.png")
        ao.save(dst_dir / f"{asset_id}_ao.png")
        count += 1
        print(f"prepared {asset_id} ({w}x{h})")

    print(f"done: {count} assets")


if __name__ == "__main__":
    main()
