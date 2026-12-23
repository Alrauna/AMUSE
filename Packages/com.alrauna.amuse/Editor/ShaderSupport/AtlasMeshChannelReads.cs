using System;
using System.Collections.Generic;

namespace Alrauna.Amuse.Editor.ShaderSupport
{
    /// <summary>
    /// The reads of one material on the mesh channels UV1 to UV7. A
    /// route that keeps a texture bound on such a channel, or a rule
    /// that reads such a channel as data, records the selector property,
    /// its value, and the channel here. The atlas rewrites UV0 only, so
    /// these reads are safe only while the mesh holds the channel.
    /// Unity feeds UV0 to a shader input whose mesh channel is missing.
    /// <para>
    /// The Poiyomi selectors and the lilToon UV modes share the
    /// numbering: 1, 2, and 3 name the mesh channels UV1, UV2, and
    /// UV3. Every other value names no mesh channel. A rule whose
    /// shader picks the channel another way names the channel itself.
    /// </para>
    /// </summary>
    internal sealed class AtlasMeshChannelReads
    {
        private readonly List<(string SelectorProperty, float Value, int Channel)>
            reads = new List<(string SelectorProperty, float Value, int Channel)>();

        /// <summary>
        /// The recorded reads in record order.
        /// </summary>
        internal IReadOnlyList<(string SelectorProperty, float Value, int Channel)>
            Reads => reads;

        /// <summary>
        /// Records a read through the selector property when its value
        /// names the mesh channel UV1, UV2, or UV3. The compare is exact.
        /// </summary>
        internal void Record(string selectorProperty, float selector)
        {
            if (selector == 1f || selector == 2f || selector == 3f)
            {
                reads.Add((selectorProperty, selector, (int)selector));
            }
        }

        /// <summary>
        /// Records a read of the mesh channel that the shader picks from
        /// the property value. The channel must be one of UV1 to UV7.
        /// </summary>
        internal void RecordChannel(
            string selectorProperty, float value, int channel)
        {
            if (channel < 1 || channel > 7)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(channel),
                    channel,
                    "A recorded read names one of the mesh channels UV1 to UV7.");
            }

            reads.Add((selectorProperty, value, channel));
        }
    }
}
