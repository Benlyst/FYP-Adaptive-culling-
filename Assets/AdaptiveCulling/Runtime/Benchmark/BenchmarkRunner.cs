using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using AdaptiveCulling.CameraPaths;
using AdaptiveCulling.Controller;
using AdaptiveCulling.UI;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AdaptiveCulling.Benchmark
{
    /// <summary>
    /// Runs one benchmark following the procedure in Thesis Section 3.7.4:
    /// apply the configuration → warm up without recording (camera held at the path start) →
    /// play the camera path for a fixed duration while logging every frame → save → optionally quit.
    /// </summary>
    /// <remarks>
    /// When the player is launched with <c>-cullingConfig</c> the run starts automatically; otherwise
    /// it can be started from the HUD or by calling <see cref="StartRun"/>.
    /// V-Sync is disabled and the frame rate is uncapped for the run (Section 3.6.2).
    /// </remarks>
    [DisallowMultipleComponent]
    public sealed class BenchmarkRunner : MonoBehaviour
    {
        public enum RunState
        {
            Idle,
            WarmingUp,
            Recording,
            Finished,
        }

        [SerializeField] private AdaptiveCullingController controller;
        [SerializeField] private CameraPathFollower cameraPath;
        [SerializeField] private BenchmarkLogger logger;
        [SerializeField] private DiagnosticsHud hud;

        [Header("Defaults (overridable from the command line)")]
        [SerializeField, Min(0f)] private float warmupSeconds = 10f;
        [SerializeField, Min(1f)] private float recordSeconds = 60f;
        [SerializeField] private string outputDirectory = "";

        [Header("Editor comparison (prototyping aid)")]
        [SerializeField, Min(0f)] private float comparisonWarmupSeconds = 8f;
        [SerializeField, Min(1f)] private float comparisonRecordSeconds = 45f;
        [Tooltip("Idle time between runs so heat from one run affects the next as little as possible.")]
        [SerializeField, Min(0f)] private float comparisonCooldownSeconds = 5f;

        private BenchmarkArguments _arguments;
        private Coroutine _routine;

        public RunState State { get; private set; } = RunState.Idle;
        public float StateElapsed => Time.realtimeSinceStartup - _stateStart;
        public float WarmupSeconds => warmupSeconds;
        public float RecordSeconds => recordSeconds;
        public string LastOutputPath => logger != null ? logger.LastCsvPath : null;

        /// <summary>True while a comparison of all configurations is running.</summary>
        public bool IsComparing { get; private set; }

        /// <summary>Configuration currently being measured during a comparison.</summary>
        public CullingConfiguration? ComparingConfiguration { get; private set; }

        /// <summary>1-based index of the current comparison run, and the total number of runs.</summary>
        public int ComparisonIndex { get; private set; }
        public int ComparisonTotal { get; private set; }

        private float _stateStart;
        private int _runIndex = 1;

        public event Action<RunState> StateChanged;

        internal void Configure(AdaptiveCullingController adaptiveController, CameraPathFollower path,
                                BenchmarkLogger benchmarkLogger, DiagnosticsHud diagnosticsHud)
        {
            controller = adaptiveController;
            cameraPath = path;
            logger = benchmarkLogger;
            hud = diagnosticsHud;
        }

        private void Start()
        {
            _arguments = BenchmarkArguments.Parse(Environment.GetCommandLineArgs());
            if (!_arguments.IsBenchmarkLaunch) return;

            if (_arguments.WarmupSeconds.HasValue) warmupSeconds = _arguments.WarmupSeconds.Value;
            if (_arguments.DurationSeconds.HasValue) recordSeconds = _arguments.DurationSeconds.Value;
            if (!string.IsNullOrEmpty(_arguments.OutputDirectory)) outputDirectory = _arguments.OutputDirectory;
            _runIndex = _arguments.RunIndex;

            // The HUD's OnGUI work would add overhead to the measurement; hide it unless requested.
            if (hud != null) hud.enabled = _arguments.ShowHud;

            if (controller != null)
            {
                controller.OverrideThresholds(_arguments.ManyObjects, _arguments.ManyMoving,
                                              _arguments.HighOcclusion, _arguments.HysteresisChecks);
            }
            if (_arguments.ReversePath && cameraPath != null) cameraPath.SetReversed(true);
            if (_arguments.CpuLoadMs > 0f)
            {
                gameObject.AddComponent<CpuLoadGenerator>().Milliseconds = _arguments.CpuLoadMs;
            }

            if (_arguments.VisualCheck) _routine = StartCoroutine(VisualCheckRoutine());
            else StartRun(_arguments.Configuration);
        }

        private IEnumerator VisualCheckRoutine()
        {
            if (controller == null || controller.MethodController == null || cameraPath == null)
            {
                Debug.LogError("[AdaptiveCulling] BenchmarkRunner is missing references.", this);
                if (_arguments != null && _arguments.QuitWhenFinished) Quit(2);
                yield break;
            }

            yield return null; // let every other component finish its Start
            yield return StartCoroutine(VisualCheck.Run(controller, cameraPath, outputDirectory));
            _routine = null;
            if (_arguments.QuitWhenFinished) Quit();
        }

        /// <summary>Starts a run with <paramref name="configuration"/>. Ignored while a run is in progress.</summary>
        public void StartRun(CullingConfiguration configuration)
        {
            if (IsComparing || State == RunState.WarmingUp || State == RunState.Recording) return;
            if (controller == null || controller.MethodController == null || cameraPath == null || logger == null)
            {
                Debug.LogError("[AdaptiveCulling] BenchmarkRunner is missing references.", this);
                if (_arguments != null && _arguments.QuitWhenFinished) Quit(2);
                return;
            }
            if (!IsApplicable(configuration))
            {
                // Measuring it anyway would record a different configuration under this name.
                Debug.LogError($"[AdaptiveCulling] {configuration.Code()} is not applicable in this scene; no run was recorded.", this);
                if (_arguments != null && _arguments.QuitWhenFinished) Quit(2);
                return;
            }
            _routine = StartCoroutine(RunRoutine(configuration, outputDirectory, true, warmupSeconds, recordSeconds));
        }

        private bool IsApplicable(CullingConfiguration configuration)
        {
            return controller.MethodController != null &&
                   configuration.IsApplicable(controller.MethodController.Capabilities);
        }

        /// <summary>
        /// Prototyping aid: runs the same camera path with every applicable configuration (C1–C9) in one
        /// Play session and writes a side-by-side comparison. Editor numbers include Editor overhead,
        /// so the final results must still come from standalone builds (Section 3.6.2).
        /// </summary>
        public void StartComparison()
        {
            if (IsComparing || State == RunState.WarmingUp || State == RunState.Recording) return;
            if (controller == null || controller.MethodController == null || cameraPath == null || logger == null)
            {
                Debug.LogError("[AdaptiveCulling] BenchmarkRunner is missing references.", this);
                if (_arguments != null && _arguments.QuitWhenFinished) Quit(2);
                return;
            }
            _routine = StartCoroutine(ComparisonRoutine());
        }

        /// <summary>
        /// Runs every applicable configuration and then the same list backwards (an ABBA order).
        /// Any steady drift during the session, such as the laptop heating up, affects every configuration equally in the average, instead of making later
        /// configurations look slower.
        /// </summary>
        private IEnumerator ComparisonRoutine()
        {
            IsComparing = true;
            string root = Application.isEditor
                ? Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? ".", "Results")
                : Path.Combine(Application.persistentDataPath, "Results");
            string sceneName = SceneManager.GetActiveScene().name;
            string folder = Path.Combine(root, $"Compare_{sceneName}_{DateTime.Now:yyyyMMdd_HHmmss}");
            Directory.CreateDirectory(folder);

            CullingConfiguration[] configurations =
                Array.FindAll((CullingConfiguration[])Enum.GetValues(typeof(CullingConfiguration)), IsApplicable);
            var order = new List<CullingConfiguration>(configurations);
            for (int i = configurations.Length - 1; i >= 0; i--) order.Add(configurations[i]);

            var results = new Dictionary<CullingConfiguration, List<BenchmarkRunSummary>>();
            var runLog = new StringBuilder();
            ComparisonTotal = order.Count;

            for (int i = 0; i < order.Count; i++)
            {
                CullingConfiguration configuration = order[i];
                ComparingConfiguration = configuration;
                ComparisonIndex = i + 1;

                yield return StartCoroutine(RunRoutine(configuration, folder, false, comparisonWarmupSeconds, comparisonRecordSeconds));

                BenchmarkRunSummary s = logger.LastSummary;
                if (s != null)
                {
                    if (!results.TryGetValue(configuration, out List<BenchmarkRunSummary> list))
                        results[configuration] = list = new List<BenchmarkRunSummary>();
                    list.Add(s);
                    runLog.AppendLine(string.Format(CultureInfo.InvariantCulture, "  run {0,2}: {1}  {2,7:F3} ms",
                        i + 1, configuration.Code(), s.frameStatistics.meanMs));
                }

                if (i < order.Count - 1 && comparisonCooldownSeconds > 0f)
                {
                    float until = Time.realtimeSinceStartup + comparisonCooldownSeconds;
                    while (Time.realtimeSinceStartup < until) yield return null;
                }
            }

            ComparingConfiguration = null;
            IsComparing = false;
            _routine = null;

            string table = BuildComparisonTable(sceneName, configurations, results, runLog.ToString());
            File.WriteAllText(Path.Combine(folder, "comparison.txt"), table);
            Debug.Log($"[AdaptiveCulling] Comparison saved to {folder}\n{table}");
        }

        private string BuildComparisonTable(string sceneName, CullingConfiguration[] configurations,
                                            Dictionary<CullingConfiguration, List<BenchmarkRunSummary>> results, string runLog)
        {
            CultureInfo inv = CultureInfo.InvariantCulture;
            var table = new StringBuilder();
            table.AppendLine($"Scene: {sceneName}   Editor: {Application.isEditor}   " +
                             $"Warm-up {comparisonWarmupSeconds:F0}s, recording {comparisonRecordSeconds:F0}s, " +
                             "each configuration in order, then in reverse (values averaged over both runs)");
            table.AppendLine();
            table.AppendLine("Config                 Mean FPS  Mean ms  p95 ms  p99 ms  1% low  Draw calls   Triangles  Switches  GPU occl.  vs C1");

            double baselineMs = 0;
            foreach (CullingConfiguration configuration in configurations)
            {
                if (!results.TryGetValue(configuration, out List<BenchmarkRunSummary> runs) || runs.Count == 0) continue;

                double meanMs = 0, p95 = 0, p99 = 0, low = 0, draws = 0, tris = 0, switches = 0;
                bool gpuOcclusion = false;
                foreach (BenchmarkRunSummary r in runs)
                {
                    meanMs += r.frameStatistics.meanMs;
                    p95 += r.frameStatistics.p95Ms;
                    p99 += r.frameStatistics.p99Ms;
                    low += r.frameStatistics.onePercentLowFps;
                    draws += r.meanDrawCalls;
                    tris += r.meanTriangles;
                    switches += r.switchCount;
                    gpuOcclusion |= r.gpuOcclusionActiveAtEnd;
                }
                int n = runs.Count;
                meanMs /= n; p95 /= n; p99 /= n; low /= n; draws /= n; tris /= n; switches /= n;

                if (configuration == CullingConfiguration.FrustumOnly) baselineMs = meanMs;
                string change = baselineMs > 0 ? ((meanMs - baselineMs) / baselineMs * 100.0).ToString("+0.0;-0.0;0.0", inv) + "%" : "";

                table.AppendLine(string.Format(inv,
                    "{0,-22} {1,8:F1} {2,8:F3} {3,7:F2} {4,7:F2} {5,7:F1} {6,11:F0} {7,11:N0} {8,9:F1} {9,10} {10,7}",
                    configuration.Code() + " " + configuration, 1000.0 / meanMs, meanMs, p95, p99, low, draws, tris,
                    switches, gpuOcclusion ? "yes" : "-", change));
            }

            table.AppendLine();
            table.AppendLine("Runs in order:");
            table.Append(runLog);
            table.AppendLine();
            table.AppendLine("Lower ms is better. 'vs C1' is the change in mean frame time against the frustum-only baseline.");
            table.AppendLine("Editor numbers include Editor overhead; final results must come from standalone builds (Section 3.6.2).");
            return table.ToString();
        }

        private IEnumerator RunRoutine(CullingConfiguration configuration, string outputFolder, bool allowQuit,
                                       float warmup, float record)
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;

            controller.SetConfiguration(configuration);
            cameraPath.ResetToStart();

            SetState(RunState.WarmingUp);
            while (StateElapsed < warmup) yield return null;

            var run = new BenchmarkRunInfo
            {
                sceneName = SceneManager.GetActiveScene().name,
                configuration = configuration,
                runIndex = _runIndex,
                warmupSeconds = warmup,
                durationSeconds = record,
                reversePath = cameraPath.Reversed,
                cpuLoadMs = _arguments != null ? _arguments.CpuLoadMs : 0f,
            };

            cameraPath.PlayFromStart(record);
            logger.BeginRecording(run);
            SetState(RunState.Recording);

            while (StateElapsed < record) yield return null;

            logger.EndRecording(outputFolder);
            cameraPath.Pause();
            SetState(RunState.Finished);
            if (!IsComparing) _routine = null;
            _runIndex++;

            if (allowQuit && _arguments != null && _arguments.QuitWhenFinished)
            {
                yield return null;
                Quit();
            }
        }

        private void SetState(RunState state)
        {
            State = state;
            _stateStart = Time.realtimeSinceStartup;
            StateChanged?.Invoke(state);
        }

        private static void Quit(int exitCode = 0)
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit(exitCode);
#endif
        }
    }
}
