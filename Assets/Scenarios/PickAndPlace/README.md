# 搬运 Pick & Place

## 场景

IRB 1200（5 kg / 0.9 m）从台面 A 抓取 2 kg 工件，转移到台面 B 放置。夹爪自重 0.8 kg，
搬运时总负载 2.8 kg，低于额定 5 kg。

| 对象 | 尺寸 | 质量 | 说明 |
| --- | --- | --- | --- |
| 台面 A / B | 600×300×50 mm | — | 静态，碰撞层 `Table` |
| 工件 `wp_01` | 100×100×100 mm | 2 kg | 动态，碰撞层 `Workpiece` |

## 操作

1. 打开 `PickAndPlace.prefab`（只含 `RobotMount` 安装点，不含机器人实例）。
2. 由加载器读取 `scenario.json`，按 `model_config` 创建 `robotId = 1` 的 `RobotInstance`。
3. 加载 `Programs/pick_and_place.roboprogram`，点击运行。

## 预期结果

- 工件随 TCP 移动，抓取时豁免机器人/工件配对碰撞并更新负载，释放后落在台面 B。
- 单循环节拍约 4–5 s（程序含 0.3 s 夹爪等待）。
- 连续 10 个循环可复现，节拍一致。

## 关键配置

| 参数 | 值 | 说明 |
| --- | --- | --- |
| `approach_height_m` | 0.10 | 接近/抬升高度 |
| `gripper_channel` | 0 | 数字输出通道，`true` 闭合、`false` 张开 |
| `wait_s` | 0.3 | 夹爪动作等待 |
| `tool_mass_kg` | 0.8 | 夹爪自重（工具缺省负载） |
| `cycles` | 1（可由 `scenario.json` 覆盖） | 演示重复次数 |
