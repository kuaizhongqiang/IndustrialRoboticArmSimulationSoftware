#!/usr/bin/env python3
"""Merge approved estimates into robot model configs (加速度/惯性/整机质量/重复定位精度).

Decisions recorded 2026-12-11 (user approved):
  1. a_max = v_max / 0.25 s, j_max = 10 * a_max, marked in source.estimated
  2. IRB 2600 mass/COM/inertia from collision-mesh uniform-density estimate (Q-11)
  3. total_mass / repeatability filled from approved values

Only fills null fields; never overwrites an existing vendor/estimated value.

Usage:
    python Tools/apply_estimated_model_params.py
"""

from __future__ import annotations

import json
import math
import os

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
ACCEL_WINDOW_S = 0.25
JERK_FACTOR = 10.0

TARGETS = [
    {
        "config": "Assets/Robots/IRB1200/irb1200_5_90.json",
        "total_mass": 54.0,
        "repeatability": 0.02,
        "inertia_estimate": None,
        "note": "关节加速度按 v_max/0.25s 估算；整机质量 54 kg 来自评审核实的 ABB 数据表，重复定位精度 0.02 mm 来自项目文档示例值（未经手册逐项核对）。",
    },
    {
        "config": "Assets/Robots/IRB2600/irb2600_12_165.json",
        "total_mass": 230.0,
        "repeatability": 0.06,
        "inertia_estimate": "Tools/.work/irb2600_estimate_collision.json",
        "note": "关节加速度按 v_max/0.25s 估算；连杆质量/质心/惯量由 collision STL 均匀密度积分估算（Tools/estimate_model_params.py）；整机质量与重复定位精度为估算值，非厂商数据。",
    },
]


def fill(config: str, total_mass: float, repeatability: float,
         inertia_estimate: str | None, note: str) -> None:
    config_path = config
    path = os.path.join(ROOT, config_path)
    with open(path, "r", encoding="utf-8") as handle:
        cfg = json.load(handle)

    estimate = None
    if inertia_estimate:
        with open(os.path.join(ROOT, inertia_estimate), "r", encoding="utf-8") as handle:
            estimate = json.load(handle)

    source = cfg.setdefault("source", {})
    estimated = list(source.get("estimated") or [])
    pending = list(source.get("pending") or [])

    for joint in cfg["joints"]:
        v = joint.get("max_velocity_deg_s")
        if joint.get("max_acceleration_deg_s2") is None and v is not None:
            a = v / ACCEL_WINDOW_S
            joint["max_acceleration_deg_s2"] = round(a, 6)
            estimated.append(f"joints[{joint['index']}].max_acceleration_deg_s2")
        if joint.get("max_jerk_deg_s3") is None and joint.get("max_acceleration_deg_s2") is not None:
            joint["max_jerk_deg_s3"] = round(joint["max_acceleration_deg_s2"] * JERK_FACTOR, 6)
            estimated.append(f"joints[{joint['index']}].max_jerk_deg_s3")

    if cfg.get("total_mass_kg") is None:
        cfg["total_mass_kg"] = total_mass
        estimated.append("total_mass_kg")
    if cfg.get("repeatability_mm") is None:
        cfg["repeatability_mm"] = repeatability
        estimated.append("repeatability_mm")

    if estimate:
        for link, est in zip(cfg["links"], estimate["links"]):
            if link.get("mass_kg") is None:
                link["mass_kg"] = est["mass_kg"]
            if link.get("com_m") is None:
                link["com_m"] = est["com_m"]
            if link.get("inertia_kgm2") is None:
                link["inertia_kgm2"] = est["inertia_kgm2"]
        estimated.extend(["links[].mass_kg", "links[].com_m", "links[].inertia_kgm2"])

    source["estimated"] = sorted(set(estimated))
    # pending entries are wildcards (e.g. joints[].max_acceleration_deg_s2);
    # estimated entries are per-joint, so match by field suffix.
    estimated_fields = {item.split("].")[-1].split("[")[0] for item in source["estimated"]}
    pending = [p for p in pending if p.split("].")[-1].split("[")[0] not in estimated_fields]
    source["pending"] = sorted(set(pending))
    source["inertia_note"] = note

    mass_check = source.setdefault("mass_check", {})
    total = sum(link["mass_kg"] for link in cfg["links"] if link.get("mass_kg") is not None)
    mass_check["sum_link_kg"] = round(total, 5)
    mass_check["total_kg"] = cfg["total_mass_kg"]
    mass_check["deviation_pct"] = round(
        (total - cfg["total_mass_kg"]) / cfg["total_mass_kg"] * 100.0, 4)
    mass_check["verified"] = False

    with open(path, "w", encoding="utf-8", newline="\n") as handle:
        json.dump(cfg, handle, indent=2, ensure_ascii=False)
        handle.write("\n")
    print(f"OK|{config_path}|est={len(source['estimated'])}|pending={len(source['pending'])}|dev={mass_check['deviation_pct']}%")


def main() -> int:
    for target in TARGETS:
        fill(**target)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
