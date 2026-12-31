using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Alrauna.Amuse.Editor.Core;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.Semantics.LilToon;
using Alrauna.Amuse.Editor.Semantics.Poiyomi;
using nadena.dev.ndmf.animator;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Alrauna.Amuse.Editor.Host
{
    /// <summary>
    /// Captures one merge use per renderer slot of the avatar, or the
    /// first refusal that stops that use. A use is one material slot of
    /// one renderer. The caller passes the committed animation graph it
    /// enumerated after the animator scope closed. Spec sections 6.2 to
    /// 6.4.
    /// <para>
    /// The check order per slot is part of the contract. The first
    /// refusal wins: the animation graph, a renderer path that another
    /// renderer of the avatar shares, the renderer kind, the mesh
    /// presence, index range, topology, renderer shape animation, an animation
    /// binding on the renderer that the capture does not recognize, a
    /// particle system that emits from the renderer, a slot that shares
    /// the last submesh, the slot material, and then the shader row. The
    /// renderer-wide refusals come before the slot facts, so they refuse
    /// every use of the renderer. A shared path refuses because a curve
    /// binds by path to the first matching transform, so the write's
    /// slot remap could reach the other renderer.
    /// </para>
    /// <para>
    /// A material swap does not refuse. The use records
    /// <see cref="CapturedMergeUse.Swapped"/>, every key of its swap
    /// curves, and the evidence of each swap target the merge model
    /// admits, captured as if the target sat in the slot. A slot that
    /// swaps to a material the model does not admit, or to none, counts
    /// as unadmitted. The analysis decides.
    /// </para>
    /// </summary>
    internal static class MergeUseCapture
    {
        /// <summary>
        /// The last queue Unity draws front to back. A higher queue
        /// sorts back to front, so its uses blend.
        /// </summary>
        private const int LastOpaqueQueue = 2500;

        private const string MaterialPrefix = "material.";
        private const string BlendShapePrefix = "blendShape.";
        private const string EnabledPropertyName = "m_Enabled";
        private const string MeshPropertyName = "m_Mesh";
        private const string SlotCountPropertyName = "m_Materials.Array.size";
        private const string FallbackTagName = "VRCFallback";
        private const string InvalidKeywordsPath = "m_InvalidKeywords";

        private static readonly ShaderTagId LightModeTag =
            new ShaderTagId("LightMode");

        /// <summary>
        /// The color blend factor pairs of every drawing pass group.
        /// A row reads a pair when its render state lists the pair.
        /// The forward add groups add light on top of a drawn pixel,
        /// so they never make a use blend.
        /// </summary>
        private static readonly (string Source, string Destination)[]
            ColorBlendPairs =
            {
                ("_SrcBlend", "_DstBlend"),
                ("_OutlineSrcBlend", "_OutlineDstBlend"),
                ("_PreSrcBlend", "_PreDstBlend"),
            };

        /// <summary>The depth write switch of every drawing pass group.</summary>
        private static readonly string[] DepthWriteProperties =
        {
            "_ZWrite",
            "_OutlineZWrite",
            "_PreZWrite",
        };

        /// <summary>
        /// The suffixes of the uniforms Unity derives from a texture
        /// property. A property block can set each of them.
        /// </summary>
        private static readonly string[] TextureUniformSuffixes =
        {
            "_ST",
            "_TexelSize",
            "_HDR",
        };

        private static readonly ISet<string> NoSkippedTextures =
            new HashSet<string>();

        private static readonly ISet<string> NoDeadProperties =
            new HashSet<string>();

        private static HashSet<string> rendererTypeNames;

        internal static IReadOnlyList<MergeUseOutcome> Capture(
            GameObject avatarRoot,
            CommittedControllerGraphResult graph,
            IPlatformAnimatorBindings bindings, Dictionary<int, string> nativeOnly = null,
            GeneratedPageBindings generatedPages = null, ISet<int> outlineOrders = null,
            MaterialPolicies? standardPolicies = null, List<LiveClipObservation> observed = null)
        {
            if (avatarRoot == null)
            {
                throw new ArgumentNullException(nameof(avatarRoot));
            }

            // A null binding capability names the same fact as a refused
            // graph: the capture cannot observe animation, so every use
            // refuses. A null avatar root is a caller defect and throws.
            if (standardPolicies.HasValue) StandardSourceAttestation.ClearMemo();
            generatedPages?.Validate();
            var graphReady =
                bindings != null &&
                graph != null &&
                graph.Refusal == AvatarAnimationRefusal.None;
            var observations =
                graphReady
                    ? observed ?? RendererAnimationFacts.ObserveGraph(graph, bindings)
                    : null;
            var particleTargets = ParticleShapeTargetsOf(avatarRoot);
            var clips = graphReady ? ClipsOf(graph) : null;

            var outcomes = new List<MergeUseOutcome>();
            var renderers = avatarRoot.GetComponentsInChildren<Renderer>(true);
            var paths = new string[renderers.Length];
            var pathCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var index = 0; index < renderers.Length; index++)
            {
                paths[index] = AnimationUtility.CalculateTransformPath(
                    renderers[index].transform, avatarRoot.transform);
                pathCounts.TryGetValue(paths[index], out var count);
                pathCounts[paths[index]] = count + 1;
            }

            var captureOrder = 0;
            for (var rendererIndex = 0;
                rendererIndex < renderers.Length;
                rendererIndex++)
            {
                var renderer = renderers[rendererIndex];
                var slots = renderer.sharedMaterials;
                var path = paths[rendererIndex];
                var nestedController = graphReady &&
                    RendererAnimationFacts.HasNestedController(renderer.transform, avatarRoot.transform);
                string textureWriter = null;
                var animation = graphReady && !nestedController
                    ? RendererAnimationFacts.Of(avatarRoot, renderer, observations) : null;
                var facts = graphReady && !nestedController
                    ? new RendererFacts(
                        renderer,
                        rendererIndex,
                        path,
                        slots,
                        UnityRendererGeometryExtractor.SharedMeshOf(renderer),
                        animation,
                        UnrecognizedBindingOf(path, observations, nativeOnly == null ? null : animation,
                            slots, out textureWriter),
                        particleTargets.TryGetValue(
                            renderer, out var particleSystem)
                            ? particleSystem
                            : null,
                        clips)
                    : null;
                for (var slotIndex = 0; slotIndex < slots.Length; slotIndex++)
                {
                    CapturedMergeUse use = null;
                    bool outline = false;
                    MergeUseRefusal refusal;
                    string detail;
                    if (!graphReady)
                    {
                        refusal = MergeUseRefusal.AnimationGraphUnavailable;
                        detail = string.Empty;
                    }
                    else if (pathCounts[path] > 1)
                    {
                        // A curve binds by path to the first matching
                        // transform, so a slot remap on this path could
                        // reach the other renderer.
                        refusal = MergeUseRefusal.RendererPathShared;
                        detail = "Another renderer of the avatar has the" +
                                 " path '" + path + "'.";
                    }
                    else if (nestedController)
                    {
                        refusal = MergeUseRefusal.UnrecognizedRendererBinding;
                        detail = "A nested Animator can write to '" + path +
                                 "' using controller-relative paths.";
                    }
                    else
                    {
                        refusal = CaptureSlot(
                            facts,
                            slots,
                            slotIndex,
                            captureOrder, generatedPages, outlineOrders?.Contains(captureOrder) == true,
                            standardPolicies.HasValue && standardPolicies.Value[captureOrder].Quality > 0 &&
                            standardPolicies.Value[captureOrder].Allows(Exclusion.Merge),
                            out use, out outline,
                            out detail);
                    }

                    if (textureWriter != null && use != null) nativeOnly.Add(captureOrder, textureWriter);
                    outcomes.Add(new MergeUseOutcome(
                        renderer,
                        slotIndex,
                        use,
                        refusal,
                        slots[slotIndex],
                        detail, outline));
                    captureOrder++;
                }
            }

            generatedPages?.ValidateCapture(outcomes);
            return outcomes;
        }

        /// <summary>The distinct clips of the committed graph, in walk order.</summary>
        private static List<AnimationClip> ClipsOf(CommittedControllerGraphResult graph)
        {
            var clips = new List<AnimationClip>();
            var seen = new HashSet<AnimationClip>();
            foreach (var layer in graph.AvatarLayers)
            {
                foreach (var clip in layer.Clips)
                {
                    if (clip != null && seen.Add(clip))
                    {
                        clips.Add(clip);
                    }
                }
            }

            return clips;
        }

        private readonly struct Row
        {
            internal readonly string Name;
            internal readonly IReadOnlyCollection<string> RenderState;
            internal readonly bool Strict;
            internal readonly bool DrawsOneColorPass;

            internal Row(string name, IReadOnlyCollection<string> renderState,
                bool strict, bool drawsOneColorPass)
            {
                Name = name;
                RenderState = renderState;
                Strict = strict;
                DrawsOneColorPass = drawsOneColorPass;
            }

            internal string LiveKeyOf(Material material, Renderer renderer, int slot,
                IReadOnlyList<string> animated, string scalar = null, float value = 0, NativeResponse response = default,
                string clearedTexture = null)
            {
                if (Strict) return new MaterialKeyWalker(NoSkippedTextures, NoDeadProperties, null,
                    false, true, scalar, value, response, clearedTexture).Walk(material);

                // Only attested lilToon rows without a Toon Standard fallback
                // may disregard values that no pass or fallback can read.
                var model = LilToonAtlasTables.ReviewedMainColor.LiveValues;
                var dynamicSwitch = AtlasUseCapture.SwitchIsDynamicOf(renderer, slot, animated);
                var dead = model.DeadProperties(material, Name, dynamicSwitch);
                // These two reviewed families are disabled by a single
                // zero-valued switch. Project its dead inputs too, without
                // cloning or editing the artist's material during preview.
                if (value == 0 && (scalar == "_UseMain2ndTex" || scalar == "_UseBacklight") && !dynamicSwitch(scalar))
                {
                    var family = model.Families.Single(f => f.Switches.Count == 1 && f.Switches[0] == scalar);
                    dead.UnionWith(family.Properties);
                    dead.ExceptWith(MaterialKeyWalker.FallbackPropertyNames);
                }
                return new MaterialKeyWalker(NoSkippedTextures, dead, model,
                    skipStaleSavedNames: true, keepInvalidKeywords: false, scalar, value, response, clearedTexture).Walk(material);
            }
        }

        internal static string ProjectedKey(MergeUseOutcome slot, string scalar, float value, NativeResponse response,
            string clearedTexture = null)
        {
            if (scalar == null && response.Property == null) return slot.Use.LiveValueKey;
            var animated = slot.Use.AnimatedPropertyNames;
            var row = RowOf(slot.Material, animated, slot.Use.PropertyBlockNames);
            return row.LiveKeyOf(slot.Material, slot.Renderer, slot.SlotIndex, animated, scalar, value, response, clearedTexture);
        }

        // Material-only gate. Renderer uses must also pass animation and block checks.
        internal static bool IsStockMaterial(Material material) =>
            RowOf(material, Array.Empty<string>(), Array.Empty<string>()).Name != null;

        private static Row RowOf(Material material, IReadOnlyList<string> animated,
            IReadOnlyList<string> blockNames) => RowOf(material, animated, blockNames, out _);

        private static Row RowOf(Material material, IReadOnlyList<string> animated,
            IReadOnlyList<string> blockNames, out string detail, bool outline = false, bool standard = false)
        {
            detail = null;
            if (material == null || material.shader == null) return default;
            if (standard && material.shader.name == "Standard")
            {
                if (!StandardSourceAttestation.TryAttest(material.shader)) return default;
                detail = StandardStockMerge.Refusal(material);
                return detail == null ? new Row("Standard", StandardStockMerge.RenderState, strict: true, drawsOneColorPass: false) : default;
            }
            if (LilToonMergeModel.AdmitsRow(material,
                    UnityMaterialEvidenceCapture.CaptureWithoutPredicate, out var name))
            {
                return new Row(name, LilToonMergeModel.RenderStateProperties(name),
                    AtlasUseCapture.IsToonStandardFallback(material),
                    LilToonMergeModel.DrawsOneColorPass(name));
            }

            if (PoiyomiSourceAttestation.TryClassifyShaderName(material.shader.name, out _))
            {
                detail = outline ? PoiyomiOutline.Refusal(material, animated, blockNames) :
                    PoiyomiStockMerge.RefusalDetail(material, animated, blockNames);
                if (detail != null) return default;
                return new Row(material.shader.name, outline ? PoiyomiOutline.RenderState : PoiyomiStockMerge.RenderState,
                    strict: true, drawsOneColorPass: false);
            }

            return default;
        }

        /// <summary>The per-renderer facts every slot of the renderer reads.</summary>
        private sealed class RendererFacts
        {
            internal RendererFacts(
                Renderer renderer,
                int rendererIndex,
                string path,
                Material[] slots,
                Mesh mesh,
                RendererAnimationFacts animation,
                string unrecognizedBinding,
                ParticleSystem particleSystem,
                List<AnimationClip> clips)
            {
                Renderer = renderer;
                RendererIndex = rendererIndex;
                Path = path;
                Slots = slots;
                Mesh = mesh;
                Animation = animation;
                UnrecognizedBinding = unrecognizedBinding;
                ParticleSystem = particleSystem;
                Clips = clips;
            }

            /// <summary>The distinct clips of the committed graph, in walk order.</summary>
            internal List<AnimationClip> Clips { get; }

            internal Renderer Renderer { get; }
            internal int RendererIndex { get; }
            internal string Path { get; }
            internal Material[] Slots { get; }
            internal Mesh Mesh { get; }
            internal RendererAnimationFacts Animation { get; }

            /// <summary>The first unrecognized renderer binding, or null.</summary>
            internal string UnrecognizedBinding { get; }

            /// <summary>A particle system that emits from the renderer, or null.</summary>
            internal ParticleSystem ParticleSystem { get; }

            private List<int> propertyBlockSlots;
            internal List<int> PropertyBlockSlots =>
                propertyBlockSlots ??= PropertyBlockSlotsOf(Renderer, Slots.Length);

            private Dictionary<int, List<(string ClipName, float Time, int MaterialInstanceId)>> swapKeys;
            private Dictionary<int, Dictionary<int, Material>> swapTargets;

            /// <summary>
            /// The swap keys of the slot, see <see cref="CapturedMergeUse.SwapKeys"/>.
            /// </summary>
            internal List<(string ClipName, float Time, int MaterialInstanceId)> SwapKeysOf(int slot)
            {
                ReadSwaps();
                return swapKeys.TryGetValue(slot, out var keys) ? keys : null;
            }

            internal Dictionary<int, Material> SwapTargetsOf(int slot) => swapTargets[slot];

            /// <summary>
            /// Reads, once, every key of every material slot curve on
            /// the renderer's path whose binding type the renderer is.
            /// A binding of another type does not drive this renderer.
            /// A clip whose name another such clip shares gets its walk
            /// position appended, so the two stay apart. Spec section 6.9.
            /// </summary>
            private void ReadSwaps()
            {
                if (swapKeys != null)
                {
                    return;
                }

                swapKeys = new Dictionary<int, List<(string, float, int)>>();
                swapTargets = new Dictionary<int, Dictionary<int, Material>>();
                var curves = new List<(int Position, int Slot, ObjectReferenceKeyframe[] Keys)>();
                var nameCounts = new Dictionary<string, int>(StringComparer.Ordinal);
                for (var position = 0; position < Clips.Count; position++)
                {
                    var swaps = false;
                    foreach (var binding in AnimationUtility.GetObjectReferenceCurveBindings(Clips[position]))
                    {
                        if (!string.Equals(binding.path, Path, StringComparison.Ordinal) ||
                            binding.type == null ||
                            !binding.type.IsInstanceOfType(Renderer) ||
                            !LiveAnimationObservation.TryParseMaterialSlotBinding(
                                binding.propertyName, out var slot) ||
                            slot < 0 || slot >= Slots.Length)
                        {
                            continue;
                        }

                        swaps = true;
                        curves.Add((
                            position,
                            slot,
                            AnimationUtility.GetObjectReferenceCurve(Clips[position], binding)));
                    }

                    if (swaps)
                    {
                        nameCounts.TryGetValue(Clips[position].name, out var count);
                        nameCounts[Clips[position].name] = count + 1;
                    }
                }

                foreach (var (position, slot, keys) in curves)
                {
                    var name = Clips[position].name;
                    if (nameCounts[name] > 1)
                    {
                        name += "#" + position.ToString(CultureInfo.InvariantCulture);
                    }

                    if (!swapKeys.TryGetValue(slot, out var slotKeys))
                    {
                        slotKeys = new List<(string, float, int)>();
                        swapKeys.Add(slot, slotKeys);
                        swapTargets.Add(slot, new Dictionary<int, Material>());
                    }

                    foreach (var key in keys)
                    {
                        var value = key.value;
                        var id = value == null ? 0 : value.GetInstanceID();
                        slotKeys.Add((name, key.time, id));
                        if (value is Material material && material != null)
                        {
                            swapTargets[slot][id] = material;
                        }
                    }
                }
            }
        }

        // Joining submeshes flattens base vertices into absolute indices.
        // A UInt16 mesh must not need the reserved index 0xffff or above.
        private static bool UnsupportedIndexRange(Mesh mesh) =>
            mesh.indexFormat == IndexFormat.UInt16 && mesh.vertexCount > ushort.MaxValue;

        private static MergeUseRefusal CaptureSlot(
            RendererFacts facts,
            Material[] slots,
            int slotIndex,
            int captureOrder, GeneratedPageBindings generatedPages, bool outline, bool standard,
            out CapturedMergeUse use, out bool admittedOutline,
            out string detail)
        {
            use = null;
            admittedOutline = false;
            detail = string.Empty;
            var renderer = facts.Renderer;
            if (!(renderer is MeshRenderer) &&
                !(renderer is SkinnedMeshRenderer))
            {
                detail = AtlasRefusalDetail.UnsupportedRenderer(renderer);
                return MergeUseRefusal.UnsupportedRenderer;
            }

            var mesh = facts.Mesh;
            if (mesh == null || mesh.subMeshCount == 0)
            {
                detail = AtlasRefusalDetail.MissingMesh(mesh);
                return MergeUseRefusal.MissingMesh;
            }

            if (UnsupportedIndexRange(mesh))
            {
                detail = "The mesh '" + mesh.name + "' has more than 65535 vertices. " +
                         "Joining its submeshes could overflow 16-bit indices.";
                return MergeUseRefusal.IndexRangeUnsupported;
            }

            // A slot past the last submesh draws the last submesh again,
            // so its submesh read stays in range for the checks below.
            var submeshCount = mesh.subMeshCount;
            var submeshIndex = Math.Min(slotIndex, submeshCount - 1);
            var topology = mesh.GetTopology(submeshIndex);
            if (topology != MeshTopology.Triangles)
            {
                detail = AtlasRefusalDetail.NonTriangleTopology(
                    mesh, submeshIndex, topology);
                return MergeUseRefusal.NonTriangleTopology;
            }

            var animation = facts.Animation;
            if (animation.ShapeAnimated)
            {
                detail = AtlasRefusalDetail.AnimatedProperty(
                    animation.ShapeProperty);
                return MergeUseRefusal.AnimatedRendererShape;
            }

            if (facts.UnrecognizedBinding != null)
            {
                detail = AtlasRefusalDetail.AnimatedProperty(
                    facts.UnrecognizedBinding);
                return MergeUseRefusal.UnrecognizedRendererBinding;
            }

            if (facts.ParticleSystem != null)
            {
                detail = "The particle system on '" +
                         facts.ParticleSystem.gameObject.name +
                         "' emits from this renderer.";
                return MergeUseRefusal.ParticleSystemUsesSlot;
            }

            if (slots.Length > submeshCount &&
                slotIndex >= submeshCount - 1)
            {
                detail = AtlasRefusalDetail.SlotSharesSubmesh(
                    slots.Length, mesh, submeshCount);
                return MergeUseRefusal.SlotSharesSubmesh;
            }

            var material = slots[slotIndex];
            if (material == null)
            {
                return MergeUseRefusal.MissingMaterial;
            }

            var generated = generatedPages?.StateOf(renderer, slotIndex);
            outline = outline && generated == null && material.shader != null &&
                PoiyomiSourceAttestation.TryClassifyShaderName(material.shader.name, out _);
            use = CaptureUse(facts, material, slotIndex, submeshIndex, captureOrder, out var rowDetail,
                generatedState: generated, outline: outline, standard: standard);
            admittedOutline = outline && use != null;
            if (outline && use == null && material.GetFloat("_EnableOutlines") == 0)
                use = CaptureUse(facts, material, slotIndex, submeshIndex, captureOrder, out rowDetail);
            if (use == null)
            {
                var cause = standard && rowDetail != null && material.shader.name == "Standard"
                    ? MergeUseRefusal.NoMergeModel : RowRefusalOf(material);
                detail = cause == MergeUseRefusal.NoMergeModel && rowDetail != null
                    ? rowDetail : AtlasRefusalDetail.Shader(material.shader);
                return cause;
            }

            return MergeUseRefusal.None;
        }

        /// <summary>
        /// The refusal of a material the merge model does not admit. A
        /// row that an attestation knows, such as a Two Pass Poiyomi row, lilToon
        /// Multi or an older lilToon row, has no merge model. Every
        /// other shader is unattested. An attested row is an asset, so
        /// an in-memory shader is unattested without a gather.
        /// </summary>
        private static MergeUseRefusal RowRefusalOf(Material material)
        {
            var shader = material.shader;
            if (shader == null ||
                string.IsNullOrEmpty(AssetDatabase.GetAssetPath(shader)))
            {
                return MergeUseRefusal.UnattestedShader;
            }

            return AtlasUseCapture.AttestRow(material, out _, out _) ==
                   AtlasUseRefusal.UnattestedShader
                ? MergeUseRefusal.UnattestedShader
                : MergeUseRefusal.NoMergeModel;
        }

        private static CapturedMergeUse CaptureUse(
            RendererFacts facts,
            Material material,
            int slotIndex,
            int submeshIndex,
            int captureOrder, out string rowDetail,
            bool withSwaps = true, IReadOnlyCollection<string> generatedState = null, bool outline = false, bool standard = false)
        {
            var renderer = facts.Renderer;
            var animated = facts.Animation.AnimatedMaterialPropertyNames;
            var blocks = PropertyBlockNamesOf(renderer, slotIndex, material.shader);
            rowDetail = null;
            var row = generatedState == null ? RowOf(material, animated, blocks, out rowDetail, outline, standard) :
                new Row(material.shader.name, generatedState, strict: true, drawsOneColorPass: false);
            if (row.Name == null) return null;

            // Retain every key, including null and unadmitted references. Only
            // admitted materials supply evidence for a canonical swap tuple.
            var swapped = facts.Animation.SwappedSlots.Contains(slotIndex);
            if (row.Name == "Standard" && (swapped || animated.Count != 0 || renderer.HasPropertyBlock() ||
                facts.Mesh.GetIndexCount(submeshIndex) == 0))
            {
                rowDetail = StandardStockMerge.Unsupported;
                return null;
            }
            var keys = withSwaps && swapped ? facts.SwapKeysOf(slotIndex) : null;
            Dictionary<int, CapturedMergeUse> targets = null;
            if (keys != null)
            {
                foreach (var pair in facts.SwapTargetsOf(slotIndex))
                {
                    var target = CaptureUse(facts, pair.Value, slotIndex,
                        submeshIndex, captureOrder, out _, false, outline: outline);
                    if (target == null) continue;
                    targets ??= new Dictionary<int, CapturedMergeUse>();
                    targets.Add(pair.Key, target);
                }
            }

            return new CapturedMergeUse(
                facts.RendererIndex,
                slotIndex,
                submeshIndex,
                facts.Path,
                row.Name,
                generatedState == null ? row.LiveKeyOf(material, renderer, slotIndex, animated) :
                    "owned:" + material.GetInstanceID() + ":" + StockKey(material),
                HeaderKeyOf(material, row.Name, row.RenderState, row.Strict),
                animated,
                swapped,
                blocks,
                facts.PropertyBlockSlots,
                material.renderQueue,
                IsBlended(material, row.RenderState),
                WritesDepth(material, row.RenderState),
                row.DrawsOneColorPass,
                facts.Mesh.GetInstanceID(),
                facts.Mesh.subMeshCount,
                captureOrder,
                material.GetInstanceID(),
                keys,
                targets);
        }


        internal static bool SurfaceAdmitted(MergeUseOutcome slot, AtlasUseOutcome atlas)
        {
            var use = slot.Use;
            return StaticSurface(slot) && atlas.Use != null && use.CaptureOrder == atlas.Use.CaptureOrder &&
                slot.Renderer == atlas.Renderer && slot.Material == atlas.Material && slot.SlotIndex == atlas.SlotIndex;
        }

        internal static bool AdmitsOutline(Material material) => PoiyomiOutline.Admits(material);

        internal static bool SingleOpaquePass(MergeUseOutcome slot) => StaticSurface(slot) &&
            (slot.Use.DrawsOneColorPass || LilToonNative.Admits(slot.Material) && !slot.Material.GetShaderPassEnabled("ForwardAdd"));

        internal static bool StaticSurface(MergeUseOutcome slot) => SurfaceIngredient(slot, false);

        internal static bool SurfaceIngredient(MergeUseOutcome slot, bool animation)
        {
            var use = slot.Use;
            return use != null &&
                !use.Blended && use.ZWrite && (animation || !use.Swapped && use.AnimatedPropertyNames.Count == 0) &&
                use.PropertyBlockSlots.Count == 0 && (animation || !slot.Renderer.HasPropertyBlock()) &&
                (LilToonNative.Admits(slot.Material) || (slot.Outline ? PoiyomiOutline.Admits(slot.Material) : PoiyomiNative.Surface(slot.Material)));
        }
        internal static string ParameterHeader(MergeUseOutcome slot, ParameterProjection projection)
        {
            if (!projection.BacklightKeyword && !projection.Outline) return slot.Use.HeaderKey;
            var row = RowOf(slot.Material, slot.Use.AnimatedPropertyNames, slot.Use.PropertyBlockNames, out _, slot.Outline);
            return HeaderKeyOf(slot.Material, row.Name, row.RenderState, true, projection);
        }

        internal static string ParameterKey(Material material, ParameterProjection projection) =>
            new MaterialKeyWalker(NoSkippedTextures, NoDeadProperties, null, false, true,
                parameters: projection).Walk(material);

        // No dead-value or stale-name exclusions on an equality-only row.
        // Keep invalid keywords too: a fallback shader can declare them.
        internal static string StockKey(Material material)
        {
            return new MaterialKeyWalker(NoSkippedTextures, NoDeadProperties, null,
                skipStaleSavedNames: false, keepInvalidKeywords: true).Walk(material);
        }

        internal static string IdentityMainKey(Material material) =>
            new MaterialKeyWalker(NoSkippedTextures, NoDeadProperties, null,
                skipStaleSavedNames: false, keepInvalidKeywords: true).WalkWithIdentityMainTransform(material);

        // Refresh once before revalidating the selected uses, not once per slot.
        internal static void RefreshAttestation()
        {
            LilToonSourceAttestation.ClearGatherMemo();
            PoiyomiSourceAttestation.ClearSourceHashMemo();
            StandardSourceAttestation.ClearMemo();
        }

        internal static void RevalidateStockUse(MergeUseOutcome outcome)
        {
            var use = outcome.Use;
            var renderer = outcome.Renderer;
            if (renderer == null)
                throw new InvalidOperationException("The stock merge renderer no longer exists.");
            var mesh = UnityRendererGeometryExtractor.SharedMeshOf(renderer);
            if (mesh == null || mesh.GetInstanceID() != use.MeshInstanceId ||
                mesh.subMeshCount != use.SubmeshCount || UnsupportedIndexRange(mesh) ||
                mesh.GetTopology(use.SubmeshIndex) != MeshTopology.Triangles)
                throw new InvalidOperationException("The stock merge mesh changed after capture.");
            var slots = renderer.sharedMaterials;
            if (use.SlotIndex >= slots.Length || slots[use.SlotIndex] != outcome.Material)
                throw new InvalidOperationException("The stock merge slot changed after capture.");
            if ((renderer.HasPropertyBlock() || use.PropertyBlockSlots.Count != 0) &&
                !PropertyBlockSlotsOf(renderer, slots.Length).SequenceEqual(use.PropertyBlockSlots))
            {
                throw new InvalidOperationException("The stock merge slot property blocks changed.");
            }

            Check(outcome.Material, use);
            foreach (var target in use.SwapTargets)
            {
                Check(EditorUtility.InstanceIDToObject(target.Key) as Material, target.Value);
            }

            void Check(Material material, CapturedMergeUse captured)
            {
                if (material == null || material.GetInstanceID() != captured.MaterialInstanceId)
                    throw new InvalidOperationException("The stock merge material no longer exists.");

                var blocks = PropertyBlockNamesOf(renderer, captured.SlotIndex, material.shader);
                var animated = captured.AnimatedPropertyNames;
                var row = RowOf(material, animated, blocks, out _, standard: captured.ShaderRowName == "Standard");
                if (row.Name != captured.ShaderRowName ||
                    !blocks.SequenceEqual(captured.PropertyBlockNames) ||
                    HeaderKeyOf(material, row.Name, row.RenderState, row.Strict) != captured.HeaderKey ||
                    row.LiveKeyOf(material, renderer, captured.SlotIndex, animated) != captured.LiveValueKey)
                {
                    throw new InvalidOperationException("A stock merge material changed after capture.");
                }
            }
        }

        // --- mesh facts ----------------------------------------------------

        internal static int Uv0BytesOf(Mesh mesh)
        {
            return mesh.GetVertexAttributeDimension(VertexAttribute.TexCoord0) *
                   FormatBytes(mesh.GetVertexAttributeFormat(
                       VertexAttribute.TexCoord0));
        }

        private static int FormatBytes(VertexAttributeFormat format)
        {
            switch (format)
            {
                case VertexAttributeFormat.UNorm8:
                case VertexAttributeFormat.SNorm8:
                case VertexAttributeFormat.UInt8:
                case VertexAttributeFormat.SInt8:
                    return 1;
                case VertexAttributeFormat.Float16:
                case VertexAttributeFormat.UNorm16:
                case VertexAttributeFormat.SNorm16:
                case VertexAttributeFormat.UInt16:
                case VertexAttributeFormat.SInt16:
                    return 2;
                default:
                    return 4;
            }
        }

        // --- renderer-wide facts -------------------------------------------

        /// <summary>
        /// Every renderer that the enabled shape module of a particle
        /// system under the avatar emits from, with the first such
        /// particle system. A merge renumbers submeshes, and the shape
        /// can select one by material index.
        /// </summary>
        private static Dictionary<Renderer, ParticleSystem>
            ParticleShapeTargetsOf(GameObject avatarRoot)
        {
            var targets = new Dictionary<Renderer, ParticleSystem>();
            foreach (var particleSystem in
                avatarRoot.GetComponentsInChildren<ParticleSystem>(true))
            {
                var shape = particleSystem.shape;
                if (!shape.enabled)
                {
                    continue;
                }

                Renderer target = null;
                if (shape.shapeType == ParticleSystemShapeType.MeshRenderer)
                {
                    target = shape.meshRenderer;
                }
                else if (shape.shapeType ==
                         ParticleSystemShapeType.SkinnedMeshRenderer)
                {
                    target = shape.skinnedMeshRenderer;
                }

                if (target != null && !targets.ContainsKey(target))
                {
                    targets.Add(target, particleSystem);
                }
            }

            return targets;
        }

        /// <summary>
        /// The first animation binding on the renderer that the capture
        /// does not recognize, or null. A binding is on the renderer
        /// when its path is the renderer path and its type is a renderer
        /// type. The capture recognizes material properties, blend
        /// shapes, the enabled switch, material slot swaps, and the
        /// shape bindings that refused before this check.
        /// </summary>
        private static string UnrecognizedBindingOf(
            string path, List<LiveClipObservation> observations, RendererAnimationFacts native,
            Material[] slots, out string textureWriter)
        {
            textureWriter = null;
            var typeNames = RendererTypeNames();
            foreach (var observation in observations)
            {
                foreach (var floated in observation.Floats)
                {
                    if (string.Equals(
                            floated.Path, path, StringComparison.Ordinal) &&
                        typeNames.Contains(floated.TypeName) &&
                        !IsRecognizedFloat(floated.PropertyName))
                    {
                        return floated.PropertyName;
                    }
                }

                foreach (var referenced in observation.Objects)
                {
                    if (string.Equals(
                            referenced.Path, path, StringComparison.Ordinal) &&
                        typeNames.Contains(referenced.TypeName) &&
                        !string.Equals(
                            referenced.PropertyName,
                            MeshPropertyName,
                            StringComparison.Ordinal) &&
                        !LiveAnimationObservation.TryParseMaterialSlotBinding(
                            referenced.PropertyName, out _))
                    {
                        // Only native defaults may use this evidence, never
                        // stock slot rewrites. Preserve the original refusal.
                        if (native != null && RendererAnimationFacts.TryStripMaterialProperty(
                                referenced.PropertyName, out var name) &&
                            referenced.PropertyName == MaterialPrefix + name &&
                            referenced.Values.All(value => value == null || value is Texture) &&
                            slots.All(material => material != null && material.HasTexture(name)))
                        {
                            textureWriter = referenced.PropertyName;
                            native.AddAnimatedProperty(name);
                            continue;
                        }
                        return referenced.PropertyName;
                    }
                }
            }

            return null;
        }

        private static bool IsRecognizedFloat(string propertyName)
        {
            return propertyName.StartsWith(
                       MaterialPrefix, StringComparison.Ordinal) ||
                   propertyName.StartsWith(
                       BlendShapePrefix, StringComparison.Ordinal) ||
                   string.Equals(
                       propertyName, EnabledPropertyName,
                       StringComparison.Ordinal) ||
                   string.Equals(
                       propertyName, MeshPropertyName,
                       StringComparison.Ordinal) ||
                   string.Equals(
                       propertyName, SlotCountPropertyName,
                       StringComparison.Ordinal);
        }

        /// <summary>The full names of Unity's renderer type and every type derived from it.</summary>
        private static HashSet<string> RendererTypeNames()
        {
            if (rendererTypeNames == null)
            {
                var names = new HashSet<string>(StringComparer.Ordinal)
                {
                    typeof(Renderer).FullName,
                };
                foreach (var type in TypeCache.GetTypesDerivedFrom<Renderer>())
                {
                    names.Add(type.FullName);
                }

                rendererTypeNames = names;
            }

            return rendererTypeNames;
        }

        // --- material facts ------------------------------------------------

        /// <summary>
        /// The header of one use: every fact a group must share. Each
        /// line names its fact, so two facts never run together.
        /// </summary>
        private static string HeaderKeyOf(
            Material material,
            string rowName,
            IReadOnlyCollection<string> renderState,
            bool keepInvalidKeywords, ParameterProjection parameters = null)
        {
            var builder = new StringBuilder(1024);
            builder.Append("row=").Append(rowName).Append('\n');

            builder.Append("keywords=");
            foreach (var keyword in KeywordsOf(material, keepInvalidKeywords))
            {
                if (parameters?.BacklightKeyword == true && keyword == "POI_BACKLIGHT") continue;
                builder.Append(keyword).Append(' ');
            }

            builder.Append('\n');
            builder.Append("queue=")
                .Append(material.renderQueue.ToString(
                    CultureInfo.InvariantCulture))
                .Append('\n');

            builder.Append("passes=");
            var shader = material.shader;
            var lightModes = new HashSet<string>(StringComparer.Ordinal);
            for (var pass = 0; pass < material.passCount; pass++)
            {
                var lightMode = shader.FindPassTagValue(pass, LightModeTag).name;
                if (string.IsNullOrEmpty(lightMode) || !lightModes.Add(lightMode))
                {
                    continue;
                }

                builder.Append(lightMode)
                    .Append(material.GetShaderPassEnabled(lightMode) ? ":1 " : ":0 ");
            }

            builder.Append('\n');
            builder.Append("instancing=")
                .Append(material.enableInstancing ? '1' : '0')
                .Append('\n');
            builder.Append("fallback=")
                .Append(material.GetTag(FallbackTagName, false, string.Empty))
                .Append('\n');

            builder.Append("state=");
            foreach (var property in renderState)
            {
                if (parameters?.Outline == true && property == "_EnableOutlines") continue;
                var index = shader.FindPropertyIndex(property);
                if (index < 0)
                {
                    throw new InvalidOperationException(
                        "The admitted row '" + rowName +
                        "' does not declare its render state property '" +
                        property + "'.");
                }

                builder.Append(property).Append(':');
                var id = shader.GetPropertyNameId(index);
                switch (shader.GetPropertyType(index))
                {
                    case ShaderPropertyType.Float:
                    case ShaderPropertyType.Range:
                        builder.Append(Bits(material.GetFloat(id)));
                        break;
                    case ShaderPropertyType.Int:
                        builder.Append(material.GetInteger(id).ToString("x8", CultureInfo.InvariantCulture));
                        break;
                    case ShaderPropertyType.Vector:
                    case ShaderPropertyType.Color:
                        var value = material.GetVector(id);
                        builder.Append(Bits(value.x)).Append(',').Append(Bits(value.y))
                            .Append(',').Append(Bits(value.z)).Append(',').Append(Bits(value.w));
                        break;
                    default:
                        throw new InvalidOperationException("Non-numeric render state: " + property);
                }
                builder.Append(' ');
            }

            builder.Append('\n');
            return builder.ToString();
        }

        /// <summary>
        /// Enabled keywords, sorted ordinal. Strict rows also preserve
        /// undeclared keywords that the fallback could read.
        /// </summary>
        private static List<string> KeywordsOf(
            Material material,
            bool keepInvalidKeywords)
        {
            var keywords = new List<string>();
            foreach (var keyword in material.enabledKeywords)
            {
                keywords.Add(keyword.name);
            }

            if (keepInvalidKeywords)
            {
                using var serialized = new SerializedObject(material);
                var invalid = serialized.FindProperty(InvalidKeywordsPath);
                if (invalid != null)
                {
                    for (var index = 0; index < invalid.arraySize; index++)
                    {
                        keywords.Add(
                            "?" + invalid.GetArrayElementAtIndex(index)
                                .stringValue);
                    }
                }
            }

            keywords.Sort(StringComparer.Ordinal);
            return keywords;
        }

        private static bool IsBlended(
            Material material,
            IReadOnlyCollection<string> renderState)
        {
            if (material.renderQueue > LastOpaqueQueue)
            {
                return true;
            }

            foreach (var (source, destination) in ColorBlendPairs)
            {
                if (!Lists(renderState, source))
                {
                    continue;
                }

                if (material.GetFloat(source) != (float)BlendMode.One ||
                    material.GetFloat(destination) != (float)BlendMode.Zero)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool WritesDepth(
            Material material,
            IReadOnlyCollection<string> renderState)
        {
            foreach (var property in DepthWriteProperties)
            {
                if (Lists(renderState, property) &&
                    material.GetFloat(property) == 0f)
                {
                    return false;
                }
            }

            return true;
        }

        private static bool Lists(
            IReadOnlyCollection<string> renderState,
            string property)
        {
            foreach (var listed in renderState)
            {
                if (string.Equals(listed, property, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// The slot indices of the renderer that carry their own
        /// property block, ascending. Unity keeps a block set for one
        /// material index apart from the renderer-wide block, and
        /// reading one index returns only that index's block. The
        /// capture reads every index, because a renderer-wide check
        /// would not prove that no index has a block.
        /// </summary>
        private static List<int> PropertyBlockSlotsOf(Renderer renderer, int slotCount)
        {
            var slots = new List<int>();
            var block = new MaterialPropertyBlock();
            for (var slot = 0; slot < slotCount; slot++)
            {
                renderer.GetPropertyBlock(block, slot);
                if (!block.isEmpty)
                {
                    slots.Add(slot);
                }
            }

            return slots;
        }

        /// <summary>
        /// The row property names a property block sets, on the whole
        /// renderer or on this slot, sorted ordinal. A block cannot be
        /// listed, so the capture asks for every declared property and
        /// for the uniforms Unity derives from each texture property.
        /// </summary>
        private static IReadOnlyList<string> PropertyBlockNamesOf(
            Renderer renderer,
            int slotIndex,
            Shader shader)
        {
            if (shader == null || !renderer.HasPropertyBlock()) return Array.Empty<string>();
            var names = new SortedSet<string>(StringComparer.Ordinal);
            var block = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(block);
            AddBlockNames(block, shader, names);
            renderer.GetPropertyBlock(block, slotIndex);
            AddBlockNames(block, shader, names);
            return new List<string>(names);
        }

        private static void AddBlockNames(
            MaterialPropertyBlock block,
            Shader shader,
            SortedSet<string> names)
        {
            if (block.isEmpty)
            {
                return;
            }

            var count = shader.GetPropertyCount();
            for (var index = 0; index < count; index++)
            {
                var name = shader.GetPropertyName(index);
                AddIfSet(block, name, names);
                if (shader.GetPropertyType(index) != ShaderPropertyType.Texture)
                {
                    continue;
                }

                foreach (var suffix in TextureUniformSuffixes)
                {
                    AddIfSet(block, name + suffix, names);
                }
            }
        }

        private static void AddIfSet(
            MaterialPropertyBlock block,
            string name,
            SortedSet<string> names)
        {
            if (block.HasProperty(name))
            {
                names.Add(name);
            }
        }

        private static string Bits(float value)
        {
            return BitConverter.SingleToInt32Bits(value)
                .ToString("x8", CultureInfo.InvariantCulture);
        }
    }
}
