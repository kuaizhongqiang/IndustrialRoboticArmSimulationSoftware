#!/usr/bin/env python3
"""Estimate link mass / COM / inertia from STL meshes by uniform-density integration.

Used for IRB 2600 whose upstream ROS package has no <inertial> tags (Q-11).
The method mirrors the IRB 1200 upstream estimate (mesh volume, uniform density):
  1. read binary/ASCII STL triangles
  2. accumulate signed volume, first moment, and second moment via tetrahedra
     formed by each triangle and the origin
  3. convert origin moments to COM-frame inertia tensor
  4. scale masses so that the sum equals --total-mass (self-consistent estimate)

Output is a JSON fragment to be merged into the model config; every emitted
value is marked as an estimate and must be recorded in source.estimated.

Usage:
    python Tools/estimate_model_params.py \
        --stl-dir Tools/robot_sources/irb2600_12_165/visual \
        --total-mass 231.0 \
        --output Tools/irb2600_estimate.json
"""

from __future__ import annotations

import argparse
import json
import math
import os
import struct
import sys
from typing import Iterable

Vec3 = tuple[float, float, float]
Mat3 = tuple[Vec3, Vec3, Vec3]


def read_triangles(path: str) -> list[tuple[Vec3, Vec3, Vec3]]:
    with open(path, "rb") as handle:
        head = handle.read(84)
        if len(head) == 84:
            count = struct.unpack("<I", head[80:84])[0]
            if 84 + count * 50 == os.path.getsize(path):
                handle.seek(84)
                tris = []
                for _ in range(count):
                    values = struct.unpack("<12f", handle.read(50)[:48])
                    a = (values[3], values[4], values[5])
                    b = (values[6], values[7], values[8])
                    c = (values[9], values[10], values[11])
                    tris.append((a, b, c))
                return tris
    tris = []
    tri = []
    with open(path, "r", encoding="utf-8", errors="replace") as handle:
        for line in handle:
            parts = line.split()
            if len(parts) == 4 and parts[0] == "vertex":
                tri.append((float(parts[1]), float(parts[2]), float(parts[3])))
                if len(tri) == 3:
                    tris.append((tri[0], tri[1], tri[2]))
                    tri = []
    return tris


def cross(a: Vec3, b: Vec3) -> Vec3:
    return (a[1] * b[2] - a[2] * b[1],
            a[2] * b[0] - a[0] * b[2],
            a[0] * b[1] - a[1] * b[0])


def integrate(triangles: Iterable[tuple[Vec3, Vec3, Vec3]]) -> tuple[float, Vec3, Mat3]:
    """Return (volume, first_moment, second_moment_matrix) with unit density."""
    volume = 0.0
    moment = [0.0, 0.0, 0.0]
    m2 = [[0.0] * 3 for _ in range(3)]
    for a, b, c in triangles:
        # signed tetra volume with apex at origin
        v6 = (a[0] * (b[1] * c[2] - b[2] * c[1])
              + a[1] * (b[2] * c[0] - b[0] * c[2])
              + a[2] * (b[0] * c[1] - b[1] * c[0]))
        vol = v6 / 6.0
        if abs(vol) < 1e-15:
            continue
        volume += vol
        s = [a[i] + b[i] + c[i] for i in range(3)]
        for i in range(3):
            moment[i] += vol * s[i] / 4.0
        # integral of x_i x_j over tetrahedron = V/20 (sum v_k v_k^T + S S^T)
        factor = vol / 20.0
        for i in range(3):
            for j in range(3):
                ss = a[i] * a[j] + b[i] * b[j] + c[i] * c[j] + s[i] * s[j]
                m2[i][j] += factor * ss
    return volume, (moment[0], moment[1], moment[2]), tuple(tuple(row) for row in m2)


def com_inertia(volume: float, moment: Vec3, m2: Mat3, mass: float) -> tuple[Vec3, dict]:
    if volume <= 0:
        raise ValueError("non-positive mesh volume")
    density = mass / volume
    com = tuple(moment[i] / volume for i in range(3))
    # inertia about origin for density=1
    io = [[0.0] * 3 for _ in range(3)]
    io[0][0] = (m2[1][1] + m2[2][2]) * density
    io[1][1] = (m2[0][0] + m2[2][2]) * density
    io[2][2] = (m2[0][0] + m2[1][1]) * density
    io[0][1] = io[1][0] = -m2[0][1] * density
    io[0][2] = io[2][0] = -m2[0][2] * density
    io[1][2] = io[2][1] = -m2[1][2] * density
    # parallel-axis to COM: I_com = I_o - m (|r|^2 I - r r^T)
    r2 = sum(v * v for v in com)
    for i in range(3):
        for j in range(3):
            shift = mass * ((r2 if i == j else 0.0) - com[i] * com[j])
            io[i][j] -= shift
    tensor = {
        "ixx": io[0][0], "ixy": io[0][1], "ixz": io[0][2],
        "iyy": io[1][1], "iyz": io[1][2], "izz": io[2][2],
    }
    return com, tensor


def main(argv: list) -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--stl-dir", required=True)
    parser.add_argument("--total-mass", type=float, required=True)
    parser.add_argument("--output", required=True)
    args = parser.parse_args(argv[1:])

    names = ["base_link"] + [f"link_{i}" for i in range(1, 7)]
    raw = []
    for name in names:
        path = os.path.join(args.stl_dir, f"{name}.stl")
        if not os.path.isfile(path):
            path = os.path.join(args.stl_dir, "collision", f"{name}.stl")
        if not os.path.isfile(path):
            raise FileNotFoundError(path)
        volume, moment, m2 = integrate(read_triangles(path))
        raw.append((name, volume, moment, m2))

    total_volume = sum(item[1] for item in raw)
    if total_volume <= 0:
        raise ValueError("total volume is non-positive; check mesh winding")
    density = args.total_mass / total_volume

    links = []
    for i, (name, volume, moment, m2) in enumerate(raw):
        mass = volume * density
        com, tensor = com_inertia(volume, moment, m2, mass)
        links.append({
            "index": i,
            "name": "base_link" if i == 0 else f"link{i}",
            "mass_kg": round(mass, 5),
            "com_m": [round(v, 6) for v in com],
            "inertia_kgm2": {k: round(v, 8) for k, v in tensor.items()},
        })

    result = {
        "method": "STL volume + uniform density (tetrahedral integration)",
        "total_mass_kg": args.total_mass,
        "density_kg_per_m3": round(density, 3),
        "source": "estimated, not vendor data (Q-11)",
        "links": links,
    }
    os.makedirs(os.path.dirname(os.path.abspath(args.output)), exist_ok=True)
    with open(args.output, "w", encoding="utf-8", newline="\n") as handle:
        json.dump(result, handle, indent=2, ensure_ascii=False)
        handle.write("\n")
    print(f"OK|{args.output}|links={len(links)}|sum_mass={sum(l['mass_kg'] for l in links):.5f}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main(sys.argv))
