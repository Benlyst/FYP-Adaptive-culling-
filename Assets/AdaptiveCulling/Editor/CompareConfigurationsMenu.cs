using AdaptiveCulling.Benchmark;
using UnityEditor;
using UnityEngine;

namespace AdaptiveCulling.EditorTools
{
    /// <summary>
    /// Tools ▸ Adaptive Culling ▸ Compare All Configurations: enters Play mode (if needed) and runs the
    /// open scene's camera path for every applicable configuration (C1–C9), writing Results/Compare_&lt;Scene&gt;_&lt;time&gt;/comparison.txt.
    /// </summary>
    [InitializeOnLoad]
    internal static class CompareConfigurationsMenu
    {
        private const string PendingKey = "AdaptiveCulling.CompareOnPlay";

        static CompareConfigurationsMenu()
        {
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        [MenuItem("Tools/Adaptive Culling/Compare All Configurations", priority = 30)]
        private static void Compare()
        {
            if (EditorApplication.isPlaying)
            {
                StartInPlayMode();
                return;
            }

            SessionState.SetBool(PendingKey, true);
            EditorApplication.isPlaying = true;
        }

        private static void OnPlayModeChanged(PlayModeStateChange change)
        {
            if (change != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool(PendingKey, false)) return;
            SessionState.EraseBool(PendingKey);
            StartInPlayMode();
        }

        private static void StartInPlayMode()
        {
            var runner = Object.FindFirstObjectByType<BenchmarkRunner>();
            if (runner == null)
            {
                Debug.LogError("[AdaptiveCulling] No BenchmarkRunner in the open scene. Open one of the generated benchmark scenes.");
                return;
            }

            runner.StartComparison();
            Debug.Log("[AdaptiveCulling] Comparing every applicable configuration. Keep Unity in front; this takes about 1 minute per run, two runs each.");
        }
    }
}
