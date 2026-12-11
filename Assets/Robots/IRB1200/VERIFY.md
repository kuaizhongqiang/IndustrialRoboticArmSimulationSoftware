# IRB 1200-5/0.9 验收记录

> 依据：[机型建模管线](../../../docs/04-物理与数据/机型建模管线.md) §7、[M1 机型与模型](../../../docs/03-模块设计/M01-机型与模型.md) §9
> 日期：2026-12-08

## 1. 数据来源

| 项 | 值 |
| --- | --- |
| 源仓库 | `ros-industrial/abb` @ `45f4769`（Apache-2.0） |
| 关节链 | `abb_irb1200_support/urdf/irb1200_5_90_macro.xacro` |
| 视觉网格 | `meshes/irb1200_5_90/visual/*.dae`（COLLADA） |
| 碰撞网格 | `meshes/irb1200_5_90/collision/*.stl`（仅用于对账，不入库） |
| 惯性 | 上游包按网格体积与均匀密度估算，非厂商数据 |

## 2. 验收结果

| 编号 | 项 | 方法 | 结果 |
| --- | --- | --- | --- |
| V-01 | 配置可读、层级完整 | 读取 JSON + Prefab 层级 | 通过：6 关节 + base + TcpAnchor |
| V-02 | 零位姿态 | Prefab 关节局部变换与 URDF 逐项比对 | 通过（下表，误差 0.0000 m） |
| V-03 | 单轴方向 | M02 生产 FK 与独立 URDF 参考 FK 对账（含单轴位移） | 通过：零位与 200 组随机位形一致（见 §7） |
| V-04 | 限位 | JSON 由 URDF 弧度直接换算为度 | 通过（换算未做任何取整） |
| V-05 | 质量校核 | 七段质量求和 | 54.13004 kg；整机质量手册值缺失，未判定偏差 |
| V-06 | 工作空间 | 100k Halton 位形采样 + 可达性冒烟 | 部分通过：采样与可达性通过；厂商工作空间图未归档，未做逐图比对（D-01 待补） |
| V-07 | 网格无破面 | Blender `bmesh` 统计边界边 / 非流形边 | 通过：边界边 0–8 条（见 §3） |
| V-08 | 三角面数 | Unity 读回 | 44 939 ≤ 45 000 |
| V-09 | 碰撞体 | 读回 Collider 类型 | 通过：7 个基本体，无 MeshCollider |
| V-10 | 材质与贴图 | 读回 shader 与贴图 | 通过：`IRB/HDRP Standard/Lit`，BaseMap / NormalMap / MaskMap 齐全，渲染无洋红 |
| V-11 | FK 位姿 | M02 FK 与独立 URDF 参考 FK 对账 | 通过：零位与 200 组随机位形位姿误差 ≤ 1e-9（见 §7） |
| V-12 | 目录结构 | 人工核对 | 通过 |

### V-02 关节原点（URDF → Unity 映射）

| 关节 | URDF `origin_xyz` (m, Z-up) | Prefab `localPosition` (m, Y-up) |
| --- | --- | --- |
| J1 | (0, 0, 0.3991) | (0, 0.3991, 0) |
| J2 | (0, 0, 0) | (0, 0, 0) |
| J3 | (0, 0, 0.448) | (0, 0.448, 0) |
| J4 | (0, 0, 0.042) | (0, 0.042, 0) |
| J5 | (0.451, 0, 0) | (0.451, 0, 0) |
| J6 | (0.082, 0, 0) | (0.082, 0, 0) |
| TcpAnchor | flange (0,0,0) | (0, 0, 0) |

映射规则 `(x, y, z) → (x, z, -y)`，见 `Tools/README.md` 与管线文档 §11.4。

### 关节限位（由 URDF 弧度换算，未取整）

| 关节 | 下限 ° | 上限 ° | 最大速度 °/s |
| --- | --- | --- | --- |
| J1 | −170.0 | 170.0 | 288.03 |
| J2 | −99.98 | 130.00 | 240.01 |
| J3 | −200.02 | 70.02 | 300.00 |
| J4 | −270.0 | 270.0 | 400.02 |
| J5 | −130.00 | 130.00 | 405.05 |
| J6 | −360.0 | 360.0 | 600.00 |

> `max_acceleration_deg_s2` / `max_jerk_deg_s3` 厂商未提供，JSON 中为 `null` 并列入
> `source.pending`，接入 M03 前必须补齐（不得用默认值）。

## 3. 网格体检

| 连杆 | 原始三角面 | 交付三角面 | 边界边 | 非流形边 | 与碰撞 STL 包围盒偏差 |
| --- | --- | --- | --- | --- | --- |
| base | 14 286 | 6 920 | 0 | 0 | 0.0 mm |
| link1 | 18 160 | 8 797 | 6 | 1 | ≤ 0.4 mm |
| link2 | 20 125 | 9 365 | 6 | 8 | ≤ 0.6 mm |
| link3 | 10 360 | 5 018 | 8 | 5 | ≤ 0.4 mm |
| link4 | 17 724 | 8 586 | 0 | 0 | 0.0 mm |
| link5 | 11 278 | 5 462 | 0 | 0 | 0.0 mm |
| link6 | 960 | 800 | 0 | 0 | 0.0 mm |

减面前顶点焊接量（`verts=焊接前→焊接后`）：link1 54 480→9 022、link2 60 375→9 819、
link4 53 172→8 829。未焊接时 link2 的边界边为 21 910/25 002（严重破面），
焊接后降至 6/14 044 —— 这是本机型管线最关键的一条约束。

## 4. UV 与 PBR 贴图（2026-12-09）

7 个连杆在展开前均为 `mesh.uv.Length = 0`。执行 `python Tools/build_uv.py --apply` 后：

| 连杆 | UV 岛 | UV 面积 | 顶点数（前 → 后） | 5% 下限 |
| --- | --- | --- | --- | --- |
| base | 501 | 0.078 | 5 284 → 6 835 | 否 |
| link1 | 430 | 0.072 | 6 486 → 7 987 | 否 |
| link2 | 447 | 0.092 | 6 626 → 8 523 | 否 |
| link3 | 334 | 0.067 | 4 014 → 4 810 | 否 |
| link4 | 573 | 0.050 | 6 597 → 8 463 | 是 |
| link5 | 306 | 0.050 | 4 243 → 5 485 | 是 |
| link6 | 38 | 0.050 | 720 → 805 | 是 |

三角面与包围盒完全不变（`bounds_delta = 0`）；顶点数上升来自 UV 接缝处的顶点分裂，
属正常现象。UV 无 NaN、无重叠，贴图按 Repeat 平铺。

材质与贴图：

| 材质 | shader | BaseMap | NormalScale |
| --- | --- | --- | --- |
| `IRB1200_Body` | `IRB/HDRP Standard/Lit` | `RobotBody_*`（`_BaseColor` = 白） | 0.35 |
| `IRB1200_Dark` | `IRB/HDRP Standard/Lit` | `RobotDark_*` | 0.30 |

贴图集：`Assets/Robots/Common/Textures`，2048²，BaseMap（sRGB）/ NormalMap（法线）/
MaskMap（R 金属度 / G AO / B detail / A 光滑度，线性）。

## 5. 视觉证据

- 预览场景：`Assets/Scenes/RobotPreview.scene`（含两台机型，零位）
- 原始网格：`screenshots/verify_robots.png`（开阴影）、`screenshots/verify_robots_noshadow.png`
- UV + PBR：`screenshots/verify_uv_pbr.png`、`screenshots/verify_uv_pbr_white.png`

## 6. 未完成项

| 项 | 原因 | 解除条件 |
| --- | --- | --- |
| D-01 工作空间逐图比对 | 厂商工作空间图未归档 | 归档后补做（100k 采样已具备） |
| 整机质量、重复定位精度 | 厂商手册（`ROB0275EN_A`）未归档 | 归档后填 `total_mass_kg` / `repeatability_mm` 并复核 V-05 |
| 加速度、加加速度 | 手册未提供 | M03 接入前按管线 §2.3 估算并标注 `estimated` |

## 7. M02 运动学验证与可操作度标定（2026-12-11）

- FK：生产实现与 `Assets/Tests/EditMode/Kinematics/Support/ReferenceFk.cs` 独立 URDF 参考在零位及 200 组随机位形一致，位姿误差 ≤ 1e-9。
- IK：1000 组限位内、非奇异随机位形的 FK→IK 闭环通过，关节恢复 ≤ 1e-6 rad，位姿误差 ≤ 1e-9。
- 雅可比：中心差分对照误差 ≤ 1e-6；EditMode 实测 FK 0.67 μs、IK 8.1 μs、雅可比 1.3 μs。
- 法兰：`flange` = `joint_6-flange` + `link_6-tool0` 合成，`rpy = (0°, 90°, 0°)`；`source.flange_chain` 已记录。

| 项 | 值 |
| --- | --- |
| 采样 | Halton 序列，100 000 点，覆盖全部关节限位 |
| 特征长度 L_c | 0.9829514322750287 m（a1+a2+L3+d6） |
| p01(w) = fault | 0.00022082111436626354 |
| p05(w) = warning | 0.0015730409417787118 |
| 中位数 | 0.037881037396828375 |
| p95 | 0.12162736024526334 |
| 最大 | 0.14805339334116657 |
| 配置 | `kinematics.manipulability_fault/warning`，`IsCalibrated = true` |

复现：EditMode 显式测试 `RoboSim.Tests.EditMode.Kinematics.ManipulabilityCalibrationTests.Calibrate_RealModels`。
