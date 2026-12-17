using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Analysis;
using Alrauna.Amuse.Editor.Host;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;

namespace Alrauna.Amuse.Tests.Editor.Analysis
{
    /// <summary>
    /// One test per ported clause of d4rk's Standard merge rule. Each
    /// fixture starts from two renderers that merge and changes one fact.
    /// The comment of each test names the wrong rule it catches.
    /// </summary>
    public sealed class D4rkMergeRuleTests
    {
        private static D4rkRendererFacts Skinned(
            int index,
            string path,
            bool excluded = false,
            bool hasCloth = false,
            bool onRoot = false,
            bool independentToggles = false,
            int layer = 0,
            ShadowCastingMode shadowCasting = ShadowCastingMode.On,
            bool receiveShadows = true,
            Vector3Int rootBoneScaleSign = default,
            bool hasExtraMaterialSlots = false,
            int subMeshCount = 1,
            bool particleSystemUses = false,
            bool disableBatchingMaterial = false,
            string animationCurveSignature = "",
            int sharedMeshVertexCount = 0,
            int sharedMeshUserCount = 1,
            bool hasRendererChildren = false,
            bool isVisemeMesh = false,
            bool isFaceTrackingMesh = false,
            bool usesUv0Zw = false,
            string materialContactReceivers = "",
            bool isSkinned = true,
            bool excludedBySubAnimatorOnly = false)
        {
            return new D4rkRendererFacts(
                index, path, isSkinned, excluded, hasCloth, onRoot,
                independentToggles, layer, shadowCasting, receiveShadows,
                rootBoneScaleSign, hasExtraMaterialSlots, subMeshCount,
                particleSystemUses, disableBatchingMaterial,
                animationCurveSignature, sharedMeshVertexCount,
                sharedMeshUserCount, hasRendererChildren, isVisemeMesh,
                isFaceTrackingMesh, usesUv0Zw, materialContactReceivers,
                excludedBySubAnimatorOnly);
        }

        private static D4rkCapture Standard(
            IEnumerable<D4rkRendererFacts> renderers,
            bool mergeStaticMeshesAsSkinned = false,
            bool mmdCompatibility = true,
            bool allowMeshDataDuplication = false,
            int threshold = 1024,
            IEnumerable<string> barriers = null,
            D4rkPresence presence = D4rkPresence.PendingStandard)
        {
            return new D4rkCapture(
                presence, mergeStaticMeshesAsSkinned, mmdCompatibility,
                allowMeshDataDuplication, threshold,
                barriers ?? new string[0], renderers);
        }

        private static List<List<int>> Groups(D4rkCapture capture)
        {
            return D4rkMergeRule.Predict(capture)
                .Select(g => g.RendererIndices.ToList())
                .ToList();
        }

        private static void AssertSeparate(D4rkCapture capture)
        {
            Assert.That(Groups(capture), Is.Empty);
        }

        private static void AssertOneGroup(D4rkCapture capture, params int[] indices)
        {
            var groups = Groups(capture);
            Assert.That(groups.Count, Is.EqualTo(1));
            Assert.That(groups[0], Is.EquivalentTo(indices));
        }

        /// <summary>Two plain skinned renderers merge. Baseline of every clause.</summary>
        [Test]
        public void TwoPlainSkinnedRenderersFormOneGroup()
        {
            AssertOneGroup(
                Standard(new[] { Skinned(0, "A"), Skinned(1, "B") }), 0, 1);
        }

        // Catches a rule that predicts for any pending presence.
        [Test]
        public void APresenceOtherThanPendingStandardPredictsNoGroup()
        {
            foreach (var presence in new[]
                     {
                         D4rkPresence.Absent,
                         D4rkPresence.PendingWithIdChannelOptions,
                         D4rkPresence.PendingWithShaderRewrite,
                         D4rkPresence.PendingUnknownSettings,
                         D4rkPresence.VersionNotPinned,
                         D4rkPresence.MultipleComponents,
                     })
            {
                AssertSeparate(Standard(
                    new[] { Skinned(0, "A"), Skinned(1, "B") },
                    presence: presence));
            }
        }

        // Catches a rule that ignores exclusions (:2009-2016).
        [Test]
        public void ExcludedRendererStaysOutOfEveryGroup()
        {
            AssertSeparate(Standard(new[] { Skinned(0, "A"), Skinned(1, "B", excluded: true) }));
        }

        // Catches a rule without the shared mesh exclusion (:4290-4297).
        [Test]
        public void SharedMeshAboveTheVertexThresholdIsExcluded()
        {
            AssertSeparate(Standard(new[]
            {
                Skinned(0, "A"),
                Skinned(1, "B", sharedMeshVertexCount: 1025, sharedMeshUserCount: 2),
            }));
        }

        // Catches a rule that excludes shared meshes at the threshold itself.
        [Test]
        public void SharedMeshAtTheVertexThresholdStillMerges()
        {
            AssertOneGroup(Standard(new[]
            {
                Skinned(0, "A"),
                Skinned(1, "B", sharedMeshVertexCount: 1024, sharedMeshUserCount: 2),
            }), 0, 1);
        }

        // Catches a rule that ignores Allow Mesh Data Duplication (:4290).
        [Test]
        public void AllowMeshDataDuplicationLiftsTheSharedMeshExclusion()
        {
            AssertOneGroup(Standard(new[]
            {
                Skinned(0, "A"),
                Skinned(1, "B", sharedMeshVertexCount: 5000, sharedMeshUserCount: 2),
            }, allowMeshDataDuplication: true), 0, 1);
        }

        // Catches a rule that forgets the shared mesh exclusion is a barrier (:4402).
        [Test]
        public void SharedMeshExclusionIsAMergeBarrierForItsChildren()
        {
            AssertSeparate(Standard(new[]
            {
                Skinned(0, "Shared", sharedMeshVertexCount: 5000, sharedMeshUserCount: 2),
                Skinned(1, "Shared/Child"),
                Skinned(2, "Other"),
            }));
        }

        // Catches a rule without :1354.
        [Test]
        public void HasMaterialSlotsButNoSubMeshesIsNotCombinable()
        {
            AssertSeparate(Standard(new[]
            {
                Skinned(0, "A"),
                Skinned(1, "B", hasExtraMaterialSlots: true, subMeshCount: 0),
            }));
        }

        // Catches a rule without :1356.
        [Test]
        public void BodyWithExtraMaterialSlotsUnderMmdCompatibilityIsNotCombinable()
        {
            AssertSeparate(Standard(new[]
            {
                Skinned(0, "A"),
                Skinned(1, "Body", hasExtraMaterialSlots: true),
            }));
        }

        // Catches a rule that applies :1356 without MMD Compatibility.
        [Test]
        public void BodyWithExtraMaterialSlotsMergesWithoutMmdCompatibility()
        {
            AssertOneGroup(Standard(new[]
            {
                Skinned(0, "A"),
                Skinned(1, "Body", hasExtraMaterialSlots: true),
            }, mmdCompatibility: false), 0, 1);
        }

        // Catches a rule without :1358.
        [Test]
        public void HasClothComponentIsNotCombinable()
        {
            AssertSeparate(Standard(new[] { Skinned(0, "A"), Skinned(1, "B", hasCloth: true) }));
        }

        // Catches a rule without :1360.
        [Test]
        public void IsOnTheRootTransformIsNotCombinable()
        {
            AssertSeparate(Standard(new[] { Skinned(0, "A"), Skinned(1, "", onRoot: true) }));
        }

        // Catches a rule without :1362.
        [Test]
        public void IndependentRendererAndGameObjectTogglesAreNotCombinable()
        {
            AssertSeparate(Standard(new[] { Skinned(0, "A"), Skinned(1, "B", independentToggles: true) }));
        }

        // Catches a rule without :1364. Predicted groups never list a
        // static renderer, so the clause is read on the clause itself.
        [Test]
        public void MeshRendererWithoutMergeStaticMeshesAsSkinnedIsNotCombinable()
        {
            var renderer = Skinned(0, "A", isSkinned: false);
            Assert.That(
                D4rkMergeRule.IsBasicCombinable(
                    Standard(new[] { renderer }, mergeStaticMeshesAsSkinned: false),
                    renderer),
                Is.False);
            Assert.That(
                D4rkMergeRule.IsBasicCombinable(
                    Standard(new[] { renderer }, mergeStaticMeshesAsSkinned: true),
                    renderer),
                Is.True);
        }

        // Catches a rule without :1366, or one that applies it to skinned renderers.
        [Test]
        public void MeshRendererOnLayer12IsNotCombinable()
        {
            var meshRenderer = Skinned(0, "A", layer: 12, isSkinned: false);
            var skinned = Skinned(0, "A", layer: 12);
            Assert.That(
                D4rkMergeRule.IsBasicCombinable(
                    Standard(new[] { meshRenderer }, mergeStaticMeshesAsSkinned: true),
                    meshRenderer),
                Is.False);
            Assert.That(
                D4rkMergeRule.IsBasicCombinable(
                    Standard(new[] { skinned }, mergeStaticMeshesAsSkinned: true),
                    skinned),
                Is.True);
        }

        // Catches a rule without :1368.
        [Test]
        public void AffectedByParticleSystemUsingThisRendererIsNotCombinable()
        {
            AssertSeparate(Standard(new[] { Skinned(0, "A"), Skinned(1, "B", particleSystemUses: true) }));
        }

        // Catches a rule without :1370-1381.
        [Test]
        public void MaterialWithDisableBatchingIsNotCombinable()
        {
            AssertSeparate(Standard(new[] { Skinned(0, "A"), Skinned(1, "B", disableBatchingMaterial: true) }));
        }

        // Catches a rule that compares face tracking meshes freely (:1478-1480).
        [Test]
        public void TwoFaceTrackingMeshesNeverShareAGroup()
        {
            AssertSeparate(Standard(new[]
            {
                Skinned(0, "A", isFaceTrackingMesh: true),
                Skinned(1, "B", isFaceTrackingMesh: true),
            }));
        }

        // Catches a rule that blocks a face tracking mesh with a plain one.
        [Test]
        public void OneFaceTrackingMeshMergesWithAPlainMesh()
        {
            AssertOneGroup(Standard(new[]
            {
                Skinned(0, "A", isFaceTrackingMesh: true),
                Skinned(1, "B"),
            }), 0, 1);
        }

        // Catches a rule without :1483-1486.
        [Test]
        public void OnlyOneRendererWithExtraMaterialSlotsCanBeInAMergeGroup()
        {
            AssertSeparate(Standard(new[]
            {
                Skinned(0, "A", hasExtraMaterialSlots: true),
                Skinned(1, "B", hasExtraMaterialSlots: true),
            }));
        }

        // Catches a rule without :1487-1488 or without the :1994 ordering.
        [Test]
        public void RendererWithExtraMaterialSlotsMustBeLastInItsMergeGroup()
        {
            var capture = Standard(new[]
            {
                Skinned(0, "A", hasExtraMaterialSlots: true),
                Skinned(1, "B"),
                Skinned(2, "C"),
            });
            var groups = D4rkMergeRule.Predict(capture);
            Assert.That(groups.Count, Is.EqualTo(1));
            Assert.That(groups[0].RendererIndices, Is.EqualTo(new[] { 1, 2, 0 }));
        }

        // --- Falsifier 2: a rule that groups across layers. ---
        [Test]
        public void LayersDoNotMatch()
        {
            AssertSeparate(Standard(new[] { Skinned(0, "A", layer: 0), Skinned(1, "B", layer: 9) }));
        }

        // Catches a rule without :1491-1492.
        [Test]
        public void ShadowCastingModesDoNotMatch()
        {
            AssertSeparate(Standard(new[]
            {
                Skinned(0, "A"), Skinned(1, "B", shadowCasting: ShadowCastingMode.Off),
            }));
        }

        // Catches a rule without :1493-1494.
        [Test]
        public void ReceiveShadowsSettingsDoNotMatch()
        {
            AssertSeparate(Standard(new[] { Skinned(0, "A"), Skinned(1, "B", receiveShadows: false) }));
        }

        // Catches a rule without :1495-1496.
        [Test]
        public void RootBoneScaleSignsDoNotMatch()
        {
            AssertSeparate(Standard(new[]
            {
                Skinned(0, "A"), Skinned(1, "B", rootBoneScaleSign: new Vector3Int(-1, 1, 1)),
            }));
        }

        // Catches a rule without :1511-1513: the head sits below a barrier
        // that the candidate is outside of.
        [Test]
        public void ParentBarrierOfTheGroupWouldAffectOnlyPartOfTheMergedRenderer()
        {
            AssertSeparate(Standard(
                new[] { Skinned(0, "Toggle/A"), Skinned(1, "B") },
                barriers: new[] { "Toggle" }));
        }

        // Catches a rule without :1514-1516: the candidate sits below a
        // barrier that the group is outside of.
        [Test]
        public void ParentBarrierOfTheCandidateWouldAffectOnlyPartOfTheMergedRenderer()
        {
            AssertSeparate(Standard(
                new[] { Skinned(0, "A"), Skinned(1, "Toggle/Deep/B") },
                barriers: new[] { "Toggle" }));
        }

        // Catches a rule that treats a shared barrier as a split.
        [Test]
        public void RenderersUnderTheSameBarrierMerge()
        {
            AssertOneGroup(Standard(
                new[] { Skinned(0, "Toggle/A"), Skinned(1, "Toggle/B") },
                barriers: new[] { "Toggle" }), 0, 1);
        }

        // Catches a rule that treats the renderer's own path as its barrier.
        [Test]
        public void ABarrierOnTheRendererItselfIsNotAParentBarrier()
        {
            AssertOneGroup(Standard(
                new[] { Skinned(0, "A"), Skinned(1, "B") },
                barriers: new[] { "B" }), 0, 1);
        }

        // Catches a rule without :1523-1524.
        [Test]
        public void Uv0ZwUsageDoesNotMatch()
        {
            AssertSeparate(Standard(new[] { Skinned(0, "A"), Skinned(1, "B", usesUv0Zw: true) }));
        }

        // Catches a rule without :1525-1527.
        [Test]
        public void MaterialContactReceiversDoNotMatch()
        {
            AssertSeparate(Standard(new[]
            {
                Skinned(0, "A"), Skinned(1, "B", materialContactReceivers: "Receiver"),
            }));
        }

        // --- Falsifier 1: a rule that ignores m_IsActive curves. Two renderers toggled by different clips never group. ---
        [Test]
        public void RenderersHaveSameAnimationCurves()
        {
            AssertSeparate(Standard(new[]
            {
                Skinned(0, "A", animationCurveSignature: "clip 1\nUnityEngine.GameObject|m_IsActive|0,0\n"),
                Skinned(1, "B", animationCurveSignature: "clip 2\nUnityEngine.GameObject|m_IsActive|0,0\n"),
            }));
            AssertOneGroup(Standard(new[]
            {
                Skinned(0, "A", animationCurveSignature: "clip 1\nUnityEngine.GameObject|m_IsActive|0,0\n"),
                Skinned(1, "B", animationCurveSignature: "clip 1\nUnityEngine.GameObject|m_IsActive|0,0\n"),
            }), 0, 1);
        }

        // Catches a rule that offers a candidate only to the newest
        // group, instead of the first group in order that takes it
        // (:2026-2038). Each fact the rule compares with the group head
        // (:1445) is an equality, so the head and any other member give
        // one answer. The order of the groups is what can go wrong.
        [Test]
        public void ACandidateJoinsTheFirstGroupWhoseHeadItMatches()
        {
            var capture = Standard(new[]
            {
                Skinned(0, "A", animationCurveSignature: "x"),
                Skinned(1, "B", animationCurveSignature: "y"),
                Skinned(2, "C", animationCurveSignature: "x"),
                Skinned(3, "D", animationCurveSignature: "y"),
            });
            var groups = Groups(capture);
            Assert.That(groups, Is.EquivalentTo(new[]
            {
                new List<int> { 0, 2 }, new List<int> { 1, 3 },
            }));
        }

        // Catches a rule that keeps capture order instead of :1993-2000:
        // first fit makes the head decide, so the order changes the result.
        [Test]
        public void FindPossibleSkinnedMeshMergesOrdersBodyFirstThenDepthThenPath()
        {
            // The heads would differ: Body (layer 0) heads, so the
            // shallow path "Z" (layer 0) joins it and the deep "A/B"
            // (layer 0) joins it too.
            var capture = Standard(new[]
            {
                Skinned(0, "A/B"),
                Skinned(1, "Z"),
                Skinned(2, "Body"),
            });
            var groups = D4rkMergeRule.Predict(capture);
            Assert.That(groups.Count, Is.EqualTo(1));
            Assert.That(groups[0].RendererIndices, Is.EqualTo(new[] { 2, 1, 0 }));
        }

        // Catches a rule that ignores the renderer-children and viseme keys
        // of the :1996-1997 ordering.
        [Test]
        public void FindPossibleSkinnedMeshMergesOrdersVisemeBeforeAndRendererParentsAfter()
        {
            var capture = Standard(new[]
            {
                Skinned(0, "A", hasRendererChildren: true),
                Skinned(1, "B"),
                Skinned(2, "C", isVisemeMesh: true),
            });
            var groups = D4rkMergeRule.Predict(capture);
            Assert.That(groups.Count, Is.EqualTo(1));
            Assert.That(groups[0].RendererIndices, Is.EqualTo(new[] { 2, 1, 0 }));
        }

        // Catches a rule that reports static mesh renderers in a group
        // although d4rk may split them off (:2041-2062).
        [Test]
        public void StaticMeshRenderersAreLeftOutOfThePredictedGroups()
        {
            AssertOneGroup(Standard(new[]
            {
                Skinned(0, "A"),
                Skinned(1, "B"),
                Skinned(2, "C", isSkinned: false),
            }, mergeStaticMeshesAsSkinned: true), 0, 1);
        }

        // --- the renderers d4rk might merge (R17) -----------------------------

        // --- Falsifier 3: a may-merge answer that reads the facts the capture takes from more clips or particle systems than d4rk reads. Such a fact can rule out a renderer d4rk still merges, and a material ID on that renderer would stop the merge. The pair stays apart in the prediction, yet each may merge. ---
        [Test]
        public void MayMergeIgnoresTheFactsReadFromASupersetOfClipsAndParticles()
        {
            var candidates = new[]
            {
                Skinned(1, "B", independentToggles: true),
                Skinned(1, "B", particleSystemUses: true),
                Skinned(1, "B", disableBatchingMaterial: true),
            };
            foreach (var candidate in candidates)
            {
                var capture = Standard(new[] { Skinned(0, "A"), candidate });
                AssertSeparate(capture);
                Assert.That(D4rkMergeRule.MayMerge(capture, candidate), Is.True);
            }
        }

        // --- Falsifier 4: a may-merge answer that reads every exclusion as certain. The capture excludes the whole subtree of a sub animator, while d4rk excludes only the paths it animates (:4373-4392). ---
        [Test]
        public void ARendererExcludedOnlyByASubAnimatorMayStillMerge()
        {
            var bySubAnimator = Skinned(
                1, "Animated/B", excluded: true, excludedBySubAnimatorOnly: true);
            var excluded = Skinned(2, "C", excluded: true);
            var capture = Standard(new[] { Skinned(0, "A"), bySubAnimator, excluded });

            AssertSeparate(capture);
            Assert.That(D4rkMergeRule.MayMerge(capture, bySubAnimator), Is.True);
            Assert.That(D4rkMergeRule.MayMerge(capture, excluded), Is.False);
        }

        // --- Falsifier 5: a may-merge answer that keeps a renderer d4rk certainly never merges, or that answers for a presence other than Standard. Padding such a renderer costs memory and changes nothing. ---
        [Test]
        public void MayMergeIsFalseWhereD4rkCertainlyMergesNothing()
        {
            var plain = Skinned(0, "A");
            var cloth = Skinned(1, "B", hasCloth: true);
            var onRoot = Skinned(2, "", onRoot: true);
            var staticMesh = Skinned(3, "D", isSkinned: false);
            var shared = Skinned(4, "E", sharedMeshVertexCount: 1025, sharedMeshUserCount: 2);
            var capture = Standard(new[] { plain, cloth, onRoot, staticMesh, shared });

            Assert.That(D4rkMergeRule.MayMerge(capture, plain), Is.True);
            Assert.That(D4rkMergeRule.MayMerge(capture, cloth), Is.False);
            Assert.That(D4rkMergeRule.MayMerge(capture, onRoot), Is.False);
            Assert.That(D4rkMergeRule.MayMerge(capture, staticMesh), Is.False);
            Assert.That(D4rkMergeRule.MayMerge(capture, shared), Is.False);
            var mergedAsSkinned = Skinned(1, "D", isSkinned: false);
            Assert.That(
                D4rkMergeRule.MayMerge(
                    Standard(new[] { plain, mergedAsSkinned }, mergeStaticMeshesAsSkinned: true),
                    mergedAsSkinned),
                Is.True);
            Assert.That(
                D4rkMergeRule.MayMerge(
                    Standard(new[] { plain }, presence: D4rkPresence.PendingUnknownSettings),
                    plain),
                Is.False);
        }
    }
}
