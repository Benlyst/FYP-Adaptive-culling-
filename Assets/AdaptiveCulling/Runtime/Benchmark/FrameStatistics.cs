using System;
using System.Collections.Generic;

namespace AdaptiveCulling.Benchmark
{
    /// <summary>Summary statistics for a series of frame times (milliseconds).</summary>
    [Serializable]
    public struct FrameStatisticsSummary
    {
        public int frames;
        public double meanMs;
        public double stdDevMs;
        public double medianMs;
        public double p95Ms;
        public double p99Ms;
        public double maxMs;
        public double meanFps;
        /// <summary>FPS equivalent of the mean of the slowest 1% of frames ("1% low").</summary>
        public double onePercentLowFps;
    }

    /// <summary>Pure statistics helpers used for the end-of-run summary and covered by unit tests.</summary>
    public static class FrameStatistics
    {
        public static double Mean(IReadOnlyList<double> values)
        {
            if (values == null || values.Count == 0) return 0.0;
            double sum = 0.0;
            for (int i = 0; i < values.Count; i++) sum += values[i];
            return sum / values.Count;
        }

        /// <summary>Sample standard deviation (n − 1).</summary>
        public static double StandardDeviation(IReadOnlyList<double> values)
        {
            if (values == null || values.Count < 2) return 0.0;
            double mean = Mean(values);
            double sumSquares = 0.0;
            for (int i = 0; i < values.Count; i++)
            {
                double d = values[i] - mean;
                sumSquares += d * d;
            }
            return Math.Sqrt(sumSquares / (values.Count - 1));
        }

        /// <summary>Percentile (0–100) of an ascending-sorted list using linear interpolation between ranks.</summary>
        public static double PercentileSorted(IReadOnlyList<double> sorted, double percentile)
        {
            if (sorted == null || sorted.Count == 0) return 0.0;
            if (sorted.Count == 1) return sorted[0];

            double clamped = Math.Max(0.0, Math.Min(100.0, percentile));
            double rank = clamped / 100.0 * (sorted.Count - 1);
            int lower = (int)Math.Floor(rank);
            int upper = (int)Math.Ceiling(rank);
            double fraction = rank - lower;
            return sorted[lower] + (sorted[upper] - sorted[lower]) * fraction;
        }

        public static FrameStatisticsSummary Summarise(IReadOnlyList<double> frameTimesMs)
        {
            var summary = new FrameStatisticsSummary { frames = frameTimesMs?.Count ?? 0 };
            if (summary.frames == 0) return summary;

            var sorted = new List<double>(frameTimesMs);
            sorted.Sort();

            summary.meanMs = Mean(sorted);
            summary.stdDevMs = StandardDeviation(sorted);
            summary.medianMs = PercentileSorted(sorted, 50.0);
            summary.p95Ms = PercentileSorted(sorted, 95.0);
            summary.p99Ms = PercentileSorted(sorted, 99.0);
            summary.maxMs = sorted[sorted.Count - 1];
            summary.meanFps = summary.meanMs > 0.0 ? 1000.0 / summary.meanMs : 0.0;

            int worstCount = Math.Max(1, (int)Math.Ceiling(sorted.Count * 0.01));
            double worstSum = 0.0;
            for (int i = sorted.Count - worstCount; i < sorted.Count; i++) worstSum += sorted[i];
            double worstMean = worstSum / worstCount;
            summary.onePercentLowFps = worstMean > 0.0 ? 1000.0 / worstMean : 0.0;

            return summary;
        }
    }
}
