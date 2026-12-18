using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using AdaptiveCulling.Controller;
using AdaptiveCulling.Monitoring;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;

namespace AdaptiveCulling.Benchmark
{
    /// <summary>Identifies one benchmark run; written into file names and the summary.</summary>
    [Serializable]
    public struct BenchmarkRunInfo
    {
        public string sceneName;
        public CullingConfiguration configuration;
        public int runIndex;
        public float warmupSeconds;
        public float durationSeconds;
        public bool reversePath;
        public float cpuLoadMs;
    }

    /// <summary>
    /// Records the metrics of Thesis Section 3.7.1 every frame during the recording phase:
    /// frame time, CPU and GPU frame times (FrameTimingManager), and draw calls, batches,
    /// SetPass calls and triangles (ProfilerRecorder). It also records the adaptive system's active
    /// methods, decision cost and switches.
    /// </summary>
    /// <remarks>
    /// Samples are stored in a pre-allocated buffer and written to disk only after recording ends,
    /// so no file I/O or string formatting happens inside the measured interval.
    /// Output: one per-frame CSV and one JSON summary per run.
    /// </remarks>
    [DefaultExecutionOrder(900)]
    [DisallowMultipleComponent]
    public sealed class BenchmarkLogger : MonoBehaviour
    {
        private const string CsvHeader =
            "frame,time_s,frame_ms,cpu_frame_ms,cpu_main_ms,cpu_render_ms,gpu_ms," +
            "draw_calls,batches,setpass_calls,triangles," +
            "active_methods,evaluated,switched,decision_cost_ms," +
            "objects_in_frustum,moving_in_frustum,occlusion_ratio,indoors,bottleneck," +
            "cpu_work_ms,cpu_present_wait_ms";

        private struct FrameSample
        {
            public int frame;
            public float time;
            public float frameMs;
            public float cpuFrameMs;
            public float cpuMainMs;
            public float cpuRenderMs;
            public float gpuMs;
            public float cpuWorkMs;
            public float cpuPresentWaitMs;
            public long drawCalls;
            public long batches;
            public long setPassCalls;
            public long triangles;
            public CullingMethod methods;
            public bool evaluated;
            public bool switched;
            public float decisionCostMs;
            public SceneMetrics metrics;
        }

        [SerializeField] private AdaptiveCullingController controller;

        [Tooltip("Pre-allocated sample capacity (frames). Grows if exceeded.")]
        [SerializeField, Min(1000)] private int initialCapacity = 60000;

        private readonly List<FrameSample> _samples = new List<FrameSample>();
        private readonly List<double> _frameTimes = new List<double>();
        private FrameTimingSampler _timing;
        private ProfilerRecorder _drawCalls;
        private ProfilerRecorder _batches;
        private ProfilerRecorder _setPassCalls;
        private ProfilerRecorder _triangles;
        private BenchmarkRunInfo _run;
        private float _recordStart;
        private int _frameIndex;
        private int _switches;
        private double _decisionCostSum;
        private int _decisionCount;

        public bool IsRecording { get; private set; }
        public string LastCsvPath { get; private set; }
        public string LastSummaryPath { get; private set; }
        public BenchmarkRunSummary LastSummary { get; private set; }
        public int RecordedFrames => _samples.Count;

        internal void Configure(AdaptiveCullingController adaptiveController)
        {
            controller = adaptiveController;
        }

        private void Awake()
        {
            _timing = FrameTimingSampler.GetOrCreate();
            _samples.Capacity = initialCapacity;
            _frameTimes.Capacity = initialCapacity;
        }

        private void OnEnable()
        {
            _drawCalls = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Draw Calls Count");
            _batches = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Batches Count");
            _setPassCalls = ProfilerRecorder.StartNew(ProfilerCategory.Render, "SetPass Calls Count");
            _triangles = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Triangles Count");
        }

        private void OnDisable()
        {
            _drawCalls.Dispose();
            _batches.Dispose();
            _setPassCalls.Dispose();
            _triangles.Dispose();
        }

        public void BeginRecording(BenchmarkRunInfo run)
        {
            _run = run;
            _samples.Clear();
            _frameTimes.Clear();
            _frameIndex = 0;
            _switches = 0;
            _decisionCostSum = 0.0;
            _decisionCount = 0;
            _recordStart = Time.realtimeSinceStartup;
            IsRecording = true;

            if (!_drawCalls.Valid)
            {
                Debug.LogWarning("[AdaptiveCulling] 'Draw Calls Count' recorder is not valid in this player. " +
                                 "Use a Development Build if draw-call data is required.", this);
            }
        }

        private void LateUpdate()
        {
            if (!IsRecording) return;

            FrameTiming timing = _timing.Latest;
            var sample = new FrameSample
            {
                frame = _frameIndex++,
                time = Time.realtimeSinceStartup - _recordStart,
                frameMs = Time.unscaledDeltaTime * 1000f,
                cpuFrameMs = (float)timing.cpuFrameTime,
                cpuMainMs = (float)timing.cpuMainThreadFrameTime,
                cpuRenderMs = (float)timing.cpuRenderThreadFrameTime,
                gpuMs = (float)timing.gpuFrameTime,
                // cpuFrameTime covers the whole frame, including waiting for the GPU, so it tracks
                // frame_ms. The work time is the same measure the scene monitor uses (input 5).
                cpuWorkMs = (float)FrameTimingSampler.CpuWorkMs(timing),
                cpuPresentWaitMs = (float)timing.cpuMainThreadPresentWaitTime,
                drawCalls = _drawCalls.Valid ? _drawCalls.LastValue : -1,
                batches = _batches.Valid ? _batches.LastValue : -1,
                setPassCalls = _setPassCalls.Valid ? _setPassCalls.LastValue : -1,
                triangles = _triangles.Valid ? _triangles.LastValue : -1,
            };

            if (controller != null)
            {
                sample.methods = controller.ActiveMethods;
                sample.evaluated = controller.EvaluatedThisFrame;
                sample.switched = controller.SwitchedThisFrame;
                sample.decisionCostMs = sample.evaluated ? (float)controller.LastDecisionCostMs : 0f;
                sample.metrics = controller.LastMetrics;

                if (sample.switched) _switches++;
                if (sample.evaluated)
                {
                    _decisionCostSum += controller.LastDecisionCostMs;
                    _decisionCount++;
                }
            }

            _samples.Add(sample);
            _frameTimes.Add(sample.frameMs);
        }

        /// <summary>Stops recording and writes the CSV and JSON summary to <paramref name="outputDirectory"/>.</summary>
        public void EndRecording(string outputDirectory)
        {
            if (!IsRecording) return;
            IsRecording = false;

            if (string.IsNullOrEmpty(outputDirectory))
            {
                outputDirectory = Path.Combine(Application.persistentDataPath, "Benchmarks");
            }
            outputDirectory = ExpandHome(outputDirectory);
            Directory.CreateDirectory(outputDirectory);

            string stem = string.Format(CultureInfo.InvariantCulture, "{0}_{1}_run{2:00}_{3:yyyyMMdd_HHmmss}",
                Sanitize(_run.sceneName), _run.configuration.Code(), _run.runIndex, DateTime.Now);

            LastCsvPath = Path.Combine(outputDirectory, stem + ".csv");
            LastSummaryPath = Path.Combine(outputDirectory, stem + ".json");

            WriteCsv(LastCsvPath);
            LastSummary = BuildSummary();
            File.WriteAllText(LastSummaryPath, JsonUtility.ToJson(LastSummary, true));

            Debug.Log($"[AdaptiveCulling] Benchmark saved: {LastCsvPath}");
        }

        private void WriteCsv(string path)
        {
            var builder = new StringBuilder(_samples.Count * 160);
            builder.AppendLine(CsvHeader);
            CultureInfo inv = CultureInfo.InvariantCulture;

            foreach (FrameSample s in _samples)
            {
                builder.Append(s.frame).Append(',')
                    .Append(s.time.ToString("F4", inv)).Append(',')
                    .Append(s.frameMs.ToString("F3", inv)).Append(',')
                    .Append(s.cpuFrameMs.ToString("F3", inv)).Append(',')
                    .Append(s.cpuMainMs.ToString("F3", inv)).Append(',')
                    .Append(s.cpuRenderMs.ToString("F3", inv)).Append(',')
                    .Append(s.gpuMs.ToString("F3", inv)).Append(',')
                    .Append(s.drawCalls).Append(',')
                    .Append(s.batches).Append(',')
                    .Append(s.setPassCalls).Append(',')
                    .Append(s.triangles).Append(',')
                    .Append(s.methods.ToShortString()).Append(',')
                    .Append(s.evaluated ? 1 : 0).Append(',')
                    .Append(s.switched ? 1 : 0).Append(',')
                    .Append(s.decisionCostMs.ToString("F4", inv)).Append(',')
                    .Append(s.metrics.objectsInFrustum).Append(',')
                    .Append(s.metrics.movingObjectsInFrustum).Append(',')
                    .Append(s.metrics.occlusionRatio.ToString("F3", inv)).Append(',')
                    .Append(s.metrics.cameraIndoors ? 1 : 0).Append(',')
                    .Append(s.metrics.bottleneck).Append(',')
                    .Append(s.cpuWorkMs.ToString("F3", inv)).Append(',')
                    .Append(s.cpuPresentWaitMs.ToString("F3", inv))
                    .AppendLine();
            }

            File.WriteAllText(path, builder.ToString());
        }

        private BenchmarkRunSummary BuildSummary()
        {
            FrameStatisticsSummary stats = FrameStatistics.Summarise(_frameTimes);

            double cpuSum = 0, cpuWorkSum = 0, gpuSum = 0, drawSum = 0, triSum = 0;
            int gpuCount = 0, drawCount = 0, triCount = 0;
            foreach (FrameSample s in _samples)
            {
                cpuSum += s.cpuFrameMs;
                cpuWorkSum += s.cpuWorkMs;
                if (s.gpuMs > 0f) { gpuSum += s.gpuMs; gpuCount++; }
                if (s.drawCalls >= 0) { drawSum += s.drawCalls; drawCount++; }
                if (s.triangles >= 0) { triSum += s.triangles; triCount++; }
            }

            var settings = controller != null ? controller.Settings : null;
            return new BenchmarkRunSummary
            {
                scene = _run.sceneName,
                configuration = _run.configuration.ToString(),
                configurationCode = _run.configuration.Code(),
                runIndex = _run.runIndex,
                warmupSeconds = _run.warmupSeconds,
                durationSeconds = _run.durationSeconds,
                timestampUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                unityVersion = Application.unityVersion,
                isDevelopmentBuild = Debug.isDebugBuild,
                isEditor = Application.isEditor,
                platform = Application.platform.ToString(),
                operatingSystem = SystemInfo.operatingSystem,
                deviceModel = SystemInfo.deviceModel,
                processor = SystemInfo.processorType,
                graphicsDevice = SystemInfo.graphicsDeviceName,
                graphicsApi = SystemInfo.graphicsDeviceType.ToString(),
                systemMemoryMb = SystemInfo.systemMemorySize,
                screenWidth = Screen.width,
                screenHeight = Screen.height,
                vSyncCount = QualitySettings.vSyncCount,
                targetFrameRate = Application.targetFrameRate,
                renderPipeline = GraphicsSettings.currentRenderPipeline != null ? GraphicsSettings.currentRenderPipeline.name : "Built-in",
                frameStatistics = stats,
                reversePath = _run.reversePath,
                cpuLoadMs = _run.cpuLoadMs,
                meanCpuFrameMs = _samples.Count > 0 ? cpuSum / _samples.Count : 0,
                meanCpuWorkMs = _samples.Count > 0 ? cpuWorkSum / _samples.Count : 0,
                meanGpuFrameMs = gpuCount > 0 ? gpuSum / gpuCount : 0,
                meanDrawCalls = drawCount > 0 ? drawSum / drawCount : -1,
                meanTriangles = triCount > 0 ? triSum / triCount : -1,
                switchCount = _switches,
                gpuOcclusionActiveAtEnd = GPUResidentDrawer.IsInstanceOcclusionCullingEnabled(),
                decisionEvaluations = _decisionCount,
                meanDecisionCostMs = _decisionCount > 0 ? _decisionCostSum / _decisionCount : 0,
                checkIntervalFrames = settings != null ? settings.checkIntervalFrames : 0,
                hysteresisChecks = settings != null ? settings.hysteresisChecks : 0,
                manyObjectsInView = settings != null ? settings.manyObjectsInView : 0,
                manyMovingObjects = settings != null ? settings.manyMovingObjects : 0,
                highOcclusionRatio = settings != null ? settings.highOcclusionRatio : 0,
                bottleneckRatio = settings != null ? settings.bottleneckRatio : 0,
                layerCullDistance = settings != null ? settings.layerCullDistance : 0,
                monitorRadius = settings != null ? settings.monitorRadius : 0,
                gpuOcclusionCostCheck = settings != null && settings.gpuOcclusionCostCheck,
                enableDistanceImmediately = settings != null && settings.enableDistanceImmediately,
            };
        }

        private static string Sanitize(string value)
        {
            if (string.IsNullOrEmpty(value)) return "Scene";
            foreach (char c in Path.GetInvalidFileNameChars()) value = value.Replace(c, '_');
            return value.Replace(' ', '_');
        }

        private static string ExpandHome(string path)
        {
            if (!path.StartsWith("~", StringComparison.Ordinal)) return path;
            string home = Environment.GetFolderPath(Environment.SpecialFolder.Personal);
            return Path.Combine(home, path.Substring(1).TrimStart('/', '\\'));
        }
    }

    /// <summary>JSON summary written next to each run's CSV.</summary>
    [Serializable]
    public sealed class BenchmarkRunSummary
    {
        public string scene;
        public string configuration;
        public string configurationCode;
        public int runIndex;
        public float warmupSeconds;
        public float durationSeconds;
        public string timestampUtc;

        public string unityVersion;
        public bool isDevelopmentBuild;
        public bool isEditor;
        public string platform;
        public string operatingSystem;
        public string deviceModel;
        public string processor;
        public string graphicsDevice;
        public string graphicsApi;
        public int systemMemoryMb;
        public int screenWidth;
        public int screenHeight;
        public int vSyncCount;
        public int targetFrameRate;
        public string renderPipeline;

        public FrameStatisticsSummary frameStatistics;
        public bool reversePath;
        public float cpuLoadMs;
        /// <summary>Whole CPU frame including waits; close to the frame time. Use <see cref="meanCpuWorkMs"/> for CPU cost.</summary>
        public double meanCpuFrameMs;
        public double meanCpuWorkMs;
        public double meanGpuFrameMs;
        public double meanDrawCalls;
        public double meanTriangles;
        public int switchCount;
        /// <summary>Whether the GPU Resident Drawer reported instance occlusion culling as enabled when the run ended.</summary>
        public bool gpuOcclusionActiveAtEnd;
        public int decisionEvaluations;
        public double meanDecisionCostMs;

        public int checkIntervalFrames;
        public int hysteresisChecks;
        public int manyObjectsInView;
        public int manyMovingObjects;
        public float highOcclusionRatio;
        public float bottleneckRatio;
        public float layerCullDistance;
        public float monitorRadius;
        public bool gpuOcclusionCostCheck;
        public bool enableDistanceImmediately;
    }
}
