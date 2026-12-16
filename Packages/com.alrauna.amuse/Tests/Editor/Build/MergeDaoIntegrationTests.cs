using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Semantics;
using Alrauna.Amuse.Editor.Semantics.LilToon;
using Alrauna.Amuse.Runtime;
using Alrauna.Amuse.Tests.Editor.Shared;
using nadena.dev.ndmf;
using nadena.dev.ndmf.platform;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Build
{
    /// <summary>
    /// Shared-material mode against the real installed d4rk. Two skinned
    /// renderers that d4rk merges hold lilToon slots that differ in one
    /// table color, so AMUSE gives both one generated material, and
    /// d4rk then merges them into one renderer with one slot. Spec
    /// sections 6.2 and 6.4.
    /// <para>
    /// The tests are gated by <see cref="VendorOptInGate.DaoIntegration"/>
    /// because d4rk writes and deletes project-level output under
    /// Assets. They run only in a disposable project.
    /// </para>
    /// </summary>
    public sealed class MergeDaoIntegrationTests
    {
        private const string D4rkHookTypeName =
            "d4rkpl4y3r.AvatarOptimizer.AvatarBuildHook, d4rkpl4y3r.d4rkavataroptimizer.Editor";

        private readonly GatedObjects _scope = new GatedObjects();

        private Func<BuildTarget> _originalTarget;

        private Dictionary<string, bool?> _savedD4rkPrefs;

        [SetUp]
        public void SetUp()
        {
            _originalTarget = AmusePlatformFinishPlugin.ActiveBuildTargetForTests;
            AmusePlatformFinishPlugin.ActiveBuildTargetForTests =
                () => BuildTarget.StandaloneWindows64;
            AmusePlatformFinishPass.PresenterForTests = subjects => false;
            _savedD4rkPrefs = D4rkTestFixture.SaveAndClearPrefs();
        }

        [TearDown]
        public void TearDown()
        {
            AmusePlatformFinishPlugin.ActiveBuildTargetForTests = _originalTarget;
            AmusePlatformFinishPass.PresenterForTests = null;
            D4rkTestFixture.RestorePrefs(_savedD4rkPrefs);
            _savedD4rkPrefs = null;
            _scope.Release();
            DeleteD4rkOutput();
        }

        /// <summary>
        /// The objects a gated test creates. A build may save them into
        /// an asset, so release destroys only the objects that are no
        /// asset, and deletes each asset that holds one through the
        /// asset database.
        /// </summary>
        internal sealed class GatedObjects
        {
            private readonly List<UnityEngine.Object> _objects = new List<UnityEngine.Object>();

            internal T Track<T>(T obj) where T : UnityEngine.Object
            {
                _objects.Add(obj);
                return obj;
            }

            internal void Release()
            {
                var assetPaths = new HashSet<string>(StringComparer.Ordinal);
                foreach (var obj in _objects)
                {
                    if (obj == null)
                    {
                        continue;
                    }

                    if (EditorUtility.IsPersistent(obj))
                    {
                        var path = AssetDatabase.GetAssetPath(obj);
                        if (!string.IsNullOrEmpty(path))
                        {
                            assetPaths.Add(path);
                        }

                        continue;
                    }

                    UnityEngine.Object.DestroyImmediate(obj);
                }

                _objects.Clear();
                foreach (var path in assetPaths)
                {
                    AssetDatabase.DeleteAsset(path);
                }
            }
        }

        /// <summary>
        /// The whole SDK preprocess chain, as an upload runs it. With
        /// Modular Avatar installed, d4rk runs after the NDMF passes, so
        /// it merges the two renderers that AMUSE gave one material, and
        /// their two slots become one. The merged avatar renders as the
        /// two renderers did.
        /// </summary>
        [Test]
        public void AfterD4rkTheTwoRenderersAreOneRendererWithOneSlotAndRenderAsBefore()
        {
            RequireDaoIntegration();
            var root = NewAvatar(_scope, "AMUSE d4rk shared pair");
            try
            {
                var sources = AddRedBluePair(_scope, root, "shared pair");
                var before = AtlasEndToEndTests.RenderQuad(sources.A);
                var digests = sources.Digests();

#if AMUSE_VRCSDK3_AVATARS
                var accepted = VRC.SDKBase.Editor.BuildPipeline
                    .VRCBuildPipelineCallbacks.OnPreprocessAvatar(root);
                Assert.That(accepted, Is.True,
                    "the SDK preprocess chain must accept the fixture avatar");
#else
                Assert.Ignore(
                    "The VRChat SDK is not installed in this project, so the" +
                    " installed callback dispatcher cannot be exercised.");
#endif

                var renderers = root.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                Assert.That(renderers, Has.Length.EqualTo(1),
                    "d4rk merges the two renderers into one");
                Assert.That(renderers[0].sharedMaterials, Has.Length.EqualTo(1),
                    "the two slots of one shared material become one slot");
                StringAssert.StartsWith(
                    MergeShaderSource.ShaderNamePrefix,
                    renderers[0].sharedMaterials[0].shader.name);
                Assert.That(
                    AtlasEndToEndTests.LargestChannelDifference(
                        before, AtlasEndToEndTests.RenderQuad(renderers[0])),
                    Is.LessThanOrEqualTo(1),
                    "the merged renderer renders as the two renderers did");
                Assert.That(sources.Digests(), Is.EqualTo(digests),
                    "every source mesh and material stays unchanged");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// Without Modular Avatar, d4rk and the NDMF passes share one
        /// callback order, so d4rk may run first. The test runs d4rk's
        /// own preprocess hook on the avatar, then the NDMF passes. d4rk
        /// merges the two renderers and keeps both materials, and the
        /// within-renderer mode of AMUSE then merges the two slots of
        /// d4rk's mesh into one.
        /// </summary>
        [Test]
        public void D4rkRunningBeforeAmuseWithoutModularAvatarStillYieldsOneSlot()
        {
            RequireDaoIntegration();
            var hookType = Type.GetType(D4rkHookTypeName);
            Assert.That(hookType, Is.Not.Null, "d4rk's build hook type must resolve");
            var root = NewAvatar(_scope, "AMUSE d4rk first");
            try
            {
                SetEmptyAnimationLayers(root);
                var sources = AddRedBluePair(_scope, root, "d4rk first");
                var before = AtlasEndToEndTests.RenderQuad(sources.A);
                var digests = sources.Digests();

                var hook = Activator.CreateInstance(hookType);
                var accepted = (bool)hookType.GetMethod("OnPreprocessAvatar")
                    .Invoke(hook, new object[] { root });
                Assert.That(accepted, Is.True, "d4rk must optimize the avatar");
                var merged = root.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                Assert.That(merged, Has.Length.EqualTo(1),
                    "fixture precondition: d4rk merges the two renderers");
                Assert.That(merged[0].sharedMaterials, Has.Length.EqualTo(2),
                    "fixture precondition: d4rk keeps both materials");

                var context = AvatarProcessor.ProcessAvatar(root, AmbientPlatform.DefaultPlatform);
                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the NDMF build must complete");

                var renderers = root.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                Assert.That(renderers, Has.Length.EqualTo(1));
                var state = context.GetState<AmusePlatformFinishState>();
                Assert.That(renderers[0].sharedMaterials, Has.Length.EqualTo(1),
                    "AMUSE merges the two slots of d4rk's mesh into one. UV0 dimension " +
                    renderers[0].sharedMesh.GetVertexAttributeDimension(
                        UnityEngine.Rendering.VertexAttribute.TexCoord0) + ", refusals: " +
                    string.Join("; ", state.MergeUseRefusals.Select(
                        record => record.Refusal + " " + record.Detail)));
                Assert.That(
                    AtlasEndToEndTests.LargestChannelDifference(
                        before, AtlasEndToEndTests.RenderQuad(renderers[0])),
                    Is.LessThanOrEqualTo(1),
                    "the merged slot renders as the two renderers did");
                Assert.That(sources.Digests(), Is.EqualTo(digests),
                    "every source mesh and material stays unchanged");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        // --- fixtures shared with the parity tests ------------------------

        /// <summary>
        /// Skips the test unless the gate is set and d4rk, lilToon and
        /// the VRChat SDK are installed.
        /// </summary>
        internal static void RequireDaoIntegration()
        {
            VendorOptInGate.Require(
                VendorOptInGate.DaoIntegration,
                "Set " + VendorOptInGate.DaoIntegration + "=1 in a"
                + " disposable public integration project to run this"
                + " test. d4rk writes and deletes project-level output.");
            FixtureAvatarIdentity.RequireVrcDescriptorSupport();
            if (string.IsNullOrEmpty(AssetDatabase.GUIDToAssetPath(
                    LilToonSourceAttestation.SupportedShaderGuid)))
            {
                Assert.Ignore("Vendor package absent: jp.lilxyzw.liltoon.");
            }
        }

        /// <summary>Deletes the project-level output d4rk writes.</summary>
        internal static void DeleteD4rkOutput()
        {
            const string daoOutputFolder = "Assets/d4rkAvatarOptimizer";
            if (AssetDatabase.IsValidFolder(daoOutputFolder))
            {
                AssetDatabase.DeleteAsset(daoOutputFolder);
            }
        }

        /// <summary>
        /// Gives the descriptor empty animation layer arrays, as the SDK
        /// inspector or its build chain sets them. d4rk reads both
        /// arrays (<c>GetAvDescriptorControllers</c>,
        /// <c>d4rkAvatarOptimizer.cs:735-741</c>), so its hook throws on
        /// a fresh descriptor when it runs without the SDK chain.
        /// </summary>
        private static void SetEmptyAnimationLayers(GameObject root)
        {
#if AMUSE_VRCSDK3_AVATARS
            var descriptor = root.GetComponent<
                VRC.SDK3.Avatars.Components.VRCAvatarDescriptor>();
            descriptor.baseAnimationLayers =
                new VRC.SDK3.Avatars.Components.VRCAvatarDescriptor.CustomAnimLayer[0];
            descriptor.specialAnimationLayers =
                new VRC.SDK3.Avatars.Components.VRCAvatarDescriptor.CustomAnimLayer[0];
#endif
        }

        /// <summary>
        /// An avatar with the VRChat descriptor, AMUSE with merging on
        /// and 1 MB of Extra Memory, and the d4rk component with the
        /// settings of the Standard presence and auto settings off.
        /// </summary>
        internal static GameObject NewAvatar(GatedObjects scope, string name)
        {
            var root = new GameObject(name);
            try
            {
                FixtureAvatarIdentity.AttachVrcDescriptor(root);
                var amuse = root.AddComponent<AmuseAvatarOptimizer>();
                FixtureProofScope.PinAllSizes(root);
                var serialized = new SerializedObject(amuse);
                serialized.FindProperty("_alphaSeparatorEnabled").boolValue = false;
                serialized.FindProperty("_materialMergingEnabled").boolValue = true;
                serialized.FindProperty("_extraMemoryMegabytes").intValue = 1;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                D4rkTestFixture.AddStandard(
                    root, settings => settings.FindProperty("DoAutoSettings").boolValue = false);
                return root;
            }
            catch
            {
                UnityEngine.Object.DestroyImmediate(root);
                throw;
            }
        }

        /// <summary>The source meshes and materials of a fixture.</summary>
        internal sealed class Sources
        {
            internal SkinnedMeshRenderer A;
            internal SkinnedMeshRenderer B;
            internal readonly List<Mesh> Meshes = new List<Mesh>();
            internal readonly List<Material> Materials = new List<Material>();

            /// <summary>Every serialized fact of each source, as text.</summary>
            internal string[] Digests()
            {
                return Meshes.Select(mesh => EditorJsonUtility.ToJson(mesh))
                    .Concat(Materials.Select(material => EditorJsonUtility.ToJson(material)))
                    .ToArray();
            }
        }

        /// <summary>
        /// Renderer A on the left half of the unit square with a red
        /// hidden-fallback lilToon slot, and renderer B on the right half
        /// with a blue one.
        /// </summary>
        internal static Sources AddRedBluePair(
            GatedObjects scope, GameObject root, string name)
        {
            var sources = new Sources();
            var red = NewHiddenFallbackLilToon(scope, name + " red", new Color(0.9f, 0.1f, 0.1f, 1f));
            var blue = NewHiddenFallbackLilToon(scope, name + " blue", new Color(0.1f, 0.2f, 0.9f, 1f));
            sources.A = AddSkinnedHalf(scope, root, "A", false, 1, red);
            sources.B = AddSkinnedHalf(scope, root, "B", true, 1, blue);
            sources.Meshes.Add(sources.A.sharedMesh);
            sources.Meshes.Add(sources.B.sharedMesh);
            sources.Materials.Add(red);
            sources.Materials.Add(blue);
            return sources;
        }

        /// <summary>
        /// An opaque lilToon 2.4.1 material whose VRChat fallback is
        /// hidden, so its color may differ inside a generated group.
        /// </summary>
        internal static Material NewHiddenFallbackLilToon(
            GatedObjects scope, string name, Color color)
        {
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(
                AssetDatabase.GUIDToAssetPath(LilToonSourceAttestation.SupportedShaderGuid));
            var material = scope.Track(new Material(shader) { name = name });
            material.SetColor("_Color", color);
            material.SetOverrideTag("VRCFallback", "Hidden");
            return material;
        }

        /// <summary>
        /// A skinned quad on the left or the right half of the unit
        /// square, with one bone, its own transform. With two submeshes,
        /// each holds one triangle of the quad.
        /// </summary>
        internal static SkinnedMeshRenderer AddSkinnedHalf(
            GatedObjects scope,
            GameObject root,
            string name,
            bool right,
            int submeshCount,
            params Material[] materials)
        {
            var left = right ? 0.5f : 0f;
            var mesh = scope.Track(new Mesh
            {
                name = name,
                vertices = new[]
                {
                    new Vector3(left, 0f, 0f),
                    new Vector3(left + 0.5f, 0f, 0f),
                    new Vector3(left, 1f, 0f),
                    new Vector3(left + 0.5f, 1f, 0f),
                },
                uv = new[]
                {
                    new Vector2(0f, 0f),
                    new Vector2(1f, 0f),
                    new Vector2(0f, 1f),
                    new Vector2(1f, 1f),
                },
            });
            if (submeshCount == 2)
            {
                mesh.subMeshCount = 2;
                mesh.SetTriangles(new[] { 0, 2, 1 }, 0);
                mesh.SetTriangles(new[] { 2, 3, 1 }, 1);
            }
            else
            {
                mesh.SetTriangles(new[] { 0, 2, 1, 2, 3, 1 }, 0);
            }

            mesh.boneWeights = Enumerable.Repeat(
                new BoneWeight { boneIndex0 = 0, weight0 = 1f }, 4).ToArray();
            mesh.bindposes = new[] { Matrix4x4.identity };
            var child = new GameObject(name);
            child.transform.SetParent(root.transform, false);
            var renderer = child.AddComponent<SkinnedMeshRenderer>();
            renderer.sharedMesh = mesh;
            renderer.bones = new[] { child.transform };
            renderer.rootBone = child.transform;
            renderer.sharedMaterials = materials;
            return renderer;
        }
    }
}
