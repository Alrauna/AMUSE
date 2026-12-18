using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Analysis;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Semantics.LilToon;
using Alrauna.Amuse.Tests.Editor.Shared;
using nadena.dev.ndmf.animator;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Build
{
    /// <summary>
    /// The merge analysis of a scene avatar: the plan it admits against
    /// Extra Memory and the refusals it collects. Every fixture material
    /// is a real installed lilToon 2.4.1 material whose VRChat fallback
    /// is hidden, so its color may differ inside a generated group. The
    /// analysis only reads, as the inspector preview runs it. Spec
    /// sections 6.3, 6.4 and 6.10.
    /// </summary>
    public sealed class MergeAnalysisTests
    {
        private const string TempFolder = "Assets/AmuseTests_MergeAnalysis";

        private static readonly Color Red = new Color(0.9f, 0.1f, 0.1f, 1f);

        private static readonly Color Blue = new Color(0.1f, 0.2f, 0.9f, 1f);

        private readonly TestTransientScope _scope =
            new TestTransientScope(TempFolder);

        private Dictionary<string, bool?> _savedD4rkPrefs;

        [SetUp]
        public void SetUp()
        {
            _savedD4rkPrefs = D4rkTestFixture.SaveAndClearPrefs();
        }

        [TearDown]
        public void TearDown()
        {
            D4rkTestFixture.RestorePrefs(_savedD4rkPrefs);
            _savedD4rkPrefs = null;
            _scope.TearDown();
        }

        /// <summary>
        /// --- Falsifier 1: a budget that drops a generated group and
        /// lets nothing fall back to stage 1. The renderer holds
        /// [A, A, B, B], where A and B differ in a table color. At
        /// 0 MB the generated group of all four slots does not fit, but
        /// the canonical groups {A, A} and {B, B} add no bytes, so both
        /// form and no slot refuses. ---
        /// </summary>
        [Test]
        public void ADroppedGeneratedGroupFallsBackToTheCanonicalGroupsOfItsEqualSlots()
        {
            var root = NewRoot("AMUSE analysis fallback", 0, allowDrawOrderChange: false);
            try
            {
                var a = NewMaterial("analysis a", Red);
                var b = NewMaterial("analysis b", Blue);
                NewMeshRenderer(root, "body", 4, a, a, b, b);

                var analysis = Analyze(root);

                Assert.That(analysis.Refusals.Select(Describe), Is.Empty,
                    "a slot that merges in a kept group refuses nothing");
                Assert.That(
                    analysis.Plan.Groups.Select(group => Describe(analysis, group)),
                    Is.EqualTo(new[]
                    {
                        "WithinRenderer Canonical body0 body1",
                        "WithinRenderer Canonical body2 body3",
                    }));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// --- Falsifier 2: a fallback that drops the refusal when it
        /// finds no stage 1 partner. [A, B] at 0 MB has no live-equal
        /// pair, so both slots keep the budget refusal that dropped
        /// their generated group. ---
        /// </summary>
        [Test]
        public void ASlotWithoutAnEqualPartnerKeepsTheBudgetRefusal()
        {
            var root = NewRoot("AMUSE analysis no partner", 0, allowDrawOrderChange: false);
            try
            {
                NewMeshRenderer(
                    root, "body", 2, NewMaterial("analysis a", Red), NewMaterial("analysis b", Blue));

                var analysis = Analyze(root);

                Assert.That(analysis.Plan.Groups, Is.Empty);
                Assert.That(analysis.Refusals.Select(Describe), Is.EqualTo(new[]
                {
                    "body0 ExtraMemoryBudget",
                    "body1 ExtraMemoryBudget",
                }));
                Assert.That(analysis.Refusals[0].Detail,
                    Does.EndWith("Extra Memory allows 0.0 MB (0 bytes)."));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// --- Falsifier 3: a fallback that joins equal slots after
        /// planning and skips the draw order rule. [A, B, A] at 0 MB:
        /// B lies between the two A slots in the same queue. With Allow
        /// Draw Order Change off, the A slots stay apart and every slot
        /// keeps the budget refusal. With it on, the A slots merge. ---
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void TheFallbackKeepsTheDrawOrderRule(bool allowDrawOrderChange)
        {
            var root = NewRoot("AMUSE analysis order", 0, allowDrawOrderChange);
            try
            {
                var a = NewMaterial("analysis a", Red);
                NewMeshRenderer(root, "body", 3, a, NewMaterial("analysis b", Blue), a);

                var analysis = Analyze(root);

                if (allowDrawOrderChange)
                {
                    Assert.That(
                        analysis.Plan.Groups.Select(group => Describe(analysis, group)),
                        Is.EqualTo(new[] { "WithinRenderer Canonical body0 body2" }));
                    Assert.That(analysis.Refusals.Select(Describe), Is.EqualTo(new[]
                    {
                        "body1 ExtraMemoryBudget",
                    }));
                }
                else
                {
                    Assert.That(analysis.Plan.Groups, Is.Empty);
                    Assert.That(analysis.Refusals.Select(Describe), Is.EqualTo(new[]
                    {
                        "body0 ExtraMemoryBudget",
                        "body1 ExtraMemoryBudget",
                        "body2 ExtraMemoryBudget",
                    }));
                }
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// --- Falsifier 4: a fallback that always replaces the
        /// generated group. With 1 MB the generated group of
        /// [A, A, B, B] fits, so it stays one group of four slots. ---
        /// </summary>
        [Test]
        public void AGeneratedGroupThatFitsStaysGenerated()
        {
            var root = NewRoot("AMUSE analysis fits", 1, allowDrawOrderChange: false);
            try
            {
                var a = NewMaterial("analysis a", Red);
                var b = NewMaterial("analysis b", Blue);
                NewMeshRenderer(root, "body", 4, a, a, b, b);

                var analysis = Analyze(root);

                Assert.That(analysis.Refusals.Select(Describe), Is.Empty);
                Assert.That(
                    analysis.Plan.Groups.Select(group => Describe(analysis, group)),
                    Is.EqualTo(new[] { "WithinRenderer Generated body0 body1 body2 body3" }));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// --- Falsifier 5: a fallback that forms a shared canonical
        /// group where d4rk would change the draw order. Under the
        /// pending Standard d4rk, renderers A = [X, X2] and B hold
        /// three live-equal materials X, X2 and X' and one other
        /// material Y. Allow Draw Order Change is off. At 0 MB the
        /// shared generated group of all four slots does not fit. When
        /// B = [X', Y], X' draws first on B, so the canonical shared
        /// group {X, X2, X'} forms and Y keeps the budget refusal. When
        /// B = [Y, X'], d4rk would draw X' ahead of Y, so no shared
        /// group forms. A still merges its own equal slots, and both
        /// slots of B keep the budget refusal. ---
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void ADroppedSharedGroupFallsBackOnlyWhereD4rkKeepsTheDrawOrder(bool otherFirstOnB)
        {
            var root = NewRoot("AMUSE analysis shared", 1, allowDrawOrderChange: false);
            try
            {
                D4rkTestFixture.AddStandard(root);
                var x = NewMaterial("analysis x", Red, 0f);
                var x2 = NewMaterial("analysis x2", Red, 1f);
                var xPrime = NewMaterial("analysis x prime", Red, 2f);
                var y = NewMaterial("analysis y", Blue);
                NewSkinned(root, "A", x, x2);
                if (otherFirstOnB)
                {
                    NewSkinned(root, "B", y, xPrime);
                }
                else
                {
                    NewSkinned(root, "B", xPrime, y);
                }

                var fits = Analyze(root);
                Assert.That(
                    fits.Plan.Groups.Select(group => Describe(fits, group)),
                    Is.EqualTo(new[] { "SharedForD4rk Generated A0 A1 B0 B1" }),
                    "fixture precondition: with 1 MB the shared generated group forms");
                var optimizer = new SerializedObject(
                    root.GetComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>());
                optimizer.FindProperty("_extraMemoryMegabytes").intValue = 0;
                optimizer.ApplyModifiedPropertiesWithoutUndo();

                var analysis = Analyze(root);

                if (otherFirstOnB)
                {
                    Assert.That(
                        analysis.Plan.Groups.Select(group => Describe(analysis, group)),
                        Is.EqualTo(new[] { "WithinRenderer Canonical A0 A1" }));
                    Assert.That(analysis.Refusals.Select(Describe), Is.EqualTo(new[]
                    {
                        "B0 ExtraMemoryBudget",
                        "B1 ExtraMemoryBudget",
                    }));
                }
                else
                {
                    Assert.That(
                        analysis.Plan.Groups.Select(group => Describe(analysis, group)),
                        Is.EqualTo(new[] { "SharedForD4rk Canonical A0 A1 B0" }));
                    Assert.That(analysis.Refusals.Select(Describe), Is.EqualTo(new[]
                    {
                        "B1 ExtraMemoryBudget",
                    }));
                }
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        // --- fixtures ------------------------------------------------------

        private GameObject NewRoot(string name, int extraMemoryMegabytes, bool allowDrawOrderChange)
        {
            var root = new GameObject(name);
            var component = root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            var serialized = new SerializedObject(component);
            serialized.FindProperty("_alphaSeparatorEnabled").boolValue = false;
            serialized.FindProperty("_materialMergingEnabled").boolValue = true;
            serialized.FindProperty("_extraMemoryMegabytes").intValue = extraMemoryMegabytes;
            serialized.FindProperty("_allowDrawOrderChange").boolValue = allowDrawOrderChange;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            return root;
        }

        /// <summary>
        /// An opaque lilToon 2.4.1 material with a hidden VRChat
        /// fallback. Its second main texture is off, so its angle is
        /// dead, and two materials that differ only in it are
        /// live-equal but not equal in content.
        /// </summary>
        private Material NewMaterial(string name, Color color, float deadAngle = 0f)
        {
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(
                AssetDatabase.GUIDToAssetPath(LilToonSourceAttestation.SupportedShaderGuid));
            Assert.That(shader, Is.Not.Null,
                "fixture precondition: the installed lilToon shader must load by its pinned GUID");
            var material = _scope.Track(new Material(shader) { name = name });
            material.SetColor("_Color", color);
            material.SetFloat("_UseMain2ndTex", 0f);
            material.SetFloat("_Main2ndTexAngle", deadAngle);
            material.SetOverrideTag("VRCFallback", "Hidden");
            return material;
        }

        /// <summary>One triangle of the unit quad per submesh.</summary>
        private Mesh NewMesh(int submeshCount)
        {
            var mesh = _scope.Track(new Mesh
            {
                vertices = new[]
                {
                    Vector3.zero, Vector3.right, Vector3.up, Vector3.right + Vector3.up,
                },
                uv = new[]
                {
                    new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f),
                },
            });
            mesh.subMeshCount = submeshCount;
            for (var submesh = 0; submesh < submeshCount; submesh++)
            {
                mesh.SetTriangles(submesh % 2 == 0 ? new[] { 0, 2, 1 } : new[] { 2, 3, 1 }, submesh);
            }

            return mesh;
        }

        private void NewMeshRenderer(
            GameObject root, string name, int submeshCount, params Material[] materials)
        {
            var child = new GameObject(name);
            child.transform.SetParent(root.transform, false);
            child.AddComponent<MeshFilter>().sharedMesh = NewMesh(submeshCount);
            child.AddComponent<MeshRenderer>().sharedMaterials = materials;
        }

        /// <summary>A skinned renderer with one bone at bind pose identity.</summary>
        private void NewSkinned(GameObject root, string name, params Material[] materials)
        {
            var mesh = NewMesh(materials.Length);
            mesh.boneWeights = Enumerable.Repeat(
                new BoneWeight { boneIndex0 = 0, weight0 = 1f }, mesh.vertexCount).ToArray();
            mesh.bindposes = new[] { Matrix4x4.identity };
            var child = new GameObject(name);
            child.transform.SetParent(root.transform, false);
            var renderer = child.AddComponent<SkinnedMeshRenderer>();
            renderer.sharedMesh = mesh;
            renderer.bones = new[] { child.transform };
            renderer.rootBone = child.transform;
            renderer.sharedMaterials = materials;
        }

        private static MergeAnalysisResult Analyze(GameObject root)
        {
            var bindings = VRChatPlatformAnimatorBindings.Instance;
            var graph = CommittedControllerGraph.Enumerate(root, bindings);
            Assert.That(graph, Is.Not.Null, "fixture precondition: the animation graph must enumerate");
            var optimizer = root.GetComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            return MergeAnalysis.Analyze(
                root,
                graph,
                bindings,
                MergePass.SettingsOf(optimizer),
                MergePass.CaptureD4rk(root, bindings, AmuseBuildPath.NonPlayNdmfBuild));
        }

        private static string Describe(MergeAnalysisResult analysis, MergeGroupPlan group)
        {
            return group.Mode + " " + group.Stage + " " + string.Join(
                " ",
                group.UseIndices.Select(index =>
                    analysis.Uses[index].RendererPath + analysis.Uses[index].SlotIndex));
        }

        private static string Describe(MergeUseRefusalRecord record)
        {
            return record.Renderer.name + record.SlotIndex + " " + record.Refusal;
        }
    }
}
