using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Alrauna.Amuse.Editor.Core.Merge;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Alrauna.Amuse.Editor.Host
{
    /// <summary>
    /// Captures the d4rk state of one avatar: its presence on this build
    /// path and the renderer facts the merge prediction reads. It reads
    /// d4rk settings through <see cref="SerializedObject"/> and
    /// <see cref="EditorPrefs"/> only and calls no d4rk code. Spec
    /// section 6.2.
    /// <para>
    /// Line citations name the d4rk 4.7.5 sources under
    /// <c>Packages/d4rkpl4y3r.d4rkavataroptimizer/Editor/</c>. The rule
    /// file <c>d4rkAvatarOptimizer.cs</c> is identical in 4.7.6. Where
    /// AMUSE cannot read a d4rk fact exactly, the capture leans toward
    /// fewer predicted merges.
    /// </para>
    /// </summary>
    internal static class D4rkSettingsCapture
    {
        /// <summary>The d4rk versions whose merge rule the prediction pins.</summary>
        internal static readonly IReadOnlyCollection<string> PinnedVersions =
            new[] { "4.7.5", "4.7.6" };

        internal const string PackageName = "d4rkpl4y3r.d4rkavataroptimizer";

        // AvatarOptimizerSettings.cs:14
        private const string PrefsPrefix = "d4rkpl4y3r_AvatarOptimizer_";

        /// <summary>AvatarOptimizerSettings.cs:18, default false.</summary>
        internal const string DoOptimizeWithDefaultSettingsWhenNoComponentKey =
            PrefsPrefix + "DoOptimizeWithDefaultSettingsWhenNoComponent";

        /// <summary>AvatarOptimizerSettings.cs:24, default true.</summary>
        internal const string DoOptimizeInPlayModeKey =
            PrefsPrefix + "DoOptimizeInPlayMode";

        /// <summary>AvatarOptimizerSettings.cs:42, default 1024, at least 0.</summary>
        internal const string SharedMeshVertexCountExclusionThresholdKey =
            PrefsPrefix + "SharedMeshVertexCountExclusionThreshold";

        // The component is in the global namespace of this assembly.
        private const string ComponentTypeName = "d4rkAvatarOptimizer";
        private const string ComponentAssemblyName =
            "d4rkpl4y3r.d4rkavataroptimizer.Editor";

        /// <summary>
        /// Captures with the installed d4rk version and the active build
        /// target.
        /// </summary>
        internal static D4rkCapture Capture(
            GameObject avatarRoot,
            IEnumerable<AnimationClip> usedClips,
            bool isPlayMode)
        {
            return Capture(
                avatarRoot,
                usedClips,
                isPlayMode,
                InstalledVersion(),
                // d4rkAvatarOptimizer.cs:244 HasCustomShaderSupport.
                EditorUserBuildSettings.activeBuildTarget
                    == BuildTarget.StandaloneWindows64);
        }

        internal static D4rkCapture Capture(
            GameObject avatarRoot,
            IEnumerable<AnimationClip> usedClips,
            bool isPlayMode,
            string installedVersion,
            bool hasCustomShaderSupport)
        {
            if (avatarRoot == null)
            {
                throw new ArgumentNullException(nameof(avatarRoot));
            }

            if (usedClips == null)
            {
                throw new ArgumentNullException(nameof(usedClips));
            }

            // AvatarBuildHook.cs:30 active components only.
            var components = avatarRoot
                .GetComponentsInChildren<MonoBehaviour>(false)
                .Where(IsD4rkComponent)
                .ToList();

            // AvatarBuildHook.cs:31-35
            if (components.Count > 1)
            {
                return D4rkCapture.OfPresence(D4rkPresence.MultipleComponents);
            }

            // AvatarBuildHook.cs:37-44 d4rk adds a component with the
            // global default settings, which d4rk keeps in its
            // EditorPrefs keys.
            if (components.Count == 0)
            {
                return D4rkCapture.OfPresence(
                    EditorPrefs.GetBool(
                        DoOptimizeWithDefaultSettingsWhenNoComponentKey, false)
                        ? D4rkPresence.PendingUnknownSettings
                        : D4rkPresence.Absent);
            }

            var settings = new SerializedObject(components[0]);
            var applyOnUpload = settings.FindProperty("settings.ApplyOnUpload");
            var writeStatic = settings.FindProperty(
                "settings.WritePropertiesAsStaticValues");
            var mergeSkinned = settings.FindProperty("settings.MergeSkinnedMeshes");
            var shaderToggle = settings.FindProperty(
                "settings.MergeSkinnedMeshesWithShaderToggle");
            var naNimation = settings.FindProperty(
                "settings.MergeSkinnedMeshesWithNaNimation");
            var mergeStatic = settings.FindProperty(
                "settings.MergeStaticMeshesAsSkinned");
            var differentProperty = settings.FindProperty(
                "settings.MergeDifferentPropertyMaterials");
            var mmd = settings.FindProperty("settings.MMDCompatibility");
            var deleteUnused = settings.FindProperty(
                "settings.DeleteUnusedComponents");
            var allowDuplication = settings.FindProperty(
                "settings.AllowMeshDataDuplication");
            var excludeTransforms = settings.FindProperty("ExcludeTransforms");
            var excludeChildren = settings.FindProperty("ExcludeTransformChildren");
            if (applyOnUpload == null || writeStatic == null
                || mergeSkinned == null || shaderToggle == null
                || naNimation == null || mergeStatic == null
                || differentProperty == null || mmd == null
                || deleteUnused == null || allowDuplication == null
                || excludeTransforms == null || excludeChildren == null)
            {
                return D4rkCapture.OfPresence(D4rkPresence.PendingUnknownSettings);
            }

            // AvatarBuildHook.cs:52-56
            if (!applyOnUpload.boolValue)
            {
                return D4rkCapture.OfPresence(D4rkPresence.Absent);
            }

            // AvatarBuildHook.cs:59-64
            if (isPlayMode && !EditorPrefs.GetBool(DoOptimizeInPlayModeKey, true))
            {
                return D4rkCapture.OfPresence(D4rkPresence.Absent);
            }

            if (installedVersion == null
                || !PinnedVersions.Contains(installedVersion))
            {
                return D4rkCapture.OfPresence(D4rkPresence.VersionNotPinned);
            }

            // The raw values decide, so the auto value 2 counts as on
            // although d4rk resolves it by polygon count (:450-452).
            if (shaderToggle.intValue != 0
                || naNimation.intValue != 0
                || differentProperty.boolValue)
            {
                return D4rkCapture.OfPresence(
                    D4rkPresence.PendingWithIdChannelOptions);
            }

            if (EffectiveWritePropertiesAsStaticValues(
                    hasCustomShaderSupport,
                    writeStatic.boolValue,
                    mergeSkinned.boolValue,
                    shaderToggle.intValue,
                    differentProperty.boolValue))
            {
                return D4rkCapture.OfPresence(
                    D4rkPresence.PendingWithShaderRewrite);
            }

            // d4rkAvatarOptimizer.cs:1351 nothing merges.
            if (!mergeSkinned.boolValue)
            {
                return D4rkCapture.OfPresence(D4rkPresence.Absent);
            }

            // d4rkAvatarOptimizer.cs:262-264 the effective value.
            var mergeStaticMeshesAsSkinned =
                mergeSkinned.boolValue && mergeStatic.boolValue;
            var manualExclusions = new List<(Transform t, bool children)>();
            for (var i = 0; i < excludeTransforms.arraySize; i++)
            {
                var t = excludeTransforms.GetArrayElementAtIndex(i)
                    .objectReferenceValue as Transform;
                if (t == null)
                {
                    continue;
                }

                // :4263 a missing children flag means true.
                var children = i >= excludeChildren.arraySize
                    || excludeChildren.GetArrayElementAtIndex(i).boolValue;
                manualExclusions.Add((t, children));
            }

            var avatar = new AvatarScan(
                avatarRoot.transform,
                usedClips,
                mergeStaticMeshesAsSkinned,
                deleteUnused.boolValue,
                manualExclusions);
            return new D4rkCapture(
                D4rkPresence.PendingStandard,
                mergeStaticMeshesAsSkinned,
                mmd.boolValue,
                allowDuplication.boolValue,
                // AvatarOptimizerSettings.cs:42
                Math.Max(
                    EditorPrefs.GetInt(
                        SharedMeshVertexCountExclusionThresholdKey, 1024),
                    0),
                avatar.MergeBarrierPaths(),
                avatar.RendererFacts());
        }

        /// <summary>
        /// The clips the prediction reads for d4rk's
        /// <c>GetAllUsedAnimationClips</c> (d4rkAvatarOptimizer.cs:3475-3489):
        /// every clip of each descriptor controller, then the additive
        /// reference pose clips of those, transitively (:3456-3471).
        /// d4rk leaves out the FX layers it finds useless (:3397-3425).
        /// AMUSE keeps them, so it reads a superset. Extra clips only add
        /// toggles, barriers and curves, which predict fewer merges, and
        /// fewer exclusions of always disabled objects, where a wrong
        /// prediction only loses the saving (spec section 6.2). The
        /// renderers d4rk might merge never shrink by an extra clip,
        /// because <c>D4rkMergeRule.MayMerge</c> ignores every fact a
        /// clip decides.
        /// </summary>
        internal static List<AnimationClip> UsedAnimationClips(
            IEnumerable<RuntimeAnimatorController> descriptorControllers)
        {
            if (descriptorControllers == null)
            {
                throw new ArgumentNullException(nameof(descriptorControllers));
            }

            var clips = new List<AnimationClip>();
            var seen = new HashSet<AnimationClip>();
            foreach (var controller in descriptorControllers)
            {
                if (controller == null)
                {
                    continue;
                }

                foreach (var clip in controller.animationClips)
                {
                    if (clip != null && seen.Add(clip))
                    {
                        clips.Add(clip);
                    }
                }
            }

            for (var index = 0; index < clips.Count; index++)
            {
                var reference = AnimationUtility.GetAnimationClipSettings(clips[index])
                    .additiveReferencePoseClip;
                if (reference != null && seen.Add(reference))
                {
                    clips.Add(reference);
                }
            }

            return clips;
        }

        /// <summary>
        /// d4rkAvatarOptimizer.cs:246-248 <c>WritePropertiesAsStaticValues</c>
        /// with :251-253 <c>MergeSkinnedMeshesWithShaderToggle</c> and
        /// :265-267 <c>MergeDifferentPropertyMaterials</c> inlined.
        /// </summary>
        internal static bool EffectiveWritePropertiesAsStaticValues(
            bool hasCustomShaderSupport,
            bool writePropertiesAsStaticValues,
            bool mergeSkinnedMeshes,
            int mergeSkinnedMeshesWithShaderToggle,
            bool mergeDifferentPropertyMaterials)
        {
            var shaderToggle = hasCustomShaderSupport
                && mergeSkinnedMeshes
                && mergeSkinnedMeshesWithShaderToggle != 0;
            return hasCustomShaderSupport
                && (writePropertiesAsStaticValues
                    || shaderToggle
                    || mergeDifferentPropertyMaterials);
        }

        /// <summary>
        /// The version field of d4rk's <c>package.json</c>, or null when
        /// the package is not installed.
        /// </summary>
        internal static string InstalledVersion()
        {
            var info = UnityEditor.PackageManager.PackageInfo
                .FindForAssetPath("Packages/" + PackageName);
            if (info == null || string.IsNullOrEmpty(info.resolvedPath))
            {
                return null;
            }

            var manifest = Path.Combine(info.resolvedPath, "package.json");
            if (!File.Exists(manifest))
            {
                return null;
            }

            return JsonUtility.FromJson<PackageManifest>(
                File.ReadAllText(manifest)).version;
        }

        [Serializable]
        private sealed class PackageManifest
        {
#pragma warning disable 0649
            public string version;
#pragma warning restore 0649
        }

        // Invalidate conditional savings without running d4rk or repeating
        // the full prediction. Only the upload path feeds scene previews.
        internal static void AppendPreviewInputs(GameObject root, StringBuilder key)
        {
            key.Append('|').Append(EditorPrefs.GetBool(DoOptimizeWithDefaultSettingsWhenNoComponentKey, false))
                .Append(':').Append(EditorPrefs.GetInt(SharedMeshVertexCountExclusionThresholdKey, 1024));
            foreach (var component in root.GetComponentsInChildren<MonoBehaviour>(false))
            {
                if (!IsD4rkComponent(component)) continue;
                using var serialized = new SerializedObject(component);
                key.Append('|').Append(component.GetInstanceID())
                    .Append(':').Append(serialized.FindProperty("settings")?.contentHash)
                    .Append(':').Append(serialized.FindProperty("ExcludeTransforms")?.contentHash)
                    .Append(':').Append(serialized.FindProperty("ExcludeTransformChildren")?.contentHash);
            }
        }

        private static bool IsD4rkComponent(MonoBehaviour component)
        {
            if (component == null)
            {
                return false;
            }

            var type = component.GetType();
            return type.FullName == ComponentTypeName
                && type.Assembly.GetName().Name == ComponentAssemblyName;
        }

        private static bool IsRendererType(Type type)
        {
            return type != null && typeof(Renderer).IsAssignableFrom(type);
        }

        // d4rkAvatarOptimizer.cs:1268 the binding type derives from
        // VRC.Dynamics.ContactReceiver. AMUSE matches it by name.
        private static bool IsContactReceiverType(Type type)
        {
            for (; type != null; type = type.BaseType)
            {
                if (type.FullName == "VRC.Dynamics.ContactReceiver")
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// The avatar-wide facts d4rk derives from the hierarchy and the
        /// used clips.
        /// </summary>
        private sealed class AvatarScan
        {
            private readonly Transform _root;
            private readonly List<AnimationClip> _clips;
            private readonly bool _mergeStaticMeshesAsSkinned;
            private readonly bool _deleteUnusedComponents;
            private readonly List<(Transform t, bool children)> _manualExclusions;
            private readonly HashSet<string> _gameObjectTogglePaths =
                new HashSet<string>(StringComparer.Ordinal);
            private readonly HashSet<string> _contactReceiverAnimatedPaths =
                new HashSet<string>(StringComparer.Ordinal);
            private readonly HashSet<string> _behaviourTogglePaths =
                new HashSet<string>(StringComparer.Ordinal);
            private readonly HashSet<string> _independentTogglePaths;
            private int _nanKeys;
            private readonly Dictionary<(string path, int slot), HashSet<Material>> _swaps =
                new Dictionary<(string, int), HashSet<Material>>();

            internal AvatarScan(
                Transform root,
                IEnumerable<AnimationClip> clips,
                bool mergeStaticMeshesAsSkinned,
                bool deleteUnusedComponents,
                List<(Transform t, bool children)> manualExclusions)
            {
                _root = root;
                _clips = clips
                    .Where(c => c != null)
                    .Distinct()
                    .OrderBy(c => c.GetInstanceID())
                    .ToList();
                _mergeStaticMeshesAsSkinned = mergeStaticMeshesAsSkinned;
                _deleteUnusedComponents = deleteUnusedComponents;
                _manualExclusions = manualExclusions;

                foreach (var clip in _clips)
                {
                    foreach (var binding in AnimationUtility.GetCurveBindings(clip))
                    {
                        // :4268-4277
                        if (binding.type == typeof(GameObject)
                            && binding.propertyName == "m_IsActive")
                        {
                            _gameObjectTogglePaths.Add(binding.path);
                        }

                        if (binding.propertyName == "m_Enabled"
                            && (typeof(Behaviour).IsAssignableFrom(binding.type)
                                || IsRendererType(binding.type)))
                        {
                            _behaviourTogglePaths.Add(binding.path);
                        }

                        // :1266-1272 animated contact receivers.
                        if (IsContactReceiverType(binding.type))
                        {
                            _contactReceiverAnimatedPaths.Add(binding.path);
                        }
                    }

                    // :3731-3756 FindAllMaterialSwapMaterials.
                    foreach (var binding in AnimationUtility
                                 .GetObjectReferenceCurveBindings(clip))
                    {
                        if (IsContactReceiverType(binding.type))
                        {
                            _contactReceiverAnimatedPaths.Add(binding.path);
                        }

                        // :3694-3699 IsMaterialSwapBinding.
                        const string prefix = "m_Materials.Array.data[";
                        if (!IsRendererType(binding.type)
                            || !binding.propertyName.StartsWith(prefix, StringComparison.Ordinal)
                            || !binding.propertyName.EndsWith("]", StringComparison.Ordinal))
                        {
                            continue;
                        }

                        if (!int.TryParse(
                                binding.propertyName.Substring(
                                    prefix.Length,
                                    binding.propertyName.Length - prefix.Length - 1),
                                NumberStyles.None,
                                CultureInfo.InvariantCulture,
                                out var slot))
                        {
                            continue;
                        }

                        var key = (binding.path, slot);
                        if (!_swaps.TryGetValue(key, out var materials))
                        {
                            _swaps[key] = materials = new HashSet<Material>();
                        }

                        foreach (var frame in AnimationUtility
                                     .GetObjectReferenceCurve(clip, binding))
                        {
                            if (frame.value is Material material && material != null)
                            {
                                materials.Add(material);
                            }
                        }
                    }
                }

                _independentTogglePaths = IndependentTogglePaths();
            }

            /// <summary>
            /// :1658-1704 <c>FindAllPathsWithIndependentRendererAndGameObjectToggles</c>.
            /// </summary>
            private HashSet<string> IndependentTogglePaths()
            {
                var independent = new HashSet<string>(StringComparer.Ordinal);
                var withGameObjectToggle = new HashSet<string>(StringComparer.Ordinal);
                var withRendererToggle = new HashSet<string>(StringComparer.Ordinal);
                foreach (var clip in _clips)
                {
                    var gameObjectBindings =
                        new Dictionary<string, EditorCurveBinding>(StringComparer.Ordinal);
                    var rendererBindings =
                        new Dictionary<string, EditorCurveBinding>(StringComparer.Ordinal);
                    foreach (var binding in AnimationUtility.GetCurveBindings(clip))
                    {
                        if (binding.type == typeof(GameObject)
                            && binding.propertyName == "m_IsActive")
                        {
                            gameObjectBindings[binding.path] = binding;
                            withGameObjectToggle.Add(binding.path);
                        }
                        else if (IsRendererType(binding.type)
                                 && binding.propertyName == "m_Enabled")
                        {
                            rendererBindings[binding.path] = binding;
                            withRendererToggle.Add(binding.path);
                        }
                    }

                    foreach (var path in gameObjectBindings.Keys)
                    {
                        if (!rendererBindings.TryGetValue(path, out var rendererBinding))
                        {
                            independent.Add(path);
                            continue;
                        }

                        if (!CurvesHaveSameKeys(
                                AnimationUtility.GetEditorCurve(clip, gameObjectBindings[path]),
                                AnimationUtility.GetEditorCurve(clip, rendererBinding)))
                        {
                            independent.Add(path);
                        }
                    }

                    foreach (var path in rendererBindings.Keys)
                    {
                        if (!gameObjectBindings.ContainsKey(path))
                        {
                            independent.Add(path);
                        }
                    }
                }

                // :1702
                independent.RemoveWhere(path =>
                    !withGameObjectToggle.Contains(path)
                    || !withRendererToggle.Contains(path));
                return independent;
            }

            /// <summary>:1639-1655 <c>AnimationCurvesHaveSameKeys</c>.</summary>
            private static bool CurvesHaveSameKeys(AnimationCurve a, AnimationCurve b)
            {
                if (ReferenceEquals(a, b))
                {
                    return true;
                }

                if (a == null || b == null)
                {
                    return false;
                }

                var aKeys = a.keys;
                var bKeys = b.keys;
                if (aKeys.Length != bKeys.Length)
                {
                    return false;
                }

                for (var i = 0; i < aKeys.Length; i++)
                {
                    if (aKeys[i].value != bKeys[i].value
                        || aKeys[i].time != bKeys[i].time)
                    {
                        return false;
                    }
                }

                return true;
            }

            /// <summary>
            /// :4402 manual exclusions without children, and :4436 every
            /// GameObject toggle path. The shared-mesh barriers come from
            /// the renderer facts in the rule.
            /// </summary>
            internal List<string> MergeBarrierPaths()
            {
                var result = new HashSet<string>(_gameObjectTogglePaths, StringComparer.Ordinal);
                foreach (var (t, children) in _manualExclusions)
                {
                    if (!children)
                    {
                        result.Add(PathOf(t));
                    }
                }

                return result.OrderBy(p => p, StringComparer.Ordinal).ToList();
            }

            internal List<D4rkRendererFacts> RendererFacts()
            {
                var renderers = _root
                    .GetComponentsInChildren<Renderer>(true)
                    .Where(r => r is SkinnedMeshRenderer || r is MeshRenderer)
                    .ToList();
                var sharedMeshUsers = _root
                    .GetComponentsInChildren<SkinnedMeshRenderer>(true)
                    .Where(r => r.sharedMesh != null)
                    .GroupBy(r => r.sharedMesh)
                    .ToDictionary(g => g.Key, g => g.Count());
                var subtreeExclusions = SubtreeExclusions();
                var descriptor = DescriptorOf(_root);
                var visemeMesh = descriptor?.FindProperty("VisemeSkinnedMesh")
                    ?.objectReferenceValue as Renderer;
                var faceTrackingMeshes = FaceTrackingMeshes(descriptor);
                var contactReceivers = MaterialContactReceivers();
                var particleUses = ParticleSystemUses();

                var facts = new List<D4rkRendererFacts>();
                for (var index = 0; index < renderers.Count; index++)
                {
                    var renderer = renderers[index];
                    var path = PathOf(renderer.transform);
                    var mesh = MeshOf(renderer);
                    var materials = renderer.sharedMaterials;
                    var skinned = renderer as SkinnedMeshRenderer;
                    contactReceivers.TryGetValue(renderer, out var receivers);
                    var excluded = IsExcluded(renderer, mesh, subtreeExclusions);
                    facts.Add(new D4rkRendererFacts(
                        index,
                        path,
                        skinned != null,
                        excluded: excluded,
                        excludedBySubAnimatorOnly: excluded
                            && !IsExcluded(renderer, mesh, subtreeExclusions, false),
                        hasCloth: renderer.TryGetComponent<Cloth>(out _),
                        onRoot: renderer.transform == _root,
                        independentToggles: _independentTogglePaths.Contains(path),
                        layer: renderer.gameObject.layer,
                        shadowCasting: renderer.shadowCastingMode,
                        receiveShadows: renderer.receiveShadows,
                        rootBoneScaleSign: RootBoneScaleSign(renderer),
                        hasExtraMaterialSlots:
                            mesh != null && materials.Length > mesh.subMeshCount,
                        subMeshCount: mesh != null ? mesh.subMeshCount : 0,
                        particleSystemUses: particleUses.Contains(renderer),
                        disableBatchingMaterial: HasDisableBatching(path, materials),
                        animationCurveSignature:
                            AnimationCurveSignature(path, materials),
                        sharedMeshVertexCount:
                            skinned != null && mesh != null ? mesh.vertexCount : 0,
                        sharedMeshUserCount:
                            skinned != null && mesh != null ? sharedMeshUsers[mesh] : 0,
                        hasRendererChildren: HasRenderersAsChildren(renderer.transform),
                        isVisemeMesh: visemeMesh != null && visemeMesh == renderer,
                        isFaceTrackingMesh:
                            skinned != null && faceTrackingMeshes.Contains(skinned),
                        usesUv0Zw: UsesUv0Zw(mesh),
                        materialContactReceivers: receivers == null
                            ? string.Empty
                            : string.Join(
                                "\n",
                                receivers.OrderBy(p => p, StringComparer.Ordinal))));
                }

                return facts;
            }

            /// <summary>
            /// The renderer is not a merge candidate. :2009-2016 excluded,
            /// meshless or penetrator, :2006 no slot, :4421-4423 an
            /// exclusion with children covers the subtree, and :4682-4705
            /// <c>GetUsedComponentsInChildren</c> drops EditorOnly
            /// subtrees and, with Delete Unused Components, always
            /// disabled objects and renderers. With
            /// <paramref name="countSubAnimators"/> false, a sub animator
            /// above the renderer does not exclude it.
            /// </summary>
            private bool IsExcluded(
                Renderer renderer,
                Mesh mesh,
                HashSet<Transform> subtreeExclusions,
                bool countSubAnimators = true)
            {
                if (mesh == null || renderer.sharedMaterials.Length == 0)
                {
                    return true;
                }

                for (var t = renderer.transform; t != null; t = t.parent)
                {
                    // :4698
                    if (t.gameObject.CompareTag("EditorOnly"))
                    {
                        return true;
                    }

                    // :4282-4289 real-kiss meshes and penetrators, with
                    // their children.
                    if (subtreeExclusions.Contains(t))
                    {
                        return true;
                    }

                    if (t != _root)
                    {
                        var path = PathOf(t);

                        // :4310 always disabled GameObject.
                        if (_deleteUnusedComponents
                            && !t.gameObject.activeSelf
                            && !_gameObjectTogglePaths.Contains(path))
                        {
                            return true;
                        }

                        // :4281 Virtual Lens root with children.
                        if (path == "_VirtualLens_Root")
                        {
                            return true;
                        }

                        // :4260, :4373-4392 a sub animator excludes the
                        // paths it animates. AMUSE excludes its whole
                        // subtree.
                        if (countSubAnimators
                            && t.TryGetComponent<Animator>(out var animator)
                            && animator.runtimeAnimatorController != null)
                        {
                            return true;
                        }
                    }

                    // :4262-4265, :4394-4411 manual exclusions.
                    foreach (var (excluded, children) in _manualExclusions)
                    {
                        if (excluded == t
                            && (children || t == renderer.transform))
                        {
                            return true;
                        }
                    }

                    if (t == _root)
                    {
                        break;
                    }
                }

                // :4338-4339 a disabled renderer without a toggle.
                return _deleteUnusedComponents
                    && !renderer.enabled
                    && !_behaviourTogglePaths.Contains(PathOf(renderer.transform));
            }

            /// <summary>
            /// The per-clip relevant bindings of :1730-1771
            /// <c>IsRelevantBindingForSkinnedMeshMerge</c> on the
            /// renderer path, with :1639-1655 keys. NaNimation is off, so
            /// the :1765-1770 branch applies.
            /// </summary>
            private string AnimationCurveSignature(string path, Material[] materials)
            {
                var builder = new StringBuilder();
                var entries = new List<string>();
                foreach (var clip in _clips)
                {
                    entries.Clear();
                    foreach (var binding in AnimationUtility.GetCurveBindings(clip))
                    {
                        if (binding.path != path || !IsRelevant(binding, path, materials))
                        {
                            continue;
                        }

                        var entry = new StringBuilder();
                        entry.Append(binding.type.FullName).Append('|')
                            .Append(binding.propertyName);
                        var curve = AnimationUtility.GetEditorCurve(clip, binding);
                        foreach (var key in curve == null ? new Keyframe[0] : curve.keys)
                        {
                            entry.Append('|')
                                .Append(KeyText(key.time))
                                .Append(',')
                                .Append(KeyText(key.value));
                        }

                        entries.Add(entry.ToString());
                    }

                    if (entries.Count == 0)
                    {
                        continue;
                    }

                    entries.Sort(StringComparer.Ordinal);
                    builder.Append("clip ")
                        .Append(clip.GetInstanceID().ToString(CultureInfo.InvariantCulture))
                        .Append('\n');
                    foreach (var entry in entries)
                    {
                        builder.Append(entry).Append('\n');
                    }
                }

                return builder.ToString();
            }

            /// <summary>
            /// d4rk compares keys with != (:1651), so a NaN key never
            /// matches. Each NaN gets a text no other key shares. The
            /// receiver fingerprint uses the same text.
            /// </summary>
            private string KeyText(float value)
            {
                return float.IsNaN(value)
                    ? "NaN#" + (_nanKeys++).ToString(CultureInfo.InvariantCulture)
                    : value.ToString("R", CultureInfo.InvariantCulture);
            }

            private bool IsRelevant(
                EditorCurveBinding binding, string path, Material[] materials)
            {
                if (IsRendererType(binding.type))
                {
                    // :1731-1758 a material property that no slot or swap
                    // material of the renderer has is ignored.
                    const string prefix = "material.";
                    if (binding.propertyName.StartsWith(prefix, StringComparison.Ordinal))
                    {
                        var property = binding.propertyName
                            .Substring(prefix.Length).Split(new[] { '.' }, 2)[0];
                        if (!PropertyExists(path, materials, property))
                        {
                            return false;
                        }
                    }

                    // :1767
                    return !binding.propertyName.StartsWith(
                        "blendShape.", StringComparison.Ordinal);
                }

                // :1768-1769
                return binding.type == typeof(GameObject)
                    && binding.propertyName == "m_IsActive";
            }

            private bool PropertyExists(string path, Material[] materials, string property)
            {
                for (var i = 0; i < materials.Length; i++)
                {
                    if (materials[i] != null && materials[i].HasProperty(property))
                    {
                        return true;
                    }

                    if (_swaps.TryGetValue((path, i), out var swaps)
                        && swaps.Any(m => m != null && m.HasProperty(property)))
                    {
                        return true;
                    }
                }

                return false;
            }

            /// <summary>
            /// :1370-1381 with :1342-1347 <c>MaterialHasDisableBatching</c>.
            /// :3702-3711 drops swaps beyond the slot count.
            /// </summary>
            private bool HasDisableBatching(string path, Material[] materials)
            {
                for (var i = 0; i < materials.Length; i++)
                {
                    if (HasDisableBatching(materials[i]))
                    {
                        return true;
                    }

                    if (_swaps.TryGetValue((path, i), out var swaps)
                        && swaps.Any(HasDisableBatching))
                    {
                        return true;
                    }
                }

                return false;
            }

            private static bool HasDisableBatching(Material material)
            {
                return material != null
                    && material.GetTag("DisableBatching", false, "false")
                        .ToLowerInvariant() == "true";
            }

            /// <summary>
            /// :1235-1257 <c>GetParticleSystemsUsingRenderer</c> with the
            /// :1368 test. AMUSE reads every particle system, used or not.
            /// </summary>
            private HashSet<Renderer> ParticleSystemUses()
            {
                var result = new HashSet<Renderer>();
                foreach (var ps in _root.GetComponentsInChildren<ParticleSystem>(true))
                {
                    var shape = ps.shape;
                    Renderer renderer = shape.shapeType == ParticleSystemShapeType.SkinnedMeshRenderer
                        ? shape.skinnedMeshRenderer
                        : null;
                    renderer = shape.shapeType == ParticleSystemShapeType.MeshRenderer
                        ? shape.meshRenderer
                        : renderer;
                    if (renderer != null
                        && (!shape.useMeshMaterialIndex || renderer is MeshRenderer))
                    {
                        result.Add(renderer);
                    }
                }

                return result;
            }

            /// <summary>
            /// :1458-1472 <c>HasRenderersAsChildren</c>.
            /// </summary>
            private bool HasRenderersAsChildren(Transform t)
            {
                foreach (Transform child in t)
                {
                    if (child.TryGetComponent<Renderer>(out var r)
                        && (r is SkinnedMeshRenderer
                            || (r is MeshRenderer && _mergeStaticMeshesAsSkinned)))
                    {
                        return true;
                    }

                    if (HasRenderersAsChildren(child))
                    {
                        return true;
                    }
                }

                return false;
            }

            /// <summary>
            /// The automatic exclusions that include their children:
            /// :4282-4288 the first skinned child of the parent of a
            /// real-kiss mouth sender, and :4289 every penetrator.
            /// </summary>
            private HashSet<Transform> SubtreeExclusions()
            {
                var result = new HashSet<Transform>();
                foreach (var component in _root.GetComponentsInChildren<MonoBehaviour>(true))
                {
                    if (component == null
                        || component.GetType().Name != "VRCContactSender")
                    {
                        continue;
                    }

                    var tags = new SerializedObject(component).FindProperty("collisionTags");
                    var parent = component.transform.parent;
                    if (tags == null || !tags.isArray || parent == null)
                    {
                        continue;
                    }

                    var isMouth = false;
                    for (var i = 0; i < tags.arraySize && !isMouth; i++)
                    {
                        isMouth = tags.GetArrayElementAtIndex(i).stringValue
                            == "superneko.realkiss.contact.mouth";
                    }

                    if (!isMouth)
                    {
                        continue;
                    }

                    foreach (Transform child in parent)
                    {
                        if (child.TryGetComponent<SkinnedMeshRenderer>(out _))
                        {
                            result.Add(child);
                            break;
                        }
                    }
                }

                foreach (var penetrator in Penetrators())
                {
                    result.Add(penetrator.transform);
                }

                return result;
            }

            /// <summary>:4639-4661 <c>FindAllPenetrators</c>.</summary>
            private HashSet<Renderer> Penetrators()
            {
                var result = new HashSet<Renderer>();
                foreach (var light in _root.GetComponentsInChildren<Light>(true))
                {
                    if (!IsDpsTipLight(light))
                    {
                        continue;
                    }

                    var candidate = light.transform;
                    while (candidate != null && !IsDpsRoot(candidate))
                    {
                        candidate = candidate.parent;
                    }

                    if (candidate != null)
                    {
                        result.Add(candidate.GetComponentsInChildren<MeshRenderer>(true).First());
                    }
                }

                foreach (var renderer in _root.GetComponentsInChildren<Renderer>(true))
                {
                    if (IsTpsRoot(renderer.transform) || IsSpsRoot(renderer.transform))
                    {
                        result.Add(renderer);
                    }
                }

                return result;
            }

            // :4584-4589
            private static bool IsDpsTipLight(Light light)
            {
                return light.type == LightType.Point
                    && light.renderMode == LightRenderMode.ForceVertex
                    && light.color.r < 0.01 && light.color.g < 0.01 && light.color.b < 0.01
                    && light.range % 0.1 - 0.09 < 0.001;
            }

            // :4591-4606
            private static bool IsDpsRoot(Transform t)
            {
                if (t.GetComponentsInChildren<Light>(true).Count(IsDpsTipLight) != 1)
                {
                    return false;
                }

                var renderers = t.GetComponentsInChildren<MeshRenderer>(true);
                if (renderers.Length != 1 || renderers[0].sharedMaterials.Length == 0)
                {
                    return false;
                }

                var material = renderers[0].sharedMaterials[0];
                return material != null && material.HasProperty("_Length");
            }

            // :4608-4621
            private static bool IsTpsRoot(Transform t)
            {
                var renderers = t.GetComponentsInChildren<Renderer>(true);
                if (renderers.Length != 1 || renderers[0].sharedMaterials.Length == 0)
                {
                    return false;
                }

                var material = renderers[0].sharedMaterials[0];
                return material != null
                    && material.HasProperty("_TPSPenetratorEnabled")
                    && material.GetFloat("_TPSPenetratorEnabled") > 0.5f;
            }

            // :4623-4636
            private static bool IsSpsRoot(Transform t)
            {
                return t.GetComponentsInChildren<Renderer>(true).Any(r =>
                {
                    if (r.sharedMaterials.Length == 0)
                    {
                        return false;
                    }

                    var material = r.sharedMaterials[0];
                    return material != null
                        && (material.HasProperty("_SPS_Length")
                            || material.HasProperty("_SPS_BakedLength")
                            || material.HasProperty("_SPS_Configured"));
                });
            }

            /// <summary>
            /// :971-994 the face tracking meshes: the first 16 entries
            /// of an enabled descriptor's list, inside the avatar.
            /// </summary>
            private HashSet<SkinnedMeshRenderer> FaceTrackingMeshes(SerializedObject descriptor)
            {
                var result = new HashSet<SkinnedMeshRenderer>();
                var enabled = descriptor?.FindProperty("enableFaceTracking");
                var meshes = descriptor?.FindProperty("faceTrackingMeshes");
                if (enabled == null || meshes == null || !enabled.boolValue)
                {
                    return result;
                }

                for (var i = 0; i < meshes.arraySize && i < 16; i++)
                {
                    if (meshes.GetArrayElementAtIndex(i).objectReferenceValue
                            is SkinnedMeshRenderer mesh
                        && mesh != null
                        && mesh.transform.IsChildOf(_root))
                    {
                        result.Add(mesh);
                    }
                }

                return result;
            }

            /// <summary>
            /// The setting fields that d4rk's <c>MatchSettings</c> compares,
            /// copied from <c>Util/MaterialContactWrapper.cs:73-96</c>
            /// <c>s_settingFieldNames</c>.
            /// </summary>
            private static readonly string[] ReceiverSettingFieldNames =
            {
                "allowSelf", "allowOthers", "useFaceProximity", "receiverType",
                "parameter", "minVelocity", "writeToMaterialsContactTags",
                "separateShaderParameter", "advancedParameters", "contentTypes",
                "localOnly", "collisionTags", "shapeType", "radius", "size",
                "height", "position", "rotation",
            };

            /// <summary>
            /// :1261-1279 and :1298-1320 the material contact wrappers that
            /// target each renderer, as keys. A receiver on a transform
            /// that a used clip animates is its own wrapper (:1266-1276),
            /// keyed by path and component index. Other receivers of one
            /// transform share a wrapper when <c>MatchSettings</c>
            /// (MaterialContactWrapper.cs:103-115) matches, keyed by path
            /// and a settings fingerprint. A setting AMUSE cannot read
            /// falls back to the component index key.
            /// </summary>
            private Dictionary<Renderer, List<string>> MaterialContactReceivers()
            {
                var result = new Dictionary<Renderer, List<string>>();
                foreach (var component in _root.GetComponentsInChildren<MonoBehaviour>(true))
                {
                    if (component == null
                        || component.GetType().Name != "VRCContactReceiver")
                    {
                        continue;
                    }

                    var serialized = new SerializedObject(component);
                    var targets = serialized.FindProperty("shaderTargetRenderers");
                    if (targets == null || !targets.isArray)
                    {
                        continue;
                    }

                    // MaterialContactWrapper.cs:124-129 IsMaterialContact.
                    var writeToMaterials = serialized.FindProperty("writeToMaterials");
                    if (writeToMaterials != null
                        && writeToMaterials.propertyType == SerializedPropertyType.Boolean
                        && !writeToMaterials.boolValue)
                    {
                        continue;
                    }

                    var path = PathOf(component.transform);
                    var fingerprint = _contactReceiverAnimatedPaths.Contains(path)
                        ? null
                        : SettingsFingerprint(component, serialized);
                    var key = fingerprint == null
                        ? path + "#" + Array.IndexOf(component.GetComponents<Component>(), component)
                            .ToString(CultureInfo.InvariantCulture)
                        : path + "|" + fingerprint;
                    for (var i = 0; i < targets.arraySize; i++)
                    {
                        if (targets.GetArrayElementAtIndex(i).objectReferenceValue
                                is Renderer target
                            && target != null)
                        {
                            if (!result.TryGetValue(target, out var keys))
                            {
                                result[target] = keys = new List<string>();
                            }

                            if (!keys.Contains(key))
                            {
                                keys.Add(key);
                            }
                        }
                    }
                }

                return result;
            }

            /// <summary>
            /// The values <c>MatchSettings</c> compares: <c>enabled</c>, the
            /// root transform (<c>rootTransform</c>, else the receiver's own
            /// transform), and every setting field. Null when a value cannot
            /// be read.
            /// </summary>
            private string SettingsFingerprint(
                MonoBehaviour receiver, SerializedObject serialized)
            {
                var rootProperty = serialized.FindProperty("rootTransform");
                if (rootProperty == null
                    || rootProperty.propertyType != SerializedPropertyType.ObjectReference)
                {
                    return null;
                }

                var root = rootProperty.objectReferenceValue as Transform;
                var builder = new StringBuilder();
                builder.Append(receiver.enabled ? "on" : "off").Append(';')
                    .Append((root != null ? root : receiver.transform).GetInstanceID()
                        .ToString(CultureInfo.InvariantCulture));
                foreach (var name in ReceiverSettingFieldNames)
                {
                    var property = serialized.FindProperty(name);
                    if (property == null || !AppendValue(builder, property))
                    {
                        return null;
                    }
                }

                return builder.ToString();
            }

            /// <summary>
            /// Appends a property and every child to the fingerprint. False
            /// for a property type AMUSE does not read. A string is read
            /// whole and its char array is not entered. A NaN component
            /// gets a text no other value shares, so it never matches, as
            /// with the == of Vector3 and Quaternion equality.
            /// </summary>
            private bool AppendValue(StringBuilder builder, SerializedProperty property)
            {
                var iterator = property.Copy();
                var end = property.GetEndProperty();
                do
                {
                    builder.Append(';').Append(iterator.propertyPath).Append('=');
                    switch (iterator.propertyType)
                    {
                        case SerializedPropertyType.Generic:
                            break;
                        case SerializedPropertyType.ArraySize:
                        case SerializedPropertyType.Integer:
                            builder.Append(iterator.longValue.ToString(CultureInfo.InvariantCulture));
                            break;
                        case SerializedPropertyType.Enum:
                            builder.Append(iterator.intValue.ToString(CultureInfo.InvariantCulture));
                            break;
                        case SerializedPropertyType.Boolean:
                            builder.Append(iterator.boolValue ? '1' : '0');
                            break;
                        case SerializedPropertyType.Float:
                            builder.Append(KeyText(iterator.floatValue));
                            break;
                        case SerializedPropertyType.String:
                            builder.Append(iterator.stringValue.Length.ToString(CultureInfo.InvariantCulture))
                                .Append(':').Append(iterator.stringValue);
                            break;
                        case SerializedPropertyType.Vector3:
                            var v = iterator.vector3Value;
                            builder.Append(KeyText(v.x)).Append(',')
                                .Append(KeyText(v.y)).Append(',')
                                .Append(KeyText(v.z));
                            break;
                        case SerializedPropertyType.Quaternion:
                            var q = iterator.quaternionValue;
                            builder.Append(KeyText(q.x)).Append(',')
                                .Append(KeyText(q.y)).Append(',')
                                .Append(KeyText(q.z)).Append(',')
                                .Append(KeyText(q.w));
                            break;
                        default:
                            return false;
                    }
                }
                while (iterator.Next(iterator.propertyType != SerializedPropertyType.String)
                       && !SerializedProperty.EqualContents(iterator, end));

                return true;
            }

            private static SerializedObject DescriptorOf(Transform root)
            {
                foreach (var component in root.GetComponents<MonoBehaviour>())
                {
                    if (component != null
                        && component.GetType().Name == "VRCAvatarDescriptor")
                    {
                        return new SerializedObject(component);
                    }
                }

                return null;
            }

            // :1450-1456 RenderersHaveSameRootBoneScaleSign with the
            // GetRootBone extension (Util/ExtensionMethods.cs:49-60).
            private static Vector3Int RootBoneScaleSign(Renderer renderer)
            {
                var bone = renderer is SkinnedMeshRenderer skinned && skinned.rootBone != null
                    ? skinned.rootBone
                    : renderer.transform;
                var scale = bone.lossyScale;
                return new Vector3Int(
                    (int)Mathf.Sign(scale.x),
                    (int)Mathf.Sign(scale.y),
                    (int)Mathf.Sign(scale.z));
            }

            // :1386-1402 UsesUV0ZW.
            private static bool UsesUv0Zw(Mesh mesh)
            {
                if (mesh == null)
                {
                    return false;
                }

                for (var i = 0; i < mesh.vertexAttributeCount; i++)
                {
                    var attribute = mesh.GetVertexAttribute(i);
                    if (attribute.attribute == VertexAttribute.TexCoord0
                        && (attribute.dimension == 3 || attribute.dimension == 4))
                    {
                        return true;
                    }
                }

                return false;
            }

            // Util/ExtensionMethods.cs:33-47 GetSharedMesh.
            private static Mesh MeshOf(Renderer renderer)
            {
                if (renderer is SkinnedMeshRenderer skinned)
                {
                    return skinned.sharedMesh;
                }

                return renderer.TryGetComponent<MeshFilter>(out var filter)
                    ? filter.sharedMesh
                    : null;
            }

            // :1126-1137 GetTransformPathTo.
            private string PathOf(Transform t)
            {
                if (t == _root)
                {
                    return string.Empty;
                }

                var path = t.name;
                while ((t = t.parent) != _root)
                {
                    if (t == null)
                    {
                        return null;
                    }

                    path = t.name + "/" + path;
                }

                return path;
            }
        }
    }
}
