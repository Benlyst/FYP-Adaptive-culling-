using UnityEngine;

namespace AdaptiveCulling.SceneTools
{
    /// <summary>
    /// Moves an object back and forth along a straight lane, wrapping at the end. Position is a pure
    /// function of elapsed time, so traffic is in the same place at the same moment on every run.
    /// Used for the vehicles in the dynamic (highway) test scene.
    /// </summary>
    public sealed class LinearMover : MonoBehaviour
    {
        [SerializeField] private Vector3 direction = Vector3.forward;
        [SerializeField, Min(0f)] private float speed = 15f;
        [SerializeField, Min(1f)] private float laneLength = 400f;
        [SerializeField, Min(0f)] private float startOffset;

        private Vector3 _laneStart;
        private Vector3 _unitDirection;
        private float _startTime;

        internal void Configure(Vector3 moveDirection, float metresPerSecond, float length, float offset)
        {
            direction = moveDirection;
            speed = metresPerSecond;
            laneLength = length;
            startOffset = offset;
        }

        private void Start()
        {
            _unitDirection = direction.sqrMagnitude > 0f ? direction.normalized : Vector3.forward;
            _laneStart = transform.position - _unitDirection * startOffset;
            _startTime = Time.time;
        }

        private void Update()
        {
            float travelled = (startOffset + speed * (Time.time - _startTime)) % laneLength;
            transform.position = _laneStart + _unitDirection * travelled;
        }
    }
}
