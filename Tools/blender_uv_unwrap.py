#!/usr/bin/env python3
"""已有 FBX 网格 -> 展开 UV 后回写 FBX（Blender headless）。

用途：`build_models.py` 产出的连杆 FBX 没有 UV，无法承载 PBR 贴图。
本脚本在不改变几何（顶点位置、三角面、法线）的前提下补一层 UV：

    导入 FBX -> 烘焙变换 -> Smart UV Project -> Pack Islands
    -> 按统一纹素密度缩放 UV -> 导出 FBX

坐标系：导入与导出都使用与 `blender_mesh2fbx.py` 相同的 FBX 轴向参数，
且这里不添加任何镜像/旋转/缩放，几何保持原样。

纹素密度：UV 长度 = 世界长度(m) × density / texels。
取 density=1024 px/m、texels=2048 时，1 m 表面占半张贴图、约 1 mm/px；
所有连杆共用同一密度，因此同一张无缝贴图在各零件上的颗粒尺度一致。
UV 允许超出 0–1，贴图按 Repeat 平铺。

用法：
    blender --background --factory-startup --python Tools/blender_uv_unwrap.py -- \
        --input link6.fbx --output link6.fbx --name link6
"""

from __future__ import annotations

import argparse
import json
import math
import sys

import bpy
import bmesh


def parse_args() -> argparse.Namespace:
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    parser = argparse.ArgumentParser()
    parser.add_argument("--input", required=True)
    parser.add_argument("--output", required=True)
    parser.add_argument("--name", required=True)
    parser.add_argument("--texels", type=int, default=2048, help="目标贴图边长")
    parser.add_argument("--texel-density", type=float, default=1024.0, help="px/m")
    parser.add_argument("--min-uv-fill", type=float, default=0.05,
                        help="UV 面积占 0–1 空间的下限；小零件靠它保住可读的贴图细节")
    parser.add_argument("--angle-limit", type=float, default=66.0, help="智能投影角度阈值（度）")
    parser.add_argument("--island-margin", type=float, default=0.002)
    parser.add_argument("--dissolve-angle", type=float, default=0.0,
                        help="共面合并阈值（度）；0 关闭。合并后再 Beauty 重三角化可消除长条扇形三角")
    parser.add_argument("--smooth-angle", type=float, default=40.0,
                        help="重建法线时的平滑阈值（度）；0 表示全平面")
    parser.add_argument("--rebuild-normals", type=int, default=0,
                        help="1 = 清除导入的 custom normals 并按角度重建；0 = 保留原法线（与现有资产一致）")
    parser.add_argument("--report", default="")
    return parser.parse_args(argv)


def reset_scene() -> None:
    bpy.ops.wm.read_factory_settings(use_empty=True)


def import_mesh(path: str):
    bpy.ops.import_scene.fbx(filepath=path)
    meshes = [o for o in bpy.context.scene.objects if o.type == "MESH"]
    if not meshes:
        raise RuntimeError(f"导入后没有网格对象：{path}")
    bpy.ops.object.select_all(action="DESELECT")
    for obj in meshes:
        obj.select_set(True)
    bpy.context.view_layer.objects.active = meshes[0]
    if len(meshes) > 1:
        bpy.ops.object.join()
    obj = bpy.context.view_layer.objects.active
    obj.name = path  # 占位，稍后按 --name 重命名
    obj.data.name = obj.name
    return obj


def apply_transforms(obj) -> None:
    """把导入时放在对象上的旋转/缩放烘焙进网格，使多边形面积等于米制面积。"""
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)


def triangle_count(obj) -> int:
    obj.data.calc_loop_triangles()
    return len(obj.data.loop_triangles)


def bounds(obj) -> tuple:
    points = [obj.matrix_world @ v.co for v in obj.data.vertices]
    low = [min(p[i] for p in points) for i in range(3)]
    high = [max(p[i] for p in points) for i in range(3)]
    return low, high


def topology_stats(obj) -> tuple:
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    boundary = sum(1 for edge in bm.edges if len(edge.link_faces) == 1)
    non_manifold = sum(1 for edge in bm.edges if len(edge.link_faces) > 2)
    total = len(bm.edges)
    bm.free()
    return boundary, non_manifold, total


def uv_area(obj) -> float:
    """UV 总面积（0–1 空间的面积单位）。"""
    mesh = obj.data
    uv_layer = mesh.uv_layers.active
    if uv_layer is None:
        return 0.0
    uv = uv_layer.data
    total = 0.0
    for poly in mesh.polygons:
        loops = poly.loop_indices
        first = loops[0]
        for k in range(1, len(loops) - 1):
            a = uv[first].uv
            b = uv[loops[k]].uv
            c = uv[loops[k + 1]].uv
            total += abs((b.x - a.x) * (c.y - a.y) - (c.x - a.x) * (b.y - a.y)) * 0.5
    return total


def surface_area(obj) -> float:
    return sum(poly.area for poly in obj.data.polygons)


def dissolve_coplanar(obj, angle_deg: float) -> tuple:
    """合并严格共面的面，把大平面的长条扇形三角化还原成多边形。"""
    before = len(obj.data.polygons)
    bpy.context.view_layer.objects.active = obj
    obj.select_set(True)
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.mesh.dissolve_limited(angle_limit=math.radians(angle_deg),
                                  use_dissolve_boundaries=False)
    bpy.ops.object.mode_set(mode="OBJECT")
    return before, len(obj.data.polygons)


def triangulate_beauty(obj) -> None:
    """Beauty 三角化：让多边形内部的对角线尽量均匀，避免细长三角形。"""
    bpy.context.view_layer.objects.active = obj
    obj.select_set(True)
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.mesh.quads_convert_to_tris(quad_method="BEAUTY", ngon_method="BEAUTY")
    bpy.ops.object.mode_set(mode="OBJECT")


def rebuild_normals(obj, smooth_angle_deg: float) -> None:
    """清除导入的 custom split normals，按角度重建，避免旧平滑数据跨硬边污染平面。"""
    bpy.context.view_layer.objects.active = obj
    obj.select_set(True)
    try:
        bpy.ops.mesh.customdata_custom_splitnormals_clear()
    except RuntimeError as error:
        print(f"WARN|clear_custom_normals|{error}")
    if smooth_angle_deg <= 0.0:
        bpy.ops.object.shade_flat()
        return
    bpy.ops.object.shade_smooth()
    try:
        bpy.ops.object.shade_auto_smooth(angle=math.radians(smooth_angle_deg))
    except (RuntimeError, AttributeError) as error:
        print(f"WARN|auto_smooth_unavailable|{error}")


def unwrap(obj, angle_limit_deg: float, island_margin: float) -> None:
    bpy.context.view_layer.objects.active = obj
    obj.select_set(True)
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.uv.smart_project(
        angle_limit=math.radians(angle_limit_deg),
        margin_method="SCALED",
        island_margin=island_margin,
        area_weight=0.0,
        correct_aspect=True,
        scale_to_bounds=False,
    )
    bpy.ops.uv.pack_islands(rotate=True, margin=island_margin)
    bpy.ops.object.mode_set(mode="OBJECT")


def scale_uv_to_density(obj, texels: int, density: float, min_fill: float) -> tuple:
    """把 UV 等比缩放到目标纹素密度，返回 (缩放系数, 是否触发下限保护)。

    统一密度保证同一张无缝贴图在各连杆上的颗粒尺度一致；但 4 cm 的端盖在
    1024 px/m 下只占贴图 0.07% 面积，细节会被 mip 抹平，因此再加一个
    UV 面积下限（默认 5%）保护小零件。
    """
    area_3d = surface_area(obj)
    area_2d = uv_area(obj)
    if area_2d <= 0.0 or area_3d <= 0.0:
        raise RuntimeError("UV 面积为 0，展开失败")
    factor = math.sqrt(area_3d / area_2d) * density / texels
    floor_factor = math.sqrt(min_fill / area_2d)
    used_floor = floor_factor > factor
    if used_floor:
        factor = floor_factor
    uv_layer = obj.data.uv_layers.active
    for loop in uv_layer.data:
        loop.uv *= factor
    return factor, used_floor


def count_islands(obj) -> int:
    """按 UV 连通关系统计岛数量（共享同一 UV 坐标的相邻面同属一岛）。"""
    mesh = obj.data
    uv_layer = mesh.uv_layers.active
    if uv_layer is None:
        return 0
    uv = uv_layer.data
    parent = list(range(len(mesh.polygons)))

    def find(x: int) -> int:
        while parent[x] != x:
            parent[x] = parent[parent[x]]
            x = parent[x]
        return x

    def union(a: int, b: int) -> None:
        ra, rb = find(a), find(b)
        if ra != rb:
            parent[rb] = ra

    # 用顶点索引 + UV 坐标作为键，UV 被切开的顶点视为不同位置。
    key_to_faces: dict = {}
    for poly in mesh.polygons:
        for loop_index in poly.loop_indices:
            vert = mesh.loops[loop_index].vertex_index
            coord = uv[loop_index].uv
            key = (vert, round(coord.x, 6), round(coord.y, 6))
            key_to_faces.setdefault(key, []).append(poly.index)
    for faces in key_to_faces.values():
        for other in faces[1:]:
            union(faces[0], other)
    return len({find(i) for i in range(len(mesh.polygons))})


def export_fbx(obj, path: str) -> None:
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    bpy.ops.export_scene.fbx(
        filepath=path,
        use_selection=True,
        object_types={"MESH"},
        apply_scale_options="FBX_SCALE_ALL",
        axis_forward="-Z",
        axis_up="Y",
        bake_space_transform=True,
        mesh_smooth_type="FACE",
        use_mesh_modifiers=True,
        add_leaf_bones=False,
        use_custom_props=False,
        path_mode="AUTO",
    )


def main() -> int:
    args = parse_args()
    reset_scene()
    obj = import_mesh(args.input)
    apply_transforms(obj)
    low_before, high_before = bounds(obj)
    tris_before = triangle_count(obj)
    boundary_before, non_manifold_before, edges = topology_stats(obj)

    dissolve_before = dissolve_after = len(obj.data.polygons)
    if args.dissolve_angle > 0.0:
        dissolve_before, dissolve_after = dissolve_coplanar(obj, args.dissolve_angle)
        triangulate_beauty(obj)
    if args.rebuild_normals:
        rebuild_normals(obj, args.smooth_angle)

    unwrap(obj, args.angle_limit, args.island_margin)
    factor, used_floor = scale_uv_to_density(
        obj, args.texels, args.texel_density, args.min_uv_fill)

    low_after, high_after = bounds(obj)
    tris_after = triangle_count(obj)
    boundary_after, non_manifold_after, _ = topology_stats(obj)
    area_2d = uv_area(obj)
    islands = count_islands(obj)
    overlap_risk = area_2d > 1.0

    obj.name = args.name
    obj.data.name = args.name
    export_fbx(obj, args.output)

    report = {
        "name": args.name,
        "tris": [tris_before, tris_after],
        "boundary": [boundary_before, boundary_after],
        "non_manifold": [non_manifold_before, non_manifold_after],
        "edges": edges,
        "bounds_before": [low_before, high_before],
        "bounds_after": [low_after, high_after],
        "uv_area": area_2d,
        "uv_islands": islands,
        "uv_scale": factor,
        "uv_floor_applied": used_floor,
        "uv_overlap_risk": overlap_risk,
        "uv_layers": len(obj.data.uv_layers),
        "dissolve_faces": [dissolve_before, dissolve_after],
        "smooth_angle": args.smooth_angle,
    }
    if args.report:
        with open(args.report, "w", encoding="utf-8") as handle:
            json.dump(report, handle, ensure_ascii=False, indent=2)

    print(
        f"RESULT|{args.name}|tris={tris_before}->{tris_after}"
        f"|boundary={boundary_before}->{boundary_after}"
        f"|non_manifold={non_manifold_before}->{non_manifold_after}"
        f"|uv_layers={len(obj.data.uv_layers)}|islands={islands}"
        f"|uv_area={area_2d:.6f}|uv_scale={factor:.6f}"
        f"|floor={used_floor}|overlap_risk={overlap_risk}"
        f"|dissolve={dissolve_before}->{dissolve_after}|smooth={args.smooth_angle}"
        f"|bounds_delta={max(abs(low_after[i] - low_before[i]) for i in range(3)):.6f}"
    )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
