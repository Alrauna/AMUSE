using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Semantics;
using Alrauna.Amuse.Editor.Semantics.LilToon;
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
    /// presence, the topology, renderer shape animation, an animation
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

        /// <summary>Whether the name is a uniform Unity derives from a texture, such as its tiling vector.</summary>
        private static bool IsTextureUniform(string name)
        {
            foreach (var suffix in TextureUniformSuffixes)
            {
                if (name.EndsWith(suffix, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private static readonly ISet<string> NoSkippedTextures =
            new HashSet<string>();

        private static readonly ISet<string> NoDeadProperties =
            new HashSet<string>();

        private static HashSet<string> rendererTypeNames;

        internal static IReadOnlyList<MergeUseOutcome> Capture(
            GameObject avatarRoot,
            CommittedControllerGraphResult graph,
            IPlatformAnimatorBindings bindings)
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
            var observations =
                graphReady
                    ? RendererAnimationFacts.ObserveGraph(graph, bindings)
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
                var facts = graphReady
                    ? new RendererFacts(
                        renderer,
                        rendererIndex,
                        path,
                        slots,
                        UnityRendererGeometryExtractor.SharedMeshOf(renderer),
                        RendererAnimationFacts.Of(
                            avatarRoot, renderer, observations),
                        UnrecognizedBindingOf(renderer, path, observations),
                        particleTargets.TryGetValue(
                            renderer, out var particleSystem)
                            ? particleSystem
                            : null,
                        clips)
                    : null;
                for (var slotIndex = 0; slotIndex < slots.Length; slotIndex++)
                {
                    CapturedMergeUse use = null;
                    MergeUseRefusal refusal;
                    string detail;
                    if (facts == null)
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
                    else
                    {
                        refusal = CaptureSlot(
                            facts,
                            slots,
                            slotIndex,
                            captureOrder,
                            out use,
                            out detail);
                    }

                    outcomes.Add(new MergeUseOutcome(
                        renderer,
                        slotIndex,
                        use,
                        refusal,
                        slots[slotIndex],
                        detail));
                    captureOrder++;
                }
            }

            return outcomes;
        }

        /// <summary>The distinct clips of the committed graph, in walk order.</summary>
        private static List<AnimationClip> ClipsOf(CommittedControllerGraphResult graph)
        {
            var clips = new List<AnimationClip>();
            var seen = new HashSet<AnimationClip>();
            foreach (var layer in graph.Layers)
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

        /// <summary>
        /// The instance-free text of every <c>material.&lt;property&gt;[.c]</c>
        /// float curve on <paramref name="path"/>, clip by clip: the clip
        /// position, then per curve the component, the renderer type,
        /// the wrap modes and the bits of every key field, sorted.
        /// </summary>
        private static string CurveSignatureOf(
            List<AnimationClip> clips, string path, string property)
        {
            var text = new StringBuilder();
            for (var position = 0; position < clips.Count; position++)
            {
                var clip = clips[position];
                var curves = new List<string>();
                foreach (var binding in AnimationUtility.GetCurveBindings(clip))
                {
                    if (!string.Equals(binding.path, path, StringComparison.Ordinal) ||
                        !RendererAnimationFacts.TryStripMaterialProperty(
                            binding.propertyName, out var stripped) ||
                        !string.Equals(stripped, property, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var curve = AnimationUtility.GetEditorCurve(clip, binding);
                    var line = new StringBuilder();
                    line.Append(binding.propertyName.Substring("material.".Length + property.Length))
                        .Append('|').Append(binding.type == null ? "?" : binding.type.FullName)
                        .Append('|').Append((int)curve.preWrapMode)
                        .Append('|').Append((int)curve.postWrapMode);
                    foreach (var key in curve.keys)
                    {
                        line.Append('|')
                            .Append(Bits(key.time)).Append(',')
                            .Append(Bits(key.value)).Append(',')
                            .Append(Bits(key.inTangent)).Append(',')
                            .Append(Bits(key.outTangent)).Append(',')
                            .Append(Bits(key.inWeight)).Append(',')
                            .Append(Bits(key.outWeight)).Append(',')
                            .Append((int)key.weightedMode);
                    }

                    curves.Add(line.ToString());
                }

                if (curves.Count == 0)
                {
                    continue;
                }

                curves.Sort(StringComparer.Ordinal);
                text.Append('c').Append(position.ToString(CultureInfo.InvariantCulture))
                    .Append(':').Append(string.Join(";", curves)).Append('\n');
            }

            return text.ToString();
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

            private Dictionary<string, string> curveSignatures;
            private Dictionary<string, IReadOnlyList<int>> slotsReading;

            /// <summary>See <see cref="CapturedMergeUse.AnimatedCurveSignatures"/>.</summary>
            internal Dictionary<string, string> CurveSignatures
            {
                get
                {
                    ReadAnimatedCurves();
                    return curveSignatures;
                }
            }

            /// <summary>See <see cref="CapturedMergeUse.SlotsReadingAnimated"/>.</summary>
            internal Dictionary<string, IReadOnlyList<int>> SlotsReading
            {
                get
                {
                    ReadAnimatedCurves();
                    return slotsReading;
                }
            }

            /// <summary>
            /// Reads, once, the curve signature of every animated
            /// property on the renderer's path and the slots whose
            /// material declares it.
            /// </summary>
            private void ReadAnimatedCurves()
            {
                if (curveSignatures != null)
                {
                    return;
                }

                curveSignatures = new Dictionary<string, string>(StringComparer.Ordinal);
                slotsReading = new Dictionary<string, IReadOnlyList<int>>(StringComparer.Ordinal);
                foreach (var name in Animation.AnimatedMaterialPropertyNames)
                {
                    curveSignatures[name] = CurveSignatureOf(Clips, Path, name);
                    var reading = new List<int>();
                    for (var slot = 0; slot < Slots.Length; slot++)
                    {
                        var material = Slots[slot];
                        if (material != null &&
                            (IsTextureUniform(name) ||
                             material.shader.FindPropertyIndex(name) >= 0))
                        {
                            reading.Add(slot);
                        }
                    }

                    slotsReading[name] = reading;
                }
            }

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

            private string[] rowNames;
            private List<int> unadmittedSlots;

            /// <summary>
            /// The admitted row of the slot material, or null when the
            /// merge model does not admit it or the slot is empty.
            /// </summary>
            internal string RowNameOf(int slotIndex)
            {
                AdmitSlots();
                return rowNames[slotIndex];
            }

            /// <summary>
            /// The slots whose material the merge model does not admit,
            /// ascending. An empty slot counts.
            /// </summary>
            internal List<int> UnadmittedSlots
            {
                get
                {
                    AdmitSlots();
                    return unadmittedSlots;
                }
            }

            private Dictionary<string, MergeValue> slotZeroValues;
            private List<string> slotZeroLacks;

            /// <summary>
            /// The value of the slot 0 material of each animated
            /// property it declares as a number. See
            /// <see cref="CapturedMergeUse.SlotZeroValues"/>.
            /// </summary>
            internal Dictionary<string, MergeValue> SlotZeroValues
            {
                get
                {
                    ReadSlotZero();
                    return slotZeroValues;
                }
            }

            /// <summary>
            /// The animated properties the slot 0 material does not
            /// declare. See <see cref="CapturedMergeUse.SlotZeroLacks"/>.
            /// </summary>
            internal List<string> SlotZeroLacks
            {
                get
                {
                    ReadSlotZero();
                    return slotZeroLacks;
                }
            }

            /// <summary>
            /// Reads the default the animator gives each animated
            /// property of the renderer, once. The default is the value
            /// of the slot 0 material, or zero when that material does
            /// not declare the property. An empty slot 0, a texture and
            /// a texture uniform such as a tiling vector give no known
            /// default, because no test measured them. Spec section 6.7.
            /// </summary>
            private void ReadSlotZero()
            {
                if (slotZeroValues != null)
                {
                    return;
                }

                slotZeroValues = new Dictionary<string, MergeValue>(StringComparer.Ordinal);
                slotZeroLacks = new List<string>();
                var material = Slots.Length > 0 ? Slots[0] : null;
                if (material == null)
                {
                    return;
                }

                var shader = material.shader;
                foreach (var name in Animation.AnimatedMaterialPropertyNames)
                {
                    if (IsTextureUniform(name))
                    {
                        continue;
                    }

                    var index = shader.FindPropertyIndex(name);
                    if (index < 0)
                    {
                        slotZeroLacks.Add(name);
                    }
                    else if (shader.GetPropertyType(index) != ShaderPropertyType.Texture)
                    {
                        slotZeroValues[name] = ValueOf(material, shader, index);
                    }
                }
            }

            /// <summary>
            /// Admits every slot once, on the first use the capture
            /// reaches, so a renderer that refuses earlier pays nothing.
            /// A slot that an animation swaps to a material the merge
            /// model does not admit, or to no material, counts as
            /// unadmitted too, because that material may read UV0.zw.
            /// </summary>
            private void AdmitSlots()
            {
                if (rowNames != null)
                {
                    return;
                }

                rowNames = new string[Slots.Length];
                unadmittedSlots = new List<int>();
                ReadSwaps();
                for (var slot = 0; slot < Slots.Length; slot++)
                {
                    if (Slots[slot] != null &&
                        LilToonMergeModel.AdmitsRow(Slots[slot], out var row))
                    {
                        rowNames[slot] = row;
                        if (!unadmittedSwapSlots.Contains(slot))
                        {
                            continue;
                        }
                    }

                    unadmittedSlots.Add(slot);
                }
            }

            private Dictionary<int, List<(string ClipName, float Time, int MaterialInstanceId)>> swapKeys;
            private Dictionary<int, Dictionary<int, (Material Material, string Row)>> swapTargets;
            private HashSet<int> unadmittedSwapSlots;

            /// <summary>
            /// The swap keys of the slot, see <see cref="CapturedMergeUse.SwapKeys"/>.
            /// </summary>
            internal List<(string ClipName, float Time, int MaterialInstanceId)> SwapKeysOf(int slot)
            {
                ReadSwaps();
                return swapKeys.TryGetValue(slot, out var keys)
                    ? keys
                    : new List<(string, float, int)>();
            }

            /// <summary>
            /// Each material the slot swaps to that the merge model
            /// admits, with its row, by instance id.
            /// </summary>
            internal Dictionary<int, (Material Material, string Row)> SwapTargetsOf(int slot)
            {
                ReadSwaps();
                return swapTargets.TryGetValue(slot, out var targets)
                    ? targets
                    : new Dictionary<int, (Material, string)>();
            }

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
                swapTargets = new Dictionary<int, Dictionary<int, (Material, string)>>();
                unadmittedSwapSlots = new HashSet<int>();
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
                        swapTargets.Add(slot, new Dictionary<int, (Material, string)>());
                    }

                    foreach (var key in keys)
                    {
                        var value = key.value;
                        var id = value == null ? 0 : value.GetInstanceID();
                        slotKeys.Add((name, key.time, id));
                        if (value is Material material &&
                            LilToonMergeModel.AdmitsRow(material, out var row))
                        {
                            swapTargets[slot][id] = (material, row);
                        }
                        else
                        {
                            unadmittedSwapSlots.Add(slot);
                        }
                    }
                }
            }
        }

        private static MergeUseRefusal CaptureSlot(
            RendererFacts facts,
            Material[] slots,
            int slotIndex,
            int captureOrder,
            out CapturedMergeUse use,
            out string detail)
        {
            use = null;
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

            var rowName = facts.RowNameOf(slotIndex);
            if (rowName == null)
            {
                detail = AtlasRefusalDetail.Shader(material.shader);
                return RowRefusalOf(material);
            }

            use = CaptureUse(
                facts, material, rowName, slotIndex, submeshIndex, captureOrder);
            return MergeUseRefusal.None;
        }

        /// <summary>
        /// The refusal of a material the merge model does not admit. A
        /// row that an attestation knows, such as a Poiyomi row, lilToon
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
            string rowName,
            int slotIndex,
            int submeshIndex,
            int captureOrder,
            bool withSwaps = true,
            List<int> submeshVertices = null)
        {
            var renderer = facts.Renderer;
            var animation = facts.Animation;
            var shader = material.shader;
            var renderState = LilToonMergeModel.RenderStateProperties(rowName);

            var tableValues = new Dictionary<string, MergeValue>(
                StringComparer.Ordinal);
            var textures = new Dictionary<string, CapturedTextureBinding>(
                StringComparer.Ordinal);
            var propertyCount = shader.GetPropertyCount();
            for (var index = 0; index < propertyCount; index++)
            {
                var name = shader.GetPropertyName(index);
                switch (LilToonMergeModel.Classify(rowName, name))
                {
                    case MergePropertyClass.Table:
                        tableValues[name] = ValueOf(material, shader, index);
                        break;
                    case MergePropertyClass.Texture:
                        textures[name] = BindingOf(material, name);
                        break;
                }
            }

            // The dead set and the key follow the atlas row gate of the
            // reviewed lilToon 2.4.1 model exactly. A toon standard
            // fallback tag swaps the shader at runtime, so every value
            // and every keyword counts there.
            var liveValues = AtlasRouteTable.LilToonReviewedMainColor.LiveValues;
            var toonStandardFallback =
                AtlasUseCapture.IsToonStandardFallback(material);
            var deadProperties = toonStandardFallback
                ? NoDeadProperties
                : liveValues.DeadProperties(
                    material,
                    rowName,
                    AtlasUseCapture.SwitchIsDynamicOf(
                        renderer, slotIndex, animation));
            var liveValueKey = new MaterialKeyWalker(
                    NoSkippedTextures,
                    deadProperties,
                    liveValues,
                    !toonStandardFallback,
                    toonStandardFallback)
                .Walk(material);

            // The remainder keys leave out every table property and
            // every texture of the row with its tiling and offset,
            // because the planner decides each of those itself.
            // Everything else a generated group copies from its ID 0
            // use stays in.
            var withoutTable = new HashSet<string>(
                deadProperties, StringComparer.Ordinal);
            withoutTable.UnionWith(tableValues.Keys);
            withoutTable.UnionWith(textures.Keys);
            var withoutTableAndFallback = new HashSet<string>(
                withoutTable, StringComparer.Ordinal);
            withoutTableAndFallback.UnionWith(VRChatFallbackProperties.Names);
            var remainderKey = new MaterialKeyWalker(
                    NoSkippedTextures,
                    withoutTable,
                    liveValues,
                    !toonStandardFallback,
                    toonStandardFallback)
                .Walk(material);
            var nonFallbackRemainderKey = new MaterialKeyWalker(
                    NoSkippedTextures,
                    withoutTableAndFallback,
                    liveValues,
                    !toonStandardFallback,
                    toonStandardFallback)
                .Walk(material);

            var mesh = facts.Mesh;
            var swappedSlots = new List<int>(animation.SwappedSlots);
            swappedSlots.Sort();
            var hasUv0 = mesh.HasVertexAttribute(VertexAttribute.TexCoord0);
            submeshVertices ??= SubmeshVerticesOf(mesh, submeshIndex);

            // A swap target is captured as if it sat in the slot, with
            // the same renderer facts, so the planner reads each tuple
            // with the rules of every other use.
            var swapTargets = new Dictionary<int, CapturedMergeUse>();
            if (withSwaps)
            {
                foreach (var pair in facts.SwapTargetsOf(slotIndex))
                {
                    swapTargets.Add(
                        pair.Key,
                        CaptureUse(
                            facts,
                            pair.Value.Material,
                            pair.Value.Row,
                            slotIndex,
                            submeshIndex,
                            captureOrder,
                            false,
                            submeshVertices));
                }
            }

            return new CapturedMergeUse(
                facts.RendererIndex,
                slotIndex,
                submeshIndex,
                facts.Path,
                rowName,
                liveValueKey,
                HeaderKeyOf(
                    material, rowName, renderState, toonStandardFallback),
                remainderKey,
                nonFallbackRemainderKey,
                tableValues,
                textures,
                animation.AnimatedMaterialPropertyNames,
                animation.SwappedSlots.Contains(slotIndex),
                PropertyBlockNamesOf(renderer, slotIndex, shader),
                PropertyBlockSlotsOf(renderer),
                material.renderQueue,
                IsBlended(material, renderState),
                WritesDepth(material, renderState),
                LilToonMergeModel.DrawsOneColorPass(rowName),
                mesh.GetInstanceID(),
                hasUv0
                    ? mesh.GetVertexAttributeDimension(VertexAttribute.TexCoord0)
                    : 0,
                hasUv0 ? Uv0BytesOf(mesh) : 0,
                mesh.vertexCount,
                VertexBytesOf(mesh),
                IndexCountOf(mesh),
                mesh.indexFormat == IndexFormat.UInt16 ? 2 : 4,
                mesh.subMeshCount,
                BoneWeightBytesOf(mesh),
                BlendShapeBytesOf(mesh),
                submeshVertices,
                facts.UnadmittedSlots,
                swappedSlots,
                facts.SlotZeroValues,
                facts.SlotZeroLacks,
                facts.CurveSignatures,
                facts.SlotsReading,
                captureOrder,
                material.GetInstanceID(),
                withSwaps ? facts.SwapKeysOf(slotIndex) : null,
                swapTargets);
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

        private static int VertexBytesOf(Mesh mesh)
        {
            var bytes = 0;
            for (var stream = 0; stream < mesh.vertexBufferCount; stream++)
            {
                bytes += mesh.GetVertexBufferStride(stream);
            }

            return bytes;
        }

        private static long IndexCountOf(Mesh mesh)
        {
            long count = 0;
            for (var submesh = 0; submesh < mesh.subMeshCount; submesh++)
            {
                count += mesh.GetIndexCount(submesh);
            }

            return count;
        }

        /// <summary>
        /// An upper bound of the bone weight bytes one vertex copy adds:
        /// the four-weight record (32 bytes), plus a count byte and 8
        /// bytes per weight for the most bones any vertex has. A mesh
        /// without bone weights adds none. A probe on 6000.0.67f1 saw
        /// 32 bytes per vertex for one bone per vertex.
        /// </summary>
        private static int BoneWeightBytesOf(Mesh mesh)
        {
            var bonesPerVertex = mesh.GetBonesPerVertex();
            if (bonesPerVertex.Length == 0)
            {
                return 0;
            }

            var most = 0;
            foreach (var count in bonesPerVertex)
            {
                most = Math.Max(most, count);
            }

            return 32 + 1 + 8 * most;
        }

        /// <summary>
        /// An upper bound of the blend shape bytes one vertex copy adds:
        /// 40 bytes per frame of every shape, as if every frame moved
        /// the vertex. A probe on 6000.0.67f1 saw 40 bytes per moved
        /// vertex and frame.
        /// </summary>
        private static int BlendShapeBytesOf(Mesh mesh)
        {
            var frames = 0;
            for (var shape = 0; shape < mesh.blendShapeCount; shape++)
            {
                frames += mesh.GetBlendShapeFrameCount(shape);
            }

            return 40 * frames;
        }

        private static List<int> SubmeshVerticesOf(Mesh mesh, int submeshIndex)
        {
            var vertices = new SortedSet<int>(mesh.GetIndices(submeshIndex));
            return new List<int>(vertices);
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
            Renderer renderer,
            string path,
            List<LiveClipObservation> observations)
        {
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

        private static MergeValue ValueOf(
            Material material,
            Shader shader,
            int propertyIndex)
        {
            var nameId = shader.GetPropertyNameId(propertyIndex);
            switch (shader.GetPropertyType(propertyIndex))
            {
                case ShaderPropertyType.Float:
                case ShaderPropertyType.Range:
                    return MergeValue.Float(material.GetFloat(nameId));
                case ShaderPropertyType.Int:
                    return MergeValue.Int(material.GetInteger(nameId));
                case ShaderPropertyType.Color:
                case ShaderPropertyType.Vector:
                    return MergeValue.Vector(material.GetVector(nameId));
                default:
                    throw new InvalidOperationException(
                        "The property '" + shader.GetPropertyName(propertyIndex) +
                        "' holds no number.");
            }
        }

        private static CapturedTextureBinding BindingOf(
            Material material,
            string name)
        {
            var scale = material.GetTextureScale(name);
            var offset = material.GetTextureOffset(name);
            var scaleOffset = MergeValue.Vector(
                new Vector4(scale.x, scale.y, offset.x, offset.y));
            var texture = material.GetTexture(name);
            if (texture == null)
            {
                return new CapturedTextureBinding(
                    0,
                    0,
                    0,
                    0,
                    UnityEngine.Experimental.Rendering.GraphicsFormat.None,
                    TextureDimension.None,
                    default,
                    scaleOffset);
            }

            return new CapturedTextureBinding(
                texture.GetInstanceID(),
                texture.width,
                texture.height,
                texture.mipmapCount,
                texture.graphicsFormat,
                texture.dimension,
                new AtlasSamplerFacts(
                    texture.filterMode,
                    texture.wrapModeU,
                    texture.wrapModeV,
                    texture.anisoLevel,
                    texture.mipMapBias),
                scaleOffset);
        }

        /// <summary>
        /// The header of one use: every fact a group must share. Each
        /// line names its fact, so two facts never run together.
        /// </summary>
        private static string HeaderKeyOf(
            Material material,
            string rowName,
            IReadOnlyCollection<string> renderState,
            bool toonStandardFallback)
        {
            var builder = new StringBuilder(1024);
            builder.Append("row=").Append(rowName).Append('\n');

            builder.Append("keywords=");
            foreach (var keyword in KeywordsOf(material, toonStandardFallback))
            {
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
                var index = shader.FindPropertyIndex(property);
                if (index < 0)
                {
                    throw new InvalidOperationException(
                        "The admitted row '" + rowName +
                        "' does not declare its render state property '" +
                        property + "'.");
                }

                var value = ValueOf(material, shader, index);
                builder.Append(property).Append(':')
                    .Append(Bits(value.X)).Append(',')
                    .Append(Bits(value.Y)).Append(',')
                    .Append(Bits(value.Z)).Append(',')
                    .Append(Bits(value.W)).Append(' ');
            }

            builder.Append('\n');
            return builder.ToString();
        }

        /// <summary>
        /// The enabled keywords the shader declares, sorted ordinal. A
        /// toon standard fallback tag makes VRChat copy same-named
        /// keywords to the fallback shader, so the undeclared keywords
        /// count there too, as in the live value key.
        /// </summary>
        private static List<string> KeywordsOf(
            Material material,
            bool toonStandardFallback)
        {
            var keywords = new List<string>();
            foreach (var keyword in material.enabledKeywords)
            {
                keywords.Add(keyword.name);
            }

            if (toonStandardFallback)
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
        private static List<int> PropertyBlockSlotsOf(Renderer renderer)
        {
            var slots = new List<int>();
            var block = new MaterialPropertyBlock();
            var slotCount = renderer.sharedMaterials.Length;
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
        private static List<string> PropertyBlockNamesOf(
            Renderer renderer,
            int slotIndex,
            Shader shader)
        {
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
