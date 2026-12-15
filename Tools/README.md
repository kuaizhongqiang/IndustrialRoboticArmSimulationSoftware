# Tools — 机型资源管线

把厂商/开源机型描述转成 Unity 可加载资产的离线工具链。全部脚本为纯 Python 3.12
标准库或 Blender 内嵌 Python，可重复执行，不产生随机差异。

## 前置

| 依赖 | 要求 |
| --- | --- |
| Python | 3.10+（实测 3.12） |
| Blender | 5.x（实测 5.3.0），默认路径 `D:\Blender\blender.exe` |
| Python 包 | `numpy`、`Pillow`（仅 UV 之后的贴图派生需要） |
| 网络 | 首次抓取源文件时需要；之后可用 `--check` 离线校验 |

## 一条命令构建

```powershell
python Tools\build_models.py            # 两台机型
python Tools\build_models.py IRB1200    # 只做一台
```

输出：

```
Assets/Robots/<机型>/Meshes/{base,link1..link6}.fbx
Assets/Robots/<机型>/<variant>.json
```

Prefab、材质与碰撞体由 Unity 菜单 **Tools → Robots → Build Robot Prefabs** 生成
（实现见 `Assets/Editor/RobotPrefabBuilder.cs`）。

## 脚本职责

| 脚本 | 职责 |
| --- | --- |
| `fetch_abb_models.py` | 按固定 commit 抓取 xacro + 视觉/碰撞网格到 `Tools/robot_sources/`（不入库），并写 `_sources.json` 记录 URL/size/sha256 |
| `collada2obj.py` | COLLADA → OBJ，仅搬运几何（Blender 5.x 无 COLLADA 导入器） |
| `mesh_stats.py` | 统计 OBJ/STL 的三角面数与包围盒，用于跨格式对账 |
| `blender_mesh2fbx.py` | 单网格 → FBX：X 镜像、顶点焊接、减面、自动平滑、拓扑体检 |
| `urdf2config.py` | xacro → 机型 JSON（M01 结构）；缺失参数写 `null` 并进 `source.pending` |
| `build_models.py` | 串起以上步骤，并按三角面预算分配减面目标 |
| `blender_uv_unwrap.py` | 已有 FBX → 展开 UV 后导出：Smart UV Project + Pack Islands + 统一纹素密度；可选 `--dissolve-angle` / `--smooth-angle` / `--rebuild-normals` 做共面合并、Beauty 重三角化与法线重建 |
| `build_uv.py` | 批量驱动 UV 展开；默认干跑到 `Tools/.work/unwrapped`，`--apply` 才覆盖 Assets |
| `pbr_texture_pipeline.py` | AI 无缝底图 → BaseMap / NormalMap / MaskMap（HDRP Lit 通道约定） |

## 关键约定（改动前必读）

1. **坐标系**：Unity 网格坐标 = `(x, z, -y)`，由 `blender_mesh2fbx.py` 的 X 镜像与
   FBX/Unity 各自的轴向转换叠加得到。该映射是纯旋转，模型不会左右翻转；
   Prefab 中的关节位置用同一映射（`RobotPrefabBuilder.ToUnity`）。
2. **必须先焊接再做减面**。STL 与自研 OBJ 都是"每三角形独立顶点"的三角汤，
   直接 `Decimate` 会开出大量孔洞（实测某连杆边界边 21 910/25 002）。
   焊接后正常值为 0–230。
3. **不要用 EdgeSplit**。它会把顶点物理切开，制造人为边界边；用
   `shade_auto_smooth` 保留拓扑。
4. **上游数据缺陷要显式修正并留痕**：IRB 2600 的 `link_6` 视觉网格偏大 10 倍，
   以碰撞网格为准缩放，并在 `build_models.py` 与 `THIRD_PARTY_NOTICES.md` 记录。
5. **不补默认值**：质量、惯量、限位等缺失一律留空，不得猜测。
6. **UV 与贴图**：每个连杆独立展开（Smart UV Project 66°，岛间距 0.002），
   按 1024 px/m 统一纹素密度，小零件有 5% UV 面积下限；UV 允许超出 0–1（贴图 Repeat）。
   贴图集按表面类型放在 `Assets/Robots/Common/Textures`，不按机型复制。
   MaskMap 存绝对值（R 金属度 / G AO / B detail / A 光滑度），材质里的
   `_Metallic` / `_Smoothness` 因此固定为 1。
7. **法线贴图强度必须低**：`_NormalScale` 取 0.30–0.35，法线高度场截止 1.5 px。
   取 1.0 且截止 3 px 时，近距离会出现 2–3 mm 的块状明暗，容易被误判为模型法线或
   平滑阈值问题（排查记录见管线文档 §11.9）。

## 自检

```powershell
python Tools\mesh_stats.py Tools\robot_sources\irb1200_5_90\collision\link_1.stl
```

`build_models.py` 会在每个连杆的 `RESULT` 行输出拓扑指标：

```
RESULT|<名>|tris_in=..|tris_out=..|verts=<焊接前>-><焊接后>|edges=..|boundary=..|non_manifold=..|blender_min=..|blender_max=..
```

`boundary` 超过 `max(50, 边数 2%)` 时会打印 `WARN`，提示可能破面。

## 阶段 R：Addressables / WebGL 构建与门禁

| 脚本 | 职责 |
| --- | --- |
| `Tools/build-webgl.mjs` | 以 batchmode 调用 Tuanjie 执行 `RoboSim.EditorTools.RoboSimWebGLBuilder.BuildAll`：构建 Addressables 内容（local，WebGL 目标）→ 构建 WebGL Player → 暂存到 `web/assets/WebGL` → 运行下方门禁。要求构建时没有别的编辑器实例占用本工程；可用 `--editor <Tuanjie.exe>` 或 `TUANJIE_EDITOR` 指定编辑器。 |
| `Tools/verify-addressables-build.mjs` | 校验 `BuildTools/WebGL` 与 `web/assets/WebGL`：`StreamingAssets/aa/WebGL/catalog.json` + `settings.json`（`m_DisableCatalogUpdateOnStart=true`、主 catalog 为本地 RuntimePath）、catalog 引用的全部 `.bundle` 存在且非空、五个地址条目（robots/scenarios/environments）在 `AddressableAssetSettings.asset` 中、WebGL Player 文件非空；并启动临时 127.0.0.1 HTTP 服务逐个 GET catalog / settings / 每个 bundle，比对字节数与 SHA-256。 |
| `Tools/verify-contract.mjs` | 桥契约生成物一致性门禁（既有）。 |
| `Tools/check-links.mjs` | 文档相对链接与锚点门禁（既有）。 |

编辑器内等价入口（Tuanjie 菜单）：`RoboSim/Build/Configure Addressables`、`RoboSim/Build/Build Addressables Content`、`RoboSim/Build/Build WebGL Player`、`RoboSim/Build/Stage R - Rebuild Boot Assets`。实现见 `Assets/Editor/BuildPipeline/RoboSimWebGLBuilder.cs` 与 `StageRAssetsBuilder.cs`。

Addressables 采用默认 `Default` profile 的 Local 变量：`Local.BuildPath = [Addressables.BuildPath]/[BuildTarget]`（`Library/com.unity.addressables/aa/WebGL`），`Local.LoadPath = {Addressables.RuntimePath}/[BuildTarget]`（随 Player 进入 `StreamingAssets/aa/WebGL`）；`BuildRemoteCatalog = false`、`DisableCatalogUpdateOnStartup = true`，本轮不做热更/内容更新（Q27）。将来切 remote 时改 profile 的 `Remote.LoadPath` 并启用 remote catalog 即可，无需改业务代码。分组：`Robots`（`robots/irb1200`、`robots/irb2600`）、`Scenarios`（`scenarios/pickandplace`、`scenarios/welding`、`scenarios/palletizing`）、`Environment`（`environments/factory` → `Assets/Scenes/RobotPreview.scene`）。小配置 JSON 继续放 `Assets/StreamingAssets/Robots|Scenarios`（随 Player 输出，不进 AA）。
