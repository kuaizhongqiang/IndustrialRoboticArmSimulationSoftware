#!/usr/bin/env python3
"""把 ABB 机型 xacro/URDF 转成项目机型配置 JSON（M01 第 4.1 节结构）。

脚本只做机械转换：抽取关节链、限位、速度、连杆质量与惯量，单位 rad->deg。
不做数值合理性判断，也不补全缺失参数：厂商未提供的字段一律输出 null，
并在 source.pending 中列出，避免出现"看起来能跑但物理错误"的配置。

用法：
    python Tools/urdf2config.py \
        --input  Tools/robot_sources/irb1200_5_90/urdf/irb1200_5_90_macro.xacro \
        --output Assets/Robots/IRB1200/irb1200_5_90.json \
        --model-id ABB_IRB1200_5_09 --display-name "ABB IRB 1200-5/0.9" \
        --variant "5 kg / 0.9 m" --payload 5.0 \
        --source-urdf "ros-industrial/abb@45f4769"
"""

from __future__ import annotations

import argparse
import json
import math
import os
import re
import sys
import xml.etree.ElementTree as ET

EXPRESSION = re.compile(r"\$\{([^}]*)\}")
IDENTIFIER = re.compile(r"[A-Za-z_][A-Za-z_0-9]*")
SAFE_NAMES = {"pi": math.pi, "radians": math.radians, "rad": math.radians}


def evaluate(expression: str) -> float:
    """求值 xacro 内嵌表达式；只允许数字、四则运算和 pi/radians。"""
    for name in IDENTIFIER.findall(expression):
        if name not in SAFE_NAMES:
            raise ValueError(f"不支持的表达式标记：{name}（{expression}）")
    return float(eval(expression, {"__builtins__": {}}, dict(SAFE_NAMES)))  # noqa: S307


def substitute(text: str) -> str:
    """替换 ${prefix} 与 ${表达式}。"""
    def replace(match: re.Match) -> str:
        body = match.group(1).strip()
        if body == "prefix":
            return ""
        return repr(evaluate(body))

    return EXPRESSION.sub(replace, text)


def numbers(text: str | None, count: int, default: float = 0.0) -> list:
    if not text:
        return [default] * count
    values = [float(v) for v in text.replace(",", " ").split()]
    if len(values) != count:
        raise ValueError(f"需要 {count} 个数，实际 {len(values)}：{text}")
    return values


def tag_of(element: ET.Element) -> str:
    return element.tag.rsplit("}", 1)[-1]


def parse_model(path: str) -> tuple:
    with open(path, "r", encoding="utf-8") as handle:
        raw = handle.read()
    root = ET.fromstring(substitute(raw))

    joints = []
    for joint in root.iter():
        if tag_of(joint) != "joint":
            continue
        joint_type = joint.get("type")
        if joint_type not in ("revolute", "continuous"):
            continue
        origin = next((c for c in joint if tag_of(c) == "origin"), None)
        axis_el = next((c for c in joint if tag_of(c) == "axis"), None)
        limit = next((c for c in joint if tag_of(c) == "limit"), None)
        joints.append({
            "name": joint.get("name"),
            "type": "revolute",
            "origin_xyz": numbers(origin.get("xyz") if origin is not None else None, 3),
            "origin_rpy_deg": [math.degrees(v) for v in
                               numbers(origin.get("rpy") if origin is not None else None, 3)],
            "axis": numbers(axis_el.get("xyz") if axis_el is not None else None, 3, 1.0),
            "min_deg": math.degrees(float(limit.get("lower"))) if limit is not None else None,
            "max_deg": math.degrees(float(limit.get("upper"))) if limit is not None else None,
            "max_velocity_deg_s": math.degrees(float(limit.get("velocity")))
            if limit is not None and limit.get("velocity") else None,
        })

    links = []
    for link in root.iter():
        if tag_of(link) != "link":
            continue
        name = link.get("name")
        # 只保留本体连杆：base_link 与 link_1..link_6；flange / tool0 / base 等
        # 是为 ROS 生态补的辅助坐标系，不属于机型本体。
        if not name or not re.fullmatch(r"(base_link|link_[1-6])", name):
            continue
        inertial = next((c for c in link if tag_of(c) == "inertial"), None)
        entry = {"name": name, "mass_kg": None, "com_m": None, "inertia_kgm2": None}
        if inertial is not None:
            mass_el = next((c for c in inertial if tag_of(c) == "mass"), None)
            origin = next((c for c in inertial if tag_of(c) == "origin"), None)
            tensor = next((c for c in inertial if tag_of(c) == "inertia"), None)
            if mass_el is not None:
                entry["mass_kg"] = float(mass_el.get("value"))
            if origin is not None:
                entry["com_m"] = numbers(origin.get("xyz"), 3)
            if tensor is not None:
                entry["inertia_kgm2"] = {
                    key: float(tensor.get(key, 0.0)) for key in
                    ("ixx", "ixy", "ixz", "iyy", "iyz", "izz")
                }
        links.append(entry)

    return joints, links


def identity3() -> list:
    return [[1.0, 0.0, 0.0], [0.0, 1.0, 0.0], [0.0, 0.0, 1.0]]


def matmul(a: list, b: list) -> list:
    return [[sum(a[i][k] * b[k][j] for k in range(3)) for j in range(3)] for i in range(3)]


def matvec(a: list, v: list) -> list:
    return [sum(a[i][k] * v[k] for k in range(3)) for i in range(3)]


def rpy_to_matrix(roll: float, pitch: float, yaw: float) -> list:
    cr, sr = math.cos(roll), math.sin(roll)
    cp, sp = math.cos(pitch), math.sin(pitch)
    cy, sy = math.cos(yaw), math.sin(yaw)
    rz = [[cy, -sy, 0.0], [sy, cy, 0.0], [0.0, 0.0, 1.0]]
    ry = [[cp, 0.0, sp], [0.0, 1.0, 0.0], [-sp, 0.0, cp]]
    rx = [[1.0, 0.0, 0.0], [0.0, cr, -sr], [0.0, sr, cr]]
    return matmul(matmul(rz, ry), rx)


def matrix_to_rpy(m: list) -> list:
    pitch = math.asin(max(-1.0, min(1.0, -m[2][0])))
    roll = math.atan2(m[2][1], m[2][2])
    yaw = math.atan2(m[1][0], m[0][0])
    return [roll, pitch, yaw]


def parse_flange(root: ET.Element, start_link: str = "link_6") -> tuple:
    """Compose the fixed chain from link_6 to tool0 (e.g. joint_6-flange + link_6-tool0)."""
    children = {}
    for joint in root.iter():
        if tag_of(joint) != "joint" or joint.get("type") != "fixed":
            continue
        parent = next((c for c in joint if tag_of(c) == "parent"), None)
        child = next((c for c in joint if tag_of(c) == "child"), None)
        if parent is None or child is None:
            continue
        origin = next((c for c in joint if tag_of(c) == "origin"), None)
        xyz = numbers(origin.get("xyz") if origin is not None else None, 3)
        rpy = numbers(origin.get("rpy") if origin is not None else None, 3)
        children[parent.get("link")] = (joint.get("name"), child.get("link"), xyz, rpy)

    rotation = identity3()
    position = [0.0, 0.0, 0.0]
    chain = []
    current = start_link
    for _ in range(8):
        if current not in children:
            break
        name, child, xyz, rpy = children[current]
        rj = rpy_to_matrix(*rpy)
        position = [position[i] + matvec(rotation, xyz)[i] for i in range(3)]
        rotation = matmul(rotation, rj)
        chain.append(name)
        current = child

    rpy_deg = [math.degrees(v) for v in matrix_to_rpy(rotation)]
    flange = {"origin_xyz_m": [round(v, 12) for v in position],
              "origin_rpy_deg": [round(v, 9) for v in rpy_deg]}
    return flange, chain


def merge_existing(existing: dict, generated: dict) -> dict:
    """Keep existing non-null values (manual/estimated fields, calibration) when regenerating."""
    result = dict(generated)
    for key, value in existing.items():
        if key not in result:
            result[key] = value
            continue
        if isinstance(result[key], dict) and isinstance(value, dict):
            result[key] = merge_existing(value, result[key])
        elif result[key] is None and value is not None:
            result[key] = value
    return result


def build_config(args: argparse.Namespace) -> dict:
    joints, links = parse_model(args.input)
    with open(args.input, "r", encoding="utf-8") as handle:
        flange_root = ET.fromstring(substitute(handle.read()))
    flange, flange_chain = parse_flange(flange_root)

    pending = []
    if args.total_mass is None:
        pending.append("total_mass_kg")
    if args.repeatability is None:
        pending.append("repeatability_mm")
    if any(link["mass_kg"] is None for link in links):
        pending.append("links[].mass_kg")
        pending.append("links[].com_m")
        pending.append("links[].inertia_kgm2")
    pending.append("joints[].max_acceleration_deg_s2")
    pending.append("joints[].max_jerk_deg_s3")

    mass_sum = sum(link["mass_kg"] for link in links if link["mass_kg"] is not None)
    incomplete_links = any(link["mass_kg"] is None for link in links)

    config = {
        "schema_version": "1.0",
        "model_id": args.model_id,
        "display_name": args.display_name,
        "manufacturer": "ABB",
        "variant": args.variant,
        "source": {
            "urdf": args.source_urdf,
            "manual": args.manual or None,
            "cad": None,
            "inertia_note": args.inertia_note,
            "flange_chain": flange_chain,
            "mass_check": {
                "sum_link_kg": round(mass_sum, 5) if not incomplete_links else None,
                "total_kg": args.total_mass,
                "deviation_pct": round((mass_sum - args.total_mass) / args.total_mass * 100.0, 3)
                if (args.total_mass and not incomplete_links) else None,
                "verified": False,
            },
            "pending": pending,
            "generated_by": "Tools/urdf2config.py",
        },
        "rated_payload_kg": args.payload,
        "total_mass_kg": args.total_mass,
        "repeatability_mm": args.repeatability,
        "flange": flange,
        "joints": [
            {
                "index": index,
                "name": f"J{index + 1}",
                "type": joint["type"],
                "axis": joint["axis"],
                "origin_xyz": joint["origin_xyz"],
                "origin_rpy": joint["origin_rpy_deg"],
                "min_deg": joint["min_deg"],
                "max_deg": joint["max_deg"],
                "max_velocity_deg_s": joint["max_velocity_deg_s"],
                "max_acceleration_deg_s2": None,
                "max_jerk_deg_s3": None,
            }
            for index, joint in enumerate(joints)
        ],
        "links": [
            {
                "index": index,
                "name": re.sub(r"^link_?(\d)$", r"link\1", link["name"]),
                "mass_kg": link["mass_kg"],
                "com_m": link["com_m"],
                "inertia_kgm2": link["inertia_kgm2"],
            }
            for index, link in enumerate(links)
        ],
        "tool": {
            "name": "Flange",
            "flange_to_tcp_xyz": [0.0, 0.0, 0.0],
            "flange_to_tcp_rpy": [0.0, 0.0, 0.0],
            "payload_mass_kg": 0.0,
            "payload_com_m": [0.0, 0.0, 0.0],
        },
        "visual": {
            "mesh_root": args.mesh_root,
            "material": args.material,
        },
    }
    return config


def main(argv: list) -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--input", required=True)
    parser.add_argument("--output", required=True)
    parser.add_argument("--model-id", required=True)
    parser.add_argument("--display-name", required=True)
    parser.add_argument("--variant", required=True)
    parser.add_argument("--payload", type=float, required=True)
    parser.add_argument("--total-mass", type=float, default=None)
    parser.add_argument("--repeatability", type=float, default=None)
    parser.add_argument("--manual", default="")
    parser.add_argument("--source-urdf", default="")
    parser.add_argument("--inertia-note", default="")
    parser.add_argument("--mesh-root", default="Meshes/")
    parser.add_argument("--material", default="Materials/Robot.mat")
    parser.add_argument("--merge-existing", action="store_true",
                        help="Preserve existing non-null fields (manual estimates, kinematics calibration).")
    args = parser.parse_args(argv[1:])

    config = build_config(args)
    if args.merge_existing and os.path.exists(args.output):
        with open(args.output, "r", encoding="utf-8") as handle:
            config = merge_existing(json.load(handle), config)
    os.makedirs(os.path.dirname(os.path.abspath(args.output)), exist_ok=True)
    with open(args.output, "w", encoding="utf-8", newline="\n") as handle:
        json.dump(config, handle, indent=2, ensure_ascii=False)
        handle.write("\n")

    joints = len(config["joints"])
    links = len(config["links"])
    mass = config["source"]["mass_check"]["sum_link_kg"]
    print(f"OK|{args.output}|joints={joints}|links={links}|sum_link_kg={mass}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main(sys.argv))
