using System.Globalization;

namespace AdaptiveCulling.Benchmark
{
    /// <summary>
    /// Command-line options for unattended benchmark runs, e.g.
    /// <c>-scene Dense -cullingConfig C6 -run 3 -warmup 10 -duration 60 -outputDir ~/Results -quit</c>.
    /// Resolution and window mode use Unity's built-in player arguments
    /// (<c>-screen-width</c>, <c>-screen-height</c>, <c>-screen-fullscreen</c>).
    /// </summary>
    public sealed class BenchmarkArguments
    {
        public string SceneName { get; private set; }
        public CullingConfiguration Configuration { get; private set; } = CullingConfiguration.Adaptive;
        public bool HasConfiguration { get; private set; }
        public int RunIndex { get; private set; } = 1;
        public float? WarmupSeconds { get; private set; }
        public float? DurationSeconds { get; private set; }
        public string OutputDirectory { get; private set; }
        public bool QuitWhenFinished { get; private set; }
        public bool ShowHud { get; private set; }

        /// <summary>Runs the camera path backwards: views that were not used while tuning the thresholds.</summary>
        public bool ReversePath { get; private set; }

        /// <summary>Extra main-thread work per frame (ms), used to create a CPU-bound workload.</summary>
        public float CpuLoadMs { get; private set; }

        /// <summary>Takes screenshots at fixed path points in every configuration instead of benchmarking.</summary>
        public bool VisualCheck { get; private set; }

        // Threshold overrides for sensitivity tests (null = value from the settings asset).
        public int? ManyObjects { get; private set; }
        public int? ManyMoving { get; private set; }
        public float? HighOcclusion { get; private set; }
        public int? HysteresisChecks { get; private set; }

        /// <summary>True when the process was launched for an unattended run (a configuration or the visual check was given).</summary>
        public bool IsBenchmarkLaunch => HasConfiguration || VisualCheck;

        public static BenchmarkArguments Parse(string[] args)
        {
            var result = new BenchmarkArguments();
            if (args == null) return result;

            for (int i = 0; i < args.Length; i++)
            {
                string key = args[i];
                string value = i + 1 < args.Length ? args[i + 1] : null;

                switch (key.ToLowerInvariant())
                {
                    case "-scene":
                        result.SceneName = value;
                        i++;
                        break;
                    case "-cullingconfig":
                        if (CullingConfigurationExtensions.TryParse(value, out CullingConfiguration configuration))
                        {
                            result.Configuration = configuration;
                            result.HasConfiguration = true;
                        }
                        i++;
                        break;
                    case "-run":
                        if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int run) && run > 0)
                            result.RunIndex = run;
                        i++;
                        break;
                    case "-warmup":
                        if (TryParseFloat(value, out float warmup) && warmup >= 0f) result.WarmupSeconds = warmup;
                        i++;
                        break;
                    case "-duration":
                        if (TryParseFloat(value, out float duration) && duration > 0f) result.DurationSeconds = duration;
                        i++;
                        break;
                    case "-outputdir":
                        result.OutputDirectory = value;
                        i++;
                        break;
                    case "-quit":
                        result.QuitWhenFinished = true;
                        break;
                    case "-hud":
                        result.ShowHud = true;
                        break;
                    case "-reversepath":
                        result.ReversePath = true;
                        break;
                    case "-visualcheck":
                        result.VisualCheck = true;
                        break;
                    case "-cpuload":
                        if (TryParseFloat(value, out float load) && load >= 0f) result.CpuLoadMs = load;
                        i++;
                        break;
                    case "-manyobjects":
                        if (TryParseInt(value, out int objects) && objects >= 0) result.ManyObjects = objects;
                        i++;
                        break;
                    case "-manymoving":
                        if (TryParseInt(value, out int moving) && moving >= 0) result.ManyMoving = moving;
                        i++;
                        break;
                    case "-highocclusion":
                        if (TryParseFloat(value, out float occlusion) && occlusion >= 0f && occlusion <= 1f) result.HighOcclusion = occlusion;
                        i++;
                        break;
                    case "-hysteresis":
                        if (TryParseInt(value, out int checks) && checks >= 1) result.HysteresisChecks = checks;
                        i++;
                        break;
                }
            }

            return result;
        }

        private static bool TryParseInt(string value, out int result)
        {
            return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out result);
        }

        private static bool TryParseFloat(string value, out float result)
        {
            return float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out result);
        }
    }
}
