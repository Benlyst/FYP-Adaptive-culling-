using AdaptiveCulling.Decision;
using NUnit.Framework;

namespace AdaptiveCulling.Tests
{
    /// <summary>Verifies that the decision engine implements every rule of Thesis Table 3.2.</summary>
    public sealed class DecisionEngineTests
    {
        private DecisionEngine _engine;
        private DecisionThresholds _t;

        [SetUp]
        public void SetUp()
        {
            // The values used in the benchmark, without the occlusion band so each test is independent.
            _t = DecisionThresholds.Default;
            _t.occlusionBand = 0f;
            _engine = new DecisionEngine(_t);
        }

        private static SceneMetrics Metrics(int objects = 0, int moving = 0, float occlusion = 0f, bool indoors = false,
                                            Bottleneck bottleneck = Bottleneck.Balanced)
        {
            return new SceneMetrics
            {
                objectsInFrustum = objects,
                movingObjectsInFrustum = moving,
                occlusionRatio = occlusion,
                cameraIndoors = indoors,
                bottleneck = bottleneck,
            };
        }

        private CullingMethod Decide(SceneMetrics metrics) => _engine.Evaluate(metrics, CullingCapabilities.All).methods;

        [Test]
        public void Frustum_IsAlwaysEnabled()
        {
            Assert.That(Decide(Metrics()), Is.EqualTo(CullingMethod.Frustum));
            Assert.IsTrue(Decide(Metrics(5000, 100, 0.9f, true, Bottleneck.Gpu)).Has(CullingMethod.Frustum));
        }

        [Test]
        public void Portal_EnabledOnlyWhenIndoors()
        {
            Assert.IsTrue(Decide(Metrics(indoors: true)).Has(CullingMethod.Portal));
            Assert.IsFalse(Decide(Metrics(indoors: false)).Has(CullingMethod.Portal));
        }

        [Test]
        public void Portal_NotSelectedWithoutPortalCells()
        {
            var caps = CullingCapabilities.All;
            caps.portal = false;
            Assert.IsFalse(_engine.Evaluate(Metrics(indoors: true), caps).methods.Has(CullingMethod.Portal));
        }

        [Test]
        public void HighOcclusion_StaticScene_GpuBound_SelectsBaked()
        {
            CullingMethod m = Decide(Metrics(objects: 2000, moving: 0, occlusion: 0.8f, bottleneck: Bottleneck.Gpu));
            Assert.That(m.GetOcclusionMode(), Is.EqualTo(OcclusionMode.Baked));
        }

        [Test]
        public void HighOcclusion_ManyMovingObjects_SelectsGpu()
        {
            CullingMethod m = Decide(Metrics(objects: 2000, moving: 60, occlusion: 0.8f, bottleneck: Bottleneck.Balanced));
            Assert.That(m.GetOcclusionMode(), Is.EqualTo(OcclusionMode.Gpu));
        }

        [TestCase(2000, CullingMethod.Frustum | CullingMethod.Distance)] // distance culling already removes the objects
        [TestCase(200, CullingMethod.Frustum)]                           // too few objects to pay for it
        public void CostCheck_GpuBound_ManyMoving_SkipsGpuOcclusion(int objects, CullingMethod expected)
        {
            CullingDecision d = _engine.Evaluate(
                Metrics(objects: objects, moving: 60, occlusion: 0.8f, bottleneck: Bottleneck.Gpu), CullingCapabilities.All);
            Assert.That(d.methods, Is.EqualTo(expected));
            Assert.IsTrue((d.reasons & DecisionReason.GpuOcclusionTooCostly) != 0);
        }

        [Test]
        public void CostCheck_GpuBound_WithoutDistanceCulling_StillSelectsGpu()
        {
            var caps = CullingCapabilities.All;
            caps.distance = false;
            CullingDecision d = _engine.Evaluate(
                Metrics(objects: 2000, moving: 60, occlusion: 0.8f, bottleneck: Bottleneck.Gpu), caps);
            Assert.That(d.methods.GetOcclusionMode(), Is.EqualTo(OcclusionMode.Gpu));
        }

        [Test]
        public void CostCheck_CanBeTurnedOff()
        {
            DecisionThresholds t = _t;
            t.gpuOcclusionCostCheck = false;
            CullingDecision d = new DecisionEngine(t).Evaluate(
                Metrics(objects: 2000, moving: 60, occlusion: 0.8f, bottleneck: Bottleneck.Gpu), CullingCapabilities.All);
            Assert.That(d.methods.GetOcclusionMode(), Is.EqualTo(OcclusionMode.Gpu));
        }

        [Test]
        public void HighOcclusion_StaticScene_CpuBound_SelectsGpu()
        {
            CullingMethod m = Decide(Metrics(objects: 2000, moving: 0, occlusion: 0.8f, bottleneck: Bottleneck.Cpu));
            Assert.That(m.GetOcclusionMode(), Is.EqualTo(OcclusionMode.Gpu));
        }

        [TestCase(Bottleneck.Balanced)]
        [TestCase(Bottleneck.Unknown)]
        public void HighOcclusion_StaticScene_NoClearBottleneck_PrefersCheaperBaked(Bottleneck bottleneck)
        {
            CullingMethod m = Decide(Metrics(objects: 2000, moving: 0, occlusion: 0.8f, bottleneck: bottleneck));
            Assert.That(m.GetOcclusionMode(), Is.EqualTo(OcclusionMode.Baked));
        }

        [Test]
        public void LowOcclusion_NeverSelectsOcclusion()
        {
            CullingMethod m = Decide(Metrics(objects: 5000, moving: 100, occlusion: 0.1f, bottleneck: Bottleneck.Cpu));
            Assert.That(m.GetOcclusionMode(), Is.EqualTo(OcclusionMode.None));
        }

        [Test]
        public void ManyObjects_LowOcclusion_SelectsDistance()
        {
            Assert.IsTrue(Decide(Metrics(objects: 3000, occlusion: 0.1f)).Has(CullingMethod.Distance));
        }

        [Test]
        public void FewObjects_LowOcclusion_FrustumOnly()
        {
            Assert.That(Decide(Metrics(objects: 200, occlusion: 0.1f)), Is.EqualTo(CullingMethod.Frustum));
        }

        [Test]
        public void HighOcclusion_ManyObjects_CombinesOcclusionAndDistance()
        {
            CullingMethod m = Decide(Metrics(objects: 3000, occlusion: 0.9f, bottleneck: Bottleneck.Gpu));
            Assert.IsTrue(m.Has(CullingMethod.Distance));
            Assert.That(m.GetOcclusionMode(), Is.EqualTo(OcclusionMode.Baked));
        }

        [Test]
        public void HighOcclusion_FewObjects_NoDistance()
        {
            Assert.IsFalse(Decide(Metrics(objects: 200, occlusion: 0.9f)).Has(CullingMethod.Distance));
        }

        [Test]
        public void IndoorsWithMovingObjects_CombinesPortalAndGpu()
        {
            // The combination given as an example in Section 3.5.3.
            CullingMethod m = Decide(Metrics(objects: 1500, moving: 40, occlusion: 0.7f, indoors: true));
            Assert.IsTrue(m.Has(CullingMethod.Portal));
            Assert.IsTrue(m.Has(CullingMethod.GpuOcclusion));
        }

        [Test]
        public void NeverSelectsTwoOcclusionMethods()
        {
            int[] objectCounts = { 0, 249, 250, 5000 };
            int[] movingCounts = { 0, 24, 25, 200 };
            float[] occlusions = { 0f, 0.49f, 0.5f, 1f };
            var bottlenecks = (Bottleneck[])System.Enum.GetValues(typeof(Bottleneck));

            foreach (int o in objectCounts)
            foreach (int mv in movingCounts)
            foreach (float occ in occlusions)
            foreach (Bottleneck bn in bottlenecks)
            foreach (bool indoors in new[] { false, true })
            {
                CullingMethod m = Decide(Metrics(o, mv, occ, indoors, bn));
                Assert.IsFalse(m.Has(CullingMethod.BakedOcclusion) && m.Has(CullingMethod.GpuOcclusion),
                    $"Both occlusion methods selected for objects={o} moving={mv} occlusion={occ} bottleneck={bn}");
            }
        }

        [Test]
        public void BakedUnavailable_FallsBackToGpu()
        {
            var caps = CullingCapabilities.All;
            caps.bakedOcclusion = false;
            CullingDecision d = _engine.Evaluate(Metrics(objects: 2000, occlusion: 0.8f, bottleneck: Bottleneck.Gpu), caps);
            Assert.That(d.methods.GetOcclusionMode(), Is.EqualTo(OcclusionMode.Gpu));
            Assert.IsTrue((d.reasons & DecisionReason.BakedUnavailable) != 0);
        }

        [Test]
        public void GpuUnavailable_FallsBackToBaked()
        {
            var caps = CullingCapabilities.All;
            caps.gpuOcclusion = false;
            CullingDecision d = _engine.Evaluate(Metrics(objects: 2000, moving: 80, occlusion: 0.8f), caps);
            Assert.That(d.methods.GetOcclusionMode(), Is.EqualTo(OcclusionMode.Baked));
            Assert.IsTrue((d.reasons & DecisionReason.GpuUnavailable) != 0);
        }

        [Test]
        public void NoOcclusionAvailable_SelectsNone()
        {
            var caps = CullingCapabilities.All;
            caps.gpuOcclusion = false;
            caps.bakedOcclusion = false;
            CullingDecision d = _engine.Evaluate(Metrics(objects: 2000, occlusion: 0.8f), caps);
            Assert.That(d.methods.GetOcclusionMode(), Is.EqualTo(OcclusionMode.None));
        }

        [Test]
        public void Thresholds_AreInclusive()
        {
            Assert.IsTrue(Decide(Metrics(objects: _t.manyObjectsInView, occlusion: 0f)).Has(CullingMethod.Distance));
            Assert.That(Decide(Metrics(objects: 2000, occlusion: _t.highOcclusionRatio)).GetOcclusionMode(), Is.Not.EqualTo(OcclusionMode.None));
            Assert.That(Decide(Metrics(objects: 2000, moving: _t.manyMovingObjects, occlusion: 0.9f)).GetOcclusionMode(), Is.EqualTo(OcclusionMode.Gpu));
        }

        [Test]
        public void OcclusionBand_PreventsFlickerAroundThreshold()
        {
            var t = _t;
            t.occlusionBand = 0.1f;
            var engine = new DecisionEngine(t);
            CullingMethod Run(float occ) => engine.Evaluate(Metrics(objects: 2000, occlusion: occ), CullingCapabilities.All).methods;

            Assert.That(Run(0.45f).GetOcclusionMode(), Is.EqualTo(OcclusionMode.None), "Below the threshold: off");
            Assert.That(Run(0.50f).GetOcclusionMode(), Is.Not.EqualTo(OcclusionMode.None), "At the threshold: on");
            Assert.That(Run(0.45f).GetOcclusionMode(), Is.Not.EqualTo(OcclusionMode.None), "Inside the band: stays on");
            Assert.That(Run(0.39f).GetOcclusionMode(), Is.EqualTo(OcclusionMode.None), "Below the band: off");
            Assert.That(Run(0.45f).GetOcclusionMode(), Is.EqualTo(OcclusionMode.None), "Inside the band from below: stays off");
        }

        [TestCase(10f, 20f, Bottleneck.Gpu)]
        [TestCase(20f, 10f, Bottleneck.Cpu)]
        [TestCase(10f, 10.5f, Bottleneck.Balanced)]
        [TestCase(0f, 10f, Bottleneck.Unknown)]
        [TestCase(10f, 0f, Bottleneck.Unknown)]
        public void BottleneckClassifier_Classifies(float cpu, float gpu, Bottleneck expected)
        {
            Assert.That(BottleneckClassifier.Classify(cpu, gpu, 1.15f), Is.EqualTo(expected));
        }
    }
}
