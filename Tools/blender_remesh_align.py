#!/usr/bin/env python3
"""把 Generator remesh 的输出对齐回源网格的尺寸与位置，并导出 Unity 用 FBX。

Rodin lowpoly remesh 会把模型归一化：居中到原点并缩放到约 6 倍。
本脚本按源网格的包围盒做等比缩放与平移，再套用与 blender_mesh2fbx.py
相同的 X 镜像与 FBX 导出参数，保证 Unity 侧坐标与现有资产一致。

用法：
    blender --background --factory-startup --python Tools/blender_remesh_align.py -- \
        --input remesh.fbx --output base.fbx --name base \
        --ref-size 0.3117,0.2391,0.2340 --ref-min -0.1926,-0.1191,0.0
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
    parser.add_argument("--ref-size", required=True, help="源网格尺寸 x,y,z（米）")
    parser.add_argument("--ref-min", required=True, help="源网格最小角 x,y,z（米）")
    parser.add_argument("--no-mirror", action="store_true")
    return parser.parse_args(argv)


def import_mesh(path: str):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=path)
    meshes = [o for o in bpy.context.scene.objects if o.type == "MESH"]
    if not meshes:
        raise RuntimeError(f"导入后没有网格：{path}")
    bpy.ops.object.select_all(action="DESELECT")
    for obj in meshes:
        obj.select_set(True)
    bpy.context.view_layer.objects.active = meshes[0]
    if len(meshes) > 1:
        bpy.ops.object.join()
    obj = bpy.context.view_layer.objects.active
    return obj


def bounds(obj):
    points = [obj.matrix_world @ v.co for v in obj.data.vertices]
    low = [min(p[i] for p in points) for i in range(3)]
    high = [max(p[i] for p in points) for i in range(3)]
    return low, high


def main() -> int:
    args = parse_args()
    ref_size = [float(v) for v in args.ref_size.split(",")]
    ref_min = [float(v) for v in args.ref_min.split(",")]

    obj = import_mesh(args.input)
    bpy.context.view_layer.objects.active = obj
    obj.select_set(True)
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)

    low, high = bounds(obj)
    size = [high[i] - low[i] for i in range(3)]
    ratios = [ref_size[i] / size[i] for i in range(3) if size[i] > 1e-6]
    scale = sum(ratios) / len(ratios)
    if not (0.2 <= scale <= 5.0):
        raise RuntimeError(f"缩放比例异常：{scale:.4f}（remesh 尺寸 {size}）")

    obj.scale = (scale, scale, scale)
    obj.location = (ref_min[0] - scale * low[0],
                    ref_min[1] - scale * low[1],
                    ref_min[2] - scale * low[2])
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)

    if not args.no_mirror:
        obj.scale = (-1.0, 1.0, 1.0)
        bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
        bpy.context.view_layer.objects.active = obj
        bpy.ops.object.mode_set(mode="EDIT")
        bpy.ops.mesh.select_all(action="SELECT")
        bpy.ops.mesh.flip_normals()
        bpy.ops.object.mode_set(mode="OBJECT")

    obj.name = args.name
    obj.data.name = args.name

    low2, high2 = bounds(obj)
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    bpy.ops.export_scene.fbx(
        filepath=args.output,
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

    print(f"RESULT|{args.name}|scale={scale:.6f}"
          f"|in_size={size[0]:.4f},{size[1]:.4f},{size[2]:.4f}"
          f"|out_min={low2[0]:.4f},{low2[1]:.4f},{low2[2]:.4f}"
          f"|out_max={high2[0]:.4f},{high2[1]:.4f},{high2[2]:.4f}"
          f"|ref_size={ref_size[0]:.4f},{ref_size[1]:.4f},{ref_size[2]:.4f}"
          f"|out_size={high2[0] - low2[0]:.4f},{high2[1] - low2[1]:.4f},{high2[2] - low2[2]:.4f}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
