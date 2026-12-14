# M9 Web 界面静态样张（Mockup · v2）

本目录存放工业机械臂仿真软件 Web 界面的**静态评审样张**，不是产品代码，也不是可直接上线的界面。
样张用于评审布局、配色、状态口径与遮挡关系；评审通过后，视觉规范才移植到 `web/src/` 的产品界面。

> 纪律来源：仓库根目录 `AGENTS.md`（AR-11 单位/坐标、AR-15 业务 UI 只在 `web/`）。
> 设计依据：`docs/plans/2026-12-14-m9-mockup-revision.md`（**v2 修正契约，权威**）；背景见 `docs/plans/2026-12-14-m9-mockup-research.md`、`docs/plans/2026-12-14-m9-web-ui.md` Part A。
> v1 的「中心矩形占位 + 四周面板不遮挡 + 多幕平铺」布局假设已被用户否决，不得沿用。

## 0. v2 相对 v1 的四项修正

1. **舞台铺满**：中心 Unity WebGL 占满整个视口——`.stage` 必须 `position:fixed; inset:0; width:100vw; height:100vh; z-index:0`，UI 全部浮在其上；没有留白边框、不是中心矩形。
2. **浮层收放**：每个 `.float` 都有 `.is-expanded`（默认完整内容）与 `.is-collapsed`（胶囊：标题 + 状态点 + 展开钮）两态，锚点与 DOM 不变，两态间用 `--dur-float: 280ms` / `--ease-float` 平滑过渡；样张至少一处可现场收放（含 `is-collapsed` 用法）。
3. **玻璃透视**：展开态 `--glass-fill` alpha **≤0.38**（实配 0.32）+ `backdrop-filter: blur(18px) saturate(140%)`，隐约透出下方三维网格/剪影；收起态 `--glass-fill-solid` 稍实（0.52）便于读标题。产品玻璃上限 0.55 仍由原门禁 R-GLASS 约束。
4. **评审排版**：左侧/顶部导航列出 8 幕，主区一次只显示一幕 1920×1080 等比大图，细节放 `<details>` 评审抽屉；幕间清晰分隔，标注层默认关闭。

## 1. 文件地图

| 文件 | 角色 | 是否产品引用 |
| --- | --- | --- |
| `tokens.css` | **唯一字面量真源**：颜色 / 字体 / 字号 / 间距 / 圆角 / 阴影 / 动效 / 尺寸 / z 轴；玻璃/浮层/舞台令牌按 v2 契约 §6 | 移植到产品样式 |
| `components.css` | 组件层：只引用 `var(--*)`；必须提供 `.float`（含两态 + transition）、`.stage`（铺满）、`.stage-silhouette` 及按钮/面板/表格/读数等 | 移植到产品样式 |
| `_shell.css` | **REVIEW-ONLY** v2 评审外壳：8 幕导航 / 单幕大图 / `<details>` 抽屉 / 标注层 / 截图模式 | **禁止引用** |
| `mockups.html` | 8 幕评审样张主文件（数据驱动） | 否 |
| `tools/` | 静态门禁（12 条规则）、无头截图脚本 | 否 |
| `out/` | 截图产物，非源码 | 否 |

依赖方向单向：`tokens.css` → `components.css` → 页面样式；`_shell.css` 只被样张文件引用，产品不得引入。

## 2. 令牌与组件契约（来自 v2 文档）

契约真源为 `docs/plans/2026-12-14-m9-mockup-revision.md` §6；本节只是索引，冲突时以该文档为准。

- **改令牌只改 `tokens.css`**：任何颜色、字号、间距、圆角、阴影、动效、尺寸、z 轴调整只在该文件落字面量，所有样张 `var(--x)` 必须有定义（R-TOKEN：MISSING=0、fallback=0）。
- **改组件只改 `components.css`**：禁止写死颜色或尺寸，只允许 `var(--*)`；结构关键字（`flex`/`grid`/`none`/`transparent`/`0`/`100%`/`fr`）除外。
- **v2 玻璃令牌**：`--glass-fill`（0.32，≤0.38）、`--glass-fill-solid`（0.52）、`--glass-blur`（18px）、`--glass-sat`（140%）、`--glass-rim` / `-hi` / `-lo`、`--glass-shadow`。
- **v2 浮层动画令牌**：`--dur-float: 280ms`、`--ease-float: cubic-bezier(.2,.7,.3,1)`。
- **v2 舞台令牌**：`--stage-bg` / `--stage-grid` / `--stage-glow` / `--stage-hud-bg`，恒定深色，两套主题都不覆写（AR-15：引擎只渲染三维画面，不换肤）。
- **主题**：`:root` 深色默认；`[data-theme="light"]` 只覆写同名语义变量（背景/前景/线条/状态弱底/玻璃配方/阴影），字体、字号、间距、圆角、动效、结构尺寸、z 轴共享。
- **强调色占比 ≤5%**：`brand` 只用于激活态、主按钮、焦点环、关键读数高亮，禁止大面积铺底。
- **读数等宽**：关节角/速度/力矩/帧号/时间戳走 `--font-num` + `--num-tabular`（`tabular-nums`）。
- **基准视口**：1920×1080；顶栏 56px、四周 inset 16–20px、面板 320–360px、控件 28/36/44px、圆角上限 16px、字号档 11/12/13/14/16/20/28px。
- **单位/坐标**：对外长度 m、角度 rad（导出边界转 mm / deg）；Z-up 右手系，RPY 为 Z-Y-X，关节顺序 J1–J6（AR-11）。样张中数值仅为展示格式。

## 3. 样张结构（v2：单幕大图 + 导航）

- **8 幕**：boot / main-ready / main-running / teach-drawer / alert / scenario / modal / camera。
- **10 面板**：topbar / joint-table / tcp-pose / telemetry-chart / control-bar / teach-drawer / alert-center / scenario-cards / camera-panel / modal。
- 默认视图：左侧/顶部导航列出 8 幕，主区显示当前一幕大图 + 说明；每幕保留「职责一句 + 尺寸/锚点 + 状态矩阵 + 口径要点」，但放在单独的 `<details>` 评审抽屉里，不压在画面上。
- 舞台始终深色铺满，中央 40–60% 区域留给 3D 交互，四周浮层不设独立底色画布。

支持查询参数：

| 参数 | 作用 |
| --- | --- |
| `?shot=<id>` | 直达单幕（如 `?shot=main-running`） |
| `?only=<面板>` | 只看单个面板特写 |
| `?theme=light\|dark` | 切换主题（舞台恒定深色） |
| `?annot=1` | **显示标注层**；默认隐藏，用于评审尺寸锚点/REVIEW-ONLY 框，不参与实现 |

`?annot=1` 的实现约定：JS 读取该参数并设置 `document.documentElement.dataset.annot = '1'`，外壳样式据此把标注层从 `display:none` 切为可见；标注不得覆盖产品内容。

## 4. 预览方式

- **直接打开**：用浏览器打开 `mockups.html`，无需构建（资源全部相对路径）。
- **本地静态服务**（推荐，避免个别浏览器对本地文件协议的限制）：在 `web/mockups/` 目录执行 `python -m http.server 8000`，再在浏览器访问本机 8000 端口下的 `mockups.html`。
- 无构建步骤、无外部资源、无远程字体、无外部依赖。

## 5. 静态门禁（`tools/check-mockup.mjs`）

零依赖（仅 Node 内置模块）。运行：

```bash
node web/mockups/tools/check-mockup.mjs --self-test   # 12/12 负例检出，clean sample 0 误报
node web/mockups/tools/check-mockup.mjs               # 全量扫描，0 违规
```

退出码语义不变：`0` 通过 / `1` 违规或 self-test 失败 / `2` 输入目录不存在。

| 规则 | 检查内容 |
| --- | --- |
| R-EXT | 外链 / CDN / 远程字体（`http(s)` 或协议相对 `url()`/`@import`） |
| R-EMOJI | emoji / 图形字符（先解码 HTML 实体） |
| R-PATH | 本机绝对路径（`X:/`、`/Users/`、`/home/`、`file://`） |
| R-TOKEN | `var(--x)` 未在 `tokens.css` 定义（含 fallback 形式） |
| R-BAL | HTML 开闭标签配平（忽略 void 元素） |
| R-REF | `link`/`script`/`img` 的本地 `href`/`src` 悬空 |
| R-GLASS | 产品玻璃填充 alpha >0.55，或缺 `--glass-rim`；REVIEW-ONLY 外壳豁免 |
| R-JS | 内联脚本语法（先剥离 ESM 语法） |
| R-SHOT | `SCREENS` 数组 `id` 唯一 |
| **R-STAGE**（v2 新增） | `mockups.html` 的 `.stage` 必须 `position:fixed\|absolute` + `inset:0`（或四边全 0），width 须为 `100vw`/`100%`，禁止中心矩形占位；缺失亦失败 |
| **R-FLOAT**（v2 新增，跨文件） | `components.css` 的 `.float` 须含 `transition` 且同时定义 `.is-expanded` 与 `.is-collapsed`；`mockups.html` 至少一处 `class` 含 `is-collapsed`；缺任一即失败 |
| **R-GLASS2**（v2 新增） | `tokens.css` 展开态 `--glass-fill` 的 rgba alpha 必须 **≤0.38**（比产品上限更严），评审外壳豁免 |

原九条规则保持不变；三条新规则仅追加。门禁在 build 成员落盘前报 R-STAGE / R-FLOAT / R-GLASS2 失败属预期，self-test 不依赖其他成员文件。

## 6. 维护规则

- **样张非产品 UI**：本目录所有内容不参与运行时构建；产品界面在 `web/src/`，评审外壳 `_shell.css` 不得被产品引用。
- **假数据以 `src/` 为准**：样张中的关节角、位姿、告警码、工况名等均为占位，仅示意格式与状态；真实数据契约与文案以 `src/` 与文档字典为准，不得据此编造机型参数。
- **状态来自桥消息**：界面状态由桥事件驱动，样张不表现「自行推断/轮询」的交互；失败、降级、空态口径明确（骨架而非无限转圈，缺失字段直说不伪造）。
- **模态二分**：必须先处理完才能继续操作 3D 的用遮罩弹窗（锁输入、Esc 有出口）；否则用不阻塞的浮层/toast。
- **图标**：禁止 emoji 与图标字体，一律内联 SVG（24×24、`currentColor`）。
- **文本纪律**：全文禁 emoji、禁外链 / 内容分发网络 / 远程字体、禁本机绝对路径。
- **改动同步**：样张确认后移植到产品样式时，令牌与组件需同批改；若与设计文档冲突，以 `AGENTS.md` > `docs/` > 令牌 > 样张的顺序为准。
- **提交**：按 `AGENTS.md` §5.3 的 Conventional Commits 规范，一个提交只做一件事；Git 走 PR 合并后再同步 Plastic。
