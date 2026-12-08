/// <summary>
/// Shiny SSRR - Screen Space Reflections for URP - (c) 2021-2022 Kronnect
/// </summary>

using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace ShinySSRR {

    public class ShinySSRR : ScriptableRendererFeature {

        class SSRPass : ScriptableRenderPass {

            enum Pass {
                CopyExact = 0,
                SSRSurf = 1,
                Resolve = 2,
                BlurHoriz = 3,
                BlurVert = 4,
                Debug = 5,
                Combine = 6,
                CombineWithCompare = 7,
                GBuffPass = 8,
                Copy = 9,
                TemporalAccum = 10,
                DebugDepth = 11,
                DebugNormals = 12,
                CopyDepth = 13
            }

            const string SHINY_CBUFNAME = "Shiny_SSRR";
            const float GOLDEN_RATIO = 0.618033989f;
            ScriptableRenderer renderer;
            Material sMat;
            Texture noiseTex;
            ShinyScreenSpaceRaytracedReflections settings;
            ShinySSRR ssrFeature;
            readonly Plane[] frustumPlanes = new Plane[6];
            const int MIP_COUNT = 5;
            int[] rtPyramid;
            readonly Dictionary<Camera, RenderTexture> prevs = new Dictionary<Camera, RenderTexture>();
            Texture2D metallicGradientTex, smoothnessGradientTex;

            public bool Setup(ScriptableRenderer renderer, ShinySSRR ssrFeature) {

                settings = VolumeManager.instance.stack.GetComponent<ShinyScreenSpaceRaytracedReflections>();
                if (settings == null || !settings.IsActive()) return false;
                this.ssrFeature = ssrFeature;
                this.renderer = renderer;
                this.renderPassEvent = ssrFeature.renderPassEvent;
                if (sMat == null) {
                    Shader shader = Shader.Find("Hidden/Kronnect/SSR_URP");
                    sMat = CoreUtils.CreateEngineMaterial(shader);
                }
                if (noiseTex == null) {
                    noiseTex = Resources.Load<Texture>("SSR/blueNoiseSSR64");
                }
                sMat.SetTexture(ShaderParams.NoiseTex, noiseTex);

                // set global settings
                sMat.SetVector(ShaderParams.SSRSettings2, new Vector4(settings.jitter.value, settings.contactHardening.value + 0.0001f, settings.reflectionsMultiplier.value, 0));
                sMat.SetVector(ShaderParams.SSRSettings4, new Vector4(settings.separationPos.value, settings.reflectionsMinIntensity.value, settings.reflectionsMaxIntensity.value, settings.specularSoftenPower.value));
                sMat.SetVector(ShaderParams.SSRBlurStrength, new Vector4(settings.blurStrength.value.x, settings.blurStrength.value.y, settings.vignetteSize.value, settings.vignettePower.value));
                sMat.SetVector(ShaderParams.SSRSettings5, new Vector4(settings.thicknessFine.value * settings.thickness.value, settings.smoothnessThreshold.value, 0, 0));
                if (settings.specularControl.value) {
                    sMat.EnableKeyword(ShaderParams.SKW_DENOISE);
                } else {
                    sMat.DisableKeyword(ShaderParams.SKW_DENOISE);
                }
                sMat.SetFloat(ShaderParams.MinimumBlur, settings.minimumBlur.value);
                sMat.SetInt(ShaderParams.StencilValue, settings.stencilValue.value);
                sMat.SetInt(ShaderParams.StencilCompareFunction, settings.stencilCheck.value ? (int)settings.stencilCompareFunction.value : (int)CompareFunction.Always);

                if (ssrFeature.useDeferred) {
                    if (settings.jitter.value > 0) {
                        sMat.EnableKeyword(ShaderParams.SKW_JITTER);
                    } else {
                        sMat.DisableKeyword(ShaderParams.SKW_JITTER);
                    }
                    if (settings.refineThickness.value) {
                        sMat.EnableKeyword(ShaderParams.SKW_REFINE_THICKNESS);
                    } else {
                        sMat.DisableKeyword(ShaderParams.SKW_REFINE_THICKNESS);
                    }
                    sMat.SetVector(ShaderParams.SSRSettings, new Vector4(settings.thickness.value, settings.sampleCount.value, settings.binarySearchIterations.value, settings.maxRayLength.value));
                    sMat.SetVector(ShaderParams.MaterialData, new Vector4(0, settings.fresnel.value, settings.fuzzyness.value + 1f, settings.decay.value));
                }

                if (settings.reflectionsWorkflow == ReflectionsWorkflow.MetallicAndSmoothness) {
                    sMat.EnableKeyword(ShaderParams.SKW_METALLIC_WORKFLOW);
                    UpdateGradientTextures();
                } else {
                    sMat.DisableKeyword(ShaderParams.SKW_METALLIC_WORKFLOW);
                }

                if (rtPyramid == null || rtPyramid.Length != MIP_COUNT) {
                    rtPyramid = new int[MIP_COUNT];
                    for (int k = 0; k < rtPyramid.Length; k++) {
                        rtPyramid[k] = Shader.PropertyToID("_BlurRTMip" + k);
                    }
                }

                return true;
            }


            void UpdateGradientTextures() {
                UpdateGradientTexture(ref metallicGradientTex, settings.reflectionsIntensityCurve.value, ref ShinyScreenSpaceRaytracedReflections.metallicGradientCachedId);
                UpdateGradientTexture(ref smoothnessGradientTex, settings.reflectionsSmoothnessCurve.value, ref ShinyScreenSpaceRaytracedReflections.smoothnessGradientCachedId);
                Shader.SetGlobalTexture(ShaderParams.MetallicGradientTex, metallicGradientTex);
                Shader.SetGlobalTexture(ShaderParams.SmoothnessGradientTex, smoothnessGradientTex);
            }

            Color[] colors;
            void UpdateGradientTexture(ref Texture2D tex, AnimationCurve curve, ref float cachedId) {
                if (colors == null || colors.Length != 256) {
                    colors = new Color[256];
                    cachedId = -1;
                }
                if (tex == null) {
                    tex = new Texture2D(256, 1, TextureFormat.RHalf, false, true);
                    cachedId = -1;
                }
                // quick test, evaluate 3 curve points
                float sum = curve.Evaluate(0) + curve.Evaluate(0.5f) + curve.Evaluate(1f) + 1;
                if (sum == cachedId) return;
                cachedId = sum;

                for (int k = 0; k < 256; k++) {
                    float t = (float)k / 255;
                    float v = curve.Evaluate(t);
                    colors[k].r = v;
                }

                tex.SetPixels(colors);
                tex.Apply();
            }



            public override void Configure(CommandBuffer cmd, RenderTextureDescriptor cameraTextureDescriptor) {
#if UNITY_2021_3_OR_NEWER
                if (settings.temporalFilter.value) {
                    ConfigureInput(ScriptableRenderPassInput.Depth | ScriptableRenderPassInput.Motion);
                } else
#endif
                {
                    ConfigureInput(ScriptableRenderPassInput.Depth);
                }
            }

            public override void Execute(ScriptableRenderContext context, ref RenderingData renderingData) {

                Camera cam = renderingData.cameraData.camera;

                // ignore SceneView depending on setting
                if (cam.cameraType == CameraType.SceneView) {
                    if (!settings.showInSceneView.value) return;
                } else {
                    // ignore any camera other than GameView
                    if (cam.cameraType != CameraType.Game) return;
                }

                RenderTextureDescriptor sourceDesc = renderingData.cameraData.cameraTargetDescriptor;
                sourceDesc.colorFormat = settings.lowPrecision.value ? RenderTextureFormat.ARGB32 : RenderTextureFormat.ARGBHalf;
                sourceDesc.width /= settings.downsampling.value;
                sourceDesc.height /= settings.downsampling.value;
                sourceDesc.msaaSamples = 1;

                float goldenFactor = GOLDEN_RATIO;
                if (settings.animatedJitter.value) {
                    goldenFactor *= (Time.frameCount % 480);
                }
                Shader.SetGlobalVector(ShaderParams.SSRSettings3, new Vector4(sourceDesc.width, sourceDesc.height, goldenFactor, settings.downsampling.value > 1 ? settings.depthBias.value : 0.01f));

                CommandBuffer cmd = null;
#if UNITY_2022_2_OR_NEWER
                RTHandle source = renderer.cameraColorTargetHandle;
#else
                RenderTargetIdentifier source = renderer.cameraColorTarget;
#endif

                bool useReflectionsScripts = true;
                int count = Reflections.instances.Count;

                if (ssrFeature.useDeferred) {
                    useReflectionsScripts = settings.useReflectionsScripts.value;

                    // init command buffer
                    cmd = CommandBufferPool.Get(SHINY_CBUFNAME);

                    ComputeDepth(cmd, sourceDesc);

                    // pass UNITY_MATRIX_V
                    sMat.SetMatrix(ShaderParams.WorldToViewDir, cam.worldToCameraMatrix);

                    // prepare ssr target
                    cmd.GetTemporaryRT(ShaderParams.RayCast, sourceDesc, FilterMode.Point);
                    if (count > 0 && useReflectionsScripts) {
                        cmd.SetRenderTarget(ShaderParams.RayCast);
                        cmd.ClearRenderTarget(true, false, new Color(0, 0, 0, 0));
                    }

                    // raytrace using gbuffers
                    FullScreenBlit(cmd, source, ShaderParams.RayCast, Pass.GBuffPass);

                }

                // early exit if no reflection objects
                if (count == 0 && !ssrFeature.useDeferred) return;

                if (count > 0 && useReflectionsScripts) {
                    bool firstSSR = !ssrFeature.useDeferred;

                    GeometryUtility.CalculateFrustumPlanes(cam, frustumPlanes);

                    for (int k = 0; k < count; k++) {
                        Reflections go = Reflections.instances[k];
                        if (go == null) continue;
                        int rendererCount = go.ssrRenderers.Count;
                        for (int j = 0; j < rendererCount; j++) {
                            Reflections.SSR_Renderer ssrRenderer = go.ssrRenderers[j];

                            if (Reflections.needUpdateMaterials) {
                                ssrRenderer.CheckMaterialChanges(sMat);
                                ssrRenderer.UpdateMaterialProperties(go, settings);
                            }

                            Renderer goRenderer = ssrRenderer.renderer;
                            if (goRenderer == null || !goRenderer.isVisible) continue;

                            // if object is part of static batch, check collider bounds (if existing)
                            if (goRenderer.isPartOfStaticBatch) {
                                if (ssrRenderer.hasStaticBounds) {
                                    // check artifically computed bounds
                                    if (!GeometryUtility.TestPlanesAABB(frustumPlanes, ssrRenderer.staticBounds)) continue;
                                } else if (ssrRenderer.collider != null) {
                                    // check if object is visible by current camera using collider bounds
                                    if (!GeometryUtility.TestPlanesAABB(frustumPlanes, ssrRenderer.collider.bounds)) continue;
                                }
                            } else {
                                // check if object is visible by current camera using renderer bounds
                                if (!GeometryUtility.TestPlanesAABB(frustumPlanes, goRenderer.bounds)) continue;
                            }

                            if (!ssrRenderer.isInitialized) {
                                ssrRenderer.Init(sMat);
                                ssrRenderer.UpdateMaterialProperties(go, settings);
                            }
#if UNITY_EDITOR
                        else if (!Application.isPlaying) {
                                ssrRenderer.CheckMaterialChanges(sMat);
                                ssrRenderer.UpdateMaterialProperties(go, settings);
                            }
#endif
                            if (ssrRenderer.exclude) continue;

                            if (firstSSR) {
                                firstSSR = false;

                                // init command buffer
                                cmd = CommandBufferPool.Get(SHINY_CBUFNAME);

                                ComputeDepth(cmd, sourceDesc);

                                // prepare ssr target
                                cmd.GetTemporaryRT(ShaderParams.RayCast, sourceDesc, FilterMode.Point);
                                cmd.SetRenderTarget(ShaderParams.RayCast, 0, CubemapFace.Unknown, -1);
                                cmd.ClearRenderTarget(true, true, new Color(0, 0, 0, 0));
                            }
                            for (int s = 0; s < ssrRenderer.ssrMaterials.Length; s++) {
                                if (go.subMeshMask <= 0 || ((1 << s) & go.subMeshMask) != 0) {
                                    Material ssrMat = ssrRenderer.ssrMaterials[s];
                                    cmd.DrawRenderer(goRenderer, ssrMat, s, (int)Pass.SSRSurf);
                                }
                            }
                        }
                    }

                    Reflections.needUpdateMaterials = false;

                    if (firstSSR) return;
                }


                // Resolve reflections
                RenderTextureDescriptor copyDesc = sourceDesc;
                copyDesc.depthBufferBits = 0;

                cmd.GetTemporaryRT(ShaderParams.ReflectionsTex, copyDesc);
                FullScreenBlit(cmd, source, ShaderParams.ReflectionsTex, Pass.Resolve);
                RenderTargetIdentifier input = ShaderParams.ReflectionsTex;

#if UNITY_2021_3_OR_NEWER
                prevs.TryGetValue(cam, out RenderTexture prev);

                if (settings.temporalFilter.value) {

                    if (prev != null && (prev.width != copyDesc.width || prev.height != copyDesc.height)) {
                        prev.Release();
                        prev = null;
                    }

                    RenderTextureDescriptor acumDesc = copyDesc;
                    Pass acumPass = Pass.TemporalAccum;

                    if (prev == null) {
                        prev = new RenderTexture(acumDesc);
                        prev.Create();
                        prevs[cam] = prev;
                        acumPass = Pass.Copy;
                    }

                    sMat.SetFloat(ShaderParams.TemporalResponseSpeed, settings.temporalFilterResponseSpeed.value);
                    Shader.SetGlobalTexture(ShaderParams.PrevResolveNameId, prev);
                    cmd.GetTemporaryRT(ShaderParams.TempAcum, acumDesc, FilterMode.Bilinear);
                    FullScreenBlit(cmd, ShaderParams.ReflectionsTex, ShaderParams.TempAcum, acumPass);
                    FullScreenBlit(cmd, ShaderParams.TempAcum, prev, Pass.Copy); // do not use CopyExact as its fragment clamps color values - also, cmd.CopyTexture does not work correctly here
                    input = ShaderParams.TempAcum;
                } else if (prev != null) {
                    prev.Release();
                    DestroyImmediate(prev);
                }
#endif
                RenderTargetIdentifier reflectionsTex = input;

                // Pyramid blur
                int blurDownsampling = settings.blurDownsampling.value;
                copyDesc.width /= blurDownsampling;
                copyDesc.height /= blurDownsampling;
                for (int k = 0; k < MIP_COUNT; k++) {
                    copyDesc.width = Mathf.Max(2, copyDesc.width / 2);
                    copyDesc.height = Mathf.Max(2, copyDesc.height / 2);
                    cmd.GetTemporaryRT(rtPyramid[k], copyDesc, FilterMode.Bilinear);
                    cmd.GetTemporaryRT(ShaderParams.BlurRT, copyDesc, FilterMode.Bilinear);
                    FullScreenBlit(cmd, input, ShaderParams.BlurRT, Pass.BlurHoriz);
                    FullScreenBlit(cmd, ShaderParams.BlurRT, rtPyramid[k], Pass.BlurVert);
                    cmd.ReleaseTemporaryRT(ShaderParams.BlurRT);
                    input = rtPyramid[k];
                }

                // Output
                int finalPass;
                switch (settings.outputMode.value) {
                    case OutputMode.Final: finalPass = (int)Pass.Combine; break;
                    case OutputMode.SideBySideComparison: finalPass = (int)Pass.CombineWithCompare; break;
                    case OutputMode.DebugDepth: finalPass = (int)Pass.DebugDepth; break;
                    case OutputMode.DebugDeferredNormals: finalPass = (int)Pass.DebugNormals; break;
                    default:
                        finalPass = (int)Pass.Debug; break;
                }
                FullScreenBlit(cmd, reflectionsTex, source, (Pass)finalPass);

                if (settings.stopNaN.value) {
                    RenderTextureDescriptor nanDesc = renderingData.cameraData.cameraTargetDescriptor;
                    nanDesc.depthBufferBits = 0;
                    nanDesc.msaaSamples = 1;
                    cmd.GetTemporaryRT(ShaderParams.NaNBuffer, nanDesc);
                    FullScreenBlit(cmd, source, ShaderParams.NaNBuffer, Pass.CopyExact);
                    FullScreenBlit(cmd, ShaderParams.NaNBuffer, source, Pass.CopyExact);
                }

                // Clean up
                for (int k = 0; k < rtPyramid.Length; k++) {
                    cmd.ReleaseTemporaryRT(rtPyramid[k]);
                }
                cmd.ReleaseTemporaryRT(ShaderParams.ReflectionsTex);
                cmd.ReleaseTemporaryRT(ShaderParams.RayCast);
                cmd.ReleaseTemporaryRT(ShaderParams.DownscaledDepthRT);

                context.ExecuteCommandBuffer(cmd);

                CommandBufferPool.Release(cmd);
            }
			
            void ComputeDepth(CommandBuffer cmd, RenderTextureDescriptor desc)
            {
                //                rtDownDepth.width = Mathf.CeilToInt((float)rtDownDepth.width / downsamplingDepth);
                //                rtDownDepth.height = Mathf.CeilToInt((float)rtDownDepth.height / downsamplingDepth);
                desc.colorFormat = RenderTextureFormat.RHalf;
                desc.sRGB = false;
                cmd.GetTemporaryRT(ShaderParams.DownscaledDepthRT, desc, FilterMode.Point);
                FullScreenBlit(cmd, ShaderParams.DownscaledDepthRT, Pass.CopyDepth);

            }
			

            static Mesh _fullScreenMesh;

            Mesh fullscreenMesh {
                get {
                    if (_fullScreenMesh != null) {
                        return _fullScreenMesh;
                    }
                    float num = 1f;
                    float num2 = 0f;
                    Mesh val = new Mesh();
                    _fullScreenMesh = val;
                    _fullScreenMesh.SetVertices(new List<Vector3> {
            new Vector3 (-1f, -1f, 0f),
            new Vector3 (-1f, 1f, 0f),
            new Vector3 (1f, -1f, 0f),
            new Vector3 (1f, 1f, 0f)
        });
                    _fullScreenMesh.SetUVs(0, new List<Vector2> {
            new Vector2 (0f, num2),
            new Vector2 (0f, num),
            new Vector2 (1f, num2),
            new Vector2 (1f, num)
        });
                    _fullScreenMesh.SetIndices(new int[6] { 0, 1, 2, 2, 1, 3 }, (MeshTopology)0, 0, false);
                    _fullScreenMesh.UploadMeshData(true);
                    return _fullScreenMesh;
                }
            }

            void FullScreenBlit(CommandBuffer cmd, RenderTargetIdentifier destination, Pass pass) {
                cmd.SetRenderTarget(destination, 0, CubemapFace.Unknown, -1);
                cmd.DrawMesh(fullscreenMesh, Matrix4x4.identity, sMat, 0, (int)pass);
            }

            void FullScreenBlit(CommandBuffer cmd, RenderTargetIdentifier source, RenderTargetIdentifier destination, Pass pass) {
                cmd.SetRenderTarget(destination, 0, CubemapFace.Unknown, -1);
                cmd.SetGlobalTexture(ShaderParams.MainTex, source);
                cmd.DrawMesh(fullscreenMesh, Matrix4x4.identity, sMat, 0, (int)pass);
            }

            /// Cleanup any allocated resources that were created during the execution of this render pass.
            public override void FrameCleanup(CommandBuffer cmd) {
            }


            public void Cleanup() {
                CoreUtils.Destroy(sMat);
                if (prevs != null) {
                    foreach (RenderTexture rt in prevs.Values) {
                        if (rt != null) {
                            rt.Release();
                            DestroyImmediate(rt);
                        }
                    }
                    prevs.Clear();
                }
                CoreUtils.Destroy(metallicGradientTex);
                CoreUtils.Destroy(smoothnessGradientTex);
            }
        }

        public RenderPassEvent renderPassEvent = RenderPassEvent.AfterRenderingTransparents;
        [Tooltip("Use deferred g-buffers (requires deferred rendering in URP 12 or later)")]
        public bool useDeferred;


        SSRPass renderPass;
        public static bool installed;
        public static bool isDeferredActive;
        public static bool isEnabled = true;


        void OnDisable() {
            installed = false;
            if (renderPass != null) {
                renderPass.Cleanup();
            }
        }

        public override void Create() {
            if (renderPass == null) {
                renderPass = new SSRPass();
            }
        }


        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData) {
            installed = true;
            if (!isEnabled) return;
            isDeferredActive = useDeferred;

            if (!renderingData.postProcessingEnabled) return;

            if (renderPass.Setup(renderer, this)) {
                renderer.EnqueuePass(renderPass);
            }
        }

        /// <summary>
        /// Performs a refresh of the Reflections script and the materials used
        /// </summary>
        public void Refresh() {
            Reflections.needUpdateMaterials = true;
        }
    }

}
