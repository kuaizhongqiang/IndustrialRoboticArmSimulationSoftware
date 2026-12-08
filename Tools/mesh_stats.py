#!/usr/bin/env python3
"""统计 OBJ / STL 的三角面数与包围盒，仅依赖标准库。

用于验证"DAE 转出的 OBJ"与"同链路 collision STL"是否处于同一坐标系与量级。

用法：
    python Tools/mesh_stats.py <file.obj|file.stl> [...]
"""

from __future__ import annotations

import struct
import sys


def empty_bounds() -> list:
    return [[float("inf")] * 3, [float("-inf")] * 3]


def grow(bounds: list, x: float, y: float, z: float) -> None:
    low, high = bounds
    for axis, value in enumerate((x, y, z)):
        low[axis] = min(low[axis], value)
        high[axis] = max(high[axis], value)


def read_obj(path: str) -> tuple:
    bounds = empty_bounds()
    faces = 0
    with open(path, "r", encoding="utf-8", errors="replace") as handle:
        for line in handle:
            if line.startswith("v "):
                parts = line.split()
                grow(bounds, float(parts[1]), float(parts[2]), float(parts[3]))
            elif line.startswith("f "):
                faces += max(0, len(line.split()) - 3)
    return faces, bounds


def read_stl(path: str) -> tuple:
    with open(path, "rb") as handle:
        head = handle.read(84)
        if len(head) == 84:
            count = struct.unpack("<I", head[80:84])[0]
            expected = 84 + count * 50
            if expected == handle.seek(0, 2):
                handle.seek(84)
                bounds = empty_bounds()
                for _ in range(count):
                    chunk = handle.read(50)
                    values = struct.unpack("<12f", chunk[:48])
                    for corner in range(3):
                        grow(bounds, values[3 + corner * 3],
                             values[4 + corner * 3], values[5 + corner * 3])
                return count, bounds

    bounds = empty_bounds()
    faces = 0
    vertex = None
    with open(path, "r", encoding="utf-8", errors="replace") as handle:
        for line in handle:
            parts = line.split()
            if len(parts) == 4 and parts[0] == "vertex":
                grow(bounds, float(parts[1]), float(parts[2]), float(parts[3]))
                vertex = True
            elif parts[:1] == ["endloop"]:
                faces += 1
                vertex = vertex or False
    if not any(v != float("inf") for v in bounds[0]):
        raise ValueError(f"{path}: 无法识别为二进制或 ASCII STL")
    return faces, bounds


def report(path: str) -> None:
    lower = path.lower()
    if lower.endswith(".obj"):
        faces, bounds = read_obj(path)
    elif lower.endswith(".stl"):
        faces, bounds = read_stl(path)
    else:
        raise ValueError(f"不支持的格式：{path}")

    low, high = bounds
    print(f"STATS|{path}|tris={faces}"
          f"|min={low[0]:.4f},{low[1]:.4f},{low[2]:.4f}"
          f"|max={high[0]:.4f},{high[1]:.4f},{high[2]:.4f}"
          f"|size={high[0] - low[0]:.4f},{high[1] - low[1]:.4f},{high[2] - low[2]:.4f}")


def main(argv: list) -> int:
    if len(argv) < 2:
        print(__doc__)
        return 2
    for path in argv[1:]:
        report(path)
    return 0


if __name__ == "__main__":
    raise SystemExit(main(sys.argv))
