using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Alrauna.Amuse.Editor.Host;

namespace Alrauna.Amuse.Editor.Analysis
{
    /// <summary>
    /// One planned merge group: its mode, its stage, its shader row,
    /// its uses with their IDs, its table layout, the route of each
    /// texture and the bytes it adds. Use indices point into the use
    /// list the planner read. The plan holds no live Unity reference.
    /// Spec sections 6.2 to 6.4, 6.6 and 6.10.
    /// </summary>
    internal sealed class MergeGroupPlan
    {
        internal MergeGroupPlan(
            MergeGroupMode mode,
            MergeStage stage,
            string shaderRowName,
            IEnumerable<int> useIndices,
            IDictionary<int, int> idOfUse,
            MergeTableLayout layout,
            IEnumerable<(string Property, MergeTextureRoute Route)>
                textureRoutes,
            AtlasGroupPlan atlasPlan,
            IEnumerable<CapturedAtlasUse> atlasUses,
            IEnumerable<(int TextureInstanceId, long Bytes)> routeSources,
            long textureBytes,
            long ownBytes,
            long cloneBytes,
            bool chargesClone,
            int meshInstanceId,
            int firstCaptureOrder)
        {
            Mode = mode;
            Stage = stage;
            ShaderRowName = shaderRowName ??
                throw new ArgumentNullException(nameof(shaderRowName));
            UseIndices = new ReadOnlyCollection<int>(
                new List<int>(
                    useIndices ??
                        throw new ArgumentNullException(nameof(useIndices))));
            IdOfUse = new ReadOnlyDictionary<int, int>(
                new Dictionary<int, int>(
                    idOfUse ??
                        throw new ArgumentNullException(nameof(idOfUse))));
            Layout = layout;
            TextureRoutes =
                new ReadOnlyCollection<(string Property, MergeTextureRoute Route)>(
                    new List<(string Property, MergeTextureRoute Route)>(
                        textureRoutes ??
                            throw new ArgumentNullException(
                                nameof(textureRoutes))));
            AtlasPlan = atlasPlan;
            AtlasUses = new ReadOnlyCollection<CapturedAtlasUse>(
                new List<CapturedAtlasUse>(
                    atlasUses ??
                        throw new ArgumentNullException(nameof(atlasUses))));
            if ((atlasPlan == null) != (AtlasUses.Count == 0))
            {
                throw new ArgumentException(
                    "An atlas plan comes with its atlas uses, and only" +
                    " with them.",
                    nameof(atlasUses));
            }

            RouteSources =
                new ReadOnlyCollection<(int TextureInstanceId, long Bytes)>(
                    new List<(int TextureInstanceId, long Bytes)>(
                        routeSources ??
                            throw new ArgumentNullException(
                                nameof(routeSources))));
            if (textureBytes < 0 || ownBytes < textureBytes || cloneBytes < 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(ownBytes), "A group adds no negative bytes.");
            }

            TextureBytes = textureBytes;
            OwnBytes = ownBytes;
            CloneBytes = cloneBytes;
            ChargesClone = chargesClone;
            MeshInstanceId = meshInstanceId;
            FirstCaptureOrder = firstCaptureOrder;
        }

        internal MergeGroupMode Mode { get; }

        internal MergeStage Stage { get; }

        /// <summary>The name of the admitted shader row of every use.</summary>
        internal string ShaderRowName { get; }

        /// <summary>The uses of the group, in submesh order.</summary>
        internal IReadOnlyList<int> UseIndices { get; }

        /// <summary>
        /// The material ID of each use. Every use of a canonical group
        /// has ID 0, because the group draws one unchanged material.
        /// Each use of a generated group has its own ID, its position
        /// in <see cref="UseIndices"/>.
        /// </summary>
        internal IReadOnlyDictionary<int, int> IdOfUse { get; }

        /// <summary>The per-ID table layout, or null in a canonical group.</summary>
        internal MergeTableLayout Layout { get; }

        /// <summary>
        /// How each texture property reaches every ID, for every texture
        /// that does not stay bound as it was, sorted by property. It is
        /// empty in a canonical group, and in a generated group whose
        /// textures are equal across its IDs.
        /// </summary>
        internal IReadOnlyList<(string Property, MergeTextureRoute Route)>
            TextureRoutes { get; }

        /// <summary>
        /// The atlas pages of the group, or null when no texture takes
        /// the atlas route. The plan holds one main page. Its use
        /// indices point into <see cref="AtlasUses"/>.
        /// </summary>
        internal AtlasGroupPlan AtlasPlan { get; }

        /// <summary>
        /// The atlas evidence of each use of the group, in capture
        /// order, as the atlas placement planner read it. It is empty
        /// without an atlas plan.
        /// </summary>
        internal IReadOnlyList<CapturedAtlasUse> AtlasUses { get; }

        /// <summary>
        /// The distinct source textures that pages and arrays replace,
        /// with the bytes of each, in first use order. A source that no
        /// longer has any user after the merge is subtracted from the
        /// bytes the group adds (spec section 6.6).
        /// </summary>
        internal IReadOnlyList<(int TextureInstanceId, long Bytes)>
            RouteSources { get; }

        /// <summary>
        /// The bytes of the pages and arrays of the group, less the
        /// sources that no longer have any user once the analysis
        /// subtracted them, never below 0. <see cref="OwnBytes"/> holds
        /// them.
        /// </summary>
        internal long TextureBytes { get; }

        /// <summary>
        /// The bytes the group adds by itself: <see cref="TextureBytes"/>,
        /// and the vertices its IDs and atlas regions split, each with
        /// its widened UV0, bone weights and blend shape deltas.
        /// </summary>
        internal long OwnBytes { get; }

        /// <summary>
        /// The fixed cost of the clone that the group needs: UV0 grows
        /// to four floats on every vertex, and the index buffer grows
        /// when splits pass the 16-bit limit. Every generated group of
        /// one clone needs it, and the clone adds it once.
        /// </summary>
        internal long CloneBytes { get; }

        /// <summary>
        /// Whether <see cref="AddedBytes"/> holds <see cref="CloneBytes"/>.
        /// One group per clone holds it.
        /// </summary>
        internal bool ChargesClone { get; }

        /// <summary>The source mesh whose clone the group writes.</summary>
        internal int MeshInstanceId { get; }

        /// <summary>The capture order of the first use, for a stable order.</summary>
        internal int FirstCaptureOrder { get; }

        /// <summary>
        /// The bytes the group adds against the Extra Memory budget:
        /// <see cref="OwnBytes"/>, plus <see cref="CloneBytes"/> on the
        /// one group that holds the clone's fixed cost.
        /// </summary>
        internal long AddedBytes => OwnBytes + (ChargesClone ? CloneBytes : 0);

        /// <summary>
        /// The same group with other texture bytes and another holder of
        /// the clone cost. The vertex bytes stay.
        /// </summary>
        internal MergeGroupPlan WithBytes(long textureBytes, bool chargesClone)
        {
            return new MergeGroupPlan(
                Mode,
                Stage,
                ShaderRowName,
                UseIndices,
                new Dictionary<int, int>(IdOfUse),
                Layout,
                TextureRoutes,
                AtlasPlan,
                AtlasUses,
                RouteSources,
                textureBytes,
                OwnBytes - TextureBytes + textureBytes,
                CloneBytes,
                chargesClone,
                MeshInstanceId,
                FirstCaptureOrder);
        }
    }
}
