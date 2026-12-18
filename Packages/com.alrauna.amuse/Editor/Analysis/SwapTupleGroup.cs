using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Alrauna.Amuse.Editor.Build;

namespace Alrauna.Amuse.Editor.Analysis
{
    /// <summary>
    /// One swap group inside one renderer: uses that the same clips
    /// swap at the same key times. Tuple 0 holds the default material
    /// of each use, and each further tuple one distinct set of swap
    /// targets, in the order the keys first show it. Use indices point
    /// into the use list the planner read. A group that a clip swaps
    /// only in part carries its refusal and no tuple. Spec section 6.9,
    /// tuple route.
    /// </summary>
    internal sealed class SwapTupleGroup
    {
        internal SwapTupleGroup(
            IEnumerable<int> useIndices,
            IEnumerable<IReadOnlyList<int>> tupleMaterialIdsByUse,
            MergeUseRefusal refusal = MergeUseRefusal.None,
            string detail = "")
        {
            UseIndices = new ReadOnlyCollection<int>(
                new List<int>(useIndices ?? throw new ArgumentNullException(nameof(useIndices))));
            var byUse = new List<IReadOnlyList<int>>();
            foreach (var tuples in tupleMaterialIdsByUse ??
                                   throw new ArgumentNullException(nameof(tupleMaterialIdsByUse)))
            {
                byUse.Add(new ReadOnlyCollection<int>(new List<int>(
                    tuples ?? throw new ArgumentException(
                        "Every use has a material per tuple.", nameof(tupleMaterialIdsByUse)))));
            }

            TupleMaterialIdsByUse = new ReadOnlyCollection<IReadOnlyList<int>>(byUse);
            Refusal = refusal;
            Detail = detail ?? throw new ArgumentNullException(nameof(detail));
            if (UseIndices.Count < 2)
            {
                throw new ArgumentException("A swap group has two or more uses.", nameof(useIndices));
            }

            if (refusal != MergeUseRefusal.None)
            {
                if (byUse.Count != 0)
                {
                    throw new ArgumentException(
                        "A refused swap group has no tuple.", nameof(tupleMaterialIdsByUse));
                }

                return;
            }

            if (byUse.Count != UseIndices.Count)
            {
                throw new ArgumentException(
                    "A swap group has the tuples of each use.", nameof(tupleMaterialIdsByUse));
            }

            foreach (var tuples in byUse)
            {
                if (tuples.Count < 2 || tuples.Count != byUse[0].Count)
                {
                    throw new ArgumentException(
                        "Every use has its default and at least one swap target," +
                        " one per tuple.",
                        nameof(tupleMaterialIdsByUse));
                }
            }
        }

        /// <summary>The uses of the group, in submesh order.</summary>
        internal IReadOnlyList<int> UseIndices { get; }

        /// <summary>
        /// For each use, in the order of <see cref="UseIndices"/>, the
        /// instance id of its material in each tuple. Tuple 0 holds the
        /// defaults. Two tuples always differ in at least one use. It
        /// is empty in a refused group.
        /// </summary>
        internal IReadOnlyList<IReadOnlyList<int>> TupleMaterialIdsByUse { get; }

        /// <summary>The number of tuples, or 0 in a refused group.</summary>
        internal int TupleCount => TupleMaterialIdsByUse.Count == 0 ? 0 : TupleMaterialIdsByUse[0].Count;

        /// <summary>
        /// <see cref="MergeUseRefusal.SwapGroupNotClosed"/> when a clip
        /// swaps only part of the group, otherwise None.
        /// </summary>
        internal MergeUseRefusal Refusal { get; }

        internal string Detail { get; }

        /// <summary>
        /// The group of <paramref name="members"/> only, a subset of
        /// <see cref="UseIndices"/> in the same order, or null when no
        /// tuple other than the defaults remains. Tuples that become
        /// equal fold into one, and a tuple equal to the defaults folds
        /// into tuple 0. The same clips still swap every member at the
        /// same key times, so the subset stays closed.
        /// </summary>
        internal SwapTupleGroup Restrict(IReadOnlyList<int> members)
        {
            if (Refusal != MergeUseRefusal.None)
            {
                throw new InvalidOperationException("A refused swap group has no tuple.");
            }

            var positions = new List<int>(members.Count);
            foreach (var index in members)
            {
                var position = -1;
                for (var p = 0; p < UseIndices.Count; p++)
                {
                    if (UseIndices[p] == index)
                    {
                        position = p;
                    }
                }

                if (position < 0)
                {
                    throw new ArgumentException(
                        "A part of a swap group holds only its uses.", nameof(members));
                }

                positions.Add(position);
            }

            var kept = new List<int>();
            for (var tuple = 0; tuple < TupleCount; tuple++)
            {
                var known = false;
                foreach (var other in kept)
                {
                    known |= SameTuple(positions, tuple, other);
                }

                if (!known)
                {
                    kept.Add(tuple);
                }
            }

            if (kept.Count < 2)
            {
                return null;
            }

            var byUse = new List<IReadOnlyList<int>>(positions.Count);
            foreach (var position in positions)
            {
                var tuples = new List<int>(kept.Count);
                foreach (var tuple in kept)
                {
                    tuples.Add(TupleMaterialIdsByUse[position][tuple]);
                }

                byUse.Add(tuples);
            }

            return new SwapTupleGroup(members, byUse);
        }

        private bool SameTuple(List<int> positions, int tuple, int other)
        {
            foreach (var position in positions)
            {
                if (TupleMaterialIdsByUse[position][tuple] != TupleMaterialIdsByUse[position][other])
                {
                    return false;
                }
            }

            return true;
        }
    }
}
