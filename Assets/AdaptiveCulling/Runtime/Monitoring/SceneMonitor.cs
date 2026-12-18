using System.Collections.Generic;
using AdaptiveCulling.Culling.Portals;
using AdaptiveCulling.Decision;
using UnityEngine;

namespace AdaptiveCulling.Monitoring
{
    /// <summary>
    /// Measures the five scene inputs of Thesis Section 3.5.2 on demand:
    /// <list type="number">
    /// <item>objects in view after frustum culling (CPU-side AABB test against the camera frustum);</item>
    /// <item>moving objects in view (tracked <see cref="DynamicObject"/> components above a speed threshold);</item>
    /// <item>whether the camera is indoors (inside a <see cref="PortalCell"/>);</item>
    /// <item>the occlusion level (fraction of sampled in-frustum objects whose line of sight is blocked);</item>
    /// <item>CPU versus GPU frame time (window average from <see cref="FrameTimingSampler"/>).</item>
    /// </list>
    /// </summary>
    /// <remarks>
    /// The frustum test is done independently of Unity's culling so that the input is not biased by
    /// whichever occlusion method happens to be active. Occlusion sampling is deterministic
    /// (stride sampling with a golden-ratio phase) so repeated runs see identical samples.
    /// </remarks>
    [DisallowMultipleComponent]
    public sealed class SceneMonitor : MonoBehaviour
    {
        private const float GoldenRatioFraction = 0.618034f;

        [SerializeField] private Camera targetCamera;
        [SerializeField] private AdaptiveCullingSettings settings;
        [SerializeField] private PortalCullingSystem portalSystem;

        private readonly Plane[] _frustumPlanes = new Plane[6];
        private readonly List<Bounds> _inFrustum = new List<Bounds>(4096);
        private readonly List<Bounds> _nearInFrustum = new List<Bounds>(4096);
        private Bounds[] _staticBounds = new Bounds[0];
        private FrameTimingSampler _timing;
        private int _sampleIndex;
        private bool _staticCacheBuilt;

        public SceneMetrics Latest { get; private set; }
        public int StaticRendererCount => _staticBounds.Length;
        public Camera TargetCamera => targetCamera;

        internal void Configure(Camera cameraToMonitor, AdaptiveCullingSettings cullingSettings, PortalCullingSystem portals)
        {
            targetCamera = cameraToMonitor;
            settings = cullingSettings;
            portalSystem = portals;
        }

        private void Awake()
        {
            if (targetCamera == null) targetCamera = Camera.main;
            if (settings == null) settings = AdaptiveCullingSettings.CreateRuntimeDefault();
            _timing = FrameTimingSampler.GetOrCreate();
        }

        private void Start()
        {
            if (!_staticCacheBuilt) RebuildStaticCache();
        }

        /// <summary>
        /// Caches the bounds of every renderer that is not part of a <see cref="DynamicObject"/>.
        /// Call again if static content is added at runtime.
        /// </summary>
        public void RebuildStaticCache()
        {
            Renderer[] renderers = FindObjectsByType<Renderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            var bounds = new List<Bounds>(renderers.Length);
            foreach (Renderer r in renderers)
            {
                if (!(r is MeshRenderer) && !(r is SkinnedMeshRenderer)) continue;
                if (r.GetComponentInParent<DynamicObject>() != null) continue;
                bounds.Add(r.bounds);
            }
            _staticBounds = bounds.ToArray();
            _staticCacheBuilt = true;
        }

        /// <summary>Samples all scene inputs. Intended to be called once per check interval.</summary>
        public SceneMetrics Sample()
        {
            var metrics = new SceneMetrics();
            if (targetCamera == null)
            {
                Latest = metrics;
                return metrics;
            }

            if (!_staticCacheBuilt) RebuildStaticCache();

            GeometryUtility.CalculateFrustumPlanes(targetCamera, _frustumPlanes);
            _inFrustum.Clear();
            _nearInFrustum.Clear();

            Vector3 cameraPosition = targetCamera.transform.position;
            float radiusSq = settings.monitorRadius * settings.monitorRadius;

            // Input 1 (static part).
            for (int i = 0; i < _staticBounds.Length; i++)
            {
                if (GeometryUtility.TestPlanesAABB(_frustumPlanes, _staticBounds[i]))
                {
                    _inFrustum.Add(_staticBounds[i]);
                    if (_staticBounds[i].SqrDistance(cameraPosition) <= radiusSq) _nearInFrustum.Add(_staticBounds[i]);
                }
            }

            // Inputs 1 and 2 (dynamic part). Speed is sampled for every dynamic object so that the
            // measurement interval is consistent, whether or not the object is currently in view.
            float now = Time.time;
            IReadOnlyList<DynamicObject> dynamics = DynamicObject.Active;
            for (int i = 0; i < dynamics.Count; i++)
            {
                DynamicObject dynamic = dynamics[i];
                float speed = dynamic.SampleSpeed(now);
                if (!dynamic.TryGetWorldBounds(out Bounds b)) continue;
                if (!GeometryUtility.TestPlanesAABB(_frustumPlanes, b)) continue;

                _inFrustum.Add(b);

                // Moving objects only matter as occluders near the camera (Section 3.5.2), so distant
                // traffic is counted in view but not as a reason to prefer GPU occlusion.
                if (b.SqrDistance(cameraPosition) > radiusSq) continue;
                _nearInFrustum.Add(b);
                if (speed >= settings.movingSpeedThreshold) metrics.movingObjectsInFrustum++;
            }

            metrics.objectsInFrustum = _inFrustum.Count;

            // Input 3.
            metrics.cameraIndoors = portalSystem != null && portalSystem.FindCell(cameraPosition) != null;

            // Input 4.
            metrics.occlusionRatio = EstimateOcclusion(cameraPosition, out metrics.occlusionSamples);

            // Input 5.
            _timing.ConsumeWindowAverage(out metrics.cpuFrameMs, out metrics.gpuFrameMs);
            metrics.bottleneck = BottleneckClassifier.Classify(metrics.cpuFrameMs, metrics.gpuFrameMs, settings.bottleneckRatio);

            _sampleIndex++;
            Latest = metrics;
            return metrics;
        }

        /// <summary>
        /// Casts rays from the camera to a deterministic subset of in-frustum objects. An object is
        /// occluded when an occluder is hit before the ray reaches the object's bounding sphere.
        /// </summary>
        private float EstimateOcclusion(Vector3 origin, out int samples)
        {
            // Sample only objects within the monitor radius: occlusion culling pays off mostly in the
            // near field, while distant objects are the job of distance culling.
            int count = _nearInFrustum.Count;
            samples = Mathf.Min(settings.occlusionSampleCount, count);
            if (samples == 0) return 0f;

            float stride = count / (float)samples;
            float phase = (_sampleIndex * GoldenRatioFraction) % 1f;
            int mask = settings.occluderLayers.value;
            int occluded = 0;

            for (int i = 0; i < samples; i++)
            {
                int index = Mathf.Min(count - 1, (int)((i + phase) * stride));
                Bounds target = _nearInFrustum[index];

                Vector3 toTarget = target.center - origin;
                float distance = toTarget.magnitude;
                if (distance < 1e-3f) continue;

                float radius = target.extents.magnitude;
                float unobstructedDistance = distance - radius;
                if (unobstructedDistance <= 0f) continue; // camera is inside or touching the object

                if (Physics.Raycast(origin, toTarget / distance, out RaycastHit hit, unobstructedDistance, mask,
                        QueryTriggerInteraction.Ignore))
                {
                    if (hit.distance < unobstructedDistance) occluded++;
                }
            }

            return occluded / (float)samples;
        }
    }
}
