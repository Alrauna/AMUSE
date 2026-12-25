using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Runtime;
using nadena.dev.ndmf;
using UnityEngine;
using Boundary = Alrauna.Amuse.Editor.Build.AmusePlatformFinishState.Boundary;

namespace Alrauna.Amuse.Research.Build
{
    /// <summary>Local characterization only. Does not log, persist or publish observations.</summary>
    public static class BuildCensus
    {
        private static Run current;
        internal static bool Armed => current != null;

        /// <summary>
        /// Supply two disposable copies of the same source, differing only in AMUSE opt-in.
        /// The caller owns cloning, vendor side effects and cleanup. The delegate must run
        /// synchronous SDK preprocessing on the supplied copy, not upload or clone it.
        /// Use the pinned Modular Avatar and d4rk configuration. Brackets measure intervals,
        /// not proof that an optimizer changed the avatar. Keep individual results private.
        /// </summary>
        public static BuildComparison Compare(GameObject control, GameObject treatment,
            Func<GameObject, bool> preprocess)
        {
            if (Armed) throw new InvalidOperationException("Nested Census builds are not supported.");
            if (preprocess == null) throw new ArgumentNullException(nameof(preprocess));
            if (!control || !treatment || control == treatment || Enabled(control) || !Enabled(treatment))
                throw new ArgumentException("Expected separate AMUSE-off and AMUSE-on build copies.");

            var left = control.GetComponentsInChildren<Renderer>(true);
            var right = treatment.GetComponentsInChildren<Renderer>(true);
            if (left.Length != right.Length) throw Mismatch();
            for (int i = 0; i < left.Length; i++)
            {
                var a = left[i];
                var b = right[i];
                if (a.GetType() != b.GetType() || a.enabled != b.enabled ||
                    a.gameObject.activeInHierarchy != b.gameObject.activeInHierarchy ||
                    !a.sharedMaterials.SequenceEqual(b.sharedMaterials) ||
                    (IsMesh(a) && UnityRendererGeometryExtractor.SharedMeshOf(a) !=
                                  UnityRendererGeometryExtractor.SharedMeshOf(b))) throw Mismatch();
            }
            return new BuildComparison(Measure(control, preprocess), Measure(treatment, preprocess));
        }

        private static ArgumentException Mismatch() => new ArgumentException("Build inputs differ.");

        private static bool Enabled(GameObject root)
        {
            var optimizer = root.GetComponent<AmuseAvatarOptimizer>();
            return optimizer != null && !optimizer.AmuseDisabled;
        }

        private static bool IsMesh(Renderer renderer) =>
            renderer is MeshRenderer || renderer is SkinnedMeshRenderer;

        internal static BuildSnapshot Capture(GameObject root)
        {
            var footprint = AvatarFootprint.Capture(root);
            var result = new BuildSnapshot
            {
                Slots = footprint.MaterialSlotCount,
                TextureBytes = footprint.TextureBytes,
                UnknownTextures = footprint.UnknownTextureCount,
                MeshBytes = footprint.MeshBytes
            };
            var materials = new HashSet<Material>();
            var slots = new List<Material>();
            foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                if (!IsMesh(renderer)) continue;
                result.Renderers++;
                renderer.GetSharedMaterials(slots);
                if (renderer.enabled && renderer.gameObject.activeInHierarchy)
                {
                    result.ActiveRenderers++;
                    result.ActiveSlots += slots.Count;
                }
                var mesh = UnityRendererGeometryExtractor.SharedMeshOf(renderer);
                if (mesh != null) result.Submeshes += mesh.subMeshCount;
                foreach (var material in slots) if (material != null) materials.Add(material);
            }
            result.Materials = materials.Count;
            return result;
        }

        private static BuildObservation Measure(GameObject root, Func<GameObject, bool> preprocess)
        {
            var run = current = new Run(root);
            try
            {
                if (!preprocess(root) || !root || run.Result.AfterD4rk == null)
                    throw new InvalidOperationException("Census requires successful, complete SDK preprocessing.");
                run.Result.Final = run.Sample(run.Result.AfterD4rk);
                return run.Result;
            }
            finally
            {
                if (run.State != null) run.State.Observe = null;
                current = null;
            }
        }

        internal static void BeforeAao(BuildContext context)
        {
            var run = current;
            if (run == null || run.Root != context.AvatarRootObject) return;
            if (run.State != null) throw new InvalidOperationException("Repeated NDMF build.");
            run.Result.BeforeAao = run.Sample(run.Result.Input);
            run.State = context.GetState<AmusePlatformFinishState>();
            run.State.Observe = run.Observe;
        }

        internal static void AfterAao(BuildContext context)
        {
            var run = current;
            if (run != null && run.Root == context.AvatarRootObject)
                run.Result.AfterAao = run.Sample(run.Result.BeforeAao);
        }

        internal static void BeforeD4rk(GameObject root)
        {
            var run = current;
            if (run != null && run.Root == root)
                run.Result.BeforeD4rk = run.Sample(run.Result.AfterMerge);
        }

        internal static void AfterD4rk(GameObject root)
        {
            var run = current;
            if (run != null && run.Root == root)
                run.Result.AfterD4rk = run.Sample(run.Result.BeforeD4rk);
        }

        private sealed class Run
        {
            internal readonly GameObject Root;
            internal readonly BuildObservation Result = new BuildObservation();
            internal AmusePlatformFinishState State;
            private readonly Stopwatch clock = new Stopwatch();
            private BuildSnapshot last;

            internal Run(GameObject root)
            {
                Root = root;
                last = Result.Input = Capture(root);
                clock.Start();
            }

            internal BuildSnapshot Sample(BuildSnapshot previous)
            {
                clock.Stop();
                if (previous != last) throw new InvalidOperationException("Missing or out-of-order build stage.");
                last = Capture(Root);
                last.ElapsedSincePrevious = clock.Elapsed;
                Result.Duration += clock.Elapsed;
                clock.Restart();
                return last;
            }

            internal void Observe(Boundary stage)
            {
                switch (stage)
                {
                    case Boundary.BeforeAmuse: Result.BeforeAmuse = Sample(Result.AfterAao); break;
                    case Boundary.AfterAlpha: Result.AfterAlpha = Sample(Result.BeforeAmuse); break;
                    case Boundary.AfterAtlas: Result.AfterAtlas = Sample(Result.AfterAlpha); break;
                    case Boundary.AfterNative: Result.AfterNative = Sample(Result.AfterAtlas); break;
                    case Boundary.AfterMerge:
                        Result.AfterMerge = Sample(Result.AfterNative ?? Result.AfterAtlas);
                        Result.SharedGatesPassed = State.SharedGatesPassed;
                        Result.GraphRefusal = State.AvatarRefusal.ToString();
                        Result.MergeRefusal = State.MergeAvatarRefusal.ToString();
                        Result.ReachedMergeAnalysis = State.ReachedMergeAnalysis;
                        Result.AnalyzedRenderers = State.AnalyzedRendererCount;
                        Result.AppliedRenderers = State.AppliedRendererCount;
                        Result.AtlasedUses = State.AtlasAdmittedUseCount;
                        Result.MergeSlots = State.MergeSlotCount;
                        Result.RefusedUses = State.MergeUseRefusals.Count;
                        Result.MergedUses = State.MergedUseCount;
                        foreach (var group in State.MergeGroups)
                        {
                            Result.DirectSlots += group.DirectSlotReduction;
                            Result.ConditionalSlots += group.ConditionalSlotReduction;
                            if (group.ConditionalSlotReduction > 0 &&
                                group.Uses.All(use => use.Material == group.Uses[0].Material))
                                Result.ConditionalSlotsAlreadyShared += group.ConditionalSlotReduction;
                        }
                        break;
                    default: throw new ArgumentOutOfRangeException(nameof(stage));
                }
            }
        }
    }
}
