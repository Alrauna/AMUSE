using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.DryRun;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Tests.Editor.Build;
using NUnit.Framework;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Semantics.Poiyomi
{
    /// <summary>
    /// A keyword set that a bundled 9.3 row declares without a
    /// <c>_</c> placeholder. Unity 6000.0.67f1 draws the first keyword
    /// of the set when the material turns on none of its keywords
    /// (INV1, 2026-12-18). The reviewed route reads that state as
    /// every keyword off, so it calls the family of the first keyword
    /// dead and leaves the textures of that keyword unmoved. The
    /// capture must refuse the use with
    /// <see cref="AtlasUseRefusal.KeywordSetUnset"/>. Every case runs
    /// on the installed bundled shaders.
    /// </summary>
    public sealed class PoiyomiUnsetKeywordSetTests
    {
        private static readonly string[] LightingSet =
        {
            "_LIGHTINGMODE_TEXTURERAMP",
            "_LIGHTINGMODE_MULTILAYER_MATH",
            "_LIGHTINGMODE_SHADEMAP",
            "_LIGHTINGMODE_REALISTIC",
            "_LIGHTINGMODE_WRAPPED",
            "_LIGHTINGMODE_SKIN",
            "_LIGHTINGMODE_FLAT",
            "_LIGHTINGMODE_CLOTH",
            "_LIGHTINGMODE_SDF",
        };

        private static readonly string[] RimSet =
        {
            "_RIMSTYLE_POIYOMI",
            "_RIMSTYLE_UTS2",
            "_RIMSTYLE_LILTOON",
        };

        private static readonly string[] Rim2Set =
        {
            "_RIM2STYLE_POIYOMI",
            "_RIM2STYLE_UTS2",
            "_RIM2STYLE_LILTOON",
        };

        private static readonly string[] StylizedSet =
        {
            "_STYLIZEDREFLECTIONMODE_UNITYCHAN",
            "_STYLIZEDREFLECTIONMODE_LILTOON",
        };

        private static readonly string[] StochasticSet =
        {
            "_STOCHASTICMODE_DELIOT_HEITZ",
            "_STOCHASTICMODE_HEXTILE",
            "_STOCHASTICMODE_NONE",
        };

        /// <summary>
        /// One family of a first keyword. The mode property selects
        /// the keyword of the set, and value 0 selects the first
        /// keyword. The empty value lies out of range, so a vendor
        /// re-sync of the keywords leaves the set empty, as INV1
        /// measured. The feature step turns the feature on. The member
        /// step changes one member of the first keyword's family on
        /// the second material. INV1 measured each member change on
        /// the render.
        /// </summary>
        public sealed class FamilyCase
        {
            internal string Label;
            internal string[] Set;
            internal string Mode;
            internal float EmptyValue;
            internal Action<Material> Feature;
            internal Action<Material> Member;

            public override string ToString()
            {
                return Label;
            }
        }

        private static IEnumerable<FamilyCase> FamilyCases()
        {
            yield return new FamilyCase
            {
                Label = "lighting",
                Set = LightingSet,
                Mode = "_LightingMode",
                EmptyValue = 9f,
                Feature = material => { },
                Member = material =>
                    material.SetFloat("_ShadowOffset", 0.45f),
            };
            yield return new FamilyCase
            {
                Label = "rim",
                Set = RimSet,
                Mode = "_RimStyle",
                EmptyValue = 3f,
                Feature = material =>
                {
                    material.EnableKeyword("_GLOSSYREFLECTIONS_OFF");
                    material.SetFloat("_EnableRimLighting", 1f);
                },
                Member = material =>
                    material.SetFloat("_RimBrightness", 3f),
            };
            yield return new FamilyCase
            {
                Label = "rim2",
                Set = Rim2Set,
                Mode = "_Rim2Style",
                EmptyValue = 3f,
                Feature = material =>
                {
                    material.EnableKeyword("POI_RIM2");
                    material.SetFloat("_EnableRim2Lighting", 1f);
                },
                Member = material =>
                    material.SetFloat("_Rim2Brightness", 3f),
            };
            yield return new FamilyCase
            {
                Label = "stylized",
                Set = StylizedSet,
                Mode = "_StylizedReflectionMode",
                EmptyValue = 2f,
                Feature = material =>
                {
                    material.EnableKeyword("POI_STYLIZED_StylizedSpecular");
                    material.SetFloat("_StylizedSpecular", 1f);
                },
                Member = material =>
                    material.SetColor("_HighColor", Color.blue),
            };
            yield return new FamilyCase
            {
                Label = "stochastic",
                Set = StochasticSet,
                Mode = "_StochasticMode",
                EmptyValue = 3f,
                Feature = material => { },
                Member = material =>
                    material.SetFloat("_StochasticDeliotHeitzDensity", 4f),
            };
        }

        private static FamilyCase Family(string label)
        {
            return FamilyCases().Single(family => family.Label == label);
        }

        /// <summary>
        /// Two fresh materials of one bundled row, each with its own
        /// main texture. The feature is on, and no keyword of the set
        /// is on, unless the guard turns on the first keyword. The
        /// second material holds the member change. Both textures
        /// import before any keyword changes, as the fixture asks.
        /// </summary>
        private static (Material First, Material Second) NewSetPair(
            PoiyomiReviewedFixture fixture,
            bool twoPass,
            FamilyCase family,
            bool firstKeywordOn,
            int mainSize = 64)
        {
            var first = fixture.NewMaterial(twoPass);
            var second = fixture.NewMaterial(twoPass);
            first.SetTexture("_MainTex", fixture.NewRouteTexture(mainSize));
            second.SetTexture("_MainTex", fixture.NewRouteTexture(mainSize));
            foreach (var material in new[] { first, second })
            {
                family.Feature(material);
                ClearSet(material, family, firstKeywordOn);
            }

            family.Member(second);
            return (first, second);
        }

        /// <summary>
        /// Turns off every keyword of the set and writes the matching
        /// mode value. The guard turns on the first keyword at mode 0.
        /// </summary>
        private static void ClearSet(
            Material material, FamilyCase family, bool firstKeywordOn)
        {
            foreach (var keyword in family.Set)
            {
                material.DisableKeyword(keyword);
            }

            material.SetFloat(
                family.Mode, firstKeywordOn ? 0f : family.EmptyValue);
            if (firstKeywordOn)
            {
                material.EnableKeyword(family.Set[0]);
            }
        }

        private static string Describe(AtlasUseOutcome outcome)
        {
            return outcome.Refusal == AtlasUseRefusal.None
                ? "admitted"
                : "refused with " + outcome.Refusal + " (" +
                  outcome.Detail + ")";
        }

        private static void AssertSetUnset(
            AtlasUseOutcome outcome, string firstKeyword, string context)
        {
            Assert.That(
                outcome.Refusal,
                Is.EqualTo(AtlasUseRefusal.KeywordSetUnset),
                "the use must refuse, because Unity draws '" +
                firstKeyword + "' while the route reads the set as" +
                " off. Observed: " + Describe(outcome) + ". " + context);
            Assert.That(outcome.Use, Is.Null);
            Assert.That(
                outcome.Detail, Does.Contain("'" + firstKeyword + "'"),
                "the detail must name the set by its first keyword");
        }

        // --- Falsifier 1: a dead first-keyword family ------------------
        // Two materials of one bundled row differ only in a member of
        // the first keyword's family. No keyword of the set is on, so
        // Unity draws the first keyword for both. A capture that calls
        // the family dead gives both uses one material key, so both
        // slots share one page material.
        [Test]
        public void EmptySetRefusesBothMaterialsOfAMemberDifference(
            [ValueSource(nameof(FamilyCases))] FamilyCase family,
            [Values(false, true)] bool twoPass)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var (first, second) = NewSetPair(fixture, twoPass, family, false);

            var firstOutcome = fixture.CaptureSingle(first);
            var secondOutcome = fixture.CaptureSingle(second);

            var sharedKey =
                firstOutcome.Use != null && secondOutcome.Use != null &&
                firstOutcome.Use.MaterialKey ==
                secondOutcome.Use.MaterialKey;
            var context = "The two uses share one material key: " +
                          sharedKey + "." + KeyDifference(
                              firstOutcome, secondOutcome);
            AssertSetUnset(firstOutcome, family.Set[0], context);
            AssertSetUnset(secondOutcome, family.Set[0], context);
        }

        private static string KeyDifference(
            AtlasUseOutcome first, AtlasUseOutcome second)
        {
            if (first.Use == null || second.Use == null)
            {
                return string.Empty;
            }

            var firstTokens = first.Use.MaterialKey.Split(';');
            var secondTokens = second.Use.MaterialKey.Split(';');
            return " First only: " + string.Join(
                       ", ", firstTokens.Except(secondTokens)) +
                   ". Second only: " + string.Join(
                       ", ", secondTokens.Except(firstTokens)) + ".";
        }

        // The no-op guard of Falsifier 1. With the first keyword on,
        // the family is live, both uses are admitted, and the member
        // difference splits the key.
        [Test]
        public void FirstKeywordOnKeepsTheMemberDifferenceInTheKey(
            [ValueSource(nameof(FamilyCases))] FamilyCase family,
            [Values(false, true)] bool twoPass)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var (first, second) = NewSetPair(fixture, twoPass, family, true);

            var firstOutcome = fixture.CaptureSingle(first);
            var secondOutcome = fixture.CaptureSingle(second);

            PoiyomiReviewedFixture.AssertAdmitted(firstOutcome);
            PoiyomiReviewedFixture.AssertAdmitted(secondOutcome);
            Assert.That(
                secondOutcome.Use.MaterialKey,
                Is.Not.EqualTo(firstOutcome.Use.MaterialKey),
                "a live member difference must split the key");
        }

        private static Material NewRimTexMaterial(
            PoiyomiReviewedFixture fixture, bool twoPass, bool firstKeywordOn)
        {
            var material = fixture.NewMaterial(twoPass);
            material.SetTexture("_MainTex", fixture.NewRouteTexture(64));
            material.SetTexture("_RimTex", fixture.NewRouteTexture(64));
            material.SetFloat("_RimTexUV", 0f);
            material.EnableKeyword("_GLOSSYREFLECTIONS_OFF");
            material.SetFloat("_EnableRimLighting", 1f);
            ClearSet(material, Family("rim"), firstKeywordOn);
            return material;
        }

        private static Material NewRampRowMaterial(
            PoiyomiReviewedFixture fixture, bool twoPass, bool firstKeywordOn)
        {
            var material = fixture.NewMaterial(twoPass);
            material.SetTexture("_MainTex", fixture.NewRouteTexture(64));
            material.SetFloat("_ToonRampCount", 4f);
            material.SetFloat("_ToonRampUVSelector", 0f);
            ClearSet(material, Family("lighting"), firstKeywordOn);
            return material;
        }

        // --- Falsifier 2: a texture that the first keyword reads -------
        // A rim texture on UV0 with no rim style keyword on. Unity
        // draws the Poiyomi rim, which samples the texture at UV0. A
        // capture that reads the style as off leaves the texture
        // unmoved while it rewrites UV0 to the page.
        [Test]
        public void EmptyRimSetWithARimTextureRefuses(
            [Values(false, true)] bool twoPass)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewRimTexMaterial(fixture, twoPass, false);

            var outcome = fixture.CaptureSingle(material);

            var moved = outcome.Use != null &&
                        outcome.Use.Companions.Any(
                            companion => companion.Property == "_RimTex");
            AssertSetUnset(
                outcome,
                RimSet[0],
                "The rim texture moved into a page: " + moved + ".");
        }

        // --- Falsifier 2, the ramp row: the texture ramp lookup -------
        // A ramp count above one at the UV0 row selector, with no
        // lighting keyword on. Unity draws the texture ramp, whose
        // row pick reads the rewritten UV0. A capture that reads the
        // ramp as off skips the ramp row rule.
        [Test]
        public void EmptyLightingSetWithARampRowPickRefuses(
            [Values(false, true)] bool twoPass)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewRampRowMaterial(fixture, twoPass, false);

            var outcome = fixture.CaptureSingle(material);

            AssertSetUnset(outcome, LightingSet[0], string.Empty);
        }

        // The no-op guards of Falsifier 2. With the first keyword on,
        // the rim texture moves into a companion page, and the ramp
        // row rule refuses as it does today.
        [Test]
        public void RimStyleOnMovesTheRimTexture(
            [Values(false, true)] bool twoPass)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewRimTexMaterial(fixture, twoPass, true);

            PoiyomiReviewedFixture.AssertCompanion(
                fixture.CaptureSingle(material), "_RimTex");
        }

        [Test]
        public void TextureRampOnKeepsTheRampRowRefusal(
            [Values(false, true)] bool twoPass)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewRampRowMaterial(fixture, twoPass, true);

            PoiyomiReviewedFixture.AssertRefused(
                fixture.CaptureSingle(material),
                AtlasUseRefusal.RequiredValueNotHeld,
                "'_ToonRampCount'");
        }

        /// <summary>
        /// The atlas dry run shares the capture, so it lists the same
        /// refusal for the same two materials and builds no page set.
        /// </summary>
        [Test]
        public void DryRunListsTheSameRefusal()
        {
            using var fixture = new PoiyomiReviewedFixture();
            var rim = Family("rim");
            // Sources of 512 texels keep the page border inside the
            // group budget, so today the two slots share one page set.
            var (first, second) = NewSetPair(fixture, false, rim, false, 512);

            var root = new GameObject("AMUSE unset keyword set preview");
            var meshes = new List<Mesh>();
            try
            {
                root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                FixtureProofScope.EnableAtlasing(root);
                AddQuad(root, "first", first, meshes);
                AddQuad(root, "second", second, meshes);

                var preview = AtlasPreview.Compute(
                    root.GetComponent<
                        Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>(),
                    PlatformAlphaSamplingPolicy.DesktopTarget,
                    AtlasBudgetLimits.Provider());

                Assert.That(preview.Errored, Is.False);
                Assert.That(
                    preview.BannerSentence, Is.Null,
                    "the preview must run the analysis");
                var pageSetMembers = preview.PageSets
                    .Select(set => set.Members.Count)
                    .ToList();
                Assert.That(
                    preview.Refusals.Select(record => record.Cause),
                    Is.EqualTo(new[]
                    {
                        AtlasUseRefusal.KeywordSetUnset,
                        AtlasUseRefusal.KeywordSetUnset,
                    }),
                    "the preview must list the capture refusal for" +
                    " each slot. Page set sizes: " +
                    string.Join(", ", pageSetMembers) + ".");
                Assert.That(
                    preview.Refusals.Select(record => record.Detail),
                    Has.All.Contains("'" + RimSet[0] + "'"));
                Assert.That(
                    pageSetMembers, Is.Empty,
                    "no page set may hold the two slots");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                foreach (var mesh in meshes)
                {
                    UnityEngine.Object.DestroyImmediate(mesh);
                }
            }
        }

        private static void AddQuad(
            GameObject root, string name, Material material, List<Mesh> meshes)
        {
            var mesh = new Mesh
            {
                vertices = new[]
                {
                    Vector3.zero,
                    Vector3.right,
                    Vector3.up,
                    Vector3.right + Vector3.up,
                },
                uv = new[]
                {
                    new Vector2(0f, 0f),
                    new Vector2(1f, 0f),
                    new Vector2(0f, 1f),
                    new Vector2(1f, 1f),
                },
            };
            mesh.SetTriangles(new[] { 0, 2, 1, 2, 3, 1 }, 0);
            meshes.Add(mesh);
            var child = new GameObject(name);
            child.transform.SetParent(root.transform, false);
            child.AddComponent<MeshFilter>().sharedMesh = mesh;
            child.AddComponent<MeshRenderer>().sharedMaterial = material;
        }
    }
}
