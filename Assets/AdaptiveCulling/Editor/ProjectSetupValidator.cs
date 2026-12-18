using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace AdaptiveCulling.EditorTools
{
    /// <summary>
    /// Checks that the project matches the experimental setup in Thesis Section 3.6.3
    /// (URP, Forward+, GPU Resident Drawer, GPU occlusion, frame timing stats) and can apply
    /// the recommended settings automatically.
    /// </summary>
    public sealed class ProjectSetupValidator : EditorWindow
    {
        private const string MenuPath = "Tools/Adaptive Culling/Validate Project Setup";

        // UniversalRendererData.m_RenderingMode values (Forward = 0, Deferred = 1, ForwardPlus = 2, DeferredPlus = 3).
        private const int RenderingModeForwardPlus = 2;
        private const int RenderingModeDeferredPlus = 3;

        private enum Status { Pass, Warning, Fail }

        private struct CheckResult
        {
            public Status status;
            public string title;
            public string detail;
        }

        private readonly List<CheckResult> _results = new List<CheckResult>();
        private Vector2 _scroll;

        [MenuItem(MenuPath, priority = 0)]
        public static void Open()
        {
            var window = GetWindow<ProjectSetupValidator>(true, "Adaptive Culling — Project Setup");
            window.minSize = new Vector2(560f, 420f);
            window.RunChecks();
        }

        private void OnGUI()
        {
            EditorGUILayout.LabelField("Experimental setup checks (Thesis Section 3.6.3)", EditorStyles.boldLabel);
            EditorGUILayout.Space();

            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            foreach (CheckResult result in _results)
            {
                MessageType type = result.status == Status.Pass ? MessageType.Info
                    : result.status == Status.Warning ? MessageType.Warning : MessageType.Error;
                string prefix = result.status == Status.Pass ? "✔ " : result.status == Status.Warning ? "! " : "✘ ";
                EditorGUILayout.HelpBox(prefix + result.title + (string.IsNullOrEmpty(result.detail) ? "" : "\n" + result.detail), type);
            }
            EditorGUILayout.EndScrollView();

            EditorGUILayout.Space();
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Re-run checks", GUILayout.Height(28f))) RunChecks();
                if (GUILayout.Button("Apply recommended settings", GUILayout.Height(28f)))
                {
                    ApplyRecommendedSettings();
                    RunChecks();
                }
            }
        }

        private void RunChecks()
        {
            _results.Clear();

            var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (urp == null)
            {
                Add(Status.Fail, "Universal Render Pipeline is not active",
                    "Assign a URP asset in Project Settings ▸ Graphics and ▸ Quality.");
                Repaint();
                return;
            }
            Add(Status.Pass, $"URP active ({urp.name})", null);

            int renderingMode = GetDefaultRendererRenderingMode(urp, out string rendererName);
            if (renderingMode == RenderingModeForwardPlus || renderingMode == RenderingModeDeferredPlus)
                Add(Status.Pass, $"Rendering path is Forward+/Deferred+ ({rendererName})", null);
            else if (renderingMode < 0)
                Add(Status.Warning, "Could not read the default renderer's rendering path", "Check manually: Universal Renderer ▸ Rendering Path = Forward+.");
            else
                Add(Status.Fail, $"Rendering path is not Forward+ ({rendererName})", "GPU occlusion culling requires Forward+ (or Deferred+).");

            if (urp.gpuResidentDrawerMode == GPUResidentDrawerMode.InstancedDrawing)
                Add(Status.Pass, "GPU Resident Drawer: Instanced Drawing", null);
            else
                Add(Status.Fail, "GPU Resident Drawer is disabled", "URP asset ▸ Rendering ▸ GPU Resident Drawer = Instanced Drawing.");

            if (urp.gpuResidentDrawerEnableOcclusionCullingInCameras)
                Add(Status.Pass, "GPU Occlusion enabled in the URP asset",
                    "Keep this enabled so the required GPU culling resources are included in builds; the controller turns it off at runtime when not selected.");
            else
                Add(Status.Fail, "GPU Occlusion disabled in the URP asset", "URP asset ▸ Rendering ▸ GPU Occlusion.");

            if (urp.useSRPBatcher) Add(Status.Pass, "SRP Batcher enabled", null);
            else Add(Status.Warning, "SRP Batcher disabled", "The GPU Resident Drawer works with SRP Batcher-compatible shaders.");

            CheckBatchRendererGroupStripping();

            if (PlayerSettings.enableFrameTimingStats) Add(Status.Pass, "Frame Timing Stats enabled", null);
            else Add(Status.Fail, "Frame Timing Stats disabled", "Player Settings ▸ Other Settings ▸ Frame Timing Stats (needed for CPU/GPU frame times).");

            if (QualitySettings.vSyncCount == 0) Add(Status.Pass, "V-Sync off (current quality level)", null);
            else Add(Status.Warning, "V-Sync on in the current quality level", "The benchmark runner disables V-Sync at runtime, but the Editor Game view will be capped.");

            ScriptingImplementation backend = PlayerSettings.GetScriptingBackend(NamedBuildTarget.Standalone);
            Add(backend == ScriptingImplementation.IL2CPP ? Status.Pass : Status.Warning,
                $"Standalone scripting backend: {backend}",
                backend == ScriptingImplementation.IL2CPP ? null : "IL2CPP is recommended for benchmark builds; whichever is used, keep it constant and report it.");

            int scenesInBuild = EditorBuildSettings.scenes.Length;
            Add(scenesInBuild > 1 ? Status.Pass : Status.Warning, $"Scenes in build: {scenesInBuild}",
                scenesInBuild > 1 ? null : "Run Tools ▸ Adaptive Culling ▸ Generate Benchmark Scenes.");

            Repaint();
        }

        // GraphicsSettings.m_BrgStripping stores BatchRendererGroupStrippingMode:
        // 0 = KeepIfEntitiesGraphics, 1 = StripAll, 2 = KeepAll (enum order in the Unity Scripting API).
        private const int BrgStrippingKeepAll = 2;

        private static SerializedProperty FindBrgStrippingProperty(out SerializedObject graphicsSettings)
        {
            graphicsSettings = null;
            Object[] assets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/GraphicsSettings.asset");
            if (assets == null || assets.Length == 0) return null;
            graphicsSettings = new SerializedObject(assets[0]);
            return graphicsSettings.FindProperty("m_BrgStripping");
        }

        private void CheckBatchRendererGroupStripping()
        {
            SerializedProperty property = FindBrgStrippingProperty(out _);
            if (property == null)
            {
                Add(Status.Warning, "Manual check: BatchRendererGroup Variants = Keep All",
                    "Project Settings ▸ Graphics ▸ Shader Stripping ▸ BatchRendererGroup Variants.");
                return;
            }

            if (property.intValue == BrgStrippingKeepAll)
                Add(Status.Pass, "BatchRendererGroup Variants: Keep All", null);
            else
                Add(Status.Fail, "BatchRendererGroup Variants are stripped",
                    "Project Settings ▸ Graphics ▸ Shader Stripping ▸ BatchRendererGroup Variants = Keep All. " +
                    "Otherwise the GPU Resident Drawer (and GPU occlusion) stops working in builds.");
        }

        private static int GetDefaultRendererRenderingMode(UniversalRenderPipelineAsset urp, out string rendererName)
        {
            rendererName = "unknown";
            var asset = new SerializedObject(urp);
            SerializedProperty list = asset.FindProperty("m_RendererDataList");
            SerializedProperty defaultIndex = asset.FindProperty("m_DefaultRendererIndex");
            if (list == null || defaultIndex == null || defaultIndex.intValue >= list.arraySize) return -1;

            Object rendererData = list.GetArrayElementAtIndex(defaultIndex.intValue).objectReferenceValue;
            if (rendererData == null) return -1;
            rendererName = rendererData.name;

            SerializedProperty mode = new SerializedObject(rendererData).FindProperty("m_RenderingMode");
            return mode != null ? mode.intValue : -1;
        }

        private static void ApplyRecommendedSettings()
        {
            var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (urp != null)
            {
                Undo.RecordObject(urp, "Adaptive Culling recommended settings");
                urp.gpuResidentDrawerMode = GPUResidentDrawerMode.InstancedDrawing;
                urp.gpuResidentDrawerEnableOcclusionCullingInCameras = true;
                urp.useSRPBatcher = true;
                EditorUtility.SetDirty(urp);

                var asset = new SerializedObject(urp);
                SerializedProperty list = asset.FindProperty("m_RendererDataList");
                SerializedProperty defaultIndex = asset.FindProperty("m_DefaultRendererIndex");
                if (list != null && defaultIndex != null && defaultIndex.intValue < list.arraySize)
                {
                    Object rendererData = list.GetArrayElementAtIndex(defaultIndex.intValue).objectReferenceValue;
                    if (rendererData != null)
                    {
                        var renderer = new SerializedObject(rendererData);
                        SerializedProperty mode = renderer.FindProperty("m_RenderingMode");
                        if (mode != null && mode.intValue != RenderingModeForwardPlus && mode.intValue != RenderingModeDeferredPlus)
                        {
                            mode.intValue = RenderingModeForwardPlus;
                            renderer.ApplyModifiedProperties();
                        }
                    }
                }
            }

            SerializedProperty brg = FindBrgStrippingProperty(out SerializedObject graphicsSettings);
            if (brg != null && brg.intValue != BrgStrippingKeepAll)
            {
                brg.intValue = BrgStrippingKeepAll;
                graphicsSettings.ApplyModifiedPropertiesWithoutUndo();
            }

            PlayerSettings.enableFrameTimingStats = true;
            QualitySettings.vSyncCount = 0;
            AssetDatabase.SaveAssets();
            Debug.Log("[AdaptiveCulling] Recommended project settings applied.");
        }

        private void Add(Status status, string title, string detail)
        {
            _results.Add(new CheckResult { status = status, title = title, detail = detail });
        }
    }
}
