using System.Collections.Generic;
using AdaptiveCulling.Benchmark;
using AdaptiveCulling.CameraPaths;
using NUnit.Framework;
using UnityEngine;

namespace AdaptiveCulling.Tests
{
    public sealed class BenchmarkUtilityTests
    {
        // ── Frame statistics ──

        [Test]
        public void Statistics_MeanAndPercentiles()
        {
            var values = new List<double>();
            for (int i = 1; i <= 100; i++) values.Add(i);

            FrameStatisticsSummary s = FrameStatistics.Summarise(values);
            Assert.That(s.frames, Is.EqualTo(100));
            Assert.That(s.meanMs, Is.EqualTo(50.5).Within(1e-9));
            Assert.That(s.medianMs, Is.EqualTo(50.5).Within(1e-9));
            Assert.That(s.p95Ms, Is.EqualTo(95.05).Within(1e-9));
            Assert.That(s.maxMs, Is.EqualTo(100.0));
            Assert.That(s.onePercentLowFps, Is.EqualTo(1000.0 / 100.0).Within(1e-9)); // worst 1% = the single 100 ms frame
        }

        [Test]
        public void Statistics_SampleStandardDeviation()
        {
            var values = new List<double> { 2, 4, 4, 4, 5, 5, 7, 9 };
            Assert.That(FrameStatistics.StandardDeviation(values), Is.EqualTo(2.138089935).Within(1e-6));
        }

        [Test]
        public void Statistics_EmptyInput_ReturnsZeroes()
        {
            FrameStatisticsSummary s = FrameStatistics.Summarise(new List<double>());
            Assert.That(s.frames, Is.EqualTo(0));
            Assert.That(s.meanMs, Is.EqualTo(0.0));
        }

        // ── Command-line arguments ──

        [Test]
        public void Arguments_ParseFullCommandLine()
        {
            BenchmarkArguments args = BenchmarkArguments.Parse(new[]
            {
                "/path/to/player", "-scene", "Dense", "-cullingConfig", "C3", "-run", "4",
                "-warmup", "12.5", "-duration", "90", "-outputDir", "/tmp/out", "-quit",
            });

            Assert.IsTrue(args.IsBenchmarkLaunch);
            Assert.That(args.SceneName, Is.EqualTo("Dense"));
            Assert.That(args.Configuration, Is.EqualTo(CullingConfiguration.GpuOcclusion));
            Assert.That(args.RunIndex, Is.EqualTo(4));
            Assert.That(args.WarmupSeconds, Is.EqualTo(12.5f));
            Assert.That(args.DurationSeconds, Is.EqualTo(90f));
            Assert.That(args.OutputDirectory, Is.EqualTo("/tmp/out"));
            Assert.IsTrue(args.QuitWhenFinished);
            Assert.IsFalse(args.ShowHud);
        }

        [Test]
        public void Arguments_WithoutConfiguration_IsNotBenchmarkLaunch()
        {
            Assert.IsFalse(BenchmarkArguments.Parse(new[] { "player", "-scene", "Open" }).IsBenchmarkLaunch);
        }

        [TestCase("C1", CullingConfiguration.FrustumOnly)]
        [TestCase("c6", CullingConfiguration.Adaptive)]
        [TestCase("BakedOcclusion", CullingConfiguration.BakedOcclusion)]
        [TestCase("portal", CullingConfiguration.Portal)]
        [TestCase("C9", CullingConfiguration.BakedDistancePortal)]
        public void Configuration_ParsesCodesAndNames(string text, CullingConfiguration expected)
        {
            Assert.IsTrue(CullingConfigurationExtensions.TryParse(text, out CullingConfiguration parsed));
            Assert.That(parsed, Is.EqualTo(expected));
        }

        [TestCase("C0")]
        [TestCase("C10")]
        [TestCase("Nonsense")]
        [TestCase("")]
        public void Configuration_RejectsInvalid(string text)
        {
            Assert.IsFalse(CullingConfigurationExtensions.TryParse(text, out _));
        }

        [Test]
        public void Configuration_CodesMatchThesisNumbering()
        {
            Assert.That(CullingConfiguration.FrustumOnly.Code(), Is.EqualTo("C1"));
            Assert.That(CullingConfiguration.Adaptive.Code(), Is.EqualTo("C6"));
            Assert.That((int)CullingConfiguration.Adaptive, Is.EqualTo(5), "The value is saved in the scenes.");
            Assert.That(System.Enum.GetValues(typeof(CullingConfiguration)).Length, Is.EqualTo(CullingConfigurationExtensions.Count));
        }

        [TestCase(CullingConfiguration.BakedDistance, "F+BAKED+DIST")]
        [TestCase(CullingConfiguration.GpuDistance, "F+GPU+DIST")]
        [TestCase(CullingConfiguration.BakedDistancePortal, "F+BAKED+DIST+P")]
        public void Configuration_FixedHybridMethods(CullingConfiguration configuration, string expected)
        {
            Assert.That(configuration.ToFixedMethods().ToShortString(), Is.EqualTo(expected));
        }

        [Test]
        public void Configuration_PortalNotApplicableWithoutCells()
        {
            CullingCapabilities caps = CullingCapabilities.All;
            caps.portal = false;
            Assert.IsFalse(CullingConfiguration.Portal.IsApplicable(caps));
            Assert.IsFalse(CullingConfiguration.BakedDistancePortal.IsApplicable(caps));
            Assert.IsTrue(CullingConfiguration.GpuDistance.IsApplicable(caps));
            Assert.IsTrue(CullingConfiguration.Adaptive.IsApplicable(caps));
        }

        [Test]
        public void Arguments_ParseExperimentOptions()
        {
            BenchmarkArguments args = BenchmarkArguments.Parse(new[]
            {
                "player", "-cullingConfig", "C6", "-reversePath", "-cpuLoad", "4.5", "-manyObjects", "125",
                "-manyMoving", "10", "-highOcclusion", "0.4", "-hysteresis", "4",
            });
            Assert.IsTrue(args.ReversePath);
            Assert.That(args.CpuLoadMs, Is.EqualTo(4.5f));
            Assert.That(args.ManyObjects, Is.EqualTo(125));
            Assert.That(args.ManyMoving, Is.EqualTo(10));
            Assert.That(args.HighOcclusion, Is.EqualTo(0.4f));
            Assert.That(args.HysteresisChecks, Is.EqualTo(4));
        }

        // ── Culling method helpers ──

        [Test]
        public void ShortString_IsStable()
        {
            Assert.That((CullingMethod.Frustum | CullingMethod.GpuOcclusion | CullingMethod.Portal).ToShortString(), Is.EqualTo("F+GPU+P"));
            Assert.That(CullingMethod.None.ToShortString(), Is.EqualTo("NONE"));
        }

        [Test]
        public void WithOcclusion_ReplacesChannel()
        {
            CullingMethod m = (CullingMethod.Frustum | CullingMethod.BakedOcclusion).WithOcclusion(OcclusionMode.Gpu);
            Assert.IsTrue(m.Has(CullingMethod.GpuOcclusion));
            Assert.IsFalse(m.Has(CullingMethod.BakedOcclusion));
        }

        // ── Camera path ──

        [Test]
        public void Polyline_LengthAndEvaluation()
        {
            var path = new PolylinePath(new[] { Vector3.zero, new Vector3(10f, 0f, 0f), new Vector3(10f, 0f, 10f) });
            Assert.That(path.Length, Is.EqualTo(20f).Within(1e-4f));
            Assert.That(Vector3.Distance(path.Evaluate(5f), new Vector3(5f, 0f, 0f)), Is.LessThan(1e-4f));
            Assert.That(Vector3.Distance(path.Evaluate(15f), new Vector3(10f, 0f, 5f)), Is.LessThan(1e-4f));
            Assert.That(path.Evaluate(-1f), Is.EqualTo(Vector3.zero));
            Assert.That(path.Evaluate(100f), Is.EqualTo(new Vector3(10f, 0f, 10f)));
        }

        [Test]
        public void CatmullRom_PassesThroughControlPoints()
        {
            var controls = new[] { Vector3.zero, new Vector3(10f, 0f, 0f), new Vector3(20f, 0f, 5f) };
            PolylinePath path = PolylinePath.FromCatmullRom(controls, 16, false);
            Assert.That(Vector3.Distance(path.Evaluate(0f), controls[0]), Is.LessThan(1e-4f));
            Assert.That(Vector3.Distance(path.Evaluate(path.Length), controls[2]), Is.LessThan(1e-4f));
        }
    }
}
