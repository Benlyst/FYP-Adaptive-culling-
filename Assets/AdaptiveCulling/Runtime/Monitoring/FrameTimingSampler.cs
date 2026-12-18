using System;
using UnityEngine;

namespace AdaptiveCulling.Monitoring
{
    /// <summary>
    /// Single owner of <see cref="FrameTimingManager"/> capture. Captures timings once per frame,
    /// exposes the latest sample to the logger and accumulates a window average for the scene monitor.
    /// </summary>
    /// <remarks>
    /// Requires <b>Player Settings → Other Settings → Frame Timing Stats</b> to be enabled.
    /// FrameTimingManager reports results with a few frames of latency; this is acceptable because
    /// the decision mechanism only needs a trend over its check window.
    /// </remarks>
    [DefaultExecutionOrder(-1000)]
    [DisallowMultipleComponent]
    public sealed class FrameTimingSampler : MonoBehaviour
    {
        private static FrameTimingSampler s_Instance;

        private readonly FrameTiming[] _buffer = new FrameTiming[1];
        private double _cpuSum;
        private double _gpuSum;
        private int _cpuCount;
        private int _gpuCount;

        /// <summary>Most recent timing returned by FrameTimingManager.</summary>
        public FrameTiming Latest { get; private set; }

        /// <summary>True once at least one valid timing has been received.</summary>
        public bool HasTiming { get; private set; }

        /// <summary>True when the platform reports GPU frame times.</summary>
        public bool HasGpuTiming { get; private set; }

        public static FrameTimingSampler GetOrCreate()
        {
            if (s_Instance != null) return s_Instance;

            s_Instance = FindFirstObjectByType<FrameTimingSampler>();
            if (s_Instance == null)
            {
                s_Instance = new GameObject(nameof(FrameTimingSampler)).AddComponent<FrameTimingSampler>();
            }
            return s_Instance;
        }

        private void Awake()
        {
            if (s_Instance != null && s_Instance != this)
            {
                Debug.LogWarning($"[AdaptiveCulling] Duplicate {nameof(FrameTimingSampler)} removed.", this);
                Destroy(this);
                return;
            }
            s_Instance = this;

            if (!FrameTimingManager.IsFeatureEnabled())
            {
                Debug.LogWarning("[AdaptiveCulling] FrameTimingManager is disabled. Enable 'Frame Timing Stats' in Player Settings " +
                                 "or CPU/GPU timings will be missing.", this);
            }
        }

        private void OnDestroy()
        {
            if (s_Instance == this) s_Instance = null;
        }

        private void Update()
        {
            FrameTimingManager.CaptureFrameTimings();
            if (FrameTimingManager.GetLatestTimings(1, _buffer) == 0) return;

            FrameTiming timing = _buffer[0];
            Latest = timing;
            HasTiming = true;

            double cpu = CpuWorkMs(timing);
            if (cpu > 0.0)
            {
                _cpuSum += cpu;
                _cpuCount++;
            }

            if (timing.gpuFrameTime > 0.0)
            {
                HasGpuTiming = true;
                _gpuSum += timing.gpuFrameTime;
                _gpuCount++;
            }
        }

        /// <summary>
        /// CPU time actually spent working this frame: the slower of the main thread (excluding the
        /// time spent waiting to present) and the render thread.
        /// </summary>
        public static double CpuWorkMs(in FrameTiming timing)
        {
            double main = timing.cpuMainThreadFrameTime - timing.cpuMainThreadPresentWaitTime;
            return Math.Max(main, timing.cpuRenderThreadFrameTime);
        }

        /// <summary>Returns the mean CPU and GPU times since the previous call and starts a new window.</summary>
        public void ConsumeWindowAverage(out float cpuMs, out float gpuMs)
        {
            cpuMs = _cpuCount > 0 ? (float)(_cpuSum / _cpuCount) : 0f;
            gpuMs = _gpuCount > 0 ? (float)(_gpuSum / _gpuCount) : 0f;
            _cpuSum = _gpuSum = 0.0;
            _cpuCount = _gpuCount = 0;
        }
    }
}
