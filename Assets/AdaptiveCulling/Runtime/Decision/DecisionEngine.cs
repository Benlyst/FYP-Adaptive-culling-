using System;

namespace AdaptiveCulling.Decision
{
    /// <summary>Why the engine produced a given decision. Logged alongside each switch.</summary>
    [Flags]
    public enum DecisionReason
    {
        None = 0,
        ManyObjectsInView = 1 << 0,
        HighOcclusion = 1 << 1,
        ManyMovingObjects = 1 << 2,
        CpuBound = 1 << 3,
        GpuBound = 1 << 4,
        CameraIndoors = 1 << 5,
        BakedUnavailable = 1 << 6,
        GpuUnavailable = 1 << 7,
        /// <summary>GPU occlusion was wanted for moving objects but skipped by the cost check.</summary>
        GpuOcclusionTooCostly = 1 << 8,
    }

    /// <summary>The raw (pre-hysteresis) output of one decision.</summary>
    public readonly struct CullingDecision
    {
        public readonly CullingMethod methods;
        public readonly DecisionReason reasons;

        public CullingDecision(CullingMethod methods, DecisionReason reasons)
        {
            this.methods = methods;
            this.reasons = reasons;
        }

        public override string ToString() => $"{methods.ToShortString()} ({reasons})";
    }

    /// <summary>
    /// Implementation of the decision rules in Thesis Table 3.6.
    /// The only state kept between evaluations is whether occlusion currently counts as high,
    /// which gives the occlusion threshold a hysteresis band (see <see cref="DecisionThresholds.occlusionBand"/>).
    /// <list type="bullet">
    /// <item>Frustum culling — always enabled.</item>
    /// <item>Portal culling — the camera is inside an indoor area.</item>
    /// <item>Baked occlusion — high occlusion, mostly static objects, and the CPU is not the bottleneck.</item>
    /// <item>GPU occlusion — high occlusion and either the CPU is the bottleneck, or there are many moving
    /// objects and the cost check passes. The cost check fails when the GPU is already the bottleneck, unless
    /// many objects are in view and distance culling cannot remove them. No occlusion method is used then.</item>
    /// <item>Distance culling — many objects in view (alone when occlusion is low, or alongside the
    /// occlusion method when occlusion is high).</item>
    /// </list>
    /// Only one occlusion method is selected at a time; distance and portal culling can be combined
    /// with it (Section 3.5.3).
    /// </summary>
    /// <remarks>
    /// When occlusion is high, the scene is mostly static and neither processor is clearly the
    /// bottleneck (or timings are unavailable), baked occlusion is chosen because it has the lower
    /// runtime cost (Section 3.4.2).
    /// </remarks>
    public sealed class DecisionEngine
    {
        private bool _occlusionHigh;

        public DecisionThresholds Thresholds { get; set; }

        /// <summary>Clears the occlusion band state (e.g. when a new run or configuration starts).</summary>
        public void ResetState()
        {
            _occlusionHigh = false;
        }

        public DecisionEngine(DecisionThresholds thresholds)
        {
            Thresholds = thresholds;
        }

        public CullingDecision Evaluate(in SceneMetrics metrics, in CullingCapabilities capabilities)
        {
            DecisionThresholds t = Thresholds;
            CullingMethod methods = CullingMethod.Frustum;
            DecisionReason reasons = DecisionReason.None;

            bool manyObjects = metrics.objectsInFrustum >= t.manyObjectsInView;
            float exitRatio = Math.Max(0f, t.highOcclusionRatio - Math.Max(0f, t.occlusionBand));
            bool highOcclusion = _occlusionHigh
                ? metrics.occlusionRatio >= exitRatio
                : metrics.occlusionRatio >= t.highOcclusionRatio;
            _occlusionHigh = highOcclusion;
            bool manyMoving = metrics.movingObjectsInFrustum >= t.manyMovingObjects;
            bool cpuBound = metrics.bottleneck == Bottleneck.Cpu;

            if (manyObjects) reasons |= DecisionReason.ManyObjectsInView;
            if (highOcclusion) reasons |= DecisionReason.HighOcclusion;
            if (manyMoving) reasons |= DecisionReason.ManyMovingObjects;
            if (cpuBound) reasons |= DecisionReason.CpuBound;
            if (metrics.bottleneck == Bottleneck.Gpu) reasons |= DecisionReason.GpuBound;
            if (metrics.cameraIndoors) reasons |= DecisionReason.CameraIndoors;

            // Portal culling: camera position only.
            if (metrics.cameraIndoors && capabilities.portal)
            {
                methods |= CullingMethod.Portal;
            }

            if (highOcclusion)
            {
                // Occlusion channel: at most one method.
                bool gpuBound = metrics.bottleneck == Bottleneck.Gpu;
                bool distanceWillCull = manyObjects && capabilities.distance;
                bool gpuWorthItsCost = !t.gpuOcclusionCostCheck || !gpuBound || (manyObjects && !distanceWillCull);

                if (manyMoving && !cpuBound && !gpuWorthItsCost)
                {
                    // GPU occlusion adds work to the processor that is already the limit. In the Dynamic
                    // scene it cost 7% on top of distance culling over the same stretch of the path.
                    reasons |= DecisionReason.GpuOcclusionTooCostly;
                }
                else
                {
                    OcclusionMode preferred = manyMoving || cpuBound ? OcclusionMode.Gpu : OcclusionMode.Baked;
                    OcclusionMode selected = ResolveAvailability(preferred, capabilities, ref reasons);
                    methods = methods.WithOcclusion(selected);
                }
            }

            // Distance culling: many objects in view. It is cheap and removes distant small objects that
            // occlusion would not hide, so it is combined with occlusion rather than replaced by it.
            if (manyObjects && capabilities.distance)
            {
                methods |= CullingMethod.Distance;
            }

            return new CullingDecision(methods, reasons);
        }

        private static OcclusionMode ResolveAvailability(OcclusionMode preferred, in CullingCapabilities caps, ref DecisionReason reasons)
        {
            if (preferred == OcclusionMode.Baked && !caps.bakedOcclusion)
            {
                reasons |= DecisionReason.BakedUnavailable;
                return caps.gpuOcclusion ? OcclusionMode.Gpu : OcclusionMode.None;
            }

            if (preferred == OcclusionMode.Gpu && !caps.gpuOcclusion)
            {
                reasons |= DecisionReason.GpuUnavailable;
                return caps.bakedOcclusion ? OcclusionMode.Baked : OcclusionMode.None;
            }

            return preferred;
        }
    }
}
