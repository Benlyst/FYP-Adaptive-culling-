using System.Collections.Generic;
using UnityEngine;

namespace AdaptiveCulling.Monitoring
{
    /// <summary>
    /// Marks an object as dynamic so the scene monitor can count it as a moving object
    /// (Thesis Section 3.5.2, second input). Static renderers are cached once; dynamic
    /// objects have their bounds and speed re-sampled at every check.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class DynamicObject : MonoBehaviour
    {
        private static readonly List<DynamicObject> s_Active = new List<DynamicObject>(1024);

        private Renderer[] _renderers;
        private int _registryIndex = -1;
        private Vector3 _lastPosition;
        private float _lastSampleTime = -1f;

        /// <summary>All enabled dynamic objects in the loaded scenes.</summary>
        public static IReadOnlyList<DynamicObject> Active => s_Active;

        /// <summary>Speed measured at the most recent <see cref="SampleSpeed"/> call (m/s).</summary>
        public float LastSpeed { get; private set; }

        private void Awake()
        {
            _renderers = GetComponentsInChildren<Renderer>(true);
        }

        private void OnEnable()
        {
            _registryIndex = s_Active.Count;
            s_Active.Add(this);
            _lastPosition = transform.position;
            _lastSampleTime = -1f;
        }

        private void OnDisable()
        {
            // Swap-remove keeps unregistration O(1).
            int last = s_Active.Count - 1;
            if (_registryIndex >= 0 && _registryIndex <= last)
            {
                DynamicObject moved = s_Active[last];
                s_Active[_registryIndex] = moved;
                moved._registryIndex = _registryIndex;
                s_Active.RemoveAt(last);
            }
            _registryIndex = -1;
        }

        /// <summary>World-space bounds enclosing all child renderers.</summary>
        public bool TryGetWorldBounds(out Bounds bounds)
        {
            bounds = default;
            bool any = false;
            for (int i = 0; i < _renderers.Length; i++)
            {
                Renderer r = _renderers[i];
                if (r == null || !r.enabled) continue;
                if (!any)
                {
                    bounds = r.bounds;
                    any = true;
                }
                else
                {
                    bounds.Encapsulate(r.bounds);
                }
            }
            return any;
        }

        /// <summary>Measures speed since the previous call. The first call after enabling returns zero.</summary>
        public float SampleSpeed(float time)
        {
            Vector3 position = transform.position;
            float dt = time - _lastSampleTime;
            LastSpeed = _lastSampleTime >= 0f && dt > 1e-5f ? (position - _lastPosition).magnitude / dt : 0f;
            _lastPosition = position;
            _lastSampleTime = time;
            return LastSpeed;
        }
    }
}
