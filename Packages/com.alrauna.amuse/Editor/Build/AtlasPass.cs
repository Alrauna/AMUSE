using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Core;
using Alrauna.Amuse.Editor.Core.Atlas;
using Alrauna.Amuse.Editor.Core.Evidence;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.Host;
using nadena.dev.ndmf;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Build
{
    /// <summary>
    /// The sixth AMUSE pass. It reads the shared gate verdict the
    /// barrier recorded and applies every avatar-scope atlas gate,
    /// naming each refusal. The pass never reads
    /// <see cref="AmusePlatformFinishState.Separation"/>, because an
    /// atlas page reads materials, not the alpha proof plan.
    /// Behind the gates it runs the atlas path of Milestone 2: it
    /// captures one use per renderer slot, builds one page per
    /// admitted group, and writes the outputs it changed.
    /// <para>
    /// The check order below is part of the contract. The settings
    /// gates run before the target gate, so a wrong setting names
    /// itself on every machine, and the once-only guard runs first so
    /// a double registration can never report twice.
    /// </para>
    /// </summary>
    internal static class AtlasPass
    {
        internal const string PassName = "AMUSE atlas";

        /// <summary>
        /// The output check of each built page. Production runs
        /// <see cref="AtlasPageCheck.Verify"/>. The pass calls this
        /// seam between the page build and the read only close, so a
        /// test can inject a failure and restore the default in its
        /// teardown.
        /// </summary>
        internal static Action<Texture2D, AtlasPagePlanEntry,
            IReadOnlyDictionary<int, AtlasSourceImage>, int,
            AtlasByteLedger> PageCheck = AtlasPageCheck.Verify;

        /// <summary>
        /// The acquisition step of each distinct source. Production
        /// runs <see cref="AcquireThroughStreamingEvidence"/>. The
        /// pass calls this seam, so a test can inject a failure and
        /// restore the default in its teardown.
        /// </summary>
        internal static AtlasSourceAcquisition AcquireSource =
            AcquireThroughStreamingEvidence;

        internal delegate bool AtlasSourceAcquisition(
            Texture2D source,
            int protectedMipLevelCount,
            out AtlasSourceImage image);

        internal static bool AcquireThroughStreamingEvidence(
            Texture2D source,
            int protectedMipLevelCount,
            out AtlasSourceImage image)
        {
            // Do not trust a residency observation for streaming inputs. Non-streaming
            // uncompressed levels can be copied directly, without an import roundtrip.
            if (!source.streamingMipmaps && (source.format == TextureFormat.RGB24 || source.format == TextureFormat.RGBA32) &&
                AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(source)) is TextureImporter importer &&
                !EditorUtility.IsDirty(importer) && AtlasSourceImage.ReadResident(source, protectedMipLevelCount, out image))
                return true;
            return UnityStreamingTextureEvidence.TryAcquireAtlasSource(
                source, protectedMipLevelCount, out image, out _);
        }

        internal static void Execute(BuildContext context)
        {
            if (context == null)
            {
                throw new ArgumentNullException(nameof(context));
            }

            var state = context.GetState<AmusePlatformFinishState>();
            if (state.HasAtlasExecuted)
            {
                throw new InvalidOperationException(
                    "AMUSE atlas pass executed more than once.");
            }

            state.HasAtlasExecuted = true;

            // The barrier owns every shared report. This pass runs
            // only behind it, so a missing lifecycle verdict is a
            // caller defect, not a refusal.
            if (state.Lifecycle == null)
            {
                throw new InvalidOperationException(
                    "AMUSE atlas pass ran before the barrier pass.");
            }

            var optimizer = AmusePlatformFinishPass.ActivatedOptimizer(
                context);
            if (optimizer == null)
            {
                return;
            }

            ExecuteAtlas(context, state, optimizer);
        }

        /// <summary>
        /// The atlas path behind the shared gates: the switch, the
        /// barrier verdict, the avatar gate, then the run and its
        /// reports. Each early return leaves the avatar unchanged by
        /// this pass.
        /// </summary>
        private static void ExecuteAtlas(
            BuildContext context,
            AmusePlatformFinishState state,
            Alrauna.Amuse.Runtime.AmuseAvatarOptimizer optimizer)
        {
            if (!optimizer.AtlasingEnabled && !SurfaceOffers.Standalone(optimizer))
            {
                return;
            }

            if (!state.SharedGatesPassed)
            {
                // The barrier already reported the cause.
                return;
            }

            var gate = AvatarGate(
                optimizer, AmusePlatformFinishPlugin.ActiveBuildTarget());
            if (optimizer.AtlasingEnabled && gate != AtlasUseRefusal.None)
            {
                Refuse(context, state, gate);
                if (!SurfaceOffers.Standalone(optimizer)) return;
            }

            state.ReachedAtlasAnalysis = optimizer.AtlasingEnabled && gate == AtlasUseRefusal.None;
            var pending = new List<UnityEngine.Object>();
            try
            {
                Run(context, state, optimizer, pending);
            }
            catch
            {
                state.GeneratedPages = null;
                state.AtlasFailed = true;
                foreach (var item in pending)
                {
                    state.AmuseOwnedObjects.Remove(item);
                    UnityEngine.Object.DestroyImmediate(item);
                }
                if (state.AtlasAdmittedUseCount == 0)
                {
                    state.AtlasPageSets.Clear();
                    state.AtlasPageCount = 0;
                }
                throw;
            }
            foreach (var line in state.ParameterLines) AmuseReports.NativeLine(context.AvatarRootObject, line);
            if (state.ReachedAtlasAnalysis) Report(context, state);
        }

        /// <summary>
        /// The avatar-scope settings and target gates, in contract
        /// order: the maximum page size, the protected mip level count,
        /// then the build target. It returns the first cause, or
        /// <see cref="AtlasUseRefusal.None"/>. The inspector view calls
        /// the same gate, so both name the same cause.
        /// </summary>
        internal static AtlasUseRefusal AvatarGate(
            Alrauna.Amuse.Runtime.AmuseAvatarOptimizer optimizer,
            BuildTarget target)
        {
            if (optimizer.MaximumAtlasPageSize < 1 ||
                optimizer.MaximumAtlasPageSize >
                    Alrauna.Amuse.Runtime.AmuseAvatarOptimizer
                        .MaximumAtlasPageSizeLimit)
            {
                return AtlasUseRefusal.MaximumPageSizeOutOfRange;
            }

            if (optimizer.ProtectedMipLevelCount < 1 ||
                optimizer.ProtectedMipLevelCount >
                    Alrauna.Amuse.Runtime.AmuseAvatarOptimizer
                        .MaximumProtectedMipLevelCount)
            {
                return AtlasUseRefusal.ProtectedMipLevelCountOutOfRange;
            }

            if (!MaterialSelection.Valid(optimizer)) return AtlasUseRefusal.SelectionOutOfRange;

            if (target != PlatformAlphaSamplingPolicy.DesktopTarget)
            {
                return AtlasUseRefusal.UnsupportedBuildTarget;
            }

            return AtlasUseRefusal.None;
        }

        /// <summary>
        /// The atlas path after the analysis point: capture one use
        /// per renderer slot, record every refusal, plan the groups,
        /// admit them against the budget, build one page at a time,
        /// assemble one mesh per touched renderer, then write.
        /// </summary>
        private static void Run(
            BuildContext context,
            AmusePlatformFinishState state,
            Alrauna.Amuse.Runtime.AmuseAvatarOptimizer optimizer, List<UnityEngine.Object> pending)
        {
            var outputs = Prepare(context.AvatarRootObject, state, optimizer, pending, AcquireSource, out var liveGraph, context: context);
            if (outputs == null) return;
            pending.Clear(); // From here the outputs may be live on the avatar.
            AtlasWrite.Apply(state, outputs, ReplacedObjectCleanup.CurveReferencedObjects(liveGraph));
        }

        // Interactive inspection supplies a read-only acquisition path and
        // consumes only one selected page set. Only Run may commit outputs.
        internal static List<AtlasRendererOutput> Prepare(GameObject avatarRoot, AmusePlatformFinishState state,
            SurfaceOptions optimizer, List<UnityEngine.Object> pending,
            AtlasSourceAcquisition acquire, out CommittedControllerGraphResult liveGraph, int onlyGroup = -1, BuildContext context = null)
        {
            liveGraph = null;

            // E1: the graph is enumerated again after the animator
            // scope closed, exactly as the window close does, because
            // the stored structural graph predates the curves that
            // alpha apply added.
            var bindings = state.AnimatorBindings;
            var graph = bindings == null
                ? null
                : CommittedControllerGraph.Enumerate(avatarRoot, bindings);

            var inputs = optimizer.Inputs;
            var pageSize = optimizer.MaximumAtlasPageSize;
            var mipCount = optimizer.ProtectedMipLevelCount;
            bool pagesEnabled = optimizer.AtlasingEnabled && optimizer.PagesAllowed;
            var select = AtlasAnalysis.Capture(
                avatarRoot,
                graph,
                bindings,
                pageSize,
                mipCount,
                AtlasBudgetLimits.Provider(), state.Lifecycle?.BuildPath ?? AmuseBuildPath.NonPlayNdmfBuild, pagesEnabled, optimizer);
            var analysis = select(null);
            var path = state.Lifecycle?.BuildPath ?? AmuseBuildPath.NonPlayNdmfBuild;
            var d4rk = analysis.Recipes.Count == 0 && analysis.ParameterOffers.Count == 0 && analysis.Parameters.SelectedBatches.Count == 0 ? null : SurfaceOffers.D4rkInputs(avatarRoot, bindings, path);
            var missingProgram = new HashSet<int>();
            state.AtlasSlotCount = analysis.Outcomes.Count;
            if (analysis.AddedBytes == 0)
            {
                foreach (var refusal in analysis.Refusals) state.RecordAtlasUseRefusal(refusal);
                ReportSettings();
                return null;
            }

            var uses = analysis.Uses;
            var admittedOutcomes = analysis.AdmittedOutcomes;
            var plans = analysis.Plans;

            // The first live outcome of each distinct source resolves
            // the source texture at acquisition time: the member
            // property for a main source, the route property for a
            // companion source.
            var mainSourceById =
                new Dictionary<int, (AtlasUseOutcome Outcome, string Property)>();
            var companionSourceById =
                new Dictionary<int, (AtlasUseOutcome Outcome, string Property)>();
            for (var index = 0; index < admittedOutcomes.Count; index++)
            {
                var id = uses[index].PreparedSourceId;
                if (!mainSourceById.ContainsKey(id))
                {
                    mainSourceById.Add(
                        id, (admittedOutcomes[index], MemberProperty));
                }

                foreach (var companion in uses[index].Companions)
                {
                    if (!companionSourceById.ContainsKey(
                            companion.PreparedSourceId))
                    {
                        companionSourceById.Add(
                            companion.PreparedSourceId,
                            (admittedOutcomes[index], companion.Property));
                    }
                }
            }

            // The outputs are captured before any page is built.
            var outputs = new List<AtlasRendererOutput>();
            var outputsByRenderer =
                new Dictionary<Renderer, AtlasRendererOutput>();
            foreach (var slot in admittedOutcomes) Snapshot(slot.Renderer);
            foreach (var item in analysis.ParameterOffers.Values)
                foreach (int order in item.Orders) Snapshot(analysis.Parameters.Slots[order].Renderer);
            foreach (var batch in analysis.Parameters.Batches.Values)
                foreach (var renderer in batch.Renderers) Snapshot(renderer);

            void Snapshot(Renderer renderer)
            {
                if (outputsByRenderer.ContainsKey(renderer)) return;
                var output = new AtlasRendererOutput(avatarRoot, renderer);
                outputs.Add(output);
                outputsByRenderer.Add(renderer, output);
            }

            var pageMaterialByUse = new Dictionary<int, Material>();
            var remapByUse = new Dictionary<int, AtlasSubmeshRemap>();
            var guard = new AtlasInputGuard(analysis);
            var prepared = new Dictionary<int, List<UnityEngine.Object>>();
            var programs = new Dictionary<int, MergeShaderSource>();
            SurfacePage generator = null;
            var errors = new Dictionary<int, double>();
            var failures = new Dictionary<(Renderer, int), AtlasUseRefusalRecord>();
            var withdrawn = new HashSet<int>();
            var tables = new Dictionary<int, Texture2D>();
            var standalone = new Dictionary<int, Material>();
            bool Requested(int group) => onlyGroup < 0 || onlyGroup == group;
            while (true)
            {
                bool retry = false;
                if (context != null)
                foreach (var batch in analysis.Parameters.SelectedBatches)
                {
                    var animation = batch.Animation;
                    if (animation == null || !animation.RequiresPatch || animation.Clips.All(clip => MergeCurvePatch.Owned(context, graph, clip))) continue;
                    if (!withdrawn.Add(batch.Id)) throw new InvalidOperationException("A withdrawn clip was selected again.");
                    retry = true;
                }
                for (int group = 0; group < plans.Count; group++)
                {
                    if (analysis.Verdicts[group].Refusal != AtlasUseRefusal.None || prepared.ContainsKey(group) ||
                        onlyGroup >= 0 && group != onlyGroup || plans[group].AdmittedUseIndices.Count == 0) continue;
                    var built = BuildGroup(state, acquire, analysis, mainSourceById, companionSourceById,
                        group, mipCount, pageMaterialByUse, remapByUse, failures, optimizer._allowRecompression, errors, programs, ref generator);
                    if (built != null)
                    {
                        prepared.Add(group, built);
                        pending.AddRange(built);
                    }
                    else if (onlyGroup < 0)
                    {
                        // Each retry permanently removes at least one proposal.
                        withdrawn.Add(group);
                        if (analysis.ParameterOffers.TryGetValue(group, out var rejected) && !programs.ContainsKey(group))
                            missingProgram.UnionWith(rejected.Orders);
                        programs.Remove(group);
                        retry = true;
                    }
                }
                foreach (var item in analysis.Parameters.Winners)
                {
                    if (!Requested(item.Group) || withdrawn.Contains(item.Group)) continue;
                    if (item.PageIndex < 0 && !programs.ContainsKey(item.Group))
                    {
                        if (!(generator ??= new SurfacePage()).TryProgram(analysis, item.Group, out var program))
                        {
                            if (onlyGroup >= 0) return null;
                            withdrawn.Add(item.Group);
                            missingProgram.UnionWith(item.Orders);
                            retry = true;
                            continue;
                        }
                        programs.Add(item.Group, program);
                    }
                    if (!item.HasTable || !programs.ContainsKey(item.Group)) continue;
                    int id = analysis.Parameters.Resources[item.Group];
                    if (tables.ContainsKey(id)) continue;
                    if (!item.Pixels.TryCreateParameters(out var table))
                    {
                        if (onlyGroup >= 0) return null;
                        withdrawn.Add(item.Group);
                        retry = true;
                        continue;
                    }
                    tables.Add(id, table);
                    state.AmuseOwnedObjects.Add(table);
                    pending.Add(table);
                }
                if (!retry) break;
                if (inputs != optimizer.Inputs)
                    throw new InvalidOperationException("Atlas permissions changed during preparation.");
                analysis = select(withdrawn);
                foreach (int group in programs.Keys.Where(g => g >= plans.Count && !analysis.Parameters.Selected.Contains(g)).ToArray())
                    programs.Remove(group);
                var retainedTables = new HashSet<int>(analysis.Parameters.Selected.Where(g => analysis.ParameterOffers[g].HasTable).Select(g => analysis.Parameters.Resources[g]));
                foreach (int id in tables.Keys.Where(id => !retainedTables.Contains(id)).ToArray())
                {
                    var table = tables[id];
                    tables.Remove(id);
                    pending.Remove(table);
                    state.AmuseOwnedObjects.Remove(table);
                    UnityEngine.Object.DestroyImmediate(table);
                }
                // The best surviving combination need not include every earlier winner.
                for (int group = 0; group < plans.Count; group++)
                {
                    if (analysis.Verdicts[group].Refusal == AtlasUseRefusal.None ||
                        !prepared.TryGetValue(group, out var built)) continue;
                    foreach (var item in built)
                    {
                        pending.Remove(item);
                        state.AmuseOwnedObjects.Remove(item);
                        UnityEngine.Object.DestroyImmediate(item);
                    }
                    foreach (int index in plans[group].AdmittedUseIndices)
                    {
                        pageMaterialByUse.Remove(index);
                        remapByUse.Remove(index);
                    }
                    state.AtlasPageCount -= plans[group].Pages.Count;
                    prepared.Remove(group);
                    programs.Remove(group);
                }
            }
            // Import every program before binding anything. Import callbacks may
            // touch live inputs. No partially bound material is ever published.
            var black = new Dictionary<int, Texture2D>();
            var shaders = new Dictionary<int, Shader>();
            foreach (var pair in programs)
            {
                var shader = MergeShaderStore.Persist(context, pair.Value);
                if (!EditorUtility.IsPersistent(shader) && state.AmuseOwnedObjects.Add(shader)) pending.Add(shader);
                shaders.Add(pair.Key, shader);
            }
            foreach (var pair in programs)
            {
                int group = pair.Key;
                var shader = shaders[group];
                if (analysis.ParameterOffers.TryGetValue(group, out var item))
                {
                    var representative = item.Animation?.Sources[item.Tuple][0].Material ?? analysis.Parameters.Slots[item.Orders[0]].Material;
                    Material output;
                    if (item.PageIndex < 0)
                    {
                        output = new Material(representative) { name = "AMUSE mapped settings " + group };
                        state.AmuseOwnedObjects.Add(output);
                        pending.Add(output);
                        standalone.Add(group, output);
                    }
                    else output = pageMaterialByUse[plans[group].AdmittedUseIndices[0]];
                    SurfacePage.BindParameters(output, representative, shader, pair.Value, item,
                        item.HasTable ? tables[analysis.Parameters.Resources[group]] : null);
                    SurfacePage.BindInputs(output, item, analysis.Parameters.Slots, optimizer.ArrayTexture);
                    if (item.Images?.Simplified.Contains("_BumpMap") == true) output.SetTexture("_BumpMap", null);
                    if (item.Images?.Simplified.Contains("_EmissionMap") == true)
                    {
                        int isolation = analysis.Policies[item.Orders[0]].IsolatedGroup;
                        if (!black.TryGetValue(isolation, out var neutral))
                        {
                            neutral = new Texture2D(1, 1, TextureFormat.RGBA32, false, true) { name = "AMUSE fallback emission" };
                            pending.Add(neutral);
                            state.AmuseOwnedObjects.Add(neutral);
                            neutral.SetPixel(0, 0, Color.black);
                            neutral.Apply(false);
                            if (!neutral.GetPixel(0, 0).Equals(Color.black)) throw new InvalidOperationException("Fallback image changed.");
                            black.Add(isolation, neutral);
                        }
                        output.SetTexture("_EmissionMap", neutral);
                    }
                    MergeShaderStore.Validate(output, pair.Value);
                    if ((item.Changes & SurfaceRecipe.Routes) != 0)
                        SurfacePage.Bind(analysis, group, output, shader, pair.Value);
                }
                else SurfacePage.Bind(analysis, group, pageMaterialByUse[plans[group].AdmittedUseIndices[0]], shader, pair.Value);
                if (context != null && !errors.ContainsKey(group)) errors.Add(group, 0);
            }
            var swapOnly = new HashSet<int>();
            foreach (var item in analysis.Parameters.Winners)
            {
                if (item.Animation == null || !Requested(item.Group)) continue;
                item.Animation.Prepared[item.Tuple] = item.PageIndex < 0 ? standalone[item.Group] :
                    pageMaterialByUse[plans[item.Group].AdmittedUseIndices[0]];
                if (item.SwapOnly && item.PageIndex >= 0) swapOnly.UnionWith(plans[item.Group].AdmittedUseIndices);
            }
            for (int group = 0; group < plans.Count; group++)
                if (prepared.ContainsKey(group)) state.AtlasPageSets.Add(AtlasAnalysis.PageSetOf(analysis, group, errors.TryGetValue(group, out var worst) ? worst : (double?)null));
            foreach (var refusal in analysis.Refusals)
                state.RecordAtlasUseRefusal(failures.TryGetValue((refusal.Renderer, refusal.Slot), out var failed)
                    ? failed : refusal);

            void ReportSettings()
            {
                if (context == null) return;
                state.ParameterLines = ParameterOffers.Lines(analysis.Parameters, true, missingProgram).ToArray();
            }
            if (pageMaterialByUse.Count == 0 && standalone.Count == 0 && analysis.Parameters.SelectedBatches.Count == 0)
            {
                ReportSettings();
                return null;
            }
            for (int i = 0; i < analysis.Outcomes.Count; i++)
            {
                var outcome = analysis.Outcomes[i];
                if (!analysis.Policies[i].Allows(Exclusion.Atlas) &&
                    outputsByRenderer.TryGetValue(outcome.Renderer, out var output))
                    output.KeepOriginalIndices = true;
            }

            bool needsPage = pageMaterialByUse.Count != 0;
            bool needsMapping = tables.Count != 0;
            if (!optimizer.Present || optimizer.AmuseDisabled || needsPage && (!optimizer.AtlasingEnabled || !pagesEnabled) ||
                needsMapping && !SurfaceOffers.MappingEnabled(optimizer) ||
                inputs != optimizer.Inputs)
                throw new InvalidOperationException("Atlas permissions changed during preparation.");
            liveGraph = CommittedControllerGraph.Enumerate(avatarRoot, bindings);
            if (liveGraph.Refusal != AvatarAnimationRefusal.None)
                throw new InvalidOperationException("The atlas animation graph changed during preparation.");
            if (pagesEnabled) VerifySlotOrder(avatarRoot, analysis.Outcomes);
            analysis.Policies.Revalidate(state.ArtistPolicy.Capture(avatarRoot, liveGraph));
            guard.Verify(avatarRoot, liveGraph, bindings, mipCount, analysis, pageMaterialByUse.Keys, onlyGroup);
            if (d4rk != null && d4rk != SurfaceOffers.D4rkInputs(avatarRoot, bindings, path))
                throw new InvalidOperationException("The downstream optimizer changed during atlas preparation.");
            var assigned = new Dictionary<int, (int Slot, Material Material, AtlasSubmeshRemap Remap)>();
            var widened = new HashSet<Renderer>();
            foreach (var pair in pageMaterialByUse)
            {
                if (swapOnly.Contains(pair.Key)) continue;
                var use = uses[pair.Key];
                Assign(use.CaptureOrder, admittedOutcomes[pair.Key].Renderer, use.SlotIndex, pair.Value, remapByUse[pair.Key]);
            }
            foreach (var pair in standalone)
            {
                var item = analysis.ParameterOffers[pair.Key];
                if (item.SwapOnly) continue;
                foreach (int order in item.Orders)
                {
                    var slot = analysis.Parameters.Slots[order];
                    Assign(order, slot.Renderer, slot.SlotIndex, pair.Value,
                        new AtlasSubmeshRemap(slot.Use.SubmeshIndex, item.Program.PartByOrder[order]));
                }
            }
            void Assign(int order, Renderer renderer, int slot, Material material, AtlasSubmeshRemap remap)
            {
                assigned.Add(order, (slot, material, remap));
                outputsByRenderer[renderer].Orders.Add(order);
                if (remap.ParameterRow >= 0) widened.Add(renderer);
                state.ArtistPolicy.RememberGroup(renderer, slot, analysis.Policies[order]);
            }
            bool joining = onlyGroup < 0 && analysis.Parameters.SelectedBatches.Count != 0;
            D4rkCapture downstream = null;
            if (joining || widened.Count != 0)
            {
                downstream = MergePass.CaptureD4rk(avatarRoot, bindings, path);
                var renderers = avatarRoot.GetComponentsInChildren<Renderer>(true);
                bool compatible = joining
                    ? RendererJoinOffers.SamePrediction(downstream, analysis.Parameters.SelectedBatches, renderers, widened)
                    : ParameterOffers.SamePrediction(downstream, renderers, widened);
                if (!compatible) throw new InvalidOperationException("The selected outputs changed the predicted renderer groups.");
            }
            foreach (var output in outputs)
            {
                AssembleOutput(state, output, assigned);
                if (output.NewMesh != null) pending.Add(output.NewMesh);
            }
            state.AtlasedSlots = new HashSet<int>(assigned.Keys);
            if (joining)
            {
                state.PreparedBatches = new PreparedRendererBatches(state, analysis, outputsByRenderer, pending, optimizer, downstream);
                state.AtlasedSlots.UnionWith(state.PreparedBatches.Orders);
                var participants = new HashSet<Renderer>(analysis.Parameters.SelectedBatches.SelectMany(b => b.Renderers));
                outputs.RemoveAll(o => participants.Contains(o.Renderer));
            }
            // A withdrawn page set consumes no budget. Charge only the
            // surviving pages and one actual mesh per changed renderer.
            long retained = 0;
            foreach (var item in analysis.Parameters.Winners)
            {
                if (!item.HasTable || !Requested(item.Group)) continue;
                var table = tables[analysis.Parameters.Resources[item.Group]];
                if (!item.Pixels.MatchesParameters(table)) throw new InvalidOperationException("Settings upload changed.");
            }
            foreach (var table in tables.Values)
                retained = checked(retained + UnityTextureFormats.Instance.TextureBytes(table.width, table.height, table.graphicsFormat, 1));
            if (retained > analysis.ParameterBytes || retained > optimizer._parameterMemoryMegabytes * 1048576L)
                throw new InvalidOperationException("Prepared settings exceeded the parameter budget.");
            state.MappedParameterBytes = retained;
            retained = checked(retained + 4L * black.Count);
            foreach (var set in state.AtlasPageSets) retained = checked(retained + set.PageBytes);
            foreach (var output in outputs)
                if (output.NewMesh != null) retained = checked(retained + MeshStorage.Bytes(output.NewMesh));
            long committed = checked(retained + (state.PreparedBatches?.ReservedMeshBytes ?? 0));
            if (committed > analysis.AddedBytes || committed > optimizer.Capacity)
                throw new InvalidOperationException("Prepared atlas storage exceeded the selected budget.");
            if (programs.Count != 0 && context != null)
            {
                var expectedPolicies = new Dictionary<int, MaterialPolicy>();
                var files = new Dictionary<Shader, MergeShaderSource>();
                var registered = new GeneratedPageBindings(() =>
                {
                    if (inputs != optimizer.Inputs || needsPage && !SurfaceOffers.Enabled(optimizer) ||
                        needsMapping && !SurfaceOffers.MappingEnabled(optimizer) ||
                        d4rk != SurfaceOffers.D4rkInputs(avatarRoot, bindings, path))
                        throw new InvalidOperationException("Generated page permissions or downstream settings changed.");
                    var current = CommittedControllerGraph.Enumerate(avatarRoot, bindings);
                    if (current.Refusal != AvatarAnimationRefusal.None)
                        throw new InvalidOperationException("The generated page animation graph is no longer available.");
                    var policies = state.ArtistPolicy.Capture(avatarRoot, current);
                    foreach (var pair in expectedPolicies)
                        if (!policies[pair.Key].Equals(pair.Value))
                            throw new InvalidOperationException("A generated page material policy changed.");
                    foreach (var pair in files) MergeShaderStore.VerifyFiles(pair.Key, pair.Value);
                });
                foreach (var pair in programs)
                {
                    if (analysis.ParameterOffers.TryGetValue(pair.Key, out var mapped))
                    {
                        if (mapped.SwapOnly)
                        {
                            var material = mapped.Animation.Prepared[mapped.Tuple];
                            files[material.shader] = pair.Value;
                            registered.RegisterStaged(material, mapped.Animation.Sources[mapped.Tuple][0].Material, pair.Value, mapped.Pixels);
                            continue;
                        }
                        foreach (int order in mapped.Orders)
                        {
                            var slot = analysis.Parameters.Slots[order];
                            Register(order, slot.Renderer, slot.SlotIndex, slot.Material, pair.Value, mapped.Pixels);
                        }
                    }
                    else foreach (int i in plans[pair.Key].AdmittedUseIndices)
                    {
                        var slot = admittedOutcomes[i];
                        Register(slot.Use.CaptureOrder, slot.Renderer, slot.SlotIndex, slot.Material, pair.Value, null);
                    }
                }
                void Register(int order, Renderer renderer, int slot, Material original, MergeShaderSource source, NativePixels table)
                {
                    expectedPolicies.Add(order, analysis.Policies[order]);
                    var material = assigned[order].Material;
                    files[material.shader] = source;
                    if (optimizer.Compiler || analysis.Parameters.BatchOrders.Contains(order)) registered.RegisterStaged(material, original, source, table);
                    else registered.Register(renderer, slot, outputsByRenderer[renderer].NewMesh, material, original, source, table);
                }
                foreach (var pair in files) MergeShaderStore.VerifyFiles(pair.Key, pair.Value);
                state.GeneratedPages = registered;
            }
            if (joining)
            {
                state.PreparedBatches.Validate(avatarRoot, state);
                foreach (var renderer in analysis.Parameters.SelectedBatches.SelectMany(b => b.Renderers))
                {
                    var temporary = outputsByRenderer[renderer].NewMesh;
                    if (temporary == null) continue;
                    pending.Remove(temporary);
                    state.AmuseOwnedObjects.Remove(temporary);
                    UnityEngine.Object.DestroyImmediate(temporary);
                }
            }
            state.AtlasAddedBytes = retained;
            state.AtlasTemporaryPeak = analysis.EditorPeak;
            state.AtlasAdmittedUseCount = pageMaterialByUse.Count;
            ReportSettings();
            return outputs;
        }

        // Equal ordinal policy values cannot establish which renderer will
        // receive the prepared mesh after a hierarchy change.
        private static void VerifySlotOrder(GameObject root, IReadOnlyList<AtlasUseOutcome> captured)
        {
            const string changed = "The atlas renderer or slot order changed during preparation.";
            var materials = new List<Material>();
            var index = 0;
            foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                renderer.GetSharedMaterials(materials);
                for (var slot = 0; slot < materials.Count; slot++, index++)
                    if (index >= captured.Count || captured[index].Renderer != renderer ||
                        captured[index].SlotIndex != slot || captured[index].Material != materials[slot])
                        throw new InvalidOperationException(changed);
            }
            if (index != captured.Count) throw new InvalidOperationException(changed);
        }

        /// <summary>
        /// The member property of both admitted rows. The page material
        /// binds the main page here.
        /// </summary>
        private const string MemberProperty = "_MainTex";

        /// <summary>
        /// Builds every page of one admitted group: each main page,
        /// then the companion pages that follow it, then its page
        /// material. A group that loses one source acquisition
        /// withdraws whole: every use of the group refuses with
        /// SourceAcquisitionFailed and every page of the group goes
        /// away. A build or check failure destroys the pages of the
        /// group and rethrows.
        /// </summary>
        private sealed class SurfacePreparation
        {
            internal readonly IReadOnlyDictionary<int, SurfaceRecipe> Recipes;
            internal readonly bool Recompress;
            internal readonly HashSet<int> Prepared = new HashSet<int>();
            internal double Worst;
            internal bool Failed;

            internal SurfacePreparation(IReadOnlyDictionary<int, SurfaceRecipe> recipes, bool recompress)
            {
                Recipes = recipes;
                Recompress = recompress;
            }
        }

        private static List<UnityEngine.Object> BuildGroup(
            AmusePlatformFinishState state, AtlasSourceAcquisition acquire,
            AtlasAnalysisResult analysis,
            Dictionary<int, (AtlasUseOutcome Outcome, string Property)>
                mainSourceById,
            Dictionary<int, (AtlasUseOutcome Outcome, string Property)>
                companionSourceById,
            int groupIndex,
            int protectedMipLevelCount,
            Dictionary<int, Material> pageMaterialByUse,
            Dictionary<int, AtlasSubmeshRemap> remapByUse,
            Dictionary<(Renderer, int), AtlasUseRefusalRecord> failures, bool recompress, Dictionary<int, double> errors,
            Dictionary<int, MergeShaderSource> programs, ref SurfacePage generator)
        {
            var plan = analysis.Plans[groupIndex];
            var uses = analysis.Uses;
            analysis.Recipes.TryGetValue(groupIndex, out var recipes);
            var admittedOutcomes = analysis.AdmittedOutcomes;

            if (plan.Pages.Count == 0 ||
                plan.AdmittedUseIndices.Count == 0)
            {
                throw new InvalidOperationException("An empty atlas plan was selected.");
            }

            var surface = recipes == null ? default : recipes[uses[plan.AdmittedUseIndices[0]].CaptureOrder];
            var preparation = surface.Tint || analysis.ParameterOffers.TryGetValue(groupIndex, out var composite) && composite.Images != null ? new SurfacePreparation(recipes, recompress) : null;
            var built = new List<UnityEngine.Object>();
            var pagesBuilt = 0;
            analysis.ParameterOffers.TryGetValue(groupIndex, out var mapped);
            if (surface.Generated || mapped?.Program != null)
            {
                if (!(generator ??= new SurfacePage()).TryProgram(analysis, groupIndex, out var program))
                {
                    WithdrawGroup(state, failures, plan, admittedOutcomes, built, 0, pageMaterialByUse, remapByUse,
                        SurfaceProgram.Refusal, null, true);
                    return null;
                }
                programs.Add(groupIndex, program);
            }
            // A source that a later page of the group reuses stays held
            // between pages, so the pass reads it once. The budget
            // charges the carried bytes on every page they pass.
            var order = AtlasBudget.BuildOrder(plan);
            var orderIndex = 0;
            var carried = new Dictionary<int, AtlasSourceImage>();
            try
            {
                var firstIndex = mapped == null ? plan.AdmittedUseIndices[0] : plan.AdmittedUseIndices.First(i => uses[i].CaptureOrder == mapped.Orders[0]);
                var firstOutcome = admittedOutcomes[firstIndex];
                var firstMaterial = firstOutcome.TargetOverride ? firstOutcome.Material :
                    firstOutcome.Renderer.sharedMaterials[firstOutcome.SlotIndex];
                for (var pageIndex = 0;
                    pageIndex < plan.Pages.Count;
                    pageIndex++)
                {
                    var page = plan.Pages[pageIndex];

                    // The names follow the plan order, so two runs of
                    // the same avatar name the same page.
                    var pageName =
                        "AMUSE atlas page " + groupIndex + "-" + pageIndex;
                    if (!TryBuildPage(
                            state, acquire,
                            page,
                            plan.Key.Sampler,
                            mainSourceById,
                            uses,
                            protectedMipLevelCount,
                            order,
                            orderIndex++,
                            carried,
                            pageName,
                            built,
                            out var texture,
                            out var failedTexture,
                            out var changed, out var invalidMip, preparation, mapped?.Program?.Outlined == true && !surface.Tint))
                    {
                        WithdrawGroup(
                            state, failures,
                            plan,
                            admittedOutcomes,
                            built,
                            pagesBuilt,
                            pageMaterialByUse,
                            remapByUse,
                        preparation?.Failed == true ? "Base or fallback color exceeds the selected limit." :
                        invalidMip ? "Unverified main page mip or filtering result." : changed
                                ? AtlasRefusalDetail.SourceChanged()
                                : AtlasRefusalDetail.SourceReadFailed(
                                    failedTexture),
                            failedTexture, invalidMip);
                        return null;
                    }

                    var routePages = new List<(string Property, Texture2D Page)>();
                    foreach (var companionPage in plan.CompanionPages)
                    {
                        if (companionPage.MainPageIndex != pageIndex)
                        {
                            continue;
                        }

                        if (!TryBuildPage(
                                state, acquire,
                                companionPage.Entry,
                                companionPage.Sampler,
                                companionSourceById,
                                uses,
                                protectedMipLevelCount,
                                order,
                                orderIndex++,
                                carried,
                                pageName + " " + companionPage.Property,
                                built,
                                out var routeTexture,
                                out failedTexture,
                                out changed, out invalidMip, preparation, mapped?.Program?.Outlined == true && mapped.Images == null))
                        {
                            WithdrawGroup(
                                state, failures,
                                plan,
                                admittedOutcomes,
                                built,
                                pagesBuilt,
                                pageMaterialByUse,
                                remapByUse,
                                invalidMip ? companionPage.Property + ": unverified mip or filtering result." : changed
                                    ? AtlasRefusalDetail.SourceChanged()
                                    : AtlasRefusalDetail.SourceReadFailed(
                                        failedTexture),
                                failedTexture, invalidMip);
                            return null;
                        }

                        routePages.Add((companionPage.Property, routeTexture));
                    }

                    var pageMaterial = NewPageMaterial(
                        firstMaterial,
                        texture,
                        uses[firstIndex].PageAliasProperties,
                        routePages, built);
                    if (surface.Tint)
                    {
                        pageMaterial.SetColor("_Color", new Color(1, 1, 1, surface.OriginalTint.a));
                    }
                    if (preparation != null) errors[groupIndex] = preparation.Worst;
                    pageMaterial.name =
                        "AMUSE atlas material " + groupIndex + "-" +
                        pageIndex;
                    state.AmuseOwnedObjects.Add(pageMaterial);
                    state.AtlasPageCount++;
                    pagesBuilt++;
                    foreach (var placement in page.Placements)
                    {
                        foreach (var useIndex in placement.UseIndices)
                        {
                            pageMaterialByUse[useIndex] = pageMaterial;
                            var use = uses[useIndex];
                            var remap = new AtlasSubmeshRemap(use.SubmeshIndex, use.SourceWidth, use.SourceHeight,
                                placement.SourceX, placement.SourceY, placement.PageX, placement.PageY,
                                page.Width, page.Height, mapped?.Widen == true ? mapped.Program.PartByOrder[use.CaptureOrder] : -1);
                            if (!remapByUse.TryGetValue(useIndex, out var map))
                                remapByUse.Add(useIndex, map = remap);
                            if (placement.Island != null) map.AddIsland(placement.Island.Vertices, remap);
                        }
                    }
                }

                return built;
            }
            catch
            {
                foreach (var owned in built)
                {
                    state.AmuseOwnedObjects.Remove(owned);
                    UnityEngine.Object.DestroyImmediate(owned);
                }

                state.AtlasPageCount -= pagesBuilt;
                throw;
            }
        }

        /// <summary>
        /// Acquires the sources of one page entry, builds the page,
        /// names it, and checks it. The texture joins the built list
        /// at once, so a check or ledger failure cannot leak it. It
        /// returns false on an acquisition failure, with the same
        /// out values as <see cref="TryAcquirePageSources"/>. On
        /// success, <paramref name="carried"/> keeps exactly the source
        /// images that a later page of <paramref name="order"/> reuses.
        /// </summary>
        private static bool TryBuildPage(
            AmusePlatformFinishState state, AtlasSourceAcquisition acquire,
            AtlasPagePlanEntry page,
            AtlasSamplerFacts sampler,
            Dictionary<int, (AtlasUseOutcome Outcome, string Property)>
                sourceById,
            IReadOnlyList<CapturedAtlasUse> uses,
            int protectedMipLevelCount,
            IReadOnlyList<AtlasPagePlanEntry> order,
            int orderIndex,
            Dictionary<int, AtlasSourceImage> carried,
            string name,
            List<UnityEngine.Object> built,
            out Texture2D texture,
            out Texture2D failedTexture,
            out bool changed, out bool invalidMip, SurfacePreparation preparation = null, bool preserveCommonTail = false)
        {
            if (!ReferenceEquals(order[orderIndex], page))
            {
                throw new InvalidOperationException(
                    "The atlas pass built a page out of its budget order.");
            }

            texture = null;
            invalidMip = false;
            var ledger = new AtlasByteLedger(
                AtlasBudget.PredictOrderedPagePeakBytes(
                    UnityTextureFormats.Instance,
                    order, orderIndex, uses, protectedMipLevelCount));
            var sources = new Dictionary<int, AtlasSourceImage>();
            try
            {
                if (!TryAcquirePageSources(
                        page, acquire,
                        sourceById,
                        protectedMipLevelCount,
                        carried,
                        sources,
                        out failedTexture,
                        out changed))
                {
                    return false;
                }

                // A carried source that this page does not hold still
                // occupies memory while this page builds.
                if (preparation != null)
                {
                    foreach (var placement in page.Placements)
                    {
                        int id = placement.SourceTextureInstanceId;
                        var member = uses[placement.UseIndices[0]];
                        var variant = Binding(sourceById[id].Outcome, sourceById[id].Property);
                        if (variant?.Image != null)
                        {
                            if (!preparation.Prepared.Add(id)) continue;
                            long extra = AtlasBudget.ImageScratch(variant.Image, UnityTextureFormats.Instance, protectedMipLevelCount);
                            ledger.Add(extra);
                            if (!SurfaceImagePrepare.TryPrepare(sources[id], variant.Image, protectedMipLevelCount,
                                out var converted, out var measured, out _))
                            {
                                failedTexture = (Texture2D)sourceById[id].Outcome.Material.GetTexture(variant.Property);
                                preparation.Failed = invalidMip = true;
                                return false;
                            }
                            ledger.Release(extra);
                            sources[id] = converted;
                            preparation.Worst = Math.Max(preparation.Worst, measured);
                            continue;
                        }
                        if (id != member.PreparedSourceId || !member.BakedTint || !preparation.Prepared.Add(id)) continue;
                        long scratch = AtlasBudget.TintScratch(member, UnityTextureFormats.Instance, protectedMipLevelCount);
                        ledger.Add(scratch);
                        if (!SurfaceTint.TryBake(sources[id], preparation.Recipes[member.CaptureOrder],
                            preparation.Recompress, out var image, out var worst))
                        {
                            failedTexture = (Texture2D)sourceById[id].Outcome.MemberTexture;
                            preparation.Failed = invalidMip = true;
                            return false;
                        }
                        ledger.Release(scratch);
                        sources[id] = image;
                        preparation.Worst = Math.Max(preparation.Worst, worst);
                    }
                }
                foreach (var pair in carried)
                {
                    if (!sources.ContainsKey(pair.Key))
                    {
                        ledger.Add(pair.Value.HeldBytes);
                    }
                }

                uint? tail = null;
                bool streaming = false;
                foreach (var pair in sources)
                {
                    var (slot, property) = sourceById[pair.Key];
                    var source = slot.Material.GetTexture(property) as Texture2D;
                    if (source == null || source.GetInstanceID() != (property == MemberProperty ? slot.Use.SourceTextureInstanceId : Binding(slot, property).SourceTextureInstanceId))
                    {
                        changed = true;
                        return false;
                    }
                    streaming = source.streamingMipmaps && Binding(slot, property)?.Image == null;
                    // A curved hull can reach the unprotected tail at grazing angles. Unity's mip
                    // generator may round differently from the importer, even for a constant tail.
                    if (preserveCommonTail && !AtlasIslandLayout.ReadTail(source, protectedMipLevelCount, ref tail, pair.Value))
                    {
                        preserveCommonTail = false;
                        tail = null;
                    }
                    bool verifyTail = page.ExactTail || state.CompilerPortfolio != null && page.MipCount > protectedMipLevelCount;
                    if (verifyTail && (state.CompilerPortfolio != null && source.streamingMipmaps || !AtlasIslandLayout.ReadTail(source, protectedMipLevelCount, ref tail, pair.Value)))
                    {
                        invalidMip = true;
                        failedTexture = source;
                        return false;
                    }
                }

                texture = AtlasPageBuilder.Build(
                    page,
                    sampler,
                    sources,
                    protectedMipLevelCount,
                    ledger, streaming, tail);
                texture.name = name;
                built.Add(texture);
                state.AmuseOwnedObjects.Add(texture);
                var revision = texture.updateCount;
                PageCheck(
                    texture, page, sources,
                    protectedMipLevelCount, ledger);
                if (texture.streamingMipmaps != streaming || texture.filterMode != sampler.Filter ||
                    texture.wrapModeU != sampler.WrapU || texture.wrapModeV != sampler.WrapV ||
                    texture.anisoLevel != sampler.AnisoLevel || texture.mipMapBias != sampler.MipBias ||
                    tail.HasValue && (texture.updateCount != revision ||
                        !AtlasIslandLayout.VerifyPage(texture, protectedMipLevelCount, tail.Value)))
                {
                    invalidMip = true;
                    return false;
                }
                texture.Apply(false, true);

                var later = AtlasBudget.SourceIdsOf(
                    order, orderIndex + 1, order.Count);
                foreach (var pair in sources)
                {
                    carried[pair.Key] = pair.Value;
                }

                var released = new List<int>();
                foreach (var id in carried.Keys)
                {
                    if (!later.Contains(id))
                    {
                        released.Add(id);
                    }
                }

                foreach (var id in released)
                {
                    carried.Remove(id);
                }

                return true;
            }
            finally
            {
                sources.Clear();
            }
        }

        /// <summary>
        /// One page material per main page: a clone of the first use
        /// material with the main page on the member texture and on
        /// every alias property, and each companion page on its route
        /// property. Unity's material copy constructor re-syncs drawer
        /// governed keywords to their controlling property values, so
        /// the clone can carry keywords the capture never checked. The
        /// source keyword array is written back, and a remaining
        /// difference is an invariant failure.
        /// </summary>
        private static Material NewPageMaterial(
            Material firstMaterial,
            Texture2D texture,
            IReadOnlyList<string> aliasProperties,
            IReadOnlyList<(string Property, Texture2D Page)> routePages,
            List<UnityEngine.Object> built)
        {
            var pageMaterial = new Material(firstMaterial);
            built.Add(pageMaterial);
            pageMaterial.shaderKeywords = firstMaterial.shaderKeywords;
            pageMaterial.SetTexture(MemberProperty, texture);
            foreach (var alias in aliasProperties)
            {
                pageMaterial.SetTexture(alias, texture);
            }

            foreach (var routePage in routePages)
            {
                pageMaterial.SetTexture(routePage.Property, routePage.Page);
            }

            var sourceKeywords = new HashSet<string>(
                firstMaterial.shaderKeywords,
                StringComparer.Ordinal);
            if (!sourceKeywords.SetEquals(pageMaterial.shaderKeywords))
            {
                throw new InvalidOperationException(
                    "The page material of an atlas page carries a" +
                    " different enabled keyword set than its source" +
                    " material. The copy and the capture disagree.");
            }

            return pageMaterial;
        }

        /// <summary>
        /// E12: one failed acquisition withdraws the whole group.
        /// Every use of the group refuses, every page of the group is
        /// destroyed, and the group is never planned again.
        /// </summary>
        private static void WithdrawGroup(
            AmusePlatformFinishState state,
            Dictionary<(Renderer, int), AtlasUseRefusalRecord> failures,
            AtlasGroupPlan plan,
            IReadOnlyList<AtlasUseOutcome> admittedOutcomes,
            List<UnityEngine.Object> built,
            int pagesBuilt,
            Dictionary<int, Material> pageMaterialByUse,
            Dictionary<int, AtlasSubmeshRemap> remapByUse,
            string detail,
            Texture failedTexture, bool invalidMip)
        {
            foreach (var owned in built)
            {
                state.AmuseOwnedObjects.Remove(owned);
                UnityEngine.Object.DestroyImmediate(owned);
            }

            state.AtlasPageCount -= pagesBuilt;
            foreach (var useIndex in plan.AdmittedUseIndices)
            {
                pageMaterialByUse.Remove(useIndex);
                remapByUse.Remove(useIndex);
                var outcome = admittedOutcomes[useIndex];
                failures[(outcome.Renderer, outcome.SlotIndex)] = new AtlasUseRefusalRecord(
                    outcome.Renderer,
                    outcome.SlotIndex,
                    invalidMip ? AtlasUseRefusal.Layout : AtlasUseRefusal.SourceAcquisitionFailed,
                    outcome.Material,
                    failedTexture,
                    detail);
            }
        }

        /// <summary>
        /// Acquires every distinct source of one page. The live
        /// material of the first use of each source resolves the
        /// texture through the property the source sits on, and a
        /// missing or changed texture is an acquisition failure,
        /// because the capture saw it live. On a failure,
        /// <paramref name="changed"/> is true when the texture went
        /// missing or was replaced, and <paramref name="failedTexture"/>
        /// holds the texture that could not be read otherwise.
        /// </summary>
        private static CapturedAtlasCompanion Binding(AtlasUseOutcome outcome, string property) => property == MemberProperty
            ? null : outcome.Use.Companions.Single(c => c.Property == property);

        private static bool TryAcquirePageSources(
            AtlasPagePlanEntry page, AtlasSourceAcquisition acquire,
            Dictionary<int, (AtlasUseOutcome Outcome, string Property)>
                sourceById,
            int protectedMipLevelCount,
            Dictionary<int, AtlasSourceImage> carried,
            Dictionary<int, AtlasSourceImage> sources,
            out Texture2D failedTexture,
            out bool changed)
        {
            failedTexture = null;
            changed = false;
            foreach (var placement in page.Placements)
            {
                var id = placement.SourceTextureInstanceId;
                if (sources.ContainsKey(id))
                {
                    continue;
                }

                // The live identity check runs on every page, also for a
                // carried image, so a replaced texture still refuses.
                var (outcome, property) = sourceById[id];
                var material = outcome.TargetOverride ? outcome.Material : outcome.Renderer.sharedMaterials[outcome.SlotIndex];
                var texture = material == null
                    ? null
                    : material.GetTexture(property) as Texture2D;
                if (texture == null || texture.GetInstanceID() != (property == MemberProperty ? outcome.Use.SourceTextureInstanceId : Binding(outcome, property).SourceTextureInstanceId))
                {
                    changed = true;
                    return false;
                }

                if (carried.TryGetValue(id, out var held))
                {
                    sources.Add(id, held);
                    continue;
                }

                if (!acquire(
                        texture, protectedMipLevelCount + (Binding(outcome, property)?.Image?.MipOffset ?? 0), out var image))
                {
                    failedTexture = texture;
                    return false;
                }

                sources.Add(id, image);
            }

            return true;
        }

        /// <summary>
        /// Fills the new slot array and the new mesh of one output.
        /// A slot the pass did not admit keeps its captured material,
        /// and a renderer with no admitted use keeps its whole
        /// output unwritten.
        /// </summary>
        private static void AssembleOutput(
            AmusePlatformFinishState state,
            AtlasRendererOutput output,
            IReadOnlyDictionary<int, (int Slot, Material Material, AtlasSubmeshRemap Remap)> assigned)
        {
            if (output.Orders.Count == 0) return;
            var newSlots = (Material[])output.Slots.Clone();
            var remaps = new List<AtlasSubmeshRemap>(output.Orders.Count);
            output.Orders.Sort();
            foreach (int order in output.Orders)
            {
                var assignment = assigned[order];
                newSlots[assignment.Slot] = assignment.Material;
                remaps.Add(assignment.Remap);
            }

            output.NewSlots = newSlots;
            output.NewMesh = AtlasMeshBuilder.Build(output.Mesh, remaps, output.KeepOriginalIndices);
            state.AmuseOwnedObjects.Add(output.NewMesh);
        }

        /// <summary>
        /// R4: one summary line for the avatar, then one line per
        /// recorded use refusal in record order, then one line per
        /// page set in plan order. The report runs after the write, so
        /// a thrown invariant failure reports nothing.
        /// </summary>
        private static void Report(
            BuildContext context,
            AmusePlatformFinishState state)
        {
            AmuseReports.AtlasSummaryLine(
                context.AvatarRootObject,
                state.AtlasSlotCount,
                state.AtlasAdmittedUseCount,
                state.AtlasPageSets,
                state.AtlasUseRefusals);

            foreach (var refusal in state.AtlasUseRefusals)
            {
                AmuseReports.AtlasUseLine(refusal);
            }

            foreach (var pageSet in state.AtlasPageSets)
            {
                AmuseReports.AtlasPageSetLine(
                    context.AvatarRootObject, pageSet);
            }
        }

        /// <summary>
        /// Records one avatar-scope refusal and reports it once. The
        /// avatar keeps every original texture after a refusal.
        /// </summary>
        private static void Refuse(
            BuildContext context,
            AmusePlatformFinishState state,
            AtlasUseRefusal cause)
        {
            state.AtlasRefusal = cause;
            AmuseReports.AtlasRefusal(context.AvatarRootObject, cause);
        }
    }
}
