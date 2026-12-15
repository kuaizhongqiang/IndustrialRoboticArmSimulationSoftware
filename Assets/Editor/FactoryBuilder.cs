using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace RoboSim.EditorTools
{
    /// <summary>
    /// 在当前场景搭建单层厂房：围护结构、钢结构、吊顶管线、机器人作业区围栏、
    /// 生产辅助设施、高位灯具与光照探针，并配置烘焙参数。
    ///
    /// 渲染管线前提：URP 14（Assets/Settings/URP-HighFidelity.asset），需要 Per Pixel
    /// 附加光、附加光阴影、软阴影与混合光照均开启。本工具不修改管线资产，只在缺失时报错。
    ///
    /// 混合光照采用 IndirectOnly（Baked Indirect）：直射光全部实时计算，静态物体接收烘焙
    /// 间接光与 AO。原因是 URP 的 Shadowmask 只有一个主光通道加三个附加光通道，本场景
    /// 十盏高位灯会超预算；而机械臂是动态物体，直射光需要实时计算才能跟随位置变化。
    /// </summary>
    public static partial class FactoryBuilder
    {
        const string RootDir = "Assets/Environment/Factory";
        const string MeshDir = RootDir + "/Meshes";
        const string MaterialDir = RootDir + "/Materials";
        const string TextureDir = RootDir + "/Textures";
        // LightingSettings 只能通过 .asset 扩展名落盘：CreateAsset 不支持 .lightingSettings。
        const string LightingSettingsPath = "Assets/Settings/FactoryLighting.asset";

        const string FactoryRootName = "Factory";
        const string ProbeRootName = "FactoryLightProbes";
        const string ReflectionProbeName = "FactoryReflectionProbe";

        // ---- 建筑尺寸（米）----
        const float HalfX = 12f;          // 跨度 24 m
        const float HalfZ = 9f;           // 进深 18 m
        const float WallHeight = 7.2f;
        const float WallThickness = 0.3f;
        const float FloorThickness = 0.4f;
        const float RoofThickness = 0.35f;
        const float RoofBottom = WallHeight;
        const float WainscotHeight = 1.1f;

        // ---- 机器人作业区（围栏与地面标线共用）----
        const float CellMinX = -4.4f;
        const float CellMaxX = 7.0f;
        const float CellMinZ = -5.6f;
        const float CellMaxZ = 4.6f;
        const float FenceHeight = 2.0f;

        // ---- 钢结构：门式刚架贴墙布置，中部保持通跨 ----
        static readonly float[] FrameX = { -11.55f, -6f, 0f, 6f, 11.55f };
        const float FrameZ = 8.55f;

        // ---- 灯具 ----
        static readonly Vector2[] LampXZ =
        {
            new Vector2(-9f, -4.5f), new Vector2(-4.5f, -4.5f), new Vector2(0f, -4.5f),
            new Vector2(4.5f, -4.5f), new Vector2(9f, -4.5f),
            new Vector2(-9f, 4.5f), new Vector2(-4.5f, 4.5f), new Vector2(0f, 4.5f),
            new Vector2(4.5f, 4.5f), new Vector2(9f, 4.5f),
        };
        const float LampHousingY = 6.3f;
        const float LampLightY = 6.12f;
        const float LampIntensity = 42f;
        const float LampRange = 24f;

        struct Opening
        {
            public readonly float U0;
            public readonly float U1;
            public readonly float V0;
            public readonly float V1;
            public readonly bool IsDoor;

            public Opening(float u0, float u1, float v0, float v1, bool isDoor = false)
            {
                U0 = u0;
                U1 = u1;
                V0 = v0;
                V1 = v1;
                IsDoor = isDoor;
            }
        }

        [MenuItem("Tools/Environment/Build Factory")]
        public static void Build()
        {
            if (Shader.Find("Universal Render Pipeline/Lit") == null)
            {
                throw new InvalidOperationException("找不到 URP Lit 着色器，请确认渲染管线为 URP");
            }

            EnsureFolders();
            FactoryMaterials materials = CreateMaterials();

            GameObject root = RecreateRoot(FactoryRootName);
            float triangles = 0f;
            triangles += BuildExteriorGround(root.transform, materials);
            triangles += BuildFloor(root.transform, materials);
            triangles += BuildWalls(root.transform, materials);
            triangles += BuildRoof(root.transform, materials);
            triangles += BuildSteel(root.transform, materials);
            triangles += BuildCeilingServices(root.transform, materials);
            triangles += BuildLamps(root.transform, materials);
            triangles += BuildRobotCell(root.transform, materials);
            triangles += BuildProps(root.transform, materials);
            triangles += BuildDetails(root.transform, materials);
            triangles += BuildConveyorCell(root.transform, materials);
            triangles += BuildPipingAndUtilities(root.transform, materials);
            triangles += BuildSafetyAndSignage(root.transform, materials);
            triangles += BuildPolyHavenProps(root.transform, materials);
            triangles += BuildGrab3DProps(root.transform, materials);
            BuildLightProbes();
            BuildReflectionProbe();

            DisableLegacyGround();
            ConfigureEnvironment();
            ConfigureLights();
            ApplyLightingSettings();

            Scene scene = SceneManager.GetActiveScene();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();

            Debug.Log($"[Factory] 厂房搭建完成：约 {Mathf.RoundToInt(triangles)} 三角面，灯光与烘焙参数已就绪，可直接执行 Bake Lighting");
        }

        // ------------------------------------------------------------------ 目录

        static void EnsureFolders()
        {
            foreach (string dir in new[] { RootDir, MeshDir, MaterialDir, TextureDir })
            {
                if (Directory.Exists(dir)) continue;
                Directory.CreateDirectory(dir);
                AssetDatabase.ImportAsset(dir);
            }
        }

        static GameObject RecreateRoot(string name)
        {
            GameObject existing = GameObject.Find(name);
            if (existing != null)
            {
                UnityEngine.Object.DestroyImmediate(existing);
            }

            var root = new GameObject(name);
            root.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            return root;
        }

        // ------------------------------------------------------------------ 对象工厂

        /// <summary>按世界尺寸生成箱体（枢轴在几何中心），并生成光照贴图 UV。</summary>
        static GameObject CreateBox(Transform parent, string name, Vector3 center, Vector3 size,
            Quaternion rotation, Material material, float scaleInLightmap,
            bool castShadows = true, bool contributeGI = true)
        {
            return CreateMeshObject(parent, name, GetBoxMesh(size), center, rotation, material,
                scaleInLightmap, castShadows, contributeGI);
        }

        static GameObject CreateCylinder(Transform parent, string name, Vector3 center,
            float radius, float height, Quaternion rotation, Material material, float scaleInLightmap,
            bool castShadows = true, bool contributeGI = true, int segments = 12)
        {
            return CreateMeshObject(parent, name, GetCylinderMesh(radius, height, segments), center,
                rotation, material, scaleInLightmap, castShadows, contributeGI);
        }

        static GameObject CreateWirePanel(Transform parent, string name, Vector3 center,
            float width, float height, Quaternion rotation, Material material)
        {
            return CreateMeshObject(parent, name, GetWirePanelMesh(width, height, 0.12f), center,
                rotation, material, 0f, true, false);
        }

        /// <summary>在两点之间生成圆柱（用于线缆、立管、斜撑）。</summary>
        static GameObject CreateCylinderBetween(Transform parent, string name, Vector3 from, Vector3 to,
            float radius, Material material, float scaleInLightmap, bool contributeGI = true, int segments = 8)
        {
            Vector3 delta = to - from;
            float height = delta.magnitude;
            if (height < 1e-4f) return null;

            Quaternion rotation = Quaternion.FromToRotation(Vector3.up, delta / height);
            return CreateCylinder(parent, name, (from + to) * 0.5f, radius, height, rotation,
                material, scaleInLightmap, true, contributeGI, segments);
        }

        static GameObject CreateMeshObject(Transform parent, string name, Mesh mesh, Vector3 center,
            Quaternion rotation, Material material, float scaleInLightmap,
            bool castShadows, bool contributeGI)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(center, rotation);

            var filter = go.AddComponent<MeshFilter>();
            filter.sharedMesh = mesh;

            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
            renderer.receiveShadows = true;
            renderer.scaleInLightmap = Mathf.Max(scaleInLightmap, 0.05f);

            StaticEditorFlags flags = StaticEditorFlags.BatchingStatic | StaticEditorFlags.ReflectionProbeStatic;
            if (contributeGI)
            {
                flags |= StaticEditorFlags.ContributeGI
                         | StaticEditorFlags.OccluderStatic
                         | StaticEditorFlags.OccludeeStatic;
            }

            GameObjectUtility.SetStaticEditorFlags(go, flags);
            return go;
        }

        // ------------------------------------------------------------------ 探针

        static void BuildLightProbes()
        {
            GameObject existing = GameObject.Find(ProbeRootName);
            if (existing != null) UnityEngine.Object.DestroyImmediate(existing);

            var root = new GameObject(ProbeRootName);
            var group = root.AddComponent<LightProbeGroup>();

            var positions = new List<Vector3>();
            float[] xs = { -9f, -6f, -3f, 0f, 3f, 6f, 9f };
            float[] zs = { -7f, -4.5f, -2f, 0.5f, 3f, 5.5f, 8f };
            float[] ys = { 0.7f, 2.2f, 4.2f };

            foreach (float y in ys)
            {
                foreach (float z in zs)
                {
                    foreach (float x in xs)
                    {
                        // 探针不能落在机械臂本体或设备内部，否则会把错误的遮挡关系烘进 SH。
                        if (IsProbeBlocked(x, y, z)) continue;
                        positions.Add(new Vector3(x, y, z));
                    }
                }
            }

            group.probePositions = positions.ToArray();
        }

        static bool IsProbeBlocked(float x, float y, float z)
        {
            if (Mathf.Abs(x - 0f) < 1.1f && Mathf.Abs(z) < 1.1f) return true;          // IRB1200
            if (Mathf.Abs(x - 2.4f) < 1.1f && Mathf.Abs(z) < 1.1f) return true;        // IRB2600
            if (x < -10.0f && z > -2.6f && z < 4.6f) return true;                       // 西墙货架
            if (x > 9.8f && z > -2.2f && z < 1.6f) return true;                         // 工作台
            if (x > 3.3f && x < 9.9f && z > 7.5f && y < 3.6f) return true;               // 北墙货架
            if (x > 8.8f && z > 1.6f && z < 4.9f && y < 2.8f) return true;              // 加工中心
            if (z > 1.3f && z < 2.7f && x > -4.1f && x < 6.7f && y < 1.2f) return true; // 输送线
            if (x > -5.3f && x < -1.5f && z > -7.8f && z < -6.4f && y < 2.2f) return true; // 叉车
            if (x > -9.7f && x < -6.7f && z > 2.0f && z < 3.1f && y < 2.0f) return true;   // 车床
            if (x > -9.8f && x < -7.8f && z > -2.2f && z < 0.0f && y < 1.8f) return true;   // 电缆盘
            if (x > -4.7f && x < -2.9f && z > 6.6f && z < 8.0f && y < 2.0f) return true;    // 控制台
            if (x > -7.1f && x < -4.6f && z > -7.35f && z < -6.0f && y < 2.3f) return true; // 南侧控制柜
            if (x < -9.2f && z > 7.4f && y < 2.0f) return true;                         // 空压机
            if (x > 9.8f && x < 11.3f && z > -7.5f && z < -5.9f && y < 2.3f) return true; // 托盘堆垛
            if (x > 9.8f && x < 11.3f && z > 7.3f && y < 2.3f) return true;             // 北侧控制柜
            if (x > -10.6f && x < -8.9f && z > -2.1f && z < -0.3f && y < 1.6f) return true; // 缠膜托盘
            if (x > 8.7f && x < 10.0f && z > -3.5f && z < -1.7f && y < 1.6f) return true;   // 工业储物车
            if (x > -10.3f && x < -7.3f && z > -5.3f && z < -2.8f && y < 1.5f) return true; // 西侧木箱堆垛
            return false;
        }

        static void BuildReflectionProbe()
        {
            GameObject existing = GameObject.Find(ReflectionProbeName);
            if (existing != null) UnityEngine.Object.DestroyImmediate(existing);

            var go = new GameObject(ReflectionProbeName);
            go.transform.position = new Vector3(0f, 2.8f, 0f);

            var probe = go.AddComponent<ReflectionProbe>();
            probe.mode = ReflectionProbeMode.Baked;
            probe.size = new Vector3(HalfX * 2f - 0.6f, 6.4f, HalfZ * 2f - 0.6f);
            probe.center = Vector3.zero;
            probe.resolution = 256;
            probe.hdr = true;
            probe.boxProjection = true;
            probe.blendDistance = 0f;
            probe.importance = 1;
            probe.nearClipPlane = 0.1f;
            probe.farClipPlane = 60f;
            probe.cullingMask = ~0;
            probe.clearFlags = ReflectionProbeClearFlags.SolidColor;
            probe.backgroundColor = new Color(0.02f, 0.022f, 0.026f);
            probe.timeSlicingMode = ReflectionProbeTimeSlicingMode.AllFacesAtOnce;
        }

        // ------------------------------------------------------------------ 光照与环境

        static void DisableLegacyGround()
        {
            GameObject ground = GameObject.Find("Ground");
            if (ground == null || !ground.activeSelf) return;
            ground.SetActive(false);
            Debug.Log("[Factory] 已停用旧 Ground 平面（厂房地板接管渲染与碰撞）");
        }

        static void ConfigureEnvironment()
        {
            RenderSettings.ambientMode = AmbientMode.Skybox;
            RenderSettings.ambientIntensity = 0.42f;
            RenderSettings.reflectionIntensity = 1f;
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Skybox;
            RenderSettings.fog = false;
        }

        static void ConfigureLights()
        {
            GameObject key = GameObject.Find("KeyLight");
            if (key != null && key.TryGetComponent(out Light sun))
            {
                // 60° 高度角 + 345° 方位：阳光从南侧射入，穿过天窗与南墙窗洞。
                key.transform.rotation = Quaternion.Euler(60f, 345f, 0f);
                sun.type = LightType.Directional;
                sun.color = new Color(1f, 0.956f, 0.878f);
                sun.intensity = 1.15f;
                sun.shadows = LightShadows.Soft;
                sun.lightmapBakeType = LightmapBakeType.Mixed;
                sun.bounceIntensity = 1f;
                EditorUtility.SetDirty(sun);
            }
            else
            {
                Debug.LogWarning("[Factory] 场景缺少 KeyLight，未设置主平行光");
            }

            // 室内不需要第二盏平行光：它会在烘焙里穿透屋面，且让动态机械臂出现假方向光。
            GameObject fill = GameObject.Find("FillLight");
            if (fill != null && fill.activeSelf)
            {
                fill.SetActive(false);
            }
        }

        static void ApplyLightingSettings()
        {
            var settings = AssetDatabase.LoadAssetAtPath<LightingSettings>(LightingSettingsPath);
            if (settings == null)
            {
                settings = new LightingSettings { name = "FactoryLighting" };
                AssetDatabase.CreateAsset(settings, LightingSettingsPath);
            }

            settings.lightmapper = LightingSettings.Lightmapper.ProgressiveGPU;
            settings.bakedGI = true;
            settings.realtimeGI = false;
            settings.autoGenerate = false;
            settings.mixedBakeMode = MixedLightingMode.IndirectOnly;
            settings.directionalityMode = LightmapsMode.NonDirectional;

            // 30 texels/m：24×18 m 地面在 2048 图集内仍有约 3 cm/texel 的阴影细节。
            settings.lightmapResolution = 30f;
            settings.lightmapMaxSize = 2048;
            settings.lightmapPadding = 4;
            settings.lightmapCompression = LightmapCompression.HighQuality;

            settings.ao = true;
            settings.aoMaxDistance = 1.0f;
            settings.aoExponentIndirect = 1.35f;
            settings.aoExponentDirect = 0.1f;
            settings.extractAO = false;

            settings.indirectScale = 1.3f;
            settings.albedoBoost = 1.05f;

            settings.sampling = LightingSettings.Sampling.Fixed;
            settings.directSampleCount = 48;
            settings.indirectSampleCount = 384;
            settings.environmentSampleCount = 128;
            settings.environmentImportanceSampling = true;
            settings.maxBounces = 3;
            settings.minBounces = 1;

            settings.filteringMode = LightingSettings.FilterMode.Advanced;
            settings.denoiserTypeDirect = LightingSettings.DenoiserType.Optix;
            settings.denoiserTypeIndirect = LightingSettings.DenoiserType.Optix;
            settings.denoiserTypeAO = LightingSettings.DenoiserType.Optix;

            settings.prioritizeView = false;
            settings.respectSceneVisibilityWhenBakingGI = false;

            EditorUtility.SetDirty(settings);
            Lightmapping.SetLightingSettingsForScene(SceneManager.GetActiveScene(), settings);
        }
    }
}
