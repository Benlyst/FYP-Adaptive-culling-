using System;
using System.Text;

namespace AdaptiveCulling
{
    /// <summary>
    /// The culling techniques managed by the adaptive system (Thesis Table 3.6).
    /// Values are bit flags because compatible methods can be active together,
    /// for example <see cref="Portal"/> combined with <see cref="GpuOcclusion"/>.
    /// </summary>
    /// <remarks>
    /// Frustum culling is performed by Unity for every camera and cannot be disabled.
    /// It is included so that every active set explicitly records the baseline.
    /// </remarks>
    [Flags]
    public enum CullingMethod
    {
        None = 0,
        Frustum = 1 << 0,
        BakedOcclusion = 1 << 1,
        GpuOcclusion = 1 << 2,
        Distance = 1 << 3,
        Portal = 1 << 4,
    }

    /// <summary>
    /// Occlusion culling is treated as a single channel because only one occlusion
    /// method may be active at a time (Thesis Section 3.5.3).
    /// </summary>
    public enum OcclusionMode
    {
        None = 0,
        Baked = 1,
        Gpu = 2,
    }

    public static class CullingMethodExtensions
    {
        private const int CombinationCount = 1 << 5;
        private static readonly string[] ShortNameCache = BuildShortNameCache();

        /// <summary>True when every flag in <paramref name="method"/> is set in <paramref name="set"/>.</summary>
        public static bool Has(this CullingMethod set, CullingMethod method)
        {
            return method != CullingMethod.None && (set & method) == method;
        }

        public static OcclusionMode GetOcclusionMode(this CullingMethod set)
        {
            if (set.Has(CullingMethod.GpuOcclusion)) return OcclusionMode.Gpu;
            if (set.Has(CullingMethod.BakedOcclusion)) return OcclusionMode.Baked;
            return OcclusionMode.None;
        }

        /// <summary>Returns <paramref name="set"/> with its occlusion channel replaced by <paramref name="mode"/>.</summary>
        public static CullingMethod WithOcclusion(this CullingMethod set, OcclusionMode mode)
        {
            set &= ~(CullingMethod.BakedOcclusion | CullingMethod.GpuOcclusion);
            switch (mode)
            {
                case OcclusionMode.Baked: return set | CullingMethod.BakedOcclusion;
                case OcclusionMode.Gpu: return set | CullingMethod.GpuOcclusion;
                default: return set;
            }
        }

        public static CullingMethod WithFlag(this CullingMethod set, CullingMethod flag, bool enabled)
        {
            return enabled ? set | flag : set & ~flag;
        }

        /// <summary>
        /// Compact, allocation-free label used in CSV logs and the HUD,
        /// e.g. <c>F+GPU+P</c> for frustum, GPU occlusion and portal culling.
        /// </summary>
        public static string ToShortString(this CullingMethod set)
        {
            int index = (int)set;
            return index >= 0 && index < CombinationCount ? ShortNameCache[index] : set.ToString();
        }

        private static string[] BuildShortNameCache()
        {
            var cache = new string[CombinationCount];
            var builder = new StringBuilder(16);
            for (int i = 0; i < CombinationCount; i++)
            {
                var set = (CullingMethod)i;
                builder.Clear();
                Append(builder, set, CullingMethod.Frustum, "F");
                Append(builder, set, CullingMethod.BakedOcclusion, "BAKED");
                Append(builder, set, CullingMethod.GpuOcclusion, "GPU");
                Append(builder, set, CullingMethod.Distance, "DIST");
                Append(builder, set, CullingMethod.Portal, "P");
                cache[i] = builder.Length == 0 ? "NONE" : builder.ToString();
            }
            return cache;
        }

        private static void Append(StringBuilder builder, CullingMethod set, CullingMethod flag, string label)
        {
            if (!set.Has(flag)) return;
            if (builder.Length > 0) builder.Append('+');
            builder.Append(label);
        }
    }
}
