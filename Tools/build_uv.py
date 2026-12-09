#!/usr/bin/env python3
"""批量给两台机型的连杆 FBX 展开 UV。

默认干跑：结果写到 Temp/uv_pbr_work/unwrapped/，不改动 Assets。
加 --apply 才覆盖 Assets 下原文件（覆盖前自动备份到 Temp/uv_pbr_backup/）。

用法：
    python Tools/build_uv.py            # 干跑并打印对照表
    python Tools/build_uv.py --apply    # 覆盖 Assets（保留 .fbx.meta）
"""

from __future__ import annotations

import argparse
import json
import os
import shutil
import subprocess
import sys

ROBOTS = ("IRB1200", "IRB2600")
MESHES = ("base", "link1", "link2", "link3", "link4", "link5", "link6")


def parse_args() -> argparse.Namespace:
    parser = argparse.ArgumentParser()
    parser.add_argument("--apply", action="store_true", help="覆盖 Assets 下的 FBX")
    parser.add_argument("--blender", default=r"D:\Blender\blender.exe")
    parser.add_argument("--script", default="Tools/blender_uv_unwrap.py")
    parser.add_argument("--staging", default="Tools/.work/unwrapped")
    parser.add_argument("--backup", default="Tools/.work/backup")
    parser.add_argument("--texels", type=int, default=2048)
    parser.add_argument("--texel-density", type=float, default=1024.0)
    parser.add_argument("--min-uv-fill", type=float, default=0.05)
    parser.add_argument("--only", default="", help="只处理指定机型")
    return parser.parse_args()


def run_one(blender: str, script: str, source: str, output: str,
            name: str, report: str, args: argparse.Namespace) -> dict:
    command = [
        blender, "--background", "--factory-startup", "--python", script, "--",
        "--input", source, "--output", output, "--name", name,
        "--texels", str(args.texels),
        "--texel-density", str(args.texel_density),
        "--min-uv-fill", str(args.min_uv_fill),
        "--report", report,
    ]
    completed = subprocess.run(command, capture_output=True, text=True, encoding="utf-8", errors="replace")
    if completed.returncode != 0:
        raise RuntimeError(f"Blender 失败（{name}）：{completed.stderr[-800:]}")
    for line in completed.stdout.splitlines():
        if line.startswith("RESULT|"):
            return json.loads(open(report, encoding="utf-8").read())
    raise RuntimeError(f"没有拿到 RESULT 行（{name}）\n{completed.stdout[-800:]}")


def main() -> int:
    args = parse_args()
    if not os.path.isfile(args.blender):
        print(f"ERROR|blender_missing|{args.blender}")
        return 2

    os.makedirs(args.staging, exist_ok=True)
    rows = []
    failures = []
    for robot in ROBOTS:
        if args.only and robot != args.only:
            continue
        for mesh in MESHES:
            source = f"Assets/Robots/{robot}/Meshes/{mesh}.fbx"
            if not os.path.isfile(source):
                failures.append(f"{robot}/{mesh}: 源文件缺失")
                continue
            name = mesh
            if args.apply:
                backup = f"{args.backup}/{robot}/{mesh}.fbx"
                os.makedirs(os.path.dirname(backup), exist_ok=True)
                if not os.path.isfile(backup):
                    shutil.copy2(source, backup)
                output = source
                report = f"{args.staging}/{robot}/{mesh}_uv.json"
            else:
                output = f"{args.staging}/{robot}/{mesh}.fbx"
                report = f"{args.staging}/{robot}/{mesh}_uv.json"
            os.makedirs(os.path.dirname(output), exist_ok=True)
            os.makedirs(os.path.dirname(report), exist_ok=True)
            try:
                data = run_one(args.blender, args.script, source, output, name, report, args)
            except Exception as error:  # noqa: BLE001 - 汇总后统一报告
                failures.append(f"{robot}/{mesh}: {error}")
                continue
            data["robot"] = robot
            data["mesh"] = mesh
            rows.append(data)
            print(
                f"OK|{robot}/{mesh}|tris={data['tris'][0]}->{data['tris'][1]}"
                f"|islands={data['uv_islands']}|uv_area={data['uv_area']:.4f}"
                f"|floor={data['uv_floor_applied']}|scale={data['uv_scale']:.4f}"
                f"|bounds_delta={max(abs(data['bounds_after'][0][i] - data['bounds_before'][0][i]) for i in range(3)):.6f}"
            )

    summary = {
        "mode": "apply" if args.apply else "dry-run",
        "processed": len(rows),
        "failures": failures,
        "triangles_changed": [f"{r['robot']}/{r['mesh']}" for r in rows if r["tris"][0] != r["tris"][1]],
        "geometry_changed": [
            f"{r['robot']}/{r['mesh']}" for r in rows
            if max(abs(r["bounds_after"][0][i] - r["bounds_before"][0][i]) for i in range(3)) > 1e-5
        ],
        "overlap_risk": [f"{r['robot']}/{r['mesh']}" for r in rows if r["uv_overlap_risk"]],
    }
    print("SUMMARY|" + json.dumps(summary, ensure_ascii=False))
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
