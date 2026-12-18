using System.Diagnostics;
using UnityEngine;

namespace AdaptiveCulling.Benchmark
{
    /// <summary>
    /// Keeps the main thread busy for a fixed time every frame, standing in for game logic. Used with
    /// <c>-cpuLoad &lt;ms&gt;</c> to create the CPU-bound workload that the normal test scenes never reach.
    /// The load is the same in every configuration.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CpuLoadGenerator : MonoBehaviour
    {
        public float Milliseconds { get; set; }

        private void Update()
        {
            if (Milliseconds <= 0f) return;
            long end = Stopwatch.GetTimestamp() + (long)(Milliseconds * 0.001 * Stopwatch.Frequency);
            while (Stopwatch.GetTimestamp() < end) { }
        }
    }
}
