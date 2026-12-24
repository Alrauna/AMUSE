using System;
using System.Collections.Generic;
using Alrauna.Amuse.Editor.Core;
using Alrauna.Amuse.Editor.Semantics;
using nadena.dev.ndmf;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Alrauna.Amuse.Editor.Host
{
    // One read-only observation of the effective avatar. Never create a registry
    // entry: doing so would prevent a later tool from registering a replacement.
    internal sealed class MaterialPolicyInputs
    {
        private readonly HashSet<Object> protectedObjects = new HashSet<Object>();
        private readonly HashSet<Transform> eyeBones = new HashSet<Transform>();
        internal readonly Dictionary<Material, MaterialPolicy> Groups = new Dictionary<Material, MaterialPolicy>();
        private readonly Dictionary<Material, bool> protectedTextures = new Dictionary<Material, bool>();
        private readonly List<int> textureIds = new List<int>();
        private readonly Dictionary<string, List<(Type Type, int Slot, Object Value)>> curves =
            new Dictionary<string, List<(Type, int, Object)>>(StringComparer.Ordinal);
        private MaterialPropertyBlock globalBlock;
        private MaterialPropertyBlock slotBlock;
        private Dictionary<string, Transform> sourceBranches;

        // A destroyed source is still an identity in NDMF. Do not replace
        // that managed reference with the live replacement for comparisons.
        internal static Object Original(Object value) => ReferenceEquals(value, null) ? null :
            ObjectRegistry.ActiveRegistry?.GetReference(value, false)?.Object ?? value;

        internal bool TrySourceBranch(Renderer renderer, Transform root, out Transform branch)
        {
            branch = null;
            var reference = ObjectRegistry.ActiveRegistry?.GetReference(renderer, false);
            if (reference == null || ReferenceEquals(reference.Object, renderer)) return true;
            if (reference.Object is Renderer source && source != null && source.transform.IsChildOf(root))
            {
                branch = source.transform;
                return true;
            }

            // Registry paths join names without escaping '/'. A direct child
            // named A/B and B below A must collide, not select one another.
            if (reference.Path == null || reference.Path == "<unknown>") return false;
            if (sourceBranches == null)
            {
                sourceBranches = new Dictionary<string, Transform>(StringComparer.Ordinal);
                foreach (var candidate in root.GetComponentsInChildren<Transform>(true))
                {
                    var path = nadena.dev.ndmf.runtime.RuntimeUtil.RelativePath(root, candidate);
                    if (!sourceBranches.TryAdd(path, candidate)) sourceBranches[path] = null;
                }
            }
            return sourceBranches.TryGetValue(reference.Path, out branch) && branch != null;
        }

        internal void Protect(Object value)
        {
            if (value is Transform bone) eyeBones.Add(bone);
            else if (!ReferenceEquals(value, null)) protectedObjects.Add(Original(value));
        }

        internal void ObserveCurves(CommittedControllerGraphResult graph)
        {
            if (graph == null || graph.Refusal != AvatarAnimationRefusal.None) return;
            var seen = new HashSet<AnimationClip>();
            foreach (var layer in graph.AvatarLayers)
            foreach (var clip in layer.Clips)
            {
                if (clip == null || !seen.Add(clip)) continue;
                foreach (var binding in AnimationUtility.GetObjectReferenceCurveBindings(clip))
                {
                    if (binding.type == null) continue;
                    if (!LiveAnimationObservation.TryParseMaterialSlotBinding(binding.propertyName, out var slot))
                    {
                        if (!binding.propertyName.StartsWith("material.", StringComparison.Ordinal)) continue;
                        slot = -1;
                    }
                    foreach (var frame in AnimationUtility.GetObjectReferenceCurve(clip, binding))
                    {
                        if (!(frame.value is Material) && !(frame.value is Texture)) continue;
                        if (!curves.TryGetValue(binding.path, out var entries))
                            curves.Add(binding.path, entries = new List<(Type, int, Object)>());
                        entries.Add((binding.type, slot, frame.value));
                    }
                }
            }
        }

        internal void AddRenderer(GameObject root, Renderer renderer, MaterialPolicy branch,
            bool excludeLilToon, bool excludePoiyomi, bool checkTextures, List<MaterialPolicy> result)
        {
            if (protectedObjects.Contains(Original(renderer))) branch = branch.Restrict(Exclusion.Protected);
            var eyeSlots = eyeBones.Count == 0 ? null : WeightedEyeSlots(renderer as SkinnedMeshRenderer);
            List<(Type Type, int Slot, Object Value)> entries = null;
            if (curves.Count != 0)
                curves.TryGetValue(AnimationUtility.CalculateTransformPath(renderer.transform, root.transform), out entries);
            var blocks = checkTextures && renderer.HasPropertyBlock();
            if (blocks)
            {
                globalBlock ??= new MaterialPropertyBlock();
                slotBlock ??= new MaterialPropertyBlock();
                renderer.GetPropertyBlock(globalBlock);
            }
            var materials = renderer.sharedMaterials;
            for (var slot = 0; slot < materials.Length; slot++)
            {
                if (blocks) renderer.GetPropertyBlock(slotBlock, slot);
                var policy = eyeSlots != null && eyeSlots[Math.Min(slot, eyeSlots.Length - 1)]
                    ? branch.Restrict(Exclusion.Protected) : branch;
                Include(materials[slot]);
                if (entries != null)
                    foreach (var key in entries)
                        if ((key.Slot == slot || key.Slot == -1) && key.Type.IsInstanceOfType(renderer))
                            Include(key.Value, true);
                result.Add(policy);

                void Include(Object value, bool animated = false)
                {
                    if (value == null || !policy.Allows(Exclusion.Protected)) return;
                    var original = Original(value);
                    if (protectedObjects.Contains(original)) policy = policy.Restrict(Exclusion.Protected);
                    if (!(value is Material material)) return;
                    if (Groups.Count != 0)
                    {
                        var state = branch;
                        if (original is Material source && Groups.TryGetValue(source, out var group))
                            state = branch.Restrict(group.Excluded, group.PreferredGroup, group.IsolatedGroup);
                        // A common swap target must never erase different default partitions.
                        if (animated && state.IsolatedGroup != policy.IsolatedGroup)
                            policy = policy.Restrict(Exclusion.Protected);
                        else policy = policy.Restrict(state.Excluded, state.PreferredGroup, state.IsolatedGroup);
                    }
                    if (excludeLilToon || excludePoiyomi)
                    {
                        var family = UnityMaterialSemantics.IdentifyFamily(material);
                        bool poi = family == CapturedAlphaMaterialFamily.Poiyomi ||
                            family == CapturedAlphaMaterialFamily.PoiyomiTwoPass;
                        if (family == CapturedAlphaMaterialFamily.Unsupported || (poi ? excludePoiyomi : excludeLilToon))
                            policy = policy.Restrict(Exclusion.Protected);
                    }
                    if (checkTextures && ReferencesProtectedTexture(material, blocks))
                        policy = policy.Restrict(Exclusion.Protected);
                }
            }
        }

        private bool ReferencesProtectedTexture(Material material, bool blocks)
        {
            if (!blocks && protectedTextures.TryGetValue(material, out var found)) return found;
            material.GetTexturePropertyNameIDs(textureIds);
            found = false;
            foreach (var id in textureIds)
                if (protectedObjects.Contains(Original(material.GetTexture(id))) || (blocks &&
                    (protectedObjects.Contains(Original(globalBlock.GetTexture(id))) ||
                     protectedObjects.Contains(Original(slotBlock.GetTexture(id))))))
                {
                    found = true;
                    break;
                }
            if (!blocks) protectedTextures.Add(material, found);
            return found;
        }

        // A combined body often lists the eye bones without using them on
        // every mesh part. Only positive weights are evidence for a slot.
        private bool[] WeightedEyeSlots(SkinnedMeshRenderer renderer)
        {
            if (renderer == null || renderer.sharedMesh == null) return null;
            var mesh = renderer.sharedMesh;
            var bones = renderer.bones;
            if (mesh.subMeshCount == 0 || !Array.Exists(bones, eyeBones.Contains)) return null;
            var slots = new bool[mesh.subMeshCount];
            if (!mesh.isReadable)
            {
                Array.Fill(slots, true);
                return slots;
            }
            var counts = mesh.GetBonesPerVertex();
            var weights = mesh.GetAllBoneWeights();
            var weighted = new bool[mesh.vertexCount];
            int offset = 0;
            for (int vertex = 0; vertex < counts.Length; vertex++)
            {
                int end = offset + counts[vertex];
                for (; offset < end; offset++)
                {
                    var weight = weights[offset];
                    if (weight.weight > 0 && (uint)weight.boneIndex < bones.Length &&
                        eyeBones.Contains(bones[weight.boneIndex])) weighted[vertex] = true;
                }
            }
            var indices = new List<int>();
            for (int slot = 0; slot < slots.Length; slot++)
            {
                mesh.GetIndices(indices, slot);
                foreach (var index in indices)
                    if (weighted[index])
                    {
                        slots[slot] = true;
                        break;
                    }
            }
            return slots;
        }

        internal static void FacialBindings(GameObject root, Action<Object> include)
        {
            foreach (var component in root.GetComponents<MonoBehaviour>())
            {
                if (component == null || component.GetType().FullName != "VRC.SDK3.Avatars.Components.VRCAvatarDescriptor")
                    continue;
                using var descriptor = new SerializedObject(component);
                include(descriptor.FindProperty("VisemeSkinnedMesh")?.objectReferenceValue);
                include(descriptor.FindProperty("customEyeLookSettings.eyelidsSkinnedMesh")?.objectReferenceValue);
                foreach (var field in EyeBones)
                    Eye(descriptor.FindProperty("customEyeLookSettings." + field)?.objectReferenceValue as Transform);
            }
            var animator = root.GetComponent<Animator>();
            if (animator != null && animator.isHuman)
            {
                Eye(animator.GetBoneTransform(HumanBodyBones.LeftEye));
                Eye(animator.GetBoneTransform(HumanBodyBones.RightEye));
            }

            void Eye(Transform bone)
            {
                if (bone == null || bone == root.transform || !bone.IsChildOf(root.transform)) return;
                foreach (var renderer in bone.GetComponentsInChildren<Renderer>(true)) include(renderer);
                include(bone);
            }
        }

        private static readonly string[] EyeBones =
            { "leftEye", "rightEye", "upperLeftEyelid", "upperRightEyelid", "lowerLeftEyelid", "lowerRightEyelid" };
    }
}
