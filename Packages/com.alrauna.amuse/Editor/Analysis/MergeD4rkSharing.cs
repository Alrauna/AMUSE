using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Host;

namespace Alrauna.Amuse.Editor.Analysis
{
    /// <summary>
    /// What the merge planner must respect about d4rk on one avatar,
    /// with every renderer index in the merge capture order. The record
    /// holds no live Unity reference. Spec sections 6.2, 6.4 and 6.8.
    /// <list type="bullet">
    /// <item><see cref="Groups"/>: the renderers d4rk is predicted to
    /// merge. Shared-material groups form only inside one of them, and
    /// only under the Standard presence.</item>
    /// <item><see cref="GeneratedRefusal"/>: when d4rk's behavior with
    /// the material ID channel is unknown or unsafe, every generated
    /// group of the avatar refuses with it. Canonical groups still
    /// run.</item>
    /// <item><see cref="IdChannelRenderers"/>: under the Standard
    /// presence, every renderer d4rk might merge. d4rk merges only
    /// renderers whose UV0 uses zw alike
    /// (<c>d4rkAvatarOptimizer.cs:1523</c>), so once AMUSE writes a
    /// material ID on one of them, AMUSE widens UV0 on all of them.
    /// That needs a two-component UV0 on each, and its bytes are one
    /// fixed cost, <see cref="WideningCostKey"/>.</item>
    /// </list>
    /// </summary>
    internal sealed class MergeD4rkSharing
    {
        /// <summary>The key of the fixed cost that widens UV0 on every renderer d4rk might merge.</summary>
        internal const string WideningCostKey = "d4rk UV0 widening";

        /// <summary>The bytes of UV0 per vertex once it holds four floats.</summary>
        private const int WideUv0Bytes = 16;

        /// <summary>An avatar without d4rk.</summary>
        internal static readonly MergeD4rkSharing None = new MergeD4rkSharing(
            new D4rkPredictedGroup[0],
            MergeUseRefusal.None,
            string.Empty,
            new (int, string, int, int, int, int)[0]);

        internal MergeD4rkSharing(
            IEnumerable<D4rkPredictedGroup> groups,
            MergeUseRefusal generatedRefusal,
            string generatedDetail,
            IEnumerable<(int RendererIndex, string Path, int MeshInstanceId, int VertexCount, int Uv0Dimension, int Uv0Bytes)>
                idChannelRenderers,
            IReadOnlyDictionary<int, string> curveSignatures = null,
            IReadOnlyDictionary<int, IReadOnlyList<string>> slotShaders = null)
        {
            Groups = new ReadOnlyCollection<D4rkPredictedGroup>(
                new List<D4rkPredictedGroup>(
                    groups ?? throw new ArgumentNullException(nameof(groups))));
            GeneratedRefusal = generatedRefusal;
            GeneratedDetail = generatedDetail ??
                throw new ArgumentNullException(nameof(generatedDetail));

            var renderers =
                new SortedDictionary<int, (string Path, int MeshInstanceId, int VertexCount, int Uv0Dimension, int Uv0Bytes)>();
            foreach (var renderer in idChannelRenderers ??
                         throw new ArgumentNullException(nameof(idChannelRenderers)))
            {
                if (renderer.Path == null || renderer.VertexCount < 0 ||
                    renderers.ContainsKey(renderer.RendererIndex))
                {
                    throw new ArgumentException(
                        "Each renderer d4rk might merge is named once, with a path.",
                        nameof(idChannelRenderers));
                }

                renderers.Add(
                    renderer.RendererIndex,
                    (renderer.Path, renderer.MeshInstanceId, renderer.VertexCount,
                        renderer.Uv0Dimension, renderer.Uv0Bytes));
            }

            if (generatedRefusal != MergeUseRefusal.None &&
                (Groups.Count > 0 || renderers.Count > 0))
            {
                throw new ArgumentException(
                    "Shared groups and the UV0 rule exist only where d4rk" +
                    " allows generated groups.",
                    nameof(generatedRefusal));
            }

            foreach (var group in Groups)
            {
                foreach (var index in group.RendererIndices)
                {
                    if (!renderers.ContainsKey(index))
                    {
                        throw new ArgumentException(
                            "A renderer d4rk is predicted to merge is one it might merge.",
                            nameof(idChannelRenderers));
                    }
                }
            }

            IdChannelRenderers = new ReadOnlyDictionary<int, (string Path, int MeshInstanceId, int VertexCount, int Uv0Dimension, int Uv0Bytes)>(
                new Dictionary<int, (string Path, int MeshInstanceId, int VertexCount, int Uv0Dimension, int Uv0Bytes)>(
                    renderers));

            var signatures = new Dictionary<int, string>();
            if (curveSignatures != null)
            {
                foreach (var pair in curveSignatures)
                {
                    if (!renderers.ContainsKey(pair.Key) || pair.Value == null)
                    {
                        throw new ArgumentException(
                            "Each curve signature belongs to a renderer d4rk might merge.",
                            nameof(curveSignatures));
                    }

                    signatures.Add(pair.Key, pair.Value);
                }
            }

            _curveSignatures = signatures;

            var shaders = new Dictionary<int, IReadOnlyList<string>>();
            if (slotShaders != null)
            {
                foreach (var pair in slotShaders)
                {
                    if (!renderers.ContainsKey(pair.Key) || pair.Value == null)
                    {
                        throw new ArgumentException(
                            "Each slot shader list belongs to a renderer d4rk might merge.",
                            nameof(slotShaders));
                    }

                    shaders.Add(pair.Key, new ReadOnlyCollection<string>(new List<string>(pair.Value)));
                }
            }

            _slotShaders = shaders;

            var meshes = new HashSet<int>();
            foreach (var pair in renderers)
            {
                var facts = pair.Value;
                if (UvRefusalDetail == null && facts.Uv0Dimension != 2)
                {
                    UvRefusalDetail = facts.Uv0Dimension == 0
                        ? "Renderer '" + facts.Path + "' has no UV0, and d4rk may merge it." +
                          " d4rk merges only renderers whose UV0 uses zw alike, so" +
                          " AMUSE cannot write the material ID on any of them."
                        : "Renderer '" + facts.Path + "' already uses UV0.zw, and d4rk" +
                          " may merge it. d4rk merges only renderers whose UV0 uses zw" +
                          " alike, so a material ID would stop that merge.";
                }

                if (meshes.Add(facts.MeshInstanceId))
                {
                    WideningBytes += (long)facts.VertexCount * (WideUv0Bytes - facts.Uv0Bytes);
                }
            }
        }

        /// <summary>
        /// The predicted d4rk merge groups, each in d4rk merge order.
        /// Empty unless d4rk runs with its Standard settings.
        /// </summary>
        internal IReadOnlyList<D4rkPredictedGroup> Groups { get; }

        /// <summary>
        /// The refusal of every generated group of the avatar, or
        /// <see cref="MergeUseRefusal.None"/>.
        /// </summary>
        internal MergeUseRefusal GeneratedRefusal { get; }

        /// <summary>The detail sentence of <see cref="GeneratedRefusal"/>.</summary>
        internal string GeneratedDetail { get; }

        /// <summary>
        /// Every renderer d4rk might merge, by renderer index, with the
        /// facts of its mesh. Empty unless d4rk runs with its Standard
        /// settings.
        /// </summary>
        internal IReadOnlyDictionary<int, (string Path, int MeshInstanceId, int VertexCount, int Uv0Dimension, int Uv0Bytes)>
            IdChannelRenderers { get; }

        /// <summary>
        /// Null when every renderer d4rk might merge has a two-component
        /// UV0, otherwise the detail that refuses each generated group on
        /// one of them.
        /// </summary>
        internal string UvRefusalDetail { get; }

        /// <summary>
        /// The bytes that widening UV0 to four floats adds on the meshes
        /// of every renderer d4rk might merge, each mesh once.
        /// </summary>
        internal long WideningBytes { get; }

        /// <summary>
        /// The curve signature of each renderer d4rk might merge, as
        /// <see cref="D4rkRendererFacts.AnimationCurveSignature"/> holds
        /// it: one line per relevant binding, the type and the property
        /// name first.
        /// </summary>
        private readonly Dictionary<int, string> _curveSignatures;

        /// <summary>
        /// The shader name of each material slot of each renderer d4rk
        /// might merge, or null for an empty slot.
        /// </summary>
        private readonly Dictionary<int, IReadOnlyList<string>> _slotShaders;

        /// <summary>
        /// The shader name of each material slot of the renderer d4rk
        /// might merge at <paramref name="rendererIndex"/>, null for an
        /// empty slot, or null when AMUSE did not record them.
        /// </summary>
        internal IReadOnlyList<string> SlotShadersOf(int rendererIndex)
        {
            return _slotShaders.TryGetValue(rendererIndex, out var shaders) ? shaders : null;
        }

        /// <summary>
        /// Whether a clip animates the material property
        /// <paramref name="property"/> on the renderer d4rk might merge
        /// at <paramref name="rendererIndex"/>, read from its d4rk curve
        /// signature. A renderer without a signature animates nothing.
        /// </summary>
        internal bool Animates(int rendererIndex, string property)
        {
            if (!_curveSignatures.TryGetValue(rendererIndex, out var signature))
            {
                return false;
            }

            var binding = "material." + property;
            foreach (var line in signature.Split('\n'))
            {
                var fields = line.Split('|');
                if (fields.Length < 2)
                {
                    continue;
                }

                var name = fields[1];
                if (name == binding ||
                    (name.StartsWith(binding, StringComparison.Ordinal) &&
                     name[binding.Length] == '.'))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// The refusal of every generated group for a d4rk presence,
        /// with its detail. Only the Standard presence and an avatar
        /// without d4rk allow generated groups. Any other presence
        /// either writes the material ID channel, rewrites every
        /// shader, or behaves in a way AMUSE cannot predict, so a
        /// material ID could break the merged look or a d4rk merge.
        /// </summary>
        internal static (MergeUseRefusal Refusal, string Detail) GeneratedRefusalOf(
            D4rkPresence presence)
        {
            switch (presence)
            {
                case D4rkPresence.Absent:
                case D4rkPresence.PendingStandard:
                    return (MergeUseRefusal.None, string.Empty);
                case D4rkPresence.PendingWithIdChannelOptions:
                    return (MergeUseRefusal.IdChannelDisabledByD4rk,
                        "d4rk merges meshes with shader toggles, NaNimation or" +
                        " Merge Different Property Materials, which write UV0.zw.");
                case D4rkPresence.PendingWithShaderRewrite:
                    return (MergeUseRefusal.ShaderRewrittenByD4rk,
                        "d4rk writes material properties as static values, so it" +
                        " rewrites every shader, the merge shaders too.");
                case D4rkPresence.PendingUnknownSettings:
                    return (MergeUseRefusal.IdChannelWouldChangeD4rkMerge,
                        "d4rk runs with settings AMUSE cannot read, so a material" +
                        " ID in UV0.zw could stop one of its merges.");
                case D4rkPresence.VersionNotPinned:
                    return (MergeUseRefusal.IdChannelWouldChangeD4rkMerge,
                        "The installed d4rk version is not one AMUSE knows, so a" +
                        " material ID in UV0.zw could stop one of its merges.");
                case D4rkPresence.MultipleComponents:
                    return (MergeUseRefusal.IdChannelWouldChangeD4rkMerge,
                        "The avatar holds more than one d4rk component, so a" +
                        " material ID in UV0.zw could stop one of its merges.");
                default:
                    throw new ArgumentOutOfRangeException(nameof(presence), presence, null);
            }
        }
    }
}
