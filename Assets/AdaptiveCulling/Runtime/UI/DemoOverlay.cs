using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using AdaptiveCulling.Benchmark;
using AdaptiveCulling.CameraPaths;
using AdaptiveCulling.Controller;
using AdaptiveCulling.Culling;
using AdaptiveCulling.Decision;
using AdaptiveCulling.Monitoring;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.SceneManagement;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace AdaptiveCulling.UI
{
    /// <summary>
    /// Presentation view for live demonstrations: large frame time and triangle count, the active culling
    /// methods, the five scene inputs against their thresholds, a frame-time graph, a top-down culling map
    /// and a comparison of every configuration at the current camera position.
    /// <para>Keys: <b>1–9</b> configuration · <b>Space</b> pause · <b>← →</b> move along the path ·
    /// <b>V</b> compare here · <b>M</b> map · <b>R</b> restart · <b>H</b> hide · <b>F</b> full screen ·
    /// <b>F1</b> detailed HUD · <b>Esc</b> scene menu.</para>
    /// </summary>
    /// <remarks>
    /// Attached automatically in normal launches and never during command-line benchmark runs, so it cannot
    /// affect measured results. The overlay itself costs some frame time, so the numbers shown here are for
    /// illustration; reported results come from the benchmark.
    /// </remarks>
    [DisallowMultipleComponent]
    public sealed class DemoOverlay : MonoBehaviour
    {
        private const float PathSeconds = 60f;
        private const float CompareSettleSeconds = 1f;
        private const float CompareMeasureSeconds = 1.5f;
        private const int GraphWidth = 300;
        private const int GraphHeight = 90;
        private const float GraphInterval = 0.1f;
        private const int MapSize = 256;
        private const float MapRange = 160f;
        private const int MapObjectsPerFrame = 400;

        private static readonly string[] ConfigurationNames =
        {
            "Frustum only", "Baked occlusion", "GPU occlusion", "Distance culling", "Portal culling",
            "Adaptive", "Baked + distance", "GPU + distance", "Baked + distance + portal",
        };

        private static readonly CullingMethod[] ChipMethods =
        {
            CullingMethod.Frustum, CullingMethod.BakedOcclusion, CullingMethod.GpuOcclusion,
            CullingMethod.Distance, CullingMethod.Portal,
        };

        private static readonly string[] ChipNames = { "Frustum", "Baked", "GPU", "Distance", "Portal" };

        private static readonly Color32 Panel = new Color32(16, 18, 22, 225);
        private static readonly Color32 Dim = new Color32(60, 64, 72, 255);
        private static readonly Color32 Accent = new Color32(88, 196, 128, 255);
        private static readonly Color32 Grey = new Color32(96, 100, 108, 255);
        private static readonly Color32 Red = new Color32(235, 92, 80, 255);
        private static readonly Color32 Blue = new Color32(90, 150, 245, 255);
        private static readonly Color32 Yellow = new Color32(245, 200, 80, 255);
        private static readonly Color32 MapBackground = new Color32(24, 27, 33, 255);

        private struct ComparisonRow
        {
            public CullingConfiguration configuration;
            public CullingMethod methods;
            public float milliseconds;
            public double triangles; // negative when the counter does not show what was removed
        }

        private AdaptiveCullingController _controller;
        private BenchmarkRunner _runner;
        private CameraPathFollower _path;
        private DiagnosticsHud _hud;
        private Camera _camera;
        private ProfilerRecorder _triangles;

        private bool _visible = true;
        private bool _showMap = true;
        private bool _comparing;
        private string _compareStatus = "";
        private readonly List<ComparisonRow> _rows = new List<ComparisonRow>();

        // Text, refreshed four times a second so that it stays readable.
        private float _textTime;
        private int _textFrames;
        private string _title = "", _frameText = "", _fpsText = "", _triangleText = "", _statusText = "", _progressText = "";
        private readonly string[] _inputValues = new string[5];
        private readonly string[] _inputRules = new string[5];
        private readonly bool[] _inputTriggered = new bool[5];
        private float _lastSwitchTime = -1f;

        // Frame-time graph (one column per interval, newest on the right).
        private readonly float[] _graph = new float[GraphWidth];
        private readonly byte[] _graphMarks = new byte[GraphWidth];
        private int _graphHead;
        private float _graphTime;
        private int _graphFrames;
        private byte _pendingMark;
        private float _graphMax = 4f;
        private Texture2D _graphTexture;
        private Color32[] _graphPixels;

        // Culling map.
        private Renderer[] _mapRenderers;
        private Bounds[] _mapBounds;
        private bool[] _mapDynamic;
        private byte[] _mapStates;
        private int _mapCursor;
        private readonly int[] _mapCounts = new int[4];
        private readonly int[] _mapShown = new int[4];
        private readonly Plane[] _planes = new Plane[6];
        private Texture2D _mapTexture;
        private Color32[] _mapPixels;
        private float _nextMapRedraw;

        private GUIStyle _huge, _large, _normal, _small, _chip;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void RegisterAutoAttach()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (BenchmarkArguments.Parse(Environment.GetCommandLineArgs()).IsBenchmarkLaunch) return;

            var controller = FindFirstObjectByType<AdaptiveCullingController>();
            if (controller == null || controller.GetComponent<DemoOverlay>() != null) return;
            controller.gameObject.AddComponent<DemoOverlay>();
        }

        private void Awake()
        {
            useGUILayout = false;
            _controller = GetComponent<AdaptiveCullingController>();
            _runner = FindFirstObjectByType<BenchmarkRunner>();
            _path = FindFirstObjectByType<CameraPathFollower>();
            _hud = FindFirstObjectByType<DiagnosticsHud>();
            if (_hud != null) _hud.Visible = false;

            _graphTexture = CreateTexture(GraphWidth, GraphHeight, out _graphPixels);
            _mapTexture = CreateTexture(MapSize, MapSize, out _mapPixels);
        }

        private void OnEnable()
        {
            _triangles = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Triangles Count");
            if (_controller == null) return;
            _controller.Switched += OnSwitched;
            _controller.ConfigurationChanged += OnConfigurationChanged;
        }

        private void OnDisable()
        {
            _triangles.Dispose();
            if (_controller == null) return;
            _controller.Switched -= OnSwitched;
            _controller.ConfigurationChanged -= OnConfigurationChanged;
        }

        private void OnDestroy()
        {
            Destroy(_graphTexture);
            Destroy(_mapTexture);
        }

        private IEnumerator Start()
        {
            _camera = _controller != null && _controller.Monitor != null ? _controller.Monitor.TargetCamera : Camera.main;
            CollectMapObjects();
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;

            yield return null; // let the path follower finish its own Start
            if (_path != null) _path.PlayFromStart(PathSeconds); // the same speed as the benchmark
        }

        private void OnSwitched(CullingSwitchEvent e)
        {
            _lastSwitchTime = Time.realtimeSinceStartup;
            if (_pendingMark == 0) _pendingMark = 1;
        }

        private void OnConfigurationChanged(CullingConfiguration configuration)
        {
            _pendingMark = 2;
            _lastSwitchTime = -1f;
        }

        private bool BenchmarkBusy => _runner != null && (_runner.IsComparing ||
            _runner.State == BenchmarkRunner.RunState.WarmingUp || _runner.State == BenchmarkRunner.RunState.Recording);

        private void Update()
        {
            if (_controller == null || BenchmarkBusy) return;

            HandleInput();
            SampleGraph();
            RefreshText();
            if (_visible && _showMap && !_comparing) UpdateMap();
        }

        // ---------------------------------------------------------------- Controls

        private void HandleInput()
        {
            if (Pressed(DemoKey.Hide)) _visible = !_visible;
            if (Pressed(DemoKey.Map)) _showMap = !_showMap;
            if (Pressed(DemoKey.FullScreen)) Screen.fullScreen = !Screen.fullScreen;
            if (_comparing || _path == null) return;

            if (Pressed(DemoKey.Pause))
            {
                _rows.Clear();
                if (_path.IsPlaying) _path.Pause();
                else if (_path.HasFinished) _path.PlayFromStart(PathSeconds);
                else _path.Resume();
            }
            if (Pressed(DemoKey.Restart))
            {
                _rows.Clear();
                _path.PlayFromStart(PathSeconds);
            }
            if (Pressed(DemoKey.Back)) Jump(-0.05f);
            if (Pressed(DemoKey.Forward)) Jump(0.05f);
            if (Pressed(DemoKey.Compare))
            {
                if (_rows.Count > 0) _rows.Clear();
                else StartCoroutine(CompareHere());
            }
        }

        private void Jump(float amount)
        {
            _rows.Clear();
            _path.HoldAt(Mathf.Clamp01(_path.Progress01 + amount));
        }

        /// <summary>Holds the camera and measures every applicable configuration for a moment at this view.</summary>
        private IEnumerator CompareHere()
        {
            _comparing = true;
            _rows.Clear();
            if (_hud != null) _hud.InputLocked = true;
            _path.Pause();
            CullingConfiguration original = _controller.Configuration;

            for (int i = 0; i < CullingConfigurationExtensions.Count; i++)
            {
                var configuration = (CullingConfiguration)i;
                if (!configuration.IsApplicable(_controller.MethodController.Capabilities)) continue;

                _compareStatus = $"Measuring {configuration.Code()} {ConfigurationNames[i]} at this view…";
                _controller.SetConfiguration(configuration);
                float until = Time.realtimeSinceStartup + CompareSettleSeconds;
                while (Time.realtimeSinceStartup < until) yield return null;

                float elapsed = 0f;
                double triangles = 0;
                int frames = 0;
                bool counterReliable = _triangles.Valid;
                while (elapsed < CompareMeasureSeconds)
                {
                    yield return null;
                    elapsed += Time.unscaledDeltaTime;
                    triangles += _triangles.Valid ? _triangles.LastValue : 0;
                    counterReliable &= !_controller.ActiveMethods.Has(CullingMethod.GpuOcclusion);
                    frames++;
                }

                _rows.Add(new ComparisonRow
                {
                    configuration = configuration,
                    methods = _controller.ActiveMethods,
                    milliseconds = elapsed * 1000f / frames,
                    triangles = counterReliable ? triangles / frames : -1,
                });
            }

            _controller.SetConfiguration(original);
            _comparing = false;
            if (_hud != null) _hud.InputLocked = false;
        }

        // ---------------------------------------------------------------- Data

        private void RefreshText()
        {
            _textTime += Time.unscaledDeltaTime;
            _textFrames++;
            if (_textTime < 0.25f && _title.Length > 0) return;

            CultureInfo inv = CultureInfo.InvariantCulture;
            float ms = _textTime * 1000f / _textFrames;
            _textTime = 0f;
            _textFrames = 0;

            CullingConfiguration configuration = _controller.Configuration;
            CullingMethod active = _controller.ActiveMethods;
            _title = $"{configuration.Code()}  {ConfigurationNames[(int)configuration]}";
            _frameText = ms.ToString("F2", inv) + " ms";
            _fpsText = (1000f / Mathf.Max(0.01f, ms)).ToString("F0", inv) + " FPS";

            // Unity counts triangles before GPU occlusion removes them, so the counter is not shown then.
            if (active.Has(CullingMethod.GpuOcclusion)) _triangleText = "Triangles: not measurable with GPU occlusion";
            else if (_triangles.Valid) _triangleText = "Triangles drawn: " + Millions(_triangles.LastValue);
            else _triangleText = "Triangles: unavailable";

            _progressText = _path == null ? "" : _path.HasFinished ? "End of path (R to restart)"
                : (_path.IsPlaying ? "" : "Paused   ") + $"{_path.Progress01 * 100f:F0}% of path";

            if (!configuration.IsAdaptive())
            {
                _statusText = "Fixed configuration: the methods never change.";
                return;
            }

            SceneMetrics m = _controller.LastMetrics;
            AdaptiveCullingSettings s = _controller.Settings;
            DecisionReason reasons = _controller.LastDecision.reasons;
            SetInput(0, m.objectsInFrustum.ToString("N0", inv), $"many at {s.manyObjectsInView}+", (reasons & DecisionReason.ManyObjectsInView) != 0);
            SetInput(1, m.movingObjectsInFrustum.ToString(inv), $"many at {s.manyMovingObjects}+", (reasons & DecisionReason.ManyMovingObjects) != 0);
            SetInput(2, (m.occlusionRatio * 100f).ToString("F0", inv) + "%", $"high at {s.highOcclusionRatio * 100f:F0}%+", (reasons & DecisionReason.HighOcclusion) != 0);
            SetInput(3, m.cameraIndoors ? "Yes" : "No", "portal culling", m.cameraIndoors);
            SetInput(4, m.bottleneck.ToString().ToUpperInvariant(), "slower processor", m.bottleneck == Bottleneck.Cpu || m.bottleneck == Bottleneck.Gpu);

            CullingMethod wanted = _controller.LastDecision.methods;
            if (wanted != active) _statusText = $"Wants {Describe(wanted)}, waiting for {s.hysteresisChecks} checks in a row";
            else if (_lastSwitchTime >= 0f) _statusText = $"Switches: {_controller.SwitchCount}   last {Time.realtimeSinceStartup - _lastSwitchTime:F0} s ago";
            else _statusText = $"Switches: {_controller.SwitchCount}";
        }

        private void SetInput(int index, string value, string rule, bool triggered)
        {
            _inputValues[index] = value;
            _inputRules[index] = rule;
            _inputTriggered[index] = triggered;
        }

        private static string Millions(double triangles)
        {
            return (triangles / 1e6).ToString("F2", CultureInfo.InvariantCulture) + " M";
        }

        private static string Describe(CullingMethod set)
        {
            string text = "";
            for (int i = 1; i < ChipMethods.Length; i++)
            {
                if (set.Has(ChipMethods[i])) text += (text.Length > 0 ? " + " : "") + ChipNames[i];
            }
            return text.Length > 0 ? text : "Frustum only";
        }

        private void SampleGraph()
        {
            _graphTime += Time.unscaledDeltaTime;
            _graphFrames++;
            if (_graphTime < GraphInterval) return;

            _graph[_graphHead] = _graphTime * 1000f / _graphFrames;
            _graphMarks[_graphHead] = _pendingMark;
            _pendingMark = 0;
            _graphHead = (_graphHead + 1) % GraphWidth;
            _graphTime = 0f;
            _graphFrames = 0;
            if (_visible && !_comparing) DrawGraph();
        }

        private void DrawGraph()
        {
            float peak = 0f;
            for (int i = 0; i < GraphWidth; i++) peak = Mathf.Max(peak, _graph[i]);
            _graphMax = Mathf.Max(2f, Mathf.Ceil(peak));

            Fill(_graphPixels, MapBackground);
            for (int x = 0; x < GraphWidth; x++)
            {
                int index = (_graphHead + x) % GraphWidth;
                int height = Mathf.Clamp(Mathf.RoundToInt(_graph[index] / _graphMax * GraphHeight), 0, GraphHeight);
                byte mark = _graphMarks[index];
                for (int y = 0; y < GraphHeight; y++)
                {
                    if (y < height) _graphPixels[y * GraphWidth + x] = Accent;
                    else if (mark == 1) _graphPixels[y * GraphWidth + x] = Yellow;
                    else if (mark == 2) _graphPixels[y * GraphWidth + x] = Color.white;
                }
            }
            _graphTexture.SetPixels32(_graphPixels);
            _graphTexture.Apply(false);
        }

        // ---------------------------------------------------------------- Culling map

        private void CollectMapObjects()
        {
            MeshRenderer[] all = FindObjectsByType<MeshRenderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            _mapRenderers = all;
            _mapBounds = new Bounds[all.Length];
            _mapDynamic = new bool[all.Length];
            _mapStates = new byte[all.Length];
            for (int i = 0; i < all.Length; i++)
            {
                _mapBounds[i] = all[i].bounds;
                _mapDynamic[i] = all[i].GetComponentInParent<DynamicObject>() != null;
            }
        }

        /// <summary>
        /// Classifies a few objects per frame: outside the view, sent to be drawn, or hidden by distance or
        /// portal culling. Unity does not report which objects its occlusion culling removed, so those are
        /// not marked.
        /// </summary>
        private void UpdateMap()
        {
            if (_camera == null || _mapRenderers == null || _mapRenderers.Length == 0) return;

            GeometryUtility.CalculateFrustumPlanes(_camera, _planes);
            int budget = Mathf.Min(MapObjectsPerFrame, _mapRenderers.Length);
            while (budget-- > 0)
            {
                int i = _mapCursor;
                Renderer r = _mapRenderers[i];
                if (r != null)
                {
                    if (_mapDynamic[i]) _mapBounds[i] = r.bounds;
                    byte state = 0;
                    if (GeometryUtility.TestPlanesAABB(_planes, _mapBounds[i]))
                    {
                        HideReason reason = RendererVisibility.GetReason(r);
                        state = (byte)((reason & HideReason.Portal) != 0 ? 3 : (reason & HideReason.Distance) != 0 ? 2 : 1);
                    }
                    _mapStates[i] = state;
                    _mapCounts[state]++;
                }

                if (++_mapCursor < _mapRenderers.Length) continue;
                _mapCursor = 0;
                for (int s = 0; s < _mapCounts.Length; s++)
                {
                    _mapShown[s] = _mapCounts[s];
                    _mapCounts[s] = 0;
                }
            }

            if (Time.unscaledTime < _nextMapRedraw) return;
            _nextMapRedraw = Time.unscaledTime + 0.1f;
            DrawMap();
        }

        private void DrawMap()
        {
            Fill(_mapPixels, MapBackground);
            Vector3 centre = _camera.transform.position;
            const float scale = MapSize * 0.5f / MapRange;

            // Draw objects outside the view first so that the ones that matter stay on top.
            for (int pass = 0; pass < 2; pass++)
            {
                for (int i = 0; i < _mapBounds.Length; i++)
                {
                    byte state = _mapStates[i];
                    if ((pass == 0) != (state == 0)) continue;
                    Vector3 p = _mapBounds[i].center - centre;
                    if (Mathf.Abs(p.x) >= MapRange || Mathf.Abs(p.z) >= MapRange) continue;
                    Dot(MapSize / 2 + (int)(p.x * scale), MapSize / 2 + (int)(p.z * scale), StateColour(state));
                }
            }

            // View direction, with the horizontal field of view, and the distance-culling limit.
            float half = Mathf.Atan(Mathf.Tan(_camera.fieldOfView * 0.5f * Mathf.Deg2Rad) * _camera.aspect);
            Vector3 forward = _camera.transform.forward;
            float heading = Mathf.Atan2(forward.x, forward.z);
            Line(heading - half);
            Line(heading + half);
            if (_controller.ActiveMethods.Has(CullingMethod.Distance))
            {
                float radius = _controller.Settings.layerCullDistance * scale;
                for (int a = 0; a < 360; a += 2)
                {
                    float angle = a * Mathf.Deg2Rad;
                    Pixel(MapSize / 2 + (int)(Mathf.Sin(angle) * radius), MapSize / 2 + (int)(Mathf.Cos(angle) * radius), Yellow);
                }
            }
            for (int x = -3; x <= 3; x++)
                for (int y = -3; y <= 3; y++) Pixel(MapSize / 2 + x, MapSize / 2 + y, Color.white);

            _mapTexture.SetPixels32(_mapPixels);
            _mapTexture.Apply(false);
        }

        private static Color32 StateColour(int state)
        {
            switch (state)
            {
                case 1: return Accent;
                case 2: return Red;
                case 3: return Blue;
                default: return Dim;
            }
        }

        private void Line(float heading)
        {
            float dx = Mathf.Sin(heading), dy = Mathf.Cos(heading);
            for (int d = 0; d < MapSize; d++) Pixel(MapSize / 2 + (int)(dx * d), MapSize / 2 + (int)(dy * d), Color.white);
        }

        private void Dot(int x, int y, Color32 colour)
        {
            Pixel(x, y, colour);
            Pixel(x + 1, y, colour);
            Pixel(x, y + 1, colour);
            Pixel(x + 1, y + 1, colour);
        }

        private void Pixel(int x, int y, Color32 colour)
        {
            if (x >= 0 && y >= 0 && x < MapSize && y < MapSize) _mapPixels[y * MapSize + x] = colour;
        }

        // ---------------------------------------------------------------- Drawing

        private void OnGUI()
        {
            if (Event.current.type != EventType.Repaint || _controller == null || BenchmarkBusy) return;
            EnsureStyles();

            // Lay out for a 1080-line screen and scale, so it is readable on any display or projector.
            float scale = Screen.height / 1080f;
            Matrix4x4 previous = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            float width = Screen.width / scale;

            if (_comparing)
            {
                Box(new Rect(width * 0.5f - 380f, 960f, 760f, 60f), Panel);
                Text(new Rect(width * 0.5f - 360f, 960f, 720f, 60f), _compareStatus, _large, Color.white);
            }
            else if (_visible)
            {
                if (_hud == null || !_hud.Visible) DrawMainPanel();
                if (_showMap) DrawMapPanel(width);
                if (_rows.Count > 0) DrawComparison(width);
                Box(new Rect(0f, 1040f, width, 40f), Panel);
                Text(new Rect(20f, 1040f, width - 40f, 40f),
                    "1–9 configuration    Space pause    ← → move    V compare here    M map    R restart    F full screen    H hide    F1 details    Esc menu",
                    _small, Color.white);
            }
            GUI.matrix = previous;
        }

        private void DrawMainPanel()
        {
            bool adaptive = _controller.Configuration.IsAdaptive();
            Box(new Rect(20f, 20f, 500f, adaptive ? 660f : 440f), Panel);
            Text(new Rect(40f, 32f, 460f, 40f), _title, _large, Accent);
            Text(new Rect(40f, 72f, 300f, 76f), _frameText, _huge, Color.white);
            Text(new Rect(330f, 90f, 180f, 40f), _fpsText, _large, Color.white);
            Text(new Rect(40f, 148f, 460f, 32f), _triangleText, _normal, Color.white);

            for (int i = 0; i < ChipMethods.Length; i++)
            {
                bool on = _controller.ActiveMethods.Has(ChipMethods[i]);
                var chip = new Rect(40f + i * 93f, 190f, 88f, 36f);
                Box(chip, on ? Accent : Dim);
                Text(chip, ChipNames[i], _chip, on ? Color.black : (Color)new Color32(165, 170, 178, 255));
            }

            Text(new Rect(40f, 236f, 460f, 30f), _statusText, _small, Yellow);

            Text(new Rect(40f, 272f, 300f, 26f), "Frame time, last 30 s", _small, Color.white);
            Text(new Rect(370f, 272f, 130f, 26f), $"top = {_graphMax:F0} ms", _small, Color.white);
            GUI.DrawTexture(new Rect(40f, 300f, 460f, 110f), _graphTexture, ScaleMode.StretchToFill, false);
            Text(new Rect(40f, 412f, 460f, 26f), _progressText, _small, Color.white);
            if (!adaptive) return;

            Text(new Rect(40f, 450f, 460f, 30f), "What the system measures", _normal, Color.white);
            DrawInput(0, "Objects in view");
            DrawInput(1, "Moving nearby");
            DrawInput(2, "Occlusion");
            DrawInput(3, "Indoors");
            DrawInput(4, "Bottleneck");
        }

        private void DrawInput(int row, string label)
        {
            float y = 486f + row * 36f;
            Color colour = _inputTriggered[row] ? (Color)Accent : Color.white;
            Text(new Rect(40f, y, 180f, 32f), label, _normal, colour);
            Text(new Rect(220f, y, 120f, 32f), _inputValues[row], _normal, colour);
            Text(new Rect(340f, y, 170f, 32f), _inputRules[row], _small, colour);
        }

        private void DrawMapPanel(float width)
        {
            float x = width - 400f;
            Box(new Rect(x, 20f, 380f, 580f), Panel);
            Text(new Rect(x + 20f, 28f, 340f, 34f), "Culling map (top view)", _normal, Color.white);
            GUI.DrawTexture(new Rect(x + 20f, 66f, 340f, 340f), _mapTexture, ScaleMode.StretchToFill, false);
            Legend(x, 416f, Accent, $"Sent to be drawn: {_mapShown[1]:N0}");
            Legend(x, 446f, Red, $"Removed by distance: {_mapShown[2]:N0}");
            Legend(x, 476f, Blue, $"Removed by portals: {_mapShown[3]:N0}");
            Legend(x, 506f, Grey, $"Outside the view: {_mapShown[0]:N0}");

            CullingMethod active = _controller.ActiveMethods;
            bool occlusion = active.Has(CullingMethod.BakedOcclusion) || active.Has(CullingMethod.GpuOcclusion);
            Text(new Rect(x + 20f, 540f, 345f, 50f),
                occlusion ? "Occlusion is on: it also removes hidden\ngreen objects, which Unity does not list." : "Occlusion is off: green objects are drawn\neven when something hides them.",
                _small, occlusion ? (Color)Yellow : Color.white);
        }

        private void Legend(float x, float y, Color32 colour, string text)
        {
            Box(new Rect(x + 20f, y + 7f, 16f, 16f), colour);
            Text(new Rect(x + 46f, y, 320f, 30f), text, _small, Color.white);
        }

        private void DrawComparison(float width)
        {
            const float panelWidth = 900f;
            float height = 100f + _rows.Count * 36f;
            float x = 540f + Mathf.Max(0f, (width - 960f - panelWidth) * 0.5f);
            float y = 1020f - height;
            Box(new Rect(x, y, panelWidth, height), Panel);
            Text(new Rect(x + 20f, y + 8f, 860f, 34f), "Every configuration at this exact view (V to close)", _normal, Color.white);

            float slowest = 0.01f;
            float baseline = _rows[0].milliseconds;
            foreach (ComparisonRow row in _rows) slowest = Mathf.Max(slowest, row.milliseconds);

            for (int i = 0; i < _rows.Count; i++)
            {
                ComparisonRow row = _rows[i];
                bool adaptive = row.configuration.IsAdaptive();
                float ry = y + 48f + i * 36f;
                string name = $"{row.configuration.Code()} {ConfigurationNames[(int)row.configuration]}";
                Text(new Rect(x + 20f, ry, 290f, 32f), name, _small, adaptive ? (Color)Accent : Color.white);
                Box(new Rect(x + 310f, ry + 5f, 270f * row.milliseconds / slowest, 22f), adaptive ? Accent : Grey);
                string change = i == 0 ? "" : $"{(row.milliseconds / baseline - 1f) * 100f:+0;-0;0}%";
                Text(new Rect(x + 595f, ry, 90f, 32f), $"{row.milliseconds:F2} ms", _small, Color.white);
                Text(new Rect(x + 690f, ry, 70f, 32f), change, _small, Color.white);
                Text(new Rect(x + 765f, ry, 125f, 32f), row.triangles < 0 ? "tris n/a" : Millions(row.triangles) + " tris", _small, Color.white);
            }
            Text(new Rect(x + 20f, y + height - 44f, 860f, 34f),
                "Short live sample. The reported results come from the 60 s benchmark runs.", _small, Yellow);
        }

        private static void Box(Rect rect, Color32 colour)
        {
            Color previous = GUI.color;
            GUI.color = colour;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = previous;
        }

        private static void Text(Rect rect, string text, GUIStyle style, Color colour)
        {
            Color previous = GUI.contentColor;
            GUI.contentColor = colour;
            GUI.Label(rect, text, style);
            GUI.contentColor = previous;
        }

        private void EnsureStyles()
        {
            if (_huge != null) return;
            _huge = CreateStyle(58, FontStyle.Bold, TextAnchor.MiddleLeft);
            _large = CreateStyle(28, FontStyle.Bold, TextAnchor.MiddleLeft);
            _normal = CreateStyle(22, FontStyle.Normal, TextAnchor.MiddleLeft);
            _small = CreateStyle(17, FontStyle.Normal, TextAnchor.MiddleLeft);
            _chip = CreateStyle(17, FontStyle.Bold, TextAnchor.MiddleCenter);
        }

        private static GUIStyle CreateStyle(int size, FontStyle fontStyle, TextAnchor alignment)
        {
            var style = new GUIStyle(GUI.skin.label)
            {
                fontSize = size,
                fontStyle = fontStyle,
                alignment = alignment,
                wordWrap = false,
                richText = false,
                padding = new RectOffset(0, 0, 0, 0),
            };
            style.normal.textColor = Color.white;
            return style;
        }

        private static Texture2D CreateTexture(int width, int height, out Color32[] pixels)
        {
            pixels = new Color32[width * height];
            Fill(pixels, MapBackground);
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.DontSave,
            };
            texture.SetPixels32(pixels);
            texture.Apply(false);
            return texture;
        }

        private static void Fill(Color32[] pixels, Color32 colour)
        {
            for (int i = 0; i < pixels.Length; i++) pixels[i] = colour;
        }

        // ---------------------------------------------------------------- Input

        private enum DemoKey
        {
            Pause,
            Restart,
            Back,
            Forward,
            Compare,
            Map,
            Hide,
            FullScreen,
        }

        private static bool Pressed(DemoKey key)
        {
#if ENABLE_INPUT_SYSTEM
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null) return false;
            switch (key)
            {
                case DemoKey.Pause: return keyboard.spaceKey.wasPressedThisFrame;
                case DemoKey.Restart: return keyboard.rKey.wasPressedThisFrame;
                case DemoKey.Back: return keyboard.leftArrowKey.wasPressedThisFrame;
                case DemoKey.Forward: return keyboard.rightArrowKey.wasPressedThisFrame;
                case DemoKey.Compare: return keyboard.vKey.wasPressedThisFrame;
                case DemoKey.Map: return keyboard.mKey.wasPressedThisFrame;
                case DemoKey.Hide: return keyboard.hKey.wasPressedThisFrame;
                default: return keyboard.fKey.wasPressedThisFrame;
            }
#elif ENABLE_LEGACY_INPUT_MANAGER
            switch (key)
            {
                case DemoKey.Pause: return Input.GetKeyDown(KeyCode.Space);
                case DemoKey.Restart: return Input.GetKeyDown(KeyCode.R);
                case DemoKey.Back: return Input.GetKeyDown(KeyCode.LeftArrow);
                case DemoKey.Forward: return Input.GetKeyDown(KeyCode.RightArrow);
                case DemoKey.Compare: return Input.GetKeyDown(KeyCode.V);
                case DemoKey.Map: return Input.GetKeyDown(KeyCode.M);
                case DemoKey.Hide: return Input.GetKeyDown(KeyCode.H);
                default: return Input.GetKeyDown(KeyCode.F);
            }
#else
            return false;
#endif
        }
    }
}
