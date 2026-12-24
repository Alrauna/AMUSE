using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Alrauna.Amuse.Editor.Core.Merge
{
    /// <summary>
    /// One set of renderers that d4rk is predicted to merge into one
    /// mesh. The planner forms shared-material groups only inside one
    /// predicted group. Spec section 6.2.
    /// </summary>
    internal sealed class D4rkPredictedGroup
    {
        internal D4rkPredictedGroup(IEnumerable<int> rendererIndices)
        {
            RendererIndices = new ReadOnlyCollection<int>(
                new List<int>(
                    rendererIndices ??
                        throw new ArgumentNullException(
                            nameof(rendererIndices))));
            if (RendererIndices.Count < 2)
            {
                throw new ArgumentException(
                    "A predicted group holds at least two renderers.",
                    nameof(rendererIndices));
            }
        }

        /// <summary>The capture indices of the renderers, in d4rk merge order.</summary>
        internal IReadOnlyList<int> RendererIndices { get; }
    }
}
