using System.Collections.Generic;
using System.Text;
using Alrauna.Amuse.Editor.Core;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Runtime;
using nadena.dev.ndmf.animator;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Build
{
    internal sealed class ArtistPolicyCapture
    {
        private static uint previewRevision;

        static ArtistPolicyCapture()
        {
            // Float and object curves can both invalidate a projected use.
            AnimationUtility.onCurveWasModified += (clip, binding, change) => previewRevision++;
            EditorApplication.projectChanged += () => previewRevision++;
            Undo.undoRedoPerformed += () => previewRevision++;
        }

        // A preview cache key, never evidence for a write. Keep the volatile
        // renderer and image revisions out of the authored Play-mode policy.
        internal static string PreviewFingerprint(AmuseAvatarOptimizer settings, BuildTarget target)
        {
            var key = new StringBuilder(PlayModeBuildStore.ComputePolicyFingerprint(settings, target))
                .Append('|').Append(previewRevision).Append('|').Append(settings.transform.parent == null)
                .Append('|').Append(EditorApplication.isPlayingOrWillChangePlaymode);
            if (settings.AmuseDisabled || !settings.AtlasingEnabled && !settings.MaterialMergingEnabled &&
                !MergePass.NativeEnabled(settings)) return key.ToString();
            if (settings.MaterialMergingEnabled) D4rkSettingsCapture.AppendPreviewInputs(settings.gameObject, key);
            if (SurfaceOffers.JoinEnabled(settings))
            {
                foreach (var component in settings.GetComponentsInChildren<Component>(true))
                {
                    Append(component);
                    if (component is Transform t)
                    {
                        key.Append(t.name).Append(':').Append(t.gameObject.layer);
                        var matrix = t.localToWorldMatrix;
                        for (int i = 0; i < 16; ++i) key.Append(':').Append(System.BitConverter.SingleToInt32Bits(matrix[i]));
                    }
                }
            }
            var seen = new HashSet<Object>();
            var slots = new List<Material>();
            var properties = new List<int>();
            foreach (var renderer in settings.GetComponentsInChildren<Renderer>(true))
            {
                Append(renderer);
                Append(UnityRendererGeometryExtractor.SharedMeshOf(renderer));
                key.Append(renderer.HasPropertyBlock()).Append(renderer.enabled).Append(renderer.forceRenderingOff).Append(renderer.gameObject.activeInHierarchy);
                renderer.GetSharedMaterials(slots);
                foreach (var material in slots) AppendMaterial(material);
            }
            // SetCurve on an in-memory clip dirties it without firing the
            // editor notification. Include override clips and tool controllers.
            foreach (var entry in PreviewAnimatorBindings.Instance.GetInnateControllers(settings.gameObject))
            {
                // The same clip binds relative to its Animator, not always the avatar.
                if (entry.Item1 is Animator owner)
                {
                    Append(owner);
                    key.Append(':').Append(AnimationUtility.CalculateTransformPath(owner.transform, settings.transform));
                }
                Controller(entry.Item2);
            }
            foreach (var source in settings.GetComponentsInChildren<IVirtualizeAnimatorController>(true))
                Controller(source.AnimatorController);

            void Controller(RuntimeAnimatorController controller)
            {
                Append(controller);
                if (controller == null || !seen.Add(controller)) return;
                foreach (var clip in controller.animationClips)
                {
                    Append(clip);
                    if (clip == null || !seen.Add(clip)) continue;
                    // A keyframe stores the reference, not the referenced asset's revision.
                    foreach (var binding in AnimationUtility.GetObjectReferenceCurveBindings(clip))
                    foreach (var frame in AnimationUtility.GetObjectReferenceCurve(clip, binding))
                    {
                        if (frame.value is Material material) AppendMaterial(material);
                        else if (frame.value is Texture texture) AppendTexture(texture);
                    }
                }
            }

            void AppendMaterial(Material material)
            {
                Append(material);
                if (material == null || !seen.Add(material)) return;
                key.Append(':').Append(material.ComputeCRC());
                material.GetTexturePropertyNameIDs(properties);
                foreach (var id in properties)
                {
                    var texture = material.GetTexture(id);
                    if (texture != null) AppendTexture(texture);
                }
            }

            void AppendTexture(Texture texture)
            {
                Append(texture);
                key.Append(':').Append(texture.updateCount);
            }
            return key.ToString();

            void Append(Object item)
            {
                key.Append('|');
                if (item != null) key.Append(item.GetInstanceID()).Append(':').Append(EditorUtility.GetDirtyCount(item));
            }
        }

        // Pages and native material copies can replace several inputs with a
        // single object. Registry identity alone cannot recover each group.
        private Dictionary<(Renderer, int), MaterialPolicy> carriedGroups;

        internal void RememberGroup(Renderer renderer, int slot, MaterialPolicy policy)
        {
            if (policy.IsolatedGroup == 0 && policy.PreferredGroup == 0) return;
            carriedGroups ??= new Dictionary<(Renderer, int), MaterialPolicy>();
            carriedGroups[(renderer, slot)] = policy;
        }

        internal MaterialPolicies Capture(GameObject root, CommittedControllerGraphResult graph)
        {
            var settings = root.GetComponent<AmuseAvatarOptimizer>();
            if (settings == null && root.TryGetComponent<AmuseAvatarCompiler>(out var compiler))
                return CaptureCompiler(compiler, graph);
            if (settings == null) return default;
            var baseline = new MaterialPolicy(Exclusion.None, settings.NormalizationQuality);
            var branches = root.GetComponentsInChildren<AmuseMaterialPolicy>(true);
            if (branches.Length == 0 && !Configured(settings) && carriedGroups == null)
                return new MaterialPolicies(baseline);

            var inputs = new MaterialPolicyInputs();
            foreach (var renderer in settings._protectedRenderers) inputs.Protect(renderer);
            foreach (var material in settings._protectedMaterials) inputs.Protect(material);
            foreach (var texture in settings._protectedTextures) inputs.Protect(texture);
            if (settings._protectFacialBindings) MaterialPolicyInputs.FacialBindings(root, inputs.Protect);
            foreach (var group in settings._materialGroups)
            foreach (var material in group._materials)
            {
                if (ReferenceEquals(material, null)) continue;
                var original = (Material)MaterialPolicyInputs.Original(material);
                inputs.Groups.TryGetValue(original, out var previous);
                inputs.Groups[original] = previous.Restrict(Exclusion.None, group._preferredGroup, group._isolatedGroup);
            }

            if (inputs.Groups.Count != 0 || settings._protectedMaterials.Length != 0 ||
                settings._protectedTextures.Length != 0 || settings._excludeLilToon || settings._excludePoiyomi ||
                System.Array.Exists(branches, rule => rule._excludeLilToon || rule._excludePoiyomi))
                inputs.ObserveCurves(graph);
            var result = new List<MaterialPolicy>();
            var path = new List<AmuseMaterialPolicy>();
            foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                var branch = baseline;
                bool lil = settings._excludeLilToon, poi = settings._excludePoiyomi;
                if (branches.Length != 0)
                {
                    if (!inputs.TrySourceBranch(renderer, root.transform, out var source))
                        branch = branch.Restrict(Exclusion.Protected);
                    else if (source != null && source != renderer.transform)
                        ApplyPath(source);
                    ApplyPath(renderer.transform);
                }
                int first = result.Count;
                inputs.AddRenderer(root, renderer, branch, lil, poi, settings._protectedTextures.Length != 0, result);
                if (carriedGroups != null)
                    for (var i = first; i < result.Count; i++)
                        if (carriedGroups.TryGetValue((renderer, i - first), out var prior))
                            result[i] = result[i].Restrict(Exclusion.None, prior.PreferredGroup, prior.IsolatedGroup);

                void ApplyPath(Transform target)
                {
                    target.GetComponentsInParent(true, path);
                    for (var i = path.Count - 1; i >= 0; i--)
                    {
                        var rule = path[i];
                        if (!rule.enabled || !rule.transform.IsChildOf(root.transform)) continue;
                        lil |= rule._excludeLilToon;
                        poi |= rule._excludePoiyomi;
                        var excluded = Exclusion.None;
                        if (rule._protect) excluded |= Exclusion.Protected;
                        if (rule._excludeAtlasing) excluded |= Exclusion.Atlas;
                        if (rule._excludeMerging) excluded |= Exclusion.Merge;
                        if (rule._excludeExactNormalization) excluded |= Exclusion.Exact;
                        if (rule._excludeBaking) excluded |= Exclusion.Bake;
                        if (rule._excludeApproximation) excluded |= Exclusion.Approximate;
                        int? quality = rule._quality == AmuseMaterialPolicy.LocalQuality.Inherit
                            ? (int?)null : (int)rule._quality - 1;
                        branch = branch.Restrict(excluded, rule._preferredGroup, rule._isolatedGroup,
                            quality, rule._relaxQuality);
                    }
                }
            }
            return new MaterialPolicies(baseline, result);
        }

        private MaterialPolicies CaptureCompiler(AmuseAvatarCompiler compiler, CommittedControllerGraphResult graph)
        {
            var root = compiler.gameObject;
            var inputs = new MaterialPolicyInputs();
            var protectedSet = new HashSet<Object>();
            var paths = System.Linq.Enumerable.ToLookup(root.GetComponentsInChildren<Transform>(true),
                t => AnimationUtility.CalculateTransformPath(t,root.transform));
            bool missing = compiler._protectedInputs.Length > 0 && (graph == null || graph.Refusal != AvatarAnimationRefusal.None ||
                !SurfaceLayoutCapture.ResolveProtection(root,graph,paths,compiler._protectedInputs,protectedSet));
            inputs.ObserveCurves(graph);
            var baseline = new MaterialPolicy(Exclusion.None, 1);
            var result = new List<MaterialPolicy>();
            foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                var policy = baseline;
                bool lil = false, poi = false;
                if (missing || protectedSet.Contains(MaterialPolicyInputs.Original(renderer)) ||
                    !inputs.TrySourceBranch(renderer,root.transform,out var source)) policy = policy.Restrict(Exclusion.Protected);
                else if (source && source != renderer.transform) Visit(source);
                Visit(renderer.transform);
                inputs.AddRenderer(root,renderer,policy,lil,poi,false,result);
                void Visit(Transform branch)
                {
                    for (var t = branch; t; t = t.parent)
                    {
                        if (t.TryGetComponent<AmuseMaterialPolicy>(out var rule) && rule.enabled)
                        {
                            lil |= rule._excludeLilToon;
                            poi |= rule._excludePoiyomi;
                            var denied = rule._protect ? Exclusion.Protected : Exclusion.None;
                            if (rule._excludeMerging) denied |= Exclusion.Merge;
                            if (rule._excludeAtlasing) denied |= Exclusion.Atlas;
                            if (rule._excludeBaking) denied |= Exclusion.Bake;
                            if (rule._excludeApproximation) denied |= Exclusion.Approximate;
                            if (rule._excludeExactNormalization) denied |= Exclusion.Exact;
                            policy = policy.Restrict(denied,rule._preferredGroup,rule._isolatedGroup,
                                rule._quality == AmuseMaterialPolicy.LocalQuality.Safe ? 0 : 1);
                        }
                        if (t == root.transform) break;
                    }
                }
            }
            return new MaterialPolicies(baseline,result);
        }

        private static bool Configured(AmuseAvatarOptimizer settings) => settings._protectFacialBindings ||
            settings._excludeLilToon || settings._excludePoiyomi || settings._protectedMaterials.Length != 0 ||
            settings._protectedTextures.Length != 0 || settings._protectedRenderers.Length != 0 ||
            settings._materialGroups.Length != 0;

        internal static string Fingerprint(AmuseAvatarOptimizer settings)
        {
            var branches = settings.GetComponentsInChildren<AmuseMaterialPolicy>(true);
            var key = new StringBuilder();
            key.Append(settings._generateMergeShaders).Append(':').Append(settings._baseFallbackRgbSteps).Append('|');
            key.Append(settings._mapShaderSettings).Append(':').Append(settings._allowSimplerFallback).Append('|');
            key.Append(settings._mergeAnimatedInputs).Append('|');
            key.Append(settings._joinCompatibleRenderers).Append('|');
            key.Append(settings._mergePoiyomiOutlines).Append('|');
            key.Append(settings._consolidateTextureInputs).Append('|').Append(settings._allowSimplerFallbackImages).Append('|');
            key.Append(settings._selectionObjective).Append(':').Append(settings._searchEffort)
                .Append(':').Append(settings._rankAware).Append(':').Append(settings._parameterMemoryMegabytes).Append('|');
            key.Append(settings._maskToleranceSteps).Append(':').Append(settings._roughnessToleranceSteps)
                .Append(':').Append(settings._displayToleranceSteps).Append(':').Append(settings._hdrIntensitySteps)
                .Append(':').Append(settings._hdrChromaSteps).Append(':').Append(settings._normalToleranceDegrees).Append('|');
            key.Append(settings._generateParameterMaps).Append(settings._allowNativeShaderWork)
                .Append(settings._packNativeChannels).Append(settings._foldStaticLayers).Append(settings._simplifyStaticEffects)
                .Append(settings._allowApproximateRemoval).Append('|');
            key.Append(settings._allowResampling).Append(settings._allowDownscaling)
                .Append(settings._allowRecompression).Append(settings._allowStreamingLoss).Append('|');
            if (branches.Length == 0 && !Configured(settings)) return key.ToString();
            key.Append(settings._excludeLilToon).Append(settings._excludePoiyomi).Append(settings._protectFacialBindings);
            foreach (var renderer in settings._protectedRenderers) Append(renderer);
            key.Append('|');
            foreach (var material in settings._protectedMaterials) Append(material);
            key.Append('|');
            foreach (var texture in settings._protectedTextures) Append(texture);
            foreach (var group in settings._materialGroups)
            {
                key.Append('|').Append(group._preferredGroup).Append(':').Append(group._isolatedGroup);
                foreach (var material in group._materials) Append(material);
            }
            key.Append('|');
            if (settings._protectFacialBindings) MaterialPolicyInputs.FacialBindings(settings.gameObject, Append);
            foreach (var branch in branches)
            {
                key.Append('|').Append(branch.enabled).Append(JsonUtility.ToJson(branch));
                foreach (var renderer in branch.GetComponentsInChildren<Renderer>(true)) Append(renderer);
            }
            if (Configured(settings) || System.Array.Exists(branches, rule => rule._excludeLilToon || rule._excludePoiyomi))
            {
                var materials = new List<Material>();
                foreach (var renderer in settings.GetComponentsInChildren<Renderer>(true))
                {
                    key.Append('|');
                    Append(renderer);
                    renderer.GetSharedMaterials(materials);
                    foreach (var material in materials)
                    {
                        Append(material);
                        if (material != null) key.Append(':').Append(EditorUtility.GetDirtyCount(material));
                    }
                    if (settings._protectFacialBindings && renderer is SkinnedMeshRenderer skinned)
                    {
                        Append(skinned.sharedMesh);
                        foreach (var bone in skinned.bones) Append(bone);
                    }
                }
            }
            return key.ToString();

            void Append(Object value) => key.Append(',').Append(value == null ? 0 : value.GetInstanceID());
        }
    }
}
