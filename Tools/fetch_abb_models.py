#!/usr/bin/env python3
"""按固定 commit 抓取 ABB 机型源文件（xacro + 视觉/碰撞网格）。

源仓库：ros-industrial/abb（Apache-2.0），noetic-devel 维护线。
本脚本只做下载与校验，不修改内容；抓取结果写入 Tools/robot_sources/<model>/，
该目录不入库（见 .gitignore / ignore.conf），可由本脚本在任何机器上重建。

用法：
    python Tools/fetch_abb_models.py                # 抓取全部机型
    python Tools/fetch_abb_models.py irb1200_5_90   # 只抓取指定机型
    python Tools/fetch_abb_models.py --check        # 只校验已存在的文件
"""

from __future__ import annotations

import hashlib
import json
import os
import sys
import urllib.error
import urllib.request

REPO = "ros-industrial/abb"
COMMIT = "45f4769d826cf3ac62a65495f2db67b78b0c81df"
RAW = f"https://raw.githubusercontent.com/{REPO}/{COMMIT}/"
OUTPUT_ROOT = os.path.join("Tools", "robot_sources")

LINKS = ["base_link", "link_1", "link_2", "link_3", "link_4", "link_5", "link_6"]

MODELS = {
    "irb1200_5_90": {
        "support": "abb_irb1200_support",
        "variant": "irb1200_5_90",
        "visual_ext": "dae",
    },
    "irb2600_12_165": {
        "support": "abb_irb2600_support",
        "variant": "irb2600_12_165",
        "visual_ext": "stl",
    },
}


def sha256_of(path: str) -> str:
    digest = hashlib.sha256()
    with open(path, "rb") as handle:
        for chunk in iter(lambda: handle.read(1 << 20), b""):
            digest.update(chunk)
    return digest.hexdigest()


def files_for(spec: dict) -> list:
    """返回 (仓库内路径, 本地相对路径) 列表。"""
    support = spec["support"]
    variant = spec["variant"]
    ext = spec["visual_ext"]
    result = [
        (f"{support}/urdf/{variant}.xacro", f"urdf/{variant}.xacro"),
        (f"{support}/urdf/{variant}_macro.xacro", f"urdf/{variant}_macro.xacro"),
        (f"{support}/package.xml", "package.xml"),
        (f"{support}/LICENSE", "LICENSE"),
    ]
    for link in LINKS:
        result.append((f"{support}/meshes/{variant}/visual/{link}.{ext}",
                       f"visual/{link}.{ext}"))
        result.append((f"{support}/meshes/{variant}/collision/{link}.stl",
                       f"collision/{link}.stl"))
    return result


def download(url: str, target: str) -> None:
    os.makedirs(os.path.dirname(target), exist_ok=True)
    request = urllib.request.Request(url, headers={"User-Agent": "robot-model-pipeline"})
    with urllib.request.urlopen(request, timeout=120) as response:
        data = response.read()
    with open(target, "wb") as handle:
        handle.write(data)


def fetch_model(key: str, check_only: bool) -> dict:
    spec = MODELS[key]
    model_root = os.path.join(OUTPUT_ROOT, key)
    record = {"repo": REPO, "commit": COMMIT, "files": {}}

    for repo_path, local_path in files_for(spec):
        target = os.path.join(model_root, local_path)
        url = RAW + repo_path
        if not os.path.exists(target):
            if check_only:
                raise SystemExit(f"缺少文件：{target}")
            download(url, target)
            print(f"  + {local_path}")
        record["files"][local_path] = {
            "url": url,
            "bytes": os.path.getsize(target),
            "sha256": sha256_of(target),
        }

    manifest = os.path.join(model_root, "_sources.json")
    with open(manifest, "w", encoding="utf-8", newline="\n") as handle:
        json.dump(record, handle, indent=2, ensure_ascii=False)
        handle.write("\n")
    return record


def main(argv: list) -> int:
    check_only = "--check" in argv
    keys = [a for a in argv[1:] if not a.startswith("--")] or list(MODELS)

    for key in keys:
        if key not in MODELS:
            raise SystemExit(f"未知机型：{key}（可用：{', '.join(MODELS)}）")
        print(f"[{key}] {REPO}@{COMMIT[:10]}")
        record = fetch_model(key, check_only)
        total = sum(item["bytes"] for item in record["files"].values())
        print(f"  完成：{len(record['files'])} 个文件，{total / 1024 / 1024:.1f} MB")
    return 0


if __name__ == "__main__":
    raise SystemExit(main(sys.argv))
