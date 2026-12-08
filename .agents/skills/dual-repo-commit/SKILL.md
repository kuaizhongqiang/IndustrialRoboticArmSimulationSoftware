---
name: dual-repo-commit
description: 在本仓库提交、推送或同步代码与文档时使用。覆盖 GitHub（git + gh，main 受 PR 门禁保护）与 Tuanjie Cloud Plastic（cm）双仓库的提交顺序、PR 合并、忽略规则与故障排查。适用于任何“提交/推送/合并/同步/发 PR/checkin”请求。
allowedTools:
  - run_shell_command
  - read_file
---

# 双仓库提交规范（GitHub + Tuanjie Cloud Plastic）

同一份工作副本归属两个版本库，**两边都要提交**。本技能只描述操作步骤；
架构约束、编码规范与禁止事项以根部 `AGENTS.md` 为唯一真源（尤其 §5.3 提交规范、§5.4 分支门禁、§5.5 双仓库同步）。

## 1. 两端身份

| 仓库 | 远端 / 仓库 | 分支 | 客户端 |
| --- | --- | --- | --- |
| Git | `origin` → `github.com/kuaizhongqiang/IndustrialRoboticArmSimulationSoftware` | `main`（受保护） | `git` 2.x、`gh` 2.9x |
| Plastic | `IndustrialRoboticArmSimulationSoftware@tj_kuaiprojcet@cloud.cn` | `/main` | `cm` 11.x（`C:\Program Files\PlasticSCM5\client\cm.exe`） |

不对称之处：

- **只有 Git 侧有门禁**：`main` 禁止直推，必须 PR 合并；Plastic 侧无 PR，但同样禁止纳入生成目录。
- 忽略规则是**两份文件**：Git 用 `.gitignore`，Plastic 用 `ignore.conf`。新增生成目录时两处都要加，否则其中一端会把 `Library/`、`.codely-cli/` 收进去。

## 2. 标准流程（六步）

```bash
# ── 0. 预检：两端都应干净，且不在 Play Mode 编译中 ──
git status -sb
cm status --all

# ── 1. 开分支（禁止在 main 上直接提交）──
git switch -c feat/m02-ik

# ── 2. 提交（Conventional Commits，中文正文）──
git add -A
git commit -m "feat(M02): 实现 6 轴解析逆解" -m "- 8 组解去重与最近距离筛选" -m "- 奇异位形阈值集中到 Tolerances"

# ── 3. 推送并开 PR ──
git push -u origin feat/m02-ik
gh pr create --base main --head feat/m02-ik \
  --title "feat(M02): 实现 6 轴解析逆解" \
  --body "## 变更
- 8 组解去重与筛选

## 验证
- EditMode 单元测试 42 项通过
- 正解回代误差 < 1e-9 m"

# ── 4. 合并（squash，自动删分支）──
gh pr merge <PR号> --squash --delete-branch

# ── 5. 回到主线 ──
git switch main
git pull --ff-only

# ── 6. 同步 Plastic（必须在 Git 合并之后）──
cm add * -R --ignorefailed
cm ci --all -c "feat(M02): 实现 6 轴解析逆解"
```

顺序不可颠倒：**先 Git 走完 PR，再 `cm ci`**，否则 Plastic 会记录一份尚未评审的内容。

## 3. 提交信息规范

```
<type>(<scope>): <中文摘要>

- 要点一
- 要点二
```

- `type`：`feat` / `fix` / `docs` / `refactor` / `test` / `perf` / `chore` / `build` / `ci`。
- `scope`：模块号优先（`M01`–`M10`、`ARCH`、`REPO`、`DOC`、`BRAND`）。
- PR 标题即最终 squash 提交信息，需与提交信息一致。
- 一个 PR 只做一件事；混合改动请拆分。

## 4. 忽略规则维护

| 端 | 文件 | 必须覆盖 |
| --- | --- | --- |
| Git | `.gitignore` | `Library/`、`Temp/`、`Logs/`、`UserSettings/`、`obj/`、`*.csproj`、`*.sln`、`.codely-cli/`、`.plastic/`、`screenshots/` |
| Plastic | `ignore.conf` | 同上（Plastic 不读 `.gitignore`） |

`Assets/**/*.meta` **必须入库**，两端都不得忽略。新增目录后跑一次 `git check-ignore -v <路径>` 与 `cm status --all` 双重确认。

## 5. 故障排查（均为本项目实测过的坑）

| 现象 | 原因 | 处理 |
| --- | --- | --- |
| `remote: error: GH006: Protected branch update failed` + `protected branch hook declined` | 直接推 `main` | 属预期行为；改走分支 + PR。若已在本地多出提交：`git reset --hard origin/main` |
| `gh api` 报 `Problems parsing JSON (HTTP 400)` | PowerShell 5.1 的 `-Encoding utf8` 写了 BOM | 用 `[System.IO.File]::WriteAllText($p, $j, (New-Object System.Text.UTF8Encoding $false))` 写 payload |
| `cm add .` 无效果，提示"即将添加所选项" | `.` 表示当前选中项，不递归 | 用 `cm add * -R --ignorefailed` |
| 命令输出正常但 `Exit Code: 255` | `git`/`cm` 把正常信息写到 stderr，PowerShell 包装成 NativeCommandError | 看输出内容判断，不要只看退出码；必要时 `2>&1 \| Out-Null` |
| 每个文件都提示 `LF will be replaced by CRLF` | `core.autocrlf=true` 与 `.gitattributes` 冲突 | 仓库已统一 `* text=auto eol=lf`；首次 `git add --renormalize .` 后不再出现 |
| `gh pr merge` 报合并方式不可用 | 仓库只允许 squash | 固定用 `--squash`（`allow_merge_commit`/`allow_rebase_merge` 已关闭） |
| Plastic 里出现 `Library`、`.codely-cli` | `ignore.conf` 缺规则 | 补规则后重新 `cm status --all` 确认消失，再 `cm add` |

## 6. 完成判据（四条全绿才算交付）

```bash
git log --oneline -1                 # main 顶端是本次 squash 提交
git status -sb                       # ## main...origin/main，无改动
gh pr view <PR号> --json state,mergeCommit   # state = MERGED
cm status --all                      # 头部显示 (cs:N - head) 且无挂起项
```

## 7. 禁止事项

1. 直接 `git push origin main`、`git push --force`、`git commit --no-verify`。
2. 用 `gh api` 临时关闭分支保护来"赶时间"；确需紧急处理，先说明原因，事后立即恢复并记录。
3. 只提交一端就宣称完成。
4. `cm ci` 前跳过 `cm add`（新文件不会入库，且不会报错）。
5. 把 `Library/`、`Temp/`、`Logs/`、`UserSettings/`、`.codely-cli/` 提交进任何一端。
6. 在本技能内重述架构规则——需要时引用 `AGENTS.md` 的编号。
