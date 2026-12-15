# 第三方资产与代码声明（THIRD_PARTY_NOTICES）

本仓库以 MIT 许可发布（见 [LICENSE](LICENSE)）。下列第三方内容按各自许可使用，
其版权归原作者所有；本文件记录来源、版本与用途，便于审计与合规复核。

---

## 1. 机器人机型数据与网格

| 项 | 内容 |
| --- | --- |
| 来源仓库 | [`ros-industrial/abb`](https://github.com/ros-industrial/abb) |
| 引用版本 | commit `45f4769d826cf3ac62a65495f2db67b78b0c81df`（`noetic-devel`） |
| 许可 | Apache License 2.0 |
| 版权 | Copyright (c) ROS-Industrial Consortium / Southwest Research Institute |
| 用途 | `Assets/Robots/IRB1200`、`Assets/Robots/IRB2600` 的关节链参数与视觉网格 |

使用的具体文件：

| 机型 | 文件 |
| --- | --- |
| IRB 1200-5/0.9 | `abb_irb1200_support/urdf/irb1200_5_90_macro.xacro`；`meshes/irb1200_5_90/visual/*.dae`；`meshes/irb1200_5_90/collision/*.stl` |
| IRB 2600-12/1.65 | `abb_irb2600_support/urdf/irb2600_12_165_macro.xacro`；`meshes/irb2600_12_165/visual/*.stl`；`meshes/irb2600_12_165/collision/*.stl` |

加工说明（派生作品）：

1. 视觉网格经 `Tools/blender_mesh2fbx.py` 转换为 FBX，并做顶点焊接、减面与法线统一；
2. IRB 2600 的 `link_6` 视觉网格在上游包中比碰撞网格大 10 倍，按碰撞网格（63 mm 法兰）
   缩放至 1/10，见 `Tools/build_models.py` 的 `mesh_scale`；
3. 关节参数由 `Tools/urdf2config.py` 抽取为 JSON，未做数值修改。

参考的第三方说明（未直接使用其代码）：

- ROS Wiki `abb_irb1200_support` 页面（白橡树镜像）说明了该包的运动学与惯量数据来源：
  惯量由网格按均匀密度用 Meshlab 估算，关节限位与速度取自 ABB 数据表 `ROB0275EN_A`。
- 本仓库参考的 fork：`thatrobotguy/abb_experimental@4dea214`。其 IRB 1200/2600 内容与上游
  同源，但缺少 `<inertial>` 数据，故未采用。

---

## 2. Unity 插件与美术资产

以下资产由其他任务导入，许可信息以各自目录内的说明为准；本文件仅登记位置。

| 资产 | 位置 | 许可说明位置 |
| --- | --- | --- |
| NuGetForUnity | `Packages/com.github-glitchenzo.nugetforunity` | 包内 LICENSE |
| Highlight Plus | `Assets/Plugin/HighlightPlus` | `README.txt`、Asset Store 授权 |
| Shiny SSRR | `Assets/Plugin/ShinySSRR` | `README.txt`、Asset Store 授权 |
| Metal Cubicmap V1 | `Assets/Metal Cubicmap V1` | Asset Store 授权 |

> 待办：上述三项 Asset Store 资产的购买凭证/EULA 尚未归档，商用发布前需补齐。

### 2.1 AI 生成的 PBR 贴图

| 项 | 内容 |
| --- | --- |
| 生成工具 | TJGenerators（Generator MCP），模型 `doubao-seedream-5-5-261028` |
| 产物 | 白色工业喷漆金属、深灰铸件金属两张 2048² 无缝底图 |
| 派生 | `Tools/pbr_texture_pipeline.py` 做无缝化、低频压平、法线/MaskMap 派生 |
| 位置 | `Assets/Robots/Common/Textures`（BaseMap / NormalMap / MaskMap 共 6 张） |
| 许可 | AI 生成内容，不包含第三方版权素材；随本仓库按 MIT 发布 |

生成参数与视觉验证结论见 `docs/04-物理与数据/机型建模管线.md` §11.8。

### 2.2 厂房 CC0 三维模型（Poly Haven / Grab3D）

| 项 | 内容 |
| --- | --- |
| 来源一 | [Poly Haven](https://polyhaven.com/) 模型库（1K FBX + 1K 贴图） |
| 来源二 | [Grab3D](https://grab3d.com/) 的 *Cozy Industrial & Factory Kit* 与 *Cozy Vehicles Kit*（FBX） |
| 许可 | CC0 1.0 Universal（Public Domain Dedication，无需署名，可商用与再分发） |
| 原始文件 | `Assets/Environment/Factory/ThirdParty/PolyHaven/<id>/`、`Assets/Environment/Factory/ThirdParty/Grab3D/<id>/` |
| 加工产物 | `Assets/Environment/Factory/Props/{PolyHaven,Grab3D}/<id>/`（URP 材质、遮罩贴图与 Prefab） |

使用的 Poly Haven 资产：

`steel_frame_shelves_01`、`worn_metal_rack`、`industrial_storage_cart`、`metal_tool_chest`、
`old_drill_press`、`old_military_compressor`、`hand_truck`、`wooden_crate_01`、`wooden_crate_02`、
`industrial_pastic_container`、`plastic_container`、`mounted_fluorescent_lights`、`metal_stool_03`、
`utility_box_01`。

使用的 Grab3D 资产：

`forklift`（Cozy Vehicles Kit）；`cnc-machine`、`roller-shutter-door`、`oil-drum`、`metal-crate`、
`storage-box`、`cargo-net`、`electrical-cabinet`、`industrial-control-panel`、`industrial-fan`、
`hydraulic-press`、`lathe-machine`、`welding-machine`、`cable-spool`、`pressure-gauge`（Cozy Industrial & Factory Kit）。

加工说明（派生作品）：

1. Poly Haven 的 ARM 贴图（R=AO、G=Roughness、B=Metallic）经 `Tools/prepare_polyhaven_masks.py`
   转换为 URP Lit 使用的 `*_mask.png`（R=Metallic、A=Smoothness）与 `*_ao.png`；
2. Grab3D 的内嵌贴图由 Unity `ModelImporter.ExtractTextures` 导出，经
   `Tools/prepare_grab3d_masks.py` 合并金属度/粗糙度为 `*_mask.png`，并由
   `Tools/tone_grab3d_textures.py` 统一缩至 1024 并降低饱和度以匹配写实厂房；
3. `Assets/Editor/FactoryPropAssets.cs` 与 `Assets/Editor/FactoryGrab3DProps.cs` 在编辑器内生成
   URP 材质与 Prefab，供 `FactoryBuilder.Build()` 摆放；场景中保留全部原始模型网格的版权归属（CC0）。

---

## 3. 构建期工具（不随仓库分发）

| 工具 | 版本 | 许可 | 用途 |
| --- | --- | --- | --- |
| Blender | 5.3.0 | GPL-2.0-or-later | 网格减面与 FBX 导出（本地安装，未入库） |
| Python | 3.12 | PSF-2.0 | 运行 `Tools/*.py` |

`Tools/` 下的脚本均为一等源码，按本仓库 MIT 许可发布，不包含上述工具的代码。

### 备选方案记录

Blender 5.0 起移除了内置 COLLADA 支持。若后续需要更高保真的 DAE 导入
（例如需要原始 UV 与法线），可选用社区移植版
[`likeBloodMoon/blender5-collada`](https://github.com/likeBloodMoon/blender5-collada)
（GPL-3.0-or-later，纯 Python，声明支持 Blender 5.3）。**该方案未在本仓库使用**：
它属于 GPL 代码，且会把构建链绑定到外部插件；当前管线用自研 DAE 解析 +
顶点焊接即可满足需求（破面检测指标见 `Assets/Robots/*/VERIFY.md`）。
