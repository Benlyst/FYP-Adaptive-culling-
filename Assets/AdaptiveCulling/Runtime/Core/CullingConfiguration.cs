using System;

namespace AdaptiveCulling
{
    /// <summary>
    /// The experimental configurations compared in the benchmark.
    /// C1–C5 hold a single method fixed for the whole run; C6 is the adaptive hybrid system;
    /// C7–C9 are fixed hybrids, which show whether a C6 gain comes from adapting or only from combining methods.
    /// </summary>
    /// <remarks>The values are saved in the scenes, so new configurations are added at the end.</remarks>
    public enum CullingConfiguration
    {
        /// <summary>C1 — baseline: frustum culling only.</summary>
        FrustumOnly = 0,
        /// <summary>C2 — frustum + baked (Umbra) occlusion culling.</summary>
        BakedOcclusion = 1,
        /// <summary>C3 — frustum + GPU occlusion culling (GPU Resident Drawer).</summary>
        GpuOcclusion = 2,
        /// <summary>C4 — frustum + distance culling of small props.</summary>
        Distance = 3,
        /// <summary>C5 — frustum + cell-and-portal culling.</summary>
        Portal = 4,
        /// <summary>C6 — adaptive hybrid culling (the proposed system).</summary>
        Adaptive = 5,
        /// <summary>C7 — fixed hybrid: frustum + baked occlusion + distance culling.</summary>
        BakedDistance = 6,
        /// <summary>C8 — fixed hybrid: frustum + GPU occlusion + distance culling.</summary>
        GpuDistance = 7,
        /// <summary>C9 — fixed hybrid: frustum + baked occlusion + distance + portal culling (scenes with portal cells only).</summary>
        BakedDistancePortal = 8,
    }

    public static class CullingConfigurationExtensions
    {
        /// <summary>Number of configurations (C1 to C9).</summary>
        public const int Count = 9;

        public static bool IsAdaptive(this CullingConfiguration configuration)
        {
            return configuration == CullingConfiguration.Adaptive;
        }

        /// <summary>
        /// True when the scene supports every method of a fixed configuration. Portal configurations (C5, C9)
        /// are not applicable in scenes without portal cells: they would silently measure something else.
        /// </summary>
        public static bool IsApplicable(this CullingConfiguration configuration, in CullingCapabilities capabilities)
        {
            if (configuration.IsAdaptive()) return true;
            CullingMethod methods = configuration.ToFixedMethods();
            return capabilities.Filter(methods) == methods;
        }

        /// <summary>Short experiment code used in file names and tables (C1–C9).</summary>
        public static string Code(this CullingConfiguration configuration)
        {
            return "C" + ((int)configuration + 1);
        }

        /// <summary>The fixed method set for C1–C5 and C7–C9. Adaptive returns frustum only as its starting state.</summary>
        public static CullingMethod ToFixedMethods(this CullingConfiguration configuration)
        {
            switch (configuration)
            {
                case CullingConfiguration.BakedOcclusion: return CullingMethod.Frustum | CullingMethod.BakedOcclusion;
                case CullingConfiguration.GpuOcclusion: return CullingMethod.Frustum | CullingMethod.GpuOcclusion;
                case CullingConfiguration.Distance: return CullingMethod.Frustum | CullingMethod.Distance;
                case CullingConfiguration.Portal: return CullingMethod.Frustum | CullingMethod.Portal;
                case CullingConfiguration.BakedDistance:
                    return CullingMethod.Frustum | CullingMethod.BakedOcclusion | CullingMethod.Distance;
                case CullingConfiguration.GpuDistance:
                    return CullingMethod.Frustum | CullingMethod.GpuOcclusion | CullingMethod.Distance;
                case CullingConfiguration.BakedDistancePortal:
                    return CullingMethod.Frustum | CullingMethod.BakedOcclusion | CullingMethod.Distance | CullingMethod.Portal;
                default: return CullingMethod.Frustum;
            }
        }

        /// <summary>Parses either an experiment code ("C3") or an enum name ("GpuOcclusion"), case-insensitively.</summary>
        public static bool TryParse(string value, out CullingConfiguration configuration)
        {
            configuration = CullingConfiguration.Adaptive;
            if (string.IsNullOrWhiteSpace(value)) return false;

            value = value.Trim();
            if ((value[0] == 'C' || value[0] == 'c') && int.TryParse(value.Substring(1), out int code))
            {
                if (code < 1 || code > Count) return false;
                configuration = (CullingConfiguration)(code - 1);
                return true;
            }

            return Enum.TryParse(value, true, out configuration) &&
                   Enum.IsDefined(typeof(CullingConfiguration), configuration);
        }
    }
}
