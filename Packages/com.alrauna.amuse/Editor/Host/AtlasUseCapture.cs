using System;
using System.Collections.Generic;
using System.Text;
using Alrauna.Amuse.Editor.Core.Atlas;
using Alrauna.Amuse.Editor.Core.Evidence;
using Alrauna.Amuse.Editor.Semantics;
using Alrauna.Amuse.Editor.Semantics.LilToon;
using Alrauna.Amuse.Editor.Semantics.Poiyomi;
using Alrauna.Amuse.Editor.ShaderSupport;
using nadena.dev.ndmf.animator;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Host
{
    // TRANSIENT HOST OBSERVATION ONLY: the outcome keeps the live
    // renderer so the pass can write back to the exact slot it came
    // from. The captured record beside it holds no live reference.
    internal sealed class AtlasUseOutcome
    {
        internal Renderer Renderer { get; }
        internal int SlotIndex { get; }

        /// <summary>
        /// The immutable record of the use, or null when the use
        /// refused.
        /// </summary>
        internal CapturedAtlasUse Use { get; }

        /// <summary>
        /// The refusal that stopped the capture, or
        /// <see cref="AtlasUseRefusal.None"/> when the use was admitted.
        /// </summary>
        internal AtlasUseRefusal Refusal { get; }

        /// <summary>The slot material, or null when the slot has none.</summary>
        internal Material Material { get; }

        /// <summary>
        /// The member texture when the capture read it, or null.
        /// </summary>
        internal Texture MemberTexture { get; }

        /// <summary>
        /// The sentence that names the exact bad value. It is empty when
        /// the use was admitted or when the cause has no detail.
        /// </summary>
        internal string Detail { get; }
        internal string Cohort { get; }
        internal bool TargetOverride { get; }

        internal AtlasUseOutcome(
            Renderer renderer,
            int slotIndex,
            CapturedAtlasUse use,
            AtlasUseRefusal refusal,
            Material material,
            Texture memberTexture,
            string detail, string cohort = null, bool targetOverride = false)
        {
            Renderer = renderer;
            SlotIndex = slotIndex;
            Use = use;
            Refusal = refusal;
            Material = material;
            MemberTexture = memberTexture;
            Detail = detail ?? string.Empty;
            Cohort = cohort;
            TargetOverride = targetOverride;
        }
    }

    /// <summary>
    /// Captures one use per renderer slot of the avatar, or the first
    /// refusal that stops that use. A use is one material slot of one
    /// renderer. The caller passes the committed animation graph it
    /// enumerated after the animator scope closed, so the capture sees
    /// every curve that a later pass committed.
    /// <para>
    /// The check order per slot is part of the contract. The first
    /// refusal wins, and the order runs from the renderer to the
    /// texture: renderer kind, mesh presence, topology, renderer shape
    /// animation, a slot that shares the last submesh, slot material
    /// presence, a material swap binding, the vendor lock, the shader
    /// row, the feature keywords, the required values, the assigned
    /// textures, the companion route values, property blocks
    /// renderer-wide first, animated route properties, the member
    /// texture, the texture transform, the UV0 channel, the mesh
    /// channels that other reads need, the unit square, and then the
    /// companion textures. An earlier check therefore never reads
    /// state a later refusal would have made unreachable.
    /// </para>
    /// <para>
    /// The animation breadth is deliberately wider than an exact match.
    /// A float binding whose property, without the <c>material.</c>
    /// prefix and without one component suffix, starts with a route or
    /// condition property name refuses the use. A prefix match refuses
    /// more than an exact match, because a prefix family such as
    /// <c>_MainTex</c> covers the transform and every suffixed variant
    /// of the property. That is safe. Milestone 2 refuses every animated
    /// route property, which also refuses more than an admission gate
    /// would. That is a coverage gap, not a false positive.
    /// </para>
    /// </summary>
    internal static class AtlasUseCapture
    {
        /// <summary>
        /// The page formats of Milestone 2. Each is admitted in its
        /// sRGB and its linear form, because the page copies the exact
        /// source graphics format. A crunched variant refuses, because
        /// its bytes are not raw blocks.
        /// </summary>
        private static readonly HashSet<TextureFormat> SupportedPageFormats =
            new HashSet<TextureFormat>
            {
                TextureFormat.RGBA32,
                TextureFormat.RGB24,
                TextureFormat.DXT1,
                TextureFormat.DXT5,
                TextureFormat.BC4,
                TextureFormat.BC5,
                TextureFormat.BC7,
            };

        // Lives only during one compiler discovery. No selected plans or prepared objects are cached.
        internal sealed class Snapshot
        {
            internal readonly Renderer[] Renderers;
            internal readonly (Material[] slots, Mesh mesh, bool nested, RendererAnimationFacts animation)[] Rows;
            internal readonly Dictionary<Shader, HashSet<string>> Keywords = new();
            internal readonly Dictionary<(int, SurfaceChanges?, ParameterProjection, bool, bool, Material, bool, SurfaceImages),
                (AtlasUseOutcome outcome, List<(Texture2D texture,string property)> tests)> Captures = new();
            internal int Evaluations;

            internal Snapshot(GameObject root, CommittedControllerGraphResult graph, IPlatformAnimatorBindings bindings)
            {
                var ready = bindings != null && graph?.Refusal == AvatarAnimationRefusal.None;
                var observations = ready ? RendererAnimationFacts.ObserveGraph(graph,bindings) : null;
                Renderers = root.GetComponentsInChildren<Renderer>(true);
                Rows = new (Material[], Mesh, bool, RendererAnimationFacts)[Renderers.Length];
                for (int i = 0; i < Renderers.Length; ++i)
                {
                    var r = Renderers[i];
                    Rows[i] = (r.sharedMaterials,UnityRendererGeometryExtractor.SharedMeshOf(r),
                        ready && RendererAnimationFacts.HasNestedController(r.transform,root.transform),
                        RendererAnimationFacts.Of(root,r,observations,atlas:true));
                }
            }
        }

        private static AtlasUseOutcome AtLevel(AtlasUseOutcome value, List<(Texture2D texture,string property)> tests, int level)
        {
            // Checkpoints are recorded in capture order, before any later, level-independent refusal.
            foreach (var test in tests)
            {
                var t = test.texture;
                bool shortChain = t.mipmapCount < level;
                if (!shortChain && SourceIsBlockAligned(t,level)) continue;
                var detail = shortChain ? AtlasRefusalDetail.SourceMipChainTooShort(t,level) :
                    AtlasRefusalDetail.SourceNotAligned(t,level,BlockSizeOf(t.format));
                return new AtlasUseOutcome(value.Renderer,value.SlotIndex,null,
                    shortChain ? AtlasUseRefusal.SourceMipChainTooShort : AtlasUseRefusal.SourceNotAligned,
                    value.Material,value.MemberTexture,test.property == null ? detail : AtlasRefusalDetail.RouteTexture(test.property,detail),
                    targetOverride:value.TargetOverride);
            }
            return value;
        }

        internal static IReadOnlyList<AtlasUseOutcome> Capture(
            GameObject avatarRoot,
            CommittedControllerGraphResult graph,
            IPlatformAnimatorBindings bindings,
            int protectedMipLevelCount, Snapshot snapshot = null) => CaptureAll(avatarRoot, graph, bindings, protectedMipLevelCount, null, snapshot:snapshot);

        internal static IReadOnlyList<AtlasUseOutcome> CaptureSurfaces(GameObject avatarRoot,
            CommittedControllerGraphResult graph, IPlatformAnimatorBindings bindings, int protectedMipLevelCount,
            SurfaceChanges changes, IReadOnlyDictionary<int, ParameterProjection> projections = null, bool independentVisibility = false, Snapshot snapshot = null) =>
            CaptureAll(avatarRoot, graph, bindings, protectedMipLevelCount, changes, projections, independentVisibility: independentVisibility,snapshot:snapshot);

        internal static IReadOnlyList<AtlasUseOutcome> CaptureImages(GameObject root, CommittedControllerGraphResult graph,
            IPlatformAnimatorBindings bindings, int levels, IReadOnlyDictionary<int, SurfaceImageProjection> projections,
            bool independentVisibility = false, Snapshot snapshot = null) =>
            CaptureAll(root, graph, bindings, levels, SurfaceChanges.None, images: projections, independentVisibility: independentVisibility,snapshot:snapshot);

        private static IReadOnlyList<AtlasUseOutcome> CaptureAll(GameObject avatarRoot,
            CommittedControllerGraphResult graph, IPlatformAnimatorBindings bindings, int protectedMipLevelCount,
            SurfaceChanges? surface, IReadOnlyDictionary<int, ParameterProjection> projections = null,
            IReadOnlyDictionary<int, SurfaceImageProjection> images = null, bool independentVisibility = false, Snapshot snapshot = null)
        {
            if (avatarRoot == null)
            {
                throw new ArgumentNullException(nameof(avatarRoot));
            }

            // A null binding capability names the same fact as a refused
            // graph: the capture cannot observe animation, so every use
            // refuses. A null avatar root is a caller defect and throws.
            var graphReady =
                bindings != null &&
                graph != null &&
                graph.Refusal == AvatarAnimationRefusal.None;

            var inputs = snapshot ?? new Snapshot(avatarRoot,graph,bindings);
            var declaredKeywords = inputs.Keywords;
            var outcomes = new List<AtlasUseOutcome>();
            var captureOrder = 0;
            for (var rendererIndex = 0; rendererIndex < inputs.Renderers.Length; rendererIndex++)
            {
                var renderer = inputs.Renderers[rendererIndex];
                var (slots,mesh,nested,animation) = inputs.Rows[rendererIndex];
                for (var slotIndex = 0;
                    slotIndex < slots.Length;
                    slotIndex++)
                {
                    CapturedAtlasUse use = null;
                    var refusal = AtlasUseRefusal.None;
                    Texture memberTexture = null;
                    var detail = string.Empty;
                    SurfaceImageProjection image = null;
                    images?.TryGetValue(captureOrder, out image);
                    var parameters = image?.Original ?? (projections != null && projections.TryGetValue(captureOrder,out var projection) ? projection : null);
                    var cacheKey = (captureOrder, image?.Changes ?? surface, parameters, image != null, independentVisibility,
                        image?.Target, image?.Animation != null, image?.Images);
                    if (snapshot != null && snapshot.Captures.TryGetValue(cacheKey,out var previous))
                    {
                        outcomes.Add(AtLevel(previous.outcome,previous.tests,protectedMipLevelCount));
                        ++captureOrder;
                        continue;
                    }
                    var tests = snapshot == null ? null : new List<(Texture2D,string)>();
                    if (snapshot != null) ++snapshot.Evaluations;
                    if (!graphReady)
                    {
                        refusal =
                            AtlasUseRefusal.AnimationGraphUnavailable;
                    }
                    else if (nested)
                    {
                        refusal = AtlasUseRefusal.Layout;
                        detail = "A nested Animator can switch materials using controller-relative paths.";
                    }
                    else
                    {
                        CaptureSlot(
                            renderer,
                            rendererIndex,
                            slots,
                            slotIndex,
                            mesh,
                            animation,
                            protectedMipLevelCount,
                            declaredKeywords,
                            captureOrder, image?.Changes ?? surface, image?.Parameters ?? parameters, image, tests,
                            out use,
                            out refusal,
                            out memberTexture,
                            out detail);
                    }

                    string cohort = null;
                    if (use != null)
                    {
                        // A routed or unused assigned texture can stream even if the main page cannot.
                        var key = new StringBuilder();
                        bool separate = animation.VisibilityAnimated || !renderer.enabled || !renderer.gameObject.activeInHierarchy;
                        bool resident = independentVisibility && Resident(image?.Target ?? slots[slotIndex]);
                        if (renderer.forceRenderingOff || separate && !resident) key.Append(rendererIndex);
                        if (independentVisibility && !resident) key.Append(":lifetime");
                        var compatible = AppendStreaming(key, (Texture2D)memberTexture);
                        foreach (var companion in use.Companions)
                            compatible &= AppendStreaming(key, (Texture2D)(image?.Target ?? slots[slotIndex]).GetTexture(companion.Property));
                        if (!compatible)
                        {
                            refusal = AtlasUseRefusal.Layout;
                            detail = "The current mip limit, streaming priority or mip group cannot be preserved.";
                            use = null;
                        }
                        else cohort = key.ToString();
                    }

                    var outcome = new AtlasUseOutcome(
                        renderer,
                        slotIndex,
                        use,
                        refusal,
                        image?.Target ?? slots[slotIndex],
                        memberTexture,
                        detail, cohort, image?.Target != null && image.Target != slots[slotIndex]);
                    if (use != null && IsToonStandardFallback(outcome.Material))
                    {
                        var unmapped = MaterialKeyWalker.UnmappedFallback(outcome);
                        if (unmapped != null)
                            outcome = new AtlasUseOutcome(renderer, slotIndex, null, AtlasUseRefusal.Layout,
                                outcome.Material, memberTexture, "Unverified fallback UV binding: " + unmapped + ".");
                    }
                    if (snapshot != null && refusal is not (AtlasUseRefusal.SourceMipChainTooShort or AtlasUseRefusal.SourceNotAligned))
                        snapshot.Captures.Add(cacheKey,(outcome,tests));
                    outcomes.Add(outcome);
                    captureOrder++;
                }
            }

            return outcomes;
        }

        private static bool Resident(Material material)
        {
            foreach (int property in material.GetTexturePropertyNameIDs())
            {
                var texture = material.GetTexture(property);
                if (texture != null && (texture is not Texture2D image || image.streamingMipmaps)) return false;
            }
            return true;
        }

        private static bool AppendStreaming(StringBuilder key, Texture2D texture)
        {
            key.Append(texture.streamingMipmaps ? ":stream" : ":resident");
            return texture.activeMipmapLimit == 0 && !texture.ignoreMipmapLimit &&
                   string.IsNullOrEmpty(texture.mipmapLimitGroup) &&
                   (!texture.streamingMipmaps || texture.streamingMipmapsPriority == 0);
        }

        private static void CaptureSlot(
            Renderer renderer,
            int rendererIndex,
            Material[] slots,
            int slotIndex,
            Mesh mesh,
            RendererAnimationFacts animation,
            int protectedMipLevelCount,
            Dictionary<Shader, HashSet<string>> declaredKeywords,
            int captureOrder, SurfaceChanges? surface, ParameterProjection projection, SurfaceImageProjection image,
            List<(Texture2D,string)> tests, out CapturedAtlasUse use,
            out AtlasUseRefusal refusal,
            out Texture memberTexture,
            out string detail)
        {
            use = null;
            refusal = AtlasUseRefusal.None;
            memberTexture = null;
            detail = string.Empty;

            if (!(renderer is MeshRenderer) &&
                !(renderer is SkinnedMeshRenderer))
            {
                refusal = AtlasUseRefusal.UnsupportedRenderer;
                detail = AtlasRefusalDetail.UnsupportedRenderer(renderer);
                return;
            }

            // A mesh without submeshes has no part any slot can draw,
            // and the clamped submesh read below would leave the valid
            // range, so both shapes refuse the same way.
            if (mesh == null || mesh.subMeshCount == 0)
            {
                refusal = AtlasUseRefusal.MissingMesh;
                detail = AtlasRefusalDetail.MissingMesh(mesh);
                return;
            }

            if (!mesh.isReadable)
            {
                refusal = AtlasUseRefusal.Layout;
                detail = "The mesh UVs and index buffers cannot be read.";
                return;
            }
            if (renderer is MeshRenderer mr && mr.additionalVertexStreams != null)
            {
                refusal = AtlasUseRefusal.Layout;
                detail = "Additional vertex streams can override the mesh UVs.";
                return;
            }

            // A slot past the last submesh draws the last submesh again,
            // so its submesh read stays in range for the checks below.
            var submeshCount = mesh.subMeshCount;
            var submeshIndex = Math.Min(slotIndex, submeshCount - 1);
            var topology = mesh.GetTopology(submeshIndex);
            if (topology != MeshTopology.Triangles)
            {
                refusal = AtlasUseRefusal.NonTriangleTopology;
                detail = AtlasRefusalDetail.NonTriangleTopology(
                    mesh, submeshIndex, topology);
                return;
            }

            if (animation.ShapeAnimated)
            {
                refusal = AtlasUseRefusal.AnimatedRendererShape;
                detail = AtlasRefusalDetail.AnimatedProperty(
                    animation.ShapeProperty);
                return;
            }

            if (slots.Length > submeshCount &&
                slotIndex >= submeshCount - 1)
            {
                refusal = AtlasUseRefusal.SlotSharesSubmesh;
                detail = AtlasRefusalDetail.SlotSharesSubmesh(
                    slots.Length, mesh, submeshCount);
                return;
            }

            var material = image?.Target ?? slots[slotIndex];
            if (material == null)
            {
                refusal = AtlasUseRefusal.MissingMaterial;
                return;
            }

            if (image?.Animation == null && animation.SwappedSlots.Contains(slotIndex))
            {
                refusal = AtlasUseRefusal.AnimatedMaterialSlot;
                return;
            }

            PreRoute(material, declaredKeywords, out var shaderRowName, out var table, out var meshChannelReads,
                out refusal, out detail);
            if (refusal != AtlasUseRefusal.None) return;

            // A model exists only on a reviewed row. A toon standard
            // fallback tag swaps the shader at runtime, so every value
            // and every keyword counts and no stale name is skipped
            // there. The dead set feeds the route walk, so it is
            // computed before the walk.
            var liveValues = table.LiveValues;
            var deadProperties = NoDeadProperties;
            var toonStandardFallback = IsToonStandardFallback(material);
            var skipStaleSavedNames = liveValues != null && !toonStandardFallback;
            var hasBlock = renderer.HasPropertyBlock();
            var switchIsDynamic = hasBlock || skipStaleSavedNames || animation.TextureWriters != null
                ? SwitchIsDynamicOf(renderer, slotIndex, animation.AnimatedMaterialPropertyNames)
                : null;
            if (skipStaleSavedNames)
            {
                deadProperties = liveValues.DeadProperties(
                    material, shaderRowName, switchIsDynamic);
            }

            var outlineRow = table.HasOutlinePass(shaderRowName);
            var unassignedRoutes = hasBlock || animation.TextureWriters != null ? new List<string>() : null;
            var resolution = ResolveRouteTextures(
                material, table, outlineRow, deadProperties,
                unassignedRoutes, switchIsDynamic, meshChannelReads, surface, image != null);
            if (resolution.Unlisted.Count > 0)
            {
                refusal = AtlasUseRefusal.UnlistedTexture;
                detail = AtlasRefusalDetail.UnlistedTextures(
                    resolution.Unlisted);
                return;
            }

            foreach (var pending in resolution.PendingUv0)
            {
                var unheldRouteValue =
                    pending.Route.UnheldRequiredValue(material);
                if (unheldRouteValue != null)
                {
                    refusal = AtlasUseRefusal.RequiredValueNotHeld;
                    detail = unheldRouteValue;
                    return;
                }
            }

            var conditions = new List<string>(table.ConditionProperties);
            conditions.AddRange(resolution.ConditionProperties);
            conditions.AddRange(resolution.AliasProperties);
            // A UV0 route in the active shader does not prove that the
            // fallback selects the same UVs. Check even selectors declared
            // only by the fallback, including property blocks and curves.
            foreach (var pending in resolution.PendingUv0)
            {
                string selector = null;
                switch (pending.Route.Property)
                {
                    case "_EmissionMap" when toonStandardFallback: selector = "_EmissionUV"; break;
                    case "_DetailAlbedoMap":
                    case "_DetailNormalMap": selector = toonStandardFallback ? "_DetailUV" : "_UVSec"; break;
                    case "_AudioLinkMask" when toonStandardFallback: selector = "_ALMaskUVChannel"; break;
                }
                if (selector == null) continue;
                conditions.Add(selector);
                if (MaterialKeyWalker.UsesDefaultUv(material, selector)) continue;
                refusal = AtlasUseRefusal.Layout;
                detail = "Fallback selector " + selector + " must use UV0 for " + pending.Route.Property + ".";
                return;
            }

            if (hasBlock)
            {
                var blockProperty = PropertyBlockRouteProperty(
                    renderer,
                    slotIndex,
                    table.MemberProperty,
                    conditions,
                    unassignedRoutes,
                    out var rendererWide);
                if (blockProperty != null)
                {
                    refusal = AtlasUseRefusal.PropertyBlockOnRouteProperty;
                    detail = AtlasRefusalDetail.PropertyBlock(
                        blockProperty, rendererWide, slotIndex);
                    return;
                }
            }

            // An object curve can introduce the only texture on an empty
            // live route. A float writer alone cannot introduce a texture.
            if (animation.TextureWriters != null)
                foreach (var property in animation.TextureWriters)
                    if (unassignedRoutes.Contains(property) || MaterialKeyWalker.FallbackPropertyNames.Contains(property))
                        conditions.Add(property);

            var animatedProperty = AnimatedRouteProperty(
                animation, table.MemberProperty, conditions);
            if (animatedProperty != null)
            {
                refusal = AtlasUseRefusal.AnimatedRouteProperty;
                detail = AtlasRefusalDetail.AnimatedProperty(
                    animatedProperty);
                return;
            }

            var texture = material.GetTexture(table.MemberProperty);
            memberTexture = texture;
            if (texture == null)
            {
                refusal = AtlasUseRefusal.MissingMainTexture;
                detail = AtlasRefusalDetail.MissingMainTexture(
                    table.MemberProperty);
                return;
            }

            if (!(texture is Texture2D texture2D) ||
                texture2D.dimension !=
                    UnityEngine.Rendering.TextureDimension.Tex2D)
            {
                refusal = AtlasUseRefusal.UnsupportedTextureDimension;
                detail = AtlasRefusalDetail.UnsupportedTextureDimension(
                    texture);
                return;
            }

            var sourceProblem = SourceAssetProblem(texture2D);
            if (sourceProblem != null)
            {
                refusal = AtlasUseRefusal.SourceNotAnAsset;
                detail = sourceProblem;
                return;
            }

            if (!SupportedPageFormats.Contains(texture2D.format))
            {
                refusal = AtlasUseRefusal.UnsupportedFormat;
                detail = AtlasRefusalDetail.UnsupportedFormat(texture2D);
                return;
            }

            if (!UnityTextureEvidence.TryGetAtlasSampler(
                    texture2D, out var sampler))
            {
                refusal = AtlasUseRefusal.UnsupportedWrap;
                detail = AtlasRefusalDetail.UnsupportedWrap(texture2D);
                return;
            }

            tests?.Add((texture2D,null));
            if (texture2D.mipmapCount < protectedMipLevelCount)
            {
                refusal = AtlasUseRefusal.SourceMipChainTooShort;
                detail = AtlasRefusalDetail.SourceMipChainTooShort(
                    texture2D, protectedMipLevelCount);
                return;
            }

            if (!SourceIsBlockAligned(texture2D, protectedMipLevelCount))
            {
                refusal = AtlasUseRefusal.SourceNotAligned;
                detail = AtlasRefusalDetail.SourceNotAligned(
                    texture2D,
                    protectedMipLevelCount,
                    BlockSizeOf(texture2D.format));
                return;
            }

            foreach (var transform in table.TransformProperties)
            {
                var value = material.GetVector(transform.Property);
                if (value.x != transform.Identity.x ||
                    value.y != transform.Identity.y ||
                    value.z != transform.Identity.z ||
                    value.w != transform.Identity.w)
                {
                    refusal = AtlasUseRefusal.NonIdentityTransform;
                    detail = AtlasRefusalDetail.NonIdentityTransform(
                        transform.Property, value, transform.Identity);
                    return;
                }
            }

            var channel = new List<Vector2>();
            mesh.GetUVs(0, channel);
            if (channel.Count == 0 || mesh.GetVertexAttributeDimension(UnityEngine.Rendering.VertexAttribute.TexCoord0) < 2)
            {
                refusal = AtlasUseRefusal.MissingRouteChannel;
                detail = AtlasRefusalDetail.MissingRouteChannel(mesh);
                return;
            }

            if (TryFindMissingChannelRead(
                    mesh, meshChannelReads, out var missingRead))
            {
                refusal = AtlasUseRefusal.CoordinateChannelMissing;
                detail = AtlasRefusalDetail.CoordinateChannelMissing(
                    missingRead.SelectorProperty,
                    missingRead.Value,
                    missingRead.Channel,
                    mesh);
                return;
            }

            if (mesh.GetIndexCount(submeshIndex) == 0)
            {
                refusal = AtlasUseRefusal.EmptySubmesh;
                detail = AtlasRefusalDetail.EmptySubmesh(mesh, submeshIndex);
                return;
            }

            if (!TryCaptureUvRect(
                    mesh,
                    submeshIndex,
                    channel,
                    out var uvRect,
                    out var offendingVertex))
            {
                refusal = AtlasUseRefusal.UvOutsideUnitSquare;
                detail = AtlasRefusalDetail.UvOutsideUnitSquare(
                    offendingVertex, channel[offendingVertex]);
                return;
            }

            var companions = new List<CapturedAtlasCompanion>();
            refusal = CaptureCompanions(
                material,
                outlineRow,
                resolution,
                texture2D,
                sampler,
                protectedMipLevelCount,
                companions, image, captureOrder, tests,
                out detail);
            if (refusal != AtlasUseRefusal.None)
            {
                return;
            }

            use = new CapturedAtlasUse(
                rendererIndex,
                slotIndex,
                submeshIndex,
                shaderRowName,
                texture2D.GetInstanceID(),
                texture2D.graphicsFormat,
                texture2D.width,
                texture2D.height,
                texture2D.mipmapCount,
                sampler,
                uvRect,
                MaterialKeyOf(
                    material,
                    resolution.KeySkipped,
                    deadProperties,
                    liveValues,
                    skipStaleSavedNames,
                    toonStandardFallback, surface.GetValueOrDefault(), projection),
                image?.Animation == null ? animation.AnimatedMaterialPropertyNames : Array.Empty<string>(),
                captureOrder,
                companions,
                resolution.AliasProperties);
            if (image?.Images != null) use = use.WithImages(image.Images);
        }

        /// <summary>
        /// The inline trilinear Repeat sampler of a route without its
        /// own sampler state. It asks for no anisotropy and no bias.
        /// </summary>
        private static readonly AtlasSamplerFacts InlineTrilinearRepeat =
            new AtlasSamplerFacts(
                FilterMode.Trilinear,
                UnityEngine.TextureWrapMode.Repeat,
                UnityEngine.TextureWrapMode.Repeat,
                0,
                0f);

        /// <summary>
        /// The Poiyomi <c>sampler_linear_repeat</c> facts. The test
        /// suite reads the constants to pin them against the record.
        /// </summary>
        internal static readonly AtlasSamplerFacts InlineLinearRepeat =
            new AtlasSamplerFacts(
                FilterMode.Bilinear,
                UnityEngine.TextureWrapMode.Repeat,
                UnityEngine.TextureWrapMode.Repeat,
                0,
                0f);

        /// <summary>
        /// The Poiyomi <c>sampler_point_repeat</c> facts. The test
        /// suite reads the constants to pin them against the record.
        /// </summary>
        internal static readonly AtlasSamplerFacts InlinePointRepeat =
            new AtlasSamplerFacts(
                FilterMode.Point,
                UnityEngine.TextureWrapMode.Repeat,
                UnityEngine.TextureWrapMode.Repeat,
                0,
                0f);

        private const string OutlineTextureProperty = "_OutlineTex";

        /// <summary>
        /// Captures every pending UV0 companion in shader property
        /// order, or the first refusal. Per companion the order is the
        /// transforms, the texture dimension, the effective sampler, the
        /// member alias, the source asset, the format, the mip chain,
        /// the block alignment, and the size ratio. A companion that is
        /// the member texture under the member sampler facts becomes a
        /// page alias and needs no page. Then an outline row whose
        /// companions read <c>sampler_MainTex</c> needs an outline
        /// texture with the main sampler facts, because the outline
        /// pass reads <c>sampler_MainTex</c> as the outline sampler.
        /// </summary>
        private static AtlasUseRefusal CaptureCompanions(
            Material material,
            bool outlineRow,
            AtlasRouteResolution resolution,
            Texture2D main,
            AtlasSamplerFacts mainSampler,
            int protectedMipLevelCount,
            List<CapturedAtlasCompanion> companions, SurfaceImageProjection image, int captureOrder, List<(Texture2D,string)> tests,
            out string detail)
        {
            detail = string.Empty;
            var memberSamplerUsed = false;
            foreach (var pending in resolution.PendingUv0)
            {
                var route = pending.Route;
                var texture = pending.Texture;
                foreach (var transform in route.TransformProperties)
                {
                    var value = material.GetVector(transform.Property);
                    if (transform.Property == route.Property + "_ST" && image?.Projects(route.Property) == true) continue;
                    if (value.x != transform.Identity.x ||
                        value.y != transform.Identity.y ||
                        value.z != transform.Identity.z ||
                        value.w != transform.Identity.w)
                    {
                        detail = AtlasRefusalDetail.RouteTexture(
                            route.Property,
                            AtlasRefusalDetail.NonIdentityTransform(
                                transform.Property, value, transform.Identity));
                        return AtlasUseRefusal.NonIdentityTransform;
                    }
                }

                if (!(texture is Texture2D texture2D) ||
                    texture2D.dimension !=
                        UnityEngine.Rendering.TextureDimension.Tex2D)
                {
                    detail = AtlasRefusalDetail.RouteTexture(
                        route.Property,
                        AtlasRefusalDetail.UnsupportedTextureDimension(texture));
                    return AtlasUseRefusal.UnsupportedTextureDimension;
                }

                AtlasSamplerFacts facts;
                switch (route.Sampler)
                {
                    case AtlasCompanionSampler.Own:
                        if (!UnityTextureEvidence.TryGetAtlasSampler(
                                texture2D, out facts))
                        {
                            detail = AtlasRefusalDetail.RouteTexture(
                                route.Property,
                                AtlasRefusalDetail.UnsupportedWrap(texture2D));
                            return AtlasUseRefusal.UnsupportedWrap;
                        }

                        break;
                    case AtlasCompanionSampler.Member:
                        facts = mainSampler;
                        memberSamplerUsed = true;
                        break;
                    case AtlasCompanionSampler.InlineTrilinearRepeat:
                        facts = InlineTrilinearRepeat;
                        break;
                    case AtlasCompanionSampler.InlineLinearRepeat:
                        facts = InlineLinearRepeat;
                        break;
                    case AtlasCompanionSampler.InlinePointRepeat:
                        facts = InlinePointRepeat;
                        break;
                    case AtlasCompanionSampler.InlineClamp:
                        // A clamp companion refuses its UV0 use
                        // through its own required value before the
                        // sampler step runs. A pending use here
                        // means a route built its facts wrong.
                        throw new InvalidOperationException(
                            "The companion route '" + route.Property +
                            "' names the clamp sampler on a UV0 use." +
                            " The route must refuse that use before" +
                            " the sampler step.");
                    default:
                        throw new InvalidOperationException(
                            "The companion route '" + route.Property +
                            "' names the unknown sampler " + route.Sampler +
                            ".");
                }

                if (ReferenceEquals(texture2D, main) &&
                    facts.Equals(mainSampler))
                {
                    resolution.AliasProperties.Add(route.Property);
                    continue;
                }

                var sourceProblem = SourceAssetProblem(texture2D);
                if (sourceProblem != null)
                {
                    detail = AtlasRefusalDetail.RouteTexture(
                        route.Property, sourceProblem);
                    return AtlasUseRefusal.SourceNotAnAsset;
                }

                if (!SupportedPageFormats.Contains(texture2D.format))
                {
                    detail = AtlasRefusalDetail.RouteTexture(
                        route.Property,
                        AtlasRefusalDetail.UnsupportedFormat(texture2D));
                    return AtlasUseRefusal.UnsupportedFormat;
                }

                tests?.Add((texture2D,route.Property));
                if (texture2D.mipmapCount < protectedMipLevelCount)
                {
                    detail = AtlasRefusalDetail.RouteTexture(
                        route.Property,
                        AtlasRefusalDetail.SourceMipChainTooShort(
                            texture2D, protectedMipLevelCount));
                    return AtlasUseRefusal.SourceMipChainTooShort;
                }

                if (!SourceIsBlockAligned(texture2D, protectedMipLevelCount))
                {
                    detail = AtlasRefusalDetail.RouteTexture(
                        route.Property,
                        AtlasRefusalDetail.SourceNotAligned(
                            texture2D,
                            protectedMipLevelCount,
                            BlockSizeOf(texture2D.format)));
                    return AtlasUseRefusal.SourceNotAligned;
                }

                var scaleShift = ScaleShiftOf(
                    main.width, main.height, texture2D.width, texture2D.height);
                if (scaleShift < 0 && image?.AlternateGrid(captureOrder, route.Property) != true)
                {
                    detail = AtlasRefusalDetail.RouteTexture(
                        route.Property,
                        AtlasRefusalDetail.CompanionSize(
                            texture2D, main.width, main.height));
                    return AtlasUseRefusal.CompanionSizeMismatch;
                }

                companions.Add(new CapturedAtlasCompanion(
                    route.Property,
                    texture2D.GetInstanceID(),
                    texture2D.graphicsFormat,
                    texture2D.width,
                    texture2D.height,
                    texture2D.mipmapCount,
                    facts,
                    scaleShift));
            }

            if (outlineRow && memberSamplerUsed)
            {
                var outline = material.GetTexture(OutlineTextureProperty);
                if (outline == null ||
                    !UnityTextureEvidence.TryGetAtlasSampler(
                        outline, out var outlineFacts) ||
                    !outlineFacts.Equals(mainSampler))
                {
                    detail = AtlasRefusalDetail.RouteTexture(
                        OutlineTextureProperty,
                        AtlasRefusalDetail.OutlineSampler(outline, main));
                    return AtlasUseRefusal.RouteSamplerMismatch;
                }
            }

            return AtlasUseRefusal.None;
        }

        /// <summary>
        /// The shift k with <c>mainWidth == width &lt;&lt; k</c> and
        /// <c>mainHeight == height &lt;&lt; k</c>, or -1 when no such k
        /// exists. A companion larger than the main texture has none.
        /// </summary>
        private static int ScaleShiftOf(
            int mainWidth,
            int mainHeight,
            int width,
            int height)
        {
            for (var shift = 0;
                (width << shift) <= mainWidth && shift < 31;
                shift++)
            {
                if ((width << shift) == mainWidth &&
                    (height << shift) == mainHeight)
                {
                    return shift;
                }
            }

            return -1;
        }


        // --- renderer and mesh facts -------------------------------------

        /// <summary>
        /// The UV bounding rectangle of one submesh on UV0. The unit
        /// square check is written as the negated closed range, so a
        /// NaN coordinate refuses instead of comparing unequal.
        /// </summary>
        private static bool TryCaptureUvRect(
            Mesh mesh,
            int submeshIndex,
            List<Vector2> channel,
            out AtlasUvRect uvRect,
            out int offendingVertex)
        {
            uvRect = default;
            offendingVertex = -1;
            var triangles = mesh.GetTriangles(submeshIndex);

            double minU = 1, minV = 1, maxU = 0, maxV = 0;
            foreach (var vertexIndex in triangles)
            {
                var coordinate = channel[vertexIndex];
                var u = coordinate.x;
                var v = coordinate.y;
                if (!(u >= 0 && u <= 1) || !(v >= 0 && v <= 1))
                {
                    offendingVertex = vertexIndex;
                    return false;
                }

                minU = Math.Min(minU, u);
                minV = Math.Min(minV, v);
                maxU = Math.Max(maxU, u);
                maxV = Math.Max(maxV, v);
            }

            uvRect = new AtlasUvRect(minU, minV, maxU, maxV);
            return true;
        }

        private static bool SourceIsBlockAligned(
            Texture2D texture,
            int protectedMipLevelCount)
        {
            var shift = protectedMipLevelCount - 1;
            var block = BlockSizeOf(texture.format);
            return (texture.width >> shift) % block == 0 &&
                   (texture.height >> shift) % block == 0;
        }

        /// <summary>
        /// Null when the texture is the main asset of a file a texture
        /// importer owns. Otherwise the sentence that names the
        /// problem. A native asset, a sub-asset, or a texture inside a
        /// model or scene file has a path, but no importer reproduces
        /// it, so the runtime acquisition cannot clone it. The rule is
        /// per use. Design section 4 condition 6.
        /// </summary>
        internal static string SourceAssetProblem(Texture2D texture)
        {
            var path = AssetDatabase.GetAssetPath(texture);
            if (string.IsNullOrEmpty(path))
            {
                return AtlasRefusalDetail.SourceOnlyInMemory(texture);
            }

            if (!(AssetImporter.GetAtPath(path) is TextureImporter))
            {
                return AtlasRefusalDetail.SourceWithoutImporter(path);
            }

            return ReferenceEquals(
                AssetDatabase.LoadMainAssetAtPath(path), texture)
                ? null
                : AtlasRefusalDetail.SourceNotMainAsset(texture, path);
        }

        private static int BlockSizeOf(TextureFormat format)
        {
            switch (format)
            {
                case TextureFormat.DXT1:
                case TextureFormat.DXT5:
                case TextureFormat.BC4:
                case TextureFormat.BC5:
                case TextureFormat.BC7:
                    return 4;
                default:
                    return 1;
            }
        }

        // --- animation facts ----------------------------------------------

        /// <summary>
        /// The first animated property that names the member or a
        /// condition property, or null when no animation drives one.
        /// </summary>
        private static string AnimatedRouteProperty(
            RendererAnimationFacts animation,
            string memberProperty,
            IReadOnlyCollection<string> conditionProperties)
        {
            foreach (var stripped in animation.AnimatedFloatProperties)
            {
                if (stripped.StartsWith(
                        memberProperty, StringComparison.Ordinal))
                {
                    return stripped;
                }

                foreach (var condition in conditionProperties)
                {
                    if (stripped.StartsWith(
                            condition, StringComparison.Ordinal))
                    {
                        return stripped;
                    }
                }
            }

            return null;
        }

        // --- material facts ------------------------------------------------

        private static LockedMaterialIdentity.Serialization
            SerializationOf(Material material)
        {
            var hasOptimizerEnabled = material.HasProperty(
                LockedMaterialIdentity.OptimizerEnabledPropertyName);
            return new LockedMaterialIdentity.Serialization(
                material.shader == null ? null : material.shader.name,
                hasOptimizerEnabled,
                hasOptimizerEnabled
                    ? material.GetFloat(
                        LockedMaterialIdentity.OptimizerEnabledPropertyName)
                    : 0f,
                TagOrNull(
                    material, LockedMaterialIdentity.OriginalShaderTagName),
                TagOrNull(
                    material,
                    LockedMaterialIdentity.OriginalShaderGuidTagName));
        }

        private static string TagOrNull(
            Material material,
            string tagName)
        {
            var value = material.GetTag(tagName, true, null);
            return string.IsNullOrEmpty(value) ? null : value;
        }

        internal static bool SupportsParameters(Material material)
        {
            PreRoute(material, new Dictionary<Shader, HashSet<string>>(), out _, out _, out _, out var refusal, out _, identicalBindings: true);
            return refusal == AtlasUseRefusal.None;
        }

        private static void PreRoute(Material material, Dictionary<Shader, HashSet<string>> declaredKeywords,
            out string shaderRowName, out AtlasRouteTable table, out AtlasMeshChannelReads meshChannelReads,
            out AtlasUseRefusal refusal, out string detail, bool identicalBindings = false)
        {
            shaderRowName = null;
            table = null;
            meshChannelReads = null;
            detail = string.Empty;
            refusal = AtlasUseRefusal.None;
            if (LockedMaterialIdentity.Classify(
                    SerializationOf(material)).IsLocked)
            {
                refusal = AtlasUseRefusal.LockedShader;
                detail = AtlasRefusalDetail.Shader(material.shader);
                return;
            }

            var rowRefusal =
                AttestRow(material, out shaderRowName, out table);
            if (rowRefusal != AtlasUseRefusal.None)
            {
                refusal = rowRefusal;
                detail = AtlasRefusalDetail.Shader(material.shader);
                return;
            }

            var disallowedKeywords = DisallowedKeywords(
                material, table, DeclaredKeywordsOf(
                    material.shader, declaredKeywords));
            // The second Poiyomi normal uses its own UVs. It cannot ride the main
            // atlas transform. A table-only program changes neither UV.xy nor the
            // binding, and the route still checks the exact controller/keyword pair.
            if (identicalBindings && disallowedKeywords.Contains("POI_BUMP2NDMAP") &&
                PoiyomiNative.Surface(material) && material.GetFloat("_UseBump2ndMap") == 1 &&
                material.GetTexture("_Bump2ndMap") != null)
                disallowedKeywords.Remove("POI_BUMP2NDMAP");
            if (disallowedKeywords.Count > 0)
            {
                refusal = AtlasUseRefusal.KeywordNotAllowed;
                detail = AtlasRefusalDetail.KeywordNotAllowed(
                    disallowedKeywords);
                return;
            }

            var unsetSet = FirstUnsetKeywordSet(material, table);
            if (unsetSet != null)
            {
                refusal = AtlasUseRefusal.KeywordSetUnset;
                detail = AtlasRefusalDetail.KeywordSetUnset(unsetSet);
                return;
            }

            meshChannelReads = new AtlasMeshChannelReads();
            var unheldValue = table.UnheldRequiredValue(
                material, meshChannelReads);
            if (unheldValue != null)
            {
                refusal = AtlasUseRefusal.RequiredValueNotHeld;
                detail = unheldValue;
                return;
            }
        }

        /// <summary>
        /// The shader row gate. It returns the route table of the one
        /// exactly attested row that the material shader matches. An
        /// attested row without a route table for its generation (a
        /// Poiyomi 10.0 row before its review, or a lilToon Multi
        /// container in 0.2.0) refuses with its own name. Every other
        /// shader refuses as unattested. Version consent never extends a
        /// row here. An attested row is an asset, so an in-memory shader
        /// that borrows a row name refuses as unattested before any
        /// source gather. The gather would look up the package of an
        /// empty asset path, which throws.
        /// </summary>
        internal static AtlasUseRefusal AttestRow(
            Material material,
            out string shaderRowName,
            out AtlasRouteTable table)
        {
            table = null;
            if (PoiyomiSourceAttestation.TryAttestMaterial(material, out var row))
            {
                table = PoiyomiAtlasTables.ForRow(row);
                if (table == null)
                {
                    shaderRowName = null;
                    return AtlasUseRefusal.NoRouteTable;
                }

                shaderRowName = row.ShaderName;
                return AtlasUseRefusal.None;
            }

            shaderRowName = null;

            var shader = material.shader;
            if (shader == null ||
                string.IsNullOrEmpty(AssetDatabase.GetAssetPath(shader)))
            {
                return AtlasUseRefusal.UnattestedShader;
            }

            if (LilToonMultiResolution.IsMultiContainerShaderName(shader.name))
            {
                return LilToonMultiAttests(material)
                    ? AtlasUseRefusal.NoRouteTable
                    : AtlasUseRefusal.UnattestedShader;
            }

            if (LilToonSourceAttestation.TryGatherSourceEvidenceForShaderName(
                    shader, LilToonIdentityEvidence(material),
                    out var lilToon, out _) &&
                LilToonSourceAttestation.TryVerifyExactRowIdentity(lilToon))
            {
                shaderRowName = shader.name;
                table = LilToonAtlasTables.ForVersion(lilToon.PackageVersion);
                return AtlasUseRefusal.None;
            }

            return AtlasUseRefusal.UnattestedShader;
        }

        /// <summary>
        /// The lilToon identity gather reads the shader name and the
        /// material shader-format stamp. No other material fact enters
        /// the identity conjunction.
        /// </summary>
        private static readonly MaterialEvidenceRequest
            LilToonIdentityRequest = new MaterialEvidenceRequest(
                true,
                false,
                Array.Empty<string>(),
                new[] { LilToonSourceAttestation.ShaderFormatVersionProperty },
                Array.Empty<string>(),
                Array.Empty<string>(),
                Array.Empty<TexturePropertyEvidenceRequest>());

        private static CapturedMaterialEvidence LilToonIdentityEvidence(
            Material material)
        {
            return UnityMaterialEvidenceCapture.Capture(new[]
            {
                new MaterialEvidenceCaptureInput(
                    material, LilToonIdentityRequest),
            })[0];
        }

        private static bool LilToonMultiAttests(Material material)
        {
            return LilToonSourceAttestation.TryResolveMultiContainer(
                       material.shader,
                       LilToonIdentityEvidence(material),
                       out var source,
                       out var profile,
                       out _) &&
                   LilToonSourceAttestation.TryVerifyMultiContainer(
                       source, profile, out _);
        }

        /// <summary>
        /// Every enabled keyword the shader declares that the route
        /// does not allow, sorted ordinal. An empty list admits.
        /// </summary>
        private static List<string> DisallowedKeywords(
            Material material,
            AtlasRouteTable table,
            HashSet<string> declaredKeywords)
        {
            // Only a keyword the shader declares can change what the
            // shader samples. A keyword on the material that the shader
            // does not declare has no effect, so the capture ignores it.
            var disallowed = new List<string>();
            foreach (var keyword in material.enabledKeywords)
            {
                if (!declaredKeywords.Contains(keyword.name))
                {
                    continue;
                }

                var allowed = false;
                foreach (var entry in table.AllowedKeywords)
                {
                    if (string.Equals(
                            entry, keyword.name, StringComparison.Ordinal))
                    {
                        allowed = true;
                        break;
                    }
                }

                if (!allowed)
                {
                    disallowed.Add(keyword.name);
                }
            }

            disallowed.Sort(StringComparer.Ordinal);
            return disallowed;
        }

        /// <summary>
        /// The first keyword of the first placeholder free set of the
        /// row that the material leaves empty, or null when every set
        /// holds a keyword. Unity draws the first keyword of an empty
        /// set, while every route gate and dead family reads the set
        /// as off. So the use refuses whatever its fallback tag says.
        /// </summary>
        private static string FirstUnsetKeywordSet(
            Material material,
            AtlasRouteTable table)
        {
            foreach (var set in table.PlaceholderFreeKeywordSets)
            {
                var anyEnabled = false;
                foreach (var keyword in set)
                {
                    if (material.IsKeywordEnabled(keyword))
                    {
                        anyEnabled = true;
                        break;
                    }
                }

                if (!anyEnabled)
                {
                    return set[0];
                }
            }

            return null;
        }

        private static HashSet<string> DeclaredKeywordsOf(
            Shader shader,
            Dictionary<Shader, HashSet<string>> memo)
        {
            if (memo.TryGetValue(shader, out var declared))
            {
                return declared;
            }

            var names = shader.keywordSpace.keywordNames;
            declared = new HashSet<string>(names, StringComparer.Ordinal);
            memo[shader] = declared;
            return declared;
        }

        /// <summary>
        /// The texture facts of one material under its route table.
        /// </summary>
        private sealed class AtlasRouteResolution
        {
            /// <summary>
            /// Every assigned texture the route does not list, in
            /// shader property order.
            /// </summary>
            internal readonly List<(string Property, Texture Texture)>
                Unlisted = new List<(string Property, Texture Texture)>();

            /// <summary>
            /// The texture properties the material key records as
            /// <c>member</c>: the member, the member copies, the dead
            /// textures, the inert routes that no fallback shader
            /// reads, and the assigned UV0 routes.
            /// </summary>
            internal readonly HashSet<string> KeySkipped =
                new HashSet<string>(StringComparer.Ordinal);

            /// <summary>
            /// The per-material condition properties: the property, the
            /// transforms, and the conditions of each assigned route.
            /// </summary>
            internal readonly List<string> ConditionProperties =
                new List<string>();

            /// <summary>
            /// The assigned UV0 routes in shader property order.
            /// </summary>
            internal readonly List<(AtlasCompanionRoute Route, Texture Texture)>
                PendingUv0 =
                    new List<(AtlasCompanionRoute Route, Texture Texture)>();

            /// <summary>
            /// The properties the page material sets to the main page.
            /// </summary>
            internal readonly List<string> AliasProperties =
                new List<string>();
        }

        /// <summary>
        /// Sorts every texture property of the shader by its route.
        /// The enumeration walks the shader properties, so a texture
        /// that reachable code samples can never be missed. A dead
        /// texture that is not the member, a member copy, neutral, or
        /// a companion route leaves the key instead of refusing the
        /// slot, because no shader code samples it. Any other assigned
        /// texture without a route is unlisted. A companion route asks
        /// the material how it uses the texture. An inert texture
        /// leaves the key, unless a VRChat fallback shader can read
        /// the texture under its Standard name. An assigned texture on
        /// another coordinate stays keyed, and a route that names a
        /// coordinate selector records its read of the mesh channel
        /// UV1, UV2, or UV3. A UV0 texture leaves
        /// the key and waits for the companion checks. A null texture
        /// on a UV0 route stays in the key, so a material without the
        /// texture never joins a group whose page material binds one.
        /// </summary>
        private static AtlasRouteResolution ResolveRouteTextures(
            Material material,
            AtlasRouteTable table,
            bool outlineRow,
            ISet<string> deadProperties,
            List<string> unassignedRoutes,
            Func<string, bool> switchIsDynamic,
            AtlasMeshChannelReads meshChannelReads, SurfaceChanges? surface, bool images)
        {
            var resolution = new AtlasRouteResolution();
            var shader = material.shader;
            var count = ShaderUtil.GetPropertyCount(shader);
            for (var index = 0; index < count; index++)
            {
                if (ShaderUtil.GetPropertyType(shader, index) !=
                    UnityEditor.ShaderUtil.ShaderPropertyType.TexEnv)
                {
                    continue;
                }

                var name = ShaderUtil.GetPropertyName(shader, index);
                var texture = material.GetTexture(name);
                if (string.Equals(
                        name, table.MemberProperty, StringComparison.Ordinal))
                {
                    resolution.KeySkipped.Add(name);
                    continue;
                }

                if (Lists(table.MemberCopyProperties, name))
                {
                    resolution.KeySkipped.Add(name);
                    resolution.AliasProperties.Add(name);
                    continue;
                }

                if (Lists(table.NeutralProperties, name))
                {
                    continue;
                }

                if (surface.HasValue && SurfaceRecipe.Routed(surface.Value, name))
                {
                    resolution.ConditionProperties.Add(name);
                    continue;
                }

                var route = RouteOf(table, name);
                if (surface.HasValue && texture != null && route == null)
                    route = SurfaceInputs.Companion(material, name);
                if (images && route == null && name == "_EmissionBlendMask") route = SurfaceInputs.EmissionMask(material);
                if (route == null)
                {
                    if (texture != null)
                    {
                        if (deadProperties.Contains(name))
                        {
                            resolution.KeySkipped.Add(name);
                        }
                        else
                        {
                            resolution.Unlisted.Add((name, texture));
                        }
                    }
                    else if (unassignedRoutes != null && !deadProperties.Contains(name))
                    {
                        // An unlisted texture is no safer when only the block
                        // supplies it (P10-AT-024, 2026-12-19 final proof review).
                        unassignedRoutes.Add(name);
                    }

                    continue;
                }

                var use = route.UseOf(material, outlineRow);
                if (texture != null)
                {
                    resolution.ConditionProperties.Add(route.Property);
                    foreach (var transform in route.TransformProperties)
                    {
                        resolution.ConditionProperties.Add(transform.Property);
                    }

                    resolution.ConditionProperties.AddRange(
                        route.ConditionProperties);
                }
                else if (unassignedRoutes != null &&
                         (use != AtlasRouteUse.Inert ||
                          route.CanActivate(material, outlineRow, switchIsDynamic)))
                {
                    // A block can supply the only texture. Check its name
                    // without making its transforms animation conditions
                    // or creating a page for an empty material slot.
                    unassignedRoutes.Add(name);
                }

                switch (use)
                {
                    case AtlasRouteUse.Inert:
                        // A fallback shader reads the texture under
                        // its Standard name even behind an off switch,
                        // so the texture stays keyed and still splits
                        // groups.
                        if (!MaterialKeyWalker.FallbackPropertyNames.Contains(name))
                        {
                            resolution.KeySkipped.Add(name);
                        }

                        break;
                    case AtlasRouteUse.OtherCoordinates:
                        // An empty slot binds a uniform default
                        // texture, so the sample coordinate does not
                        // matter. A table rule records a coordinate
                        // read that runs without a texture, such as
                        // the lilToon Main2nd decal mask.
                        if (texture != null)
                        {
                            route.RecordBoundReads(material, meshChannelReads);
                        }

                        break;
                    case AtlasRouteUse.Uv0:
                        if (texture != null)
                        {
                            resolution.KeySkipped.Add(name);
                            resolution.PendingUv0.Add((route, texture));
                        }

                        break;
                    default:
                        throw new InvalidOperationException(
                            "The companion route '" + name +
                            "' returned an unknown use.");
                }
            }

            return resolution;
        }

        /// <summary>
        /// The first recorded read whose mesh channel the mesh lacks.
        /// Unity feeds UV0 to a shader input whose mesh channel is
        /// missing, and the atlas rewrites UV0, so such a read would
        /// follow the page coordinates.
        /// </summary>
        private static bool TryFindMissingChannelRead(
            Mesh mesh,
            AtlasMeshChannelReads meshChannelReads,
            out (string SelectorProperty, float Value, int Channel) missingRead)
        {
            foreach (var read in meshChannelReads.Reads)
            {
                if (!mesh.HasVertexAttribute(TexCoordOf(read.Channel)))
                {
                    missingRead = read;
                    return true;
                }
            }

            missingRead = default;
            return false;
        }

        private static UnityEngine.Rendering.VertexAttribute TexCoordOf(
            int channel)
        {
            switch (channel)
            {
                case 1:
                    return UnityEngine.Rendering.VertexAttribute.TexCoord1;
                case 2:
                    return UnityEngine.Rendering.VertexAttribute.TexCoord2;
                case 3:
                    return UnityEngine.Rendering.VertexAttribute.TexCoord3;
                case 4:
                    return UnityEngine.Rendering.VertexAttribute.TexCoord4;
                case 5:
                    return UnityEngine.Rendering.VertexAttribute.TexCoord5;
                case 6:
                    return UnityEngine.Rendering.VertexAttribute.TexCoord6;
                case 7:
                    return UnityEngine.Rendering.VertexAttribute.TexCoord7;
                default:
                    throw new InvalidOperationException(
                        "The mesh channel UV" + channel +
                        " is not a channel that a selector reads.");
            }
        }

        private static bool Lists(
            IReadOnlyCollection<string> entries,
            string name)
        {
            foreach (var entry in entries)
            {
                if (string.Equals(entry, name, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        internal static AtlasCompanionRoute RouteOf(
            AtlasRouteTable table,
            string name)
        {
            foreach (var route in table.CompanionRoutes)
            {
                if (string.Equals(
                        route.Property, name, StringComparison.Ordinal))
                {
                    return route;
                }
            }

            return null;
        }

        /// <summary>
        /// The property block gate. The renderer-wide block is read
        /// first, because its entries apply to every slot. The per-slot
        /// block is read second, and Unity keeps the two stores apart,
        /// so a slot block refuses only its own slot. The result is the
        /// first route property a block sets, or null.
        /// </summary>
        private static string PropertyBlockRouteProperty(
            Renderer renderer,
            int slotIndex,
            string memberProperty,
            IReadOnlyCollection<string> conditionProperties,
            IReadOnlyCollection<string> unassignedRoutes,
            out bool rendererWide)
        {
            var block = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(block);
            var property = BlockRouteProperty(
                block, memberProperty, conditionProperties, unassignedRoutes);
            if (property != null)
            {
                rendererWide = true;
                return property;
            }

            rendererWide = false;
            renderer.GetPropertyBlock(block, slotIndex);
            return BlockRouteProperty(
                block, memberProperty, conditionProperties, unassignedRoutes);
        }

        private static string BlockRouteProperty(
            MaterialPropertyBlock block,
            string memberProperty,
            IReadOnlyCollection<string> conditionProperties,
            IReadOnlyCollection<string> unassignedRoutes)
        {
            if (BlockNamesRoute(block, memberProperty))
            {
                return memberProperty;
            }

            foreach (var condition in conditionProperties)
            {
                if (BlockNamesRoute(block, condition))
                {
                    return condition;
                }
            }

            foreach (var property in unassignedRoutes)
            {
                if (block.HasTexture(property))
                {
                    return property;
                }
            }

            return null;
        }

        private static bool BlockNamesRoute(
            MaterialPropertyBlock block,
            string propertyName)
        {
            return block.HasTexture(propertyName) ||
                   block.HasVector(propertyName) ||
                   block.HasFloat(propertyName) || block.HasInteger(propertyName);
        }

        /// <summary>
        /// Whether a family switch may hold any value at runtime. The
        /// rule reads the same facts as the refusal gates: an animated
        /// material binding with the shared prefix rule, and the two
        /// renderer property blocks with the shared block lookup.
        /// </summary>
        internal static Func<string, bool> SwitchIsDynamicOf(
            Renderer renderer,
            int slotIndex,
            IReadOnlyList<string> animatedPropertyNames)
        {
            // The blocks are read on the first query only, so a row
            // whose families are all on never pays for them.
            MaterialPropertyBlock rendererWide = null;
            MaterialPropertyBlock slotBlock = null;
            var factsRead = false;
            return switchProperty =>
            {
                if (!factsRead)
                {
                    rendererWide = new MaterialPropertyBlock();
                    renderer.GetPropertyBlock(rendererWide);
                    slotBlock = new MaterialPropertyBlock();
                    renderer.GetPropertyBlock(slotBlock, slotIndex);
                    factsRead = true;
                }

                foreach (var animated in animatedPropertyNames)
                {
                    if (animated.StartsWith(
                            switchProperty,
                            StringComparison.Ordinal))
                    {
                        return true;
                    }
                }

                return BlockNamesRoute(rendererWide, switchProperty) ||
                       BlockNamesRoute(slotBlock, switchProperty);
            };
        }
        /// <summary>
        /// Whether the material carries a VRCFallback tag that names
        /// the toon standard shader. VRChat swaps the shader then, so
        /// the fallback shader reads values that the row never reads.
        /// </summary>
        internal static bool IsToonStandardFallback(Material material)
        {
            return material
                .GetTag("VRCFallback", false, string.Empty)
                .StartsWith(
                    "toonstandard",
                    StringComparison.OrdinalIgnoreCase);
        }

        // --- the material key ----------------------------------------------

        /// <summary>
        /// The material key of one use. The key is a deterministic
        /// string from one <see cref="SerializedObject"/> walk of
        /// the material, one token for the effective render queue,
        /// and the saved properties keyed by name. The walk skips
        /// the asset name, because two uses of the same state under
        /// different names must share a page. It skips the custom
        /// render queue and the invalid keywords, because the queue
        /// token holds the effective queue and a keyword the shader
        /// does not declare cannot change rendering. A toon standard
        /// fallback tag makes VRChat copy same-named keywords, so the
        /// walk keeps the invalid keywords there. It records each
        /// skipped texture reference as <c>member</c>: the member and
        /// every UV0 companion move into pages that serve every
        /// source of the group, and an inert or member copy texture
        /// is never sampled. When a live value model covers the row,
        /// the walk also drops each dead family value, each stale
        /// saved name that no shader declares, and each fallback
        /// texture entry with no texture. Every float enters as its
        /// exact bits and every other object reference as its
        /// instance id, so near-equal states stay distinct. The key
        /// is build-local. No consumer stores it.
        /// </summary>
        private static string MaterialKeyOf(
            Material material,
            ISet<string> skippedTextureProperties,
            ISet<string> deadProperties,
            AtlasLiveValueModel liveValues,
            bool skipStaleSavedNames,
            bool keepInvalidKeywords, SurfaceChanges surface, ParameterProjection projection)
        {
            return new MaterialKeyWalker(
                    skippedTextureProperties,
                projection == null ? deadProperties : NoDeadProperties,
                    liveValues,
                projection == null && skipStaleSavedNames,
                projection != null || keepInvalidKeywords, surface: surface, parameters: projection)
                .Walk(material);
        }

        /// <summary>
        /// The dead set for every row without a reviewed model, so
        /// every saved entry still counts in the key.
        /// </summary>
        private static readonly ISet<string> NoDeadProperties =
            new HashSet<string>();
    }
}
