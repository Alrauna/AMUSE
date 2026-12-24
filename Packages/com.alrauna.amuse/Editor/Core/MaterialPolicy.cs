using System;
using System.Collections.Generic;

namespace Alrauna.Amuse.Editor.Core
{
    [Flags]
    internal enum Exclusion
    {
        None = 0,
        Protected = 1,
        Atlas = 2,
        Merge = 4,
        Exact = 8,
        Bake = 16,
        Approximate = 32,
    }

    // The default group is a partition too. Preferences never affect compatibility.
    internal readonly struct MaterialPolicy : IEquatable<MaterialPolicy>
    {
        internal readonly Exclusion Excluded;
        internal readonly int Quality;
        internal readonly int PreferredGroup;
        internal readonly int IsolatedGroup;

        internal MaterialPolicy(Exclusion excluded, int quality, int preferred = 0, int isolated = 0)
        {
            Excluded = excluded;
            Quality = quality >= 0 && quality <= 2 ? quality : 0;
            PreferredGroup = preferred;
            IsolatedGroup = isolated;
        }

        internal bool Allows(Exclusion operation) => (Excluded & (operation | Exclusion.Protected)) == 0;

        internal MaterialPolicy Restrict(Exclusion excluded, int preferred = 0, int isolated = 0,
            int? quality = null, bool relax = false)
        {
            if (isolated < 0 || (isolated != 0 && IsolatedGroup != 0 && IsolatedGroup != isolated))
                excluded |= Exclusion.Protected;
            var local = quality ?? Quality;
            return new MaterialPolicy(Excluded | excluded, relax ? local : Math.Min(Quality, local),
                preferred > 0 ? preferred : PreferredGroup, isolated > 0 ? isolated : IsolatedGroup);
        }

        internal float Tolerance(int steps) => Allows(Exclusion.Approximate) && steps >= 0 && steps <= 255
            ? steps * Quality / 510f : 0;

        internal int PreferenceRank => PreferredGroup > 0 ? PreferredGroup : int.MaxValue;

        public bool Equals(MaterialPolicy other) => Excluded == other.Excluded && Quality == other.Quality &&
            PreferredGroup == other.PreferredGroup && IsolatedGroup == other.IsolatedGroup;
    }

    // Both host captures number every slot (including refused ones) in hierarchy order.
    internal readonly struct MaterialPolicies
    {
        private readonly MaterialPolicy baseline;
        private readonly IReadOnlyList<MaterialPolicy> slots;

        internal MaterialPolicies(MaterialPolicy baseline, List<MaterialPolicy> slots = null)
        {
            this.baseline = baseline;
            this.slots = slots?.AsReadOnly();
        }

        internal bool HasOverrides => slots != null;

        internal MaterialPolicy this[int captureOrder] => slots == null ? baseline : slots[captureOrder];

        internal void Revalidate(MaterialPolicies live)
        {
            if (!baseline.Equals(live.baseline) || slots?.Count != live.slots?.Count)
                throw new InvalidOperationException("The avatar material policy changed after capture.");
            if (slots == null) return;
            for (var i = 0; i < slots.Count; i++)
                if (!slots[i].Equals(live.slots[i]))
                    throw new InvalidOperationException("A material slot policy changed after capture.");
        }
    }
}
