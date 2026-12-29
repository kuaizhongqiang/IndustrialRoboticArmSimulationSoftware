# M10 Web 界面与可视化

> 文档编号：DOC-MOD-010
> 版本：v0.5
> 状态：正式（M10 唯一有效设计）
> 最后更新：2026-12-14
> 所属层：L1 表现层
> 需求：[FR-M10-01 ～ FR-M10-09](../01-需求/需求规格说明.md)
> 上游：[总体架构设计](../02-架构/总体架构设计.md)、[M11 桥接与契约](M11-桥接与契约.md)

---

> **说明（2026-12-11）**：按 2026-12-08 形态决议与 `AGENTS.md` AR-15，业务界面全部在 Web，`M10-界面与可视化.md`（引擎侧 UI 设计）已标注废弃，本文为 M10 唯一实现依据。FR-M10-09 对应本文 §6 命令超时/禁止乐观更新与 §10 加载与降级状态。

---

## 1. 定位与边界

**做什么**：浏览器内的全部业务界面——三维画布宿主、数据面板、控制栏、示教面板、工况入口、告警列表、加载与降级。

**不做什么**：

- 不做三维渲染（引擎负责），不直接操作 `Transform`、`MonoBehaviour`。
- 不做仿真计算（拿到的只有数值快照）。
- 不持有业务规则（哪些动作合法由引擎判定并回执）。
- 不内嵌在 Unity 内，也不使用 UGUI / TextMeshPro。

**判据**：删掉整个 `web/` 目录，引擎仍能编译并跑完一次无头仿真（经 CLI），说明边界成立。

---

## 2. 技术选型与工程结构

| 项 | 选择 | 理由 |
| --- | --- | --- |
| 构建 | Vite 5 | 冷启动快、产物是纯静态文件，可直接丢到任意静态托管 |
| 语言 | TypeScript 5.6（`strict`，`noUncheckedIndexedAccess`） | 与生成的契约类型配合，字段缺失在编译期暴露 |
| 运行时依赖 | **零**（无 React/Vue/状态库） | 界面规模可控；避免框架升级与包体积；与既有工程一致 |
| 样式 | 原生 CSS + CSS 变量（设计令牌） | 无预处理器依赖；主题切换只改令牌 |
| 图表 | Canvas 2D 自绘（力矩/角速度时序） | 避免引入图表库；采样点数固定、绘制逻辑简单 |
| 测试 | Vitest（纯逻辑）+ Playwright（端到端） | 见 [测试与验收策略](../05-工程/测试与验收策略.md) |

```
web/
├── index.html
├── vite.config.ts
├── contracts/              ← 由 contracts/bridge.json 生成，禁止手改
│   └── index.ts
└── src/
    ├── main.ts             ← 装配：创建 Session、挂载视图
    ├── app/                ← 应用骨架、路由（单页，无路由库）
    ├── unity/              ← loader.ts（加载 WebGL）、session.ts（挂桥/命令）
    ├── stores/             ← state.ts（单一状态源 + 订阅）
    ├── views/              ← 面板装配（数据、控制、示教、工况）
    ├── ui/                 ← 无状态组件（表格、按钮、开关、时序图）
    ├── styles/             ← tokens.css、layout.css、components.css
    └── config/             ← 刷新率、画质档位、默认视角
```

**状态模型**：单一可变对象 + 订阅回调，禁止双向绑定库。

```ts
export interface SessionStore {
  readonly get: () => SessionState;
  set(patch: Partial<SessionState>): void;
  subscribe(fn: (s: SessionState) => void): () => void;
}

export interface SessionState {
  status: 'idle' | 'loading' | 'ready' | 'fatal';
  progress: number;              // 0..1
  snapshot?: StateSnapshot;      // 引擎上报的最新快照
  alerts: AlertEntry[];          // 有界，最多 200 条
  bridge: BridgeStats;           // sent/dropped/malformed/unknown
  paused: boolean;
  timeScale: number;
}
```

---

## 3. 信息架构与布局

```
┌───────────────────────────────────────────────┬──────────────────┐
│                                               │  数据面板         │
│                                               │  · 关节表（6 行） │
│            三维画布（WebGL canvas）            │  · 末端位姿       │
│                                               │  · 时序图         │
│            · 相机轨道 / 缩放                   ├──────────────────┤
│            · 对象拾取与高亮                     │  告警列表         │
│                                               │  · 分级 / 去重     │
├───────────────────────────────────────────────┴──────────────────┤
│ 控制栏：▶ 暂停 ⏭ 复位 | 时间缩放 | 工况 ▾ | 桥统计 | 导出 CSV      │
└──────────────────────────────────────────────────────────────────┘
右侧抽屉（按需展开）：示教面板（点动 / 点位 / 程序）
```

- 画布占主区，宽度自适应；右栏固定 360 px（窄屏折叠为抽屉）。
- 底栏高度 48 px，始终可见；导出与桥统计放右侧，避免误触。
- 示教面板是**抽屉**而不是常驻：点动需要大面积按钮，常驻会挤压画布。
- 控制栏提供时间倍率档位 1×/2×/4×/8×（FR-M9-04 / 阶段 D #126）：点击发 `sim.timeScale` 命令，按钮高亮只跟随快照里的实际倍率，底部读数显示「实际 —× · 子步 — · 丢帧 —」。

---

## 4. 三维画布与相机

| 关注点 | 实现 |
| --- | --- |
| 宿主 | 一个 `<canvas>`，由 `loader.ts` 交给 `createUnityInstance` |
| 尺寸 | `ResizeObserver` 监听容器，调用 `unityInstance.SetCanvasSize`（防抖 100 ms） |
| 像素比 | `min(devicePixelRatio, 2)`，超过 2 无收益且显著增加填充率 |
| 相机 | 轨道参数（yaw / pitch / distance / target）由前端计算，经 `camera.set` 下发 |
| 滚轮 | 指针位于画布内时 `preventDefault()` 缩放，画布外不拦截页面滚动 |
| 拖拽 | 左键旋转、中键/空格+左键平移；拖出画布后仍保持捕获直到 `pointerup` |
| 拾取 | 点击 → `interact.pick`（归一化坐标 `xNdc`/`yNdc`）→ 引擎射线 → `interact.picked` 回报 `objectId`（为空表示未命中） |
| 失焦 | `blur` / 标签页隐藏时自动暂停（`document.visibilitychange`），避免后台大量补帧 |

**为什么相机参数在前端**：视角是"看的人"的意图，属于表现层状态；放在引擎会让"刷新页面后视角丢失"成为默认行为。

---

## 5. 数据面板

| 区块 | 内容 | 刷新 |
| --- | --- | --- |
| 关节表 | 6 行 × （角度 / 角速度 / 力矩），带限位进度条与越限高亮 | 10 Hz（可配，上限 30 Hz） |
| 末端位姿 | x/y/z（mm）+ rx/ry/rz（deg）+ 当前 TCP 名 | 10 Hz |
| 时序图 | 关节力矩、角速度双通道，滚动窗口 10 s，Canvas 2D 绘制 | 采样驱动，绘制 30 Hz 上限 |
| 状态条 | 仿真时间、帧序号、子步数、桥统计 | 2 Hz |

**刷新策略**：引擎上行最多 20 Hz（≥50 ms 合并）；面板自身再按配置降频渲染。**禁止**让引擎每帧上行。

**限位来源**：`robot.limits` 事实消息（**不**从 `state.snapshot` 取，避免「快照缺失 → 限位也丢」）。角度占用比按 `minDeg` / `maxDeg` **分方向**计算，非对称轴不得压扁成单值（否则 IRB1200 J2 负侧只报 77%、IRB2600 J2 正侧只报 61%）；周期轴（`maxDeg − minDeg > 360`）不画角度条；`ratedTorqueNm` 缺失的轴不画力矩条并显示 `—`。收到的表若 `robotId` 与快照不一致则整份丢弃（换机型后的旧表）；表丢失时保持上一份并标记「停更」。

数值格式统一走 `formatNumber(value, digits)`，内部 `toFixed` 后补零对齐，避免表格抖动。

---

## 6. 仿真控制

| 控件 | 命令 | 说明 |
| --- | --- | --- |
| 启动 / 继续 | `sim.resume` | 就绪前禁用 |
| 暂停 | `sim.pause` | 幂等期望值，`boot.ready` 后重放 |
| 单步 | `sim.step` | 每次一个固定步长；连点合并为队列 |
| 复位 | `sim.reset` | 需二次确认（会丢弃当前程序进度） |
| 时间倍率 | `sim.timeScale` | 档位 1×/2×/4×/8×（`{scale}`，范围 0.25–8）；命令带 `id` 等回执，越界返回 `ERR-M11-001`；「实际倍率 / 子步 / 丢帧」只读 `state.snapshot`，禁止乐观更新 |

**交互纪律**：

1. 一切命令走 `session.sendCommand(type, payload)`，带 `id`，等待 `command.result`。
2. **禁止乐观更新**：按钮状态在收到 `ok` 后才切换；失败时回滚并提示 `code`。
3. 命令 15 s 超时，超时提示"引擎无响应"，并展示桥统计便于定位。
4. 未就绪（`status !== 'ready'`）时全部禁用，而不是"点了没反应"。

---

## 7. 示教面板

| 区块 | 交互 |
| --- | --- |
| 关节/笛卡儿点动 | 按住即动（`jog.start` → 松开 `jog.stop`），松开必须可靠触发（`pointerup` + `pointercancel` + `blur` 三重兜底） |
| 速度档位 | 1% / 10% / 50% / 100%，切换立即生效 |
| 点位列表 | 记录当前位形（`waypoint.record`）、重命名（`waypoint.rename`）、删除（`waypoint.delete`）、上移下移（`waypoint.move`）；编辑结果由引擎持久化并回 `waypoint.list` |
| 程序列表 | 选择程序、回放 `program.play` / 暂停 `program.pause` / 停止 `program.stop`、单步 `program.step`（指令级单步，区别于 `sim.step` 的仿真步） |
| 保存/加载 | 下载 `.roboprogram`（Blob）与文件选择器导入 |

**要点**：点动是唯一的"持续命令"，必须实现**松开即停**的兜底路径，否则失焦会导致机器人一直动——这是安全项，不是体验项。

---

## 8. 工况入口

- 卡片列表：搬运 / 焊接 / 码垛，展示所需机型、预计节拍、场景缩略图。
- 点击 → `scenario.load`（带 `id`）→ 成功后引擎回报 `scenario.loaded`，页面切换底栏工况名并复位数据面板。
- 加载中显示按钮内联进度，不允许重复点击。

---

## 9. 告警与状态同步

| 级别 | 来源 | 呈现 |
| --- | --- | --- |
| info | 状态变更 | 底栏文字，3 s 自动消失 |
| warning | 接近奇异、接近限位、超载 | 右栏列表，黄色，可点击定位 |
| error | 指令失败、碰撞中止 | 右栏列表，红色，需手动关闭 |
| fatal | 引擎崩溃、桥断开 | 全屏遮罩 + 重新加载按钮 |

**去重**：同一 `code + objectId` 在 2 s 内只留一条，次数累加到条目上。
**定位**：点击条目 → `focus.object`（objectId）→ 引擎高亮并移动相机，回报 `focus.done`。

---

## 10. 加载与降级

```
idle → loading(进度) → ready
                   ↘ fatal(原因 + 重试)
```

| 场景 | 处理 |
| --- | --- |
| WebGL 不可用 | fatal 页，列出浏览器要求（WebGL 2.0）与检测结果，不白屏 |
| 构建产物缺失 | fatal 页，提示"构建未发布"，展示 404 的具体文件路径 |
| 桥未就绪 | 允许进入画面，但全局面板置灰并显示"等待引擎"横幅 |
| 桥断开 / 页面丢失宿主 | 横幅提示"引擎无响应"，保留最后一次快照（标注为"停更"） |
| 加载超时（>60 s） | 提示可继续等待或重试，不禁用画布 |

**禁止**：失败路径下停留在加载遮罩（这是最常见的"看起来死了"）。

---

## 11. 布局与视觉规范

### 11.1 尺寸与断点

| 断点 | 布局 |
| --- | --- |
| ≥1440 px | 画布 + 360 px 右栏 + 48 px 底栏 |
| 1280–1439 px | 画布 + 320 px 右栏 + 48 px 底栏 |
| 1024–1279 px | 右栏折叠为抽屉，底栏保留 |
| <1024 px | 提示"建议 ≥1280×720 使用"，功能仍可用 |

### 11.2 设计令牌

| 令牌 | 值 | 用途 |
| --- | --- | --- |
| `--bg-base` | `#0B1220` | 页面底色 |
| `--bg-panel` | `#151C28` | 面板 |
| `--border` | `#243040` | 分隔线 |
| `--text-primary` | `#E6EDF5` | 主文字 |
| `--text-muted` | `#8A97A8` | 次要文字 |
| `--accent` | `#22D3EE` | 主色 / 选中 |
| `--warn` | `#F5A524` | 警告 |
| `--danger` | `#F04438` | 错误 |
| `--ok` | `#22C55E` | 正常 |

字体：`ui-sans-serif, "Noto Sans SC", system-ui`；数值列使用 `ui-monospace` 等宽，避免跳动。
中文不再依赖 TextMeshPro 字体资源——这是界面移出引擎的直接收益之一。

### 11.3 键盘

| 键 | 动作 |
| --- | --- |
| `Space` | 暂停 / 继续 |
| `→` | 单步 |
| `R` | 复位（需确认） |
| `1`–`6` | 聚焦对应关节行 |
| `F` | 聚焦选中对象 |
| `Esc` | 关闭抽屉 / 取消选择 |

所有按钮需可 Tab 聚焦并回车触发；焦点环不得被 `outline: none` 抹掉。

---

## 12. 对外接口（前端服务层）

```ts
export interface UnitySession {
  readonly ready: boolean;
  start(): Promise<void>;
  dispose(): void;
  send(type: string, payload: unknown, id?: string): void;
  sendCommand(type: string, payload: unknown, timeoutMs?: number): Promise<CommandResult>;
  on(type: string, handler: (payload: unknown) => void): () => void;
}

export interface CommandResult {
  id: string;
  ok: boolean;
  code: string;      // 稳定字符串码，见 M11
  message: string;
}
```

- 视图层只允许依赖 `SessionStore` 与 `UnitySession`，不得直接 import 生成的契约常量做拼接字符串。
- 任何新增消息必须先落到 `contracts/bridge.json`，再生成类型，再使用。

---

## 13. 未决事项

| 编号 | 事项 | 当前倾向 |
| --- | --- | --- |
| U-01 | 时序图是否需要导出 PNG | 先不做，CSV 足够 |
| U-02 | 窄屏（平板）是否需要在画布上叠加点动摇杆 | 待课堂实地验证 |
| U-03 | 多语言 | 本期仅中文，文案集中在一个 `strings.ts` |

---

## 变更记录

| 版本 | 日期 | 变更内容 | 作者 |
| --- | --- | --- | --- |
| v0.1 | 2026-12-08 | 初版：UGUI + TextMeshPro 的引擎内界面设计 | — |
| v0.2 | 2026-12-08 | 整篇重写：界面移出引擎，改为 Vite + TypeScript 零依赖 Web 前端；新增状态模型、加载降级、键盘可达、设计令牌；原 UGUI 面板与告警实现作废 | — |
| v0.3 | 2026-12-11 | 标记为 M10 唯一正式版；补 FR-M10-09 归属说明（命令超时 / 就绪判据 / 桥统计）；需求与追溯矩阵同步 | 复核 |
| v0.4 | 2026-12-14 | 时间缩放按需求裁剪（§3 控制栏、§6 表格）；§4 拾取改用 `interact.pick`/`interact.picked`；§7 点位编辑与程序单步对应到 `waypoint.*`/`program.step` | — |
| v0.5 | 2026-12-14 | §5 注明限位来源为 `robot.limits` 事实消息：角度条按 `minDeg`/`maxDeg` 分方向（非对称不压扁）、周期轴不画角度条、`ratedTorqueNm` 缺失不画力矩条、`robotId` 不符的表丢弃 | — |
| v0.6 | 2026-12-25 | 阶段 D #126：恢复时间倍率 1×/2×/4×/8× 控件（`sim.timeScale` 命令）与「实际倍率 / 子步 / 丢帧」快照读数；§3 控制栏、§6 表格同步 | AI 协作 |
