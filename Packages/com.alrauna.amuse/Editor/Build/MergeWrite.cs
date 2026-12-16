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
    /// touched renderer against the capture, build the generated
    /// materials, then remap the material slot curves, then set the
    /// meshes and the slot arrays. Spec sections 6.1, 6.3, 6.5 and 6.8.
    /// <para>
    /// A canonical group draws with the material of its first use in
    /// capture order. No material is copied or changed. A generated
    /// group draws with a new material: a copy of the material of its
    /// ID 0 use that takes the generated shader of its row and layout,
    /// and a table texture that holds each ID's values. The copy keeps
    /// every equal value, the keywords, the render queue and the
    /// override tags such as <c>VRCFallback</c>. The state owns the
    /// material and its table. Renderers that share one source mesh
    /// get one shared clone. The source mesh never changes. The clone
    /// of a renderer with a generated group carries each submesh's ID
    /// in UV0.zw. Each clone registers as the replacement of its
    /// source mesh with the NDMF object registry, and the state owns
    /// it. A replaced mesh that AMUSE owns, such as an alpha separation
    /// clone, is destroyed once no renderer and no curve holds it, as
    /// the atlas write does.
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

            var writes = CollectWrites(analysis);
            foreach (var write in writes)
            {
                Revalidate(write);
            }

            var generated = BuildGeneratedMaterials(state, analysis, context);
            foreach (var write in writes)
            {
                PlanSlots(analysis, write, generated);
            }

            RemapSlotCurves(context.AvatarRootObject, analysis.Graph, writes);
            var replaced = new List<UnityEngine.Object>();
            var keepAlive = new HashSet<UnityEngine.Object>();
            WriteMeshes(state, analysis, writes, replaced, keepAlive);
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
            Record(state, analysis);
        }

        /// <summary>
        /// One write per renderer that holds a group, in capture order,
        /// with the captured slot array of every outcome of that
        /// renderer.
        /// </summary>
        private static List<RendererWrite> CollectWrites(
            MergeAnalysisResult analysis)
        {
            var writes = new List<RendererWrite>();
            var writeOf = new Dictionary<Renderer, RendererWrite>();
            foreach (var group in analysis.Plan.Groups)
            {
                if (group.Mode != MergeGroupMode.WithinRenderer)
                {
                    throw new InvalidOperationException(
                        "The merge write builds groups inside one renderer" +
                        " only.");
                }

                var renderer =
                    analysis.AdmittedOutcomes[group.UseIndices[0]].Renderer;
                if (!writeOf.TryGetValue(renderer, out var write))
                {
                    write = new RendererWrite(
                        renderer,
                        analysis.Uses[group.UseIndices[0]].MeshInstanceId);
                    writeOf.Add(renderer, write);
                    writes.Add(write);
                }

                foreach (var index in group.UseIndices)
                {
                    if (analysis.AdmittedOutcomes[index].Renderer != renderer)
                    {
                        throw new InvalidOperationException(
                            "A within-renderer merge group spans two" +
                            " renderers.");
                    }
                }

                write.Groups.Add(group);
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
                CaptureOrderOf(analysis, left).CompareTo(
                    CaptureOrderOf(analysis, right)));
            return writes;
        }

        private static int CaptureOrderOf(
            MergeAnalysisResult analysis, RendererWrite write)
        {
            return analysis.Uses[write.Groups[0].UseIndices[0]].CaptureOrder;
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
        /// slot. A group takes the place of its first slot. A canonical
        /// group draws with the material of its first use in capture
        /// order, and a generated group with its generated material.
        /// Every other slot keeps its material and moves up past the
        /// slots that groups absorbed. A slot index is its submesh index
        /// for every grouped use, because the capture refuses a slot
        /// that shares a submesh.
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
                var members = group.UseIndices;
                var firstSlot = int.MaxValue;
                var canonicalUse = members[0];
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
                    if (use.CaptureOrder <
                        analysis.Uses[canonicalUse].CaptureOrder)
                    {
                        canonicalUse = index;
                    }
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
        /// the capture missed a swap, so it throws. Two renderers on one
        /// transform path share their curves, so their new indices must
        /// agree, or it throws. All old bindings of a clip are removed
        /// before the new ones are set, so a moved curve never
        /// overwrites another one.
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

                    if (write.GroupedSlots.Contains(slot))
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

        /// <summary>
        /// Builds one clone per source mesh and sets it on every
        /// renderer of that mesh. The planner proved that renderers on
        /// one mesh group it the same way, so the first one decides.
        /// Each clone registers as the replacement of its source mesh,
        /// and each replaced mesh becomes a cleanup candidate. Only an
        /// AMUSE-owned one, such as an alpha separation clone, can be
        /// destroyed later.
        /// </summary>
        private static void WriteMeshes(
            AmusePlatformFinishState state,
            MergeAnalysisResult analysis,
            List<RendererWrite> writes,
            List<UnityEngine.Object> replaced,
            HashSet<UnityEngine.Object> keepAlive)
        {
            var registry = ObjectRegistry.ActiveRegistry;
            var cloneOfMesh = new Dictionary<int, (Mesh Clone, string Grouping)>();
            foreach (var write in writes)
            {
                var source = UnityRendererGeometryExtractor.SharedMeshOf(
                    write.Renderer);
                var groups = SubmeshGroupsOf(analysis, write, source);
                var ids = IdsOfSubmeshes(analysis, write, source);
                var grouping = GroupingText(groups) + "|" +
                               (ids == null ? "no IDs" : string.Join(",", ids));
                if (cloneOfMesh.TryGetValue(write.MeshInstanceId, out var built))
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
                    built = (MergeMeshBuilder.Build(source, groups, ids), grouping);
                    cloneOfMesh.Add(write.MeshInstanceId, built);
                    state.AmuseOwnedObjects.Add(built.Clone);
                    ReplacedObjectCleanup.Register(
                        registry, source, built.Clone, keepAlive);
                    replaced.Add(source);
                }

                SetMesh(write.Renderer, built.Clone);
            }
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
                foreach (var index in group.UseIndices)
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

                foreach (var index in group.UseIndices)
                {
                    ids[analysis.Uses[index].SubmeshIndex] = group.IdOfUse[index];
                }
            }

            return ids;
        }

        /// <summary>
        /// One generated material per generated group. The shader comes
        /// from the store, so groups of one row and layout share it. The
        /// material starts as a copy of the material of the ID 0 use,
        /// takes the shader and keeps the source render queue. The table
        /// holds each ID's captured values in ID order. It throws when
        /// the copy loses a keyword, because the header proved that
        /// every ID draws with those keywords.
        /// </summary>
        private static Dictionary<MergeGroupPlan, Material> BuildGeneratedMaterials(
            AmusePlatformFinishState state,
            MergeAnalysisResult analysis,
            BuildContext context)
        {
            var generated = new Dictionary<MergeGroupPlan, Material>();
            foreach (var group in analysis.Plan.Groups)
            {
                if (group.Stage != MergeStage.Generated)
                {
                    continue;
                }

                if (group.Layout.ArrayTextures.Count > 0 ||
                    group.Layout.PerIdAnimated.Count > 0)
                {
                    throw new InvalidOperationException(
                        "The merge write builds table entries only.");
                }

                var valuesById =
                    new IReadOnlyDictionary<string, MergeValue>[group.UseIndices.Count];
                foreach (var index in group.UseIndices)
                {
                    valuesById[group.IdOfUse[index]] = analysis.Uses[index].TableValues;
                }

                var source = analysis.AdmittedOutcomes[group.UseIndices[0]].Material;
                var shader = MergeShaderStore.Persist(
                    context,
                    LilToonMergeShaderGenerator.Generate(
                        group.ShaderRowName, group.Layout));
                var material = new Material(source)
                {
                    name = source.name + " (AMUSE merge)",
                };
                state.AmuseOwnedObjects.Add(material);
                material.shader = shader;
                material.renderQueue = source.renderQueue;
                if (!SameKeywords(source, material))
                {
                    throw new InvalidOperationException(
                        "The generated material lost a keyword of its" +
                        " source material.");
                }

                var table = MergeTableTexture.Build(shader, group.Layout, valuesById);
                state.AmuseOwnedObjects.Add(table);
                material.SetTexture(LilToonMergeShaderGenerator.TableProperty, table);
                generated.Add(group, material);
            }

            return generated;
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
        /// Records one group record per kept group and the merge
        /// totals of the avatar.
        /// </summary>
        private static void Record(
            AmusePlatformFinishState state,
            MergeAnalysisResult analysis)
        {
            foreach (var group in analysis.Plan.Groups)
            {
                var uses =
                    new List<(Renderer Renderer, int Slot, Material Material)>();
                foreach (var index in group.UseIndices)
                {
                    var outcome = analysis.AdmittedOutcomes[index];
                    uses.Add((outcome.Renderer, outcome.SlotIndex, outcome.Material));
                }

                state.MergeGroups.Add(new MergeGroupRecord(
                    group.Mode,
                    group.Stage,
                    group.ShaderRowName,
                    uses,
                    group.TextureRoutes,
                    group.AddedBytes,
                    d4rkDependent: false));
                state.MergedUseCount += group.UseIndices.Count;
                state.MergeAddedBytes += group.AddedBytes;
            }
        }
    }
}
