using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Alrauna.Amuse.Editor.Core.Merge
{
    /// <summary>
    /// Standard d4rk predictions in merge capture indices. The planner needs the
    /// shader of even a refused slot: d4rk may place a shared material there first.
    /// </summary>
    internal sealed class MergeD4rkSharing
    {
        internal static readonly MergeD4rkSharing None = new MergeD4rkSharing(
            Array.Empty<D4rkPredictedGroup>(), new Dictionary<int, (string, string[])>());

        internal MergeD4rkSharing(
            IEnumerable<D4rkPredictedGroup> groups,
            IReadOnlyDictionary<int, (string Path, string[] Shaders)> slots)
        {
            Groups = new List<D4rkPredictedGroup>(groups).AsReadOnly();
            var renderers = new Dictionary<int, (string Path, IReadOnlyList<string> Shaders)>(slots.Count);
            foreach (var group in Groups)
            {
                foreach (var index in group.RendererIndices)
                {
                    var renderer = slots[index];
                    renderers.Add(index, (renderer.Path, Array.AsReadOnly((string[])renderer.Shaders.Clone())));
                }
            }

            Renderers = new ReadOnlyDictionary<int, (string Path, IReadOnlyList<string> Shaders)>(renderers);
        }

        internal IReadOnlyList<D4rkPredictedGroup> Groups { get; }
        internal IReadOnlyDictionary<int, (string Path, IReadOnlyList<string> Shaders)> Renderers { get; }
    }
}
