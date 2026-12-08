#!/usr/bin/env python3
"""单网格 -> FBX 转换（Blender headless）。

职责：导入 OBJ/STL、统一到米、按目标三角面数减面、按角度分离硬边、导出 FBX。

坐标系约定（由实测确定，勿随意改动）：
    输入网格位于 URDF 连杆坐标系（Z-up 右手系，单位 m）。
    Blender 的 FBX 导出会做 Z-up -> Y-up，Unity 导入时再对 X 取反，
    两者叠加后 Unity 网格坐标 = (-x, y, z)。
    因此这里先对网格做一次 X 镜像（scale.x = -1），使 Unity 最终得到
    (x, z, -y) —— 即 URDF 经过一个纯旋转后的结果，模型不左右翻转，
    关节轴与转角符号也可直接随同一旋转映射。

用法：
    blender --background --factory-startup --python Tools/blender_mesh2fbx.py -- \
        --input link_1.obj --output link1.fbx --name link1 --target-tris 6000
"""

from __future__ import annotations

import argparse
import math
import sys

import bpy


def parse_args() -> argparse.Namespace:
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    parser = argparse.ArgumentParser()
    parser.add_argument("--input", required=True)
    parser.add_argument("--output", required=True)
    parser.add_argument("--name", required=True)
    parser.add_argument("--target-tris", type=int, default=0)
    parser.add_argument("--rot-x-deg", type=float, default=0.0)
    parser.add_argument("--scale", type=float, default=1.0)
    parser.add_argument("--no-mirror", action="store_true")
    parser.add_argument("--smooth-angle", type=float, default=40.0)
    return parser.parse_args(argv)


def reset_scene() -> None:
    bpy.ops.wm.read_factory_settings(use_empty=True)


def import_mesh(path: str) -> None:
    lower = path.lower()
    if lower.endswith(".obj"):
        # forward/up 设为 Y/Z 表示"不做轴向重映射"，保留文件原始坐标。
        bpy.ops.wm.obj_import(filepath=path, forward_axis="Y", up_axis="Z")
    elif lower.endswith(".stl"):
        bpy.ops.wm.stl_import(filepath=path)
    else:
        raise ValueError(f"不支持的输入格式：{path}")


def triangle_count(obj) -> int:
    mesh = obj.data
    mesh.calc_loop_triangles()
    return len(mesh.loop_triangles)


def bounds(obj) -> tuple:
    points = [obj.matrix_world @ v.co for v in obj.data.vertices]
    low = [min(p[i] for p in points) for i in range(3)]
    high = [max(p[i] for p in points) for i in range(3)]
    return low, high


def join_meshes(name: str):
    meshes = [o for o in bpy.context.scene.objects if o.type == "MESH"]
    if not meshes:
        raise RuntimeError("导入后没有网格对象")
    bpy.ops.object.select_all(action="DESELECT")
    for obj in meshes:
        obj.select_set(True)
    bpy.context.view_layer.objects.active = meshes[0]
    if len(meshes) > 1:
        bpy.ops.object.join()
    obj = bpy.context.view_layer.objects.active
    obj.name = name
    obj.data.name = name
    return obj


def weld_vertices(obj, threshold: float = 1e-5) -> tuple:
    """焊接重合顶点。

    DAE 与我们生成的 OBJ、以及 STL 都是"每个三角形独立顶点"的三角汤；
    不先焊接就做 Decimate 折叠会直接开出大量孔洞。阈值 1e-5 m（0.01 mm）
    远小于任何真实特征尺寸，不会误合并相邻面。
    """
    before = len(obj.data.vertices)
    bpy.context.view_layer.objects.active = obj
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.mesh.remove_doubles(threshold=threshold)
    bpy.ops.object.mode_set(mode="OBJECT")
    return before, len(obj.data.vertices)


def topology_stats(obj) -> tuple:
    """返回 (边界边数, 非流形边数)，用于判断是否有破面。"""
    import bmesh

    bm = bmesh.new()
    bm.from_mesh(obj.data)
    boundary = sum(1 for edge in bm.edges if len(edge.link_faces) == 1)
    non_manifold = sum(1 for edge in bm.edges if len(edge.link_faces) > 2)
    total = len(bm.edges)
    bm.free()
    return boundary, non_manifold, total


def apply_orientation(obj, degrees: float, mirror_x: bool, scale: float) -> None:
    """施加 X 镜像、绕 X 轴旋转与整体缩放，并烘焙到网格数据。"""
    obj.rotation_mode = "XYZ"
    obj.rotation_euler = (math.radians(degrees), 0.0, 0.0)
    obj.scale = (-scale if mirror_x else scale, scale, scale)
    bpy.context.view_layer.objects.active = obj
    obj.select_set(True)
    bpy.ops.object.transform_apply(location=False, rotation=True, scale=True)
    if mirror_x:
        recalculate_normals(obj)


def recalculate_normals(obj) -> None:
    """镜像会反转面朝向，重新统一为外法线。"""
    bpy.context.view_layer.objects.active = obj
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.mesh.normals_make_consistent(inside=False)
    bpy.ops.object.mode_set(mode="OBJECT")


def decimate(obj, target_tris: int) -> tuple:
    before = triangle_count(obj)
    if target_tris <= 0 or before <= target_tris:
        return before, before
    ratio = max(0.01, min(1.0, target_tris / float(before)))
    modifier = obj.modifiers.new("Decimate", "DECIMATE")
    modifier.decimate_type = "COLLAPSE"
    modifier.ratio = ratio
    modifier.use_collapse_triangulate = True
    bpy.context.view_layer.objects.active = obj
    bpy.ops.object.modifier_apply(modifier=modifier.name)
    return before, triangle_count(obj)


def finish_shading(obj, smooth_angle_deg: float) -> None:
    """按角度自动平滑。

    使用 Auto Smooth（保留网格拓扑）而不是 EdgeSplit（会把顶点物理切开），
    否则模型表面会布满人为边界边，既不利于减面也会影响后续碰撞/法线处理。
    """
    bpy.context.view_layer.objects.active = obj
    obj.select_set(True)
    if smooth_angle_deg <= 0.0:
        bpy.ops.object.shade_flat()
        return

    angle = math.radians(smooth_angle_deg)
    bpy.ops.object.shade_smooth()
    try:
        bpy.ops.object.shade_auto_smooth(angle=angle)
    except (RuntimeError, AttributeError) as error:
        print(f"WARN|auto_smooth_unavailable|{error}")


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
    import_mesh(args.input)

    obj = join_meshes(args.name)
    apply_orientation(obj, args.rot_x_deg, not args.no_mirror, args.scale)

    welded_from, welded_to = weld_vertices(obj)
    before, after = decimate(obj, args.target_tris)
    recalculate_normals(obj)
    finish_shading(obj, args.smooth_angle)

    boundary, non_manifold, edges = topology_stats(obj)
    low, high = bounds(obj)
    export_fbx(obj, args.output)

    print(f"RESULT|{args.name}|tris_in={before}|tris_out={after}"
          f"|verts={welded_from}->{welded_to}"
          f"|edges={edges}|boundary={boundary}|non_manifold={non_manifold}"
          f"|blender_min={low[0]:.4f},{low[1]:.4f},{low[2]:.4f}"
          f"|blender_max={high[0]:.4f},{high[1]:.4f},{high[2]:.4f}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
