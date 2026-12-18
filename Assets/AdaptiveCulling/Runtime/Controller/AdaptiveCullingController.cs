using System;
using System.Diagnostics;
using AdaptiveCulling.Culling;
using AdaptiveCulling.Decision;
using AdaptiveCulling.Monitoring;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace AdaptiveCulling.Controller
{
    /// <summary>A committed change of the active culling methods.</summary>
    public readonly struct CullingSwitchEvent
    {
        public readonly int frame;
        public readonly float realtime;
        public readonly CullingMethod from;
        public readonly CullingMethod to;
        public readonly DecisionReason reasons;

        public CullingSwitchEvent(int frame, float realtime, CullingMethod from, CullingMethod to, DecisionReason reasons)
        {
            this.frame = frame;
            this.realtime = realtime;
            this.from = from;
            this.to = to;
            this.reasons = reasons;
        }
    }

    /// <summary>
    /// Orchestrates the adaptive hybrid culling system (Thesis Figure 3.1):
    /// every <c>N</c> frames the <see cref="SceneMonitor"/> samples the scene, the
    /// <see cref="DecisionEngine"/> applies the rules of Table 3.6, the
    /// <see cref="HysteresisCullingSelector"/> suppresses short-lived changes, and the
    /// <see cref="CullingMethodController"/> applies the result.
    /// In a fixed configuration (C1–C5, C7–C9) the decision loop is bypassed.
    /// </summary>
    [DefaultExecutionOrder(-50)]
    [DisallowMultipleComponent]
    public sealed class AdaptiveCullingController : MonoBehaviour
    {
        [SerializeField] private AdaptiveCullingSettings settings;
        [SerializeField] private SceneMonitor monitor;
        [SerializeField] private CullingMethodController methodController;
        [SerializeField] private CullingConfiguration configuration = CullingConfiguration.Adaptive;

        private DecisionEngine _engine;
        private HysteresisCullingSelector _selector;
        private int _framesSinceCheck;
        private bool _started;

        public CullingConfiguration Configuration => configuration;
        public AdaptiveCullingSettings Settings => settings;
        public SceneMonitor Monitor => monitor;
        public CullingMethodController MethodController => methodController;

        /// <summary>Methods currently applied to the engine.</summary>
        public CullingMethod ActiveMethods => methodController != null ? methodController.Active : CullingMethod.Frustum;

        /// <summary>The most recent raw decision (before hysteresis).</summary>
        public CullingDecision LastDecision { get; private set; }

        /// <summary>The most recent scene metrics.</summary>
        public SceneMetrics LastMetrics { get; private set; }

        /// <summary>CPU cost of the most recent evaluation (monitor + rules + hysteresis), in milliseconds.</summary>
        public double LastDecisionCostMs { get; private set; }

        /// <summary>True during the frame in which an evaluation ran (used by the logger).</summary>
        public bool EvaluatedThisFrame { get; private set; }

        /// <summary>True during the frame in which the applied methods changed.</summary>
        public bool SwitchedThisFrame { get; private set; }

        public int SwitchCount { get; private set; }

        public event Action<CullingSwitchEvent> Switched;
        public event Action<CullingConfiguration> ConfigurationChanged;

        internal void Configure(AdaptiveCullingSettings cullingSettings, SceneMonitor sceneMonitor, CullingMethodController controller)
        {
            settings = cullingSettings;
            monitor = sceneMonitor;
            methodController = controller;
        }

        private void Awake()
        {
            if (settings == null) settings = AdaptiveCullingSettings.CreateRuntimeDefault();
            if (monitor == null) monitor = GetComponent<SceneMonitor>();
            if (methodController == null) methodController = GetComponent<CullingMethodController>();

            _engine = new DecisionEngine(settings.ToThresholds());
            _selector = new HysteresisCullingSelector(settings.hysteresisChecks)
            {
                EnableDistanceImmediately = settings.enableDistanceImmediately,
            };
        }

        private void Start()
        {
            if (monitor == null || methodController == null)
            {
                Debug.LogError("[AdaptiveCulling] Controller is missing its SceneMonitor or CullingMethodController.", this);
                enabled = false;
                return;
            }

            // Build the static renderer cache up front so this one-off cost is not counted as decision overhead.
            monitor.RebuildStaticCache();

            _started = true;
            SetConfiguration(configuration);
        }

        /// <summary>Switches between a fixed configuration (C1–C5, C7–C9) and adaptive mode (C6).</summary>
        public void SetConfiguration(CullingConfiguration newConfiguration)
        {
            configuration = newConfiguration;
            if (!_started) return;

            _framesSinceCheck = 0;
            SwitchCount = 0;
            _engine.ResetState();

            if (configuration.IsAdaptive())
            {
                // The first decision is applied immediately so the run does not start from an arbitrary state.
                Evaluate(bypassHysteresis: true);
            }
            else
            {
                CullingMethod fixedMethods = configuration.ToFixedMethods();
                _selector.Reset(fixedMethods);
                methodController.Apply(fixedMethods);
            }

            ConfigurationChanged?.Invoke(configuration);
        }

        /// <summary>Re-reads thresholds from the settings asset (e.g. after tuning in the inspector).</summary>
        public void ReloadSettings()
        {
            _engine.Thresholds = settings.ToThresholds();
            _selector.RequiredConsecutive = settings.hysteresisChecks;
            _selector.EnableDistanceImmediately = settings.enableDistanceImmediately;
        }

        /// <summary>
        /// Replaces decision thresholds for this session only (sensitivity tests). Works on a copy, so the
        /// settings asset is never modified. Null keeps the value from the asset.
        /// </summary>
        public void OverrideThresholds(int? manyObjects, int? manyMoving, float? highOcclusion, int? hysteresisChecks)
        {
            if (!manyObjects.HasValue && !manyMoving.HasValue && !highOcclusion.HasValue && !hysteresisChecks.HasValue) return;

            settings = Instantiate(settings);
            if (manyObjects.HasValue) settings.manyObjectsInView = manyObjects.Value;
            if (manyMoving.HasValue) settings.manyMovingObjects = manyMoving.Value;
            if (highOcclusion.HasValue) settings.highOcclusionRatio = highOcclusion.Value;
            if (hysteresisChecks.HasValue) settings.hysteresisChecks = hysteresisChecks.Value;
            ReloadSettings();
        }

        private void Update()
        {
            EvaluatedThisFrame = false;
            SwitchedThisFrame = false;

            bool adaptive = configuration.IsAdaptive();
            if (!adaptive && !settings.monitorInFixedConfigurations) return;
            if (++_framesSinceCheck < settings.checkIntervalFrames) return;
            _framesSinceCheck = 0;

            if (adaptive)
            {
                Evaluate(bypassHysteresis: false);
            }
            else
            {
                // Observation only: record scene conditions along the path for fixed configurations.
                long start = Stopwatch.GetTimestamp();
                LastMetrics = monitor.Sample();
                LastDecision = _engine.Evaluate(LastMetrics, methodController.Capabilities);
                LastDecisionCostMs = ElapsedMs(start);
                EvaluatedThisFrame = true;
            }
        }

        private void Evaluate(bool bypassHysteresis)
        {
            long start = Stopwatch.GetTimestamp();

            LastMetrics = monitor.Sample();
            LastDecision = _engine.Evaluate(LastMetrics, methodController.Capabilities);

            bool changed;
            if (bypassHysteresis)
            {
                _selector.Reset(LastDecision.methods);
                changed = true;
            }
            else
            {
                changed = _selector.Submit(LastDecision.methods);
            }

            LastDecisionCostMs = ElapsedMs(start);
            EvaluatedThisFrame = true;

            if (!changed) return;

            CullingMethod previous = methodController.Active;
            CullingMethod applied = methodController.Apply(_selector.Current);
            if (applied == previous) return;

            SwitchedThisFrame = true;
            if (!bypassHysteresis) SwitchCount++;
            Switched?.Invoke(new CullingSwitchEvent(Time.frameCount, Time.realtimeSinceStartup, previous, applied, LastDecision.reasons));
        }

        private static double ElapsedMs(long startTimestamp)
        {
            return (Stopwatch.GetTimestamp() - startTimestamp) * 1000.0 / Stopwatch.Frequency;
        }
    }
}
