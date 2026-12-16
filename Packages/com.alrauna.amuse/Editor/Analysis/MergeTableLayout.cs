using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Alrauna.Amuse.Editor.Analysis
{
    /// <summary>
    /// The per-ID table layout of a generated merge group. A canonical
    /// group has no layout. Spec section 6.5.
    /// <para>
    /// Every list is sorted by property name (ordinal), so two layouts
    /// of the same properties are equal list by list and generate the
    /// same shader. The column of a table property is its index in
    /// <see cref="Entries"/>. A property sits in at most one list. A
    /// layout beyond <see cref="MaximumIdCount"/> or
    /// <see cref="MaximumTableBytes"/> is a programming error, because
    /// the planner refuses such a group with <c>TableLimit</c> first.
    /// </para>
    /// </summary>
    internal sealed class MergeTableLayout
    {
        /// <summary>The largest number of IDs in one group.</summary>
        internal const int MaximumIdCount = 32;

        /// <summary>The largest per-ID table size of one group, in bytes.</summary>
        internal const int MaximumTableBytes = 65536;

        internal MergeTableLayout(
            int idCount,
            IEnumerable<MergeTableEntry> entries,
            IEnumerable<string> arrayTextures,
            IEnumerable<string> perIdAnimated,
            IEnumerable<string> sharedAnimated)
        {
            if (idCount < 1 || idCount > MaximumIdCount)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(idCount), idCount,
                    "A merge group has 1 to " + MaximumIdCount + " IDs.");
            }

            IdCount = idCount;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var sortedEntries = new List<MergeTableEntry>(
                entries ?? throw new ArgumentNullException(nameof(entries)));
            sortedEntries.Sort(
                (left, right) => string.CompareOrdinal(
                    left.Property, right.Property));
            foreach (var entry in sortedEntries)
            {
                Claim(seen, entry.Property, nameof(entries));
            }

            Entries = new ReadOnlyCollection<MergeTableEntry>(sortedEntries);
            ArrayTextures = Sorted(seen, arrayTextures, nameof(arrayTextures));
            PerIdAnimated = Sorted(seen, perIdAnimated, nameof(perIdAnimated));
            SharedAnimated =
                Sorted(seen, sharedAnimated, nameof(sharedAnimated));
            if (TableBytes > MaximumTableBytes)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(entries), TableBytes,
                    "A merge table holds at most " + MaximumTableBytes +
                    " bytes.");
            }
        }

        /// <summary>The number of material IDs of the group.</summary>
        internal int IdCount { get; }

        /// <summary>
        /// The properties the generated shader reads from the table,
        /// one column each.
        /// </summary>
        internal IReadOnlyList<MergeTableEntry> Entries { get; }

        /// <summary>
        /// The texture properties that become a texture array with one
        /// layer per ID.
        /// </summary>
        internal IReadOnlyList<string> ArrayTextures { get; }

        /// <summary>
        /// The animated properties that become one uniform per ID
        /// (spec section 6.7).
        /// </summary>
        internal IReadOnlyList<string> PerIdAnimated { get; }

        /// <summary>
        /// The animated properties that stay one plain uniform (spec
        /// section 6.7).
        /// </summary>
        internal IReadOnlyList<string> SharedAnimated { get; }

        /// <summary>
        /// The byte size of the table: one four-float texel per entry
        /// and ID.
        /// </summary>
        internal int TableBytes => Entries.Count * IdCount * 16;

        private static IReadOnlyList<string> Sorted(
            HashSet<string> seen,
            IEnumerable<string> properties,
            string parameterName)
        {
            var sorted = new List<string>(
                properties ??
                    throw new ArgumentNullException(parameterName));
            sorted.Sort(StringComparer.Ordinal);
            foreach (var property in sorted)
            {
                Claim(seen, property, parameterName);
            }

            return new ReadOnlyCollection<string>(sorted);
        }

        private static void Claim(
            HashSet<string> seen,
            string property,
            string parameterName)
        {
            if (property == null)
            {
                throw new ArgumentNullException(parameterName);
            }

            if (!seen.Add(property))
            {
                throw new ArgumentException(
                    "The property '" + property + "' appears twice in " +
                    "the merge table layout.",
                    parameterName);
            }
        }
    }
}
