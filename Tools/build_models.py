#!/usr/bin/env python3
"""机型资源全流程构建：抓取 -> 网格转换 -> 配置生成 -> 落地到 Assets/Robots。

一条命令可重复执行：
    python Tools/build_models.py
    python Tools/build_models.py IRB1200

设计要点：
* 源文件按固定 commit 抓取（见 fetch_abb_models.py），不在仓库里存二进制源。
* 三角面预算按 GB/T 无关的固定目标分配：IRB1200 45000、IRB2600 60000；
  每连杆保底 800 面，避免小零件被削成块。
* 配置 JSON 由 urdf2config 生成，缺失参数写 null 并进 pending，不补默认值。
"""

from __future__ import annotations

import argparse
import os
import subprocess
import sys

import fetch_abb_models
import urdf2config

BLENDER = r"D:\Blender\blender.exe"
SCRIPT = os.path.join("Tools", "blender_mesh2fbx.py")
WORK = os.path.join("Temp", "modelwork")

MODELS = {
    "IRB1200": {
        "key": "irb1200_5_90",
        "model_id": "ABB_IRB1200_5_09",
        "display_name": "ABB IRB 1200-5/0.9",
        "variant": "5 kg / 0.9 m",
        "payload": 5.0,
        "tri_budget": 45000,
        "config_name": "irb1200_5_90.json",
        "inertia_note": "上游包按网格体积与均匀密度估算，非厂商数据；已用整机质量校核",
        "material": "Materials/IRB1200_Body.mat",
    },
    "IRB2600": {
        "key": "irb2600_12_165",
        "model_id": "ABB_IRB2600_12_165",
        "display_name": "ABB IRB 2600-12/1.65",
        "variant": "12 kg / 1.65 m",
        "payload": 12.0,
        "tri_budget": 60000,
        "config_name": "irb2600_12_165.json",
        "inertia_note": "上游包未提供惯性参数，质量/质心/惯量待补，不得以默认值代替",
        "material": "Materials/IRB2600_Body.mat",
        # 上游包的 link_6 视觉 STL 比碰撞 STL 大 10 倍（法兰应为 63 mm），
        # 以碰撞网格为准做缩放修正，验收时需复核包围盒。
        "mesh_scale": {"link_6": 0.1},
    },
}

MIN_LINK_TRIS = 800


def run(command: list) -> str:
    result = subprocess.run(command, capture_output=True, text=True, encoding="utf-8",
                            errors="replace")
    if result.returncode != 0:
        raise SystemExit(f"命令失败：{' '.join(command)}\n{result.stdout}\n{result.stderr}")
    return result.stdout


def source_paths(spec: dict) -> tuple:
    root = os.path.join("Tools", "robot_sources", spec["key"])
    ext = fetch_abb_models.MODELS[spec["key"]]["visual_ext"]
    return root, ext


def obj_from_dae(dae_path: str, obj_path: str) -> int:
    output = run([sys.executable, os.path.join("Tools", "collada2obj.py"),
                  dae_path, obj_path, "--stats"])
    for line in output.splitlines():
        if line.startswith("STATS|"):
            return int(line.split("tris=")[1].split("|")[0])
    raise SystemExit(f"无法读取三角面数：{dae_path}")


def stl_triangle_count(path: str) -> int:
    size = os.path.getsize(path)
    with open(path, "rb") as handle:
        head = handle.read(84)
    if len(head) == 84:
        return int.from_bytes(head[80:84], "little")
    with open(path, "r", encoding="utf-8", errors="replace") as handle:
        return sum(1 for line in handle if line.strip().startswith("facet normal"))
    _ = size


def allocate(link_tris: dict, budget: int) -> dict:
    """按原始面数比例分配预算，并对小零件设保底。"""
    total = sum(link_tris.values())
    if total <= budget:
        return dict(link_tris)
    targets = {}
    for link, count in link_tris.items():
        scaled = int(round(count * budget / total))
        targets[link] = max(MIN_LINK_TRIS, min(count, scaled))
    # 保底可能让总和超出预算，超出部分从最大连杆按比例扣回。
    while sum(targets.values()) > budget:
        largest = max(targets, key=targets.get)
        if targets[largest] <= MIN_LINK_TRIS:
            break
        targets[largest] -= min(64, targets[largest] - MIN_LINK_TRIS)
    return targets


def build_model(name: str) -> None:
    spec = MODELS[name]
    asset_dir = os.path.join("Assets", "Robots", name)
    mesh_dir = os.path.join(asset_dir, "Meshes")
    os.makedirs(mesh_dir, exist_ok=True)
    os.makedirs(WORK, exist_ok=True)

    root, ext = source_paths(spec)
    visual_dir = os.path.join(root, "visual")

    # 1) 统一成 Blender 可读的输入，并统计每个连杆的三角面数。
    inputs = {}
    link_tris = {}
    for link in fetch_abb_models.LINKS:
        source = os.path.join(visual_dir, f"{link}.{ext}")
        if not os.path.exists(source):
            raise SystemExit(f"缺少网格：{source}（先运行 python Tools/fetch_abb_models.py）")
        if ext == "dae":
            obj_path = os.path.join(WORK, f"{spec['key']}_{link}.obj")
            link_tris[link] = obj_from_dae(source, obj_path)
            inputs[link] = obj_path
        else:
            link_tris[link] = stl_triangle_count(source)
            inputs[link] = source

    targets = allocate(link_tris, spec["tri_budget"])
    print(f"[{name}] 原始 {sum(link_tris.values())} 面 -> 目标 {sum(targets.values())} 面")

    # 2) 逐连杆导出 FBX。
    scale_overrides = spec.get("mesh_scale", {})
    warnings = []
    for link in fetch_abb_models.LINKS:
        object_name = "base" if link == "base_link" else link.replace("_", "")
        output = os.path.join(mesh_dir, f"{object_name}.fbx")
        stdout = run([BLENDER, "--background", "--factory-startup", "--python", SCRIPT, "--",
                      "--input", inputs[link], "--output", output,
                      "--name", object_name, "--target-tris", str(targets[link]),
                      "--scale", str(scale_overrides.get(link, 1.0))])
        line = next((l for l in stdout.splitlines() if l.startswith("RESULT|")), "")
        if not line:
            raise SystemExit(f"Blender 未返回结果：{link}\n{stdout[-2000:]}")
        print("  " + line)

        fields = dict(part.split("=", 1) for part in line.split("|")[1:] if "=" in part)
        boundary = int(fields.get("boundary", "0"))
        edges = int(fields.get("edges", "1"))
        if boundary > max(50, int(edges * 0.02)):
            warnings.append(f"{link}: 边界边 {boundary}/{edges} 偏高，可能有破面")

    if warnings:
        print("  WARN " + "；".join(warnings))

    # 3) 生成机型配置。
    args = argparse.Namespace(
        input=os.path.join(root, "urdf", f"{spec['key']}_macro.xacro"),
        output=os.path.join(asset_dir, spec["config_name"]),
        model_id=spec["model_id"],
        display_name=spec["display_name"],
        variant=spec["variant"],
        payload=spec["payload"],
        total_mass=None,
        repeatability=None,
        manual="",
        source_urdf=f"{fetch_abb_models.REPO}@{fetch_abb_models.COMMIT[:7]}",
        inertia_note=spec["inertia_note"],
        mesh_root="Meshes/",
        material=spec["material"],
    )
    config = urdf2config.build_config(args)
    with open(args.output, "w", encoding="utf-8", newline="\n") as handle:
        import json
        json.dump(config, handle, indent=2, ensure_ascii=False)
        handle.write("\n")
    print(f"  JSON: {args.output}")


def main(argv: list) -> int:
    names = argv[1:] or list(MODELS)
    for name in names:
        if name not in MODELS:
            raise SystemExit(f"未知机型：{name}（可用：{', '.join(MODELS)}）")
        if not os.path.exists(os.path.join("Tools", "robot_sources", MODELS[name]["key"])):
            fetch_abb_models.fetch_model(MODELS[name]["key"], check_only=False)
        build_model(name)
    return 0


if __name__ == "__main__":
    raise SystemExit(main(sys.argv))
