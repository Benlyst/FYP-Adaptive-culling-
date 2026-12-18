using System.Collections.Generic;
using UnityEngine;

namespace AdaptiveCulling.CameraPaths
{
    /// <summary>
    /// Moves the camera along a predefined path at constant speed so every benchmark run sees the
    /// same views (Thesis Section 3.6.2). Waypoints are the children of <see cref="waypointRoot"/>,
    /// in hierarchy order. The camera looks a fixed distance ahead along the (Catmull–Rom smoothed) path.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CameraPathFollower : MonoBehaviour
    {
        [SerializeField] private Transform waypointRoot;
        [SerializeField, Range(1, 64)] private int samplesPerSegment = 16;
        [SerializeField] private bool loop;

        [Tooltip("Speed in m/s. Overridden when the benchmark runner sets a fixed path duration.")]
        [SerializeField, Min(0.1f)] private float speed = 8f;

        [Tooltip("How far ahead along the path the camera looks (m).")]
        [SerializeField, Min(0.5f)] private float lookAhead = 6f;

        [SerializeField] private bool playOnStart = true;

        private PolylinePath _path;
        private float _distance;

        public bool IsPlaying { get; private set; }
        public bool HasFinished => !loop && _path != null && _distance >= _path.Length;
        public float PathLength => _path?.Length ?? 0f;
        public float Progress01 => _path != null && _path.Length > 0f ? Mathf.Clamp01(_distance / _path.Length) : 0f;
        public float Speed => speed;

        internal void Configure(Transform waypoints, float metresPerSecond, bool loopPath)
        {
            waypointRoot = waypoints;
            speed = metresPerSecond;
            loop = loopPath;
        }

        private void Awake()
        {
            BuildPath();
        }

        private void Start()
        {
            ResetToStart();
            if (playOnStart) IsPlaying = true;
        }

        /// <summary>Rebuilds the path from the waypoint hierarchy.</summary>
        public void BuildPath()
        {
            _path = null;
            if (waypointRoot == null || waypointRoot.childCount < 2) return;

            var points = new List<Vector3>(waypointRoot.childCount);
            for (int i = 0; i < waypointRoot.childCount; i++) points.Add(waypointRoot.GetChild(i).position);
            if (Reversed) points.Reverse();
            _path = PolylinePath.FromCatmullRom(points, samplesPerSegment, loop);
        }

        /// <summary>Places the camera at the start of the path, facing along it, and stops.</summary>
        public void ResetToStart()
        {
            IsPlaying = false;
            _distance = 0f;
            if (_path == null) return;
            transform.position = _path.Evaluate(0f);
            Vector3 forward = _path.Evaluate(lookAhead) - transform.position;
            if (forward.sqrMagnitude > 1e-6f) transform.rotation = Quaternion.LookRotation(forward, Vector3.up);
        }

        /// <summary>Restarts from the beginning so that the whole path takes <paramref name="durationSeconds"/>.</summary>
        public void PlayFromStart(float durationSeconds)
        {
            ResetToStart();
            if (_path != null && durationSeconds > 0f) speed = _path.Length / durationSeconds;
            IsPlaying = true;
        }

        /// <summary>True when the waypoints are followed from last to first.</summary>
        public bool Reversed { get; private set; }

        /// <summary>Chooses the direction of travel, rebuilds the path and returns to its start.</summary>
        public void SetReversed(bool reversed)
        {
            Reversed = reversed;
            BuildPath();
            ResetToStart();
        }

        /// <summary>Holds the camera at a fraction (0–1) of the path, facing along it.</summary>
        public void HoldAt(float progress01)
        {
            IsPlaying = false;
            if (_path == null) return;
            // Stop short of the end so that there is always path left to look along.
            _distance = Mathf.Clamp(progress01 * _path.Length, 0f, Mathf.Max(0f, _path.Length - lookAhead));
            transform.position = _path.Evaluate(_distance);
            Vector3 forward = _path.Evaluate(_distance + lookAhead) - transform.position;
            if (forward.sqrMagnitude > 1e-6f) transform.rotation = Quaternion.LookRotation(forward, Vector3.up);
        }

        public void Pause() => IsPlaying = false;
        public void Resume() => IsPlaying = true;

        private void Update()
        {
            if (!IsPlaying || _path == null) return;

            _distance += speed * Time.deltaTime;
            if (loop && _distance > _path.Length) _distance %= _path.Length;
            else if (_distance >= _path.Length)
            {
                _distance = _path.Length;
                IsPlaying = false;
            }

            Vector3 position = _path.Evaluate(_distance);
            float aheadDistance = _distance + lookAhead;
            if (loop) aheadDistance %= _path.Length;
            Vector3 ahead = _path.Evaluate(aheadDistance);

            transform.position = position;
            Vector3 forward = ahead - position;
            // Orientation is a pure function of the distance travelled (no frame-rate-dependent smoothing),
            // so every configuration sees exactly the same view at the same point on the path.
            if (forward.sqrMagnitude > 1e-6f) transform.rotation = Quaternion.LookRotation(forward, Vector3.up);
        }

        private void OnDrawGizmos()
        {
            if (waypointRoot == null || waypointRoot.childCount < 2) return;
            Gizmos.color = new Color(1f, 0.4f, 0.1f, 0.9f);
            var points = new List<Vector3>(waypointRoot.childCount);
            for (int i = 0; i < waypointRoot.childCount; i++) points.Add(waypointRoot.GetChild(i).position);
            PolylinePath preview = PolylinePath.FromCatmullRom(points, 8, loop);
            const float step = 2f;
            Vector3 previous = preview.Evaluate(0f);
            for (float d = step; d <= preview.Length + step; d += step)
            {
                Vector3 next = preview.Evaluate(d);
                Gizmos.DrawLine(previous, next);
                previous = next;
            }
        }
    }
}
