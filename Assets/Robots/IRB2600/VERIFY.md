# IRB 2600-12/1.65 验收记录

> 依据：[机型建模管线](../../../docs/04-物理与数据/机型建模管线.md) §7、[M1 机型与模型](../../../docs/03-模块设计/M01-机型与模型.md) §9
> 日期：2026-12-08

## 1. 数据来源

| 项 | 值 |
| --- | --- |
| 源仓库 | `ros-industrial/abb` @ `45f4769`（Apache-2.0） |
| 关节链 | `abb_irb2600_support/urdf/irb2600_12_165_macro.xacro` |
| 视觉网格 | `meshes/irb2600_12_165/visual/*.stl`（`link_6` 见 §3 修正） |
| 碰撞网格 | `meshes/irb2600_12_165/collision/*.stl`（仅用于对账） |
| 惯性 | **上游包未提供**，JSON 中为 `null` |

## 2. 验收结果

| 编号 | 项 | 方法 | 结果 |
| --- | --- | --- | --- |
| V-01 | 配置可读、层级完整 | 读取 JSON + Prefab 层级 | 通过：6 关节 + base + TcpAnchor |
| V-02 | 零位姿态 | Prefab 关节局部变换与 URDF 逐项比对 | 通过（下表，误差 0.0000 m） |
| V-03 | 单轴方向 | M02 生产 FK 与独立 URDF 参考 FK 对账（含单轴位移） | 通过：零位与 200 组随机位形一致（见 §7） |
| V-04 | 限位 | JSON 由 URDF 弧度直接换算 | 通过 |
| V-05 | 质量校核 | 七段质量求和（STL 均匀密度估算） | 通过（估算）：Σ=230.00001 kg 对 total 230 kg，偏差 < 0.001%；非厂商数据 |
| V-06 | 工作空间 | 100k Halton 位形采样 + 可达性冒烟 | 部分通过：采样与可达性通过；厂商工作空间图未归档，未做逐图比对（D-01 待补） |
| V-07 | 网格无破面 | Blender `bmesh` 统计 | 通过：边界边 0–230（见 §3） |
| V-08 | 三角面数 | Unity 读回 | 58 604 ≤ 60 000 |
| V-09 | 碰撞体 | 读回 Collider 类型 | 通过：7 个基本体，无 MeshCollider |
| V-10 | 材质与贴图 | 读回 shader 与贴图 | 通过：`IRB/HDRP Standard/Lit`，BaseMap / NormalMap / MaskMap 齐全，渲染无洋红 |
| V-11 | FK 位姿 | M02 FK 与独立 URDF 参考 FK 对账 | 通过：零位与 200 组随机位形位姿误差 ≤ 1e-9（见 §7） |
| V-12 | 目录结构 | 人工核对 | 通过 |

### V-02 关节原点（URDF → Unity 映射）

| 关节 | URDF `origin_xyz` (m, Z-up) | Prefab `localPosition` (m, Y-up) |
| --- | --- | --- |
| J1 | (0, 0, 0.445) | (0, 0.445, 0) |
| J2 | (0.15, 0, 0) | (0.15, 0, 0) |
| J3 | (0, 0, 0.7) | (0, 0.7, 0) |
| J4 | (0, 0, 0.115) | (0, 0.115, 0) |
| J5 | (0.795, 0, 0) | (0.795, 0, 0) |
| J6 | (0.085, 0, 0) | (0.085, 0, 0) |
| TcpAnchor | flange (0,0,0) | (0, 0, 0) |

### 关节限位（由 URDF 弧度换算）

| 关节 | 下限 ° | 上限 ° | 最大速度 °/s |
| --- | --- | --- | --- |
| J1 | −180.00 | 180.00 | 175.00 |
| J2 | −154.99 | 95.00 | 175.00 |
| J3 | −154.99 | 75.00 | 175.00 |
| J4 | −400.00 | 400.00 | 360.00 |
| J5 | −119.98 | 119.98 | 360.00 |
| J6 | −400.00 | 400.00 | 500.00 |

> `max_acceleration_deg_s2` / `max_jerk_deg_s3` 同样为 `null` + `pending`。

## 3. 网格体检

| 连杆 | 原始三角面 | 交付三角面 | 边界边 | 非流形边 | 备注 |
| --- | --- | --- | --- | --- | --- |
| base | 15 370 | 15 370 | 230 | 0 | 边界边来自上游 STL 的开口 |
| link1 | 9 325 | 9 325 | 118 | 0 | 同上 |
| link2 | 5 379 | 5 379 | 5 | 1 | |
| link3 | 9 563 | 9 563 | 21 | 0 | |
| link4 | 10 848 | 10 848 | 89 | 2 | |
| link5 | 3 719 | 3 719 | 42 | 0 | |
| link6 | 4 410 | 4 410 | 0 | 0 | **上游视觉网格放大 10 倍，已按碰撞网格缩回** |

本机型视觉网格总量 58 620 面，已在上游预算内，**未做减面**，因此破面风险只来自焊接，
焊接后边界边占比 < 1%（阈值 `max(50, 2%)` 未触发告警）。

### 上游缺陷修正

`visual/link_6.stl` 包围盒 0.340 × 0.630 × 0.630 m，而同链路碰撞网格为
0.034 × 0.063 × 0.063 m（法兰直径 63 mm）。按碰撞网格把视觉网格缩放至 1/10，
见 `Tools/build_models.py` 的 `mesh_scale` 与 `THIRD_PARTY_NOTICES.md` §1。

## 4. UV 与 PBR 贴图（2026-12-09）

7 个连杆在展开前均为 `mesh.uv.Length = 0`。执行 `python Tools/build_uv.py --apply` 后：

| 项 | 结果 |
| --- | --- |
| 三角面 / 包围盒 | 完全不变（`bounds_delta = 0`） |
| UV | 1 层，无 NaN，无重叠 |
| UV 岛 | 54（link6）– 851（link1）个 |
| UV 面积 | 0.05–0.27；link5 / link6 触发 5% 面积下限 |
| 顶点数 | 因 UV 接缝分裂上升（base 12 265 → 14 329），几何未变 |

材质与贴图：

| 材质 | shader | BaseMap | NormalScale |
| --- | --- | --- | --- |
| `IRB2600_Body` | `IRB/HDRP Standard/Lit` | `RobotBody_*`（`_BaseColor` 调成 ABB 橙） | 0.35 |
| `IRB2600_Dark` | `IRB/HDRP Standard/Lit` | `RobotDark_*` | 0.30 |

贴图集：`Assets/Robots/Common/Textures`，2048²，BaseMap（sRGB）/ NormalMap（法线）/
MaskMap（R 金属度 / G AO / B detail / A 光滑度，线性）。

## 5. 视觉证据

- 预览场景：`Assets/Scenes/RobotPreview.scene`
- 原始网格：`screenshots/verify_robots.png`、`screenshots/verify_robots_noshadow.png`
- UV + PBR：`screenshots/verify_uv_pbr.png`、`screenshots/verify_uv_pbr_closeup.png`

## 6. 未完成项（阻塞 M04）

| 项 | 原因 | 解除条件 |
| --- | --- | --- |
| 连杆质量 / 质心 / 惯量 | 上游包无 `<inertial>` | 已用 collision STL 均匀密度估算并按整机质量缩放，标注 `estimated`；厂商数据归档后复核 |
| 整机质量、重复定位精度 | 手册未归档 | 归档后填入 |
| D-01 工作空间逐图比对 | 厂商工作空间图未归档 | 归档后补做 |

## 7. M02 运动学验证与可操作度标定（2026-12-11）

- FK：生产实现与 `Assets/Tests/EditMode/Kinematics/Support/ReferenceFk.cs` 独立 URDF 参考在零位及 200 组随机位形一致，位姿误差 ≤ 1e-9。
- IK：1000 组限位内、非奇异随机位形的 FK→IK 闭环通过，关节恢复 ≤ 1e-6 rad，位姿误差 ≤ 1e-9（本机型为非阻塞冒烟）。
- 雅可比：中心差分对照误差 ≤ 1e-6。
- 法兰：`flange` = `joint_6-flange` + `link_6-tool0` 合成，`rpy = (0°, 90°, 0°)`；`source.flange_chain` 已记录。

| 项 | 值 |
| --- | --- |
| 采样 | Halton 序列，100 000 点，覆盖全部关节限位 |
| 特征长度 L_c | 1.7382745483332582 m（a1+a2+L3+d6） |
| p01(w) = fault | 0.00017415198362704304 |
| p05(w) = warning | 0.0012581563486201547 |
| 中位数 | 0.028851442987469972 |
| p95 | 0.10251846807231556 |
| 最大 | 0.1391160208473993 |
| 配置 | `kinematics.manipulability_fault/warning`，`IsCalibrated = true` |

复现：EditMode 显式测试 `RoboSim.Tests.EditMode.Kinematics.ManipulabilityCalibrationTests.Calibrate_RealModels`。
