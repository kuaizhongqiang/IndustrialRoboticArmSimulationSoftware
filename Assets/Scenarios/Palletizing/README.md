# 码垛 Palletizing

## 场景

IRB 2600 将 27 个 10 kg 纸箱按蛇形顺序码放到 3 层托盘（3×3/层，层高 200 mm）。
当前仓库只有 **IRB 2600-12/1.65** 变体：10 kg 纸箱 + 3 kg 夹爪 = 13 kg，超过额定 12 kg，
运行时会记录超载标记（Q-01）。若后续提供 20/1.65 变体，替换 `model_config` 即可消除告警。

| 对象 | 尺寸 | 质量 | 说明 |
| --- | --- | --- | --- |
| 托盘 | 1200×1000×150 mm | 20 kg | 静态，碰撞层 `Table` |
| 纸箱 `box_01`…`box_27` | 300×200×200 mm | 10 kg | 动态，碰撞层 `Workpiece` |

## 操作

1. 打开 `Palletizing.prefab`（含托盘、箱体与 `RobotMount`）。
2. 读取 `scenario.json`，创建 `robotId = 1` 实例。
3. 加载 `Programs/palletizing.roboprogram`（270 条指令，27 个取放序列）并运行。

## 预期结果

- 27 个箱位全部放置，位置误差 ≤ 1 mm，无机器人/场景碰撞告警。
- 每箱一节拍，`ScenarioMetrics.CycleCount = 27`；J2/J3 力矩峰值被记录。
- 关节额定力矩未在机型配置中提供（Q-12），因此只记录峰值、不做超限判定。
- 超载标记 `Overloaded = true`（13 kg > 12 kg）。

## 关键配置

| 参数 | 值 | 说明 |
| --- | --- | --- |
| `gripper_channel` | 0 | 夹爪开合通道 |
| `approach_height_m` | 0.15 | 接近/抬升高度 |
| `wait_s` | 0.2 | 夹爪动作等待 |
| `tool_mass_kg` | 3.0 | 夹爪/吸盘自重 |
