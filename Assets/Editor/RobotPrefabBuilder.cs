using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace RoboSim.EditorTools
{
    /// <summary>
    /// 由机型配置 JSON 与 FBX 网格构建 Prefab（可视层 + 碰撞体），并统一 FBX 导入设置。
    ///
    /// 坐标系约定：配置里的 origin 为 URDF 的 Z-up 右手系（米），Prefab 内使用
    /// Unity 的 Y-up 左手系，映射为 (x, y, z) -> (x, z, -y)。该映射是纯旋转，
    /// 与网格转换（Tools/blender_mesh2fbx.py）保持一致，因此模型不会左右翻转。
    /// </summary>
    public static class RobotPrefabBuilder
    {
        const float ColliderExpandMeters = 0.003f;
        const float CapsuleRatioThreshold = 1.6f;

        [Serializable]
        public class JointDto
        {
            public int index;
            public string name;
            public float[] origin_xyz;
            public float[] origin_rpy;
            public float[] axis;
            public float min_deg;
            public float max_deg;
        }

        [Serializable]
        public class LinkDto
        {
            public int index;
            public string name;
        }

        [Serializable]
        public class ToolDto
        {
            public float[] flange_to_tcp_xyz;
            public float[] flange_to_tcp_rpy;
        }

        [Serializable]
        public class ModelDto
        {
            public string model_id;
            public string display_name;
            public JointDto[] joints;
            public LinkDto[] links;
            public ToolDto tool;
        }

        sealed class ModelTarget
        {
            public string Name;
            public string ConfigPath;
            /// <summary>白底图的乘法调色系数；1 表示保持贴图原色。</summary>
            public Color BodyTint;
            public Color DarkTint;
        }

        static readonly ModelTarget[] Targets =
        {
            new ModelTarget
            {
                Name = "IRB1200",
                ConfigPath = "Assets/Robots/IRB1200/irb1200_5_90.json",
                BodyTint = Color.white,
                DarkTint = Color.white,
            },
            new ModelTarget
            {
                Name = "IRB2600",
                ConfigPath = "Assets/Robots/IRB2600/irb2600_12_165.json",
                // ABB 橙 (0.80, 0.33, 0.06) ÷ 白底图均值 0.855：sRGB 域近似等于直接相乘。
                BodyTint = new Color(0.936f, 0.386f, 0.070f),
                DarkTint = Color.white,
            },
        };

        [MenuItem("Tools/Robots/Build Robot Prefabs")]
        public static void BuildAll()
        {
            CloseEmptyUntitledScenes();
            ConfigureImporters();
            CreateMaterials();
            foreach (ModelTarget target in Targets)
            {
                BuildOne(target);
            }
            RobotColliderExporter.ExportAll();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[M01] 机型 Prefab 构建完成");
        }

        /// <summary>关掉编辑器里残留的空未命名场景，否则无法再以叠加方式新建场景。</summary>
        static void CloseEmptyUntitledScenes()
        {
            for (int i = SceneManager.sceneCount - 1; i >= 0; i--)
            {
                Scene scene = SceneManager.GetSceneAt(i);
                if (string.IsNullOrEmpty(scene.path) && scene.rootCount == 0 && SceneManager.sceneCount > 1)
                {
                    EditorSceneManager.CloseScene(scene, true);
                }
            }

            if (!string.IsNullOrEmpty(SceneManager.GetActiveScene().path)) return;
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                Scene scene = SceneManager.GetSceneAt(i);
                if (!string.IsNullOrEmpty(scene.path))
                {
                    SceneManager.SetActiveScene(scene);
                    return;
                }
            }
        }

        /// <summary>关闭材质/动画导入与网格压缩，避免精度损失与多余资源。</summary>
        static void ConfigureImporters()
        {
            foreach (ModelTarget target in Targets)
            {
                string dir = $"Assets/Robots/{target.Name}/Meshes";
                if (!Directory.Exists(dir)) continue;
                foreach (string file in Directory.GetFiles(dir, "*.fbx"))
                {
                    string path = file.Replace('\\', '/');
                    if (!(AssetImporter.GetAtPath(path) is ModelImporter importer)) continue;
                    importer.materialImportMode = ModelImporterMaterialImportMode.None;
                    importer.meshCompression = ModelImporterMeshCompression.Off;
                    importer.importNormals = ModelImporterNormals.Import;
                    importer.animationType = ModelImporterAnimationType.None;
                    importer.isReadable = false;
                    importer.SaveAndReimport();
                }
            }
        }

        static void CreateMaterials()
        {
            Shader lit = Shader.Find("IRB/HDRP Standard/Lit");
            if (lit == null)
            {
                Debug.LogError("[M01] 找不到 IRB/HDRP Standard/Lit，材质会显示为紫色");
                return;
            }

            const string texDir = "Assets/Robots/Common/Textures";
            Texture2D bodyBase = LoadTexture($"{texDir}/RobotBody_BaseMap.png");
            Texture2D bodyNormal = LoadTexture($"{texDir}/RobotBody_NormalMap.png");
            Texture2D bodyMask = LoadTexture($"{texDir}/RobotBody_MaskMap.png");
            Texture2D darkBase = LoadTexture($"{texDir}/RobotDark_BaseMap.png");
            Texture2D darkNormal = LoadTexture($"{texDir}/RobotDark_NormalMap.png");
            Texture2D darkMask = LoadTexture($"{texDir}/RobotDark_MaskMap.png");
            if (bodyBase == null || bodyNormal == null || bodyMask == null
                || darkBase == null || darkNormal == null || darkMask == null)
            {
                Debug.LogError($"[M01] PBR 贴图缺失，检查 {texDir}（先跑 Tools/pbr_texture_pipeline.py）");
                return;
            }

            foreach (ModelTarget target in Targets)
            {
                string dir = $"Assets/Robots/{target.Name}/Materials";
                Directory.CreateDirectory(dir);
                CreateMaterial(lit, $"{dir}/{target.Name}_Body.mat", target.BodyTint,
                    bodyBase, bodyNormal, bodyMask, 0.35f);
                CreateMaterial(lit, $"{dir}/{target.Name}_Dark.mat", target.DarkTint,
                    darkBase, darkNormal, darkMask, 0.30f);
            }
        }

        static Texture2D LoadTexture(string path)
        {
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        static void CreateMaterial(Shader shader, string path, Color tint,
            Texture baseMap, Texture normalMap, Texture maskMap, float normalScale)
        {
            // 原地更新而不是删除重建：删除会换掉 GUID，已引用它的 Prefab 会变成空材质（洋红）。
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(shader) { name = Path.GetFileNameWithoutExtension(path) };
                AssetDatabase.CreateAsset(material, path);
            }

            material.shader = shader;
            material.SetTexture("_BaseMap", baseMap);
            material.SetTexture("_NormalMap", normalMap);
            material.SetTexture("_MaskMap", maskMap);
            material.SetColor("_BaseColor", tint);
            // MaskMap 里存的是绝对值：着色器按 metallic = mask.r * _Metallic、
            // smoothness = mask.a * _Smoothness 取样，两个系数因此固定为 1，避免二次衰减。
            material.SetFloat("_Metallic", 1f);
            material.SetFloat("_Smoothness", 1f);
            material.SetFloat("_OcclusionStrength", 1f);
            material.SetFloat("_NormalScale", normalScale);
            material.SetFloat("_Transmission", 0f);
            material.SetFloat("_ClearCoatMask", 0f);
            material.SetFloat("_ClearCoatSmoothness", 0f);
            EditorUtility.SetDirty(material);
        }

        static void BuildOne(ModelTarget target)
        {
            Scene tempScene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            SceneManager.SetActiveScene(tempScene);

            try
            {
                var model = JsonUtility.FromJson<ModelDto>(File.ReadAllText(target.ConfigPath));
                if (model == null || model.joints == null || model.joints.Length != 6)
                {
                    throw new InvalidOperationException($"{target.ConfigPath} 的 joints 不是 6 个");
                }

                Material body = AssetDatabase.LoadAssetAtPath<Material>(
                    $"Assets/Robots/{target.Name}/Materials/{target.Name}_Body.mat");
                Material dark = AssetDatabase.LoadAssetAtPath<Material>(
                    $"Assets/Robots/{target.Name}/Materials/{target.Name}_Dark.mat");
                if (body == null || dark == null)
                {
                    throw new InvalidOperationException($"{target.Name} 材质缺失，先创建材质再构建 Prefab");
                }

                var root = new GameObject(target.Name);
                AddLinkVisual(root.transform, target, "base", body, out int triangles);
                int totalTriangles = triangles;

                Transform parent = root.transform;
                for (int i = 0; i < 6; i++)
                {
                    JointDto joint = model.joints[i];
                    if (joint.index != i)
                    {
                        throw new InvalidOperationException($"joints[{i}].index 应为 {i}，实际 {joint.index}");
                    }

                    var jointNode = new GameObject($"J{i + 1}");
                    jointNode.transform.SetParent(parent, false);
                    jointNode.transform.localPosition = ToUnity(joint.origin_xyz);
                    jointNode.transform.localRotation = Quaternion.identity;

                    AddLinkVisual(jointNode.transform, target, $"link{i + 1}",
                        i < 3 ? body : dark, out int linkTriangles);
                    totalTriangles += linkTriangles;
                    parent = jointNode.transform;
                }

                var tcp = new GameObject("TcpAnchor");
                tcp.transform.SetParent(parent, false);
                tcp.transform.localPosition = model.tool?.flange_to_tcp_xyz != null
                    ? ToUnity(model.tool.flange_to_tcp_xyz)
                    : Vector3.zero;

                string prefabPath = $"Assets/Robots/{target.Name}/{target.Name}.prefab";
                PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
                Debug.Log($"[M01] {target.Name}: 6 关节，{totalTriangles} 三角面 -> {prefabPath}");
            }
            finally
            {
                EditorSceneManager.CloseScene(tempScene, true);
            }
        }

        /// <summary>URDF(Z-up, 右手) -> Unity(Y-up, 左手) 的纯旋转映射。</summary>
        static Vector3 ToUnity(float[] xyz)
        {
            return new Vector3(xyz[0], xyz[2], -xyz[1]);
        }

        static void AddLinkVisual(Transform parent, ModelTarget target, string meshName,
            Material material, out int triangles)
        {
            string fbxPath = $"Assets/Robots/{target.Name}/Meshes/{meshName}.fbx";
            var source = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
            if (source == null)
            {
                throw new FileNotFoundException($"缺少网格：{fbxPath}");
            }

            MeshFilter sourceFilter = source.GetComponentInChildren<MeshFilter>(true);
            Mesh mesh = sourceFilter.sharedMesh;
            triangles = mesh.triangles.Length / 3;

            var visual = new GameObject(mesh.name, typeof(MeshFilter), typeof(MeshRenderer));
            visual.transform.SetParent(parent, false);
            visual.GetComponent<MeshFilter>().sharedMesh = mesh;

            var renderer = visual.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.On;

            AddFittedCollider(visual, mesh.bounds);
        }

        /// <summary>按包围盒生成长条用 Capsule、其余用 Box；不使用 MeshCollider（AR-06）。</summary>
        static void AddFittedCollider(GameObject host, Bounds bounds)
        {
            Vector3 size = bounds.size + Vector3.one * (ColliderExpandMeters * 2f);
            var dims = new[] { size.x, size.y, size.z };
            Array.Sort(dims);

            if (dims[2] / dims[1] >= CapsuleRatioThreshold)
            {
                int axis = size.x >= size.y && size.x >= size.z ? 0 : (size.y >= size.z ? 1 : 2);
                var capsule = host.AddComponent<CapsuleCollider>();
                capsule.center = bounds.center;
                capsule.direction = axis;
                capsule.radius = Mathf.Max(size[(axis + 1) % 3], size[(axis + 2) % 3]) * 0.5f;
                capsule.height = Mathf.Max(size[axis], capsule.radius * 2f);
            }
            else
            {
                var box = host.AddComponent<BoxCollider>();
                box.center = bounds.center;
                box.size = size;
            }
        }
    }
}
