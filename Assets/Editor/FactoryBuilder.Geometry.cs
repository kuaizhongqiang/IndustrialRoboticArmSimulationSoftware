using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace RoboSim.EditorTools
{
    /// <summary>
    /// 厂房几何构建：围护结构、钢结构、吊顶管线、作业区围栏、生产辅助设施。
    /// 所有墙面开洞坐标使用**墙面本地坐标 u∈[0,length]**（不是世界坐标），
    /// 由 <see cref="BuildWalls"/> 统一换算。
    /// </summary>
    public static partial class FactoryBuilder
    {
        // ------------------------------------------------------------------ 开洞定义

        static List<Opening> SouthOpenings()
        {
            return new List<Opening>
            {
                new Opening(4.5f, 9.5f, 0f, 4.6f, true),      // 卷帘门 x -7.5..-2.5
                new Opening(13.6f, 14.7f, 0f, 2.1f, true),    // 人行门 x 1.6..2.7
                new Opening(1.4f, 3.4f, 1.7f, 3.9f),          // 窗 x -10.6..-8.6
                new Opening(17.2f, 19.2f, 1.7f, 3.9f),        // 窗 x 5.2..7.2
            };
        }

        static List<Opening> NorthOpenings()
        {
            return new List<Opening>
            {
                new Opening(4f, 8f, 4.7f, 6.3f),
                new Opening(10f, 14f, 4.7f, 6.3f),
                new Opening(16f, 20f, 4.7f, 6.3f),
            };
        }

        static List<Opening> SideOpenings()
        {
            return new List<Opening> { new Opening(4f, 14f, 2.1f, 5.6f) };
        }

        // ------------------------------------------------------------------ 室外地坪与地面

        static float BuildExteriorGround(Transform parent, FactoryMaterials materials)
        {
            var root = new GameObject("ExteriorGround");
            root.transform.SetParent(parent, false);

            CreateBox(root.transform, "Yard", new Vector3(0f, -0.5f, 0f),
                new Vector3(200f, 0.2f, 200f), Quaternion.identity, materials.Asphalt,
                0.05f, false, false);
            return 12f;
        }

        static float BuildFloor(Transform parent, FactoryMaterials materials)
        {
            var root = new GameObject("Floor");
            root.transform.SetParent(parent, false);

            GameObject floor = CreateMeshObject(root.transform, "FloorSlab",
                GetBoxMesh(new Vector3(HalfX * 2f, FloorThickness, HalfZ * 2f), true),
                new Vector3(0f, -FloorThickness * 0.5f, 0f), Quaternion.identity,
                materials.Floor, 1f, true, true);

            // 保留物理地面：原来的 Ground 平面被停用，碰撞改由地板承担。
            if (floor.GetComponent<BoxCollider>() == null)
            {
                var collider = floor.AddComponent<BoxCollider>();
                collider.center = Vector3.zero;
                collider.size = new Vector3(HalfX * 2f, FloorThickness, HalfZ * 2f);
            }

            return 12f;
        }

        // ------------------------------------------------------------------ 墙体

        static float BuildWalls(Transform parent, FactoryMaterials materials)
        {
            var root = new GameObject("Walls");
            root.transform.SetParent(parent, false);

            float triangles = 0f;
            float zSouth = -HalfZ + WallThickness * 0.5f;
            float zNorth = HalfZ - WallThickness * 0.5f;
            float xWest = -HalfX + WallThickness * 0.5f;
            float xEast = HalfX - WallThickness * 0.5f;

            List<Opening> south = SouthOpenings();
            List<Opening> north = NorthOpenings();
            List<Opening> side = SideOpenings();

            // 南墙：卷帘门 + 人行门 + 两扇窗
            var southOrigin = new Vector3(-HalfX, 0f, zSouth);
            triangles += BuildWallPanels(root.transform, "Wall_South", southOrigin, true,
                HalfX * 2f, 0f, WallHeight, south, materials.Wall);
            triangles += BuildWainscot(root.transform, "Wainscot_South", southOrigin, true,
                HalfX * 2f, south, Vector3.forward, materials.Wainscot);
            triangles += BuildWallReveals(root.transform, "Reveal_South", southOrigin, true,
                HalfX * 2f, south, Vector3.forward, materials.SteelDark);
            triangles += BuildGlassPanes(root.transform, "Glass_South", southOrigin, true, south, materials.Glass);
            triangles += BuildWindowFrames(root.transform, "Frame_South", southOrigin, true, south, materials.Steel);
            triangles += BuildRollerDoor(root.transform, zSouth, materials);

            // 北墙：高侧窗带
            var northOrigin = new Vector3(-HalfX, 0f, zNorth);
            triangles += BuildWallPanels(root.transform, "Wall_North", northOrigin, true,
                HalfX * 2f, 0f, WallHeight, north, materials.Wall);
            triangles += BuildWainscot(root.transform, "Wainscot_North", northOrigin, true,
                HalfX * 2f, north, Vector3.back, materials.Wainscot);
            triangles += BuildWallReveals(root.transform, "Reveal_North", northOrigin, true,
                HalfX * 2f, north, Vector3.back, materials.SteelDark);
            triangles += BuildGlassPanes(root.transform, "Glass_North", northOrigin, true, north, materials.Glass);
            triangles += BuildWindowFrames(root.transform, "Frame_North", northOrigin, true, north, materials.Steel);

            // 东/西墙：各一条长窗
            var westOrigin = new Vector3(xWest, 0f, -HalfZ);
            triangles += BuildWallPanels(root.transform, "Wall_West", westOrigin, false,
                HalfZ * 2f, 0f, WallHeight, side, materials.Wall);
            triangles += BuildWainscot(root.transform, "Wainscot_West", westOrigin, false,
                HalfZ * 2f, side, Vector3.right, materials.Wainscot);
            triangles += BuildWallReveals(root.transform, "Reveal_West", westOrigin, false,
                HalfZ * 2f, side, Vector3.right, materials.SteelDark);
            triangles += BuildGlassPanes(root.transform, "Glass_West", westOrigin, false, side, materials.Glass);
            triangles += BuildWindowFrames(root.transform, "Frame_West", westOrigin, false, side, materials.Steel);

            var eastOrigin = new Vector3(xEast, 0f, -HalfZ);
            triangles += BuildWallPanels(root.transform, "Wall_East", eastOrigin, false,
                HalfZ * 2f, 0f, WallHeight, side, materials.Wall);
            triangles += BuildWainscot(root.transform, "Wainscot_East", eastOrigin, false,
                HalfZ * 2f, side, Vector3.left, materials.Wainscot);
            triangles += BuildWallReveals(root.transform, "Reveal_East", eastOrigin, false,
                HalfZ * 2f, side, Vector3.left, materials.SteelDark);
            triangles += BuildGlassPanes(root.transform, "Glass_East", eastOrigin, false, side, materials.Glass);
            triangles += BuildWindowFrames(root.transform, "Frame_East", eastOrigin, false, side, materials.Steel);

            return triangles;
        }

        /// <summary>
        /// 用「断点网格」切分墙体：所有开洞边界作为断点，落在洞内的格子跳过，
        /// 其余格子生成独立箱体，因此门窗是真实开口，阳光可以进入。
        /// </summary>
        static float BuildWallPanels(Transform parent, string name, Vector3 origin, bool alongX,
            float length, float baseV, float topV, List<Opening> openings, Material material)
        {
            var root = new GameObject(name);
            root.transform.SetParent(parent, false);

            var us = new List<float> { 0f, length };
            var vs = new List<float> { baseV, topV };
            foreach (Opening o in openings)
            {
                if (o.V1 <= baseV + 1e-3f || o.V0 >= topV - 1e-3f) continue;
                us.Add(Mathf.Clamp(o.U0, 0f, length));
                us.Add(Mathf.Clamp(o.U1, 0f, length));
                vs.Add(Mathf.Clamp(o.V0, baseV, topV));
                vs.Add(Mathf.Clamp(o.V1, baseV, topV));
            }

            us.Sort();
            vs.Sort();
            const float epsilon = 1e-3f;

            float triangles = 0f;
            for (int i = 0; i < us.Count - 1; i++)
            {
                if (us[i + 1] - us[i] < epsilon) continue;
                for (int j = 0; j < vs.Count - 1; j++)
                {
                    if (vs[j + 1] - vs[j] < epsilon) continue;

                    float u0 = us[i], u1 = us[i + 1];
                    float v0 = vs[j], v1 = vs[j + 1];
                    float cu = (u0 + u1) * 0.5f;
                    float cv = (v0 + v1) * 0.5f;

                    bool insideOpening = openings.Any(o =>
                        cu > o.U0 - epsilon && cu < o.U1 + epsilon &&
                        cv > o.V0 - epsilon && cv < o.V1 + epsilon);
                    if (insideOpening) continue;

                    Vector3 size = alongX
                        ? new Vector3(u1 - u0, v1 - v0, WallThickness)
                        : new Vector3(WallThickness, v1 - v0, u1 - u0);
                    Vector3 center = alongX
                        ? origin + new Vector3(cu, cv, 0f)
                        : origin + new Vector3(0f, cv, cu);

                    CreateBox(root.transform, $"Panel_{i}_{j}", center, size, Quaternion.identity,
                        material, 0.8f);
                    triangles += 12f;
                }
            }

            return triangles;
        }

        /// <summary>墙裙：1.1 m 高的深色带，贴在墙体内侧，跳过地面标高的门洞。</summary>
        static float BuildWainscot(Transform parent, string name, Vector3 origin, bool alongX,
            float length, List<Opening> openings, Vector3 inward, Material material)
        {
            var root = new GameObject(name);
            root.transform.SetParent(parent, false);

            var doors = openings.Where(o => o.IsDoor && o.V0 < 0.01f).OrderBy(o => o.U0).ToList();
            float triangles = 0f;
            float cursor = 0f;
            const float thickness = 0.05f;

            void Emit(float u0, float u1)
            {
                if (u1 - u0 < 0.01f) return;
                Vector3 size = alongX
                    ? new Vector3(u1 - u0, WainscotHeight, thickness)
                    : new Vector3(thickness, WainscotHeight, u1 - u0);
                Vector3 center = (alongX
                    ? origin + new Vector3((u0 + u1) * 0.5f, WainscotHeight * 0.5f, 0f)
                    : origin + new Vector3(0f, WainscotHeight * 0.5f, (u0 + u1) * 0.5f))
                    + inward * (WallThickness * 0.5f + thickness * 0.5f - 0.002f);
                CreateBox(root.transform, "Wainscot", center, size, Quaternion.identity, material, 0.8f);
                triangles += 12f;
            }

            foreach (Opening door in doors)
            {
                if (door.U0 > cursor) Emit(cursor, door.U0);
                cursor = Mathf.Max(cursor, door.U1);
            }

            if (cursor < length) Emit(cursor, length);
            return triangles;
        }

        /// <summary>竖向板缝：每 3 m 一道 2 cm 深的凹缝，绕开洞口后分段生成。</summary>
        static float BuildWallReveals(Transform parent, string name, Vector3 origin, bool alongX,
            float length, List<Opening> openings, Vector3 inward, Material material)
        {
            var root = new GameObject(name);
            root.transform.SetParent(parent, false);

            float triangles = 0f;
            const float width = 0.05f;
            const float depth = 0.02f;

            for (float u = 1.5f; u < length - 0.2f; u += 3f)
            {
                var blocked = openings
                    .Where(o => u > o.U0 - 0.06f && u < o.U1 + 0.06f)
                    .OrderBy(o => o.V0)
                    .ToList();

                float v = 0f;
                var segments = new List<Vector2>();
                foreach (Opening o in blocked)
                {
                    if (o.V0 > v) segments.Add(new Vector2(v, o.V0));
                    v = Mathf.Max(v, o.V1);
                }

                if (v < WallHeight) segments.Add(new Vector2(v, WallHeight));

                foreach (Vector2 segment in segments)
                {
                    float height = segment.y - segment.x;
                    if (height < 0.05f) continue;
                    Vector3 size = alongX
                        ? new Vector3(width, height, depth)
                        : new Vector3(depth, height, width);
                    Vector3 center = (alongX
                        ? origin + new Vector3(u, (segment.x + segment.y) * 0.5f, 0f)
                        : origin + new Vector3(0f, (segment.x + segment.y) * 0.5f, u))
                        + inward * (WallThickness * 0.5f + depth * 0.5f - 0.004f);
                    CreateBox(root.transform, "Reveal", center, size, Quaternion.identity, material, 0.5f);
                    triangles += 12f;
                }
            }

            return triangles;
        }

        static float BuildGlassPanes(Transform parent, string name, Vector3 origin, bool alongX,
            List<Opening> openings, Material material)
        {
            var root = new GameObject(name);
            root.transform.SetParent(parent, false);

            float triangles = 0f;
            int index = 0;
            foreach (Opening o in openings)
            {
                if (o.IsDoor) continue;

                float cu = (o.U0 + o.U1) * 0.5f;
                float cv = (o.V0 + o.V1) * 0.5f;
                Vector3 size = alongX
                    ? new Vector3(o.U1 - o.U0, o.V1 - o.V0, 0.04f)
                    : new Vector3(0.04f, o.V1 - o.V0, o.U1 - o.U0);
                Vector3 center = alongX
                    ? origin + new Vector3(cu, cv, 0f)
                    : origin + new Vector3(0f, cv, cu);

                CreateBox(root.transform, $"Pane_{index++}", center, size, Quaternion.identity,
                    material, 0f, false, false);
                triangles += 12f;
            }

            return triangles;
        }

        /// <summary>窗框：竖梃 + 横档 + 内侧窗台，让洞口读起来是窗而不是洞。</summary>
        static float BuildWindowFrames(Transform parent, string name, Vector3 origin, bool alongX,
            List<Opening> openings, Material material)
        {
            var root = new GameObject(name);
            root.transform.SetParent(parent, false);

            float triangles = 0f;
            foreach (Opening o in openings)
            {
                if (o.IsDoor) continue;
                float width = o.U1 - o.U0;
                float height = o.V1 - o.V0;

                int bays = Mathf.Max(1, Mathf.RoundToInt(width / 2f));
                for (int i = 1; i < bays; i++)
                {
                    float u = o.U0 + width * i / bays;
                    Vector3 size = alongX
                        ? new Vector3(0.06f, height, WallThickness + 0.06f)
                        : new Vector3(WallThickness + 0.06f, height, 0.06f);
                    Vector3 center = alongX
                        ? origin + new Vector3(u, (o.V0 + o.V1) * 0.5f, 0f)
                        : origin + new Vector3(0f, (o.V0 + o.V1) * 0.5f, u);
                    CreateBox(root.transform, "Mullion", center, size, Quaternion.identity, material, 0.6f);
                    triangles += 12f;
                }

                Vector3 transomSize = alongX
                    ? new Vector3(width, 0.05f, WallThickness + 0.06f)
                    : new Vector3(WallThickness + 0.06f, 0.05f, width);
                Vector3 transomCenter = alongX
                    ? origin + new Vector3((o.U0 + o.U1) * 0.5f, (o.V0 + o.V1) * 0.5f, 0f)
                    : origin + new Vector3(0f, (o.V0 + o.V1) * 0.5f, (o.U0 + o.U1) * 0.5f);
                CreateBox(root.transform, "Transom", transomCenter, transomSize, Quaternion.identity,
                    material, 0.6f);
                triangles += 12f;

                Vector3 sillSize = alongX
                    ? new Vector3(width + 0.16f, 0.06f, 0.18f)
                    : new Vector3(0.18f, 0.06f, width + 0.16f);
                Vector3 sillCenter = alongX
                    ? origin + new Vector3((o.U0 + o.U1) * 0.5f, o.V0 - 0.02f, 0f)
                    : origin + new Vector3(0f, o.V0 - 0.02f, (o.U0 + o.U1) * 0.5f);
                CreateBox(root.transform, "Sill", sillCenter, sillSize, Quaternion.identity, material, 0.8f);
                triangles += 12f;
            }

            return triangles;
        }

        /// <summary>卷帘门门扇 + 门框 + 导轨。</summary>
        static float BuildRollerDoor(Transform parent, float zSouth, FactoryMaterials materials)
        {
            var root = new GameObject("RollerDoor");
            root.transform.SetParent(parent, false);

            CreateBox(root.transform, "DoorPanel", new Vector3(-5f, 2.3f, zSouth),
                new Vector3(5f, 4.6f, 0.12f), Quaternion.identity, materials.SteelDark, 0.6f);
            CreateBox(root.transform, "DoorRailL", new Vector3(-7.56f, 2.3f, zSouth),
                new Vector3(0.12f, 4.7f, 0.26f), Quaternion.identity, materials.Steel, 0.6f);
            CreateBox(root.transform, "DoorRailR", new Vector3(-2.44f, 2.3f, zSouth),
                new Vector3(0.12f, 4.7f, 0.26f), Quaternion.identity, materials.Steel, 0.6f);
            CreateBox(root.transform, "DoorHeader", new Vector3(-5f, 4.66f, zSouth),
                new Vector3(5.2f, 0.2f, 0.3f), Quaternion.identity, materials.Steel, 0.6f);

            // 门扇加强肋
            for (int i = 0; i < 6; i++)
            {
                float y = 0.5f + i * 0.72f;
                CreateBox(root.transform, "Rib", new Vector3(-5f, y, zSouth + 0.08f),
                    new Vector3(4.9f, 0.05f, 0.04f), Quaternion.identity, materials.Steel, 0.6f);
            }

            return 120f;
        }

        // ------------------------------------------------------------------ 屋面

        static float BuildRoof(Transform parent, FactoryMaterials materials)
        {
            var root = new GameObject("Roof");
            root.transform.SetParent(parent, false);

            // 三条通长天窗带：中间一条压在作业区上方，两侧各一条补光。
            float[][] openingsX =
            {
                new[] { -8f, -6.5f },
                new[] { -1.5f, 1.5f },
                new[] { 6.5f, 8f },
            };

            float cursor = -HalfX;
            foreach (float[] opening in openingsX)
            {
                if (opening[0] - cursor > 1e-3f)
                {
                    float width = opening[0] - cursor;
                    CreateBox(root.transform, "RoofSlab",
                        new Vector3(cursor + width * 0.5f, RoofBottom + RoofThickness * 0.5f, 0f),
                        new Vector3(width, RoofThickness, HalfZ * 2f), Quaternion.identity,
                        materials.Wall, 0.35f);
                }

                cursor = opening[1];
            }

            if (HalfX - cursor > 1e-3f)
            {
                float width = HalfX - cursor;
                CreateBox(root.transform, "RoofSlab",
                    new Vector3(cursor + width * 0.5f, RoofBottom + RoofThickness * 0.5f, 0f),
                    new Vector3(width, RoofThickness, HalfZ * 2f), Quaternion.identity,
                    materials.Wall, 0.35f);
            }

            foreach (float[] opening in openingsX)
            {
                float width = opening[1] - opening[0];
                float centerX = (opening[0] + opening[1]) * 0.5f;
                CreateBox(root.transform, "SkylightGlass",
                    new Vector3(centerX, RoofBottom + 0.02f, 0f),
                    new Vector3(width, 0.04f, HalfZ * 2f - 0.3f), Quaternion.identity,
                    materials.Glass, 0f, false, false);

                foreach (float x in new[] { opening[0], opening[1] })
                {
                    CreateBox(root.transform, "SkylightFrame",
                        new Vector3(x, RoofBottom + 0.12f, 0f),
                        new Vector3(0.14f, 0.24f, HalfZ * 2f), Quaternion.identity, materials.Steel, 0.4f);
                }

                // 天窗横撑
                for (float z = -HalfZ + 2f; z < HalfZ - 1f; z += 3f)
                {
                    CreateBox(root.transform, "SkylightMullion",
                        new Vector3(centerX, RoofBottom + 0.1f, z),
                        new Vector3(width, 0.14f, 0.08f), Quaternion.identity, materials.Steel, 0.4f);
                }
            }

            // 女儿墙
            foreach (float z in new[] { -HalfZ + 0.125f, HalfZ - 0.125f })
            {
                CreateBox(root.transform, "Parapet",
                    new Vector3(0f, RoofBottom + RoofThickness + 0.3f, z),
                    new Vector3(HalfX * 2f, 0.6f, 0.25f), Quaternion.identity, materials.Wall, 0.5f);
            }

            foreach (float x in new[] { -HalfX + 0.125f, HalfX - 0.125f })
            {
                CreateBox(root.transform, "Parapet",
                    new Vector3(x, RoofBottom + RoofThickness + 0.3f, 0f),
                    new Vector3(0.25f, 0.6f, HalfZ * 2f), Quaternion.identity, materials.Wall, 0.5f);
            }

            return 260f;
        }

        // ------------------------------------------------------------------ 钢结构

        static float BuildSteel(Transform parent, FactoryMaterials materials)
        {
            var root = new GameObject("SteelStructure");
            root.transform.SetParent(parent, false);

            foreach (float x in FrameX)
            {
                foreach (float z in new[] { -FrameZ, FrameZ })
                {
                    CreateBox(root.transform, "Column", new Vector3(x, WallHeight * 0.5f, z),
                        new Vector3(0.36f, WallHeight, 0.36f), Quaternion.identity, materials.Steel, 0.5f);
                    // 柱脚底板与加劲肋
                    CreateBox(root.transform, "BasePlate", new Vector3(x, 0.012f, z),
                        new Vector3(0.5f, 0.024f, 0.5f), Quaternion.identity, materials.SteelDark, 0.8f);
                    CreateBox(root.transform, "Gusset", new Vector3(x, 0.18f, z),
                        new Vector3(0.42f, 0.3f, 0.42f), Quaternion.identity, materials.Steel, 0.6f);
                }
            }

            foreach (float z in new[] { -FrameZ, FrameZ })
            {
                CreateBox(root.transform, "RoofBeamX", new Vector3(0f, WallHeight - 0.17f, z),
                    new Vector3(HalfX * 2f - WallThickness, 0.34f, 0.22f), Quaternion.identity,
                    materials.Steel, 0.4f);
            }

            // 中间跨的纵梁避开顶部中央天窗带，保证作业区上方仍有连续采光。
            foreach (float x in new[] { -11.55f, -6f, 6f, 11.55f })
            {
                CreateBox(root.transform, "RoofBeamZ", new Vector3(x, WallHeight - 0.17f, 0f),
                    new Vector3(0.22f, 0.34f, HalfZ * 2f - WallThickness), Quaternion.identity,
                    materials.Steel, 0.4f);
            }

            return 520f;
        }

        // ------------------------------------------------------------------ 吊顶管线

        static float BuildCeilingServices(Transform parent, FactoryMaterials materials)
        {
            var root = new GameObject("CeilingServices");
            root.transform.SetParent(parent, false);

            float length = HalfZ * 2f - WallThickness;
            var alongZ = Quaternion.Euler(90f, 0f, 0f);
            var alongX = Quaternion.Euler(0f, 0f, 90f);

            // 吊顶管线同样参与 GI：室内主要靠烘焙间接光，未参与烘焙的顶面会发黑。
            CreateCylinder(root.transform, "SprinklerMain", new Vector3(-2f, 6.74f, 0f),
                0.05f, length, alongZ, materials.Steel, 0.4f, true, true, 10);

            foreach (float z in new[] { -6f, -2f, 2f, 6f })
            {
                CreateCylinder(root.transform, "SprinklerBranch", new Vector3(0f, 6.66f, z),
                    0.032f, HalfX * 2f - WallThickness, alongX, materials.Steel, 0.4f, true, true, 8);

                for (float x = -10f; x <= 10f; x += 3.4f)
                {
                    CreateCylinder(root.transform, "SprinklerDrop", new Vector3(x, 6.6f, z),
                        0.014f, 0.1f, Quaternion.identity, materials.SteelDark, 0.3f, true, true, 6);
                    CreateCylinder(root.transform, "SprinklerHead", new Vector3(x, 6.54f, z),
                        0.045f, 0.02f, Quaternion.identity, materials.Steel, 0.3f, true, true, 8);
                }
            }

            // 电缆桥架
            CreateBox(root.transform, "TrayBottom", new Vector3(2.2f, 6.68f, 0f),
                new Vector3(0.38f, 0.02f, length), Quaternion.identity, materials.Steel, 0.4f, true, true);
            foreach (float side in new[] { -0.18f, 0.18f })
            {
                CreateBox(root.transform, "TraySide", new Vector3(2.2f + side, 6.76f, 0f),
                    new Vector3(0.02f, 0.14f, length), Quaternion.identity, materials.Steel, 0.4f, true, true);
            }

            for (float z = -7.5f; z <= 7.6f; z += 2.5f)
            {
                CreateBox(root.transform, "TrayHanger", new Vector3(2.2f, 6.95f, z),
                    new Vector3(0.04f, 0.4f, 0.04f), Quaternion.identity, materials.SteelDark, 0.3f, true, true);
            }

            // 风管 + 吊架 + 散流器
            CreateBox(root.transform, "Duct", new Vector3(7.6f, 6.42f, 0f),
                new Vector3(0.74f, 0.46f, length - 1.2f), Quaternion.identity, materials.Steel, 0.45f, true, true);
            for (float z = -7f; z <= 7f; z += 3.5f)
            {
                CreateBox(root.transform, "DuctHanger", new Vector3(7.6f, 6.88f, z),
                    new Vector3(0.06f, 0.42f, 0.06f), Quaternion.identity, materials.SteelDark, 0.3f, true, true);
            }

            foreach (float z in new[] { -5f, -1f, 3f, 7f })
            {
                CreateBox(root.transform, "Diffuser", new Vector3(7.6f, 6.16f, z),
                    new Vector3(0.56f, 0.06f, 0.56f), Quaternion.identity, materials.Steel, 0.4f, true, true);
            }

            return 600f;
        }

        // ------------------------------------------------------------------ 灯具

        static float BuildLamps(Transform parent, FactoryMaterials materials)
        {
            var root = new GameObject("HighBayLights");
            root.transform.SetParent(parent, false);

            for (int i = 0; i < LampXZ.Length; i++)
            {
                Vector2 xz = LampXZ[i];
                var lamp = new GameObject($"HighBay_{i + 1}");
                lamp.transform.SetParent(root.transform, false);

                // 外侧两列只做烘焙光（省实时阴影预算），中间六盏保持 Mixed 照亮动态机械臂。
                bool baked = Mathf.Abs(xz.x) > 8.5f;

                CreateBox(lamp.transform, "Housing", new Vector3(xz.x, LampHousingY, xz.y),
                    new Vector3(0.72f, 0.22f, 0.72f), Quaternion.identity, materials.SteelDark, 0.8f, false);
                CreateBox(lamp.transform, "Diffuser", new Vector3(xz.x, LampHousingY - 0.13f, xz.y),
                    new Vector3(0.62f, 0.04f, 0.62f), Quaternion.identity, materials.LampEmissive, 1.5f, false);
                CreateBox(lamp.transform, "Rod", new Vector3(xz.x, LampHousingY + 0.42f, xz.y),
                    new Vector3(0.05f, 0.62f, 0.05f), Quaternion.identity, materials.Steel, 0.3f, false);

                var lightGo = new GameObject("Spot");
                lightGo.transform.SetParent(lamp.transform, false);
                lightGo.transform.position = new Vector3(xz.x, LampLightY, xz.y);
                lightGo.transform.rotation = Quaternion.Euler(90f, 0f, 0f);

                var light = lightGo.AddComponent<Light>();
                light.type = LightType.Spot;
                light.color = new Color(1f, 0.945f, 0.86f);
                light.intensity = LampIntensity;
                light.range = LampRange;
                light.spotAngle = 118f;
                light.innerSpotAngle = 32f;
                light.shadows = baked ? LightShadows.None : LightShadows.Soft;
                light.lightmapBakeType = baked ? LightmapBakeType.Baked : LightmapBakeType.Mixed;
                light.renderMode = LightRenderMode.ForcePixel;
                light.bounceIntensity = 1f;
            }

            return 200f;
        }

        // ------------------------------------------------------------------ 机器人作业区

        static float BuildRobotCell(Transform parent, FactoryMaterials materials)
        {
            var root = new GameObject("RobotCell");
            root.transform.SetParent(parent, false);

            float triangles = 0f;

            // 设备基础墩 + 地脚螺栓
            foreach (var robot in new[]
                     {
                         (x: 0f, bolt: 0.17f),
                         (x: 2.4f, bolt: 0.30f),
                     })
            {
                CreateBox(root.transform, "Plinth", new Vector3(robot.x, 0.01f, 0f),
                    new Vector3(1.25f, 0.02f, 1.25f), Quaternion.identity, materials.Plinth, 1.6f);
                triangles += 12f;

                foreach (float dx in new[] { -robot.bolt, robot.bolt })
                {
                    foreach (float dz in new[] { -robot.bolt, robot.bolt })
                    {
                        CreateCylinder(root.transform, "AnchorBolt", new Vector3(robot.x + dx, 0.035f, dz),
                            0.019f, 0.07f, Quaternion.identity, materials.SteelDark, 0.6f, true, true, 8);
                        triangles += 40f;
                    }
                }
            }

            // 围栏：南 / 北 / 西 / 东 四面，东面留一扇滑门
            var southA = new Vector3(CellMinX, 0f, CellMinZ);
            var southB = new Vector3(CellMaxX, 0f, CellMinZ);
            var northA = new Vector3(CellMinX, 0f, CellMaxZ);
            var northB = new Vector3(CellMaxX, 0f, CellMaxZ);
            var westA = new Vector3(CellMinX, 0f, CellMinZ);
            var westB = new Vector3(CellMinX, 0f, CellMaxZ);
            var eastA = new Vector3(CellMaxX, 0f, CellMinZ);
            var eastB = new Vector3(CellMaxX, 0f, CellMaxZ);

            triangles += BuildFenceSide(root.transform, "Fence_South", southA, southB, false, materials);
            triangles += BuildFenceSide(root.transform, "Fence_North", northA, northB, false, materials);
            triangles += BuildFenceSide(root.transform, "Fence_West", westA, westB, false, materials);
            triangles += BuildFenceSide(root.transform, "Fence_East", eastA, eastB, true, materials);

            // 安全光幕立柱（门两侧）
            foreach (float z in new[] { CellMinZ + 1.2f, CellMaxZ - 1.2f })
            {
                CreateBox(root.transform, "LightCurtainPost", new Vector3(CellMaxX + 0.18f, 1.1f, z),
                    new Vector3(0.1f, 2.2f, 0.1f), Quaternion.identity, materials.SteelDark, 0.8f);
                CreateBox(root.transform, "LightCurtainStrip", new Vector3(CellMaxX + 0.13f, 1.1f, z),
                    new Vector3(0.02f, 1.7f, 0.06f), Quaternion.identity, materials.Beacon, 0.8f, false);
                triangles += 24f;
            }

            // 地面线槽 + 接线盒（从配电柜引到作业区）
            CreateBox(root.transform, "FloorDuct", new Vector3(3.2f, 0.03f, 4.6f),
                new Vector3(0.22f, 0.06f, 7.6f), Quaternion.identity, materials.Steel, 0.8f);
            CreateBox(root.transform, "JunctionBox", new Vector3(3.9f, 0.15f, 2.2f),
                new Vector3(0.3f, 0.3f, 0.2f), Quaternion.identity, materials.Cabinet, 1.2f);

            // 线槽分支到两台机械臂（明装地面线槽，比裸电缆更像产线）
            foreach (float x in new[] { 0f, 2.4f })
            {
                float endX = x + 0.24f;
                float midX = (3.2f + endX) * 0.5f;
                CreateBox(root.transform, "BranchDuct", new Vector3(midX, 0.02f, 0.95f),
                    new Vector3(Mathf.Abs(3.2f - endX) + 0.1f, 0.04f, 0.13f), Quaternion.identity,
                    materials.Steel, 0.6f);
                CreateBox(root.transform, "BranchDuctRiser", new Vector3(endX, 0.02f, 0.72f),
                    new Vector3(0.13f, 0.04f, 0.5f), Quaternion.identity, materials.Steel, 0.6f);
                CreateCylinder(root.transform, "CableGland", new Vector3(endX, 0.07f, 0.5f),
                    0.04f, 0.09f, Quaternion.identity, materials.SteelDark, 0.6f, true, true, 8);
            }

            // 围栏安全设施：安全标识牌、三色状态灯、示教器挂盒、安全扫描仪
            var signRoot = new GameObject("CellSignage");
            signRoot.transform.SetParent(root.transform, false);

            CreateBox(signRoot.transform, "SignPlate", new Vector3(1.3f, 1.45f, CellMaxZ - 0.05f),
                new Vector3(0.62f, 0.42f, 0.02f), Quaternion.identity, materials.Safety, 1.4f, false);
            CreateBox(signRoot.transform, "SignBarTop", new Vector3(1.3f, 1.62f, CellMaxZ - 0.065f),
                new Vector3(0.56f, 0.06f, 0.01f), Quaternion.identity, materials.SteelDark, 1.4f, false);
            CreateBox(signRoot.transform, "SignBarBottom", new Vector3(1.3f, 1.28f, CellMaxZ - 0.065f),
                new Vector3(0.56f, 0.06f, 0.01f), Quaternion.identity, materials.SteelDark, 1.4f, false);

            // 三色灯柱（红/黄/绿），黄色那节用自发光材质
            var tower = new Vector3(CellMaxX, 0f, CellMaxZ);
            CreateCylinder(signRoot.transform, "TowerPole", tower + Vector3.up * 1.15f,
                0.03f, 2.3f, Quaternion.identity, materials.SteelDark, 0.8f);
            CreateCylinder(signRoot.transform, "TowerRed", tower + Vector3.up * 2.28f,
                0.07f, 0.12f, Quaternion.identity, materials.SteelDark, 0.8f, false, true, 10);
            CreateCylinder(signRoot.transform, "TowerAmber", tower + Vector3.up * 2.42f,
                0.07f, 0.12f, Quaternion.identity, materials.Beacon, 1.2f, false, true, 10);
            CreateCylinder(signRoot.transform, "TowerGreen", tower + Vector3.up * 2.56f,
                0.07f, 0.12f, Quaternion.identity, materials.Steel, 0.8f, false, true, 10);

            CreateBox(signRoot.transform, "PendantHolder", new Vector3(-1.5f, 1.2f, CellMaxZ - 0.08f),
                new Vector3(0.3f, 0.24f, 0.14f), Quaternion.identity, materials.Cabinet, 1.2f);
            CreateBox(signRoot.transform, "PendantCable", new Vector3(-1.5f, 1.45f, CellMaxZ - 0.08f),
                new Vector3(0.05f, 0.5f, 0.05f), Quaternion.Euler(18f, 0f, 0f), materials.SteelDark, 0.8f);

            CreateBox(signRoot.transform, "SafetyScanner", new Vector3(CellMaxX + 0.4f, 0.16f, 0f),
                new Vector3(0.18f, 0.32f, 0.2f), Quaternion.identity, materials.SteelDark, 1.2f);
            CreateBox(signRoot.transform, "ScannerWindow", new Vector3(CellMaxX + 0.4f, 0.2f, 0f),
                new Vector3(0.02f, 0.18f, 0.16f), Quaternion.identity, materials.Glass, 0f, false, false);

            return triangles + 400f;
        }

        static float BuildFenceSide(Transform parent, string name, Vector3 from, Vector3 to,
            bool withGate, FactoryMaterials materials)
        {
            var root = new GameObject(name);
            root.transform.SetParent(parent, false);

            float length = Vector3.Distance(from, to);
            Vector3 dir = (to - from) / length;
            int bays = Mathf.Max(1, Mathf.RoundToInt(length / 1.9f));
            float bay = length / bays;
            Quaternion rotation = Quaternion.LookRotation(Vector3.Cross(dir, Vector3.up), Vector3.up);

            float triangles = 0f;
            for (int i = 0; i < bays; i++)
            {
                Vector3 a = from + dir * (bay * i);
                Vector3 b = from + dir * (bay * (i + 1));
                Vector3 mid = (a + b) * 0.5f;

                // 立柱：只在起始点与每跨终点各放一根，避免同位置重复几何产生 z-fighting。
                var postPositions = i == 0
                    ? new[] { a, b }
                    : new[] { b };
                foreach (Vector3 p in postPositions)
                {
                    CreateBox(root.transform, "Post", new Vector3(p.x, FenceHeight * 0.5f, p.z),
                        new Vector3(0.07f, FenceHeight, 0.07f), Quaternion.identity, materials.Steel, 0.8f);
                    CreateBox(root.transform, "PostBase", new Vector3(p.x, 0.01f, p.z),
                        new Vector3(0.22f, 0.02f, 0.22f), Quaternion.identity, materials.SteelDark, 0.8f);
                    triangles += 24f;
                }

                bool isGate = withGate && i == bays / 2;
                Material frameMaterial = isGate ? materials.Safety : materials.Steel;

                // 上下横梁
                foreach (float y in new[] { 0.06f, FenceHeight - 0.06f })
                {
                    CreateBox(root.transform, "Rail", new Vector3(mid.x, y, mid.z),
                        new Vector3(bay - 0.07f, 0.05f, 0.05f), rotation, frameMaterial, 0.8f);
                    triangles += 12f;
                }

                if (isGate)
                {
                    // 滑门：黄色门框（四条边框，不能是实心板）+ 网片 + 把手
                    float innerWidth = bay - 0.16f;
                    float innerHeight = 1.86f;
                    foreach (float x in new[] { -innerWidth * 0.5f, innerWidth * 0.5f })
                    {
                        Vector3 offset = dir * x;
                        CreateBox(root.transform, "GateStile",
                            new Vector3(mid.x + offset.x, 1.0f, mid.z + offset.z),
                            new Vector3(0.05f, innerHeight, 0.05f), rotation, frameMaterial, 0.8f);
                    }

                    foreach (float y in new[] { 1.0f - innerHeight * 0.5f, 1.0f + innerHeight * 0.5f })
                    {
                        CreateBox(root.transform, "GateRail", new Vector3(mid.x, y, mid.z),
                            new Vector3(innerWidth, 0.05f, 0.05f), rotation, frameMaterial, 0.8f);
                    }

                    CreateWirePanel(root.transform, "GateMesh", new Vector3(mid.x, 1.0f, mid.z),
                        innerWidth - 0.06f, innerHeight - 0.06f, rotation, materials.Steel);
                    CreateBox(root.transform, "GateHandle",
                        new Vector3(mid.x + dir.x * innerWidth * 0.34f, 1.05f, mid.z + dir.z * innerWidth * 0.34f)
                        + rotation * Vector3.forward * 0.06f,
                        new Vector3(0.04f, 0.22f, 0.04f), rotation, materials.SteelDark, 0.8f, false);
                    triangles += 80f;
                }
                else
                {
                    CreateWirePanel(root.transform, "Mesh", new Vector3(mid.x, FenceHeight * 0.5f, mid.z),
                        bay - 0.07f, FenceHeight - 0.16f, rotation, materials.Steel);
                }

                triangles += 120f;
            }

            return triangles;
        }

        // ------------------------------------------------------------------ 生产辅助设施

        static float BuildProps(Transform parent, FactoryMaterials materials)
        {
            var root = new GameObject("Props");
            root.transform.SetParent(parent, false);

            float triangles = 0f;

            // 配电柜（北墙）
            foreach (float x in new[] { -9.6f, -8.5f, -7.4f })
            {
                CreateBox(root.transform, "Cabinet", new Vector3(x, 0.95f, HalfZ - WallThickness - 0.28f),
                    new Vector3(0.9f, 1.9f, 0.5f), Quaternion.identity, materials.Cabinet, 1.2f);
                triangles += 12f;
            }

            CreateBox(root.transform, "Beacon", new Vector3(-7.4f, 2.0f, HalfZ - WallThickness - 0.28f),
                new Vector3(0.14f, 0.18f, 0.14f), Quaternion.identity, materials.Beacon, 1.5f, false);

            // 托盘货架：3 层，沿西墙
            float rackX = -11.05f;
            float rackZ0 = -2.0f;
            float rackZ1 = 4.0f;
            float rackHeight = 3.4f;
            foreach (float z in new[] { rackZ0, (rackZ0 + rackZ1) * 0.5f, rackZ1 })
            {
                foreach (float dx in new[] { -0.5f, 0.5f })
                {
                    CreateBox(root.transform, "RackUpright", new Vector3(rackX + dx, rackHeight * 0.5f, z),
                        new Vector3(0.08f, rackHeight, 0.08f), Quaternion.identity, materials.Rack, 0.8f);
                    triangles += 12f;
                }
            }

            foreach (float y in new[] { 0.15f, 1.65f, 3.1f })
            {
                foreach (float dx in new[] { -0.5f, 0.5f })
                {
                    CreateBox(root.transform, "RackBeam", new Vector3(rackX + dx, y, (rackZ0 + rackZ1) * 0.5f),
                        new Vector3(0.1f, 0.12f, rackZ1 - rackZ0), Quaternion.identity, materials.Rack, 0.8f);
                    triangles += 12f;
                }

                CreateBox(root.transform, "RackDeck", new Vector3(rackX, y + 0.08f, (rackZ0 + rackZ1) * 0.5f),
                    new Vector3(1.02f, 0.03f, rackZ1 - rackZ0 - 0.1f), Quaternion.identity, materials.Wood, 0.8f);
                triangles += 12f;
            }

            // 托盘 + 纸箱
            var loadPositions = new[]
            {
                new Vector3(rackX, 0.25f, -1.3f), new Vector3(rackX, 0.25f, 1.0f),
                new Vector3(rackX, 0.25f, 3.0f), new Vector3(rackX, 1.75f, -0.2f),
                new Vector3(rackX, 1.75f, 2.2f), new Vector3(rackX, 3.2f, 0.8f),
            };
            foreach (Vector3 p in loadPositions)
            {
                CreateBox(root.transform, "Pallet", new Vector3(p.x, p.y, p.z),
                    new Vector3(1.0f, 0.14f, 1.1f), Quaternion.identity, materials.Wood, 0.9f);
                CreateBox(root.transform, "Carton", new Vector3(p.x, p.y + 0.45f, p.z),
                    new Vector3(0.86f, 0.72f, 0.9f), Quaternion.Euler(0f, 3f, 0f), materials.Wood, 1.0f);
                triangles += 24f;
            }

            // 工作台（东墙）
            float benchX = 11.15f;
            CreateBox(root.transform, "BenchTop", new Vector3(benchX, 0.92f, -0.3f),
                new Vector3(0.85f, 0.06f, 2.4f), Quaternion.identity, materials.Wood, 1.2f);
            foreach (float z in new[] { -1.35f, 0.75f })
            {
                foreach (float dx in new[] { -0.3f, 0.3f })
                {
                    CreateBox(root.transform, "BenchLeg", new Vector3(benchX + dx, 0.45f, z),
                        new Vector3(0.06f, 0.9f, 0.06f), Quaternion.identity, materials.Steel, 0.9f);
                    triangles += 12f;
                }
            }

            CreateBox(root.transform, "ToolBoard", new Vector3(benchX + 0.38f, 1.55f, -0.3f),
                new Vector3(0.05f, 0.9f, 2.2f), Quaternion.identity, materials.Wood, 1.2f);
            CreateBox(root.transform, "Vise", new Vector3(benchX - 0.12f, 1.05f, -1.0f),
                new Vector3(0.24f, 0.2f, 0.3f), Quaternion.identity, materials.SteelDark, 1.4f);
            triangles += 24f;

            // 油桶
            foreach (var drum in new[]
                     {
                         (position: new Vector3(-9.3f, 0.44f, -6.4f), material: materials.Rack),
                         (position: new Vector3(-8.4f, 0.44f, -7.0f), material: materials.SteelDark),
                     })
            {
                CreateCylinder(root.transform, "Drum", drum.position, 0.29f, 0.88f,
                    Quaternion.identity, drum.material, 1.4f, true, true, 16);
                CreateCylinder(root.transform, "DrumRim", drum.position + Vector3.up * 0.44f, 0.3f, 0.05f,
                    Quaternion.identity, materials.Steel, 1.4f, true, true, 16);
                triangles += 200f;
            }

            // 工具车
            var cartCenter = new Vector3(8.9f, 0.5f, -3.2f);
            CreateBox(root.transform, "CartBody", cartCenter, new Vector3(0.8f, 0.95f, 0.52f),
                Quaternion.identity, materials.Cabinet, 1.2f);
            foreach (float y in new[] { 0.28f, 0.52f, 0.76f })
            {
                CreateBox(root.transform, "CartDrawer", new Vector3(cartCenter.x, y, cartCenter.z - 0.27f),
                    new Vector3(0.72f, 0.02f, 0.02f), Quaternion.identity, materials.SteelDark, 1.2f);
            }

            foreach (float dx in new[] { -0.3f, 0.3f })
            {
                foreach (float dz in new[] { -0.2f, 0.2f })
                {
                    CreateCylinder(root.transform, "CartWheel", cartCenter + new Vector3(dx, -0.46f, dz),
                        0.05f, 0.06f, Quaternion.Euler(0f, 0f, 90f), materials.SteelDark, 1.0f, true, true, 8);
                }
            }

            triangles += 160f;

            // 木箱堆垛
            CreateBox(root.transform, "CrateA", new Vector3(-9.2f, 0.5f, -3.2f),
                new Vector3(1.2f, 1f, 1.1f), Quaternion.Euler(0f, 12f, 0f), materials.Wood, 1.2f);
            CreateBox(root.transform, "CrateB", new Vector3(-9.3f, 0.4f, -4.6f),
                new Vector3(1f, 0.8f, 0.95f), Quaternion.Euler(0f, -8f, 0f), materials.Wood, 1.2f);
            CreateBox(root.transform, "CrateC", new Vector3(-7.7f, 0.35f, -3.4f),
                new Vector3(0.9f, 0.7f, 0.9f), Quaternion.Euler(0f, 24f, 0f), materials.Wood, 1.2f);
            CreateBox(root.transform, "CrateTop", new Vector3(-9.15f, 1.28f, -3.15f),
                new Vector3(0.9f, 0.56f, 0.85f), Quaternion.Euler(0f, -15f, 0f), materials.Wood, 1.2f);

            return triangles + 120f;
        }

        // ------------------------------------------------------------------ 细节与附属灯具

        static float BuildDetails(Transform parent, FactoryMaterials materials)
        {
            var root = new GameObject("Details");
            root.transform.SetParent(parent, false);

            float triangles = 0f;

            // 人行门（南墙 x 1.6..2.7）+ 门框 + 把手 + 出口指示灯
            const float doorX = 2.15f;
            const float zSouth = -HalfZ + WallThickness * 0.5f;
            CreateBox(root.transform, "PedestrianDoor", new Vector3(doorX, 1.05f, zSouth),
                new Vector3(1.02f, 2.06f, 0.08f), Quaternion.identity, materials.Cabinet, 1.0f);
            CreateBox(root.transform, "DoorFrameTop", new Vector3(doorX, 2.12f, zSouth),
                new Vector3(1.24f, 0.08f, 0.24f), Quaternion.identity, materials.Steel, 0.8f);
            CreateBox(root.transform, "DoorFrameL", new Vector3(doorX - 0.57f, 1.06f, zSouth),
                new Vector3(0.08f, 2.12f, 0.24f), Quaternion.identity, materials.Steel, 0.8f);
            CreateBox(root.transform, "DoorFrameR", new Vector3(doorX + 0.57f, 1.06f, zSouth),
                new Vector3(0.08f, 2.12f, 0.24f), Quaternion.identity, materials.Steel, 0.8f);
            CreateBox(root.transform, "DoorHandle", new Vector3(doorX - 0.36f, 1.02f, zSouth + 0.08f),
                new Vector3(0.06f, 0.16f, 0.06f), Quaternion.identity, materials.SteelDark, 0.8f);
            CreateBox(root.transform, "DoorVision", new Vector3(doorX, 1.55f, zSouth + 0.05f),
                new Vector3(0.4f, 0.5f, 0.02f), Quaternion.identity, materials.Glass, 0f, false, false);

            CreateBox(root.transform, "ExitSign", new Vector3(doorX, 2.35f, zSouth + 0.19f),
                new Vector3(0.46f, 0.18f, 0.08f), Quaternion.identity, materials.ExitSign, 1.5f, false);
            triangles += 84f;

            // 北墙洗墙灯（纯烘焙，不占实时光预算）
            foreach (float x in new[] { -3.5f, 4.0f })
            {
                CreateBox(root.transform, "WallPackBody", new Vector3(x, 5.65f, HalfZ - WallThickness - 0.1f),
                    new Vector3(0.42f, 0.16f, 0.2f), Quaternion.identity, materials.SteelDark, 1.2f, false);
                CreateBox(root.transform, "WallPackGlass", new Vector3(x, 5.57f, HalfZ - WallThickness - 0.1f),
                    new Vector3(0.36f, 0.03f, 0.16f), Quaternion.identity, materials.LampEmissive, 1.6f, false);

                var lightGo = new GameObject("WallWash");
                lightGo.transform.SetParent(root.transform, false);
                lightGo.transform.position = new Vector3(x, 5.55f, HalfZ - WallThickness - 0.12f);
                lightGo.transform.rotation = Quaternion.Euler(52f, 180f, 0f);

                var light = lightGo.AddComponent<Light>();
                light.type = LightType.Spot;
                light.color = new Color(1f, 0.93f, 0.82f);
                light.intensity = 26f;
                light.range = 9f;
                light.spotAngle = 110f;
                light.innerSpotAngle = 55f;
                light.shadows = LightShadows.None;
                light.lightmapBakeType = LightmapBakeType.Baked;
                light.renderMode = LightRenderMode.ForcePixel;
                light.bounceIntensity = 1f;
            }

            // 工作台上方线型灯（纯烘焙）
            CreateBox(root.transform, "BenchLightBody", new Vector3(11.0f, 2.45f, -0.3f),
                new Vector3(0.16f, 0.08f, 2.0f), Quaternion.identity, materials.SteelDark, 1.2f, false);
            CreateBox(root.transform, "BenchLightGlass", new Vector3(11.0f, 2.4f, -0.3f),
                new Vector3(0.12f, 0.03f, 1.9f), Quaternion.identity, materials.LampEmissive, 1.6f, false);

            var benchGo = new GameObject("BenchLight");
            benchGo.transform.SetParent(root.transform, false);
            benchGo.transform.position = new Vector3(11.0f, 2.36f, -0.3f);
            benchGo.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            var benchLight = benchGo.AddComponent<Light>();
            benchLight.type = LightType.Spot;
            benchLight.color = new Color(1f, 0.95f, 0.88f);
            benchLight.intensity = 18f;
            benchLight.range = 4.5f;
            benchLight.spotAngle = 100f;
            benchLight.innerSpotAngle = 40f;
            benchLight.shadows = LightShadows.None;
            benchLight.lightmapBakeType = LightmapBakeType.Baked;
            benchLight.renderMode = LightRenderMode.ForcePixel;
            benchLight.bounceIntensity = 1f;

            // 墙面竖向线管，从配电柜引到地面
            foreach (float x in new[] { -8.5f, -6.0f })
            {
                CreateCylinder(root.transform, "Conduit", new Vector3(x, 1.6f, HalfZ - WallThickness - 0.06f),
                    0.035f, 3.2f, Quaternion.identity, materials.Steel, 0.8f, true, true, 8);
            }

            // 北墙附属设施：消防软管卷盘、安全告示、配电箱（围栏后方可见）
            CreateBox(root.transform, "HoseReelCase", new Vector3(5.2f, 1.85f, HalfZ - WallThickness - 0.14f),
                new Vector3(0.78f, 0.78f, 0.26f), Quaternion.identity, materials.SteelDark, 1.2f);
            CreateCylinder(root.transform, "HoseDrum", new Vector3(5.2f, 1.85f, HalfZ - WallThickness - 0.3f),
                0.3f, 0.2f, Quaternion.Euler(90f, 0f, 0f), materials.Cabinet, 1.2f, true, true, 14);
            CreateBox(root.transform, "SafetyPoster", new Vector3(0.7f, 2.35f, HalfZ - WallThickness - 0.04f),
                new Vector3(0.94f, 0.66f, 0.04f), Quaternion.identity, materials.Safety, 1.4f);
            CreateBox(root.transform, "BreakerBox", new Vector3(-1.4f, 2.25f, HalfZ - WallThickness - 0.1f),
                new Vector3(0.56f, 0.76f, 0.2f), Quaternion.identity, materials.Cabinet, 1.2f);

            // 东西墙洗墙灯（纯烘焙，平衡侧墙亮度）
            foreach (var washer in new[]
                     {
                         (position: new Vector3(HalfX - WallThickness - 0.12f, 5.4f, -2.5f), yaw: 270f),
                         (position: new Vector3(HalfX - WallThickness - 0.12f, 5.4f, 2.2f), yaw: 270f),
                         (position: new Vector3(-HalfX + WallThickness + 0.12f, 5.4f, -2.5f), yaw: 90f),
                         (position: new Vector3(-HalfX + WallThickness + 0.12f, 5.4f, 2.2f), yaw: 90f),
                     })
            {
                CreateBox(root.transform, "WallPackBody", washer.position,
                    new Vector3(0.2f, 0.16f, 0.42f), Quaternion.identity, materials.SteelDark, 1.2f, false);
                CreateBox(root.transform, "WallPackGlass", washer.position + Vector3.up * -0.08f,
                    new Vector3(0.16f, 0.03f, 0.36f), Quaternion.identity, materials.LampEmissive, 1.6f, false);

                var lightGo = new GameObject("WallWash");
                lightGo.transform.SetParent(root.transform, false);
                lightGo.transform.position = washer.position + Vector3.up * -0.1f;
                lightGo.transform.rotation = Quaternion.Euler(52f, washer.yaw, 0f);

                var light = lightGo.AddComponent<Light>();
                light.type = LightType.Spot;
                light.color = new Color(1f, 0.93f, 0.82f);
                light.intensity = 24f;
                light.range = 9f;
                light.spotAngle = 110f;
                light.innerSpotAngle = 55f;
                light.shadows = LightShadows.None;
                light.lightmapBakeType = LightmapBakeType.Baked;
                light.renderMode = LightRenderMode.ForcePixel;
                light.bounceIntensity = 1f;
            }

            return triangles + 200f;
        }
    }
}
