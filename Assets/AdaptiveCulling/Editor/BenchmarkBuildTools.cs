using System.IO;
using System.Linq;
using AdaptiveCulling.Culling;
using AdaptiveCulling.EditorTools.SceneGeneration;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AdaptiveCulling.EditorTools
{
    /// <summary>Occlusion baking and standalone player builds for the benchmark (Thesis Section 3.7.3).</summary>
    internal static class BenchmarkBuildTools
    {
        private const string BuildFolder = "Builds/macOS";
        private const string ProductFileName = "AdaptiveCulling.app";

        // Umbra bake parameters, kept constant across scenes and reported in the thesis.
        private const float SmallestOccluder = 5f;
        private const float SmallestHole = 0.25f;
        private const float BackfaceThreshold = 100f;

        [MenuItem("Tools/Adaptive Culling/Bake Occlusion For Benchmark Scenes", priority = 40)]
        private static void BakeAllScenes()
        {
            if (EditorApplication.isPlaying)
            {
                EditorUtility.DisplayDialog("Adaptive Culling", "Exit Play mode first.", "OK");
                return;
            }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

            string[] paths = BenchmarkSceneGenerator.BenchmarkScenePaths().Where(File.Exists).ToArray();
            if (paths.Length == 0)
            {
                EditorUtility.DisplayDialog("Bake occlusion", "No generated benchmark scenes found. Generate them first.", "OK");
                return;
            }

            try
            {
                for (int i = 0; i < paths.Length; i++)
                {
                    EditorUtility.DisplayProgressBar("Baking occlusion", Path.GetFileNameWithoutExtension(paths[i]), i / (float)paths.Length);
                    Scene scene = EditorSceneManager.OpenScene(paths[i], OpenSceneMode.Single);
                    BakeOpenScene(scene);
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
        }

        [MenuItem("Tools/Adaptive Culling/Bake Occlusion For Open Scene", priority = 41)]
        private static void BakeCurrentScene()
        {
            BakeOpenScene(SceneManager.GetActiveScene());
        }

        private static void BakeOpenScene(Scene scene)
        {
            StaticOcclusionCulling.smallestOccluder = SmallestOccluder;
            StaticOcclusionCulling.smallestHole = SmallestHole;
            StaticOcclusionCulling.backfaceThreshold = BackfaceThreshold;

            bool success = StaticOcclusionCulling.Compute();
            foreach (CullingMethodController controller in Object.FindObjectsByType<CullingMethodController>(FindObjectsSortMode.None))
            {
                Undo.RecordObject(controller, "Mark baked occlusion data");
                controller.SetSceneHasBakedOcclusionData(success);
                EditorUtility.SetDirty(controller);
            }

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log($"[AdaptiveCulling] Occlusion bake for '{scene.name}': {(success ? "succeeded" : "FAILED")} " +
                      $"(data size {StaticOcclusionCulling.umbraDataSize} bytes).");
        }

        [MenuItem("Tools/Adaptive Culling/Build macOS Benchmark Player (Release)", priority = 60)]
        private static void BuildRelease() => Build(BuildOptions.None);

        [MenuItem("Tools/Adaptive Culling/Build macOS Benchmark Player (Development)", priority = 61)]
        private static void BuildDevelopment() => Build(BuildOptions.Development);

        private static void Build(BuildOptions options)
        {
            string[] scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
            if (scenes.Length == 0)
            {
                EditorUtility.DisplayDialog("Build", "No scenes in Build Settings. Generate the benchmark scenes first.", "OK");
                return;
            }

            // Windowed at a fixed resolution; the run script also passes -screen-width/-screen-height.
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultScreenWidth = 1920;
            PlayerSettings.defaultScreenHeight = 1080;
            PlayerSettings.resizableWindow = false;
            PlayerSettings.runInBackground = true;
            PlayerSettings.enableFrameTimingStats = true;

            Directory.CreateDirectory(BuildFolder);
            var buildOptions = new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = Path.Combine(BuildFolder, ProductFileName),
                target = BuildTarget.StandaloneOSX,
                options = options,
            };

            BuildReport report = BuildPipeline.BuildPlayer(buildOptions);
            BuildSummary summary = report.summary;
            if (summary.result == BuildResult.Succeeded)
            {
                Debug.Log($"[AdaptiveCulling] Build succeeded: {summary.outputPath} ({summary.totalSize / (1024 * 1024)} MB, {summary.totalTime.TotalSeconds:F0}s).");
                EditorUtility.RevealInFinder(summary.outputPath);
            }
            else
            {
                Debug.LogError($"[AdaptiveCulling] Build {summary.result}: {summary.totalErrors} error(s).");
            }
        }
    }
}
