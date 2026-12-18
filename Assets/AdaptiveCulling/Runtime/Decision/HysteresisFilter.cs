using System;
using System.Collections.Generic;

namespace AdaptiveCulling.Decision
{
    /// <summary>
    /// Hysteresis over discrete states: a new candidate replaces the current value only after it has
    /// been submitted for <see cref="RequiredConsecutive"/> consecutive checks (Thesis Section 3.5.4).
    /// This prevents rapid switching (flicker) when a scene input hovers around a threshold.
    /// </summary>
    public sealed class HysteresisFilter<T>
    {
        private readonly IEqualityComparer<T> _comparer;
        private int _requiredConsecutive;

        public T Current { get; private set; }
        public T Pending { get; private set; }
        public int PendingCount { get; private set; }

        public int RequiredConsecutive
        {
            get => _requiredConsecutive;
            set => _requiredConsecutive = Math.Max(1, value);
        }

        public HysteresisFilter(T initial, int requiredConsecutive, IEqualityComparer<T> comparer = null)
        {
            _comparer = comparer ?? EqualityComparer<T>.Default;
            RequiredConsecutive = requiredConsecutive;
            Reset(initial);
        }

        /// <summary>Submits one check result. Returns true when <see cref="Current"/> changed.</summary>
        public bool Submit(T candidate)
        {
            if (_comparer.Equals(candidate, Current))
            {
                PendingCount = 0;
                return false;
            }

            if (PendingCount > 0 && _comparer.Equals(candidate, Pending))
            {
                PendingCount++;
            }
            else
            {
                Pending = candidate;
                PendingCount = 1;
            }

            if (PendingCount < _requiredConsecutive) return false;

            Current = candidate;
            PendingCount = 0;
            return true;
        }

        /// <summary>Sets the current value immediately and clears any pending candidate.</summary>
        public void Reset(T value)
        {
            Current = value;
            Pending = value;
            PendingCount = 0;
        }
    }

    /// <summary>
    /// Applies hysteresis independently to the three switchable channels — occlusion (none/baked/GPU),
    /// distance culling and portal culling — so that, for example, entering a building is not delayed
    /// by an unrelated occlusion change.
    /// </summary>
    public sealed class HysteresisCullingSelector
    {
        private readonly HysteresisFilter<OcclusionMode> _occlusion;
        private readonly HysteresisFilter<bool> _distance;
        private readonly HysteresisFilter<bool> _portal;

        public HysteresisCullingSelector(int requiredConsecutive)
        {
            _occlusion = new HysteresisFilter<OcclusionMode>(OcclusionMode.None, requiredConsecutive);
            _distance = new HysteresisFilter<bool>(false, requiredConsecutive);
            _portal = new HysteresisFilter<bool>(false, requiredConsecutive);
        }

        /// <summary>
        /// When true, distance culling switches on at the first check that asks for it. Switching off still
        /// needs <see cref="RequiredConsecutive"/> checks, so it cannot flicker.
        /// </summary>
        public bool EnableDistanceImmediately { get; set; }

        public int RequiredConsecutive
        {
            get => _occlusion.RequiredConsecutive;
            set
            {
                _occlusion.RequiredConsecutive = value;
                _distance.RequiredConsecutive = value;
                _portal.RequiredConsecutive = value;
            }
        }

        public CullingMethod Current =>
            (CullingMethod.Frustum)
                .WithOcclusion(_occlusion.Current)
                .WithFlag(CullingMethod.Distance, _distance.Current)
                .WithFlag(CullingMethod.Portal, _portal.Current);

        /// <summary>Submits a raw decision. Returns true when the filtered method set changed.</summary>
        public bool Submit(CullingMethod candidate)
        {
            bool changed = _occlusion.Submit(candidate.GetOcclusionMode());
            bool wantsDistance = candidate.Has(CullingMethod.Distance);
            if (EnableDistanceImmediately && wantsDistance && !_distance.Current)
            {
                _distance.Reset(true);
                changed = true;
            }
            else
            {
                changed |= _distance.Submit(wantsDistance);
            }
            changed |= _portal.Submit(candidate.Has(CullingMethod.Portal));
            return changed;
        }

        /// <summary>Sets the state immediately (used for the initial decision and when switching configurations).</summary>
        public void Reset(CullingMethod state)
        {
            _occlusion.Reset(state.GetOcclusionMode());
            _distance.Reset(state.Has(CullingMethod.Distance));
            _portal.Reset(state.Has(CullingMethod.Portal));
        }
    }
}
