using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Alrauna.Amuse.Editor.Host
{
    /// <summary>
    /// The captured d4rk state of one avatar: its presence and the
    /// facts of each renderer the prediction reads. The record holds
    /// no live Unity reference. Spec section 6.2.
    /// </summary>
    internal sealed class D4rkCapture
    {
        /// <summary>The capture of an avatar without d4rk.</summary>
        internal static readonly D4rkCapture Absent = new D4rkCapture(
            D4rkPresence.Absent, new List<D4rkRendererFacts>());

        internal D4rkCapture(
            D4rkPresence presence,
            IEnumerable<D4rkRendererFacts> renderers)
        {
            Presence = presence;
            Renderers = new ReadOnlyCollection<D4rkRendererFacts>(
                new List<D4rkRendererFacts>(
                    renderers ??
                        throw new ArgumentNullException(nameof(renderers))));
        }

        internal D4rkPresence Presence { get; }

        /// <summary>The facts of each renderer, in capture order.</summary>
        internal IReadOnlyList<D4rkRendererFacts> Renderers { get; }
    }
}
