using UnityEngine;

namespace AdaptiveCulling.Decision
{
    /// <summary>
    /// All tunable parameters of the adaptive system in one asset, so that a benchmark run can be
    /// reproduced exactly and the values can be reported in the thesis.
    /// </summary>
    [CreateAssetMenu(fileName = "AdaptiveCullingSettings", menuName = "Adaptive Culling/Settings", order = 0)]
    public sealed class AdaptiveCullingSettings : ScriptableObject
    {
        [Header("Temporal coherence (Section 3.5.4)")]
        [Tooltip("The scene is re-evaluated every N frames instead of every frame.")]
        [Min(1)] public int checkIntervalFrames = 30;

        [Tooltip("Hysteresis: a new choice must win this many consecutive checks before the system switches.")]
        [Min(1)] public int hysteresisChecks = 8;

        [Tooltip("Distance culling switches on at the first check that asks for it, and still needs the full " +
                 "hysteresis to switch off. Avoids drawing a crowded view unculled while waiting.")]
        public bool enableDistanceImmediately = true;

        [Header("Decision thresholds (Table 3.6)")]
        [Tooltip("Objects in the frustum at or above which the view counts as 'many objects'.")]
        [Min(0)] public int manyObjectsInView = 250;

        [Tooltip("Moving objects in the frustum at or above which the scene counts as dynamic.")]
        [Min(0)] public int manyMovingObjects = 25;

        [Tooltip("Estimated occlusion ratio at or above which occlusion counts as 'high'.")]
        [Range(0f, 1f)] public float highOcclusionRatio = 0.5f;

        [Tooltip("Once occlusion counts as high, it stays high until it drops this far below the threshold " +
                 "(e.g. on at 0.50, off below 0.40). Stops flickering when occlusion hovers around the threshold.")]
        [Range(0f, 0.5f)] public float occlusionHysteresisBand = 0.1f;

        [Tooltip("CPU or GPU time must exceed the other by this factor to count as the bottleneck.")]
        [Min(1f)] public float bottleneckRatio = 1.15f;

        [Tooltip("Cost check for GPU occlusion: when the GPU is already the bottleneck, moving objects alone do " +
                 "not select GPU occlusion unless many objects are in view and distance culling cannot remove them.")]
        public bool gpuOcclusionCostCheck = true;

        [Header("Scene monitor (Section 3.5.2)")]
        [Tooltip("Rays cast per check to estimate the occlusion ratio.")]
        [Range(8, 256)] public int occlusionSampleCount = 64;

        [Tooltip("Layers whose colliders act as occluders for the occlusion estimate.")]
        public LayerMask occluderLayers = ~0;

        [Tooltip("Radius (m) around the camera used for the moving-object count and the occlusion estimate. " +
                 "Objects further away still count towards 'objects in view'.")]
        [Min(10f)] public float monitorRadius = 250f;

        [Tooltip("Speed (m/s) above which a tracked dynamic object counts as moving.")]
        [Min(0f)] public float movingSpeedThreshold = 0.5f;

        [Tooltip("When off, fixed configurations (C1–C5, C7–C9) skip scene monitoring so the baselines carry no monitoring overhead.")]
        public bool monitorInFixedConfigurations = false;

        [Header("Distance culling (DistanceCullingSystem, CullingGroup)")]
        [Tooltip("Layers that are culled beyond the cull distance when distance culling is active.")]
        public LayerMask distanceCulledLayers = 0;

        [Tooltip("Distance (m) beyond which objects on the culled layers are not rendered.")]
        [Min(1f)] public float layerCullDistance = 80f;

        public DecisionThresholds ToThresholds()
        {
            return new DecisionThresholds
            {
                manyObjectsInView = manyObjectsInView,
                manyMovingObjects = manyMovingObjects,
                highOcclusionRatio = highOcclusionRatio,
                bottleneckRatio = bottleneckRatio,
                occlusionBand = occlusionHysteresisBand,
                gpuOcclusionCostCheck = gpuOcclusionCostCheck,
            };
        }

        /// <summary>Creates an in-memory instance with default values (used when no asset is assigned).</summary>
        public static AdaptiveCullingSettings CreateRuntimeDefault()
        {
            var settings = CreateInstance<AdaptiveCullingSettings>();
            settings.name = "AdaptiveCullingSettings (Runtime Default)";
            settings.hideFlags = HideFlags.DontSave;
            return settings;
        }
    }
}
