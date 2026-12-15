using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace RoboSim.EditorTools
{
    /// <summary>
    /// Grab3D「Cozy Industrial & Factory Kit」与叉车等 CC0 模型的导入装配：
    /// 从 FBX 内嵌贴图生成 URP 材质与 Prefab，并在厂房中摆放。
    /// </summary>
    public static partial class FactoryBuilder
    {
        const string Grab3DSourceDir = RootDir + "/ThirdParty/Grab3D";

        static readonly string[] Grab3DIds =
        {
            "forklift",
            "cnc-machine",
            "roller-shutter-door",
            "oil-drum",
            "metal-crate",
            "storage-box",
            "cargo-net",
            "electrical-cabinet",
            "industrial-control-panel",
            "industrial-fan",
            "hydraulic-press",
            "lathe-machine",
            "welding-machine",
            "cable-spool",
            "pressure-gauge",
        };

        static bool _grab3DPropsPrepared;

        public static void EnsureGrab3DProps()
        {
            if (_grab3DPropsPrepared) return;
            _grab3DPropsPrepared = true;
            EnsureFolder(PropsDir);
            EnsureFolder(PropsDir + "/Grab3D");
            foreach (string id in Grab3DIds)
            {
                BuildGrab3DProp(id);
            }
        }

        static void BuildGrab3DProp(string id)
        {
            string srcDir = $"{Grab3DSourceDir}/{id}";
            string fbxPath = $"{srcDir}/{id}.fbx";
            string texDir = $"{PropsDir}/Grab3D/{id}/Textures";
            string dstDir = $"{PropsDir}/Grab3D/{id}";
            string prefabPath = $"{dstDir}/{id}.prefab";
            EnsureFolder(dstDir);

            if (!File.Exists(fbxPath))
            {
                Debug.LogWarning($"[Factory] 缺少 Grab3D 模型 {fbxPath}");
                return;
            }

            ConfigureModelImporter(fbxPath);
            UnityEngine.Object[] subAssets = AssetDatabase.LoadAllAssetsAtPath(fbxPath);
            var map = new Dictionary<string, Material>();
            foreach (UnityEngine.Object asset in subAssets)
            {
                if (!(asset is Material srcMaterial) || map.ContainsKey(srcMaterial.name)) continue;
                map[srcMaterial.name] = CreateGrab3DMaterial(srcMaterial, texDir, dstDir);
            }

            GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
            if (model == null)
            {
                Debug.LogWarning($"[Factory] 无法加载 Grab3D 模型 {fbxPath}");
                return;
            }

            GameObject instance = UnityEngine.Object.Instantiate(model);
            instance.name = id;
            foreach (MeshRenderer renderer in instance.GetComponentsInChildren<MeshRenderer>(true))
            {
                Material[] srcMats = renderer.sharedMaterials;
                var newMats = new Material[srcMats.Length];
                for (int i = 0; i < srcMats.Length; i++)
                {
                    if (srcMats[i] != null && map.TryGetValue(srcMats[i].name, out Material mapped))
                    {
                        newMats[i] = mapped;
                    }
                }
                renderer.sharedMaterials = newMats;
                renderer.shadowCastingMode = ShadowCastingMode.On;
                renderer.receiveShadows = true;
            }
            ApplyPropStaticFlags(instance);
            PrefabUtility.SaveAsPrefabAsset(instance, prefabPath);
            UnityEngine.Object.DestroyImmediate(instance);
        }

        static string SanitizeMaterialName(string name)
        {
            return name.Replace('.', '_').Replace(' ', '_');
        }

        static void ConfigureOpaqueUrp(Material mat)
        {
            mat.SetFloat("_Surface", 0f);
            mat.SetFloat("_Blend", 0f);
            mat.SetFloat("_SrcBlend", (float)BlendMode.One);
            mat.SetFloat("_DstBlend", (float)BlendMode.Zero);
            mat.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
            mat.SetFloat("_DstBlendAlpha", (float)BlendMode.Zero);
            mat.SetFloat("_ZWrite", 1f);
            mat.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.DisableKeyword("_ALPHATEST_ON");
            mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            mat.SetOverrideTag("RenderType", "Opaque");
            mat.renderQueue = -1;
            mat.SetShaderPassEnabled("ShadowCaster", true);
        }

        static Material CreateGrab3DMaterial(Material src, string texDir, string dstDir)
        {
            string matName = src.name;
            string safeName = SanitizeMaterialName(matName);
            string matPath = $"{dstDir}/{safeName}.mat";
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null)
            {
                mat = new Material(lit) { name = safeName };
                AssetDatabase.CreateAsset(mat, matPath);
            }

            mat.shader = lit;
            ConfigureOpaqueUrp(mat);
            mat.SetColor("_BaseColor", Color.white);
            mat.SetTexture("_BaseMap", null);
            mat.SetTexture("_BumpMap", null);
            mat.SetTexture("_MetallicGlossMap", null);
            mat.SetTexture("_OcclusionMap", null);
            mat.SetTexture("_EmissionMap", null);
            mat.DisableKeyword("_NORMALMAP");
            mat.DisableKeyword("_METALLICSPECGLOSSMAP");
            mat.DisableKeyword("_OCCLUSIONMAP");
            mat.DisableKeyword("_EMISSION");
            mat.SetColor("_EmissionColor", Color.black);
            mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            mat.SetFloat("_Metallic", 0f);
            mat.SetFloat("_Smoothness", 0.5f);
            mat.SetFloat("_BumpScale", 1f);

            if (matName.EndsWith("_pbr", StringComparison.Ordinal))
            {
                string prefix = matName.Substring(0, matName.Length - 4);
                string diffPath = $"{texDir}/{prefix}_basecolor.jpg";
                string norPath = $"{texDir}/{prefix}_normal.jpg";
                string maskPath = $"{texDir}/{prefix}_mask.png";
                if (File.Exists(diffPath))
                {
                    ConfigureTexture(diffPath, false, false);
                    mat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(diffPath));
                }
                if (File.Exists(norPath))
                {
                    ConfigureTexture(norPath, true, false);
                    mat.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(norPath));
                    mat.SetFloat("_BumpScale", 1f);
                    mat.EnableKeyword("_NORMALMAP");
                }
                if (File.Exists(maskPath))
                {
                    ConfigureTexture(maskPath, false, true);
                    mat.SetTexture("_MetallicGlossMap", AssetDatabase.LoadAssetAtPath<Texture2D>(maskPath));
                    mat.SetFloat("_Metallic", 1f);
                    mat.SetFloat("_Smoothness", 1f);
                    mat.SetFloat("_SmoothnessTextureChannel", 0f);
                    mat.EnableKeyword("_METALLICSPECGLOSSMAP");
                }
            }
            else
            {
                Color color = src.HasProperty("_Color") ? src.GetColor("_Color") : Color.white;
                float gloss = src.HasProperty("_Glossiness") ? src.GetFloat("_Glossiness") : 0.5f;
                float metallic = src.HasProperty("_Metallic") ? src.GetFloat("_Metallic") : 0f;
                string lower = matName.ToLowerInvariant();

                if (lower.Contains("glass"))
                {
                    mat.SetColor("_BaseColor", new Color(color.r, color.g, color.b, 0.28f));
                    mat.SetFloat("_Metallic", 0.05f);
                    mat.SetFloat("_Smoothness", 0.95f);
                    mat.SetFloat("_Surface", 1f);
                    mat.SetFloat("_Blend", 0f);
                    mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                    mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                    mat.SetFloat("_SrcBlendAlpha", 1f);
                    mat.SetFloat("_DstBlendAlpha", 10f);
                    mat.SetFloat("_ZWrite", 0f);
                    mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                    mat.SetOverrideTag("RenderType", "Transparent");
                    mat.renderQueue = (int)RenderQueue.Transparent;
                    mat.SetShaderPassEnabled("ShadowCaster", false);
                }
                else
                {
                    mat.SetColor("_BaseColor", color);
                    mat.SetFloat("_Smoothness", Mathf.Clamp01(gloss));
                    if (lower.Contains("steel") || lower.Contains("metal")) metallic = Mathf.Max(metallic, 0.65f);
                    mat.SetFloat("_Metallic", Mathf.Clamp01(metallic));

                    if (lower.Contains("glow") || lower.Contains("lamp") || lower.Contains("screen"))
                    {
                        Color emission = src.HasProperty("_EmissionColor")
                            ? src.GetColor("_EmissionColor")
                            : Color.black;
                        if (emission.maxColorComponent < 0.02f)
                        {
                            float strength = lower.Contains("glow") ? 2.8f : 1.6f;
                            emission = color * strength;
                        }
                        mat.SetColor("_EmissionColor", emission);
                        mat.EnableKeyword("_EMISSION");
                        mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.BakedEmissive;
                    }
                }
            }

            mat.enableInstancing = true;
            EditorUtility.SetDirty(mat);
            AssetDatabase.SaveAssetIfDirty(mat);
            return mat;
        }

        static GameObject PlaceGrab3DProp(Transform parent, string name, string id,
            Vector3 groundCenter, float yawDeg, float scale, bool castShadows = true)
        {
            return PlaceGrab3DPropScaled(parent, name, id, groundCenter, yawDeg,
                Vector3.one * scale, castShadows);
        }

        static GameObject PlaceGrab3DPropScaled(Transform parent, string name, string id,
            Vector3 groundCenter, float yawDeg, Vector3 scale, bool castShadows = true)
        {
            EnsureGrab3DProps();
            string prefabPath = $"{PropsDir}/Grab3D/{id}/{id}.prefab";
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab == null)
            {
                Debug.LogWarning($"[Factory] 缺少 Grab3D 预制体 {prefabPath}");
                return null;
            }

            // Grab3D 的 FBX 根节点带 -90° 轴向转换旋转，摆摆放变换放在外层容器上。
            var container = new GameObject(name);
            container.transform.SetParent(parent, false);
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            instance.name = name + "_Model";
            instance.transform.SetParent(container.transform, false);

            container.transform.localPosition = Vector3.zero;
            container.transform.localRotation = Quaternion.Euler(0f, yawDeg, 0f);
            container.transform.localScale = scale;

            Bounds bounds = CalculateRenderBounds(container);
            container.transform.position += new Vector3(
                groundCenter.x - bounds.center.x,
                groundCenter.y - bounds.min.y,
                groundCenter.z - bounds.center.z);

            if (!castShadows)
            {
                foreach (Renderer r in container.GetComponentsInChildren<Renderer>(true))
                {
                    r.shadowCastingMode = ShadowCastingMode.Off;
                }
            }
            return container;
        }

        static float BuildGrab3DProps(Transform parent, FactoryMaterials materials)
        {
            EnsureGrab3DProps();
            var root = new GameObject("Grab3DProps");
            root.transform.SetParent(parent, false);
            float triangles = 0f;

            // ---------- 南墙卷帘门（适配 5.0 × 4.6 m 门洞）
            PlaceGrab3DPropScaled(root.transform, "RollerShutterDoor", "roller-shutter-door",
                new Vector3(-5f, 0f, -8.85f), 0f, new Vector3(1.0f, 0.875f, 1.0f));
            triangles += 11918;

            // ---------- 叉车（装卸区，车头朝北/作业区）
            PlaceGrab3DProp(root.transform, "Forklift", "forklift",
                new Vector3(-2.9f, 0f, -7.20f), 0f, 0.75f);
            triangles += 22104;

            // ---------- 加工中心（东侧，正面朝西）
            PlaceGrab3DProp(root.transform, "CncMachine", "cnc-machine",
                new Vector3(10.55f, 0f, 2.95f), -90f, 1f);
            triangles += 16836;

            // ---------- 北墙配电柜 ×2
            PlaceGrab3DProp(root.transform, "ElectricalCabinetA", "electrical-cabinet",
                new Vector3(-7.50f, 0f, 8.36f), 180f, 1f);
            PlaceGrab3DProp(root.transform, "ElectricalCabinetB", "electrical-cabinet",
                new Vector3(-6.10f, 0f, 8.36f), 180f, 1f);
            triangles += 2 * 10988;

            // ---------- 北墙设备列：液压机、焊机、工业控制台
            PlaceGrab3DProp(root.transform, "HydraulicPress", "hydraulic-press",
                new Vector3(-7.80f, 0f, 7.15f), 180f, 1f);
            PlaceGrab3DProp(root.transform, "WeldingMachine", "welding-machine",
                new Vector3(-5.30f, 0f, 7.35f), 180f, 1f);
            PlaceGrab3DProp(root.transform, "IndustrialControlPanel", "industrial-control-panel",
                new Vector3(-3.80f, 0f, 7.35f), 0f, 1f);
            triangles += 18880 + 18906 + 17796;

            // ---------- 西侧车床
            PlaceGrab3DProp(root.transform, "LatheMachine", "lathe-machine",
                new Vector3(-8.20f, 0f, 2.55f), 180f, 1f);
            triangles += 19764;

            // ---------- 东侧落地工业风扇与电缆盘
            PlaceGrab3DProp(root.transform, "IndustrialFan", "industrial-fan",
                new Vector3(10.95f, 0f, -4.90f), -90f, 0.85f);
            PlaceGrab3DProp(root.transform, "CableSpool", "cable-spool",
                new Vector3(-8.80f, 0f, -1.10f), 0f, 1f);
            triangles += 18692 + 19716;

            // ---------- 油桶、桶堆、金属箱、储物箱、货盘货箱
            PlaceGrab3DProp(root.transform, "OilDrumA", "oil-drum",
                new Vector3(-9.40f, 0f, -6.30f), 10f, 1f);
            PlaceGrab3DProp(root.transform, "OilDrumB", "oil-drum",
                new Vector3(-8.75f, 0f, -6.85f), 35f, 1f);
            PlaceGrab3DProp(root.transform, "CargoNetA", "cargo-net",
                new Vector3(-6.20f, 0f, -4.60f), 12f, 1f);
            PlaceGrab3DProp(root.transform, "MetalCrate", "metal-crate",
                new Vector3(-6.20f, 0f, -3.20f), -8f, 1f);
            PlaceGrab3DProp(root.transform, "StorageBoxNorth", "storage-box",
                new Vector3(9.00f, 0f, 7.45f), 6f, 1f);
            PlaceGrab3DProp(root.transform, "CargoNetNorth", "cargo-net",
                new Vector3(10.45f, 0f, 7.15f), -10f, 1f);
            triangles += 6800 * 2 + 18736 * 2 + 10194 + 9968;

            // ---------- 北墙空压机旁压力表
            PlaceGrab3DProp(root.transform, "AirPressureGauge", "pressure-gauge",
                new Vector3(-9.30f, 1.75f, 8.63f), 180f, 1.3f);
            triangles += 9826;

            return triangles;
        }
    }
}
