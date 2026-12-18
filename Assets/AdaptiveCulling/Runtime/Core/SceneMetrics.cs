using System;

namespace AdaptiveCulling
{
    /// <summary>Which processor is limiting the frame rate (Thesis Section 3.5.2, fifth input).</summary>
    public enum Bottleneck
    {
        /// <summary>No valid timing data (e.g. GPU timings unavailable on the platform).</summary>
        Unknown = 0,
        /// <summary>CPU and GPU frame times are within the configured ratio of each other.</summary>
        Balanced = 1,
        Cpu = 2,
        Gpu = 3,
    }

    /// <summary>
    /// A snapshot of the scene inputs monitored by the decision mechanism (Thesis Section 3.5.2).
    /// </summary>
    [Serializable]
    public struct SceneMetrics
    {
        /// <summary>Input 1 — renderers whose bounds intersect the camera frustum.</summary>
        public int objectsInFrustum;

        /// <summary>Input 2 — tracked dynamic objects in the frustum that are currently moving.</summary>
        public int movingObjectsInFrustum;

        /// <summary>Input 3 — whether the camera is inside an indoor cell.</summary>
        public bool cameraIndoors;

        /// <summary>Input 4 — estimated fraction (0–1) of in-frustum objects hidden behind occluders.</summary>
        public float occlusionRatio;

        /// <summary>Number of rays used to estimate <see cref="occlusionRatio"/>.</summary>
        public int occlusionSamples;

        /// <summary>Input 5 — mean CPU work time over the check window (ms).</summary>
        public float cpuFrameMs;

        /// <summary>Input 5 — mean GPU frame time over the check window (ms). Zero when unavailable.</summary>
        public float gpuFrameMs;

        /// <summary>Input 5 — classification derived from the CPU and GPU frame times.</summary>
        public Bottleneck bottleneck;
    }

    public static class BottleneckClassifier
    {
        /// <summary>
        /// Classifies the bottleneck. One side is considered the bottleneck when its time exceeds
        /// the other by at least <paramref name="ratio"/> (e.g. 1.15 = 15% slower).
        /// </summary>
        public static Bottleneck Classify(float cpuMs, float gpuMs, float ratio)
        {
            if (cpuMs <= 0f || gpuMs <= 0f) return Bottleneck.Unknown;
            if (ratio < 1f) ratio = 1f;
            if (gpuMs >= cpuMs * ratio) return Bottleneck.Gpu;
            if (cpuMs >= gpuMs * ratio) return Bottleneck.Cpu;
            return Bottleneck.Balanced;
        }
    }

    /// <summary>Which methods the current scene and project can actually support.</summary>
    [Serializable]
    public struct CullingCapabilities
    {
        public bool bakedOcclusion;
        public bool gpuOcclusion;
        public bool distance;
        public bool portal;

        public static CullingCapabilities All => new CullingCapabilities
        {
            bakedOcclusion = true,
            gpuOcclusion = true,
            distance = true,
            portal = true,
        };

        /// <summary>Removes methods the scene cannot support. Frustum is always kept.</summary>
        public CullingMethod Filter(CullingMethod requested)
        {
            var result = requested | CullingMethod.Frustum;
            if (!bakedOcclusion) result &= ~CullingMethod.BakedOcclusion;
            if (!gpuOcclusion) result &= ~CullingMethod.GpuOcclusion;
            if (!distance) result &= ~CullingMethod.Distance;
            if (!portal) result &= ~CullingMethod.Portal;
            return result;
        }
    }
}
