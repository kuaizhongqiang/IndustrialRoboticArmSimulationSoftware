using UnityEngine;

namespace RoboSim.EditorTools
{
    /// <summary>
    /// 使用 Poly Haven（CC0）写实道具模型布置厂房：货架、木箱、料箱、工具柜、
    /// 钻床、空压机、手推车、卷帘门、工作灯等，替代早期用 Box 拼搭的同类道具。
    /// </summary>
    public static partial class FactoryBuilder
    {
        static float BuildPolyHavenProps(Transform parent, FactoryMaterials materials)
        {
            EnsurePolyHavenProps();
            var root = new GameObject("PolyHavenProps");
            root.transform.SetParent(parent, false);
            float triangles = 0f;

            // ---------- 西墙钢木货架（6 组）与架上木箱
            float[] westShelfZ = { -2.20f, -1.03f, 0.14f, 1.31f, 2.48f, 3.65f };
            float[] shelfLevelY = { 0.62f, 1.13f, 1.64f, 2.13f };
            for (int i = 0; i < westShelfZ.Length; i++)
            {
                PlacePolyHavenProp(root.transform, $"WestShelf_{i}", "steel_frame_shelves_01",
                    new Vector3(-11.43f, 0f, westShelfZ[i]), 90f, 0.98f);
            }
            PlaceShelfCrate(root.transform, "WestShelfCrate_1a", "wooden_crate_01", new Vector3(-11.43f, shelfLevelY[0], westShelfZ[1]), 94f);
            PlaceShelfCrate(root.transform, "WestShelfCrate_1b", "wooden_crate_01", new Vector3(-11.43f, shelfLevelY[1], westShelfZ[1]), 88f);
            PlaceShelfCrate(root.transform, "WestShelfCrate_2b", "wooden_crate_01", new Vector3(-11.43f, shelfLevelY[2], westShelfZ[2]), 86f);
            PlaceShelfCrate(root.transform, "WestShelfCrate_3a", "wooden_crate_01", new Vector3(-11.43f, shelfLevelY[1], westShelfZ[3]), 91f);
            PlaceShelfCrate(root.transform, "WestShelfCrate_4b", "wooden_crate_01", new Vector3(-11.43f, shelfLevelY[2], westShelfZ[4]), 93f);
            triangles += 5 * 6576;

            // ---------- 北墙钢木货架（5 组）与架上木箱
            float[] northShelfX = { 4.12f, 5.29f, 6.46f, 7.63f, 8.80f };
            for (int i = 0; i < northShelfX.Length; i++)
            {
                PlacePolyHavenProp(root.transform, $"NorthShelf_{i}", "steel_frame_shelves_01",
                    new Vector3(northShelfX[i], 0f, 8.43f), 180f, 0.98f);
            }
            PlaceShelfCrate(root.transform, "NorthShelfCrate_0a", "wooden_crate_01", new Vector3(northShelfX[0], shelfLevelY[0], 8.40f), 2f);
            PlaceShelfCrate(root.transform, "NorthShelfCrate_0c", "wooden_crate_01", new Vector3(northShelfX[0], shelfLevelY[2], 8.40f), 4f);
            PlaceShelfCrate(root.transform, "NorthShelfCrate_1a", "wooden_crate_01", new Vector3(northShelfX[1], shelfLevelY[0], 8.40f), -4f);
            PlaceShelfCrate(root.transform, "NorthShelfCrate_2a", "wooden_crate_01", new Vector3(northShelfX[2], shelfLevelY[0], 8.40f), 3f);
            PlaceShelfCrate(root.transform, "NorthShelfCrate_2b", "wooden_crate_01", new Vector3(northShelfX[2], shelfLevelY[1], 8.40f), -2f);
            PlaceShelfCrate(root.transform, "NorthShelfCrate_3b", "wooden_crate_01", new Vector3(northShelfX[3], shelfLevelY[2], 8.40f), 5f);
            PlaceShelfCrate(root.transform, "NorthShelfCrate_4a", "wooden_crate_01", new Vector3(northShelfX[4], shelfLevelY[0], 8.40f), 2f);
            triangles += 7 * 6576;

            // ---------- 西墙南段金属置物架
            PlacePolyHavenProp(root.transform, "WestRackSouthA", "worn_metal_rack",
                new Vector3(-11.38f, 0f, -5.58f), 90f, 1f);
            PlacePolyHavenProp(root.transform, "WestRackSouthB", "worn_metal_rack",
                new Vector3(-11.38f, 0f, -6.56f), 90f, 1f);
            triangles += 2 * 6372;

            // ---------- 木箱堆垛（西侧暂存区）
            PlacePolyHavenProp(root.transform, "CrateStackW02a", "wooden_crate_02",
                new Vector3(-9.25f, 0f, -3.30f), 12f, 1f);
            PlacePolyHavenProp(root.transform, "CrateStackW02b", "wooden_crate_02",
                new Vector3(-9.25f, 0.46f, -3.30f), -6f, 1f);
            PlacePolyHavenProp(root.transform, "CrateStackW01", "wooden_crate_01",
                new Vector3(-9.25f, 0.92f, -3.30f), 15f, 1f);
            triangles += 5176 * 2 + 6576;

            PlacePolyHavenProp(root.transform, "CrateStackS02", "wooden_crate_02",
                new Vector3(-9.55f, 0f, -4.75f), -18f, 1f);
            PlacePolyHavenProp(root.transform, "CrateStackS01", "wooden_crate_01",
                new Vector3(-9.55f, 0.46f, -4.75f), 8f, 1f);
            PlacePolyHavenProp(root.transform, "CrateSingleW", "wooden_crate_02",
                new Vector3(-7.85f, 0f, -3.55f), 28f, 1f);
            triangles += 5176 * 2 + 6576;

            // ---------- 东侧木箱堆垛与北侧散箱
            PlacePolyHavenProp(root.transform, "CrateStackE02a", "wooden_crate_02",
                new Vector3(10.45f, 0f, -6.60f), 5f, 1f);
            PlacePolyHavenProp(root.transform, "CrateStackE02b", "wooden_crate_02",
                new Vector3(10.45f, 0.46f, -6.60f), 12f, 1f);
            PlacePolyHavenProp(root.transform, "CrateStackE01", "wooden_crate_01",
                new Vector3(10.45f, 0.92f, -6.60f), -8f, 1f);
            PlacePolyHavenProp(root.transform, "CrateNorth02", "wooden_crate_02",
                new Vector3(4.35f, 0f, 7.55f), 4f, 1f);
            PlacePolyHavenProp(root.transform, "CrateNorth01", "wooden_crate_01",
                new Vector3(4.35f, 0.46f, 7.55f), -6f, 1f);
            triangles += 5176 * 3 + 6576 * 2;

            // ---------- 塑料料箱
            PlacePolyHavenProp(root.transform, "BinWestA", "industrial_pastic_container",
                new Vector3(-10.52f, 0f, -0.05f), 15f, 1f);
            PlacePolyHavenProp(root.transform, "BinWestB", "industrial_pastic_container",
                new Vector3(-10.52f, 0.42f, -0.05f), -8f, 1f);
            PlacePolyHavenProp(root.transform, "BinWestC", "plastic_container",
                new Vector3(-10.48f, 0f, 1.55f), 0f, 1f);
            triangles += 7118 * 2 + 4070;

            PlacePolyHavenProp(root.transform, "BinNorthA", "plastic_container",
                new Vector3(5.25f, 0f, 7.55f), 0f, 1f);
            PlacePolyHavenProp(root.transform, "BinNorthB", "industrial_pastic_container",
                new Vector3(6.15f, 0f, 7.52f), 10f, 1f);
            PlacePolyHavenProp(root.transform, "BinNorthC", "industrial_pastic_container",
                new Vector3(6.15f, 0.42f, 7.52f), -5f, 1f);
            PlacePolyHavenProp(root.transform, "BinNorthD", "plastic_container",
                new Vector3(7.75f, 0f, 7.58f), 0f, 1f);
            triangles += 4070 + 7118 * 2;

            PlacePolyHavenProp(root.transform, "BinBenchA", "plastic_container",
                new Vector3(10.15f, 0f, -1.30f), 0f, 1f);
            PlacePolyHavenProp(root.transform, "BinCncA", "industrial_pastic_container",
                new Vector3(9.35f, 0f, 1.12f), 0f, 1f);
            PlacePolyHavenProp(root.transform, "BinCncB", "industrial_pastic_container",
                new Vector3(9.35f, 0.42f, 1.12f), 8f, 1f);
            triangles += 4070 + 7118 * 2;

            // ---------- 工业储物车、工具柜、钻床、圆凳、手推车
            PlacePolyHavenProp(root.transform, "StorageCart", "industrial_storage_cart",
                new Vector3(9.38f, 0f, -2.55f), 90f, 1f);
            // 储物箱与货盘类道具由 BuildGrab3DProps 补充摆放
            PlacePolyHavenProp(root.transform, "ToolChest", "metal_tool_chest",
                new Vector3(10.38f, 0f, -2.55f), 0f, 1f);
            PlacePolyHavenProp(root.transform, "DrillPress", "old_drill_press",
                new Vector3(10.90f, 0f, 1.28f), 180f, 1f);
            PlacePolyHavenProp(root.transform, "WorkStool", "metal_stool_03",
                new Vector3(10.22f, 0f, 0.15f), 25f, 1f);
            PlacePolyHavenProp(root.transform, "HandTruck", "hand_truck",
                new Vector3(-8.0f, 0f, -6.50f), -20f, 1f);
            triangles += 18902 + 9538 + 21842 + 6576 + 13220;

            // ---------- 西北角空压机
            PlacePolyHavenProp(root.transform, "AirCompressor", "old_military_compressor",
                new Vector3(-10.78f, 0f, 8.18f), 90f, 1f);
            triangles += 79041;

            // ---------- 配电箱（北墙 / 东墙）与工作台灯具
            PlacePolyHavenProp(root.transform, "UtilityBoxNorth", "utility_box_01",
                new Vector3(-5.60f, 0f, 8.44f), 180f, 1f);
            PlacePolyHavenProp(root.transform, "UtilityBoxEast", "utility_box_01",
                new Vector3(11.46f, 0f, 5.90f), -90f, 1f);
            triangles += 2 * 4404;

            PlacePolyHavenProp(root.transform, "BenchFixture", "mounted_fluorescent_lights",
                new Vector3(10.95f, 2.42f, -0.30f), 90f, 1f, false);
            // 灯具吊杆
            CreateCylinderBetween(root.transform, "BenchFixtureRodA",
                new Vector3(10.95f, 2.46f, -0.70f), new Vector3(10.95f, 7.18f, -0.70f),
                0.012f, materials.SteelDark, 0.4f, true, 6);
            CreateCylinderBetween(root.transform, "BenchFixtureRodB",
                new Vector3(10.95f, 2.46f, 0.10f), new Vector3(10.95f, 7.18f, 0.10f),
                0.012f, materials.SteelDark, 0.4f, true, 6);
            triangles += 17820 + 48;

            return triangles;
        }

        static void PlaceShelfCrate(Transform parent, string name, string id, Vector3 position, float yawDeg)
        {
            PlacePolyHavenProp(parent, name, id, position, yawDeg, 1f);
        }
    }
}
