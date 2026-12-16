using System;
using Alrauna.Amuse.Editor.Semantics;

namespace Alrauna.Amuse.Editor.Analysis
{
    /// <summary>
    /// One property of a <see cref="MergeTableLayout"/>: a property
    /// whose value differs across the IDs of a group, so the generated
    /// shader reads it from the table. Spec section 6.5.
    /// </summary>
    internal readonly struct MergeTableEntry
    {
        internal MergeTableEntry(string property, MergeValueKind kind)
        {
            Property = property ??
                throw new ArgumentNullException(nameof(property));
            Kind = kind;
        }

        /// <summary>The shader property name.</summary>
        internal string Property { get; }

        /// <summary>The shape of the captured value of every ID.</summary>
        internal MergeValueKind Kind { get; }
    }
}
