using UnityEngine;

namespace RoboSim.EditorTools
{
    /// <summary>
    /// 厂房工业细节构建：钢结构加强、输送线、加工中心、叉车、控制柜、货架托盘、
    /// 管线桥架与安全标识。全部为程序化几何，遵循 <see cref="FactoryBuilder"/> 的
    /// 静态批处理与光照贴图约定。
    /// </summary>
    public static partial class FactoryBuilder
    {
        // ------------------------------------------------------------------ 局部坐标辅助

        static Transform NewPivot(Transform parent, string name, Vector3 position, float yawDeg)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yawDeg, 0f));
            return go.transform;
        }

        static GameObject LocalBox(Transform pivot, string name, Vector3 localCenter, Vector3 size,
            Material material, float scale = 0.8f, bool castShadows = true, bool contributeGI = true)
        {
            return CreateBox(pivot, name, pivot.TransformPoint(localCenter), size, pivot.rotation,
                material, scale, castShadows, contributeGI);
        }

        static GameObject LocalCylinder(Transform pivot, string name, Vector3 localCenter,
            float radius, float height, Quaternion localRotation, Material material, float scale = 0.6f,
            bool castShadows = true, bool contributeGI = true, int segments = 12)
        {
            return CreateCylinder(pivot, name, pivot.TransformPoint(localCenter), radius, height,
                pivot.rotation * localRotation, material, scale, castShadows, contributeGI, segments);
        }

        // ------------------------------------------------------------------ 钢结构加强

        /// <summary>柱间斜撑、屋面檩条与柱脚警示护角，让屋顶结构读起来是工业厂房。</summary>
        static float BuildSteelEnhancements(Transform parent, FactoryMaterials m)
        {
            var root = new GameObject("SteelEnhancements");
            root.transform.SetParent(parent, false);
            float triangles = 0f;

            // 柱脚护角：黄色防撞护板 + 黄黑警示带
            foreach (float x in FrameX)
            {
                foreach (float z in new[] { -FrameZ, FrameZ })
                {
                    CreateBox(root.transform, "ColumnGuard", new Vector3(x, 0.48f, z),
                        new Vector3(0.44f, 0.96f, 0.44f), Quaternion.identity, m.Safety, 0.7f);
                    CreateBox(root.transform, "ColumnGuardBand", new Vector3(x, 0.88f, z),
                        new Vector3(0.47f, 0.14f, 0.47f), Quaternion.identity, m.Hazard, 0.7f);
                    triangles += 24f;
                }
            }

            // 柱顶斜撑（沿墙方向向内倾斜 1.1 m 接到屋面梁）
            foreach (float x in FrameX)
            {
                int[] directions = x <= -11f ? new[] { 1 }
                    : x >= 11f ? new[] { -1 }
                    : new[] { -1, 1 };
                foreach (float z in new[] { -FrameZ, FrameZ })
                {
                    foreach (int dir in directions)
                    {
                        Vector3 from = new Vector3(x, 5.2f, z);
                        Vector3 to = new Vector3(x + dir * 1.1f, 6.86f, z);
                        CreateCylinderBetween(root.transform, "KneeBrace", from, to, 0.05f,
                            m.Steel, 0.3f, true, 8);
                        triangles += 32f;
                    }
                }
            }

            // 屋面横向檩条（沿 X），与既有屋面梁形成网格并给天窗制造光影节奏
            foreach (float z in new[] { -6f, -3f, 0f, 3f, 6f })
            {
                CreateBox(root.transform, "PurlinX", new Vector3(0f, 6.96f, z),
                    new Vector3(HalfX * 2f - 0.5f, 0.14f, 0.10f), Quaternion.identity, m.Steel, 0.3f);
                triangles += 12f;
            }

            // 屋面纵向檩条（沿 Z），避开门式刚架主梁位置
            foreach (float x in new[] { -9.5f, -4.0f, 3.2f, 9.5f })
            {
                CreateBox(root.transform, "PurlinZ", new Vector3(x, 6.96f, 0f),
                    new Vector3(0.10f, 0.14f, HalfZ * 2f - 0.5f), Quaternion.identity, m.Steel, 0.3f);
                triangles += 12f;
            }

            return triangles;
        }

        // ------------------------------------------------------------------ 机器人工位输送线

        static float BuildConveyorCell(Transform parent, FactoryMaterials m)
        {
            var root = new GameObject("ConveyorLine");
            root.transform.SetParent(parent, false);
            float triangles = 0f;

            const float z = 2.0f;
            const float x0 = -3.8f;
            const float x1 = 6.4f;
            float cx = (x0 + x1) * 0.5f;
            float length = x1 - x0;

            // 机架侧梁 + 上沿护边
            foreach (float dz in new[] { -0.36f, 0.36f })
            {
                CreateBox(root.transform, "SideRail", new Vector3(cx, 0.74f, z + dz),
                    new Vector3(length, 0.16f, 0.06f), Quaternion.identity, m.MachineBlue, 0.6f);
                CreateBox(root.transform, "BeltEdge", new Vector3(cx, 0.86f, z + dz * 0.86f),
                    new Vector3(length, 0.05f, 0.05f), Quaternion.identity, m.SteelDark, 0.6f);
            }
            createEndGuard(x0 - 0.04f);
            createEndGuard(x1 + 0.04f);
            triangles += 60f;

            // 皮带
            CreateBox(root.transform, "Belt", new Vector3(cx, 0.83f, z),
                new Vector3(length - 0.12f, 0.03f, 0.62f), Quaternion.identity, m.ConveyorBelt, 0.8f);
            triangles += 12f;

            // 支腿与横撑
            foreach (float x in new[] { -3.4f, -1.4f, 0.6f, 2.6f, 4.6f, 6.2f })
            {
                foreach (float dz in new[] { -0.32f, 0.32f })
                {
                    CreateBox(root.transform, "Leg", new Vector3(x, 0.36f, z + dz),
                        new Vector3(0.06f, 0.72f, 0.06f), Quaternion.identity, m.SteelDark, 0.6f);
                    CreateBox(root.transform, "Foot", new Vector3(x, 0.015f, z + dz),
                        new Vector3(0.18f, 0.03f, 0.18f), Quaternion.identity, m.SteelDark, 0.7f);
                }
                CreateBox(root.transform, "LegCross", new Vector3(x, 0.42f, z),
                    new Vector3(0.04f, 0.04f, 0.64f), Quaternion.identity, m.SteelDark, 0.6f);
                triangles += 60f;
            }

            // 端部滚筒
            foreach (float x in new[] { x0 + 0.08f, x1 - 0.08f })
            {
                CreateCylinder(root.transform, "Roller", new Vector3(x, 0.80f, z),
                    0.08f, 0.64f, Quaternion.Euler(90f, 0f, 0f), m.Steel, 0.6f, true, true, 12);
                triangles += 60f;
            }

            // 驱动电机（靠东端外侧）
            CreateBox(root.transform, "DriveGearbox", new Vector3(5.75f, 0.62f, z + 0.35f),
                new Vector3(0.46f, 0.30f, 0.22f), Quaternion.identity, m.MachineDark, 0.7f);
            CreateCylinder(root.transform, "DriveMotor", new Vector3(5.75f, 0.62f, z + 0.56f),
                0.12f, 0.34f, Quaternion.Euler(90f, 0f, 0f), m.SteelDark, 0.7f, true, true, 12);
            CreateBox(root.transform, "DriveGuard", new Vector3(5.75f, 0.82f, z + 0.4f),
                new Vector3(0.52f, 0.04f, 0.26f), Quaternion.identity, m.Safety, 0.7f);
            triangles += 120f;

            // 输送中的工件
            var workpieces = new[]
            {
                (x: -2.7f, zOff: 0f, size: new Vector3(0.34f, 0.24f, 0.40f), mat: m.MachineLight),
                (x: -1.0f, zOff: 0.02f, size: new Vector3(0.34f, 0.22f, 0.40f), mat: m.MachineBlue),
                (x: 0.7f, zOff: -0.02f, size: new Vector3(0.36f, 0.26f, 0.42f), mat: m.MachineLight),
                (x: 2.4f, zOff: 0.01f, size: new Vector3(0.38f, 0.22f, 0.44f), mat: m.PlasticBlue),
                (x: 4.1f, zOff: 0f, size: new Vector3(0.36f, 0.24f, 0.42f), mat: m.MachineLight),
                (x: 5.5f, zOff: -0.02f, size: new Vector3(0.34f, 0.22f, 0.40f), mat: m.Cardboard),
            };
            foreach (var wp in workpieces)
            {
                CreateBox(root.transform, "Workpiece",
                    new Vector3(wp.x, 0.845f + wp.size.y * 0.5f, z + wp.zOff), wp.size,
                    Quaternion.Euler(0f, (wp.x * 13f) % 12f - 6f, 0f), wp.mat, 1.0f);
                triangles += 12f;
            }

            // 输送线操作盒（西端外侧）
            CreateBox(root.transform, "ConveyorConsole", new Vector3(-3.55f, 1.15f, z - 0.52f),
                new Vector3(0.24f, 0.42f, 0.32f), Quaternion.identity, m.MachineDark, 0.9f);
            CreateCylinder(root.transform, "ConsolePost", new Vector3(-3.55f, 0.72f, z - 0.52f),
                0.035f, 0.9f, Quaternion.identity, m.SteelDark, 0.7f, true, true, 8);
            CreateBox(root.transform, "ConsoleGreen", new Vector3(-3.55f, 1.26f, z - 0.69f),
                new Vector3(0.07f, 0.07f, 0.02f), Quaternion.identity, m.LedGreen, 0.5f, false, false);
            CreateBox(root.transform, "ConsoleRed", new Vector3(-3.55f, 1.12f, z - 0.69f),
                new Vector3(0.07f, 0.07f, 0.02f), Quaternion.identity, m.LedRed, 0.5f, false, false);
            triangles += 120f;

            return triangles;

            void createEndGuard(float x)
            {
                CreateBox(root.transform, "EndGuard", new Vector3(x, 0.62f, z),
                    new Vector3(0.10f, 0.62f, 0.80f), Quaternion.identity, m.Safety, 0.7f);
                CreateBox(root.transform, "EndGuardBand", new Vector3(x, 0.78f, z),
                    new Vector3(0.105f, 0.12f, 0.81f), Quaternion.identity, m.Hazard, 0.7f);
            }
        }

        // ------------------------------------------------------------------ 加工中心

        static float BuildMachiningCenter(Transform parent, FactoryMaterials m)
        {
            var root = new GameObject("MachiningCenter");
            root.transform.SetParent(parent, false);
            var pivot = NewPivot(root.transform, "CNC01", new Vector3(10.05f, 0f, 2.95f), 0f);
            float triangles = 0f;

            // 局部正面朝 -X（西），宽沿 Z，深沿 X
            LocalBox(pivot, "Base", new Vector3(0f, 0.09f, 0f),
                new Vector3(1.85f, 0.18f, 1.85f), m.MachineDark, 0.8f);
            LocalBox(pivot, "Body", new Vector3(0f, 1.10f, 0f),
                new Vector3(1.65f, 1.86f, 1.70f), m.MachineBlue, 0.7f);
            LocalBox(pivot, "TopCap", new Vector3(0f, 2.05f, 0f),
                new Vector3(1.74f, 0.06f, 1.78f), m.MachineLight, 0.7f);

            // 前门与观察窗
            LocalBox(pivot, "DoorPanel", new Vector3(-0.835f, 1.10f, 0.30f),
                new Vector3(0.05f, 1.58f, 1.04f), m.MachineLight, 0.8f);
            LocalBox(pivot, "DoorCavity", new Vector3(-0.848f, 1.42f, 0.36f),
                new Vector3(0.02f, 0.66f, 0.62f), m.MachineDark, 0.8f, false);
            LocalBox(pivot, "DoorWindow", new Vector3(-0.865f, 1.42f, 0.36f),
                new Vector3(0.02f, 0.68f, 0.64f), m.Glass, 0f, false, false);
            LocalBox(pivot, "DoorSeam", new Vector3(-0.866f, 1.10f, -0.24f),
                new Vector3(0.02f, 1.50f, 0.02f), m.MachineDark, 0.6f, false);
            LocalBox(pivot, "DoorHandle", new Vector3(-0.895f, 1.12f, -0.14f),
                new Vector3(0.05f, 0.40f, 0.05f), m.SteelDark, 0.8f, false);
            triangles += 120f;

            // 控制台（前左侧）
            LocalBox(pivot, "ConsoleBody", new Vector3(-0.90f, 1.42f, -0.52f),
                new Vector3(0.24f, 0.62f, 0.44f), m.MachineDark, 0.8f);
            LocalBox(pivot, "ConsoleScreen", new Vector3(-1.02f, 1.54f, -0.52f),
                new Vector3(0.02f, 0.30f, 0.32f), m.Screen, 0.6f, false);
            LocalBox(pivot, "ConsoleKeyRow", new Vector3(-1.02f, 1.28f, -0.52f),
                new Vector3(0.02f, 0.13f, 0.34f), m.MachineLight, 0.6f, false);
            LocalBox(pivot, "ConsoleGreen", new Vector3(-1.036f, 1.29f, -0.60f),
                new Vector3(0.02f, 0.05f, 0.05f), m.LedGreen, 0.5f, false, false);
            LocalBox(pivot, "ConsoleRed", new Vector3(-1.036f, 1.29f, -0.50f),
                new Vector3(0.02f, 0.05f, 0.05f), m.LedRed, 0.5f, false, false);
            LocalBox(pivot, "ConsoleYellow", new Vector3(-1.036f, 1.29f, -0.40f),
                new Vector3(0.02f, 0.05f, 0.05f), m.Safety, 0.5f, false, false);
            triangles += 84f;

            // 侧面散热百叶与检修门缝
            for (int i = 0; i < 5; i++)
            {
                LocalBox(pivot, "Vent", new Vector3(0.15f, 1.48f + i * 0.08f, 0.855f),
                    new Vector3(0.92f, 0.035f, 0.02f), m.MachineDark, 0.6f, false);
            }
            LocalBox(pivot, "SidePanelSeam", new Vector3(-0.32f, 1.05f, 0.855f),
                new Vector3(0.03f, 1.60f, 0.02f), m.MachineDark, 0.6f, false);

            // 顶部状态灯柱
            LocalCylinder(pivot, "TowerPole", new Vector3(0.52f, 2.22f, -0.62f),
                0.025f, 0.36f, Quaternion.identity, m.SteelDark, 0.6f, true, true, 8);
            LocalCylinder(pivot, "TowerRed", new Vector3(0.52f, 2.46f, -0.62f),
                0.065f, 0.11f, Quaternion.identity, m.SteelDark, 0.6f, false, true, 10);
            LocalCylinder(pivot, "TowerAmber", new Vector3(0.52f, 2.34f, -0.62f),
                0.065f, 0.11f, Quaternion.identity, m.Beacon, 0.7f, false, true, 10);
            LocalCylinder(pivot, "TowerGreen", new Vector3(0.52f, 2.22f, -0.62f),
                0.065f, 0.11f, Quaternion.identity, m.LedGreen, 0.7f, false, true, 10);
            triangles += 160f;

            // 排屑/冷却液箱（南侧）
            LocalBox(pivot, "CoolantTank", new Vector3(-0.10f, 0.35f, 1.06f),
                new Vector3(0.90f, 0.50f, 0.34f), m.MachineDark, 0.8f);
            LocalBox(pivot, "CoolantCap", new Vector3(-0.10f, 0.61f, 1.06f),
                new Vector3(0.70f, 0.04f, 0.26f), m.MachineLight, 0.8f);
            triangles += 24f;

            // 顶部排风管接到屋面
            CreateCylinderBetween(root.transform, "ExhaustDuct",
                new Vector3(10.5f, 2.10f, 3.45f), new Vector3(10.5f, 6.34f, 3.45f),
                0.10f, m.Steel, 0.4f, true, 12);
            CreateCylinder(root.transform, "DuctFlangeLow", new Vector3(10.5f, 2.14f, 3.45f),
                0.16f, 0.07f, Quaternion.identity, m.SteelDark, 0.5f, true, true, 12);
            CreateCylinder(root.transform, "DuctFlangeHigh", new Vector3(10.5f, 6.33f, 3.45f),
                0.17f, 0.08f, Quaternion.identity, m.SteelDark, 0.5f, true, true, 12);
            triangles += 140f;

            return triangles;
        }

        // ------------------------------------------------------------------ 叉车

        static float BuildForklift(Transform parent, FactoryMaterials m)
        {
            var root = new GameObject("Forklift");
            root.transform.SetParent(parent, false);
            var p = NewPivot(root.transform, "Lift", new Vector3(-3.55f, 0f, -7.35f), 0f);
            float triangles = 0f;

            // 车轮（圆柱轴向 Z）
            foreach (float x in new[] { -0.52f, 0.52f })
            {
                foreach (float z in new[] { -0.48f, 0.48f })
                {
                    LocalCylinder(p, "Wheel", new Vector3(x, 0.23f, z), 0.23f, 0.16f,
                        Quaternion.Euler(90f, 0f, 0f), m.Rubber, 0.8f, true, true, 14);
                    triangles += 80f;
                }
            }

            // 车体、配重与座椅
            LocalBox(p, "Chassis", new Vector3(-0.05f, 0.55f, 0f),
                new Vector3(1.45f, 0.46f, 0.92f), m.Safety, 0.8f);
            LocalBox(p, "Counterweight", new Vector3(-0.72f, 0.62f, 0f),
                new Vector3(0.34f, 0.60f, 0.88f), m.MachineDark, 0.8f);
            LocalBox(p, "CounterGrille", new Vector3(-0.90f, 0.62f, 0f),
                new Vector3(0.03f, 0.32f, 0.66f), m.SteelDark, 0.6f, false);
            LocalBox(p, "SeatBase", new Vector3(-0.18f, 0.83f, 0f),
                new Vector3(0.42f, 0.12f, 0.44f), m.Rubber, 0.8f);
            LocalBox(p, "SeatBack", new Vector3(-0.36f, 1.06f, 0f),
                new Vector3(0.12f, 0.42f, 0.44f), m.Rubber, 0.8f);
            LocalCylinder(p, "SteerColumn", new Vector3(0.10f, 1.02f, 0f), 0.03f, 0.42f,
                Quaternion.Euler(0f, 0f, -30f), m.SteelDark, 0.5f, true, true, 8);
            LocalCylinder(p, "SteerWheel", new Vector3(0.20f, 1.18f, 0f), 0.16f, 0.04f,
                Quaternion.Euler(0f, 0f, 60f), m.Rubber, 0.5f, true, true, 12);
            triangles += 240f;

            // 护顶架
            foreach (float x in new[] { -0.46f, 0.42f })
            {
                foreach (float z in new[] { -0.42f, 0.42f })
                {
                    LocalBox(p, "GuardPost", new Vector3(x, 1.36f, z),
                        new Vector3(0.05f, 1.00f, 0.05f), m.SteelDark, 0.6f);
                }
            }
            LocalBox(p, "GuardRoof", new Vector3(-0.02f, 1.88f, 0f),
                new Vector3(1.02f, 0.06f, 1.02f), m.Safety, 0.7f);
            triangles += 96f;

            // 门架与液压缸
            foreach (float z in new[] { -0.36f, 0.36f })
            {
                LocalBox(p, "MastRail", new Vector3(0.63f, 1.45f, z),
                    new Vector3(0.09f, 2.35f, 0.08f), m.MachineDark, 0.6f);
                LocalBox(p, "MastInner", new Vector3(0.70f, 1.22f, z),
                    new Vector3(0.06f, 1.80f, 0.05f), m.MachineLight, 0.6f);
            }
            foreach (float y in new[] { 0.45f, 1.30f, 2.15f, 2.58f })
            {
                LocalBox(p, "MastCross", new Vector3(0.63f, y, 0f),
                    new Vector3(0.06f, 0.07f, 0.76f), m.MachineDark, 0.6f);
            }
            LocalCylinder(p, "LiftCylinder", new Vector3(0.56f, 1.35f, 0f), 0.055f, 1.70f,
                Quaternion.identity, m.Steel, 0.6f, true, true, 10);
            triangles += 180f;

            // 货叉架与货叉
            LocalBox(p, "Carriage", new Vector3(0.78f, 0.62f, 0f),
                new Vector3(0.07f, 0.62f, 0.86f), m.SteelDark, 0.7f);
            foreach (float z in new[] { -0.26f, 0.26f })
            {
                LocalBox(p, "Fork", new Vector3(1.24f, 0.11f, z),
                    new Vector3(0.92f, 0.05f, 0.11f), m.SteelDark, 0.7f);
            }
            LocalBox(p, "ForkBack", new Vector3(0.80f, 0.34f, 0f),
                new Vector3(0.06f, 0.10f, 0.80f), m.SteelDark, 0.7f);
            triangles += 84f;

            // 车顶警示灯
            LocalBox(p, "BeaconBase", new Vector3(-0.05f, 1.93f, 0f),
                new Vector3(0.12f, 0.03f, 0.12f), m.SteelDark, 0.6f, false);
            LocalCylinder(p, "Beacon", new Vector3(-0.05f, 2.00f, 0f), 0.055f, 0.12f,
                Quaternion.identity, m.Beacon, 0.6f, false, true, 10);
            triangles += 80f;

            return triangles;
        }

        // ------------------------------------------------------------------ 货架、托盘与物料

        static float BuildLogisticsAndStorage(Transform parent, FactoryMaterials m)
        {
            var root = new GameObject("Logistics");
            root.transform.SetParent(parent, false);
            float triangles = 0f;

            // ---------- 北墙货架（3 跨 × 3 层）
            float rackZ = 8.24f;
            float rackDepth = 1.05f;
            float rackHeight = 3.35f;
            float[] bays = { 3.6f, 5.6f, 7.6f, 9.6f };
            float rackMinX = bays[0];
            float rackMaxX = bays[bays.Length - 1];
            float rackLen = rackMaxX - rackMinX;
            float rackMidX = (rackMinX + rackMaxX) * 0.5f;

            foreach (float x in bays)
            {
                foreach (float dz in new[] { -rackDepth * 0.5f, rackDepth * 0.5f })
                {
                    CreateBox(root.transform, "RackPost", new Vector3(x, rackHeight * 0.5f, rackZ + dz),
                        new Vector3(0.08f, rackHeight, 0.08f), Quaternion.identity, m.Rack, 0.8f);
                    CreateBox(root.transform, "RackFoot", new Vector3(x, 0.01f, rackZ + dz),
                        new Vector3(0.20f, 0.02f, 0.20f), Quaternion.identity, m.SteelDark, 0.8f);
                    triangles += 24f;
                }
            }

            float[] levels = { 0.15f, 1.65f, 3.1f };
            foreach (float y in levels)
            {
                foreach (float dz in new[] { -rackDepth * 0.5f, rackDepth * 0.5f })
                {
                    CreateBox(root.transform, "RackBeam", new Vector3(rackMidX, y, rackZ + dz),
                        new Vector3(rackLen, 0.12f, 0.10f), Quaternion.identity, m.Rack, 0.8f);
                    triangles += 12f;
                }
                CreateBox(root.transform, "RackDeck", new Vector3(rackMidX, y + 0.08f, rackZ),
                    new Vector3(rackLen - 0.12f, 0.03f, rackDepth - 0.04f), Quaternion.identity,
                    m.Wood, 0.8f);
                triangles += 12f;
            }

            void NorthPalletLoad(float cx, float levelY, float yaw, float cartonHeight, Material cartonMat)
            {
                CreateBox(root.transform, "Pallet", new Vector3(cx, levelY + 0.16f, rackZ),
                    new Vector3(1.0f, 0.14f, 0.86f), Quaternion.Euler(0f, yaw, 0f), m.Wood, 0.9f);
                if (cartonHeight <= 0.01f) return;
                CreateBox(root.transform, "Carton", new Vector3(cx, levelY + 0.23f + cartonHeight * 0.5f, rackZ),
                    new Vector3(0.84f, cartonHeight, 0.74f), Quaternion.Euler(0f, yaw + 4f, 0f),
                    cartonMat, 1.0f);
                triangles += 24f;
            }

            void NorthBins(float cx, float levelY)
            {
                foreach (float dx in new[] { -0.56f, 0f, 0.56f })
                {
                    CreateBox(root.transform, "PartsBin", new Vector3(cx + dx, levelY + 0.27f, rackZ),
                        new Vector3(0.48f, 0.34f, 0.80f), Quaternion.identity, m.PlasticBlue, 0.9f);
                    CreateBox(root.transform, "PartsBinRim", new Vector3(cx + dx, levelY + 0.455f, rackZ),
                        new Vector3(0.50f, 0.03f, 0.82f), Quaternion.identity, m.MachineBlue, 0.8f);
                    triangles += 24f;
                }
            }

            // 底层
            NorthPalletLoad(4.6f, levels[0], 2f, 0.62f, m.Cardboard);
            NorthPalletLoad(6.6f, levels[0], -3f, 0.70f, m.Cardboard);
            NorthPalletLoad(8.6f, levels[0], 1f, 0f, m.Cardboard);
            // 中层
            NorthBins(4.6f, levels[1]);
            NorthPalletLoad(6.6f, levels[1], 3f, 0.66f, m.Cardboard);
            NorthPalletLoad(8.6f, levels[1], -2f, 0.58f, m.Cardboard);
            // 顶层
            NorthPalletLoad(4.6f, levels[2], -2f, 0.50f, m.Cardboard);
            NorthBins(6.6f, levels[2]);
            NorthPalletLoad(8.6f, levels[2], 2f, 0.44f, m.Cardboard);
            triangles += 120f;

            // ---------- 西墙货架补充料箱
            float westRackX = -11.05f;
            foreach (var bin in new[]
                     {
                         (z: -0.15f, y: 0.41f), (z: 2.0f, y: 0.41f),
                         (z: -1.35f, y: 1.91f), (z: 1.0f, y: 1.91f), (z: 3.35f, y: 1.91f),
                         (z: -0.3f, y: 3.36f), (z: 2.6f, y: 3.36f),
                     })
            {
                CreateBox(root.transform, "WestRackBin", new Vector3(westRackX, bin.y, bin.z),
                    new Vector3(0.86f, 0.32f, 0.56f), Quaternion.identity, m.PlasticBlue, 0.9f);
                CreateBox(root.transform, "WestRackBinRim", new Vector3(westRackX, bin.y + 0.17f, bin.z),
                    new Vector3(0.88f, 0.03f, 0.58f), Quaternion.identity, m.MachineBlue, 0.8f);
                triangles += 24f;
            }

            // ---------- 东侧通道端部：托盘堆垛 + 纸箱
            float stackX = 10.55f;
            float stackZ = -6.75f;
            for (int i = 0; i < 8; i++)
            {
                float yaw = ((i * 37) % 7) - 3f;
                CreateBox(root.transform, "PalletStack", new Vector3(
                        stackX + ((i % 2 == 0) ? 0.01f : -0.015f), 0.075f + i * 0.145f, stackZ),
                    new Vector3(1.20f, 0.14f, 1.00f), Quaternion.Euler(0f, yaw, 0f), m.Wood, 0.9f);
            }
            CreateBox(root.transform, "StackCartonLow", new Vector3(stackX, 1.52f, stackZ),
                new Vector3(0.92f, 0.72f, 0.80f), Quaternion.Euler(0f, 4f, 0f), m.Cardboard, 1.0f);
            CreateBox(root.transform, "StackCartonTop", new Vector3(stackX + 0.05f, 2.09f, stackZ - 0.04f),
                new Vector3(0.58f, 0.42f, 0.52f), Quaternion.Euler(0f, -9f, 0f), m.Cardboard, 1.0f);
            triangles += 160f;

            // ---------- 西侧：缠膜托盘 + 暂存纸箱
            float wrapX = -9.75f;
            float wrapZ = -1.20f;
            CreateBox(root.transform, "WrappedPallet", new Vector3(wrapX, 0.07f, wrapZ),
                new Vector3(1.10f, 0.14f, 1.00f), Quaternion.identity, m.Wood, 0.9f);
            CreateBox(root.transform, "WrappedLoad", new Vector3(wrapX, 0.60f, wrapZ),
                new Vector3(0.94f, 0.92f, 0.86f), Quaternion.identity, m.Cardboard, 1.0f);
            CreateBox(root.transform, "WrapBandLow", new Vector3(wrapX, 0.40f, wrapZ),
                new Vector3(0.97f, 0.12f, 0.89f), Quaternion.identity, m.StretchWrap, 0.8f);
            CreateBox(root.transform, "WrapBandHigh", new Vector3(wrapX, 0.78f, wrapZ),
                new Vector3(0.97f, 0.12f, 0.89f), Quaternion.identity, m.StretchWrap, 0.8f);
            CreateBox(root.transform, "WrappedLabel", new Vector3(wrapX - 0.48f, 0.62f, wrapZ + 0.10f),
                new Vector3(0.015f, 0.16f, 0.24f), Quaternion.identity, m.MachineLight, 0.8f, false);
            triangles += 72f;

            // ---------- 加工中心旁零件台
            CreateBox(root.transform, "PartsStand", new Vector3(9.35f, 0.28f, 1.30f),
                new Vector3(0.80f, 0.56f, 0.60f), Quaternion.identity, m.MachineDark, 0.8f);
            CreateBox(root.transform, "PartsBinA", new Vector3(9.22f, 0.74f, 1.30f),
                new Vector3(0.36f, 0.34f, 0.52f), Quaternion.identity, m.PlasticBlue, 0.9f);
            CreateBox(root.transform, "PartsBinB", new Vector3(9.60f, 0.74f, 1.30f),
                new Vector3(0.36f, 0.34f, 0.52f), Quaternion.identity, m.PlasticBlue, 0.9f);
            triangles += 60f;

            return triangles;
        }

        // ------------------------------------------------------------------ 机械臂控制柜

        static float BuildControllerCabinet(Transform parent, string name, Vector3 position,
            float yawDeg, FactoryMaterials m)
        {
            var root = new GameObject(name);
            root.transform.SetParent(parent, false);
            var p = NewPivot(root.transform, "Cabinet", position, yawDeg);
            float triangles = 0f;

            // 局部正面朝 -X，宽沿 Z，深沿 X
            LocalBox(p, "Skid", new Vector3(0f, 0.05f, 0f),
                new Vector3(0.72f, 0.10f, 1.02f), m.SteelDark, 0.8f);
            LocalBox(p, "Body", new Vector3(0f, 1.02f, 0f),
                new Vector3(0.62f, 1.84f, 0.94f), m.MachineDark, 0.7f);
            LocalBox(p, "Door", new Vector3(-0.325f, 1.04f, 0f),
                new Vector3(0.04f, 1.68f, 0.82f), m.MachineBlue, 0.8f);
            LocalBox(p, "Handle", new Vector3(-0.36f, 1.05f, 0.31f),
                new Vector3(0.04f, 0.28f, 0.04f), m.Steel, 0.8f, false);
            LocalBox(p, "DoorSeam", new Vector3(-0.348f, 1.04f, -0.28f),
                new Vector3(0.015f, 1.64f, 0.02f), m.MachineDark, 0.6f, false);
            for (int i = 0; i < 5; i++)
            {
                LocalBox(p, "Louver", new Vector3(-0.352f, 1.66f + i * 0.055f, -0.02f),
                    new Vector3(0.015f, 0.03f, 0.52f), m.MachineDark, 0.6f, false);
            }
            LocalBox(p, "PanelBezel", new Vector3(-0.36f, 1.34f, -0.08f),
                new Vector3(0.05f, 0.30f, 0.46f), m.MachineDark, 0.8f, false);
            LocalBox(p, "PanelScreen", new Vector3(-0.39f, 1.36f, -0.10f),
                new Vector3(0.02f, 0.20f, 0.30f), m.Screen, 0.6f, false, false);
            LocalBox(p, "BtnEStop", new Vector3(-0.40f, 1.15f, 0.17f),
                new Vector3(0.04f, 0.09f, 0.09f), m.FireRed, 0.8f, false);
            LocalBox(p, "BtnStart", new Vector3(-0.40f, 1.15f, -0.01f),
                new Vector3(0.03f, 0.06f, 0.06f), m.LedGreen, 0.5f, false, false);
            LocalBox(p, "BtnReset", new Vector3(-0.40f, 1.15f, -0.15f),
                new Vector3(0.03f, 0.06f, 0.06f), m.Safety, 0.5f, false, false);
            LocalBox(p, "WarnPlate", new Vector3(-0.36f, 0.55f, 0.12f),
                new Vector3(0.02f, 0.18f, 0.26f), m.Safety, 0.8f, false);
            LocalBox(p, "WarnBar", new Vector3(-0.376f, 0.55f, 0.12f),
                new Vector3(0.01f, 0.05f, 0.18f), m.SteelDark, 0.8f, false);
            LocalBox(p, "StatusBase", new Vector3(0.1f, 1.95f, -0.28f),
                new Vector3(0.10f, 0.04f, 0.10f), m.SteelDark, 0.6f, false);
            LocalCylinder(p, "StatusLamp", new Vector3(0.1f, 2.03f, -0.28f),
                0.035f, 0.12f, Quaternion.identity, m.LedGreen, 0.5f, false, false, 10);
            LocalCylinder(p, "CableGland", new Vector3(0.1f, 0.06f, 0.20f),
                0.04f, 0.12f, Quaternion.identity, m.SteelDark, 0.6f, true, true, 8);
            triangles += 320f;

            return triangles;
        }

        static float BuildControllersAndElectrical(Transform parent, FactoryMaterials m)
        {
            var root = new GameObject("ElectricalEquipment");
            root.transform.SetParent(parent, false);
            float triangles = 0f;

            // 两台机械臂控制柜并排放在作业区西南侧
            triangles += BuildControllerCabinet(root.transform, "Controller_A",
                new Vector3(-5.25f, 0f, -6.58f), 0f, m);
            triangles += BuildControllerCabinet(root.transform, "Controller_B",
                new Vector3(-6.38f, 0f, -6.58f), 0f, m);
            // 东北角备用控制柜
            triangles += BuildControllerCabinet(root.transform, "Controller_C",
                new Vector3(10.55f, 0f, 7.95f), -90f, m);

            // 控制柜到围栏的地面线槽
            foreach (float x in new[] { -5.25f, -6.38f })
            {
                CreateBox(root.transform, "ControllerDuct", new Vector3(x, 0.03f, -5.95f),
                    new Vector3(0.14f, 0.06f, 0.50f), Quaternion.identity, m.SteelDark, 0.8f);
                CreateCylinder(root.transform, "ControllerCable", new Vector3(x, 0.16f, -5.85f),
                    0.045f, 0.32f, Quaternion.Euler(35f, 0f, 0f), m.Rubber, 0.6f, true, true, 8);
                triangles += 60f;
            }

            // 北侧控制柜背后墙面桥架
            CreateBox(root.transform, "WallTray", new Vector3(10.55f, 2.38f, 8.62f),
                new Vector3(1.20f, 0.08f, 0.18f), Quaternion.identity, m.SteelDark, 0.8f);
            CreateCylinder(root.transform, "WallTrayConduit", new Vector3(10.55f, 3.5f, 8.66f),
                0.035f, 2.4f, Quaternion.identity, m.Steel, 0.6f, true, true, 8);
            triangles += 40f;

            return triangles;
        }

        // ------------------------------------------------------------------ 管线、空压机与桥架

        static float BuildPipingAndUtilities(Transform parent, FactoryMaterials m)
        {
            var root = new GameObject("Utilities");
            root.transform.SetParent(parent, false);
            float triangles = 0f;

            const float northInnerZ = HalfZ - WallThickness; // 8.7
            const float eastInnerX = HalfX - WallThickness;  // 11.7

            // ---------- 西北角空压机（写实道具由 BuildPolyHavenProps 摆放）到北墙主管的蓝色压缩空气管
            CreateCylinderBetween(root.transform, "AirRiser",
                new Vector3(-10.78f, 1.15f, 8.18f), new Vector3(-10.78f, 6.50f, 8.18f),
                0.05f, m.PipeBlue, 0.4f, true, 10);
            CreateCylinderBetween(root.transform, "AirTieIn",
                new Vector3(-10.78f, 6.50f, 8.18f), new Vector3(-10.78f, 6.55f, northInnerZ - 0.12f),
                0.05f, m.PipeBlue, 0.4f, true, 10);

            // ---------- 北墙蓝色压缩空气主管
            float airY = 6.55f;
            float airZ = northInnerZ - 0.14f;
            CreateCylinderBetween(root.transform, "AirMainNorth",
                new Vector3(-11.4f, airY, airZ), new Vector3(11.4f, airY, airZ),
                0.055f, m.PipeBlue, 0.35f, true, 10);
            foreach (float x in new[] { -9f, -6.5f, -4f, -1.5f, 1f, 3.5f, 6f, 8.5f, 11f })
            {
                CreateCylinderBetween(root.transform, "AirFlange",
                    new Vector3(x - 0.04f, airY, airZ), new Vector3(x + 0.04f, airY, airZ),
                    0.075f, m.Steel, 0.35f, true, 10);
                CreateBox(root.transform, "AirBracket", new Vector3(x, airY, northInnerZ - 0.05f),
                    new Vector3(0.07f, 0.14f, 0.22f), Quaternion.identity, m.SteelDark, 0.5f);
                triangles += 48f;
            }
            // 北墙主管向作业区方向的下垂支管
            foreach (float x in new[] { -3f, 3f })
            {
                CreateCylinderBetween(root.transform, "AirDrop",
                    new Vector3(x, airY, airZ), new Vector3(x, 4.85f, airZ),
                    0.035f, m.PipeBlue, 0.35f, true, 8);
                CreateCylinder(root.transform, "AirDropValve", new Vector3(x, 4.72f, airZ),
                    0.055f, 0.10f, Quaternion.identity, m.SteelDark, 0.4f, true, true, 10);
                triangles += 48f;
            }

            // ---------- 东墙绿色冷却水管
            float waterY = 6.50f;
            float waterX = eastInnerX - 0.14f;
            CreateCylinderBetween(root.transform, "WaterMainEast",
                new Vector3(waterX, waterY, -8.4f), new Vector3(waterX, waterY, 8.4f),
                0.05f, m.PipeGreen, 0.35f, true, 10);
            foreach (float z in new[] { -7f, -4f, -1f, 2f, 5f, 8f })
            {
                CreateCylinderBetween(root.transform, "WaterFlange",
                    new Vector3(waterX, waterY, z - 0.04f), new Vector3(waterX, waterY, z + 0.04f),
                    0.07f, m.Steel, 0.35f, true, 10);
                CreateBox(root.transform, "WaterBracket", new Vector3(eastInnerX - 0.05f, waterY, z),
                    new Vector3(0.22f, 0.14f, 0.07f), Quaternion.identity, m.SteelDark, 0.5f);
                triangles += 48f;
            }
            // 冷却水管下引至加工中心
            CreateCylinderBetween(root.transform, "WaterDrop",
                new Vector3(waterX, waterY, 3.45f), new Vector3(waterX, 2.12f, 3.45f),
                0.038f, m.PipeGreen, 0.35f, true, 8);
            CreateCylinderBetween(root.transform, "WaterToMachine",
                new Vector3(waterX, 2.12f, 3.45f), new Vector3(10.92f, 2.12f, 3.45f),
                0.038f, m.PipeGreen, 0.35f, true, 8);
            triangles += 60f;

            // ---------- 吊顶新增通长管与既有桥架内的电缆束
            CreateCylinderBetween(root.transform, "CeilingAirLine",
                new Vector3(-11.4f, 6.82f, -7.4f), new Vector3(11.4f, 6.82f, -7.4f),
                0.05f, m.PipeBlue, 0.35f, true, 10);
            foreach (float x in new[] { -9f, -6f, -3f, 0f, 3f, 6f, 9f })
            {
                CreateBox(root.transform, "CeilingPipeHanger", new Vector3(x, 7.0f, -7.4f),
                    new Vector3(0.05f, 0.42f, 0.05f), Quaternion.identity, m.SteelDark, 0.4f, true, true);
                triangles += 12f;
            }

            // 既有桥架（x=2.2，沿 Z）里的彩色电缆
            var cableColors = new[]
            {
                (x: 2.12f, mat: m.Rubber), (x: 2.17f, mat: m.PipeBlue),
                (x: 2.23f, mat: m.FireRed), (x: 2.28f, mat: m.Safety),
            };
            foreach (var cable in cableColors)
            {
                CreateCylinderBetween(root.transform, "TrayCable",
                    new Vector3(cable.x, 6.72f, -8.6f), new Vector3(cable.x, 6.72f, 8.6f),
                    0.018f, cable.mat, 0.3f, true, 6);
                triangles += 36f;
            }

            // ---------- 南墙东段明装线管与接线盒
            CreateCylinderBetween(root.transform, "SouthConduit",
                new Vector3(-1.4f, 2.62f, -northInnerZ + 0.06f), new Vector3(1.35f, 2.62f, -northInnerZ + 0.06f),
                0.022f, m.Steel, 0.5f, true, 8);
            foreach (float x in new[] { -1.0f, 0.6f })
            {
                CreateBox(root.transform, "SouthJunctionBox", new Vector3(x, 2.62f, -northInnerZ + 0.12f),
                    new Vector3(0.20f, 0.24f, 0.12f), Quaternion.identity, m.Cabinet, 1.0f);
                triangles += 12f;
            }

            return triangles;
        }

        // ------------------------------------------------------------------ 安全标识与墙面细节

        static float BuildWarningSign(Transform parent, string name, Vector3 position, float yawDeg,
            FactoryMaterials m, float size = 0.36f)
        {
            var pivot = NewPivot(parent, name, position, yawDeg);
            LocalBox(pivot, "Border", new Vector3(0f, 0f, -0.006f),
                new Vector3(size, size, 0.02f), m.SteelDark, 0.8f, false);
            LocalBox(pivot, "Yellow", new Vector3(0f, 0f, 0.008f),
                new Vector3(size * 0.82f, size * 0.82f, 0.02f), m.Safety, 0.8f, false);
            LocalBox(pivot, "MarkBar", new Vector3(0f, size * 0.08f, 0.022f),
                new Vector3(size * 0.10f, size * 0.32f, 0.012f), m.SteelDark, 0.8f, false);
            LocalBox(pivot, "MarkDot", new Vector3(0f, -size * 0.24f, 0.022f),
                new Vector3(size * 0.10f, size * 0.10f, 0.012f), m.SteelDark, 0.8f, false);
            return 12f;
        }

        static float BuildMandatorySign(Transform parent, string name, Vector3 position, float yawDeg,
            FactoryMaterials m, float size = 0.42f)
        {
            var pivot = NewPivot(parent, name, position, yawDeg);
            LocalBox(pivot, "Border", new Vector3(0f, 0f, -0.006f),
                new Vector3(size, size, 0.02f), m.SteelDark, 0.8f, false);
            LocalBox(pivot, "Blue", new Vector3(0f, 0f, 0.008f),
                new Vector3(size * 0.86f, size * 0.86f, 0.02f), m.MachineBlue, 0.8f, false);
            LocalCylinder(pivot, "WhiteDisc", new Vector3(0f, 0f, 0.02f),
                size * 0.30f, 0.02f, Quaternion.Euler(90f, 0f, 0f), m.MachineLight, 0.8f, false, false, 16);
            return 16f;
        }

        static void BuildExtinguisher(Transform parent, string name, Vector3 position, float yawDeg,
            FactoryMaterials m)
        {
            var pivot = NewPivot(parent, name, position, yawDeg);
            LocalBox(pivot, "Bracket", new Vector3(0f, 0.05f, 0.03f),
                new Vector3(0.30f, 0.46f, 0.05f), m.SteelDark, 0.8f, false);
            LocalCylinder(pivot, "Tank", new Vector3(0f, 0f, 0.16f),
                0.09f, 0.50f, Quaternion.identity, m.FireRed, 0.9f, true, true, 12);
            LocalCylinder(pivot, "Valve", new Vector3(0f, 0.30f, 0.16f),
                0.032f, 0.11f, Quaternion.identity, m.SteelDark, 0.8f, true, true, 8);
            LocalBox(pivot, "Hose", new Vector3(0.09f, 0.02f, 0.18f),
                new Vector3(0.03f, 0.34f, 0.03f), m.Rubber, 0.7f, false);
            LocalBox(pivot, "Band", new Vector3(0f, 0.02f, 0.16f),
                new Vector3(0.19f, 0.05f, 0.19f), m.MachineLight, 0.8f, false);
        }

        static float BuildSafetyAndSignage(Transform parent, FactoryMaterials m)
        {
            var root = new GameObject("SafetyDetails");
            root.transform.SetParent(parent, false);
            float triangles = 0f;

            const float northInnerZ = HalfZ - WallThickness; // 8.7
            const float southInnerZ = -HalfZ + WallThickness; // -8.7
            const float westInnerX = -HalfX + WallThickness;  // -11.7
            const float eastInnerX = HalfX - WallThickness;   // 11.7

            // ---------- 墙裙压条与蓝色腰线
            void WallCapX(float x0, float x1, float z)
            {
                float len = x1 - x0;
                if (len < 0.05f) return;
                float cx = (x0 + x1) * 0.5f;
                CreateBox(root.transform, "WainscotCap", new Vector3(cx, 1.13f, z),
                    new Vector3(len, 0.07f, 0.07f), Quaternion.identity, m.Steel, 0.8f);
                CreateBox(root.transform, "WallBand", new Vector3(cx, 1.34f, z),
                    new Vector3(len, 0.10f, 0.035f), Quaternion.identity, m.MachineBlue, 0.8f);
                triangles += 24f;
            }
            void WallCapZ(float z0, float z1, float x)
            {
                float len = z1 - z0;
                if (len < 0.05f) return;
                float cz = (z0 + z1) * 0.5f;
                CreateBox(root.transform, "WainscotCap", new Vector3(x, 1.13f, cz),
                    new Vector3(0.07f, 0.07f, len), Quaternion.identity, m.Steel, 0.8f);
                CreateBox(root.transform, "WallBand", new Vector3(x, 1.34f, cz),
                    new Vector3(0.035f, 0.10f, len), Quaternion.identity, m.MachineBlue, 0.8f);
                triangles += 24f;
            }

            WallCapX(westInnerX, eastInnerX, northInnerZ - 0.035f);
            WallCapZ(-HalfZ + 0.15f, HalfZ - 0.15f, westInnerX + 0.035f);
            WallCapZ(-HalfZ + 0.15f, HalfZ - 0.15f, eastInnerX - 0.035f);
            // 南墙避开卷帘门（-7.5..-2.5）与人行门（1.6..2.7）
            WallCapX(westInnerX, -7.5f, southInnerZ + 0.035f);
            WallCapX(-2.5f, 1.6f, southInnerZ + 0.035f);
            WallCapX(2.7f, eastInnerX, southInnerZ + 0.035f);

            // ---------- 柱面警示牌（北侧与南侧中部柱）
            foreach (float x in new[] { -6f, 6f })
            {
                triangles += BuildWarningSign(root.transform, "ColumnWarnNorth",
                    new Vector3(x, 2.35f, FrameZ - 0.21f), 180f, m);
                triangles += BuildWarningSign(root.transform, "ColumnWarnSouth",
                    new Vector3(x, 2.35f, -FrameZ + 0.21f), 0f, m);
            }

            // ---------- 围栏与安全门标识
            triangles += BuildWarningSign(root.transform, "FenceWarnA",
                new Vector3(-2.4f, 1.55f, CellMaxZ - 0.03f), 180f, m, 0.40f);
            triangles += BuildWarningSign(root.transform, "FenceWarnB",
                new Vector3(4.3f, 1.55f, CellMaxZ - 0.03f), 180f, m, 0.40f);
            triangles += BuildMandatorySign(root.transform, "GatePpeSign",
                new Vector3(CellMaxX + 0.03f, 1.58f, -1.95f), 90f, m, 0.44f);

            // ---------- 卷帘门上方出口指示灯
            CreateBox(root.transform, "RollerExitSign",
                new Vector3(-5f, 5.05f, southInnerZ + 0.06f), new Vector3(0.92f, 0.28f, 0.07f),
                Quaternion.identity, m.ExitSign, 1.5f, false);
            // 白色方向箭头
            CreateBox(root.transform, "ExitArrowShaft", new Vector3(-4.94f, 5.05f, southInnerZ + 0.10f),
                new Vector3(0.42f, 0.06f, 0.012f), Quaternion.identity, m.MachineLight, 0.8f, false);
            CreateBox(root.transform, "ExitArrowHeadA", new Vector3(-5.16f, 5.09f, southInnerZ + 0.10f),
                new Vector3(0.16f, 0.05f, 0.012f), Quaternion.Euler(0f, 0f, 42f), m.MachineLight,
                0.8f, false);
            CreateBox(root.transform, "ExitArrowHeadB", new Vector3(-5.16f, 5.01f, southInnerZ + 0.10f),
                new Vector3(0.16f, 0.05f, 0.012f), Quaternion.Euler(0f, 0f, -42f), m.MachineLight,
                0.8f, false);
            triangles += 48f;

            // ---------- 卷帘门两侧防撞柱
            foreach (float x in new[] { -7.78f, -2.22f })
            {
                CreateCylinder(root.transform, "Bollard", new Vector3(x, 0.47f, -8.30f),
                    0.09f, 0.94f, Quaternion.identity, m.Safety, 0.8f, true, true, 12);
                CreateCylinder(root.transform, "BollardBand", new Vector3(x, 0.80f, -8.30f),
                    0.10f, 0.14f, Quaternion.identity, m.Hazard, 0.8f, true, true, 12);
                CreateCylinder(root.transform, "BollardBase", new Vector3(x, 0.015f, -8.30f),
                    0.14f, 0.03f, Quaternion.identity, m.SteelDark, 0.8f, true, true, 12);
                triangles += 120f;
            }

            // ---------- 消防与应急设施
            BuildExtinguisher(root.transform, "ExtinguisherNorth",
                new Vector3(-4.25f, 1.15f, northInnerZ - 0.10f), 180f, m);
            BuildExtinguisher(root.transform, "ExtinguisherSouth",
                new Vector3(3.45f, 1.10f, southInnerZ + 0.10f), 0f, m);
            triangles += 80f;

            // 急救箱（北墙）
            var aidPivot = NewPivot(root.transform, "FirstAid", new Vector3(-3.15f, 1.85f, northInnerZ - 0.09f), 180f);
            LocalBox(aidPivot, "Box", new Vector3(0f, 0f, 0f),
                new Vector3(0.46f, 0.46f, 0.14f), m.MachineLight, 1.0f);
            LocalBox(aidPivot, "CrossH", new Vector3(0f, 0f, 0.075f),
                new Vector3(0.24f, 0.07f, 0.015f), m.PipeGreen, 0.8f, false);
            LocalBox(aidPivot, "CrossV", new Vector3(0f, 0f, 0.075f),
                new Vector3(0.07f, 0.24f, 0.015f), m.PipeGreen, 0.8f, false);
            triangles += 36f;

            // 安全告示牌细节（给既有黄牌加页眉与图标条）
            CreateBox(root.transform, "PosterHeader", new Vector3(0.7f, 2.58f, northInnerZ - 0.075f),
                new Vector3(0.78f, 0.10f, 0.015f), Quaternion.identity, m.SteelDark, 0.8f, false);
            CreateBox(root.transform, "PosterIconA", new Vector3(0.42f, 2.34f, northInnerZ - 0.075f),
                new Vector3(0.18f, 0.24f, 0.015f), Quaternion.identity, m.SteelDark, 0.8f, false);
            CreateBox(root.transform, "PosterIconB", new Vector3(0.70f, 2.34f, northInnerZ - 0.075f),
                new Vector3(0.18f, 0.24f, 0.015f), Quaternion.identity, m.SteelDark, 0.8f, false);
            CreateBox(root.transform, "PosterIconC", new Vector3(0.98f, 2.34f, northInnerZ - 0.075f),
                new Vector3(0.18f, 0.24f, 0.015f), Quaternion.identity, m.SteelDark, 0.8f, false);
            triangles += 48f;

            // ---------- 南墙管理看板与排风扇
            var boardPivot = NewPivot(root.transform, "KanbanBoard",
                new Vector3(4.05f, 2.55f, southInnerZ + 0.04f), 0f);
            LocalBox(boardPivot, "Frame", Vector3.zero,
                new Vector3(1.16f, 0.86f, 0.05f), m.SteelDark, 0.9f, false);
            LocalBox(boardPivot, "Face", new Vector3(0f, 0f, 0.03f),
                new Vector3(1.06f, 0.76f, 0.02f), m.MachineLight, 0.9f, false);
            LocalBox(boardPivot, "Header", new Vector3(0f, 0.28f, 0.045f),
                new Vector3(1.02f, 0.14f, 0.01f), m.MachineBlue, 0.9f, false);
            for (int col = 0; col < 4; col++)
            {
                Material tileMat = col % 2 == 0 ? m.Safety : m.PlasticBlue;
                for (int row = 0; row < 2; row++)
                {
                    LocalBox(boardPivot, "Card",
                        new Vector3(-0.36f + col * 0.24f, 0.02f - row * 0.24f, 0.045f),
                        new Vector3(0.18f, 0.16f, 0.008f), tileMat, 0.9f, false);
                }
            }
            triangles += 72f;

            var inspectPivot = NewPivot(root.transform, "InspectionBoard",
                new Vector3(9.4f, 2.5f, southInnerZ + 0.04f), 0f);
            LocalBox(inspectPivot, "Frame", Vector3.zero,
                new Vector3(1.34f, 0.92f, 0.05f), m.SteelDark, 0.9f, false);
            LocalBox(inspectPivot, "Face", new Vector3(0f, 0f, 0.03f),
                new Vector3(1.24f, 0.82f, 0.02f), m.MachineLight, 0.9f, false);
            LocalBox(inspectPivot, "Header", new Vector3(0f, 0.30f, 0.045f),
                new Vector3(1.20f, 0.14f, 0.01f), m.PipeGreen, 0.9f, false);
            for (int row = 0; row < 3; row++)
            {
                for (int col = 0; col < 5; col++)
                {
                    LocalBox(inspectPivot, "RowTick",
                        new Vector3(-0.44f + col * 0.22f, 0.06f - row * 0.16f, 0.045f),
                        new Vector3(0.16f, 0.07f, 0.008f),
                        (col + row) % 3 == 0 ? m.Safety : m.MachineBlue, 0.9f, false);
                }
            }
            triangles += 100f;

            var fanPivot = NewPivot(root.transform, "SouthWallFan",
                new Vector3(-0.9f, 5.45f, southInnerZ + 0.08f), 0f);
            LocalBox(fanPivot, "FanFrame", Vector3.zero,
                new Vector3(1.10f, 0.86f, 0.12f), m.MachineDark, 0.8f, false);
            for (int i = 0; i < 6; i++)
            {
                LocalBox(fanPivot, "FanLouver", new Vector3(0f, -0.30f + i * 0.12f, 0.075f),
                    new Vector3(0.94f, 0.07f, 0.04f), m.Steel, 0.8f, false);
            }
            LocalCylinder(fanPivot, "FanHub", new Vector3(0f, 0f, 0.085f),
                0.17f, 0.06f, Quaternion.Euler(90f, 0f, 0f), m.SteelDark, 0.8f, false, false, 14);
            triangles += 120f;

            // 南墙明装立管与接线箱
            CreateCylinderBetween(root.transform, "SouthRiserA",
                new Vector3(-1.75f, 0.05f, southInnerZ + 0.08f),
                new Vector3(-1.75f, 5.05f, southInnerZ + 0.08f),
                0.03f, m.Steel, 0.5f, true, 8);
            CreateBox(root.transform, "SouthRiserBoxA", new Vector3(-1.75f, 1.35f, southInnerZ + 0.13f),
                new Vector3(0.22f, 0.30f, 0.10f), Quaternion.identity, m.Cabinet, 1.0f);
            CreateCylinderBetween(root.transform, "SouthRiserB",
                new Vector3(8.6f, 0.05f, southInnerZ + 0.08f),
                new Vector3(8.6f, 6.2f, southInnerZ + 0.08f),
                0.03f, m.Steel, 0.5f, true, 8);
            CreateBox(root.transform, "SouthRiserBoxB", new Vector3(8.6f, 1.4f, southInnerZ + 0.13f),
                new Vector3(0.26f, 0.32f, 0.12f), Quaternion.identity, m.Cabinet, 1.0f);
            triangles += 100f;

            // ---------- 北墙货架顶部料箱上方的小型标识牌
            CreateBox(root.transform, "RackSignPlate", new Vector3(6.6f, 3.86f, 8.24f),
                new Vector3(1.20f, 0.24f, 0.03f), Quaternion.identity, m.Safety, 1.2f, false);
            CreateBox(root.transform, "RackSignBar", new Vector3(6.6f, 3.86f, 8.22f),
                new Vector3(0.88f, 0.07f, 0.012f), Quaternion.identity, m.SteelDark, 0.8f, false);
            triangles += 24f;

            return triangles;
        }
    }
}
