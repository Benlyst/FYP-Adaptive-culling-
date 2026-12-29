using AdaptiveCulling.Benchmark;
using AdaptiveCulling.Controller;
using AdaptiveCulling.Culling.Portals;
using AdaptiveCulling.Monitoring;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace AdaptiveCulling.UI
{
    /// <summary>
    /// Detailed on-screen diagnostics (<see cref="DemoOverlay"/> is the presentation view): frame timings, draw calls, the active culling
    /// methods, the monitored scene inputs and the benchmark state.
    /// <para>Keys: <b>F1</b> toggle HUD · <b>1–9</b> select configuration C1–C9 · <b>B</b> start a benchmark run · <b>C</b> compare all configurations ·
    /// <b>Esc</b> return to the scene picker.</para>
    /// </summary>
    /// <remarks>Disabled automatically during command-line benchmark runs to avoid measurement overhead.</remarks>
    [DisallowMultipleComponent]
    public sealed class DiagnosticsHud : MonoBehaviour
    {
        [SerializeField] private AdaptiveCullingController controller;
        [SerializeField] private BenchmarkRunner runner;
        [SerializeField] private PortalCullingSystem portalSystem;
        [SerializeField] private bool visible = true;

        private FrameTimingSampler _timing;
        private float _smoothedFrameMs;
        private GUIStyle _style;
        private GUIStyle _header;
        private string _lastSwitch = "—";

        /// <summary>Whether the detailed HUD is drawn. The benchmark keys (B, C) only work while it is.</summary>
        public bool Visible
        {
            get => visible;
            set => visible = value;
        }

        /// <summary>Ignores the configuration keys, for example while configurations are being compared.</summary>
        public bool InputLocked { get; set; }

        internal void Configure(AdaptiveCullingController adaptiveController, BenchmarkRunner benchmarkRunner, PortalCullingSystem portals)
        {
            controller = adaptiveController;
            runner = benchmarkRunner;
            portalSystem = portals;
        }

        private void Awake()
        {
            _timing = FrameTimingSampler.GetOrCreate();
        }

        private void OnEnable()
        {
            if (controller != null) controller.Switched += OnSwitched;
        }

        private void OnDisable()
        {
            if (controller != null) controller.Switched -= OnSwitched;
        }

        private void OnSwitched(CullingSwitchEvent e)
        {
            _lastSwitch = $"{e.from.ToShortString()} → {e.to.ToShortString()} @ {e.realtime:F1}s";
        }

        private void Update()
        {
            float frameMs = Time.unscaledDeltaTime * 1000f;
            _smoothedFrameMs = _smoothedFrameMs <= 0f ? frameMs : Mathf.Lerp(_smoothedFrameMs, frameMs, 0.05f);
            HandleInput();
        }

        private void HandleInput()
        {
            if (WasPressed(KeyId.F1)) visible = !visible;
            if (InputLocked) return;
            if (controller != null)
            {
                for (int i = 0; i < CullingConfigurationExtensions.Count; i++)
                {
                    if (!WasPressed((KeyId)((int)KeyId.Digit1 + i))) continue;
                    var configuration = (CullingConfiguration)i;
                    // C5 and C9 need portal cells; in other scenes they would silently show another configuration.
                    if (controller.MethodController == null || configuration.IsApplicable(controller.MethodController.Capabilities))
                    {
                        controller.SetConfiguration(configuration);
                    }
                }
            }
            if (visible && runner != null && controller != null && WasPressed(KeyId.B)) runner.StartRun(controller.Configuration);
            if (visible && runner != null && WasPressed(KeyId.C)) runner.StartComparison();
            if (WasPressed(KeyId.Escape) && UnityEngine.SceneManagement.SceneManager.sceneCountInBuildSettings > 1)
            {
                UnityEngine.SceneManagement.SceneManager.LoadScene(0);
            }
        }

        private void OnGUI()
        {
            if (!visible) return;
            EnsureStyles();

            GUILayout.BeginArea(new Rect(12f, 12f, 380f, 460f), GUI.skin.box);
            GUILayout.Label("Adaptive Hybrid Culling", _header);

            GUILayout.Label($"Frame   {_smoothedFrameMs,6:F2} ms   ({1000f / Mathf.Max(0.01f, _smoothedFrameMs),5:F0} FPS)", _style);
            if (_timing.HasTiming)
            {
                FrameTiming t = _timing.Latest;
                GUILayout.Label($"CPU     {FrameTimingSampler.CpuWorkMs(t),6:F2} ms   GPU {t.gpuFrameTime,6:F2} ms", _style);
            }
            else
            {
                GUILayout.Label("CPU/GPU timings unavailable (enable Frame Timing Stats)", _style);
            }

            if (controller != null)
            {
                SceneMetrics m = controller.LastMetrics;
                GUILayout.Space(6f);
                GUILayout.Label($"Config  {controller.Configuration.Code()} {controller.Configuration}", _style);
                GUILayout.Label($"Active  {controller.ActiveMethods.ToShortString()}", _style);
                GUILayout.Label($"Raw     {controller.LastDecision.methods.ToShortString()}", _style);
                GUILayout.Label($"Switches {controller.SwitchCount}   last: {_lastSwitch}", _style);
                GUILayout.Label($"Decision cost {controller.LastDecisionCostMs:F3} ms", _style);
                GUILayout.Label($"GPU occlusion (GRD) {(UnityEngine.Rendering.GPUResidentDrawer.IsInstanceOcclusionCullingEnabled() ? "running" : "off")}", _style);

                GUILayout.Space(6f);
                GUILayout.Label("Scene inputs", _header);
                GUILayout.Label($"In frustum   {m.objectsInFrustum}", _style);
                GUILayout.Label($"Moving       {m.movingObjectsInFrustum}", _style);
                GUILayout.Label($"Occlusion    {m.occlusionRatio:P0} ({m.occlusionSamples} rays)", _style);
                GUILayout.Label($"Indoors      {(m.cameraIndoors ? "yes" : "no")}", _style);
                GUILayout.Label($"Bottleneck   {m.bottleneck} (CPU {m.cpuFrameMs:F2} / GPU {m.gpuFrameMs:F2} ms)", _style);
            }

            if (portalSystem != null && portalSystem.CullingActive)
            {
                string cell = portalSystem.CurrentCell != null ? portalSystem.CurrentCell.name : "outside";
                GUILayout.Label($"Portal cell  {cell}   visible cells {portalSystem.VisibleCellCount}/{portalSystem.Cells.Count}", _style);
            }

            if (runner != null)
            {
                GUILayout.Space(6f);
                string status = runner.State switch
                {
                    BenchmarkRunner.RunState.WarmingUp => $"Warming up {runner.StateElapsed:F0}/{runner.WarmupSeconds:F0}s",
                    BenchmarkRunner.RunState.Recording => $"Recording {runner.StateElapsed:F0}/{runner.RecordSeconds:F0}s",
                    BenchmarkRunner.RunState.Finished => "Finished — saved",
                    _ => "Idle",
                };
                if (runner.IsComparing && runner.ComparingConfiguration.HasValue)
                {
                    CullingConfiguration c = runner.ComparingConfiguration.Value;
                    status = $"Comparing {c.Code()} (run {runner.ComparisonIndex}/{runner.ComparisonTotal}) · " + status;
                }
                GUILayout.Label($"Benchmark  {status}", _style);
            }

            GUILayout.FlexibleSpace();
            GUILayout.Label("F1 HUD · 1–9 config · B benchmark · C compare all · Esc menu", _style);
            GUILayout.EndArea();
        }

        private void EnsureStyles()
        {
            if (_style != null) return;
            _style = new GUIStyle(GUI.skin.label) { fontSize = 13, richText = false };
            _header = new GUIStyle(GUI.skin.label) { fontSize = 14, fontStyle = FontStyle.Bold };
        }

        private enum KeyId
        {
            F1,
            B,
            C,
            Escape,
            Digit1,
            Digit2,
            Digit3,
            Digit4,
            Digit5,
            Digit6,
            Digit7,
            Digit8,
            Digit9,
        }

        private static bool WasPressed(KeyId key)
        {
#if ENABLE_INPUT_SYSTEM
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null) return false;
            switch (key)
            {
                case KeyId.F1: return keyboard.f1Key.wasPressedThisFrame;
                case KeyId.B: return keyboard.bKey.wasPressedThisFrame;
                case KeyId.C: return keyboard.cKey.wasPressedThisFrame;
                case KeyId.Escape: return keyboard.escapeKey.wasPressedThisFrame;
                case KeyId.Digit1: return keyboard.digit1Key.wasPressedThisFrame;
                case KeyId.Digit2: return keyboard.digit2Key.wasPressedThisFrame;
                case KeyId.Digit3: return keyboard.digit3Key.wasPressedThisFrame;
                case KeyId.Digit4: return keyboard.digit4Key.wasPressedThisFrame;
                case KeyId.Digit5: return keyboard.digit5Key.wasPressedThisFrame;
                case KeyId.Digit6: return keyboard.digit6Key.wasPressedThisFrame;
                case KeyId.Digit7: return keyboard.digit7Key.wasPressedThisFrame;
                case KeyId.Digit8: return keyboard.digit8Key.wasPressedThisFrame;
                case KeyId.Digit9: return keyboard.digit9Key.wasPressedThisFrame;
                default: return false;
            }
#elif ENABLE_LEGACY_INPUT_MANAGER
            switch (key)
            {
                case KeyId.F1: return Input.GetKeyDown(KeyCode.F1);
                case KeyId.B: return Input.GetKeyDown(KeyCode.B);
                case KeyId.C: return Input.GetKeyDown(KeyCode.C);
                case KeyId.Escape: return Input.GetKeyDown(KeyCode.Escape);
                default: return Input.GetKeyDown(KeyCode.Alpha1 + ((int)key - (int)KeyId.Digit1));
            }
#else
            return false;
#endif
        }
    }
}
