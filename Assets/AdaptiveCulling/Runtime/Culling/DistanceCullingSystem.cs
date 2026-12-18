using System.Collections.Generic;
using AdaptiveCulling.Decision;
using AdaptiveCulling.Monitoring;
using UnityEngine;

namespace AdaptiveCulling.Culling
{
    /// <summary>
    /// Distance culling for renderers on the distance-culled layers, using a <see cref="CullingGroup"/>
    /// with one distance band at <see cref="AdaptiveCullingSettings.layerCullDistance"/>. Renderers beyond
    /// the band are hidden with <see cref="Renderer.forceRenderingOff"/> (through <see cref="RendererVisibility"/>).
    /// </summary>
    /// <remarks>
    /// <see cref="Camera.layerCullDistances"/> is not applied to objects drawn by the GPU Resident Drawer,
    /// which GPU occlusion culling requires, so distance culling is implemented here instead. The CullingGroup
    /// evaluates distance bands natively each frame and only reports changes, so the per-frame cost is small.
    /// Only static renderers are tracked; objects with a <see cref="DynamicObject"/> are skipped.
    /// Initialisation is lazy (on first use) so the component can be added and configured at runtime.
    /// </remarks>
    [DefaultExecutionOrder(-200)]
    [DisallowMultipleComponent]
    public sealed class DistanceCullingSystem : MonoBehaviour
    {
        [SerializeField] private Camera targetCamera;
        [SerializeField] private AdaptiveCullingSettings settings;

        private readonly List<Renderer> _renderers = new List<Renderer>(8192);
        private BoundingSphere[] _spheres = new BoundingSphere[0];
        private CullingGroup _group;
        private float[] _bands;
        private bool _initialised;

        /// <summary>True while distance culling is applied.</summary>
        public bool CullingActive { get; private set; }

        /// <summary>Number of renderers managed by distance culling.</summary>
        public int RendererCount
        {
            get
            {
                EnsureInitialised();
                return _renderers.Count;
            }
        }

        /// <summary>Renderers currently hidden because they are beyond the cull distance.</summary>
        public int HiddenCount { get; private set; }

        internal void Configure(Camera cameraToUse, AdaptiveCullingSettings cullingSettings)
        {
            targetCamera = cameraToUse;
            settings = cullingSettings;
        }

        private void EnsureInitialised()
        {
            if (_initialised) return;
            _initialised = true;

            if (targetCamera == null) targetCamera = Camera.main;
            if (settings == null) settings = AdaptiveCullingSettings.CreateRuntimeDefault();

            int mask = settings.distanceCulledLayers.value;
            if (mask == 0 || targetCamera == null) return;

            foreach (Renderer r in FindObjectsByType<Renderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if ((mask & (1 << r.gameObject.layer)) == 0) continue;
                if (r.GetComponentInParent<DynamicObject>() != null) continue;
                _renderers.Add(r);
            }

            _spheres = new BoundingSphere[_renderers.Count];
            for (int i = 0; i < _renderers.Count; i++)
            {
                Bounds b = _renderers[i].bounds;
                _spheres[i] = new BoundingSphere(b.center, b.extents.magnitude);
            }

            _bands = new[] { settings.layerCullDistance };
            _group = new CullingGroup { targetCamera = targetCamera };
            _group.SetBoundingSpheres(_spheres);
            _group.SetBoundingSphereCount(_spheres.Length);
            _group.SetBoundingDistances(_bands);
            _group.SetDistanceReferencePoint(targetCamera.transform);
            _group.onStateChanged = OnStateChanged;
            _group.enabled = false;
        }

        private void OnDestroy()
        {
            // The camera may already be destroyed at shutdown, so release the group without using it.
            if (_group != null)
            {
                _group.onStateChanged = null;
                _group.Dispose();
                _group = null;
            }

            if (!CullingActive) return;
            CullingActive = false;
            HiddenCount = 0;
            foreach (Renderer r in _renderers) RendererVisibility.SetHidden(r, HideReason.Distance, false);
        }

        /// <summary>Enables or disables distance culling. Disabling shows every managed renderer again.</summary>
        public void SetCullingActive(bool active)
        {
            EnsureInitialised();
            if (active == CullingActive) return;
            CullingActive = active;
            if (_group == null) return;

            _group.enabled = active;
            HiddenCount = 0;

            // Apply the current state immediately; afterwards the CullingGroup only reports changes.
            // Switching off must also work during scene teardown, when the camera may already be gone.
            if (active && targetCamera == null) return;
            Vector3 reference = active ? targetCamera.transform.position : Vector3.zero;
            float limit = settings.layerCullDistance;
            for (int i = 0; i < _renderers.Count; i++)
            {
                bool hide = active && DistanceToSphere(reference, _spheres[i]) > limit;
                RendererVisibility.SetHidden(_renderers[i], HideReason.Distance, hide);
                if (hide) HiddenCount++;
            }
        }

        private void OnStateChanged(CullingGroupEvent e)
        {
            if (!CullingActive || e.index >= _renderers.Count) return;
            if (e.currentDistance == e.previousDistance) return;

            bool hide = e.currentDistance > 0;
            RendererVisibility.SetHidden(_renderers[e.index], HideReason.Distance, hide);
            HiddenCount += hide ? 1 : -1;
        }

        private static float DistanceToSphere(Vector3 point, BoundingSphere sphere)
        {
            return Mathf.Max(0f, Vector3.Distance(point, sphere.position) - sphere.radius);
        }
    }
}
