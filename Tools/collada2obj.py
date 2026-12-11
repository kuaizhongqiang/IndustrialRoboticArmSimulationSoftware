#!/usr/bin/env python3
"""COLLADA(.dae) -> OBJ 转换器，仅依赖 Python 标准库。

Blender 5.x 已移除 COLLADA 导入器，而 ABB 开源机型包的视觉网格是 DAE，
因此先用本脚本把几何转成 OBJ，再交给 Blender 做减面与 FBX 导出。

只做几何搬运，不做单位换算、不减面、不改轴向：OBJ 顶点坐标与 DAE 中
`<float_array>` 完全一致（即 ROS 连杆坐标系下的米制坐标）。

用法：
    python Tools/collada2obj.py <input.dae> <output.obj>
    python Tools/collada2obj.py <input.dae> <output.obj> --stats
"""

from __future__ import annotations

import math
import sys
import xml.etree.ElementTree as ET

IDENTITY = (1.0, 0.0, 0.0, 0.0,
            0.0, 1.0, 0.0, 0.0,
            0.0, 0.0, 1.0, 0.0,
            0.0, 0.0, 0.0, 1.0)


def tag_of(element: ET.Element) -> str:
    return element.tag.rsplit('}', 1)[-1]


def parse_matrix(text: str) -> tuple:
    """COLLADA 以列优先存储 16 个浮点数，这里转成本文件使用的行优先表示。"""
    values = [float(v) for v in text.split()]
    if len(values) != 16:
        raise ValueError(f"matrix 需要 16 个值，实际 {len(values)}")
    return tuple(values[col * 4 + row] for row in range(4) for col in range(4))


def multiply(a: tuple, b: tuple) -> tuple:
    out = []
    for row in range(4):
        for col in range(4):
            out.append(sum(a[row * 4 + k] * b[k * 4 + col] for k in range(4)))
    return tuple(out)


def transform_point(m: tuple, x: float, y: float, z: float) -> tuple:
    return (
        m[0] * x + m[1] * y + m[2] * z + m[3],
        m[4] * x + m[5] * y + m[6] * z + m[7],
        m[8] * x + m[9] * y + m[10] * z + m[11],
    )


def node_local_matrix(node: ET.Element) -> tuple:
    """按文档顺序左乘各变换（translate/rotate/scale/matrix），与 COLLADA 语义一致。"""
    m = IDENTITY
    for child in node:
        t = tag_of(child)
        if t == "matrix":
            m = multiply(m, parse_matrix(child.text or ""))
        elif t == "translate":
            v = [float(x) for x in (child.text or "").split()]
            m = multiply(m, (1.0, 0.0, 0.0, v[0],
                             0.0, 1.0, 0.0, v[1],
                             0.0, 0.0, 1.0, v[2],
                             0.0, 0.0, 0.0, 1.0))
        elif t == "scale":
            v = [float(x) for x in (child.text or "").split()]
            m = multiply(m, (v[0], 0.0, 0.0, 0.0,
                             0.0, v[1], 0.0, 0.0,
                             0.0, 0.0, v[2], 0.0,
                             0.0, 0.0, 0.0, 1.0))
        elif t == "rotate":
            axis_x, axis_y, axis_z, deg = [float(x) for x in (child.text or "").split()]
            m = multiply(m, rotation_matrix(axis_x, axis_y, axis_z, math.radians(deg)))
    return m


def rotation_matrix(ax: float, ay: float, az: float, rad: float) -> tuple:
    norm = math.sqrt(ax * ax + ay * ay + az * az)
    if norm == 0.0:
        return IDENTITY
    x, y, z = ax / norm, ay / norm, az / norm
    c, s = math.cos(rad), math.sin(rad)
    t = 1.0 - c
    return (t * x * x + c, t * x * y - s * z, t * x * z + s * y, 0.0,
            t * x * y + s * z, t * y * y + c, t * y * z - s * x, 0.0,
            t * x * z - s * y, t * y * z + s * x, t * z * z + c, 0.0,
            0.0, 0.0, 0.0, 1.0)


def read_sources(mesh: ET.Element) -> dict:
    """`<source id>` -> 浮点数组。"""
    result = {}
    for src in mesh:
        if tag_of(src) != "source":
            continue
        for child in src:
            if tag_of(child) == "float_array":
                result[src.get("id")] = [float(v) for v in (child.text or "").split()]
    return result


def read_vertices(mesh: ET.Element) -> dict:
    """`<vertices id>` -> POSITION 对应的 source id。"""
    result = {}
    for el in mesh:
        if tag_of(el) != "vertices":
            continue
        for child in el:
            if tag_of(child) == "input" and child.get("semantic") == "POSITION":
                result[el.get("id")] = (child.get("source") or "").lstrip("#")
    return result


def iter_scene_nodes(element: ET.Element, parent: tuple):
    """深度优先遍历场景节点，产出 (世界矩阵, node 元素)。"""
    for child in element:
        if tag_of(child) != "node":
            continue
        world = multiply(parent, node_local_matrix(child))
        yield world, child
        yield from iter_scene_nodes(child, world)


def triangulate_primitive(prim: ET.Element, sources: dict, vertices: dict):
    """把 triangles/polylist 展开为顶点坐标三元组列表。"""
    inputs = []
    for child in prim:
        if tag_of(child) != "input":
            continue
        semantic = child.get("semantic")
        source = (child.get("source") or "").lstrip("#")
        if semantic == "VERTEX":
            # 三角面通常引用 <vertices>，真正的坐标在它内部的 POSITION source。
            semantic = "POSITION"
            source = vertices.get(source, source)
        inputs.append((int(child.get("offset", "0")), semantic, source))
    if not inputs:
        return []

    stride = max(offset for offset, _, _ in inputs) + 1
    position_source = None
    for _, semantic, source in inputs:
        if semantic == "POSITION":
            position_source = source
            break
    if position_source is None or position_source not in sources:
        return []

    coords = sources[position_source]
    index_el = [c for c in prim if tag_of(c) == "p"]
    if not index_el:
        return []
    indices = [int(v) for v in (index_el[0].text or "").split()]

    kind = tag_of(prim)
    result = []
    if kind == "triangles":
        for base in range(0, len(indices) - 3 * stride + 1, 3 * stride):
            corners = []
            for corner in range(3):
                i = (indices[base + corner * stride + next(o for o, s, _ in inputs
                                                          if s == "POSITION")]) * 3
                corners.append((coords[i], coords[i + 1], coords[i + 2]))
            result.append(tuple(corners))
    elif kind == "polylist":
        vcount_el = [c for c in prim if tag_of(c) == "vcount"]
        if not vcount_el:
            return []
        counts = [int(v) for v in (vcount_el[0].text or "").split()]
        pos_offset = next(o for o, s, _ in inputs if s == "POSITION")
        cursor = 0
        for count in counts:
            ring = []
            for _ in range(count):
                i = indices[cursor + pos_offset] * 3
                ring.append((coords[i], coords[i + 1], coords[i + 2]))
                cursor += stride
            for k in range(1, count - 1):
                result.append((ring[0], ring[k], ring[k + 1]))
    return result


def convert(dae_path: str) -> list:
    """返回世界坐标下的三角面列表。"""
    root = ET.parse(dae_path).getroot()

    geometries = {}
    for geometry in root.iter():
        if tag_of(geometry) != "geometry":
            continue
        mesh = next((c for c in geometry if tag_of(c) == "mesh"), None)
        if mesh is not None:
            geometries[geometry.get("id")] = mesh

    scenes = [el for el in root if tag_of(el) == "library_visual_scenes"]
    triangles = []
    for library in scenes:
        for visual_scene in library:
            if tag_of(visual_scene) != "visual_scene":
                continue
            for world, node in iter_scene_nodes(visual_scene, IDENTITY):
                for instance in node:
                    if tag_of(instance) != "instance_geometry":
                        continue
                    mesh = geometries.get((instance.get("url") or "").lstrip("#"))
                    if mesh is None:
                        continue
                    sources = read_sources(mesh)
                    vertices = read_vertices(mesh)
                    for prim in mesh:
                        if tag_of(prim) not in ("triangles", "polylist"):
                            continue
                        for tri in triangulate_primitive(prim, sources, vertices):
                            triangles.append(tuple(transform_point(world, *p) for p in tri))
    return triangles


def transform_normal(m: tuple, x: float, y: float, z: float) -> tuple:
    """法线只受 3x3 旋转部分影响；DAE 的连杆节点不含非均匀缩放，直接变换并归一化。"""
    nx = m[0] * x + m[1] * y + m[2] * z
    ny = m[4] * x + m[5] * y + m[6] * z
    nz = m[8] * x + m[9] * y + m[10] * z
    length = math.sqrt(nx * nx + ny * ny + nz * nz)
    if length < 1e-12:
        return (0.0, 0.0, 1.0)
    return (nx / length, ny / length, nz / length)


def collect_preserved(dae_path: str):
    """保真解析：保留 polylist 多边形与逐角 NORMAL。

    返回 (positions, normals, faces)：每个 (位置, 法线) 组合一个顶点，
    同一位置的不同硬边法线自动分裂，同一位置同一法线保持共享。
    """
    root = ET.parse(dae_path).getroot()

    geometries = {}
    for geometry in root.iter():
        if tag_of(geometry) != "geometry":
            continue
        mesh = next((c for c in geometry if tag_of(c) == "mesh"), None)
        if mesh is not None:
            geometries[geometry.get("id")] = mesh

    positions: list = []
    normals: list = []
    faces: list = []
    cache: dict = {}

    def add_corner(point, normal) -> int:
        key = (round(point[0], 7), round(point[1], 7), round(point[2], 7),
               round(normal[0], 6), round(normal[1], 6), round(normal[2], 6))
        index = cache.get(key)
        if index is None:
            positions.append(point)
            normals.append(normal)
            index = len(positions) - 1
            cache[key] = index
        return index + 1  # OBJ 索引从 1 开始

    for library in root:
        if tag_of(library) != "library_visual_scenes":
            continue
        for visual_scene in library:
            if tag_of(visual_scene) != "visual_scene":
                continue
            for world, node in iter_scene_nodes(visual_scene, IDENTITY):
                for instance in node:
                    if tag_of(instance) != "instance_geometry":
                        continue
                    mesh = geometries.get((instance.get("url") or "").lstrip("#"))
                    if mesh is None:
                        continue
                    sources = read_sources(mesh)
                    vertices = read_vertices(mesh)
                    for prim in mesh:
                        kind = tag_of(prim)
                        if kind not in ("triangles", "polylist"):
                            continue
                        inputs = []
                        for child in prim:
                            if tag_of(child) != "input":
                                continue
                            semantic = child.get("semantic")
                            source = (child.get("source") or "").lstrip("#")
                            if semantic == "VERTEX":
                                semantic = "POSITION"
                                source = vertices.get(source, source)
                            inputs.append((int(child.get("offset", "0")), semantic, source))
                        if not inputs:
                            continue
                        stride = max(offset for offset, _, _ in inputs) + 1
                        pos_offset = next((o for o, s, _ in inputs if s == "POSITION"), None)
                        nrm_offset = next((o for o, s, _ in inputs if s == "NORMAL"), None)
                        pos_source = next((src for _, s, src in inputs if s == "POSITION"), None)
                        nrm_source = next((src for _, s, src in inputs if s == "NORMAL"), None)
                        if pos_offset is None or pos_source not in sources:
                            continue
                        coords = sources[pos_source]
                        normals_array = sources.get(nrm_source, None) if nrm_source else None
                        index_el = next((c for c in prim if tag_of(c) == "p"), None)
                        if index_el is None:
                            continue
                        indices = [int(v) for v in (index_el.text or "").split()]

                        if kind == "triangles":
                            counts = [3] * (len(indices) // (3 * stride))
                        else:
                            vcount_el = next((c for c in prim if tag_of(c) == "vcount"), None)
                            counts = [int(v) for v in (vcount_el.text or "").split()] if vcount_el is not None else []

                        cursor = 0
                        for count in counts:
                            face = []
                            for _ in range(count):
                                pi = indices[cursor + pos_offset] * 3
                                point = transform_point(world, coords[pi], coords[pi + 1], coords[pi + 2])
                                if normals_array is not None and nrm_offset is not None:
                                    ni = indices[cursor + nrm_offset] * 3
                                    normal = transform_normal(world, normals_array[ni],
                                                              normals_array[ni + 1], normals_array[ni + 2])
                                else:
                                    normal = (0.0, 0.0, 1.0)
                                face.append(add_corner(point, normal))
                                cursor += stride
                            if len(face) >= 3:
                                faces.append(face)
    return positions, normals, faces


def write_obj_preserved(positions: list, normals: list, faces: list, obj_path: str) -> tuple:
    min_v = [float("inf")] * 3
    max_v = [float("-inf")] * 3
    lines = ["# 由 Tools/collada2obj.py --with-normals 生成：保留多边形与逐角法线\n"]
    for point in positions:
        for axis in range(3):
            min_v[axis] = min(min_v[axis], point[axis])
            max_v[axis] = max(max_v[axis], point[axis])
        lines.append(f"v {point[0]:.6f} {point[1]:.6f} {point[2]:.6f}\n")
    for normal in normals:
        lines.append(f"vn {normal[0]:.6f} {normal[1]:.6f} {normal[2]:.6f}\n")
    for face in faces:
        lines.append("f " + " ".join(f"{index}//{index}" for index in face) + "\n")
    with open(obj_path, "w", encoding="utf-8", newline="\n") as handle:
        handle.writelines(lines)
    return len(positions), len(faces), (min_v, max_v)


def write_obj(triangles: list, obj_path: str) -> tuple:
    """写出 OBJ 并返回 (顶点数, 三角面数, 包围盒)。"""
    min_v = [float("inf")] * 3
    max_v = [float("-inf")] * 3
    lines = ["# 由 Tools/collada2obj.py 从 COLLADA 生成，坐标未做任何变换\n"]
    vertex_count = 0
    for tri in triangles:
        corners = []
        for vertex in tri:
            for axis in range(3):
                min_v[axis] = min(min_v[axis], vertex[axis])
                max_v[axis] = max(max_v[axis], vertex[axis])
            lines.append(f"v {vertex[0]:.6f} {vertex[1]:.6f} {vertex[2]:.6f}\n")
            vertex_count += 1
            corners.append(vertex_count)
        lines.append(f"f {corners[0]} {corners[1]} {corners[2]}\n")

    with open(obj_path, "w", encoding="utf-8", newline="\n") as handle:
        handle.writelines(lines)
    return len(triangles) * 3, len(triangles), (min_v, max_v)


def main(argv: list) -> int:
    if len(argv) < 3:
        print(__doc__)
        return 2
    dae_path, obj_path = argv[1], argv[2]
    stats = "--stats" in argv[3:]
    preserve = "--with-normals" in argv[3:]

    if preserve:
        positions, normals, faces = collect_preserved(dae_path)
        if not faces:
            print(f"ERROR: {dae_path} 中没有可转换的面", file=sys.stderr)
            return 1
        verts, polys, (min_v, max_v) = write_obj_preserved(positions, normals, faces, obj_path)
        if stats:
            print(f"STATS|{obj_path}|verts={verts}|polys={polys}|normals={len(normals)}"
                  f"|min={min_v[0]:.4f},{min_v[1]:.4f},{min_v[2]:.4f}"
                  f"|max={max_v[0]:.4f},{max_v[1]:.4f},{max_v[2]:.4f}"
                  f"|size={max_v[0] - min_v[0]:.4f},{max_v[1] - min_v[1]:.4f},{max_v[2] - min_v[2]:.4f}")
        return 0

    triangles = convert(dae_path)
    if not triangles:
        print(f"ERROR: {dae_path} 中没有可转换的三角面", file=sys.stderr)
        return 1

    verts, tris, (min_v, max_v) = write_obj(triangles, obj_path)
    if stats:
        print(f"STATS|{obj_path}|verts={verts}|tris={tris}"
              f"|min={min_v[0]:.4f},{min_v[1]:.4f},{min_v[2]:.4f}"
              f"|max={max_v[0]:.4f},{max_v[1]:.4f},{max_v[2]:.4f}"
              f"|size={max_v[0] - min_v[0]:.4f},{max_v[1] - min_v[1]:.4f},{max_v[2] - min_v[2]:.4f}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main(sys.argv))
