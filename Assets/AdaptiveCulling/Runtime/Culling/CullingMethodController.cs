using System;
using System.Diagnostics;
using AdaptiveCulling.Culling.Portals;
using AdaptiveCulling.Decision;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Debug = UnityEngine.Debug;

namespace AdaptiveCulling.Culling
{
    /// <summary>
    /// Applies a <see cref="CullingMethod"/> set to Unity at runtime, using only public engine APIs
    /// (no engine modification, Thesis Section 1.5):
    /// <list type="bullet">
    /// <item>Baked occlusion — <see cref="Camera.useOcclusionCulling"/> (requires baked occlusion data).</item>
    /// <item>GPU occlusion — <see cref="UniversalRenderPipelineAsset.gpuResidentDrawerEnableOcclusionCullingInCameras"/>
    /// (requires the GPU Resident Drawer and Forward+).</item>
    /// <item>Distance culling — <see cref="DistanceCullingSystem"/> (CullingGroup distance bands; <see cref="Camera.layerCullDistances"/>
    /// is not applied to objects drawn by the GPU Resident Drawer).</item>
    /// <item>Portal culling — <see cref="PortalCullingSystem"/>.</item>
    /// </list>
    /// Original engine state is captured on startup and restored on destroy, so play-mode sessions
    /// never leave the URP asset modified.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    [DisallowMultipleComponent]
    public sealed class CullingMethodController : MonoBehaviour
    {
        [SerializeField] private Camera targetCamera;
        [SerializeField] private AdaptiveCullingSettings settings;
        [SerializeField] private PortalCullingSystem portalSystem;
        [SerializeField] private DistanceCullingSystem distanceSystem;

        [Tooltip("Tick once occlusion has been baked for this scene (Window ▸ Rendering ▸ Occlusion Culling). " +
                 "Without baked data, Camera.useOcclusionCulling has no effect.")]
        [SerializeField] private bool sceneHasBakedOcclusionData;

        private UniversalRenderPipelineAsset _urpAsset;
        private bool _stateCaptured;
        private bool _originalUseOcclusionCulling;
        private bool _originalGpuOcclusion;
        private bool _hasApplied;
        private CullingMethod _warnedUnsupported;

        /// <summary>The method set currently applied to the engine.</summary>
        public CullingMethod Active { get; private set; } = CullingMethod.Frustum;

        /// <summary>Wall-clock cost of the most recent <see cref="Apply"/> call that changed state (ms).</summary>
        public double LastApplyMilliseconds { get; private set; }

        /// <summary>What this scene and project can support.</summary>
        public CullingCapabilities Capabilities { get; private set; }

        public Camera TargetCamera => targetCamera;

        /// <summary>Raised after the applied set changes: (previous, current).</summary>
        public event Action<CullingMethod, CullingMethod> MethodsChanged;

        internal void Configure(Camera cameraToControl, AdaptiveCullingSettings cullingSettings,
                                PortalCullingSystem portals, bool hasBakedOcclusion)
        {
            targetCamera = cameraToControl;
            settings = cullingSettings;
            portalSystem = portals;
            sceneHasBakedOcclusionData = hasBakedOcclusion;
        }

        internal void SetSceneHasBakedOcclusionData(bool value)
        {
            sceneHasBakedOcclusionData = value;
        }

        private void Awake()
        {
            if (targetCamera == null) targetCamera = Camera.main;
            if (settings == null) settings = AdaptiveCullingSettings.CreateRuntimeDefault();

            if (distanceSystem == null) distanceSystem = GetComponent<DistanceCullingSystem>();
            if (distanceSystem == null)
            {
                distanceSystem = gameObject.AddComponent<DistanceCullingSystem>();
                distanceSystem.Configure(targetCamera, settings);
            }

            _urpAsset = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            CaptureOriginalState();
            Capabilities = DetectCapabilities();
        }

        private void OnDestroy()
        {
            RestoreOriginalState();
        }

        /// <summary>
        /// Applies <paramref name="requested"/>. Unsupported methods are removed (with a one-time warning)
        /// and frustum culling is always included. Returns the set that was actually applied.
        /// </summary>
        public CullingMethod Apply(CullingMethod requested)
        {
            CullingMethod methods = Capabilities.Filter(requested);
            WarnIfUnsupported(requested, methods);

            if (_hasApplied && methods == Active) return Active;
            if (targetCamera == null) return Active;

            long start = Stopwatch.GetTimestamp();

            // Baked (Umbra) occlusion.
            bool useBaked = methods.Has(CullingMethod.BakedOcclusion);
            if (targetCamera.useOcclusionCulling != useBaked) targetCamera.useOcclusionCulling = useBaked;

            // GPU occlusion (global URP asset setting; only written when it changes).
            if (_urpAsset != null)
            {
                bool useGpu = methods.Has(CullingMethod.GpuOcclusion);
                if (_urpAsset.gpuResidentDrawerEnableOcclusionCullingInCameras != useGpu)
                {
                    _urpAsset.gpuResidentDrawerEnableOcclusionCullingInCameras = useGpu;
                }
            }

            // Distance culling.
            if (distanceSystem != null) distanceSystem.SetCullingActive(methods.Has(CullingMethod.Distance));

            // Portal culling.
            if (portalSystem != null) portalSystem.SetCullingActive(methods.Has(CullingMethod.Portal));

            LastApplyMilliseconds = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;

            CullingMethod previous = Active;
            Active = methods;
            _hasApplied = true;
            MethodsChanged?.Invoke(previous, methods);
            return methods;
        }

        private CullingCapabilities DetectCapabilities()
        {
            bool gpuAvailable = _urpAsset != null && _urpAsset.gpuResidentDrawerMode == GPUResidentDrawerMode.InstancedDrawing;
            if (_urpAsset == null)
            {
                Debug.LogWarning("[AdaptiveCulling] The active render pipeline is not URP; GPU occlusion is unavailable.", this);
            }
            else if (!gpuAvailable)
            {
                Debug.LogWarning("[AdaptiveCulling] GPU Resident Drawer is not set to Instanced Drawing; GPU occlusion is unavailable.", this);
            }

            return new CullingCapabilities
            {
                bakedOcclusion = sceneHasBakedOcclusionData,
                gpuOcclusion = gpuAvailable,
                distance = distanceSystem != null && distanceSystem.RendererCount > 0,
                portal = portalSystem != null && portalSystem.Cells.Count > 0,
            };
        }

        private void CaptureOriginalState()
        {
            if (_stateCaptured || targetCamera == null) return;
            _originalUseOcclusionCulling = targetCamera.useOcclusionCulling;
            if (_urpAsset != null) _originalGpuOcclusion = _urpAsset.gpuResidentDrawerEnableOcclusionCullingInCameras;
            _stateCaptured = true;
        }

        private void RestoreOriginalState()
        {
            if (!_stateCaptured) return;
            if (targetCamera != null)
            {
                targetCamera.useOcclusionCulling = _originalUseOcclusionCulling;
            }
            if (_urpAsset != null && _urpAsset.gpuResidentDrawerEnableOcclusionCullingInCameras != _originalGpuOcclusion)
            {
                _urpAsset.gpuResidentDrawerEnableOcclusionCullingInCameras = _originalGpuOcclusion;
            }
            if (portalSystem != null) portalSystem.SetCullingActive(false);
            if (distanceSystem != null) distanceSystem.SetCullingActive(false);
        }

        private void WarnIfUnsupported(CullingMethod requested, CullingMethod applied)
        {
            CullingMethod dropped = (requested | CullingMethod.Frustum) & ~applied;
            CullingMethod newlyDropped = dropped & ~_warnedUnsupported;
            if (newlyDropped == CullingMethod.None) return;

            _warnedUnsupported |= newlyDropped;
            Debug.LogWarning($"[AdaptiveCulling] {newlyDropped} is not available in this scene and was skipped. " +
                             "Check baked occlusion data, the GPU Resident Drawer, distance-culled layers and portal cells.", this);
        }
    }
}
