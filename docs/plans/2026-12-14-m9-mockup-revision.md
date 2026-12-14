# M9 Mockup 修正设计契约（v2 — 用户评审反馈后重做）

> 日期：2026-12-14
> 性质：推翻 v1 的核心布局假设，以下为强制口径。所有 mockup 文件按此重写，不得沿用 v1 的"中心矩形占位 + 四周面板不遮挡"思路。

---

## 0. v1 的四项错误（用户明确指出）

1. **中心 Unity WebGL 必须占满整个页面**——v1 把中心画成一个"引擎渲染区"矩形占位、四周留白给面板，完全错误。真实形态是 canvas `position:fixed; inset:0; width:100vw; height:100vh`，铺满 1920×1080，UI 全部浮在其上。
2. **所有 float 必须有展开/收回两态 + 过渡动画**——v1 的面板是静态的，没有收起能力。收起应变成小胶囊（标题+状态点+展开钮），展开显示完整内容，两态间有平滑过渡（尺寸/透明度/位移）。
3. **玻璃效果要能透出下方场景**——v1 玻璃填充不透明度接近 0.55 且不透场景。展开态应降到约 0.28–0.38 + `backdrop-filter: blur(18px) saturate(140%)`，隐约看到下面的三维画面；收起态可稍实（约 0.5）便于读标题。
4. **评审页排版混乱**——v1 把多幕平铺堆叠、标注层与内容重叠。评审页须默认单幕大图 + 清晰导航，标注层默认关闭（`?annot=1` 才开），幕间明确分隔。

---

## 1. 舞台（Stage）强制口径

- `.stage`：`position:fixed; inset:0; width:100vw; height:100vh; z-index:0; overflow:hidden`。**没有任何留白边框、不设 16px inset、不是中间矩形**。
- 三维占位背景（仅 mockup，产品由 Unity canvas 替代）：深色径向渐变 + 透视网格 + 机械臂剪影暗示，铺满整个视口。
- `.stage` 在 light / dark 两套主题下**恒定深色**（AR-15：引擎只渲染三维画面，不换肤）。
- 舞台承载层 `pointer-events` 交给 Unity；Web 覆盖层根容器 `pointer-events:none`，只有浮层子控件 `auto`。

## 2. 浮层（Float）强制口径

- 所有信息面板是 `position:absolute` 的玻璃浮层，`z-index:10+`。
- 定位在四周（左上/右上/左下/右下/顶栏/底栏），**中央约 40–60% 区域完全留给 3D 交互**，面板可覆盖舞台但不设独立底色画布。
- 每个浮层两态：
  - `.is-expanded`（默认）：完整内容。
  - `.is-collapsed`：收为胶囊（仅标题 + 状态点 + 展开按钮），锚点不变、DOM 不重建、选中项与历史不丢。
- 过渡：统一 `transition: width var(--dur-float) var(--ease-float), height …, opacity …, transform …`；时长 `--dur-float: 280ms`，缓动 `cubic-bezier(.2,.7,.3,1)`；收起时内容 `opacity:0` + `translateY(-6px)`，展开反向。
- 收起/展开由 JS 切换 class，样张须提供可点击的交互演示（每幕至少一个浮层可现场收放）。

## 3. 玻璃配方强制口径

- 展开态：`--glass-fill: rgba(..., 0.32)`（**≤0.38**）、`--glass-blur: 18px`、`--glass-sat: 140%`、1px 方向性高光边 `--glass-rim`、三层低对比投影。
- 收起态：`--glass-fill-solid: rgba(..., 0.52)`（稍实，便于读标题）。
- 关键验收：展开态下能**隐约看到下方舞台的网格/剪影**（截图可辨），不是纯色遮挡。
- 门禁 R-GLASS 对组件层检查 alpha ≤0.38（展开态）与 ≤0.55（收起态），评审外壳豁免。

## 4. 评审页排版强制口径

- 默认视图：左侧/顶部导航列出 8 幕，主区显示**当前一幕** 1920×1080 等比大图 + 说明文字；不再把所有幕堆叠在同一屏。
- 标注层（尺寸锚点/REVIEW-ONLY 框）默认 `hidden`，`?annot=1` 显示；标注不得覆盖产品内容。
- `?shot=<id>` 直达单幕、`?only=<面板>` 单节、`?theme=light|dark`、`?annot=1`。
- 每幕保留"职责一句 + 尺寸/锚点 + 状态矩阵 + 口径要点"，但放在**单独的评审抽屉**里，不压在画面上。
- 幕与幕之间用清晰的标题栏/分隔，`<details>` 折叠区承载细节。

## 5. 幕与面板清单（沿用，不增不减）

- 8 幕：boot / main-ready / main-running / teach-drawer / alert / scenario / modal / camera
- 10 面板：topbar / joint-table / tcp-pose / telemetry-chart / control-bar / teach-drawer / alert-center / scenario-cards / camera-panel / modal

## 6. 令牌与类名契约（避免命名漂移，v2 锁定）

令牌层 `tokens.css` 必须定义（原名沿用，v1 已验证 124 个 + 新增下列）：
- 玻璃：`--glass-fill`（0.32）、`--glass-fill-solid`（0.52）、`--glass-blur`（18px）、`--glass-sat`（140%）、`--glass-rim`、`--glass-rim-hi`、`--glass-rim-lo`、`--glass-shadow`
- 浮层动画：`--dur-float: 280ms`、`--ease-float: cubic-bezier(.2,.7,.3,1)`
- 舞台：`--stage-bg`、`--stage-grid`、`--stage-glow`、`--stage-hud-bg`（恒定深色）
- 语义：`--bg/-sunken/-raised/-glass`、`--fg/-2/-3`、`--line/-strong`、`--brand/-strong/-weak`、`--ok/--warn/--error/--fatal/--info` 及 `*-weak`
- 字体/字号/间距/圆角/阴影/z 轴沿用 v1
- 所有样张 `var(--x)` 引用必须在 tokens.css 有定义（门禁 R-TOKEN MISSING=0、fallback=0）

组件层 `components.css` 必须提供：
- `.float`（基础浮层，含 `.is-expanded`/`.is-collapsed` 两态与 transition）、`.float__hd`（标题+状态点+收放钮）、`.float__bd`、`.float__ft`
- `.stage`（铺满）、`.stage-silhouette`（机械臂剪影占位）
- 其余按钮/标签/面板/表格/读数等沿用 v1

## 7. 验收

- 门禁 `check-mockup.mjs` self-test 9/9、全量 0 违规
- 截图 8/8 出图（1920×1080、>3000B）
- 主界面截图可见：舞台铺满、浮层悬浮、玻璃透出下方网格、至少一个浮层收起态胶囊
- 交用户评审确认后才进入 Part B 实际界面搭建
