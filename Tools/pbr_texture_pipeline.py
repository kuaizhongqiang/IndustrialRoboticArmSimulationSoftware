#!/usr/bin/env python3
"""AI 底图 -> HDRP Lit PBR 贴图集（BaseMap / NormalMap / MaskMap）。

输入一张 AI 生成的"无缝"底图，输出符合项目的三张贴图：

    <Name>_BaseMap.png    sRGB，RGB 反照率
    <Name>_NormalMap.png  线性，切线空间法线（OpenGL / Unity 约定，Y+ 向上）
    <Name>_MaskMap.png    线性，R=Metallic  G=Occlusion  B=Detail  A=Smoothness

处理链：
    1. 边缘带交叉混合，把 AI 图的非周期接缝变成真正的 2×2 周期信号；
    2. 低频光照压平（除法去梯度），消除 AI 图里的软阴影与暗角；
    3. 颜色对齐到目标均值，后续算法只依赖相对亮度变化；
    4. 由高频高度场求 Sobel 梯度得到法线，法线里不含低频假凹凸；
    5. 由亮度/高频/固定种子噪声合成 MaskMap 的三条通道。

确定性：除固定种子噪声外全部是确定性运算，同一输入重复执行输出一致。

用法：
    python Tools/pbr_texture_pipeline.py \
        --input Temp/uv_pbr_work/body_base.png --name RobotBody \
        --out-dir Assets/Robots/Common/Textures \
        --base-color 0.88,0.88,0.85 --metallic 0.12 --smoothness 0.55
"""

from __future__ import annotations

import argparse
import json
import os

import numpy as np
from PIL import Image, ImageFilter

LUMA = np.array([0.2126, 0.7152, 0.0722], dtype=np.float32)


def parse_args() -> argparse.Namespace:
    parser = argparse.ArgumentParser()
    parser.add_argument("--input", required=True)
    parser.add_argument("--name", required=True)
    parser.add_argument("--out-dir", required=True)
    parser.add_argument("--base-color", default="0.88,0.88,0.85")
    parser.add_argument("--metallic", type=float, default=0.12)
    parser.add_argument("--smoothness", type=float, default=0.55)
    parser.add_argument("--normal-strength", type=float, default=6.0)
    parser.add_argument("--detail-radius", type=float, default=3.0,
                        help="高度场只保留该半径以下的细节；越大越容易把底图斑块当成凹凸")
    parser.add_argument("--mid-radius", type=float, default=9.0,
                        help="中频压缩半径：大于该尺度的暗斑会被压平，避免读成大块脏污")
    parser.add_argument("--mid-strength", type=float, default=0.65,
                        help="中频压缩强度，0 保持原图，1 完全压平")
    parser.add_argument("--seam-band", type=float, default=0.16,
                        help="用于无缝混合的边缘带宽度（占边长的比例）")
    parser.add_argument("--seed", type=int, default=20261209)
    parser.add_argument("--size", type=int, default=0, help="0 表示保持原尺寸")
    parser.add_argument("--preview", default="", help="可选：输出三联预览图路径")
    return parser.parse_args()


def load_rgb(path: str) -> np.ndarray:
    image = Image.open(path).convert("RGB")
    return np.asarray(image, dtype=np.float32) / 255.0


def save_rgb(array: np.ndarray, path: str) -> None:
    data = (np.clip(array, 0.0, 1.0) * 255.0 + 0.5).astype(np.uint8)
    Image.fromarray(data).save(path, optimize=True)


def save_rgba(array: np.ndarray, path: str) -> None:
    data = (np.clip(array, 0.0, 1.0) * 255.0 + 0.5).astype(np.uint8)
    Image.fromarray(data).save(path, optimize=True)


def blur(array: np.ndarray, radius: float) -> np.ndarray:
    """对单通道或三通道做高斯模糊；用 float32 量化到 8 位再回读，够低频用。"""
    if array.ndim == 2:
        image = Image.fromarray((np.clip(array, 0.0, 1.0) * 255.0).astype(np.uint8))
        out = np.asarray(image.filter(ImageFilter.GaussianBlur(radius)), dtype=np.float32) / 255.0
        return out
    channels = [blur(array[..., i], radius) for i in range(array.shape[2])]
    return np.stack(channels, axis=2)


def smoothstep(x: np.ndarray) -> np.ndarray:
    return x * x * (3.0 - 2.0 * x)


def edge_weight(n: int, band: float) -> np.ndarray:
    """边界为 0、进入 band 宽度后为 1 的平滑权重。"""
    index = np.arange(n, dtype=np.float32)
    distance = np.minimum(index, n - 1 - index) / max(n * band, 1.0)
    return smoothstep(np.clip(distance, 0.0, 1.0))


def make_seamless(array: np.ndarray, band: float) -> np.ndarray:
    """用半幅位移 + 边缘带权重交叉混合，使输出成为 2×2 周期信号。"""
    height, width = array.shape[:2]
    wx = edge_weight(width, band)[None, :, None]
    wy = edge_weight(height, band)[:, None, None]
    shift_x = np.roll(array, width // 2, axis=1)
    shift_y = np.roll(array, height // 2, axis=0)
    shift_xy = np.roll(shift_x, height // 2, axis=0)
    return (array * wx * wy
            + shift_x * (1.0 - wx) * wy
            + shift_y * wx * (1.0 - wy)
            + shift_xy * (1.0 - wx) * (1.0 - wy))


def flatten_illumination(array: np.ndarray, target_mean: float) -> np.ndarray:
    """除以低频亮度，把 AI 图的软阴影/暗角压平，只保留高频细节。"""
    height, width = array.shape[:2]
    low = blur(array.mean(axis=2), radius=max(12.0, min(height, width) * 0.04))
    low = np.maximum(low, 1e-3)
    gain = np.clip(target_mean / low, 0.7, 1.45)
    return np.clip(array * gain[..., None], 0.0, 1.0)


def align_color(array: np.ndarray, target: np.ndarray) -> np.ndarray:
    """把每个通道的中位电平拉到目标色，保留纹理起伏。"""
    mean = np.maximum(array.mean(axis=(0, 1)), 1e-3)
    gain = target / mean
    return np.clip(array * gain[None, None, :], 0.0, 1.0)


def compress_mid_frequency(array: np.ndarray, radius: float, strength: float) -> np.ndarray:
    """压平大尺度暗斑，只留细划痕。

    AI 底图里 20–50 px 的暗斑映射到 1 mm/px 的 UV 上就是 2–5 cm 的污渍，
    在"轻微使用痕迹"的要求下太重。这里用亮度低频把每块区域拉回 1，
    再按 strength 混回原图：strength=1 只保留 radius 以下的高频细节。
    """
    lum = np.maximum(array @ LUMA, 1e-3)
    low = np.maximum(blur(lum, radius), 1e-3)
    flattened = array * (low / lum)[..., None]
    blend = 1.0 - strength
    return np.clip(flattened * (1.0 - blend) + array * blend, 0.0, 1.0)


def fine_noise(shape: tuple, seed: int, sigma: float, radius: float) -> np.ndarray:
    rng = np.random.default_rng(seed)
    noise = rng.normal(0.0, sigma, shape).astype(np.float32)
    return blur(noise + 0.5, radius) - 0.5


def build_normal(height_field: np.ndarray, strength: float) -> np.ndarray:
    gy, gx = np.gradient(height_field)
    normal = np.stack([-gx * strength, -gy * strength, np.ones_like(height_field)], axis=2)
    normal /= np.linalg.norm(normal, axis=2, keepdims=True)
    return normal * 0.5 + 0.5


def build_mask(base: np.ndarray, height_field: np.ndarray, metallic: float,
               smoothness: float, noise: np.ndarray) -> np.ndarray:
    lum = np.maximum(base @ LUMA, 1e-3)
    relative = np.clip(lum / lum.mean(), 0.4, 1.8)
    micro = np.clip(height_field * 8.0, -1.0, 1.0)

    metal = np.clip(metallic + micro * 0.06 + noise * 0.10, 0.0, 1.0)
    ao = np.clip(0.78 + (relative - 0.4) * 0.22, 0.55, 1.0)
    detail = np.zeros_like(metal)
    gloss = np.clip(smoothness + micro * 0.08 - (relative - 1.0) * 0.25
                    + noise * 0.20, 0.08, 0.95)
    return np.stack([metal, ao, detail, gloss], axis=2)


def main() -> int:
    args = parse_args()
    target = np.array([float(v) for v in args.base_color.split(",")], dtype=np.float32)

    base = load_rgb(args.input)
    if args.size and args.size != base.shape[0]:
        image = Image.fromarray((base * 255).astype(np.uint8))
        image = image.resize((args.size, args.size), Image.LANCZOS)
        base = np.asarray(image, dtype=np.float32) / 255.0

    base = make_seamless(base, args.seam_band)
    target_mean = float(target @ LUMA)
    base = flatten_illumination(base, target_mean)
    base = compress_mid_frequency(base, args.mid_radius, args.mid_strength)
    base = align_color(base, target)

    lum = base @ LUMA
    # 只把 1–3 px 尺度的喷漆颗粒当作高度场；中频斑块留在颜色里，不做凹凸，
    # 否则整块表面会读成腐蚀凹坑而不是橘皮漆面。
    low = blur(lum, radius=args.detail_radius)
    high_pass = lum - low
    high_pass += fine_noise(lum.shape, args.seed, sigma=0.0045, radius=0.7)
    high_pass = np.clip(high_pass, -0.08, 0.08)

    normal = build_normal(high_pass, args.normal_strength)
    noise_field = fine_noise(lum.shape, args.seed + 1, sigma=0.5, radius=1.2)
    mask = build_mask(base, high_pass, args.metallic, args.smoothness, noise_field)

    os.makedirs(args.out_dir, exist_ok=True)
    base_path = os.path.join(args.out_dir, f"{args.name}_BaseMap.png")
    normal_path = os.path.join(args.out_dir, f"{args.name}_NormalMap.png")
    mask_path = os.path.join(args.out_dir, f"{args.name}_MaskMap.png")
    save_rgb(base, base_path)
    save_rgb(normal, normal_path)
    save_rgba(mask, mask_path)

    if args.preview:
        preview_mask = np.stack([mask[..., 0], mask[..., 1], mask[..., 3]], axis=2)
        tiles = []
        for tile in (base, normal, np.clip(preview_mask, 0.0, 1.0)):
            image = Image.fromarray((np.clip(tile, 0.0, 1.0) * 255.0 + 0.5).astype(np.uint8))
            tiles.append(np.asarray(image.resize((512, 512), Image.LANCZOS), dtype=np.float32) / 255.0)
        save_rgb(np.concatenate(tiles, axis=1), args.preview)

    stats = {
        "name": args.name,
        "size": int(base.shape[0]),
        "base_mean": [round(float(v), 4) for v in base.mean(axis=(0, 1))],
        "normal_range": [round(float(normal[..., i].min()), 3) for i in range(3)]
                        + [round(float(normal[..., i].max()), 3) for i in range(3)],
        "mask_mean": {
            "metallic": round(float(mask[..., 0].mean()), 3),
            "occlusion": round(float(mask[..., 1].mean()), 3),
            "smoothness": round(float(mask[..., 3].mean()), 3),
        },
        "outputs": [base_path, normal_path, mask_path],
    }
    print("RESULT|" + json.dumps(stats, ensure_ascii=False))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
