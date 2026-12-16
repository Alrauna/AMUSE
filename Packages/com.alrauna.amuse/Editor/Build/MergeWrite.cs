using System;
using System.Collections.Generic;
using Alrauna.Amuse.Editor.Analysis;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Semantics;
using Alrauna.Amuse.Editor.Semantics.LilToon;
using nadena.dev.ndmf;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Build
{
    /// <summary>
    /// The write step of the merge pass. It turns the plan into
    /// changes on the build copy, in contract order: revalidate every
    /// touched renderer against the capture, build the atlas pages and
    /// texture arrays, build the generated materials, then remap the
    /// material slot curves and duplicate the curves of per-ID animated
    /// properties, then set the meshes and the slot arrays.
    /// Spec sections 6.1, 6.3, 6.5 to 6.8.
    /// <para>
    /// A canonical group draws with the material of its first use in
    /// capture order. No material is copied or changed. A generated
    /// group draws with a new material: a copy of the material of its
    /// ID 0 use that takes the generated shader of its row and layout,
    /// and a table texture that holds each ID's values. The copy keeps
    /// every equal value, the keywords, the render queue and the
    /// override tags such as <c>VRCFallback</c>. An atlas route puts
    /// the main page on the member texture and its aliases, and each
    /// companion page on its texture. An array route puts a texture
    /// array with one layer per ID on its texture. The state owns the
    /// material, its table, its pages and its arrays. Renderers that
    /// share one source mesh get one shared clone. The source mesh
    /// never changes. The clone of a renderer with an atlas group
    /// starts as the atlas mesh, whose UV0 maps each atlas use onto its
    /// page region, and the clone of a renderer with a generated group
    /// carries each submesh's ID in UV0.zw. Each clone registers as the
    /// replacement of its source mesh with the NDMF object registry,
    /// and the state owns it. A replaced mesh that AMUSE owns, such as
    /// an alpha separation clone, is destroyed once no renderer and no
    /// curve holds it, as the atlas write does.
    /// </para>
    /// <para>
    /// A group lies inside one renderer, or spans the renderers that
    /// d4rk is predicted to merge. A shared group puts its one
    /// material on each of its renderers and writes on each only the
    /// slots, submeshes and IDs of that renderer, with IDs unique
    /// across all of them. The curves of its per-ID animated
    /// properties are copied onto every renderer path of the group, so
    /// d4rk finds the same curves on each. Its uses count as dependent
    /// on d4rk. When a generated group writes IDs on a renderer d4rk
    /// might merge, the clone of every other such renderer gets
    /// <c>uv0.zw = (0, 1)</c>, so d4rk finds UV0.zw used alike on all
    /// of them and still merges them.
    /// </para>
    /// <para>
    /// A swap group draws one material per tuple in its one merged
    /// slot. A generated swap group builds each tuple material like a
    /// generated material, from the ID 0 use's material of that tuple,
    /// on the group's one shader, with its own table of that tuple's
    /// values. A canonical swap group draws each tuple with the
    /// existing material of its first use. The swap curves of the
    /// group's slots become one curve that swaps the merged slot
    /// between the tuple materials (spec section 6.9).
    /// </para>
    /// <para>
    /// A group whose page or array cannot read a source withdraws
    /// before any change: its uses refuse with
    /// <see cref="MergeUseRefusal.SourceAcquisitionFailed"/>, and so do
    /// the uses of each group on another renderer that merges the same
    /// submeshes of the same mesh, because both draw one clone.
    /// </para>
    /// </summary>
    internal static class MergeWrite
    {
        private const string MaterialSlotPrefix = "m_Materials.Array.data[";

        /// <summary>One renderer the write changes.</summary>
        private sealed class RendererWrite
        {
            internal RendererWrite(Renderer renderer, int meshInstanceId)
            {
                Renderer = renderer;
                MeshInstanceId = meshInstanceId;
            }

            internal Renderer Renderer { get; }

            internal int MeshInstanceId { get; }

            /// <summary>The lowest capture order of the renderer's grouped uses.</summary>
            internal int FirstCaptureOrder { get; set; } = int.MaxValue;

            /// <summary>The captured slot materials, in slot order.</summary>
            internal List<Material> CapturedSlots { get; } = new List<Material>();

            /// <summary>The groups of the renderer.</summary>
            internal List<MergeGroupPlan> Groups { get; } =
                new List<MergeGroupPlan>();

            internal Material[] NewSlots { get; set; }

            /// <summary>The new slot index of each old slot.</summary>
            internal int[] NewSlotOf { get; set; }

            /// <summary>The old slots that a group absorbed into another slot.</summary>
            internal HashSet<int> GroupedSlots { get; } = new HashSet<int>();

            /// <summary>
            /// The old first slot of each swap group, which carries the
            /// rewritten swap curve of the merged slot.
            /// </summary>
            internal HashSet<int> TupleFirstSlots { get; } = new HashSet<int>();
        }

        /// <summary>The pages and arrays of one generated group.</summary>
        private sealed class GroupTextures
        {
            /// <summary>Each texture property with the page or array it binds.</summary>
            internal List<(string Property, Texture Texture)> Bindings { get; } =
                new List<(string Property, Texture Texture)>();

            /// <summary>Every texture built for the group.</summary>
            internal List<UnityEngine.Object> Built { get; } =
                new List<UnityEngine.Object>();
        }

        internal static void Apply(
            AmusePlatformFinishState state,
            MergeAnalysisResult analysis,
            BuildContext context)
        {
            if (state == null)
            {
                throw new ArgumentNullException(nameof(state));
            }

            if (analysis == null)
            {
                throw new ArgumentNullException(nameof(analysis));
            }

            if (context == null)
            {
                throw new ArgumentNullException(nameof(context));
            }

            if (analysis.Plan.Groups.Count == 0)
            {
                return;
            }

            var writes = CollectWrites(analysis, analysis.Plan.Groups);
            foreach (var write in writes)
            {
                Revalidate(write);
            }

            var textures = BuildRouteTextures(state, analysis, out var kept);
            if (kept.Count < analysis.Plan.Groups.Count)
            {
                writes = CollectWrites(analysis, kept);
            }

            if (kept.Count == 0)
            {
                return;
            }

            var padded = PaddedRenderers(analysis, kept, writes);
            var generated = BuildGeneratedMaterials(
                state, analysis, kept, textures, context, out var tupleMaterials);
            foreach (var write in writes)
            {
                PlanSlots(analysis, write, generated);
            }

            RewriteTupleCurves(analysis, writes, tupleMaterials);
            RemapSlotCurves(context.AvatarRootObject, analysis.Graph, writes);
            DuplicatePerIdCurves(analysis, kept);
            var replaced = new List<UnityEngine.Object>();
            var keepAlive = new HashSet<UnityEngine.Object>();
            WriteMeshes(state, analysis, writes, padded, replaced, keepAlive);
            foreach (var write in writes)
            {
                write.Renderer.sharedMaterials = write.NewSlots;
            }

            ReplacedObjectCleanup.DestroyUnreferencedOwned(
                state,
                context.AvatarRootObject,
                replaced,
                keepAlive,
                ReplacedObjectCleanup.CurveReferencedObjects(analysis.Graph));
            Record(state, analysis, kept);
        }

        /// <summary>
        /// The renderers whose mesh gets padding in UV0.zw, each with the
        /// mesh it held at capture. When a kept generated group writes
        /// the material ID on a mesh of a renderer d4rk might merge,
        /// every other mesh of those renderers gets padding, so d4rk
        /// finds the same UV0 width on each and still merges them (spec
        /// section 6.8). Every renderer of the avatar that draws a padded
        /// mesh gets the padded clone, so the mesh is never duplicated.
        /// A renderer that the plan writes without an ID keeps its write
        /// and gets the padding on its clone. It throws when a padded
        /// renderer holds another mesh than at capture.
        /// </summary>
        private static Dictionary<Renderer, int> PaddedRenderers(
            MergeAnalysisResult analysis,
            IReadOnlyList<MergeGroupPlan> kept,
            List<RendererWrite> writes)
        {
            var padded = new Dictionary<Renderer, int>();
            var mayMerge = analysis.D4rk.IdChannelRenderers;
            if (mayMerge.Count == 0)
            {
                return padded;
            }

            var idMeshes = new HashSet<int>();
            foreach (var group in kept)
            {
                if (group.Stage != MergeStage.Generated)
                {
                    continue;
                }

                foreach (var part in group.MeshParts)
                {
                    idMeshes.Add(part.MeshInstanceId);
                }
            }

            var widens = false;
            foreach (var renderer in mayMerge.Values)
            {
                widens |= idMeshes.Contains(renderer.MeshInstanceId);
            }

            if (!widens)
            {
                return padded;
            }

            if (analysis.D4rk.UvRefusalDetail != null)
            {
                throw new InvalidOperationException(
                    "A generated group writes the material ID on a renderer" +
                    " d4rk might merge, although one of them cannot take a" +
                    " widened UV0.");
            }

            var paddedMeshes = new HashSet<int>();
            foreach (var renderer in mayMerge.Values)
            {
                if (!idMeshes.Contains(renderer.MeshInstanceId))
                {
                    paddedMeshes.Add(renderer.MeshInstanceId);
                }
            }

            foreach (var renderer in analysis.Renderers)
            {
                var mesh = UnityRendererGeometryExtractor.SharedMeshOf(renderer);
                if (mesh != null && paddedMeshes.Contains(mesh.GetInstanceID()))
                {
                    padded.Add(renderer, mesh.GetInstanceID());
                }
            }

            foreach (var pair in mayMerge)
            {
                var renderer = analysis.Renderers[pair.Key];
                if (paddedMeshes.Contains(pair.Value.MeshInstanceId) &&
                    !padded.ContainsKey(renderer))
                {
                    throw new InvalidOperationException(
                        "A renderer d4rk might merge changed its mesh between" +
                        " the capture and the write.");
                }
            }

            foreach (var write in writes)
            {
                if (padded.TryGetValue(write.Renderer, out var mesh) &&
                    mesh != write.MeshInstanceId)
                {
                    throw new InvalidOperationException(
                        "A padded renderer holds another mesh than its write.");
                }
            }

            return padded;
        }

        /// <summary>
        /// One write per renderer that holds one of
        /// <paramref name="groups"/>, in capture order, with the
        /// captured slot array of every outcome of that renderer.
        /// </summary>
        private static List<RendererWrite> CollectWrites(
            MergeAnalysisResult analysis,
            IReadOnlyList<MergeGroupPlan> groups)
        {
            var writes = new List<RendererWrite>();
            var writeOf = new Dictionary<Renderer, RendererWrite>();
            foreach (var group in groups)
            {
                var renderers = new List<Renderer>();
                foreach (var index in group.UseIndices)
                {
                    var renderer = analysis.AdmittedOutcomes[index].Renderer;
                    if (!writeOf.TryGetValue(renderer, out var write))
                    {
                        write = new RendererWrite(
                            renderer, analysis.Uses[index].MeshInstanceId);
                        writeOf.Add(renderer, write);
                        writes.Add(write);
                    }

                    write.FirstCaptureOrder = Math.Min(
                        write.FirstCaptureOrder, analysis.Uses[index].CaptureOrder);
                    if (!renderers.Contains(renderer))
                    {
                        renderers.Add(renderer);
                        write.Groups.Add(group);
                    }
                }

                if (group.Mode == MergeGroupMode.WithinRenderer && renderers.Count != 1)
                {
                    throw new InvalidOperationException(
                        "A within-renderer merge group spans two renderers.");
                }

                if (group.Mode == MergeGroupMode.SharedForD4rk && renderers.Count < 2)
                {
                    throw new InvalidOperationException(
                        "A shared merge group lies on one renderer.");
                }
            }

            foreach (var outcome in analysis.Outcomes)
            {
                if (writeOf.TryGetValue(outcome.Renderer, out var write))
                {
                    if (outcome.SlotIndex != write.CapturedSlots.Count)
                    {
                        throw new InvalidOperationException(
                            "The merge capture skipped a slot of a" +
                            " renderer.");
                    }

                    write.CapturedSlots.Add(outcome.Material);
                }
            }

            writes.Sort((left, right) =>
                left.FirstCaptureOrder.CompareTo(right.FirstCaptureOrder));
            return writes;
        }

        /// <summary>
        /// The uses of <paramref name="group"/> on the renderer of
        /// <paramref name="write"/>, in the group's order.
        /// </summary>
        private static List<int> MembersOn(
            MergeAnalysisResult analysis, MergeGroupPlan group, RendererWrite write)
        {
            var members = new List<int>();
            foreach (var index in group.UseIndices)
            {
                if (analysis.AdmittedOutcomes[index].Renderer == write.Renderer)
                {
                    members.Add(index);
                }
            }

            return members;
        }

        /// <summary>
        /// Proves the renderer still holds the captured mesh and slot
        /// array. A difference means another pass moved the renderer
        /// between the capture and the write, which the plan cannot
        /// honor, so it throws.
        /// </summary>
        private static void Revalidate(RendererWrite write)
        {
            var liveMesh = UnityRendererGeometryExtractor.SharedMeshOf(
                write.Renderer);
            if (liveMesh == null ||
                liveMesh.GetInstanceID() != write.MeshInstanceId)
            {
                throw new InvalidOperationException(
                    "A renderer of the merge plan changed its mesh between" +
                    " the capture and the write.");
            }

            var liveSlots = write.Renderer.sharedMaterials;
            if (liveSlots.Length != write.CapturedSlots.Count)
            {
                throw new InvalidOperationException(
                    "A renderer of the merge plan changed its slot count" +
                    " between the capture and the write.");
            }

            for (var slot = 0; slot < liveSlots.Length; slot++)
            {
                if (!ReferenceEquals(liveSlots[slot], write.CapturedSlots[slot]))
                {
                    throw new InvalidOperationException(
                        "A renderer of the merge plan changed the material" +
                        " of slot " + slot + " between the capture and the" +
                        " write.");
                }
            }
        }

        /// <summary>
        /// Computes the new slot array and the new index of every old
        /// slot. A group takes the place of its first slot on the
        /// renderer. A canonical group draws with the material of its
        /// first use in capture order, on every renderer of the group,
        /// and a generated group with its generated material. Every
        /// other slot keeps its material and moves up past the slots
        /// that groups absorbed. A slot index is its submesh index for
        /// every grouped use, because the capture refuses a slot that
        /// shares a submesh.
        /// </summary>
        private static void PlanSlots(
            MergeAnalysisResult analysis,
            RendererWrite write,
            Dictionary<MergeGroupPlan, Material> generated)
        {
            var canonicalOfFirstSlot = new Dictionary<int, Material>();
            var firstSlotOf = new Dictionary<int, int>();
            foreach (var group in write.Groups)
            {
                var canonicalUse = group.UseIndices[0];
                foreach (var index in group.UseIndices)
                {
                    if (analysis.Uses[index].CaptureOrder <
                        analysis.Uses[canonicalUse].CaptureOrder)
                    {
                        canonicalUse = index;
                    }
                }

                var members = MembersOn(analysis, group, write);
                var firstSlot = int.MaxValue;
                foreach (var index in members)
                {
                    var use = analysis.Uses[index];
                    if (use.SlotIndex != use.SubmeshIndex)
                    {
                        throw new InvalidOperationException(
                            "A grouped use draws a submesh other than its" +
                            " slot index.");
                    }

                    firstSlot = Math.Min(firstSlot, use.SlotIndex);
                }

                canonicalOfFirstSlot.Add(
                    firstSlot,
                    group.Stage == MergeStage.Generated
                        ? generated[group]
                        : analysis.AdmittedOutcomes[canonicalUse].Material);
                foreach (var index in members)
                {
                    var slot = analysis.Uses[index].SlotIndex;
                    firstSlotOf.Add(slot, firstSlot);
                    write.GroupedSlots.Add(slot);
                }

                if (group.Tuples != null)
                {
                    write.TupleFirstSlots.Add(firstSlot);
                }
            }

            var newSlotOf = new int[write.CapturedSlots.Count];
            var newSlots = new List<Material>();
            for (var slot = 0; slot < write.CapturedSlots.Count; slot++)
            {
                if (firstSlotOf.TryGetValue(slot, out var firstSlot) &&
                    firstSlot != slot)
                {
                    newSlotOf[slot] = newSlotOf[firstSlot];
                    continue;
                }

                newSlotOf[slot] = newSlots.Count;
                newSlots.Add(
                    canonicalOfFirstSlot.TryGetValue(slot, out var canonical)
                        ? canonical
                        : write.CapturedSlots[slot]);
            }

            write.NewSlotOf = newSlotOf;
            write.NewSlots = newSlots.ToArray();
        }

        /// <summary>
        /// Moves every material slot curve of a changed renderer to the
        /// new index of its slot. A slot curve on a grouped slot means
        /// the capture missed a swap, so it throws, except on the first
        /// slot of a swap group, which holds the rewritten curve of the
        /// merged slot. Two renderers on one transform path share their
        /// curves, so their new indices must agree, or it throws. All
        /// old bindings of a clip are removed before the new ones are
        /// set, so a moved curve never overwrites another one.
        /// </summary>
        private static void RemapSlotCurves(
            GameObject avatarRoot,
            CommittedControllerGraphResult graph,
            List<RendererWrite> writes)
        {
            if (graph == null)
            {
                throw new InvalidOperationException(
                    "The merge write needs the animation graph the capture" +
                    " read.");
            }

            var writesOfPath = new Dictionary<string, List<RendererWrite>>(
                StringComparer.Ordinal);
            foreach (var write in writes)
            {
                var path = AnimationUtility.CalculateTransformPath(
                    write.Renderer.transform, avatarRoot.transform);
                if (!writesOfPath.TryGetValue(path, out var list))
                {
                    list = new List<RendererWrite>();
                    writesOfPath.Add(path, list);
                }

                list.Add(write);
            }

            var seen = new HashSet<AnimationClip>();
            foreach (var layer in graph.Layers)
            {
                foreach (var clip in layer.Clips)
                {
                    if (clip == null || !seen.Add(clip))
                    {
                        continue;
                    }

                    RemapClip(clip, writesOfPath);
                }
            }
        }

        private static void RemapClip(
            AnimationClip clip,
            Dictionary<string, List<RendererWrite>> writesOfPath)
        {
            var moves =
                new List<(EditorCurveBinding Old, EditorCurveBinding New,
                    ObjectReferenceKeyframe[] Curve)>();
            foreach (var binding in AnimationUtility
                .GetObjectReferenceCurveBindings(clip))
            {
                if (!writesOfPath.TryGetValue(binding.path, out var writes) ||
                    binding.type == null ||
                    !LiveAnimationObservation.TryParseMaterialSlotBinding(
                        binding.propertyName, out var slot))
                {
                    continue;
                }

                var newSlot = -1;
                foreach (var write in writes)
                {
                    if (!binding.type.IsInstanceOfType(write.Renderer) ||
                        slot >= write.NewSlotOf.Length)
                    {
                        continue;
                    }

                    if (write.GroupedSlots.Contains(slot) && !write.TupleFirstSlots.Contains(slot))
                    {
                        throw new InvalidOperationException(
                            "A material slot curve targets a slot of a" +
                            " merge group that the capture did not mark as" +
                            " swapped.");
                    }

                    if (newSlot >= 0 && newSlot != write.NewSlotOf[slot])
                    {
                        throw new InvalidOperationException(
                            "Two merged renderers on one transform path" +
                            " move the same material slot curve to" +
                            " different slots.");
                    }

                    newSlot = write.NewSlotOf[slot];
                }

                if (newSlot < 0 || newSlot == slot)
                {
                    continue;
                }

                var moved = EditorCurveBinding.PPtrCurve(
                    binding.path,
                    binding.type,
                    MaterialSlotPrefix + newSlot + "]");
                moves.Add((
                    binding,
                    moved,
                    AnimationUtility.GetObjectReferenceCurve(clip, binding)));
            }

            foreach (var move in moves)
            {
                AnimationUtility.SetObjectReferenceCurve(clip, move.Old, null);
            }

            foreach (var move in moves)
            {
                AnimationUtility.SetObjectReferenceCurve(
                    clip, move.New, move.Curve);
            }
        }


        // --- pages and arrays ---------------------------------------------

        /// <summary>
        /// Builds the atlas pages and texture arrays of every generated
        /// group. A group whose build cannot read a source withdraws:
        /// its textures are destroyed, and its uses refuse with
        /// <see cref="MergeUseRefusal.SourceAcquisitionFailed"/>, as do
        /// the uses of each group on another renderer that merges the
        /// same submeshes of the same mesh. A shared group whose draw
        /// order relies on the placement of a withdrawn group withdraws
        /// too, with <see cref="MergeUseRefusal.DrawOrderNotContiguous"/>
        /// (<see cref="MergeGroupPlanner.PlacementOrphans"/>).
        /// <paramref name="kept"/> holds the other groups in plan order.
        /// </summary>
        private static Dictionary<MergeGroupPlan, GroupTextures> BuildRouteTextures(
            AmusePlatformFinishState state,
            MergeAnalysisResult analysis,
            out List<MergeGroupPlan> kept)
        {
            var textures = new Dictionary<MergeGroupPlan, GroupTextures>();
            var withdrawn = new Dictionary<MergeGroupPlan, string>();
            var protectedLevels = analysis.Settings.ProtectedMipLevelCount;
            foreach (var group in analysis.Plan.Groups)
            {
                if (group.Stage != MergeStage.Generated ||
                    (group.AtlasPlan == null && group.Layout.ArrayTextures.Count == 0))
                {
                    continue;
                }

                var built = new GroupTextures();
                textures.Add(group, built);
                string failure;
                try
                {
                    failure = group.AtlasPlan == null
                        ? null
                        : BuildPages(state, analysis, group, protectedLevels, built);
                    if (failure == null)
                    {
                        failure = BuildArrays(state, analysis, group, protectedLevels, built);
                    }
                }
                catch
                {
                    Destroy(state, built);
                    throw;
                }

                if (failure != null)
                {
                    withdrawn.Add(group, failure);
                }
            }

            WithdrawSharedMeshPartners(analysis, withdrawn);
            var groups = analysis.Plan.Groups;
            var dropped = new HashSet<int>();
            for (var g = 0; g < groups.Count; g++)
            {
                if (withdrawn.ContainsKey(groups[g]))
                {
                    dropped.Add(g);
                }
            }

            var orphans = new Dictionary<MergeGroupPlan, string>();
            foreach (var pair in MergeGroupPlanner.PlacementOrphans(analysis.Uses, groups, dropped))
            {
                orphans.Add(groups[pair.Key], pair.Value);
            }

            kept = new List<MergeGroupPlan>();
            foreach (var group in groups)
            {
                var refusal = MergeUseRefusal.SourceAcquisitionFailed;
                if (!withdrawn.TryGetValue(group, out var detail))
                {
                    if (!orphans.TryGetValue(group, out detail))
                    {
                        kept.Add(group);
                        continue;
                    }

                    refusal = MergeUseRefusal.DrawOrderNotContiguous;
                }

                if (textures.TryGetValue(group, out var built))
                {
                    Destroy(state, built);
                    textures.Remove(group);
                }

                foreach (var index in group.UseIndices)
                {
                    var outcome = analysis.AdmittedOutcomes[index];
                    state.RecordMergeUseRefusal(new MergeUseRefusalRecord(
                        outcome.Renderer,
                        outcome.SlotIndex,
                        outcome.Material,
                        refusal,
                        detail));
                }
            }

            return textures;
        }

        /// <summary>
        /// Adds to <paramref name="withdrawn"/> every group on another
        /// renderer that merges the same submeshes of the same mesh as
        /// a withdrawn group, with the same detail.
        /// </summary>
        private static void WithdrawSharedMeshPartners(
            MergeAnalysisResult analysis,
            Dictionary<MergeGroupPlan, string> withdrawn)
        {
            foreach (var pair in new List<KeyValuePair<MergeGroupPlan, string>>(withdrawn))
            {
                foreach (var part in pair.Key.MeshParts)
                {
                    foreach (var group in analysis.Plan.Groups)
                    {
                        if (!withdrawn.ContainsKey(group) &&
                            MergeGroupPlanner.Contains(group.MeshParts, part))
                        {
                            withdrawn.Add(group, pair.Value);
                        }
                    }
                }
            }
        }

        private static void Destroy(AmusePlatformFinishState state, GroupTextures built)
        {
            foreach (var owned in built.Built)
            {
                state.AmuseOwnedObjects.Remove(owned);
                UnityEngine.Object.DestroyImmediate(owned);
            }

            built.Built.Clear();
            built.Bindings.Clear();
        }

        /// <summary>
        /// Builds the main page and every companion page of the group's
        /// atlas plan, in the atlas budget order, as the atlas pass
        /// builds them: each page acquires its own sources through
        /// <see cref="AtlasPass.AcquireSource"/>, builds, passes the page
        /// check and drops its CPU copy. Returns null, or the refusal
        /// detail of a source that changed or could not be read.
        /// </summary>
        private static string BuildPages(
            AmusePlatformFinishState state,
            MergeAnalysisResult analysis,
            MergeGroupPlan group,
            int protectedLevels,
            GroupTextures built)
        {
            var plan = group.AtlasPlan;
            var order = AtlasBudget.BuildOrder(plan);
            var materialOfAtlasUse = new Dictionary<int, Material>();
            foreach (var index in group.UseIndices)
            {
                materialOfAtlasUse.Add(
                    analysis.Uses[index].CaptureOrder,
                    analysis.AdmittedOutcomes[index].Material);
            }

            for (var position = 0; position < order.Count; position++)
            {
                var entry = order[position];
                string property;
                AtlasSamplerFacts sampler;
                if (ReferenceEquals(entry, plan.Pages[0]))
                {
                    property = AtlasRouteTable.LilToonReviewedMainColor.MemberProperty;
                    sampler = plan.Key.Sampler;
                }
                else
                {
                    var companion = CompanionOf(plan, entry);
                    property = companion.Property;
                    sampler = companion.Sampler;
                }

                var ledger = new AtlasByteLedger(
                    AtlasBudget.PredictOrderedPagePeakBytes(
                        order, position, group.AtlasUses, protectedLevels));
                var sources = new Dictionary<int, AtlasSourceImage>();
                foreach (var placement in entry.Placements)
                {
                    if (sources.ContainsKey(placement.SourceTextureInstanceId))
                    {
                        continue;
                    }

                    var atlasUse = group.AtlasUses[placement.UseIndices[0]];
                    var texture = materialOfAtlasUse[atlasUse.CaptureOrder]
                        .GetTexture(property) as Texture2D;
                    if (texture == null ||
                        texture.GetInstanceID() != placement.SourceTextureInstanceId)
                    {
                        return AtlasRefusalDetail.SourceChanged();
                    }

                    if (!AtlasPass.AcquireSource(texture, protectedLevels, out var image))
                    {
                        return AtlasRefusalDetail.SourceReadFailed(texture);
                    }

                    sources.Add(placement.SourceTextureInstanceId, image);
                }

                var page = AtlasPageBuilder.Build(
                    entry, sampler, sources, protectedLevels, ledger);
                page.name = "AMUSE merge page " + property;
                built.Built.Add(page);
                state.AmuseOwnedObjects.Add(page);
                AtlasPass.PageCheck(page, entry, sources, protectedLevels, ledger);
                page.Apply(false, true);
                built.Bindings.Add((property, page));
                if (ReferenceEquals(entry, plan.Pages[0]))
                {
                    foreach (var alias in group.AtlasUses[0].PageAliasProperties)
                    {
                        built.Bindings.Add((alias, page));
                    }
                }
            }

            return null;
        }

        private static AtlasCompanionPage CompanionOf(
            AtlasGroupPlan plan, AtlasPagePlanEntry entry)
        {
            foreach (var companion in plan.CompanionPages)
            {
                if (ReferenceEquals(companion.Entry, entry))
                {
                    return companion;
                }
            }

            throw new InvalidOperationException(
                "An atlas build order entry is neither the main page nor a" +
                " companion page.");
        }

        /// <summary>
        /// Builds one texture array per array texture of the group:
        /// layer k holds the live texture of ID k, which must still be
        /// the captured one. Returns null, or the refusal detail of a
        /// source that changed or could not be read.
        /// </summary>
        private static string BuildArrays(
            AmusePlatformFinishState state,
            MergeAnalysisResult analysis,
            MergeGroupPlan group,
            int protectedLevels,
            GroupTextures built)
        {
            foreach (var property in group.Layout.ArrayTextures)
            {
                var layers = new Texture2D[group.UseIndices.Count];
                foreach (var index in group.UseIndices)
                {
                    var texture = analysis.AdmittedOutcomes[index].Material
                        .GetTexture(property) as Texture2D;
                    if (texture == null ||
                        texture.GetInstanceID() !=
                            analysis.Uses[index].Textures[property].TextureInstanceId)
                    {
                        return AtlasRefusalDetail.SourceChanged();
                    }

                    layers[group.IdOfUse[index]] = texture;
                }

                Texture2DArray array;
                try
                {
                    array = MergeTextureArrayBuilder.Build(
                        layers,
                        Math.Max(1, Math.Min(protectedLevels, layers[0].mipmapCount)));
                }
                catch (MergeTextureArrayBuilder.SourceUnreadableException unreadable)
                {
                    return AtlasRefusalDetail.SourceReadFailed(unreadable.Texture);
                }

                array.name = "AMUSE merge array " + property;
                built.Built.Add(array);
                state.AmuseOwnedObjects.Add(array);
                built.Bindings.Add((property, array));
            }

            return null;
        }

        // --- meshes ---------------------------------------------------------

        /// <summary>
        /// Builds one clone per source mesh and sets it on every
        /// renderer of that mesh. The planner proved that renderers on
        /// one mesh group it the same way and map its atlas regions the
        /// same way, so the first one decides. A renderer with an atlas
        /// group first gets the atlas mesh, which maps the UV0 of each
        /// atlas use onto its page region, and the merge clone is built
        /// from it. The atlas mesh is a step only and goes away. A
        /// clone of a <paramref name="padded"/> mesh gets its UV0 padded,
        /// and a padded renderer that the plan does not write gets a
        /// padded clone that keeps every submesh. Each clone registers
        /// as the replacement of its source mesh, and each replaced mesh
        /// becomes a cleanup candidate. Only an AMUSE-owned one, such as
        /// an alpha separation clone, can be destroyed later.
        /// </summary>
        private static void WriteMeshes(
            AmusePlatformFinishState state,
            MergeAnalysisResult analysis,
            List<RendererWrite> writes,
            Dictionary<Renderer, int> padded,
            List<UnityEngine.Object> replaced,
            HashSet<UnityEngine.Object> keepAlive)
        {
            var registry = ObjectRegistry.ActiveRegistry;
            var cloneOfMesh = new Dictionary<int, (Mesh Clone, string Grouping)>();
            var written = new HashSet<Renderer>();
            foreach (var write in writes)
            {
                var source = UnityRendererGeometryExtractor.SharedMeshOf(
                    write.Renderer);
                var groups = SubmeshGroupsOf(analysis, write, source);
                var ids = IdsOfSubmeshes(analysis, write, source);
                var remaps = AtlasRemapsOf(analysis, write);
                var pad = padded.ContainsKey(write.Renderer);
                var grouping = GroupingText(groups) + "|" +
                               (ids == null ? (pad ? "padded" : "no IDs") : string.Join(",", ids)) +
                               "|" + RemapText(remaps);
                SetClone(
                    state, registry, cloneOfMesh, write.Renderer, source, grouping,
                    () => BuildClone(source, groups, ids, remaps, pad),
                    replaced, keepAlive);
                written.Add(write.Renderer);
            }

            foreach (var pair in padded)
            {
                if (written.Contains(pair.Key))
                {
                    continue;
                }

                var source = UnityRendererGeometryExtractor.SharedMeshOf(pair.Key);
                var groups = new List<IReadOnlyList<int>>(source.subMeshCount);
                for (var submesh = 0; submesh < source.subMeshCount; submesh++)
                {
                    groups.Add(new[] { submesh });
                }

                SetClone(
                    state, registry, cloneOfMesh, pair.Key, source,
                    GroupingText(groups) + "|padded|",
                    () => MergeMeshBuilder.Build(source, groups, null, true),
                    replaced, keepAlive);
            }
        }

        /// <summary>
        /// Sets the clone of <paramref name="source"/> on the renderer,
        /// building and registering it on the first renderer of the
        /// mesh. It throws when another renderer of the mesh asked for
        /// another clone.
        /// </summary>
        private static void SetClone(
            AmusePlatformFinishState state,
            IObjectRegistry registry,
            Dictionary<int, (Mesh Clone, string Grouping)> cloneOfMesh,
            Renderer renderer,
            Mesh source,
            string grouping,
            Func<Mesh> build,
            List<UnityEngine.Object> replaced,
            HashSet<UnityEngine.Object> keepAlive)
        {
            if (cloneOfMesh.TryGetValue(source.GetInstanceID(), out var built))
            {
                if (built.Grouping != grouping)
                {
                    throw new InvalidOperationException(
                        "Two renderers of the merge plan share a mesh" +
                        " and group it differently.");
                }
            }
            else
            {
                built = (build(), grouping);
                cloneOfMesh.Add(source.GetInstanceID(), built);
                state.AmuseOwnedObjects.Add(built.Clone);
                ReplacedObjectCleanup.Register(
                    registry, source, built.Clone, keepAlive);
                replaced.Add(source);
            }

            SetMesh(renderer, built.Clone);
        }

        private static Mesh BuildClone(
            Mesh source,
            IReadOnlyList<IReadOnlyList<int>> groups,
            int[] ids,
            List<AtlasSubmeshRemap> remaps,
            bool pad)
        {
            var padUv0 = pad && ids == null;
            if (remaps.Count == 0)
            {
                return MergeMeshBuilder.Build(source, groups, ids, padUv0);
            }

            var atlasMesh = AtlasMeshBuilder.Build(source, remaps);
            try
            {
                var clone = MergeMeshBuilder.Build(atlasMesh, groups, ids, padUv0);
                clone.name = source.name + " (AMUSE merge)";
                return clone;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(atlasMesh);
            }
        }

        /// <summary>
        /// The atlas map of every submesh of the renderer's atlas
        /// groups: each use's own source rectangle onto its placement on
        /// the main page. A shared group maps only the uses on this
        /// renderer.
        /// </summary>
        private static List<AtlasSubmeshRemap> AtlasRemapsOf(
            MergeAnalysisResult analysis, RendererWrite write)
        {
            var remaps = new List<AtlasSubmeshRemap>();
            foreach (var group in write.Groups)
            {
                if (group.AtlasPlan == null)
                {
                    continue;
                }

                var onRenderer = new HashSet<int>();
                foreach (var index in MembersOn(analysis, group, write))
                {
                    onRenderer.Add(analysis.Uses[index].CaptureOrder);
                }

                var page = group.AtlasPlan.Pages[0];
                foreach (var placement in page.Placements)
                {
                    foreach (var rank in placement.UseIndices)
                    {
                        var atlasUse = group.AtlasUses[rank];
                        if (!onRenderer.Contains(atlasUse.CaptureOrder))
                        {
                            continue;
                        }

                        remaps.Add(new AtlasSubmeshRemap(
                            atlasUse.SubmeshIndex,
                            atlasUse.SourceWidth,
                            atlasUse.SourceHeight,
                            placement.SourceX,
                            placement.SourceY,
                            placement.PageX,
                            placement.PageY,
                            page.Width,
                            page.Height));
                    }
                }
            }

            remaps.Sort((left, right) => left.SubmeshIndex.CompareTo(right.SubmeshIndex));
            return remaps;
        }

        private static string RemapText(List<AtlasSubmeshRemap> remaps)
        {
            var parts = new List<string>(remaps.Count);
            foreach (var remap in remaps)
            {
                parts.Add(string.Join(
                    "/",
                    remap.SubmeshIndex,
                    remap.SourceWidth,
                    remap.SourceHeight,
                    remap.SourceX,
                    remap.SourceY,
                    remap.PageX,
                    remap.PageY,
                    remap.PageWidth,
                    remap.PageHeight));
            }

            return string.Join(";", parts);
        }

        private static string GroupingText(
            IReadOnlyList<IReadOnlyList<int>> groups)
        {
            var parts = new List<string>(groups.Count);
            foreach (var group in groups)
            {
                parts.Add(string.Join(",", group));
            }

            return string.Join(";", parts);
        }

        /// <summary>
        /// The submesh groups of the clone, in new slot order: each
        /// group in the place of its first submesh, every other
        /// submesh alone.
        /// </summary>
        private static IReadOnlyList<IReadOnlyList<int>> SubmeshGroupsOf(
            MergeAnalysisResult analysis,
            RendererWrite write,
            Mesh source)
        {
            var groupOfSubmesh = new Dictionary<int, List<int>>();
            foreach (var group in write.Groups)
            {
                var submeshes = new List<int>();
                foreach (var index in MembersOn(analysis, group, write))
                {
                    submeshes.Add(analysis.Uses[index].SubmeshIndex);
                }

                submeshes.Sort();
                groupOfSubmesh.Add(submeshes[0], submeshes);
            }

            var result = new List<IReadOnlyList<int>>();
            for (var submesh = 0; submesh < source.subMeshCount; submesh++)
            {
                if (groupOfSubmesh.TryGetValue(submesh, out var group))
                {
                    result.Add(group);
                }
                else if (!write.GroupedSlots.Contains(submesh))
                {
                    result.Add(new[] { submesh });
                }
            }

            return result;
        }

        /// <summary>
        /// The material ID of each source submesh, or null when the
        /// renderer has no generated group. A submesh outside every
        /// generated group gets -1: the planner proved that every
        /// material of the renderer is admitted, and an admitted
        /// material reads no ID.
        /// </summary>
        private static int[] IdsOfSubmeshes(
            MergeAnalysisResult analysis,
            RendererWrite write,
            Mesh source)
        {
            int[] ids = null;
            foreach (var group in write.Groups)
            {
                if (group.Stage != MergeStage.Generated)
                {
                    continue;
                }

                if (ids == null)
                {
                    ids = new int[source.subMeshCount];
                    for (var submesh = 0; submesh < ids.Length; submesh++)
                    {
                        ids[submesh] = -1;
                    }
                }

                foreach (var index in MembersOn(analysis, group, write))
                {
                    ids[analysis.Uses[index].SubmeshIndex] = group.IdOfUse[index];
                }
            }

            return ids;
        }


        // --- materials and records -----------------------------------------

        /// <summary>
        /// One generated material per kept generated group, and one per
        /// tuple of a generated swap group. The shader comes from the
        /// store, so groups of one row and layout share it, and every
        /// tuple material of a group draws on it. A material starts as
        /// a copy of the material of the ID 0 use (in its tuple) whose
        /// array textures are cleared, because a 2D texture on an array
        /// property makes Unity log a dimension error on every later
        /// array assignment. It takes the shader, keeps the source
        /// render queue, and binds the group's pages and arrays. Its
        /// table holds each ID's captured values in ID order, from the
        /// swap target evidence of its tuple, and a group whose IDs
        /// differ only in textures has no table. It throws when the
        /// copy loses a keyword, because the header proved that every
        /// ID draws with those keywords.
        /// <paramref name="tupleMaterials"/> holds the material of each
        /// tuple of every kept swap group: the generated ones, or the
        /// existing material of the first use in each tuple of a
        /// canonical swap group. Spec sections 6.5 and 6.9.
        /// </summary>
        private static Dictionary<MergeGroupPlan, Material> BuildGeneratedMaterials(
            AmusePlatformFinishState state,
            MergeAnalysisResult analysis,
            IReadOnlyList<MergeGroupPlan> groups,
            Dictionary<MergeGroupPlan, GroupTextures> textures,
            BuildContext context,
            out Dictionary<MergeGroupPlan, Dictionary<int, Material>> tupleMaterials)
        {
            var generated = new Dictionary<MergeGroupPlan, Material>();
            tupleMaterials = new Dictionary<MergeGroupPlan, Dictionary<int, Material>>();
            foreach (var group in groups)
            {
                var tupleCount = group.Tuples?.TupleCount ?? 1;
                if (group.Stage != MergeStage.Generated)
                {
                    if (group.Tuples != null)
                    {
                        var existing = new Dictionary<int, Material>();
                        for (var tuple = 0; tuple < tupleCount; tuple++)
                        {
                            existing.Add(tuple, TupleSource(analysis, group, tuple));
                        }

                        tupleMaterials.Add(group, existing);
                    }

                    continue;
                }

                var shader = MergeShaderStore.Persist(
                    context,
                    LilToonMergeShaderGenerator.Generate(
                        group.ShaderRowName, group.Layout));
                textures.TryGetValue(group, out var built);
                var byTuple = new Dictionary<int, Material>();
                for (var tuple = 0; tuple < tupleCount; tuple++)
                {
                    byTuple.Add(
                        tuple,
                        NewGeneratedMaterial(
                            state, analysis, group, tuple, TupleSource(analysis, group, tuple), shader, built));
                }

                generated.Add(group, byTuple[0]);
                if (group.Tuples != null)
                {
                    tupleMaterials.Add(group, byTuple);
                }
            }

            return generated;
        }

        /// <summary>
        /// The material of the ID 0 use of the group in one tuple: the
        /// captured slot material in tuple 0, otherwise the swap target.
        /// It throws when a swap target is gone, because the plan read
        /// it in this build.
        /// </summary>
        private static Material TupleSource(MergeAnalysisResult analysis, MergeGroupPlan group, int tuple)
        {
            if (tuple == 0)
            {
                return analysis.AdmittedOutcomes[group.UseIndices[0]].Material;
            }

            var id = group.Tuples.TupleMaterialIdsByUse[0][tuple];
            if (!(EditorUtility.InstanceIDToObject(id) is Material target) || target == null)
            {
                throw new InvalidOperationException(
                    "A swap target of a merge group is gone between the capture and the write.");
            }

            return target;
        }

        private static Material NewGeneratedMaterial(
            AmusePlatformFinishState state,
            MergeAnalysisResult analysis,
            MergeGroupPlan group,
            int tuple,
            Material source,
            Shader shader,
            GroupTextures built)
        {
            var cleared = new Material(source);
            Material material;
            try
            {
                foreach (var property in group.Layout.ArrayTextures)
                {
                    cleared.SetTexture(property, null);
                }

                material = new Material(cleared)
                {
                    name = source.name + " (AMUSE merge)",
                };
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(cleared);
            }

            state.AmuseOwnedObjects.Add(material);
            material.shader = shader;
            material.renderQueue = source.renderQueue;
            if (!SameKeywords(source, material))
            {
                throw new InvalidOperationException(
                    "The generated material lost a keyword of its" +
                    " source material.");
            }

            if (built != null)
            {
                foreach (var (property, texture) in built.Bindings)
                {
                    material.SetTexture(property, texture);
                }
            }

            if (group.Layout.Entries.Count > 0)
            {
                var entries = new List<string>(group.Layout.Entries.Count);
                foreach (var entry in group.Layout.Entries)
                {
                    entries.Add(entry.Property);
                }

                var table = MergeTableTexture.Build(
                    shader, group.Layout, ValuesById(analysis, group, entries, tuple));
                state.AmuseOwnedObjects.Add(table);
                material.SetTexture(LilToonMergeShaderGenerator.TableProperty, table);
            }

            if (group.Layout.PerIdAnimated.Count > 0)
            {
                SetPerIdUniforms(
                    material,
                    group.Layout,
                    ValuesById(analysis, group, group.Layout.PerIdAnimated, tuple));
            }

            return material;
        }

        /// <summary>
        /// The captured value of each property for each ID of the
        /// group, in ID order, in one tuple of a swap group (tuple 0
        /// otherwise).
        /// </summary>
        private static IReadOnlyDictionary<string, MergeValue>[] ValuesById(
            MergeAnalysisResult analysis,
            MergeGroupPlan group,
            IReadOnlyList<string> properties,
            int tuple)
        {
            var valuesById =
                new IReadOnlyDictionary<string, MergeValue>[group.UseIndices.Count];
            for (var position = 0; position < group.UseIndices.Count; position++)
            {
                var index = group.UseIndices[position];
                var use = group.Tuples == null
                    ? analysis.Uses[index]
                    : SwapTupleGroups.EvidenceOf(analysis.Uses[index], group.Tuples, position, tuple);
                if (use == null)
                {
                    throw new InvalidOperationException(
                        "A merge group holds a swap target without evidence.");
                }

                var values = new Dictionary<string, MergeValue>(StringComparer.Ordinal);
                foreach (var property in properties)
                {
                    values.Add(property, MergeGroupPlanner.EntryValueOf(use, property));
                }

                valuesById[group.IdOfUse[index]] = values;
            }

            return valuesById;
        }

        /// <summary>
        /// Rewrites the swap curves of every kept swap group so that its
        /// merged slot swaps between its tuple materials (spec section
        /// 6.9). The one curve goes on the group's old first slot, and
        /// the slot remap that follows moves it to the new index with
        /// every other slot curve, so no moved curve lands on it.
        /// </summary>
        private static void RewriteTupleCurves(
            MergeAnalysisResult analysis,
            List<RendererWrite> writes,
            Dictionary<MergeGroupPlan, Dictionary<int, Material>> tupleMaterials)
        {
            foreach (var write in writes)
            {
                foreach (var group in write.Groups)
                {
                    if (group.Tuples == null)
                    {
                        continue;
                    }

                    var oldSlots = new List<int>(group.UseIndices.Count);
                    foreach (var index in group.UseIndices)
                    {
                        oldSlots.Add(analysis.Uses[index].SlotIndex);
                    }

                    MergeCurveRewrite.RewriteTupleSwaps(
                        analysis.Graph,
                        analysis.Uses[group.UseIndices[0]].RendererPath,
                        write.Renderer.GetType(),
                        oldSlots[0],
                        oldSlots,
                        group.Tuples.TupleMaterialIdsByUse,
                        tupleMaterials[group]);
                }
            }
        }

        /// <summary>
        /// Sets the uniform of each ID of every per-ID animated property
        /// of the layout to that ID's own value. The animator takes each
        /// per-ID default from the material in slot 0, so these values
        /// are what each ID shows whenever no curve writes them, and
        /// what it shows when the animator does not run. The generated
        /// shader declares each uniform in its Properties block, so the
        /// values survive a save. Spec section 6.7.
        /// </summary>
        internal static void SetPerIdUniforms(
            Material material,
            MergeTableLayout layout,
            IReadOnlyList<IReadOnlyDictionary<string, MergeValue>> valuesById)
        {
            if (material == null)
            {
                throw new ArgumentNullException(nameof(material));
            }

            if (layout == null)
            {
                throw new ArgumentNullException(nameof(layout));
            }

            if (valuesById == null || valuesById.Count != layout.IdCount)
            {
                throw new ArgumentException(
                    "The per-ID values need one entry per ID.", nameof(valuesById));
            }

            foreach (var property in layout.PerIdAnimated)
            {
                for (var id = 0; id < layout.IdCount; id++)
                {
                    var name = LilToonMergeShaderGenerator.PerIdName(property, id);
                    if (!material.HasProperty(name))
                    {
                        throw new InvalidOperationException(
                            "The generated material does not declare the" +
                            " per-ID uniform '" + name + "'.");
                    }

                    var value = valuesById[id][property];
                    switch (value.Kind)
                    {
                        case MergeValueKind.Vector:
                            material.SetVector(
                                name, new Vector4(value.X, value.Y, value.Z, value.W));
                            break;
                        case MergeValueKind.Int:
                            material.SetInteger(name, (int)value.X);
                            break;
                        default:
                            material.SetFloat(name, value.X);
                            break;
                    }
                }
            }
        }

        /// <summary>
        /// Duplicates the curves of every per-ID animated property of the
        /// kept generated groups onto its per-ID uniforms, on every
        /// renderer path of the group. A shared group holds a use on
        /// every renderer d4rk is predicted to merge with it, so each of
        /// them gets the copies, and d4rk still finds identical curves
        /// on each (spec section 6.7).
        /// </summary>
        private static void DuplicatePerIdCurves(
            MergeAnalysisResult analysis,
            IReadOnlyList<MergeGroupPlan> kept)
        {
            foreach (var group in kept)
            {
                if (group.Layout == null || group.Layout.PerIdAnimated.Count == 0)
                {
                    continue;
                }

                var paths = new List<string>();
                foreach (var index in group.UseIndices)
                {
                    var path = analysis.Uses[index].RendererPath;
                    if (!paths.Contains(path))
                    {
                        paths.Add(path);
                    }
                }

                foreach (var property in group.Layout.PerIdAnimated)
                {
                    MergeCurveRewrite.DuplicatePerId(
                        analysis.Graph, paths, property, group.Layout.IdCount);
                }
            }
        }

        private static bool SameKeywords(Material left, Material right)
        {
            var leftNames = new HashSet<string>(left.shaderKeywords, StringComparer.Ordinal);
            return leftNames.SetEquals(right.shaderKeywords);
        }

        private static void SetMesh(Renderer renderer, Mesh mesh)
        {
            if (renderer is SkinnedMeshRenderer skinned)
            {
                skinned.sharedMesh = mesh;
                return;
            }

            renderer.GetComponent<MeshFilter>().sharedMesh = mesh;
        }


        /// <summary>
        /// Records one group record per kept group and the merge totals
        /// of the avatar. When a withdrawn group held a fixed cost that
        /// kept groups still need, the first of them holds it instead,
        /// so the totals state the bytes the build adds. Every use of a
        /// shared group saves its draw call only when d4rk merges the
        /// meshes, so it counts as d4rk-dependent.
        /// </summary>
        private static void Record(
            AmusePlatformFinishState state,
            MergeAnalysisResult analysis,
            IReadOnlyList<MergeGroupPlan> kept)
        {
            var paid = new HashSet<string>(StringComparer.Ordinal);
            foreach (var group in kept)
            {
                paid.UnionWith(group.ChargedCosts);
            }

            foreach (var group in kept)
            {
                var uses =
                    new List<(Renderer Renderer, int Slot, Material Material)>();
                foreach (var index in group.UseIndices)
                {
                    var outcome = analysis.AdmittedOutcomes[index];
                    uses.Add((outcome.Renderer, outcome.SlotIndex, outcome.Material));
                }

                var addedBytes = group.AddedBytes;
                foreach (var cost in group.FixedCosts)
                {
                    if (paid.Add(cost.Key))
                    {
                        addedBytes += cost.Bytes;
                    }
                }

                var d4rkDependent = group.Mode == MergeGroupMode.SharedForD4rk;
                state.MergeGroups.Add(new MergeGroupRecord(
                    group.Mode,
                    group.Stage,
                    group.ShaderRowName,
                    uses,
                    group.TextureRoutes,
                    addedBytes,
                    d4rkDependent));
                state.MergedUseCount += group.UseIndices.Count;
                state.MergeAddedBytes += addedBytes;
                if (d4rkDependent)
                {
                    state.D4rkDependentUseCount += group.UseIndices.Count;
                }
            }
        }
    }
}
