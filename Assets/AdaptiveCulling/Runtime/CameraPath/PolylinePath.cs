using System;
using System.Collections.Generic;
using UnityEngine;

namespace AdaptiveCulling.CameraPaths
{
    /// <summary>
    /// An arc-length parameterised path. Positions are evaluated by distance travelled, so a camera
    /// moving at constant speed covers the same route in the same time on every run
    /// (controlled variable, Thesis Section 3.6.2).
    /// </summary>
    public sealed class PolylinePath
    {
        private readonly Vector3[] _points;
        private readonly float[] _cumulative;

        public float Length { get; }
        public int PointCount => _points.Length;

        public PolylinePath(IReadOnlyList<Vector3> points)
        {
            if (points == null || points.Count < 2) throw new ArgumentException("A path needs at least two points.", nameof(points));

            _points = new Vector3[points.Count];
            _cumulative = new float[points.Count];
            for (int i = 0; i < points.Count; i++)
            {
                _points[i] = points[i];
                if (i > 0) _cumulative[i] = _cumulative[i - 1] + Vector3.Distance(points[i - 1], points[i]);
            }
            Length = _cumulative[_cumulative.Length - 1];
        }

        /// <summary>
        /// Builds a smooth path through <paramref name="controlPoints"/> using centripetal-style
        /// uniform Catmull–Rom interpolation, sampled into a polyline.
        /// </summary>
        public static PolylinePath FromCatmullRom(IReadOnlyList<Vector3> controlPoints, int samplesPerSegment, bool loop)
        {
            if (controlPoints == null || controlPoints.Count < 2)
                throw new ArgumentException("A path needs at least two control points.", nameof(controlPoints));

            samplesPerSegment = Mathf.Max(1, samplesPerSegment);
            int count = controlPoints.Count;
            int segments = loop ? count : count - 1;
            var samples = new List<Vector3>(segments * samplesPerSegment + 1);

            for (int s = 0; s < segments; s++)
            {
                Vector3 p0 = GetPoint(controlPoints, s - 1, loop);
                Vector3 p1 = GetPoint(controlPoints, s, loop);
                Vector3 p2 = GetPoint(controlPoints, s + 1, loop);
                Vector3 p3 = GetPoint(controlPoints, s + 2, loop);

                for (int k = 0; k < samplesPerSegment; k++)
                {
                    samples.Add(CatmullRom(p0, p1, p2, p3, k / (float)samplesPerSegment));
                }
            }
            samples.Add(loop ? controlPoints[0] : controlPoints[count - 1]);
            return new PolylinePath(samples);
        }

        /// <summary>Position at <paramref name="distance"/> metres along the path (clamped).</summary>
        public Vector3 Evaluate(float distance)
        {
            if (distance <= 0f) return _points[0];
            if (distance >= Length) return _points[_points.Length - 1];

            int index = Array.BinarySearch(_cumulative, distance);
            if (index >= 0) return _points[index];

            int upper = ~index;
            int lower = upper - 1;
            float segmentLength = _cumulative[upper] - _cumulative[lower];
            float t = segmentLength > 0f ? (distance - _cumulative[lower]) / segmentLength : 0f;
            return Vector3.LerpUnclamped(_points[lower], _points[upper], t);
        }

        private static Vector3 GetPoint(IReadOnlyList<Vector3> points, int index, bool loop)
        {
            int count = points.Count;
            if (loop) return points[((index % count) + count) % count];
            return points[Mathf.Clamp(index, 0, count - 1)];
        }

        private static Vector3 CatmullRom(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
        {
            float t2 = t * t;
            float t3 = t2 * t;
            return 0.5f * (2f * p1 +
                           (-p0 + p2) * t +
                           (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 +
                           (-p0 + 3f * p1 - 3f * p2 + p3) * t3);
        }
    }
}
