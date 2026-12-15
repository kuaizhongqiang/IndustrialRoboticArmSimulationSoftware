using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace RoboSim.EditorTools
{
    /// <summary>
    /// 第三方 CC0 道具资产的导入与装配：为下载的模型生成 URP 材质与 Prefab，
    /// 并在厂房搭建时按统一约定摆放到场景中（底部贴地、中心对齐）。
    /// </summary>
    public static partial class FactoryBuilder
    {
        const string PropsDir = RootDir + "/Props";
        const string PolyHavenSourceDir = RootDir + "/ThirdParty/PolyHaven";

        static readonly string[] PolyHavenIds =
        {
            "steel_frame_shelves_01",
            "worn_metal_rack",
            "industrial_storage_cart",
            "metal_tool_chest",
            "old_drill_press",
            "old_military_compressor",
            "hand_truck",
            "wooden_crate_01",
            "wooden_crate_02",
            "industrial_pastic_container",
            "plastic_container",
            "mounted_fluorescent_lights",
            "metal_stool_03",
            "utility_box_01",
        };

        static bool _polyHavenPropsPrepared;

        public static void EnsurePolyHavenProps()
        {
            if (_polyHavenPropsPrepared) return;
            _polyHavenPropsPrepared = true;
            EnsureFolder(PropsDir);
            EnsureFolder(PropsDir + "/PolyHaven");
            foreach (string id in PolyHavenIds)
            {
                BuildPolyHavenProp(id);
            }
        }

        static void EnsureFolder(string path)
        {
            if (Directory.Exists(path)) return;
            Directory.CreateDirectory(path);
            AssetDatabase.ImportAsset(path);
        }

        static void BuildPolyHavenProp(string id)
        {
            string srcDir = $"{PolyHavenSourceDir}/{id}";
            string fbxPath = $"{srcDir}/{id}_1k.fbx";
            string diffPath = $"{srcDir}/{id}_diff_1k.jpg";
            string norPath = $"{srcDir}/{id}_nor_gl_1k.jpg";
            string dstDir = $"{PropsDir}/PolyHaven/{id}";
            EnsureFolder(dstDir);

            string maskPath = $"{dstDir}/{id}_mask.png";
            string aoPath = $"{dstDir}/{id}_ao.png";
            string matPath = $"{dstDir}/{id}_Mat.mat";
            string prefabPath = $"{dstDir}/{id}.prefab";

            if (!File.Exists(fbxPath) || !File.Exists(diffPath) || !File.Exists(norPath) ||
                !File.Exists(maskPath) || !File.Exists(aoPath))
            {
                Debug.LogWarning($"[Factory] 缺少 Poly Haven 资产文件，跳过 {id}");
                return;
            }

            ConfigureModelImporter(fbxPath);
            ConfigureTexture(diffPath, false, false);
            ConfigureTexture(norPath, true, false);
            ConfigureTexture(maskPath, false, true);
            ConfigureTexture(aoPath, false, true);

            Texture2D diff = AssetDatabase.LoadAssetAtPath<Texture2D>(diffPath);
            Texture2D nor = AssetDatabase.LoadAssetAtPath<Texture2D>(norPath);
            Texture2D mask = AssetDatabase.LoadAssetAtPath<Texture2D>(maskPath);
            Texture2D ao = AssetDatabase.LoadAssetAtPath<Texture2D>(aoPath);

            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null)
            {
                mat = new Material(lit) { name = id + "_Mat" };
                AssetDatabase.CreateAsset(mat, matPath);
            }

            mat.shader = lit;
            mat.SetColor("_BaseColor", Color.white);
            mat.SetTexture("_BaseMap", diff);
            mat.SetTextureScale("_BaseMap", Vector2.one);
            mat.SetTextureOffset("_BaseMap", Vector2.zero);
            mat.SetTexture("_BumpMap", nor);
            mat.SetFloat("_BumpScale", 1f);
            mat.EnableKeyword("_NORMALMAP");
            mat.SetTexture("_MetallicGlossMap", mask);
            mat.SetFloat("_Metallic", 1f);
            mat.SetFloat("_Smoothness", 1f);
            mat.SetFloat("_SmoothnessTextureChannel", 0f);
            mat.EnableKeyword("_METALLICSPECGLOSSMAP");
            mat.SetTexture("_OcclusionMap", ao);
            mat.SetFloat("_OcclusionStrength", 1f);
            mat.EnableKeyword("_OCCLUSIONMAP");
            mat.SetFloat("_Surface", 0f);
            mat.SetFloat("_ZWrite", 1f);
            mat.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.SetOverrideTag("RenderType", "Opaque");
            mat.renderQueue = -1;
            mat.enableInstancing = true;
            EditorUtility.SetDirty(mat);
            AssetDatabase.SaveAssetIfDirty(mat);

            GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
            if (model == null)
            {
                Debug.LogWarning($"[Factory] 无法加载模型 {fbxPath}");
                return;
            }

            GameObject instance = UnityEngine.Object.Instantiate(model);
            instance.name = id;
            foreach (MeshRenderer renderer in instance.GetComponentsInChildren<MeshRenderer>(true))
            {
                var mats = new Material[renderer.sharedMaterials.Length];
                for (int i = 0; i < mats.Length; i++) mats[i] = mat;
                renderer.sharedMaterials = mats;
                renderer.shadowCastingMode = ShadowCastingMode.On;
                renderer.receiveShadows = true;
            }
            ApplyPropStaticFlags(instance);
            PrefabUtility.SaveAsPrefabAsset(instance, prefabPath);
            UnityEngine.Object.DestroyImmediate(instance);
        }

        static void ConfigureModelImporter(string fbxPath)
        {
            if (!(AssetImporter.GetAtPath(fbxPath) is ModelImporter importer)) return;
            bool changed = false;
            if (!importer.generateSecondaryUV)
            {
                importer.generateSecondaryUV = true;
                changed = true;
            }
            if (importer.importAnimation)
            {
                importer.importAnimation = false;
                changed = true;
            }
            if (changed) importer.SaveAndReimport();
        }

        static void ConfigureTexture(string path, bool normalMap, bool linear)
        {
            if (!(AssetImporter.GetAtPath(path) is TextureImporter importer)) return;
            bool changed = false;
            TextureImporterType wantType = normalMap ? TextureImporterType.NormalMap : TextureImporterType.Default;
            if (importer.textureType != wantType) { importer.textureType = wantType; changed = true; }
            if (!normalMap && importer.sRGBTexture == linear) { importer.sRGBTexture = !linear; changed = true; }
            if (normalMap && importer.sRGBTexture) { importer.sRGBTexture = false; changed = true; }
            if (!importer.mipmapEnabled) { importer.mipmapEnabled = true; changed = true; }
            if (importer.maxTextureSize != 1024) { importer.maxTextureSize = 1024; changed = true; }
            if (importer.wrapMode != TextureWrapMode.Repeat) { importer.wrapMode = TextureWrapMode.Repeat; changed = true; }
            if (importer.anisoLevel != 4) { importer.anisoLevel = 4; changed = true; }
            if (importer.textureCompression != TextureImporterCompression.CompressedHQ)
            {
                importer.textureCompression = TextureImporterCompression.CompressedHQ;
                changed = true;
            }
            if (changed) importer.SaveAndReimport();
        }

        static void ApplyPropStaticFlags(GameObject root)
        {
            StaticEditorFlags flags = StaticEditorFlags.BatchingStatic
                                      | StaticEditorFlags.ReflectionProbeStatic
                                      | StaticEditorFlags.ContributeGI
                                      | StaticEditorFlags.OccluderStatic
                                      | StaticEditorFlags.OccludeeStatic;
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                GameObjectUtility.SetStaticEditorFlags(t.gameObject, flags);
            }
        }

        static string PolyHavenPrefabPath(string id)
        {
            return $"{PropsDir}/PolyHaven/{id}/{id}.prefab";
        }

        static Bounds CalculateRenderBounds(GameObject go)
        {
            Renderer[] renderers = go.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) return new Bounds(go.transform.position, Vector3.zero);
            Bounds bounds = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++) bounds.Encapsulate(renderers[i].bounds);
            return bounds;
        }

        /// <summary>实例化道具 Prefab，并把底部中心对齐到给定的地面坐标。</summary>
        static GameObject PlacePolyHavenProp(Transform parent, string name, string id,
            Vector3 groundCenter, float yawDeg, float scale, bool castShadows = true)
        {
            return PlacePolyHavenPropScaled(parent, name, id, groundCenter, yawDeg,
                Vector3.one * scale, castShadows);
        }

        static GameObject PlacePolyHavenPropScaled(Transform parent, string name, string id,
            Vector3 groundCenter, float yawDeg, Vector3 scale, bool castShadows = true)
        {
            EnsurePolyHavenProps();
            string prefabPath = PolyHavenPrefabPath(id);
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab == null)
            {
                Debug.LogWarning($"[Factory] 缺少道具预制体 {prefabPath}");
                return null;
            }

            // FBX 预制体根节点带有轴向转换旋转与单位缩放，必须用外层容器做摆放变换，不能覆盖根节点变换。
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
    }
}
