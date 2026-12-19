using System.Collections.Generic;

namespace Alrauna.Amuse.Editor.Semantics
{
    /// <summary>
    /// The reads of one material on the mesh channels UV1, UV2, and
    /// UV3. A route that keeps a texture bound on such a channel, or a
    /// rule that reads such a channel as data, records the selector
    /// property and its value here. The atlas rewrites UV0 only, so
    /// these reads are safe only while the mesh holds the channel.
    /// Unity feeds UV0 to a shader input whose mesh channel is missing.
    /// <para>
    /// The Poiyomi selectors and the lilToon UV modes share the
    /// numbering: 1, 2, and 3 name the mesh channels UV1, UV2, and
    /// UV3. Every other value names no mesh channel and records
    /// nothing. The compare is exact.
    /// </para>
    /// </summary>
    internal sealed class AtlasMeshChannelReads
    {
        private readonly List<(string SelectorProperty, int Channel)> reads =
            new List<(string SelectorProperty, int Channel)>();

        /// <summary>
        /// The recorded reads in record order.
        /// </summary>
        internal IReadOnlyList<(string SelectorProperty, int Channel)> Reads =>
            reads;

        /// <summary>
        /// Records a read through the selector property when its value
        /// names the mesh channel UV1, UV2, or UV3.
        /// </summary>
        internal void Record(string selectorProperty, float selector)
        {
            if (selector == 1f || selector == 2f || selector == 3f)
            {
                reads.Add((selectorProperty, (int)selector));
            }
        }
    }
}
