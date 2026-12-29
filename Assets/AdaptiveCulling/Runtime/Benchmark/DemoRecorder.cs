using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using AdaptiveCulling.CameraPaths;
using AdaptiveCulling.Controller;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AdaptiveCulling.Benchmark
{
    /// <summary>
    /// Records what the adaptive system does along the camera path in a normal Play session, so a
    /// run can be reviewed afterwards instead of watched live. For each session it writes:
    /// <list type="bullet">
    /// <item><c>timeline.csv</c> — one row per second plus one row per switch (time, path progress,
    /// camera position, FPS, active methods, scene inputs, decision cost);</item>
    /// <item><c>summary.txt</c> — time spent in each method set, every switch with its reasons, mean FPS;</item>
    /// <item>screenshots of the Game view at the start, at every switch and every few seconds
    /// (usable as Chapter 4 figures).</item>
    /// </list>
    /// Output goes to <c>&lt;project&gt;/Recordings/&lt;Scene&gt;_&lt;timestamp&gt;/</c> in the Editor and to
    /// <c>persistentDataPath/Recordings</c> in a player.
    /// </summary>
    /// <remarks>
    /// Attached automatically to every scene that contains an <see cref="AdaptiveCullingController"/>.
    /// It stays off during command-line benchmark runs and while a benchmark is recording, because
    /// screenshots would distort the measurements. In a player it only runs with <c>-recordDemo</c>, because
    /// screenshots cause visible stutter in a live demonstration.
    /// </remarks>
    [DisallowMultipleComponent]
    public sealed class DemoRecorder : MonoBehaviour
    {
        [Tooltip("Seconds between timeline rows.")]
        [SerializeField, Min(0.1f)] private float sampleInterval = 1f;

        [SerializeField] private bool captureScreenshots = true;

        [Tooltip("Seconds between periodic screenshots (0 = only at start and at switches).")]
        [SerializeField, Min(0f)] private float screenshotInterval = 10f;

        private readonly StringBuilder _timeline = new StringBuilder(64 * 1024);
        private readonly List<string> _switchLog = new List<string>();
        private readonly Dictionary<string, float> _timePerMethodSet = new Dictionary<string, float>();

        private AdaptiveCullingController _controller;
        private CameraPathFollower _path;
        private BenchmarkRunner _runner;
        private string _folder;
        private float _startTime;
        private float _nextSample;
        private float _nextScreenshot;
        private int _framesSinceSample;
        private float _sampleWindowStart;
        private int _totalFrames;
        private int _screenshotIndex;
        private bool _finished;

        public string OutputFolder => _folder;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void RegisterAutoAttach()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (BenchmarkArguments.Parse(Environment.GetCommandLineArgs()).IsBenchmarkLaunch) return;
            if (!Application.isEditor && Array.IndexOf(Environment.GetCommandLineArgs(), "-recordDemo") < 0) return;

            var controller = FindFirstObjectByType<AdaptiveCullingController>();
            if (controller == null || controller.GetComponent<DemoRecorder>() != null) return;
            controller.gameObject.AddComponent<DemoRecorder>();
        }

        private void Start()
        {
            _controller = GetComponent<AdaptiveCullingController>();
            _path = FindFirstObjectByType<CameraPathFollower>();
            _runner = FindFirstObjectByType<BenchmarkRunner>();
            if (_controller == null)
            {
                enabled = false;
                return;
            }

            string root = Application.isEditor
                ? Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? ".", "Recordings")
                : Path.Combine(Application.persistentDataPath, "Recordings");
            _folder = Path.Combine(root, $"{SceneManager.GetActiveScene().name}_{DateTime.Now:yyyyMMdd_HHmmss}");
            Directory.CreateDirectory(_folder);

            _timeline.AppendLine("event,time_s,progress_pct,cam_x,cam_y,cam_z,fps,config,active,raw_decision," +
                                 "objects_in_frustum,moving_in_frustum,occlusion_pct,indoors,bottleneck,cpu_ms,gpu_ms,decision_cost_ms,detail");

            _controller.Switched += OnSwitched;
            _startTime = Time.realtimeSinceStartup;
            _sampleWindowStart = _startTime;
            _nextSample = _startTime + sampleInterval;
            _nextScreenshot = _startTime + 1f; // first frame has rendered by then

            Debug.Log($"[AdaptiveCulling] Demo recording to {_folder}");
        }

        private void OnDestroy()
        {
            if (_controller != null) _controller.Switched -= OnSwitched;
            Finish("stopped");
        }

        private bool Paused => _runner != null && _runner.State == BenchmarkRunner.RunState.Recording;

        private void Update()
        {
            if (_finished || Paused) return;

            float now = Time.realtimeSinceStartup;
            _framesSinceSample++;
            _totalFrames++;

            string active = _controller.ActiveMethods.ToShortString();
            _timePerMethodSet.TryGetValue(active, out float spent);
            _timePerMethodSet[active] = spent + Time.unscaledDeltaTime;

            if (now >= _nextSample)
            {
                float window = now - _sampleWindowStart;
                float fps = window > 0f ? _framesSinceSample / window : 0f;
                AppendRow("sample", fps, null);
                _framesSinceSample = 0;
                _sampleWindowStart = now;
                _nextSample = now + sampleInterval;
            }

            if (captureScreenshots && now >= _nextScreenshot)
            {
                Capture(_screenshotIndex == 0 ? "start" : "periodic");
                _nextScreenshot = screenshotInterval > 0f ? now + screenshotInterval : float.MaxValue;
            }

            if (_path != null && _path.HasFinished) Finish("path complete");
        }

        private void OnSwitched(CullingSwitchEvent e)
        {
            if (_finished || Paused) return;

            string detail = $"{e.from.ToShortString()} -> {e.to.ToShortString()} ({e.reasons})";
            AppendRow("switch", 1f / Mathf.Max(1e-4f, Time.unscaledDeltaTime), detail);

            float t = Time.realtimeSinceStartup - _startTime;
            string where = _path != null ? $"{_path.Progress01 * 100f:F0}% along path" : "";
            _switchLog.Add($"{t,7:F1}s  {where,-18} {detail}");

            if (captureScreenshots) Capture($"switch_{e.to.ToShortString().Replace('+', '-')}");
        }

        private void AppendRow(string evt, float fps, string detail)
        {
            CultureInfo inv = CultureInfo.InvariantCulture;
            SceneMetrics m = _controller.LastMetrics;
            Vector3 p = _controller.Monitor != null && _controller.Monitor.TargetCamera != null
                ? _controller.Monitor.TargetCamera.transform.position
                : Vector3.zero;

            _timeline.Append(evt).Append(',')
                .Append((Time.realtimeSinceStartup - _startTime).ToString("F2", inv)).Append(',')
                .Append(_path != null ? (_path.Progress01 * 100f).ToString("F1", inv) : "").Append(',')
                .Append(p.x.ToString("F1", inv)).Append(',')
                .Append(p.y.ToString("F1", inv)).Append(',')
                .Append(p.z.ToString("F1", inv)).Append(',')
                .Append(fps.ToString("F1", inv)).Append(',')
                .Append(_controller.Configuration.Code()).Append(',')
                .Append(_controller.ActiveMethods.ToShortString()).Append(',')
                .Append(_controller.LastDecision.methods.ToShortString()).Append(',')
                .Append(m.objectsInFrustum).Append(',')
                .Append(m.movingObjectsInFrustum).Append(',')
                .Append((m.occlusionRatio * 100f).ToString("F0", inv)).Append(',')
                .Append(m.cameraIndoors ? 1 : 0).Append(',')
                .Append(m.bottleneck).Append(',')
                .Append(m.cpuFrameMs.ToString("F2", inv)).Append(',')
                .Append(m.gpuFrameMs.ToString("F2", inv)).Append(',')
                .Append(_controller.LastDecisionCostMs.ToString("F3", inv)).Append(',')
                .Append(detail != null ? "\"" + detail + "\"" : "")
                .AppendLine();
        }

        private void Capture(string label)
        {
            float t = Time.realtimeSinceStartup - _startTime;
            string file = Path.Combine(_folder, string.Format(CultureInfo.InvariantCulture, "{0:000}_{1:000.0}s_{2}.png", _screenshotIndex++, t, label));
            ScreenCapture.CaptureScreenshot(file);
        }

        private void Finish(string reason)
        {
            if (_finished || string.IsNullOrEmpty(_folder)) return;
            _finished = true;

            float duration = Time.realtimeSinceStartup - _startTime;
            File.WriteAllText(Path.Combine(_folder, "timeline.csv"), _timeline.ToString());

            var summary = new StringBuilder();
            summary.AppendLine($"Scene:        {SceneManager.GetActiveScene().name}");
            summary.AppendLine($"Recorded:     {DateTime.Now:yyyy-MM-dd HH:mm:ss} ({reason})");
            summary.AppendLine($"Duration:     {duration:F1} s, {_totalFrames} frames, mean {(_totalFrames / Mathf.Max(0.001f, duration)):F1} FPS");
            summary.AppendLine($"Config:       {_controller.Configuration.Code()} {_controller.Configuration}");
            summary.AppendLine($"Switches:     {_switchLog.Count}");
            summary.AppendLine();
            summary.AppendLine("Time in each method set:");
            foreach (KeyValuePair<string, float> entry in _timePerMethodSet)
            {
                summary.AppendLine($"  {entry.Key,-14} {entry.Value,7:F1} s  ({entry.Value / Mathf.Max(0.001f, duration) * 100f:F0}%)");
            }
            summary.AppendLine();
            summary.AppendLine("Switches:");
            foreach (string line in _switchLog) summary.AppendLine("  " + line);

            File.WriteAllText(Path.Combine(_folder, "summary.txt"), summary.ToString());
            Debug.Log($"[AdaptiveCulling] Demo recording saved ({reason}): {_folder}\n{summary}");
        }
    }
}
