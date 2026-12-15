using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace RoboSim.EditorTools
{
    /// <summary>
    /// 厂房资产构建：材质、程序化贴图、网格。与 <see cref="FactoryBuilder"/> 同属一个分部类。
    ///
    /// 贴花策略说明：地面/墙面的污渍、切缝、标线、裂纹全部**画进贴图**而不是用
    /// URP Decal Projector。原因是 URP 屏幕空间贴花绘制在已着色画面之上、不参与光照与
    /// 烘焙，阳光光斑穿过时贴花会明显“浮”在表面；而本场景是烘焙为主、表面全为平面，
    /// 把贴花烘焙进贴图既能正确受光、又没有 z-fighting 与额外 draw call。
    /// </summary>
    public static partial class FactoryBuilder
    {
        sealed class FactoryMaterials
        {
            public Material Floor;
            public Material Wall;
            public Material Wainscot;
            public Material Steel;
            public Material SteelDark;
            public Material Glass;
            public Material LampEmissive;
            public Material Wood;
            public Material Cabinet;
            public Material Asphalt;
            public Material Plinth;
            public Material Rack;
            public Material Safety;
            public Material ExitSign;
            public Material Beacon;
            public Material Hazard;
            public Material ConveyorBelt;
            public Material MachineBlue;
            public Material MachineLight;
            public Material MachineDark;
            public Material PlasticBlue;
            public Material Cardboard;
            public Material StretchWrap;
            public Material PipeBlue;
            public Material PipeGreen;
            public Material FireRed;
            public Material Rubber;
            public Material Screen;
            public Material LedGreen;
            public Material LedRed;
        }

        static readonly Dictionary<string, Mesh> MeshCache = new Dictionary<string, Mesh>();

        // =============================================================== 材质

        static FactoryMaterials CreateMaterials()
        {
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            Texture2D floorCanvas = GetOrCreateFloorCanvas($"{TextureDir}/FloorCanvas_BaseMap.png");
            Texture2D wallTexture = GetOrCreateWallTexture($"{TextureDir}/WallPanel_BaseMap.png");
            Texture2D hazardTexture = GetOrCreateHazardTexture($"{TextureDir}/HazardStripe_BaseMap.png");

            var materials = new FactoryMaterials
            {
                Floor = CreateLitMaterial(lit, $"{MaterialDir}/Factory_FloorConcrete.mat",
                    Color.white, 0f, 0.24f, floorCanvas, Vector2.one, true),
                Wall = CreateLitMaterial(lit, $"{MaterialDir}/Factory_WallPanel.mat",
                    new Color(0.88f, 0.88f, 0.86f), 0f, 0.14f, wallTexture, new Vector2(0.1f, 0.1f)),
                Wainscot = CreateLitMaterial(lit, $"{MaterialDir}/Factory_Wainscot.mat",
                    new Color(0.19f, 0.24f, 0.30f), 0.05f, 0.32f),
                Hazard = CreateLitMaterial(lit, $"{MaterialDir}/Factory_HazardStripe.mat",
                    Color.white, 0f, 0.22f, hazardTexture, Vector2.one),
                ConveyorBelt = CreateLitMaterial(lit, $"{MaterialDir}/Factory_ConveyorBelt.mat",
                    new Color(0.07f, 0.075f, 0.08f), 0f, 0.30f),
                MachineBlue = CreateLitMaterial(lit, $"{MaterialDir}/Factory_MachineBlue.mat",
                    new Color(0.12f, 0.27f, 0.42f), 0.15f, 0.42f),
                MachineLight = CreateLitMaterial(lit, $"{MaterialDir}/Factory_MachineLight.mat",
                    new Color(0.76f, 0.78f, 0.79f), 0.05f, 0.42f),
                MachineDark = CreateLitMaterial(lit, $"{MaterialDir}/Factory_MachineDark.mat",
                    new Color(0.10f, 0.115f, 0.13f), 0.20f, 0.35f),
                PlasticBlue = CreateLitMaterial(lit, $"{MaterialDir}/Factory_PlasticBlue.mat",
                    new Color(0.13f, 0.35f, 0.62f), 0f, 0.40f),
                Cardboard = CreateLitMaterial(lit, $"{MaterialDir}/Factory_Cardboard.mat",
                    new Color(0.55f, 0.40f, 0.24f), 0f, 0.12f),
                StretchWrap = CreateLitMaterial(lit, $"{MaterialDir}/Factory_StretchWrap.mat",
                    new Color(0.74f, 0.80f, 0.84f), 0f, 0.62f),
                PipeBlue = CreateLitMaterial(lit, $"{MaterialDir}/Factory_PipeBlue.mat",
                    new Color(0.12f, 0.33f, 0.58f), 0.15f, 0.48f),
                PipeGreen = CreateLitMaterial(lit, $"{MaterialDir}/Factory_PipeGreen.mat",
                    new Color(0.12f, 0.42f, 0.22f), 0.15f, 0.48f),
                FireRed = CreateLitMaterial(lit, $"{MaterialDir}/Factory_FireRed.mat",
                    new Color(0.62f, 0.07f, 0.06f), 0.10f, 0.42f),
                Rubber = CreateLitMaterial(lit, $"{MaterialDir}/Factory_Rubber.mat",
                    new Color(0.045f, 0.045f, 0.05f), 0f, 0.12f),
                Screen = CreateEmissiveMaterial(lit, $"{MaterialDir}/Factory_Screen.mat",
                    new Color(0.09f, 0.26f, 0.32f) * 1.15f, new Color(0.02f, 0.05f, 0.06f)),
                LedGreen = CreateEmissiveMaterial(lit, $"{MaterialDir}/Factory_LedGreen.mat",
                    new Color(0.10f, 1f, 0.30f) * 5f, new Color(0.10f, 0.35f, 0.15f)),
                LedRed = CreateEmissiveMaterial(lit, $"{MaterialDir}/Factory_LedRed.mat",
                    new Color(1f, 0.10f, 0.06f) * 5f, new Color(0.35f, 0.06f, 0.05f)),
                // 建筑钢材是有漆/镀锌的介电材质，metallic 过高会在无反射的室内变成纯黑。
                Steel = CreateLitMaterial(lit, $"{MaterialDir}/Factory_Steel.mat",
                    new Color(0.62f, 0.63f, 0.645f), 0.35f, 0.50f),
                SteelDark = CreateLitMaterial(lit, $"{MaterialDir}/Factory_SteelDark.mat",
                    new Color(0.17f, 0.18f, 0.20f), 0.28f, 0.38f),
                Plinth = CreateLitMaterial(lit, $"{MaterialDir}/Factory_Plinth.mat",
                    new Color(0.70f, 0.70f, 0.69f), 0f, 0.18f, wallTexture, new Vector2(0.45f, 0.45f)),
                Rack = CreateLitMaterial(lit, $"{MaterialDir}/Factory_Rack.mat",
                    new Color(0.10f, 0.22f, 0.46f), 0.25f, 0.36f),
                Safety = CreateLitMaterial(lit, $"{MaterialDir}/Factory_SafetyPaint.mat",
                    new Color(0.88f, 0.66f, 0.06f), 0.15f, 0.34f),
                Cabinet = CreateLitMaterial(lit, $"{MaterialDir}/Factory_Cabinet.mat",
                    new Color(0.28f, 0.31f, 0.33f), 0.35f, 0.40f),
                Wood = CreateLitMaterial(lit, $"{MaterialDir}/Factory_Crate.mat",
                    new Color(0.40f, 0.28f, 0.16f), 0f, 0.12f),
                Asphalt = CreateLitMaterial(lit, $"{MaterialDir}/Factory_Asphalt.mat",
                    new Color(0.17f, 0.17f, 0.16f), 0f, 0.10f),
                Glass = CreateGlassMaterial(lit, $"{MaterialDir}/Factory_Glass.mat"),
                LampEmissive = CreateEmissiveMaterial(lit, $"{MaterialDir}/Factory_LampDiffuser.mat",
                    new Color(1f, 0.93f, 0.80f) * 4f, new Color(0.96f, 0.94f, 0.89f)),
                ExitSign = CreateEmissiveMaterial(lit, $"{MaterialDir}/Factory_ExitSign.mat",
                    new Color(0.10f, 0.85f, 0.32f) * 5f, new Color(0.75f, 0.95f, 0.80f)),
                Beacon = CreateEmissiveMaterial(lit, $"{MaterialDir}/Factory_Beacon.mat",
                    new Color(1f, 0.55f, 0.08f) * 6f, new Color(0.95f, 0.80f, 0.55f)),
            };
            return materials;
        }

        static Material CreateLitMaterial(Shader shader, string path, Color baseColor,
            float metallic, float smoothness, Texture texture = null, Vector2? tiling = null,
            bool clamp = false)
        {
            // 原地更新以保留 GUID（与 RobotPrefabBuilder 的做法一致）。
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(shader) { name = Path.GetFileNameWithoutExtension(path) };
                AssetDatabase.CreateAsset(material, path);
            }

            material.shader = shader;
            material.SetColor("_BaseColor", baseColor);
            material.SetFloat("_Metallic", metallic);
            material.SetFloat("_Smoothness", smoothness);
            material.SetFloat("_Surface", 0f);
            material.SetFloat("_ZWrite", 1f);
            material.SetTexture("_BaseMap", texture);
            material.SetTextureScale("_BaseMap", tiling ?? Vector2.one);
            material.SetTextureOffset("_BaseMap", Vector2.zero);
            material.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
            material.SetOverrideTag("RenderType", "Opaque");
            material.renderQueue = -1;
            material.enableInstancing = true;
            if (clamp && texture != null && texture.wrapMode != TextureWrapMode.Clamp)
            {
                Debug.LogWarning($"[Factory] 贴图 {texture.name} 未使用 Clamp 采样，平铺画布可能出现接缝");
            }

            EditorUtility.SetDirty(material);
            return material;
        }

        static Material CreateGlassMaterial(Shader shader, string path)
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(shader) { name = Path.GetFileNameWithoutExtension(path) };
                AssetDatabase.CreateAsset(material, path);
            }

            material.shader = shader;
            material.SetColor("_BaseColor", new Color(0.60f, 0.71f, 0.78f, 0.28f));
            material.SetFloat("_Metallic", 0.05f);
            material.SetFloat("_Smoothness", 0.95f);
            material.SetFloat("_Surface", 1f);
            material.SetFloat("_Blend", 0f);
            material.SetFloat("_SrcBlend", 5f);   // BlendMode.SrcAlpha
            material.SetFloat("_DstBlend", 10f);  // BlendMode.OneMinusSrcAlpha
            material.SetFloat("_SrcBlendAlpha", 1f);
            material.SetFloat("_DstBlendAlpha", 10f);
            material.SetFloat("_ZWrite", 0f);
            material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            material.DisableKeyword("_ALPHATEST_ON");
            material.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            material.SetOverrideTag("RenderType", "Transparent");
            material.renderQueue = (int)RenderQueue.Transparent;
            // 玻璃不能挡住阳光，否则天窗和侧窗形同虚设。
            material.SetShaderPassEnabled("ShadowCaster", false);
            material.enableInstancing = true;
            EditorUtility.SetDirty(material);
            return material;
        }

        static Material CreateEmissiveMaterial(Shader shader, string path, Color emission, Color baseColor)
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(shader) { name = Path.GetFileNameWithoutExtension(path) };
                AssetDatabase.CreateAsset(material, path);
            }

            material.shader = shader;
            material.SetColor("_BaseColor", baseColor);
            material.SetFloat("_Metallic", 0f);
            material.SetFloat("_Smoothness", 0.65f);
            material.SetColor("_EmissionColor", emission);
            material.EnableKeyword("_EMISSION");
            // 自发光参与烘焙：灯罩与指示灯能给周边带入间接光。
            material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.BakedEmissive;
            material.enableInstancing = true;
            EditorUtility.SetDirty(material);
            return material;
        }

        // =============================================================== 程序化贴图

        /// <summary>
        /// 地面画布：把切缝、标线、油污、轮胎痕、裂纹、排水沟直接画进一张 2048×1536
        /// 的贴图（对应 24×18 m，约 85 px/m），代替实时贴花。
        /// </summary>
        static Texture2D GetOrCreateFloorCanvas(string path)
        {
            const int W = 2048;
            const int H = 1536;

            var random = new System.Random(20261211);
            var coarse = new LatticeNoise(5, 4, random);
            var medium = new LatticeNoise(13, 10, random);
            var fine = new LatticeNoise(47, 35, random);
            var blotch = new LatticeNoise(3, 2, random);

            var pixels = new Color[W * H];
            Color darkConcrete = new Color(0.34f, 0.34f, 0.33f);
            Color lightConcrete = new Color(0.68f, 0.675f, 0.655f);

            for (int y = 0; y < H; y++)
            {
                float v = (y + 0.5f) / H;
                for (int x = 0; x < W; x++)
                {
                    float u = (x + 0.5f) / W;
                    float n = 0.46f * coarse.Sample(u, v)
                              + 0.30f * medium.Sample(u, v)
                              + 0.24f * fine.Sample(u, v);
                    n = Mathf.Clamp01(n * 0.80f + 0.16f + (blotch.Sample(u, v) - 0.5f) * 0.14f);
                    Color c = Color.Lerp(darkConcrete, lightConcrete, n);
                    float speckle = (float)random.NextDouble() * 0.045f - 0.022f;
                    pixels[y * W + x] = new Color(c.r + speckle, c.g + speckle, c.b + speckle);
                }
            }

            var canvas = new PixelCanvas(W, H, pixels);

            // 与箱体顶面 UV 一致的映射：u 随 +X，v 随 -Z（地面网格顶面 bitangent 为 -Z）。
            float Px(float wx) => (wx + HalfX) / (HalfX * 2f) * W;
            float Py(float wz) => (HalfZ - wz) / (HalfZ * 2f) * H;

            Color joint = new Color(0.20f, 0.20f, 0.19f);
            Color paint = new Color(0.86f, 0.66f, 0.06f);
            Color oil = new Color(0.07f, 0.065f, 0.06f);

            // 混凝土切缝：6 m 分仓
            foreach (float x in new[] { -6f, 0f, 6f })
            {
                canvas.Rect(Px(x) - 1.5f, 0f, Px(x) + 1.5f, H, joint, 0.55f);
            }

            foreach (float z in new[] { -6f, 0f, 6f })
            {
                canvas.Rect(0f, Py(z) - 1.5f, W, Py(z) + 1.5f, joint, 0.55f);
            }

            // 人行通道标线（北侧）
            foreach (float z in new[] { 5.0f, 6.0f })
            {
                canvas.Rect(0f, Py(z) - 4f, W, Py(z) + 4f, paint, 0.72f);
            }

            // 作业区边界（与围栏同footprint）
            float cellX0 = Px(CellMinX), cellX1 = Px(CellMaxX);
            float cellZ0 = Py(CellMaxZ), cellZ1 = Py(CellMinZ);
            const float boundary = 5f;
            canvas.Rect(cellX0 - boundary, cellZ0 - boundary, cellX1 + boundary, cellZ0 + boundary, paint, 0.75f);
            canvas.Rect(cellX0 - boundary, cellZ1 - boundary, cellX1 + boundary, cellZ1 + boundary, paint, 0.75f);
            canvas.Rect(cellX0 - boundary, cellZ0 - boundary, cellX0 + boundary, cellZ1 + boundary, paint, 0.75f);
            canvas.Rect(cellX1 - boundary, cellZ0 - boundary, cellX1 + boundary, cellZ1 + boundary, paint, 0.75f);

            // 油污与积尘
            var stains = new[]
            {
                new Vector4(-1.4f, -1.1f, 1.0f, 0.55f),
                new Vector4(2.1f, 1.3f, 0.65f, 0.50f),
                new Vector4(-4.2f, 2.6f, 0.85f, 0.40f),
                new Vector4(5.6f, -3.2f, 0.55f, 0.45f),
                new Vector4(-8.6f, -5.2f, 0.95f, 0.50f),
                new Vector4(8.6f, 3.4f, 0.70f, 0.38f),
                new Vector4(6.2f, 1.8f, 0.45f, 0.55f),
            };
            foreach (Vector4 s in stains)
            {
                canvas.Disc(Px(s.x), Py(s.y), s.z * 85f, oil, s.w, 2.2f);
                canvas.Disc(Px(s.x) + 20f, Py(s.y) - 12f, s.z * 40f, new Color(0.12f, 0.11f, 0.1f), s.w * 0.6f, 1.6f);
            }

            // 清洗/磨损的浅色区域，避免地面过于均匀
            canvas.Disc(Px(-2f), Py(6.8f), 120f, new Color(0.72f, 0.715f, 0.70f), 0.18f, 1.4f);
            canvas.Disc(Px(9.5f), Py(-6.5f), 90f, new Color(0.70f, 0.695f, 0.68f), 0.16f, 1.4f);
            canvas.Disc(Px(-9.5f), Py(2.0f), 110f, new Color(0.70f, 0.695f, 0.68f), 0.14f, 1.4f);

            // 轮胎痕：从卷帘门向场内两条
            Color tire = new Color(0.10f, 0.10f, 0.095f);
            for (int lane = 0; lane < 2; lane++)
            {
                float offset = lane == 0 ? -0.55f : 0.55f;
                canvas.Segment(Px(-5.2f + offset), Py(-8.4f), Px(-4.9f + offset), Py(-4.6f), 7f, tire, 0.30f, 1.0f);
                canvas.Segment(Px(-4.9f + offset), Py(-4.6f), Px(-4.2f + offset), Py(-1.4f), 7f, tire, 0.18f, 1.0f);
            }

            // 裂纹
            Color crack = new Color(0.22f, 0.22f, 0.21f);
            DrawCrack(canvas, Px, Py, -8.4f, 7.4f, 3.2f, 2.6f, random, crack);
            DrawCrack(canvas, Px, Py, 3.6f, -7.6f, 2.8f, 2.0f, random, crack);
            DrawCrack(canvas, Px, Py, 9.6f, 5.2f, 2.2f, 2.4f, random, crack);
            DrawCrack(canvas, Px, Py, -3.2f, 6.6f, 3.0f, 1.4f, random, crack);

            // 排水沟
            float drainX = Px(-1.2f);
            float drainY = Py(-8.25f);
            canvas.Rect(drainX - 26f, drainY - 14f, drainX + 26f, drainY + 14f, new Color(0.22f, 0.22f, 0.21f), 0.9f);
            for (int i = 0; i < 7; i++)
            {
                float slotX = drainX - 20f + i * 7f;
                canvas.Rect(slotX - 1.5f, drainY - 9f, slotX + 1.5f, drainY + 9f, new Color(0.06f, 0.06f, 0.06f), 0.9f);
            }

            // 货架与工作台前的刮痕
            for (int i = 0; i < 14; i++)
            {
                float sx = -11.0f + (float)random.NextDouble() * 1.4f;
                float sz = -1.0f + (float)random.NextDouble() * 5.0f;
                canvas.Segment(Px(sx), Py(sz), Px(sx + 0.5f), Py(sz + 0.3f), 1.5f,
                    new Color(0.24f, 0.23f, 0.22f), 0.35f, 1.0f);
            }

            // ---- 细化：人行通道、地面流线、设备区与警示区 ----
            Color walkwayGreen = new Color(0.22f, 0.40f, 0.27f);
            Color lineWhite = new Color(0.86f, 0.86f, 0.82f);

            void FillWorldRect(float wx0, float wz0, float wx1, float wz1, Color color, float alpha)
            {
                canvas.Rect(Px(wx0), Py(wz1), Px(wx1), Py(wz0), color, alpha);
            }

            void LineWorld(float wx0, float wz0, float wx1, float wz1, float halfWidthPx,
                Color color, float alpha)
            {
                canvas.Segment(Px(wx0), Py(wz0), Px(wx1), Py(wz1), halfWidthPx, color, alpha, 1.0f);
            }

            void OutlineWorld(float wx0, float wz0, float wx1, float wz1, float halfWidthPx,
                Color color, float alpha)
            {
                LineWorld(wx0, wz0, wx1, wz0, halfWidthPx, color, alpha);
                LineWorld(wx0, wz1, wx1, wz1, halfWidthPx, color, alpha);
                LineWorld(wx0, wz0, wx0, wz1, halfWidthPx, color, alpha);
                LineWorld(wx1, wz0, wx1, wz1, halfWidthPx, color, alpha);
            }

            void ArrowWorld(float wx, float wz, float angleDeg, float lengthM, float halfWidthPx,
                Color color, float alpha)
            {
                float rad = angleDeg * Mathf.Deg2Rad;
                float dx = Mathf.Cos(rad);
                float dz = Mathf.Sin(rad);
                float px = -dz;
                float pz = dx;
                float tipX = wx + dx * lengthM * 0.5f;
                float tipZ = wz + dz * lengthM * 0.5f;
                float tailX = wx - dx * lengthM * 0.5f;
                float tailZ = wz - dz * lengthM * 0.5f;
                LineWorld(tailX, tailZ, tipX, tipZ, halfWidthPx, color, alpha);
                float head = lengthM * 0.38f;
                LineWorld(tipX, tipZ, tipX - dx * head + px * head * 0.7f,
                    tipZ - dz * head + pz * head * 0.7f, halfWidthPx, color, alpha);
                LineWorld(tipX, tipZ, tipX - dx * head - px * head * 0.7f,
                    tipZ - dz * head - pz * head * 0.7f, halfWidthPx, color, alpha);
            }

            // 人行通道：从南侧人行门出发，经南侧通道与作业区东侧通道接入北侧通道
            FillWorldRect(-0.6f, -7.85f, 8.4f, -6.65f, walkwayGreen, 0.22f);
            FillWorldRect(7.25f, -7.85f, 8.4f, 5.0f, walkwayGreen, 0.22f);
            FillWorldRect(1.55f, -8.85f, 2.75f, -7.85f, walkwayGreen, 0.22f);

            const float laneLine = 4.2f;
            LineWorld(-0.6f, -6.65f, 7.25f, -6.65f, laneLine, paint, 0.72f);
            LineWorld(-0.6f, -7.85f, 1.55f, -7.85f, laneLine, paint, 0.72f);
            LineWorld(2.75f, -7.85f, 8.4f, -7.85f, laneLine, paint, 0.72f);
            LineWorld(-0.6f, -7.85f, -0.6f, -6.65f, laneLine, paint, 0.72f);
            LineWorld(1.55f, -8.85f, 1.55f, -7.85f, laneLine, paint, 0.72f);
            LineWorld(2.75f, -8.85f, 2.75f, -7.85f, laneLine, paint, 0.72f);
            LineWorld(7.25f, -6.65f, 7.25f, 5.0f, laneLine, paint, 0.72f);
            LineWorld(8.4f, -7.85f, 8.4f, 5.0f, laneLine, paint, 0.72f);

            // 通道方向箭头
            ArrowWorld(0.4f, -7.25f, 0f, 1.05f, 5.0f, paint, 0.70f);
            ArrowWorld(4.8f, -7.25f, 0f, 1.05f, 5.0f, paint, 0.70f);
            ArrowWorld(7.82f, -3.6f, 90f, 1.05f, 5.0f, paint, 0.70f);
            ArrowWorld(7.82f, 1.8f, 90f, 1.05f, 5.0f, paint, 0.70f);
            ArrowWorld(2.15f, -8.35f, 90f, 0.8f, 4.5f, paint, 0.70f);

            // 卷帘门前装卸禁停区：黄框 + 斜向斑马纹
            const float keepX0 = -7.65f;
            const float keepX1 = -2.35f;
            const float keepZ0 = -8.78f;
            const float keepZ1 = -6.85f;
            OutlineWorld(keepX0, keepZ0, keepX1, keepZ1, 4.0f, paint, 0.68f);
            float hatchH = keepZ1 - keepZ0;
            for (float sx = keepX0 - hatchH; sx < keepX1; sx += 0.55f)
            {
                float t0 = Mathf.Clamp01((keepX0 - sx) / hatchH);
                float t1 = Mathf.Clamp01((keepX1 - sx) / hatchH);
                if (t1 - t0 < 0.02f) continue;
                LineWorld(sx + hatchH * t0, keepZ0 + hatchH * t0,
                    sx + hatchH * t1, keepZ0 + hatchH * t1, 2.4f, paint, 0.22f);
            }

            // 设备与物料区地面定位线
            OutlineWorld(8.85f, 1.65f, 11.45f, 4.85f, 2.6f, paint, 0.52f);      // 加工中心
            OutlineWorld(3.4f, 7.45f, 9.8f, 8.82f, 2.2f, lineWhite, 0.34f);       // 北墙货架
            OutlineWorld(9.85f, -7.55f, 11.3f, -5.85f, 2.6f, paint, 0.55f);       // 托盘堆垛
            OutlineWorld(-10.5f, -2.1f, -8.95f, -0.35f, 2.4f, paint, 0.48f);      // 缠膜托盘暂存
            OutlineWorld(-7.05f, -7.35f, -4.65f, -5.98f, 2.4f, paint, 0.46f);     // 控制柜列
            OutlineWorld(-11.6f, 7.25f, -9.35f, 8.8f, 2.2f, lineWhite, 0.34f);    // 空压机
            OutlineWorld(7.25f, -6.65f, 8.4f, 5.0f, 1.6f, lineWhite, 0.28f);      // 东侧通道中心提示

            // 叉车在装卸区与南侧通道的轮迹
            Color trackColor = new Color(0.11f, 0.11f, 0.105f);
            for (int lane = 0; lane < 2; lane++)
            {
                float off = lane == 0 ? -0.55f : 0.55f;
                canvas.Segment(Px(-4.7f + off), Py(-6.5f), Px(0.4f + off), Py(-6.15f), 5f,
                    trackColor, 0.14f, 1.0f);
                canvas.Segment(Px(0.4f + off), Py(-6.15f), Px(5.6f + off), Py(-6.2f), 5f,
                    trackColor, 0.12f, 1.0f);
                canvas.Segment(Px(5.6f + off), Py(-6.2f), Px(7.9f + off * 0.6f), Py(-4.6f), 4.5f,
                    trackColor, 0.10f, 1.0f);
            }

            // 新增设备周边油渍与磨损
            canvas.Disc(Px(9.15f), Py(2.3f), 70f, oil, 0.42f, 2.0f);
            canvas.Disc(Px(10.55f), Py(-6.15f), 55f, oil, 0.34f, 2.0f);
            canvas.Disc(Px(7.85f), Py(-0.6f), 48f, new Color(0.16f, 0.155f, 0.15f), 0.30f, 1.8f);
            canvas.Disc(Px(-4.9f), Py(-7.1f), 65f, oil, 0.30f, 2.0f);
            canvas.Disc(Px(-8.2f), Py(2.2f), 60f, new Color(0.18f, 0.175f, 0.17f), 0.22f, 1.6f);

            Texture2D texture = canvas.ToTexture("FloorCanvas");
            File.WriteAllBytes(path, texture.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(texture);
            AssetDatabase.ImportAsset(path);
            ApplyTextureSettings(path, true, TextureWrapMode.Clamp, 2048, 8f);
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        static void DrawCrack(PixelCanvas canvas, Func<float, float> px, Func<float, float> py,
            float startX, float startZ, float lengthX, float lengthZ, System.Random random, Color color)
        {
            float x = startX;
            float z = startZ;
            int steps = 14;
            for (int i = 0; i < steps; i++)
            {
                float nx = x + lengthX / steps + ((float)random.NextDouble() - 0.5f) * 0.35f;
                float nz = z + lengthZ / steps + ((float)random.NextDouble() - 0.5f) * 0.35f;
                canvas.Segment(px(x), py(z), px(nx), py(nz), 1.4f, color, 0.55f, 1.0f);
                if (random.NextDouble() < 0.25)
                {
                    float bx = nx + ((float)random.NextDouble() - 0.5f) * 0.9f;
                    float bz = nz + ((float)random.NextDouble() - 0.5f) * 0.9f;
                    canvas.Segment(px(nx), py(nz), px(bx), py(bz), 1.0f, color, 0.35f, 1.0f);
                }

                x = nx;
                z = nz;
            }
        }

        /// <summary>墙面：浅灰底 + 低频色差 + 竖向雨痕/锈迹，可平铺。</summary>
        static Texture2D GetOrCreateWallTexture(string path)
        {
            const int S = 1024;
            var random = new System.Random(20261212);
            var coarse = new LatticeNoise(4, 4, random);
            var fine = new LatticeNoise(28, 28, random);

            var pixels = new Color[S * S];
            Color darkPaint = new Color(0.56f, 0.57f, 0.565f);
            Color lightPaint = new Color(0.80f, 0.80f, 0.795f);

            for (int y = 0; y < S; y++)
            {
                float v = (y + 0.5f) / S;
                for (int x = 0; x < S; x++)
                {
                    float u = (x + 0.5f) / S;
                    float n = 0.62f * coarse.Sample(u, v) + 0.38f * fine.Sample(u, v);
                    Color c = Color.Lerp(darkPaint, lightPaint, Mathf.Clamp01(n * 0.9f + 0.06f));
                    float speckle = (float)random.NextDouble() * 0.03f - 0.015f;
                    pixels[y * S + x] = new Color(c.r + speckle, c.g + speckle, c.b + speckle);
                }
            }

            var canvas = new PixelCanvas(S, S, pixels);

            // 竖向雨痕与锈迹：宽窄不一，透明度低，避免形成明显重复图案
            for (int i = 0; i < 46; i++)
            {
                float x = (float)random.NextDouble() * S;
                float width = 1.5f + (float)random.NextDouble() * 6f;
                float alpha = 0.05f + (float)random.NextDouble() * 0.10f;
                float top = (float)random.NextDouble() * S * 0.35f;
                Color tint = random.NextDouble() < 0.35
                    ? new Color(0.42f, 0.33f, 0.22f)   // 锈
                    : new Color(0.40f, 0.41f, 0.40f);  // 水痕
                canvas.Rect(x, 0f, x + width, S - top, tint, alpha);
            }

            // 少量水平污渍带
            for (int i = 0; i < 8; i++)
            {
                float y = (float)random.NextDouble() * S;
                float height = 6f + (float)random.NextDouble() * 26f;
                canvas.Rect(0f, y, S, y + height, new Color(0.44f, 0.44f, 0.43f), 0.045f);
            }

            Texture2D texture = canvas.ToTexture("WallPanel");
            File.WriteAllBytes(path, texture.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(texture);
            AssetDatabase.ImportAsset(path);
            ApplyTextureSettings(path, true, TextureWrapMode.Repeat, 1024, 4f);
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        /// <summary>黄黑斜纹警示贴图：用于柱脚护角、护栏底座与设备警示带。</summary>
        static Texture2D GetOrCreateHazardTexture(string path)
        {
            const int S = 256;
            var random = new System.Random(20261215);
            var pixels = new Color[S * S];
            Color yellow = new Color(0.92f, 0.70f, 0.08f);
            Color black = new Color(0.065f, 0.065f, 0.07f);

            for (int y = 0; y < S; y++)
            {
                for (int x = 0; x < S; x++)
                {
                    int stripe = ((x + y) % 64 + 64) % 64;
                    Color c = stripe < 32 ? yellow : black;
                    float speckle = (float)random.NextDouble() * 0.06f - 0.03f;
                    pixels[y * S + x] = new Color(
                        Mathf.Clamp01(c.r + speckle),
                        Mathf.Clamp01(c.g + speckle),
                        Mathf.Clamp01(c.b + speckle));
                }
            }

            var canvas = new PixelCanvas(S, S, pixels);
            Texture2D texture = canvas.ToTexture("HazardStripe");
            File.WriteAllBytes(path, texture.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(texture);
            AssetDatabase.ImportAsset(path);
            ApplyTextureSettings(path, true, TextureWrapMode.Repeat, 256, 2f);
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        static void ApplyTextureSettings(string path, bool sRGB, TextureWrapMode wrap, int maxSize, float aniso)
        {
            if (!(AssetImporter.GetAtPath(path) is TextureImporter importer)) return;
            importer.textureType = TextureImporterType.Default;
            importer.sRGBTexture = sRGB;
            importer.wrapMode = wrap;
            importer.mipmapEnabled = true;
            importer.anisoLevel = Mathf.RoundToInt(aniso);
            importer.maxTextureSize = maxSize;
            importer.textureCompression = TextureImporterCompression.CompressedHQ;
            importer.SaveAndReimport();
        }

        // =============================================================== 网格

        static Mesh GetBoxMesh(Vector3 size, bool normalizedTopUv = false)
        {
            string key = $"{size.x:F2}x{size.y:F2}x{size.z:F2}{(normalizedTopUv ? "_n" : string.Empty)}";
            if (MeshCache.TryGetValue(key, out Mesh cached)) return cached;

            string path = $"{MeshDir}/Box_{key}.asset";
            Mesh mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (mesh == null)
            {
                mesh = BuildBoxMesh(size, key, normalizedTopUv);
                AssetDatabase.CreateAsset(mesh, path);
            }

            MeshCache[key] = mesh;
            return mesh;
        }

        static Mesh GetCylinderMesh(float radius, float height, int segments)
        {
            string key = $"Cyl_{radius:F3}x{height:F3}x{segments}";
            if (MeshCache.TryGetValue(key, out Mesh cached)) return cached;

            string path = $"{MeshDir}/{key}.asset";
            Mesh mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (mesh == null)
            {
                mesh = BuildCylinderMesh(radius, height, segments, key);
                AssetDatabase.CreateAsset(mesh, path);
            }

            MeshCache[key] = mesh;
            return mesh;
        }

        /// <summary>焊接网片：在 XY 平面用细杆搭出方格，厚度沿 Z。</summary>
        static Mesh GetWirePanelMesh(float width, float height, float spacing)
        {
            string key = $"Wire_{width:F2}x{height:F2}_{spacing:F3}";
            if (MeshCache.TryGetValue(key, out Mesh cached)) return cached;

            string path = $"{MeshDir}/{key}.asset";
            Mesh mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (mesh == null)
            {
                mesh = BuildWirePanelMesh(width, height, spacing, key);
                AssetDatabase.CreateAsset(mesh, path);
            }

            MeshCache[key] = mesh;
            return mesh;
        }

        static Mesh BuildBoxMesh(Vector3 size, string key, bool normalizedTopUv)
        {
            float sx = Mathf.Max(size.x, 1e-4f);
            float sy = Mathf.Max(size.y, 1e-4f);
            float sz = Mathf.Max(size.z, 1e-4f);

            var vertices = new List<Vector3>(24);
            var normals = new List<Vector3>(24);
            var uvs = new List<Vector2>(24);
            var triangles = new List<int>(36);

            AddFace(new Vector3(0.5f * sx, 0f, 0f), new Vector3(0f, 0f, -1f), new Vector3(0f, 1f, 0f), sz * 0.5f, sy * 0.5f, false);
            AddFace(new Vector3(-0.5f * sx, 0f, 0f), new Vector3(0f, 0f, 1f), new Vector3(0f, 1f, 0f), sz * 0.5f, sy * 0.5f, false);
            AddFace(new Vector3(0f, 0.5f * sy, 0f), new Vector3(1f, 0f, 0f), new Vector3(0f, 0f, -1f), sx * 0.5f, sz * 0.5f, normalizedTopUv);
            AddFace(new Vector3(0f, -0.5f * sy, 0f), new Vector3(1f, 0f, 0f), new Vector3(0f, 0f, 1f), sx * 0.5f, sz * 0.5f, false);
            AddFace(new Vector3(0f, 0f, 0.5f * sz), new Vector3(1f, 0f, 0f), new Vector3(0f, 1f, 0f), sx * 0.5f, sy * 0.5f, false);
            AddFace(new Vector3(0f, 0f, -0.5f * sz), new Vector3(-1f, 0f, 0f), new Vector3(0f, 1f, 0f), sx * 0.5f, sy * 0.5f, false);

            var mesh = new Mesh { name = $"Box_{key}" };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(triangles, 0);
            EnsureLightmapUV(mesh);
            mesh.RecalculateBounds();
            return mesh;

            void AddFace(Vector3 center, Vector3 tangent, Vector3 bitangent, float halfT, float halfB, bool unitUv)
            {
                Vector3 normal = Vector3.Cross(tangent, bitangent).normalized;
                int start = vertices.Count;

                vertices.Add(center - tangent * halfT - bitangent * halfB);
                vertices.Add(center + tangent * halfT - bitangent * halfB);
                vertices.Add(center + tangent * halfT + bitangent * halfB);
                vertices.Add(center - tangent * halfT + bitangent * halfB);
                for (int i = 0; i < 4; i++) normals.Add(normal);

                if (unitUv)
                {
                    uvs.Add(new Vector2(0f, 0f));
                    uvs.Add(new Vector2(1f, 0f));
                    uvs.Add(new Vector2(1f, 1f));
                    uvs.Add(new Vector2(0f, 1f));
                }
                else
                {
                    // UV0 以米为单位，便于换用带平铺的贴图。
                    uvs.Add(new Vector2(0f, 0f));
                    uvs.Add(new Vector2(halfT * 2f, 0f));
                    uvs.Add(new Vector2(halfT * 2f, halfB * 2f));
                    uvs.Add(new Vector2(0f, halfB * 2f));
                }

                triangles.Add(start);
                triangles.Add(start + 1);
                triangles.Add(start + 2);
                triangles.Add(start);
                triangles.Add(start + 2);
                triangles.Add(start + 3);
            }
        }

        static Mesh BuildCylinderMesh(float radius, float height, int segments, string key)
        {
            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var uvs = new List<Vector2>();
            var triangles = new List<int>();

            float half = height * 0.5f;
            for (int i = 0; i <= segments; i++)
            {
                float t = i / (float)segments;
                float angle = t * Mathf.PI * 2f;
                float cos = Mathf.Cos(angle);
                float sin = Mathf.Sin(angle);

                vertices.Add(new Vector3(cos * radius, -half, sin * radius));
                vertices.Add(new Vector3(cos * radius, half, sin * radius));
                normals.Add(new Vector3(cos, 0f, sin));
                normals.Add(new Vector3(cos, 0f, sin));
                uvs.Add(new Vector2(t, 0f));
                uvs.Add(new Vector2(t, 1f));

                if (i == segments) continue;
                int b = i * 2;
                triangles.Add(b);
                triangles.Add(b + 2);
                triangles.Add(b + 1);
                triangles.Add(b + 1);
                triangles.Add(b + 2);
                triangles.Add(b + 3);
            }

            for (int cap = 0; cap < 2; cap++)
            {
                float y = cap == 0 ? -half : half;
                Vector3 normal = cap == 0 ? Vector3.down : Vector3.up;
                int centerIndex = vertices.Count;
                vertices.Add(new Vector3(0f, y, 0f));
                normals.Add(normal);
                uvs.Add(new Vector2(0.5f, 0.5f));

                int ringStart = vertices.Count;
                for (int i = 0; i <= segments; i++)
                {
                    float angle = i / (float)segments * Mathf.PI * 2f;
                    float cos = Mathf.Cos(angle);
                    float sin = Mathf.Sin(angle);
                    vertices.Add(new Vector3(cos * radius, y, sin * radius));
                    normals.Add(normal);
                    uvs.Add(new Vector2(cos * 0.5f + 0.5f, sin * 0.5f + 0.5f));
                }

                for (int i = 0; i < segments; i++)
                {
                    int a = ringStart + i;
                    int b = ringStart + i + 1;
                    if (cap == 0)
                    {
                        triangles.Add(centerIndex);
                        triangles.Add(b);
                        triangles.Add(a);
                    }
                    else
                    {
                        triangles.Add(centerIndex);
                        triangles.Add(a);
                        triangles.Add(b);
                    }
                }
            }

            var mesh = new Mesh { name = key };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(triangles, 0);
            EnsureLightmapUV(mesh);
            mesh.RecalculateBounds();
            return mesh;
        }

        static Mesh BuildWirePanelMesh(float width, float height, float spacing, string key)
        {
            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var uvs = new List<Vector2>();
            var triangles = new List<int>();
            const float bar = 0.012f;

            int verticals = Mathf.Max(2, Mathf.RoundToInt(width / spacing) + 1);
            for (int i = 0; i < verticals; i++)
            {
                float x = -width * 0.5f + width * i / (verticals - 1);
                AppendBox(new Vector3(x, 0f, 0f), new Vector3(bar, height, bar));
            }

            int horizontals = Mathf.Max(2, Mathf.RoundToInt(height / spacing) + 1);
            for (int i = 0; i < horizontals; i++)
            {
                float y = -height * 0.5f + height * i / (horizontals - 1);
                AppendBox(new Vector3(0f, y, 0f), new Vector3(width, bar, bar));
            }

            var mesh = new Mesh { name = key };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(triangles, 0);
            EnsureLightmapUV(mesh);
            mesh.RecalculateBounds();
            return mesh;

            void AppendBox(Vector3 center, Vector3 size)
            {
                float hx = size.x * 0.5f, hy = size.y * 0.5f, hz = size.z * 0.5f;
                Face(center + new Vector3(hx, 0, 0), new Vector3(0, 0, -1), new Vector3(0, 1, 0), hz, hy);
                Face(center + new Vector3(-hx, 0, 0), new Vector3(0, 0, 1), new Vector3(0, 1, 0), hz, hy);
                Face(center + new Vector3(0, hy, 0), new Vector3(1, 0, 0), new Vector3(0, 0, -1), hx, hz);
                Face(center + new Vector3(0, -hy, 0), new Vector3(1, 0, 0), new Vector3(0, 0, 1), hx, hz);
                Face(center + new Vector3(0, 0, hz), new Vector3(1, 0, 0), new Vector3(0, 1, 0), hx, hy);
                Face(center + new Vector3(0, 0, -hz), new Vector3(-1, 0, 0), new Vector3(0, 1, 0), hx, hy);
            }

            void Face(Vector3 center, Vector3 tangent, Vector3 bitangent, float halfT, float halfB)
            {
                Vector3 normal = Vector3.Cross(tangent, bitangent).normalized;
                int start = vertices.Count;
                vertices.Add(center - tangent * halfT - bitangent * halfB);
                vertices.Add(center + tangent * halfT - bitangent * halfB);
                vertices.Add(center + tangent * halfT + bitangent * halfB);
                vertices.Add(center - tangent * halfT + bitangent * halfB);
                for (int i = 0; i < 4; i++) normals.Add(normal);
                uvs.Add(new Vector2(0f, 0f));
                uvs.Add(new Vector2(halfT * 2f, 0f));
                uvs.Add(new Vector2(halfT * 2f, halfB * 2f));
                uvs.Add(new Vector2(0f, halfB * 2f));
                triangles.Add(start);
                triangles.Add(start + 1);
                triangles.Add(start + 2);
                triangles.Add(start);
                triangles.Add(start + 2);
                triangles.Add(start + 3);
            }
        }

        static void EnsureLightmapUV(Mesh mesh)
        {
            var parameters = new UnwrapParam
            {
                hardAngle = 88f,
                packMargin = 4f / 1024f,
                angleError = 0.08f,
                areaError = 0.15f,
            };

            if (Unwrapping.GenerateSecondaryUVSet(mesh, parameters)) return;

            Debug.LogWarning($"[Factory] {mesh.name} 光照贴图 UV 生成失败，回退为线性 UV");
            var fallback = new Vector2[mesh.vertexCount];
            for (int i = 0; i < fallback.Length; i++)
            {
                fallback[i] = new Vector2(i / (float)fallback.Length, 0f);
            }

            mesh.SetUVs(1, fallback);
        }

        // =============================================================== 绘制工具

        /// <summary>可平铺值噪声晶格，坐标用 [0,1) 归一化。</summary>
        sealed class LatticeNoise
        {
            readonly float[] _values;
            readonly int _cellsX;
            readonly int _cellsY;

            public LatticeNoise(int cellsX, int cellsY, System.Random random)
            {
                _cellsX = Mathf.Max(1, cellsX);
                _cellsY = Mathf.Max(1, cellsY);
                _values = new float[_cellsX * _cellsY];
                for (int i = 0; i < _values.Length; i++) _values[i] = (float)random.NextDouble();
            }

            public float Sample(float u, float v)
            {
                float fx = u * _cellsX;
                float fy = v * _cellsY;
                int x0 = Mathf.FloorToInt(fx);
                int y0 = Mathf.FloorToInt(fy);
                float tx = Smooth(fx - x0);
                float ty = Smooth(fy - y0);

                int x1 = (x0 + 1) % _cellsX;
                int y1 = (y0 + 1) % _cellsY;
                x0 = ((x0 % _cellsX) + _cellsX) % _cellsX;
                y0 = ((y0 % _cellsY) + _cellsY) % _cellsY;

                float a = _values[y0 * _cellsX + x0];
                float b = _values[y0 * _cellsX + x1];
                float c = _values[y1 * _cellsX + x0];
                float d = _values[y1 * _cellsX + x1];

                float top = Mathf.Lerp(a, b, tx);
                float bottom = Mathf.Lerp(c, d, tx);
                return Mathf.Lerp(top, bottom, ty);
            }

            static float Smooth(float t) => t * t * (3f - 2f * t);
        }

        /// <summary>像素画布：提供圆斑、线段、矩形等叠加原语，坐标单位为像素。</summary>
        sealed class PixelCanvas
        {
            public readonly int Width;
            public readonly int Height;
            readonly Color[] _pixels;

            public PixelCanvas(int width, int height, Color[] pixels)
            {
                Width = width;
                Height = height;
                _pixels = pixels;
            }

            public void Blend(int x, int y, Color color, float alpha)
            {
                if (alpha <= 0f) return;
                int index = y * Width + x;
                Color dst = _pixels[index];
                float a = Mathf.Clamp01(alpha);
                _pixels[index] = new Color(
                    Mathf.Lerp(dst.r, color.r, a),
                    Mathf.Lerp(dst.g, color.g, a),
                    Mathf.Lerp(dst.b, color.b, a));
            }

            public void Rect(float x0, float y0, float x1, float y1, Color color, float alpha)
            {
                int ix0 = Mathf.Clamp(Mathf.FloorToInt(Mathf.Min(x0, x1)), 0, Width - 1);
                int ix1 = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(x0, x1)), 0, Width - 1);
                int iy0 = Mathf.Clamp(Mathf.FloorToInt(Mathf.Min(y0, y1)), 0, Height - 1);
                int iy1 = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(y0, y1)), 0, Height - 1);

                for (int y = iy0; y <= iy1; y++)
                {
                    for (int x = ix0; x <= ix1; x++) Blend(x, y, color, alpha);
                }
            }

            public void Disc(float cx, float cy, float radius, Color color, float alpha, float falloff)
            {
                if (radius <= 0.01f) return;
                int ix0 = Mathf.Clamp(Mathf.FloorToInt(cx - radius), 0, Width - 1);
                int ix1 = Mathf.Clamp(Mathf.CeilToInt(cx + radius), 0, Width - 1);
                int iy0 = Mathf.Clamp(Mathf.FloorToInt(cy - radius), 0, Height - 1);
                int iy1 = Mathf.Clamp(Mathf.CeilToInt(cy + radius), 0, Height - 1);

                for (int y = iy0; y <= iy1; y++)
                {
                    for (int x = ix0; x <= ix1; x++)
                    {
                        float dx = x + 0.5f - cx;
                        float dy = y + 0.5f - cy;
                        float d = Mathf.Sqrt(dx * dx + dy * dy) / radius;
                        if (d >= 1f) continue;
                        float a = alpha * Mathf.Pow(1f - d, Mathf.Max(falloff, 0.05f));
                        Blend(x, y, color, a);
                    }
                }
            }

            public void Segment(float x0, float y0, float x1, float y1, float halfWidth,
                Color color, float alpha, float falloff)
            {
                float dx = x1 - x0;
                float dy = y1 - y0;
                float length = Mathf.Sqrt(dx * dx + dy * dy);
                int steps = Mathf.Max(1, Mathf.CeilToInt(length / Mathf.Max(halfWidth, 0.5f)));
                for (int i = 0; i <= steps; i++)
                {
                    float t = i / (float)steps;
                    Disc(x0 + dx * t, y0 + dy * t, halfWidth, color, alpha, falloff);
                }
            }

            public Texture2D ToTexture(string name)
            {
                var texture = new Texture2D(Width, Height, TextureFormat.RGBA32, true, false)
                {
                    name = name,
                    wrapMode = TextureWrapMode.Clamp,
                };
                texture.SetPixels(_pixels);
                texture.Apply(true, false);
                return texture;
            }
        }
    }
}
