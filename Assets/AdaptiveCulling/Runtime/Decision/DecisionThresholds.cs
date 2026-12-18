using System;

namespace AdaptiveCulling.Decision
{
    /// <summary>
    /// Plain-data thresholds used by <see cref="DecisionEngine"/>. Kept separate from the
    /// ScriptableObject so the decision rules can be unit-tested without Unity objects.
    /// The values are calibrated during prototyping (Thesis Section 3.5.4).
    /// </summary>
    [Serializable]
    public struct DecisionThresholds
    {
        /// <summary>Objects in the frustum at or above which the view counts as "many objects".</summary>
        public int manyObjectsInView;

        /// <summary>Moving objects in the frustum at or above which the scene counts as dynamic.</summary>
        public int manyMovingObjects;

        /// <summary>Occlusion ratio (0–1) at or above which occlusion counts as "high".</summary>
        public float highOcclusionRatio;

        /// <summary>Ratio by which CPU or GPU time must exceed the other to be the bottleneck.</summary>
        public float bottleneckRatio;

        /// <summary>
        /// Threshold hysteresis band for occlusion: once occlusion counts as high it stays high until the
        /// ratio drops below <c>highOcclusionRatio − occlusionBand</c>. Zero disables the band.
        /// </summary>
        public float occlusionBand;

        /// <summary>
        /// When true, moving objects alone do not select GPU occlusion while the GPU is already the
        /// bottleneck, unless many objects are in view and distance culling cannot remove them.
        /// </summary>
        public bool gpuOcclusionCostCheck;

        public static DecisionThresholds Default => new DecisionThresholds
        {
            manyObjectsInView = 250,
            manyMovingObjects = 25,
            highOcclusionRatio = 0.5f,
            bottleneckRatio = 1.15f,
            occlusionBand = 0.1f,
            gpuOcclusionCostCheck = true,
        };
    }
}
