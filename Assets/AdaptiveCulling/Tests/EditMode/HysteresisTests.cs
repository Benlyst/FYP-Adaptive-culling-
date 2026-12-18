using AdaptiveCulling.Decision;
using NUnit.Framework;

namespace AdaptiveCulling.Tests
{
    /// <summary>Verifies the hysteresis behaviour described in Thesis Section 3.5.4.</summary>
    public sealed class HysteresisTests
    {
        [Test]
        public void SwitchesOnlyAfterRequiredConsecutiveChecks()
        {
            var filter = new HysteresisFilter<int>(0, 3);
            Assert.IsFalse(filter.Submit(1));
            Assert.IsFalse(filter.Submit(1));
            Assert.IsTrue(filter.Submit(1));
            Assert.That(filter.Current, Is.EqualTo(1));
        }

        [Test]
        public void InterruptedStreak_Restarts()
        {
            var filter = new HysteresisFilter<int>(0, 3);
            filter.Submit(1);
            filter.Submit(1);
            filter.Submit(2); // a different candidate restarts the count
            Assert.IsFalse(filter.Submit(2));
            Assert.IsTrue(filter.Submit(2));
            Assert.That(filter.Current, Is.EqualTo(2));
        }

        [Test]
        public void ReturningToCurrent_ClearsPending()
        {
            var filter = new HysteresisFilter<int>(0, 3);
            filter.Submit(1);
            filter.Submit(1);
            filter.Submit(0);
            Assert.That(filter.PendingCount, Is.EqualTo(0));
            Assert.IsFalse(filter.Submit(1));
            Assert.That(filter.Current, Is.EqualTo(0));
        }

        [Test]
        public void RequiredOfOne_SwitchesImmediately()
        {
            var filter = new HysteresisFilter<int>(0, 1);
            Assert.IsTrue(filter.Submit(5));
            Assert.That(filter.Current, Is.EqualTo(5));
        }

        [Test]
        public void OscillatingInput_NeverSwitches()
        {
            var filter = new HysteresisFilter<bool>(false, 2);
            for (int i = 0; i < 50; i++)
            {
                Assert.IsFalse(filter.Submit(i % 2 == 0));
            }
            Assert.IsFalse(filter.Current);
        }

        [Test]
        public void Selector_ChannelsAreIndependent()
        {
            var selector = new HysteresisCullingSelector(2);
            selector.Reset(CullingMethod.Frustum);

            // Portal is requested consistently while the occlusion choice flips every check.
            var a = CullingMethod.Frustum | CullingMethod.Portal | CullingMethod.GpuOcclusion;
            var b = CullingMethod.Frustum | CullingMethod.Portal | CullingMethod.BakedOcclusion;

            Assert.IsFalse(selector.Submit(a));
            Assert.IsTrue(selector.Submit(b));

            Assert.IsTrue(selector.Current.Has(CullingMethod.Portal), "Portal should switch despite occlusion flicker.");
            Assert.That(selector.Current.GetOcclusionMode(), Is.EqualTo(OcclusionMode.None), "Occlusion should not switch while flickering.");
        }

        [Test]
        public void Selector_DistanceEnablesImmediately_ButDisablesSlowly()
        {
            var selector = new HysteresisCullingSelector(3) { EnableDistanceImmediately = true };
            selector.Reset(CullingMethod.Frustum);
            var on = CullingMethod.Frustum | CullingMethod.Distance;

            Assert.IsTrue(selector.Submit(on));
            Assert.IsTrue(selector.Current.Has(CullingMethod.Distance));

            // A single check asking for "off" must not switch it off, however often it alternates.
            for (int i = 0; i < 10; i++)
            {
                Assert.IsFalse(selector.Submit(CullingMethod.Frustum));
                Assert.IsFalse(selector.Submit(on));
            }

            Assert.IsFalse(selector.Submit(CullingMethod.Frustum));
            Assert.IsFalse(selector.Submit(CullingMethod.Frustum));
            Assert.IsTrue(selector.Submit(CullingMethod.Frustum));
            Assert.IsFalse(selector.Current.Has(CullingMethod.Distance));
        }

        [Test]
        public void Selector_AlwaysKeepsFrustumAndSingleOcclusion()
        {
            var selector = new HysteresisCullingSelector(1);
            selector.Submit(CullingMethod.Frustum | CullingMethod.BakedOcclusion);
            selector.Submit(CullingMethod.Frustum | CullingMethod.GpuOcclusion);
            CullingMethod current = selector.Current;
            Assert.IsTrue(current.Has(CullingMethod.Frustum));
            Assert.IsTrue(current.Has(CullingMethod.GpuOcclusion));
            Assert.IsFalse(current.Has(CullingMethod.BakedOcclusion));
        }
    }
}
