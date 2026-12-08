# `.agents/` — 全 agent 共享目录

本目录是本仓库中**所有 AI agent 共用的规范与技能存放位置**，与具体工具无关：
Codely CLI、Claude Code、Cursor、Copilot、Gemini CLI、Cline、Windsurf 等都从这里读取。

## 目录约定

```
.agents/
  README.md                          # 本文件：路径约定
  skills/
    <skill-name>/
      SKILL.md                       # 技能正文（YAML frontmatter + Markdown）
      references/                    # 可选：较长参考资料
```

`SKILL.md` frontmatter 字段：

```yaml
---
name: <kebab-case 名称，与目录名一致>
description: <一句话说明"何时使用"，包含触发关键词>
allowedTools:                        # 可选
  - run_shell_command
---
```

## 与 AGENTS.md 的关系（重要）

| | 作用 | 是否承载规则 |
| --- | --- | --- |
| `AGENTS.md`（根目录） | 唯一真源：架构约束、编码规范、禁止事项 | ✅ 是 |
| `.agents/skills/*/SKILL.md` | 可执行的操作手册：步骤、命令、故障排查 | ❌ 否 |

- 技能**只写"怎么做"**，规则一律引用 `AGENTS.md` 的编号（如 `AR-03`、§5.4），**不得重述**规则正文。
- 两者冲突时以 `AGENTS.md` 为准；发现技能里出现规则拷贝，应删除该拷贝并改为引用。
- 技能不是 agent 的入口文件，因此可以包含命令与流程；但 agent 的入口文件（`CLAUDE.md`、`.cursorrules` 等）仍只能是 10 行以内的指针。

## 现有技能

| 技能 | 用途 |
| --- | --- |
| [`dual-repo-commit`](skills/dual-repo-commit/SKILL.md) | 双仓库（GitHub + Tuanjie Cloud Plastic）提交与 PR 门禁流程 |

## 新增技能的步骤

1. 建 `.agents/skills/<name>/SKILL.md`，写清触发条件与执行步骤；
2. 规则类内容改为引用 `AGENTS.md` 编号；
3. 在本表登记；
4. 走双仓库提交（见 `dual-repo-commit` 技能）。
