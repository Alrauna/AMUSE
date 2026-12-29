using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Alrauna.Amuse.Editor.Semantics.Poiyomi;
using Alrauna.Amuse.Editor.Semantics.Poiyomi.V100;
using Alrauna.Amuse.Editor.ShaderSupport;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Semantics.Poiyomi.V100
{
    /// <summary>
    /// Data tests for the reviewed live value model of the Poiyomi
    /// 10.0 rows. The model drops dead families from the material
    /// key, so a wrong member can merge two materials that render
    /// differently. Every test checks the pinned data against the
    /// installed 10.0 shaders, never against the model itself.
    /// The row IDs name the ledger rows of the 2026-12-18 Poiyomi 10.0
    /// live-value review (docs/decisions.md "Attestation").
    /// </summary>
    public sealed class Poiyomi100LiveValuesTests
    {
        private static readonly (string Row, string Keyword, string Member)[]
            MembersReadOutsideTheKeyword =
        {
            ("P10-LV-114", "VIGNETTE_MASKED", "_OutlineLit"),
            ("P10-LV-123", "PROP_LIGHTINGAOMAPS", "_LightDataAOStrengthA"),
            ("P10-LV-124", "PROP_LIGHTINGDETAILSHADOWMAPS", "_LightingAddDetailShadowStrengthA"),
            ("P10-LV-125", "PROP_LIGHTINGSHADOWMASKS", "_LightingShadowMaskStrengthA"),
            ("P10-LV-160", "_RIMSTYLE_LILTOON", "_RimBlur"),
            ("P10-LV-164", "_RIM2STYLE_LILTOON", "_Rim2Blur"),
            ("P10-LV-195", "PROP_PPMASK", "_PPMaskChannel"),
        };

        private static readonly (string Row, string Keyword, string Member)[]
            MembersTenZeroNoLongerDeclares =
        {
            ("P10-LV-106", "POI_INTERNALPARALLAX", "_ParallaxInternalPanDepthSpeed"),
            ("P10-LV-107", "_SUNDISK_HIGH_QUALITY", "_FlipbookPanning"),
            ("P10-LV-108", "_SUNDISK_SIMPLE", "_GlitterCenterSize"),
            ("P10-LV-157", "_GLOSSYREFLECTIONS_OFF", "_RimSharpness"),
            ("P10-LV-158", "_RIMSTYLE_POIYOMI", "_RimSharpness"),
            ("P10-LV-161", "POI_RIM2", "_Rim2Sharpness"),
            ("P10-LV-162", "_RIM2STYLE_POIYOMI", "_Rim2Sharpness"),
            ("P10-LV-169", "POI_AUDIOLINK", "_GlitterALMinBrightnessAdd"),
            ("P10-LV-187", "DISTORT", "_DissolveAlpha0"),
            ("P10-LV-188", "POI_AL_DECAL", "_ALUVPosition"),
        };

        private static readonly (string Row, string Keyword, string Member)[]
            MembersTenZeroAdds =
        {
            ("P10-LV-101", "GEOM_TYPE_BRANCH", "_AudioLinkDecal0ColorOverride"),
            ("P10-LV-106", "POI_INTERNALPARALLAX", "_ParallaxInternalALEmissionBand"),
            ("P10-LV-107", "_SUNDISK_HIGH_QUALITY", "_FlipbookALColorOverride"),
            ("P10-LV-108", "_SUNDISK_SIMPLE", "_GlitterALColorOverride"),
            ("P10-LV-111", "POI_VERTEX_GLITCHING", "_VertexGlitchUseMap"),
            ("P10-LV-113", "POI_LTCGI", "_LTCGI_DiffuseMultiplier"),
            ("P10-LV-114", "VIGNETTE_MASKED", "_1st2nd_Shades_Feather"),
            ("P10-LV-117", "_POI_DEPTH_RIMLIGHT", "_DepthRimBinary"),
            ("P10-LV-120", "POIBS_ENABLE", "_BSSBloomfogType"),
            ("P10-LV-121", "POIBS_BLOOMFOG", "_BSSBloomfogType"),
            ("P10-LV-123", "PROP_LIGHTINGAOMAPS", "_LightingAOMaps_ST"),
            ("P10-LV-124", "PROP_LIGHTINGDETAILSHADOWMAPS", "_LightingDetailShadowMaps_ST"),
            ("P10-LV-125", "PROP_LIGHTINGSHADOWMASKS", "_LightingShadowMasks_ST"),
            ("P10-LV-126", "PROP_LIGHTDATASDFMAP", "_LightDataSDFMap_ST"),
            ("P10-LV-128", "_LIGHTINGMODE_MULTILAYER_MATH", "_ShadowBorderMaskGlobalMask"),
            ("P10-LV-129", "_LIGHTINGMODE_SHADEMAP", "_1st2nd_Shades_Feather"),
            ("P10-LV-130", "_LIGHTINGMODE_SKIN", "_SkinDiffuseSoftnessEnabled"),
            ("P10-LV-131", "_LIGHTINGMODE_CLOTH", "_ClothMaskGlobalMask"),
            ("P10-LV-134", "_CUBEMAP", "_CubeMapNormal"),
            ("P10-LV-135", "POI_SUBSURFACESCATTERING", "_SSSGlobalMaskBlendType"),
            ("P10-LV-136", "MOCHIE_PBR", "_AnisotropyDirectionMap"),
            ("P10-LV-137", "GGX_ANISOTROPICS", "_AnisotropyDirectionMap"),
            ("P10-LV-140", "POI_STYLIZED_StylizedSpecular", "_MetallicGlossMapPan"),
            ("P10-LV-142", "_STYLIZEDREFLECTIONMODE_LILTOON", "_MetallicGlossMapPan"),
            ("P10-LV-143", "POI_BACKLIGHT", "_BacklightApplyGlobalMaskBlendType"),
            ("P10-LV-145", "POI_MATCAP0", "_MatCapVRParallaxStrength"),
            ("P10-LV-147", "COLOR_GRADING_HDR_3D", "_MatCap2ndVRParallaxStrength"),
            ("P10-LV-149", "POI_MATCAP2", "_MatCap3rdVRParallaxStrength"),
            ("P10-LV-151", "POI_MATCAP3", "_MatCap4thVRParallaxStrength"),
            ("P10-LV-153", "_EMISSION", "_EmissionAL0ColorOverride"),
            ("P10-LV-154", "POI_EMISSION_1", "_EmissionAL1ColorOverride"),
            ("P10-LV-155", "POI_EMISSION_2", "_EmissionAL2ColorOverride"),
            ("P10-LV-156", "POI_EMISSION_3", "_EmissionAL3ColorOverride"),
            ("P10-LV-157", "_GLOSSYREFLECTIONS_OFF", "_AudioLinkRimColorOverride"),
            ("P10-LV-158", "_RIMSTYLE_POIYOMI", "_AudioLinkRimColorOverride"),
            ("P10-LV-161", "POI_RIM2", "_AudioLinkRim2ColorOverride"),
            ("P10-LV-162", "_RIM2STYLE_POIYOMI", "_AudioLinkRim2ColorOverride"),
            ("P10-LV-165", "COLOR_GRADING_HDR", "_MainChromatize"),
            ("P10-LV-166", "USER_LUT", "_DistortionCurlScale"),
            ("P10-LV-168", "POI_PARALLAX", "_HeightmaskGlobalMask"),
            ("P10-LV-169", "POI_AUDIOLINK", "_ALDecalBandRange"),
            ("P10-LV-171", "AUTO_EXPOSURE", "_VertexLocalRotationALBand"),
            ("P10-LV-187", "DISTORT", "_AudioLinkDissolveAlphaChronoBand"),
            ("P10-LV-188", "POI_AL_DECAL", "_ALDecalBandRange"),
            ("P10-LV-190", "POI_PATHING", "_PathGlobalMaskA"),
            ("P10-LV-193", "EFFECT_BUMP", "_TextBevelEnabled"),
            ("P10-LV-194", "POSTPROCESS", "_PPHueOffset"),
            ("P10-LV-196", "POI_VIDEO_EFFECTS", "_ALDecalUseVideoEffects"),
            ("P10-LV-199", "POI_VORONOI", "_AudioLinkVoronoiInnerColorOverride"),
            ("P10-LV-200", "POI_TRUCHET", "_TruchetALColorOverride"),
        };

        private static readonly (string Row, string Keyword)[]
            KeywordsTenZeroDropped =
        {
            ("P10-LV-102", "GEOM_TYPE_BRANCH_DETAIL"),
            ("P10-LV-103", "GEOM_TYPE_FROND"),
            ("P10-LV-104", "DEPTH_OF_FIELD_COC_VIEW"),
            ("P10-LV-112", "POI_VERTEX_GLITCHING_TEXTURE"),
            ("P10-LV-119", "POI_NORMALCORRECT"),
            ("P10-LV-122", "BSSBLOOMFOGTYPE_HEIGHT"),
            ("P10-LV-201", "POI_UZUMORE"),
        };

        private static readonly (string Row, string Keyword)[]
            KeywordsTenZeroAdds =
        {
            ("P10-LV-202", "POI_DECAL_1"),
            ("P10-LV-203", "POI_DECAL_2"),
            ("P10-LV-204", "POI_DECAL_3"),
            ("P10-LV-205", "POI_FLIPBOOK_1"),
            ("P10-LV-206", "POI_SKIN"),
            ("P10-LV-207", "POI_BENTNORMALMAP"),
            ("P10-LV-208", "POI_BUMP2NDMAP"),
            ("P10-LV-209", "POI_ANISOTROPY_DIRECTION"),
        };

        private static readonly (string Row, string Keyword)[]
            KeywordsThatGateNoMember =
        {
            ("P10-LV-210", "_LIGHTINGMODE_REALISTIC"),
            ("P10-LV-211", "_STOCHASTICMODE_NONE"),
        };

        private static readonly string[] NineThreeRefusedKeywordsTenZeroKeeps =
        {
            "GEOM_TYPE_BRANCH",
            "PROP_DECALMASK",
            "POI_INTERNALPARALLAX",
            "_SUNDISK_HIGH_QUALITY",
            "_SUNDISK_SIMPLE",
        };

        private static IReadOnlyList<TenZeroSource> sources;

        /// <summary>
        /// Both installed 10.0 files. The gate, not the installed
        /// package, selects the required digests.
        /// </summary>
        internal static IReadOnlyList<TenZeroSource> Sources()
        {
            if (sources != null)
            {
                return sources;
            }

            sources = new[] { TenZeroSource.Load(false), TenZeroSource.Load(true) };
            return sources;
        }

        // --- P10-LV-001: the declared names -------------------------

        /// <summary>
        /// The pinned list is exactly the declared surface of both
        /// 10.0 files under the extraction rules of the list. A
        /// missing name could hide a live saved value behind a stale
        /// name.
        /// </summary>
        [Test]
        public void DeclaredUniformsAreTheTenZeroSourceSurface()
        {
            var extracted = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var source in Sources())
            {
                extracted.UnionWith(DeclaredNamesOf(source.Text));
            }

            var pinned = new SortedSet<string>(
                Poiyomi100LiveValues.DeclaredUniforms,
                StringComparer.Ordinal);
            Assert.That(
                pinned.Count,
                Is.EqualTo(Poiyomi100LiveValues.DeclaredUniforms.Length),
                "the pinned list holds no duplicate");
            Assert.That(
                extracted.Count, Is.GreaterThan(3000),
                "the extraction must see the full source surface");
            Assert.That(
                extracted.Except(pinned), Is.Empty,
                "every declared 10.0 name must be pinned");
            Assert.That(
                pinned.Except(extracted), Is.Empty,
                "every pinned name must be a declared 10.0 name");
        }

        // --- Falsifier 1: a 9.3 uniform list. A uniform that only 10.0 declares is live. ---
        [Test]
        public void AUniformThatOnlyTenZeroDeclaresIsLive()
        {
            var tenZeroOnly = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var source in Sources())
            {
                foreach (var name in DeclaredNamesOf(source.Text))
                {
                    if (!PoiyomiLiveValues.Model.Declares(name))
                    {
                        tenZeroOnly.Add(name);
                    }
                }
            }

            Assert.That(
                tenZeroOnly, Is.Not.Empty,
                "no-op guard: 10.0 must declare names that the 9.3" +
                " list lacks, or a copied 9.3 list would pass");
            Assert.That(
                tenZeroOnly.Contains("_UdonLightVolume"), Is.True,
                "no-op guard: the script-set global forms are 10.0-only" +
                " names of the 10.0 list");
            var stale = tenZeroOnly
                .Where(name => !Poiyomi100LiveValues.Model.Declares(name))
                .ToList();
            Assert.That(
                stale, Is.Empty,
                "a uniform that only 10.0 declares must count as live." +
                " Treated as stale: " + string.Join(", ", stale));
        }

        // --- P10-LV-002 and the keyword split -----------------------

        /// <summary>
        /// The shader_feature keywords of both 10.0 files split
        /// exactly into the classified list and the refused list. A
        /// keyword the review did not classify from the 10.0 text
        /// sits on the refused list.
        /// </summary>
        [Test]
        public void EveryTenZeroKeywordIsClassifiedOrRefused()
        {
            var refused = new HashSet<string>(
                Poiyomi100LiveValues.RefusedKeywords, StringComparer.Ordinal);
            var classified = new HashSet<string>(
                Poiyomi100LiveValues.ClassifiedKeywords,
                StringComparer.Ordinal);
            Assert.That(
                refused.Intersect(classified), Is.Empty,
                "no keyword may be classified and refused");

            foreach (var source in Sources())
            {
                var features = source.ShaderFeatureKeywords;
                Assert.That(
                    features.Count, Is.EqualTo(104),
                    "no-op guard: " + source.Path + " declares 104" +
                    " shader_feature keywords in 10.0");
                var unclassed = features
                    .Where(keyword => !refused.Contains(keyword) &&
                                      !classified.Contains(keyword))
                    .OrderBy(keyword => keyword, StringComparer.Ordinal)
                    .ToList();
                Assert.That(
                    unclassed, Is.Empty,
                    "every shader_feature keyword must be classified" +
                    " or refused. Unclassed: " +
                    string.Join(", ", unclassed));
                var foreign = refused.Concat(classified)
                    .Where(keyword => !features.Contains(keyword))
                    .ToList();
                Assert.That(
                    foreign, Is.Empty,
                    "every listed keyword must be a 10.0" +
                    " shader_feature keyword. Foreign: " +
                    string.Join(", ", foreign));
            }

            var shader = LoadShader(PoiyomiSourceAttestation.TenZeroMainShaderGuid);
            var space = new HashSet<string>(
                shader.keywordSpace.keywordNames, StringComparer.Ordinal);
            Assert.That(
                refused.Where(keyword => !space.Contains(keyword)),
                Is.Empty,
                "every refused keyword sits in the keyword space of the" +
                " imported shader");
        }

        [Test]
        public void TheRefusedKeywordsAreTheKeptNineThreeRefusalsAndEveryNewKeyword()
        {
            var expected = NineThreeRefusedKeywordsTenZeroKeeps
                .Concat(KeywordsTenZeroAdds.Select(entry => entry.Keyword));
            Assert.That(
                Poiyomi100LiveValues.RefusedKeywords,
                Is.EquivalentTo(expected),
                "P10-LV-002: the refused list is the five kept 9.3" +
                " refusals and the eight keywords 10.0 adds");
            foreach (var keyword in NineThreeRefusedKeywordsTenZeroKeeps)
            {
                Assert.That(
                    PoiyomiLiveValues.RefusedKeywords, Does.Contain(keyword),
                    "no-op guard: '" + keyword + "' is a 9.3 refusal");
            }

            var familyNames = new HashSet<string>(
                Poiyomi100LiveValues.Model.Families.Select(family => family.Name));
            foreach (var keyword in Poiyomi100LiveValues.RefusedKeywords)
            {
                Assert.That(
                    familyNames.Contains(keyword), Is.True,
                    "the refused keyword '" + keyword + "' carries its" +
                    " dead value family");
            }
        }

        // --- P10-LV-003 ---------------------------------------------

        [Test]
        public void KeyOnlyFamiliesAreTheNineThreeKeyOnlyKeywordsThatTenZeroKeeps()
        {
            var nineThree = PoiyomiLiveValues.KeyOnlyFamilies()
                .Select(family => family.Name)
                .ToList();
            var tenZero = Poiyomi100LiveValues.KeyOnlyFamilies()
                .Select(family => family.Name)
                .ToList();
            var features = Sources()[0].ShaderFeatureKeywords;
            Assert.That(
                tenZero,
                Is.EquivalentTo(nineThree.Where(features.Contains)),
                "P10-LV-003: the 10.0 KeyOnly families are the 9.3" +
                " KeyOnly keywords that 10.0 still declares");
            Assert.That(
                nineThree.Count - tenZero.Count, Is.EqualTo(3),
                "no-op guard: 10.0 drops three 9.3 KeyOnly keywords");
            var modelNames = Poiyomi100LiveValues.Model.Families
                .Select(family => family.Name)
                .ToList();
            Assert.That(
                modelNames.Intersect(tenZero), Is.EquivalentTo(tenZero),
                "the model holds every KeyOnly family");
        }

        // --- P10-LV-004 and P10-LV-005: the family rule -------------

        /// <summary>
        /// The proof of every family. Each member, its <c>_ST</c>,
        /// <c>_TexelSize</c> and <c>_HDR</c> companions, and its
        /// sampler may be read only inside conditional compilation
        /// blocks that cannot compile without the family keyword,
        /// with <c>OPTIMIZER_ENABLED</c> undefined as on an unlocked
        /// material. A member read anywhere else is live while the
        /// keyword is off.
        /// </summary>
        [Test]
        public void EveryFamilyMemberIsReadOnlyUnderItsKeyword()
        {
            var offenders = new SortedSet<string>(StringComparer.Ordinal);
            var checkedReads = 0;
            foreach (var family in Poiyomi100LiveValues.Model.Families)
            {
                foreach (var member in family.Properties)
                {
                    foreach (var source in Sources())
                    {
                        foreach (var token in TokensOf(member))
                        {
                            foreach (var read in source.ReadsOf(token))
                            {
                                checkedReads++;
                                if (source.CompilesWithout(
                                        read.Condition, family.Name))
                                {
                                    offenders.Add(
                                        family.Name + ": " + token + " at " +
                                        Path.GetFileName(source.Path) +
                                        ":" + read.Line);
                                }
                            }
                        }
                    }
                }
            }

            Assert.That(
                checkedReads, Is.GreaterThan(10000),
                "no-op guard: the check must see the family reads");
            Assert.That(
                offenders, Is.Empty,
                "a family member is read outside its keyword. Offenders: " +
                string.Join(", ", offenders.Take(40)));
        }

        /// <summary>
        /// The reader must see a read that compiles without the
        /// keyword. The main texture is read on every compile, so a
        /// reader that answered "gated" for it would prove nothing.
        /// </summary>
        [Test]
        public void TheGateReaderSeesAnUngatedRead()
        {
            var source = Sources()[0];
            var reads = source.ReadsOf(Poiyomi100Properties.MainTex).ToList();
            Assert.That(reads, Is.Not.Empty);
            Assert.That(
                reads.Any(read => source.CompilesWithout(
                    read.Condition, "GEOM_TYPE_BRANCH")),
                Is.True,
                "the main texture is read without the decal keyword");
            var decal = source.ReadsOf("_DecalTexture").ToList();
            Assert.That(decal, Is.Not.Empty);
            Assert.That(
                decal.All(read => !source.CompilesWithout(
                    read.Condition, "GEOM_TYPE_BRANCH")),
                Is.True,
                "the first decal texture is read only under its keyword");
        }

        [Test]
        public void EveryFamilyKeywordIsAShaderFeatureNoFileDefines()
        {
            foreach (var source in Sources())
            {
                foreach (var family in Poiyomi100LiveValues.Model.Families)
                {
                    Assert.That(
                        source.ShaderFeatureKeywords.Contains(family.Name),
                        Is.True,
                        family.Name + " is a shader_feature keyword of " +
                        source.Path);
                    Assert.That(
                        source.MultiCompileKeywords.Contains(family.Name),
                        Is.False,
                        family.Name + " is no multi_compile keyword");
                    Assert.That(
                        source.Defines(family.Name),
                        Is.False,
                        family.Name + " is never defined by the file");
                    Assert.That(
                        family.Switches, Is.EqualTo(new[] { family.Name }));
                }
            }
        }

        [Test]
        public void FamiliesNameOnlyDeclaredNames()
        {
            var declared = new HashSet<string>(
                Poiyomi100LiveValues.DeclaredUniforms, StringComparer.Ordinal);
            var unknown = Poiyomi100LiveValues.Model.Families
                .SelectMany(family => family.Properties
                    .Where(member => !declared.Contains(member))
                    .Select(member => family.Name + ": " + member))
                .ToList();
            Assert.That(
                unknown, Is.Empty,
                "every family member must be a declared 10.0 name." +
                " Unknown: " + string.Join(", ", unknown));
        }

        [Test]
        public void FamiliesNeverHoldASwitchOrAFamilyTwice()
        {
            var families = Poiyomi100LiveValues.Model.Families;
            var switches = new HashSet<string>(
                families.SelectMany(family => family.Switches));
            var offenders = families
                .SelectMany(family => family.Properties
                    .Where(switches.Contains)
                    .Select(member => family.Name + ": " + member))
                .ToList();
            Assert.That(offenders, Is.Empty, "no family may hold a switch");
            Assert.That(
                families.Select(family => family.Name).Distinct().Count(),
                Is.EqualTo(families.Count),
                "one family per keyword");
        }

        // --- the Changed, New and Removed rows ----------------------

        private static IEnumerable<TestCaseData> ReadOutsideCases()
        {
            return MembersReadOutsideTheKeyword.Select(entry =>
                new TestCaseData(entry.Keyword, entry.Member)
                    .SetName(entry.Row + " a member that 10.0 reads outside '" +
                             entry.Keyword + "' leaves the family"));
        }

        private static IEnumerable<TestCaseData> NoLongerDeclaredCases()
        {
            return MembersTenZeroNoLongerDeclares.Select(entry =>
                new TestCaseData(entry.Keyword, entry.Member)
                    .SetName(entry.Row + " a member that 10.0 no longer" +
                             " declares leaves '" + entry.Keyword + "'"));
        }

        private static IEnumerable<TestCaseData> AddedMemberCases()
        {
            return MembersTenZeroAdds.Select(entry =>
                new TestCaseData(entry.Keyword, entry.Member)
                    .SetName(entry.Row + " a member that 10.0 gates under '" +
                             entry.Keyword + "' joins the family"));
        }

        private static IEnumerable<TestCaseData> DroppedKeywordCases()
        {
            return KeywordsTenZeroDropped.Select(entry =>
                new TestCaseData(entry.Keyword)
                    .SetName(entry.Row + " the family of '" + entry.Keyword +
                             "', which 10.0 drops, is not carried"));
        }

        private static IEnumerable<TestCaseData> NewKeywordCases()
        {
            return KeywordsTenZeroAdds.Select(entry =>
                new TestCaseData(entry.Keyword)
                    .SetName(entry.Row + " the new keyword '" + entry.Keyword +
                             "' is refused with its family"));
        }

        private static IEnumerable<TestCaseData> GatesNoMemberCases()
        {
            return KeywordsThatGateNoMember.Select(entry =>
                new TestCaseData(entry.Keyword)
                    .SetName(entry.Row + " the keyword '" + entry.Keyword +
                             "' gates no member and carries no family"));
        }

        [Test]
        [TestCaseSource(nameof(ReadOutsideCases))]
        public void AMemberThatTenZeroReadsOutsideItsKeywordLeavesTheFamily(
            string keyword, string member)
        {
            Assert.That(
                NineThreeFamily(keyword).Properties, Does.Contain(member),
                "no-op guard: the 9.3 family holds the member");
            Assert.That(
                TenZeroFamily(keyword).Properties, Does.Not.Contain(member),
                "the 10.0 family must not hold a member read outside it");
            Assert.That(
                Sources().Any(source => TokensOf(member)
                    .SelectMany(source.ReadsOf)
                    .Any(read => source.CompilesWithout(
                        read.Condition, keyword))),
                Is.True,
                "10.0 reads the member without the keyword");
        }

        [Test]
        [TestCaseSource(nameof(NoLongerDeclaredCases))]
        public void AMemberThatTenZeroNoLongerDeclaresLeavesTheFamily(
            string keyword, string member)
        {
            Assert.That(
                NineThreeFamily(keyword).Properties, Does.Contain(member),
                "no-op guard: the 9.3 family holds the member");
            Assert.That(
                Poiyomi100LiveValues.Model.Declares(member), Is.False,
                "10.0 does not declare the member");
            Assert.That(
                TenZeroFamily(keyword).Properties, Does.Not.Contain(member));
        }

        [Test]
        [TestCaseSource(nameof(AddedMemberCases))]
        public void AMemberThatTenZeroGatesUnderTheKeywordJoinsTheFamily(
            string keyword, string member)
        {
            Assert.That(
                NineThreeFamily(keyword).Properties, Does.Not.Contain(member),
                "no-op guard: the 9.3 family lacks the member");
            Assert.That(
                TenZeroFamily(keyword).Properties, Does.Contain(member));
            Assert.That(
                Sources().Any(source =>
                    TokensOf(member).SelectMany(source.ReadsOf).Any()),
                Is.True,
                "10.0 reads the member");
        }

        [Test]
        [TestCaseSource(nameof(DroppedKeywordCases))]
        public void AFamilyWhoseKeywordTenZeroDropsIsNotCarried(string keyword)
        {
            Assert.That(
                NineThreeFamily(keyword), Is.Not.Null,
                "no-op guard: 9.3 has the family");
            Assert.That(
                Sources()[0].ShaderFeatureKeywords.Contains(keyword),
                Is.False, "10.0 declares no such keyword");
            Assert.That(
                Poiyomi100LiveValues.Model.Families.Any(family =>
                    family.Name == keyword),
                Is.False);
        }

        [Test]
        [TestCaseSource(nameof(NewKeywordCases))]
        public void ANewTenZeroKeywordIsRefusedWithItsFamily(string keyword)
        {
            Assert.That(
                PoiyomiLiveValues.Model.Families.Any(family =>
                    family.Name == keyword),
                Is.False, "no-op guard: 9.3 has no such family");
            Assert.That(
                Poiyomi100LiveValues.RefusedKeywords, Does.Contain(keyword));
            Assert.That(TenZeroFamily(keyword).Properties, Is.Not.Empty);
        }

        [Test]
        [TestCaseSource(nameof(GatesNoMemberCases))]
        public void AKeywordThatGatesNoMemberCarriesNoFamily(string keyword)
        {
            Assert.That(
                Poiyomi100LiveValues.ClassifiedKeywords, Does.Contain(keyword));
            Assert.That(
                Poiyomi100LiveValues.Model.Families.Any(family =>
                    family.Name == keyword),
                Is.False);
        }

        // --- the Properties constants (P10-PR-01 to P10-PR-22) ------

        [Test]
        public void EveryPropertyConstantIsATenZeroPropertiesEntry()
        {
            var main = PropertiesEntriesOf(Sources()[0].Text);
            var twoPass = PropertiesEntriesOf(Sources()[1].Text);
            var constants = typeof(Poiyomi100Properties)
                .GetFields(System.Reflection.BindingFlags.Static |
                           System.Reflection.BindingFlags.NonPublic)
                .Select(field => (string)field.GetValue(null))
                .ToList();
            Assert.That(constants.Count, Is.EqualTo(22));
            foreach (var name in constants)
            {
                Assert.That(
                    twoPass.Contains(name), Is.True,
                    name + " is a Two Pass Properties entry");
                if (name != Poiyomi100Properties.TwoPassMode)
                {
                    Assert.That(
                        main.Contains(name), Is.True,
                        name + " is a main Properties entry");
                }
            }
        }

        // --- helpers ------------------------------------------------

        private static AtlasDeadValueFamily NineThreeFamily(string keyword)
        {
            return PoiyomiLiveValues.Model.Families
                .SingleOrDefault(family => family.Name == keyword);
        }

        private static AtlasDeadValueFamily TenZeroFamily(string keyword)
        {
            var family = Poiyomi100LiveValues.Model.Families
                .SingleOrDefault(candidate => candidate.Name == keyword);
            Assert.That(
                family, Is.Not.Null, "the 10.0 model has a '" + keyword +
                "' family");
            return family;
        }

        private static IEnumerable<string> TokensOf(string member)
        {
            yield return member;
            yield return member + "_ST";
            yield return member + "_TexelSize";
            yield return member + "_HDR";
            yield return "sampler" + member;
        }

        private static Shader LoadShader(string guid)
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            Assert.That(path, Is.Not.Empty);
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
            Assert.That(shader, Is.Not.Null);
            return shader;
        }

        // --- the declared-name extraction (P10-LV-001) --------------

        private static readonly Regex PropertiesEntry = new Regex(
            @"^[ \t]*(?:(?:\[[^\]]*\])[ \t]*)*(?://[ \t]*)?" +
            @"(_[A-Za-z0-9_]+)[ \t]*\(",
            RegexOptions.Multiline);
        private static readonly Regex UniformDeclaration = new Regex(
            @"^[ \t]*(?:uniform[ \t]+)?(?:static[ \t]+)?(?:const[ \t]+)?" +
            @"(?:float|half|fixed|int|uint|bool)[1-4]?(?:x[1-4])?" +
            @"[ \t]+(_[A-Za-z0-9_]+)[ \t]*(\[[0-9]+\])?[ \t]*;",
            RegexOptions.Multiline);
        private static readonly Regex TextureDeclaration = new Regex(
            @"^[ \t]*(?://[ \t]*)?(?:Texture2D|Texture2DArray|" +
            @"Texture3D|TextureCube|sampler2D|sampler3D|samplerCUBE|" +
            @"SamplerState|uniform[ \t]+sampler2D|uniform[ \t]+" +
            @"SamplerState)[ \t]*(?:[<][^>]*[>])?[ \t]*" +
            @"([A-Za-z_][A-Za-z0-9_]*)[ \t]*(\[[0-9]+\])?[ \t]*;",
            RegexOptions.Multiline);

        /// <summary>
        /// The script-set global forms that the 9.3 extraction left
        /// out: <c>uniform Texture2D</c> and its array and 3D forms,
        /// uniform arrays with a macro size, <c>sampler2D_float</c>,
        /// and <c>UNITY_DECLARE_TEX2DARRAY_NOSAMPLER</c>.
        /// </summary>
        private static readonly Regex GlobalDeclaration = new Regex(
            @"^[ \t]*(?:uniform[ \t]+(?:Texture2D|Texture2DArray|" +
            @"Texture3D|sampler2D|float|half|int|uint|bool)[1-4]?" +
            @"(?:x[1-4])?|sampler2D_float|" +
            @"UNITY_DECLARE_TEX2DARRAY_NOSAMPLER\()[ \t]*(?:<[^>]*>)?" +
            @"[ \t]*([A-Za-z_][A-Za-z0-9_]*)[ \t]*" +
            @"(?:\[[A-Za-z0-9_]+\])?[ \t]*\)?[ \t]*;",
            RegexOptions.Multiline);

        private static IEnumerable<string> DeclaredNamesOf(string source)
        {
            foreach (var pattern in new[]
                     {
                         PropertiesEntry, UniformDeclaration,
                         TextureDeclaration, GlobalDeclaration,
                     })
            {
                foreach (Match match in pattern.Matches(source))
                {
                    yield return match.Groups[1].Value;
                }
            }
        }

        private static HashSet<string> PropertiesEntriesOf(string source)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (Match match in PropertiesEntry.Matches(source))
            {
                names.Add(match.Groups[1].Value);
            }

            return names;
        }
    }

    /// <summary>
    /// One installed 10.0 file, read for the family proof. It keeps
    /// the conditional compilation condition of every line after
    /// <c>SubShader</c> and indexes every identifier read there. A
    /// declaration line is no read. A <c>#define</c> body counts as a
    /// read under the condition of the define.
    /// <para>
    /// A condition answers whether a line can compile with one keyword
    /// undefined and <c>OPTIMIZER_ENABLED</c> undefined. Every other
    /// <c>defined</c> test stays free, which over-approximates what can
    /// compile, with two narrowings. A macro that the file defines and
    /// that no pragma declares can be defined only where one of its
    /// <c>#define</c> lines compiles. A <c>POI_</c> macro that the file
    /// neither defines nor declares is never defined. Any other
    /// expression, such as a version compare, is a free atom.
    /// </para>
    /// </summary>
    internal sealed class TenZeroSource
    {
        internal readonly struct Read
        {
            internal int Line { get; }
            internal ConditionNode[] Condition { get; }

            internal Read(int line, ConditionNode[] condition)
            {
                Line = line;
                Condition = condition;
            }
        }

        internal string Path { get; }
        internal string Text { get; }
        internal HashSet<string> ShaderFeatureKeywords { get; } =
            new HashSet<string>(StringComparer.Ordinal);
        internal HashSet<string> MultiCompileKeywords { get; } =
            new HashSet<string>(StringComparer.Ordinal);
        internal bool Defines(string macro) => defines.ContainsKey(macro);

        private readonly Dictionary<string, List<Read>> reads =
            new Dictionary<string, List<Read>>(StringComparer.Ordinal);
        private readonly Dictionary<string, List<ConditionNode[]>> defines =
            new Dictionary<string, List<ConditionNode[]>>(StringComparer.Ordinal);
        private readonly Dictionary<ConditionNode[], ConditionNode> resolved =
            new Dictionary<ConditionNode[], ConditionNode>();
        private readonly Dictionary<(ConditionNode[], string), bool> answers =
            new Dictionary<(ConditionNode[], string), bool>();

        private static readonly Regex Directive =
            new Regex(@"^\s*#\s*(\w+)\s*(.*)$");
        private static readonly Regex Identifier =
            new Regex(@"[A-Za-z_][A-Za-z0-9_]*");
        private static readonly Regex[] Declarations =
        {
            new Regex(
                @"^[ \t]*(?:uniform[ \t]+)?(?:static[ \t]+)?(?:const[ \t]+)?" +
                @"(?:float|half|fixed|int|uint|bool)[1-4]?(?:x[1-4])?[ \t]+" +
                @"_[A-Za-z0-9_]+[ \t]*(?:\[[A-Za-z0-9_]+\])?[ \t]*;\s*$"),
            new Regex(
                @"^[ \t]*(?:uniform[ \t]+)?(?:Texture2D(?:_float|_half)?|" +
                @"Texture2DArray(?:_float|_half)?|Texture3D|TextureCube|" +
                @"TextureCubeArray|sampler2D(?:_float|_half)?|sampler3D|" +
                @"samplerCUBE|SamplerState|sampler)[ \t]*(?:<[^>]*>)?[ \t]*" +
                @"[A-Za-z_][A-Za-z0-9_]*[ \t]*(?:\[[A-Za-z0-9_]+\])?" +
                @"[ \t]*;\s*$"),
            new Regex(
                @"^[ \t]*UNITY_DECLARE_[A-Z0-9_]+\(\s*[A-Za-z_][A-Za-z0-9_]*" +
                @"\s*\)\s*;?\s*$"),
        };

        private TenZeroSource(string path, string text)
        {
            Path = path;
            Text = text;
            Scan(StripComments(text));
        }

        // Keep the older pins independent of the installed release.
        // The development installation must match the 10.0.33 pair.
        internal const string Main29 =
            "86241bb5aa720be7b281c0f9a701fbb735a753c5e50278445bf65566e1413448";
        internal const string TwoPass29 =
            "c134c73a4cc2f6df9d81c3187f19dd126d712d628f074f31e22d381fe83e2f25";
        internal const string Main32 =
            "585c588c59cdd4e6f16db6b44c9c485718cbdd95f73c66fbfa4819ffcd2f883d";
        internal const string TwoPass32 =
            "498eea2c86f0d4549956e2efe83067ee7401c3fc53ce32309cfa3a7a9525575d";
        internal const string Main33 =
            "6cb47305113f23266127aae7dc84b1c19a8eff625f0b8d0caf2e74242f47d542";
        internal const string TwoPass33 =
            "14be21bc7370127592d7c15b65f24a795c5e0404d90fe07aefc44b7b1d94d5bb";

        internal static string ExpectedHash(bool twoPass)
        {
            return twoPass ? TwoPass33 : Main33;
        }

        internal static TenZeroSource Load(bool twoPass)
        {
            var text = ReadVerified(twoPass, out var path);
            return new TenZeroSource(path, text);
        }

        internal static string ReadVerified(bool twoPass, out string path)
        {
            var guid = twoPass
                ? PoiyomiSourceAttestation.TenZeroTwoPassShaderGuid
                : PoiyomiSourceAttestation.TenZeroMainShaderGuid;
            path = AssetDatabase.GUIDToAssetPath(guid);
            Assert.That(path, Does.StartWith("Packages/com.poiyomi.toon/"),
                "the shader GUID must resolve inside the installed package: " + guid);
            var raw = File.ReadAllText(path, Encoding.UTF8);
            Assert.That(
                PoiyomiSourceAttestation.ComputeNormalizedSourceHash(raw),
                Is.EqualTo(ExpectedHash(twoPass)),
                path + " must match Poiyomi Toon 10.0.33");
            return raw.Replace("\r\n", "\n").Replace('\r', '\n');
        }

        internal IEnumerable<Read> ReadsOf(string token)
        {
            return reads.TryGetValue(token, out var list)
                ? list
                : Enumerable.Empty<Read>();
        }

        /// <summary>
        /// Whether a line under the condition can compile with the
        /// keyword undefined.
        /// </summary>
        internal bool CompilesWithout(ConditionNode[] condition, string keyword)
        {
            if (answers.TryGetValue((condition, keyword), out var known))
            {
                return known;
            }

            var formula = FormulaOf(condition);

            var assignment = new Dictionary<string, bool>(StringComparer.Ordinal)
            {
                ["def:OPTIMIZER_ENABLED"] = false,
                ["def:" + keyword] = false,
            };
            var atoms = new List<string>();
            formula.CollectAtoms(atoms);
            var answer = Satisfiable(formula, assignment, atoms, 0);
            answers[(condition, keyword)] = answer;
            return answer;
        }

        /// <summary>
        /// Whether a line under the condition can compile while every
        /// shader_feature keyword outside the enabled set is undefined,
        /// as for an unlocked material. Every other atom stays free.
        /// </summary>
        internal bool CompilesWithOnly(
            ConditionNode[] condition, ISet<string> enabled)
        {
            var formula = FormulaOf(condition);

            var assignment = new Dictionary<string, bool>(StringComparer.Ordinal)
            {
                ["def:OPTIMIZER_ENABLED"] = false,
            };
            foreach (var keyword in ShaderFeatureKeywords)
            {
                if (!enabled.Contains(keyword))
                {
                    assignment["def:" + keyword] = false;
                }
            }

            var atoms = new List<string>();
            formula.CollectAtoms(atoms);
            return Satisfiable(formula, assignment, atoms, 0);
        }

        private ConditionNode FormulaOf(ConditionNode[] condition)
        {
            if (!resolved.TryGetValue(condition, out var formula))
            {
                formula = ConditionNode.And(condition.Select(
                    part => Resolve(part, new HashSet<string>())).ToArray());
                resolved[condition] = formula;
            }

            return formula;
        }

        private static bool Satisfiable(
            ConditionNode formula,
            Dictionary<string, bool> assignment,
            List<string> atoms,
            int next)
        {
            var value = formula.Evaluate(assignment);
            if (value.HasValue)
            {
                return value.Value;
            }

            while (next < atoms.Count && assignment.ContainsKey(atoms[next]))
            {
                next++;
            }

            if (next == atoms.Count)
            {
                return false;
            }

            var atom = atoms[next];
            foreach (var choice in new[] { false, true })
            {
                assignment[atom] = choice;
                var found = Satisfiable(formula, assignment, atoms, next + 1);
                assignment.Remove(atom);
                if (found)
                {
                    return true;
                }
            }

            return false;
        }

        private ConditionNode Resolve(ConditionNode node, HashSet<string> visiting)
        {
            switch (node.Kind)
            {
                case ConditionKind.And:
                    return ConditionNode.And(node.Children
                        .Select(child => Resolve(child, visiting)).ToArray());
                case ConditionKind.Or:
                    return ConditionNode.Or(node.Children
                        .Select(child => Resolve(child, visiting)).ToArray());
                case ConditionKind.Not:
                    return ConditionNode.Not(Resolve(node.Children[0], visiting));
                case ConditionKind.Defined:
                    return ResolveDefined(node, visiting);
                default:
                    return node;
            }
        }

        private ConditionNode ResolveDefined(ConditionNode node, HashSet<string> visiting)
        {
            var name = node.Name;
            var declared = ShaderFeatureKeywords.Contains(name) ||
                           MultiCompileKeywords.Contains(name);
            if (declared || visiting.Contains(name))
            {
                return node;
            }

            if (!defines.TryGetValue(name, out var sites))
            {
                return name.StartsWith("POI_", StringComparison.Ordinal)
                    ? ConditionNode.Constant(false)
                    : node;
            }

            visiting.Add(name);
            var alternatives = sites
                .Select(site => ConditionNode.And(site
                    .Select(part => Resolve(part, visiting)).ToArray()))
                .ToArray();
            visiting.Remove(name);
            return ConditionNode.And(
                ConditionNode.Atom("defined-at-use:" + name), ConditionNode.Or(alternatives));
        }

        private void Scan(string text)
        {
            var lines = text.Split('\n');
            var frames = new List<List<ConditionNode>>();
            var condition = new ConditionNode[0];
            var inShader = false;
            for (var index = 0; index < lines.Length; index++)
            {
                var lineNumber = index + 1;
                var line = lines[index];
                while (line.TrimEnd().EndsWith("\\", StringComparison.Ordinal) &&
                       index + 1 < lines.Length)
                {
                    var trimmed = line.TrimEnd();
                    line = trimmed.Substring(0, trimmed.Length - 1) + " " +
                           lines[++index];
                }

                var directive = Directive.Match(line);
                if (directive.Success)
                {
                    var name = directive.Groups[1].Value;
                    var argument = directive.Groups[2].Value.Trim();
                    switch (name)
                    {
                        case "if":
                            frames.Add(new List<ConditionNode> { ConditionNode.Parse(argument) });
                            break;
                        case "ifdef":
                            frames.Add(new List<ConditionNode>
                                { ConditionNode.Defined(FirstWord(argument)) });
                            break;
                        case "ifndef":
                            frames.Add(new List<ConditionNode>
                                { ConditionNode.Not(ConditionNode.Defined(FirstWord(argument))) });
                            break;
                        case "elif":
                            frames[frames.Count - 1].Add(ConditionNode.Parse(argument));
                            break;
                        case "else":
                            frames[frames.Count - 1].Add(ConditionNode.Constant(true));
                            break;
                        case "endif":
                            frames.RemoveAt(frames.Count - 1);
                            break;
                        case "pragma":
                            ScanPragma(argument);
                            break;
                        case "define":
                            var macro = Identifier.Match(argument).Value;
                            if (!defines.TryGetValue(macro, out var sites))
                            {
                                sites = new List<ConditionNode[]>();
                                defines[macro] = sites;
                            }

                            sites.Add(condition);
                            if (inShader)
                            {
                                Index(argument, lineNumber, condition);
                            }

                            break;
                    }

                    if (name == "if" || name == "ifdef" || name == "ifndef" ||
                        name == "elif" || name == "else" || name == "endif")
                    {
                        condition = Snapshot(frames);
                    }

                    continue;
                }

                if (!inShader)
                {
                    inShader = Regex.IsMatch(line, @"^\s*SubShader\b");
                    continue;
                }

                if (Declarations.Any(pattern => pattern.IsMatch(line)))
                {
                    continue;
                }

                Index(line, lineNumber, condition);
            }

            Assert.That(frames, Is.Empty, "the conditional blocks balance");
        }

        private void ScanPragma(string argument)
        {
            var words = argument.Split(
                new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0)
            {
                return;
            }

            HashSet<string> target;
            if (words[0].StartsWith("shader_feature", StringComparison.Ordinal))
            {
                target = ShaderFeatureKeywords;
            }
            else if (words[0].StartsWith("multi_compile", StringComparison.Ordinal))
            {
                target = MultiCompileKeywords;
            }
            else
            {
                return;
            }

            foreach (var word in words.Skip(1))
            {
                if (word.Trim('_').Length > 0)
                {
                    target.Add(word);
                }
            }
        }

        private void Index(string text, int line, ConditionNode[] condition)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (Match match in Identifier.Matches(text))
            {
                if (!seen.Add(match.Value))
                {
                    continue;
                }

                if (!reads.TryGetValue(match.Value, out var list))
                {
                    list = new List<Read>();
                    reads[match.Value] = list;
                }

                list.Add(new Read(line, condition));
            }
        }

        private static ConditionNode[] Snapshot(List<List<ConditionNode>> frames)
        {
            var parts = new List<ConditionNode>();
            foreach (var frame in frames)
            {
                for (var branch = 0; branch < frame.Count - 1; branch++)
                {
                    parts.Add(ConditionNode.Not(frame[branch]));
                }

                parts.Add(frame[frame.Count - 1]);
            }

            return parts.ToArray();
        }

        private static string FirstWord(string text)
        {
            return text.Split(
                new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries)[0];
        }

        /// <summary>
        /// Comments become blanks that keep the line count. A string
        /// literal stays intact, so a URL in a display name never cuts
        /// the line.
        /// </summary>
        private static string StripComments(string text)
        {
            var output = new StringBuilder(text.Length);
            var index = 0;
            while (index < text.Length)
            {
                var current = text[index];
                if (current == '"')
                {
                    var end = index + 1;
                    while (end < text.Length && text[end] != '"' &&
                           text[end] != '\n')
                    {
                        end++;
                    }

                    var stop = Math.Min(end + 1, text.Length);
                    output.Append(text, index, stop - index);
                    index = stop;
                    continue;
                }

                if (current == '/' && index + 1 < text.Length &&
                    text[index + 1] == '/')
                {
                    while (index < text.Length && text[index] != '\n')
                    {
                        index++;
                    }

                    continue;
                }

                if (current == '/' && index + 1 < text.Length &&
                    text[index + 1] == '*')
                {
                    var end = text.IndexOf("*/", index + 2, StringComparison.Ordinal);
                    end = end < 0 ? text.Length : end + 2;
                    for (var cursor = index; cursor < end; cursor++)
                    {
                        if (text[cursor] == '\n')
                        {
                            output.Append('\n');
                        }
                    }

                    index = end;
                    continue;
                }

                output.Append(current);
                index++;
            }

            return output.ToString();
        }
    }

    internal enum ConditionKind
    {
        And,
        Or,
        Not,
        Defined,
        Atom,
        Constant,
    }

    /// <summary>
    /// One node of a preprocessor condition of a 10.0 file.
    /// </summary>
    internal sealed class ConditionNode
    {
        internal ConditionKind Kind { get; }
        internal string Name { get; }
        internal bool Value { get; }
        internal ConditionNode[] Children { get; }

        private ConditionNode(ConditionKind kind, string name, bool value, ConditionNode[] children)
        {
            Kind = kind;
            Name = name;
            Value = value;
            Children = children;
        }

        internal static ConditionNode And(params ConditionNode[] children) =>
            new ConditionNode(ConditionKind.And, null, false, children);
        internal static ConditionNode Or(params ConditionNode[] children) =>
            new ConditionNode(ConditionKind.Or, null, false, children);
        internal static ConditionNode Not(ConditionNode child) =>
            new ConditionNode(ConditionKind.Not, null, false, new[] { child });
        internal static ConditionNode Defined(string name) =>
            new ConditionNode(ConditionKind.Defined, name, false, null);
        internal static ConditionNode Atom(string text) =>
            new ConditionNode(ConditionKind.Atom, text, false, null);
        internal static ConditionNode Constant(bool value) =>
            new ConditionNode(ConditionKind.Constant, null, value, null);

        private string Key => Kind == ConditionKind.Defined
            ? "def:" + Name
            : "atom:" + Name;

        internal void CollectAtoms(List<string> atoms)
        {
            switch (Kind)
            {
                case ConditionKind.Defined:
                case ConditionKind.Atom:
                    if (!atoms.Contains(Key))
                    {
                        atoms.Add(Key);
                    }

                    return;
                case ConditionKind.Constant:
                    return;
                default:
                    foreach (var child in Children)
                    {
                        child.CollectAtoms(atoms);
                    }

                    return;
            }
        }

        internal bool? Evaluate(Dictionary<string, bool> assignment)
        {
            switch (Kind)
            {
                case ConditionKind.Constant:
                    return Value;
                case ConditionKind.Defined:
                case ConditionKind.Atom:
                    return assignment.TryGetValue(Key, out var value)
                        ? value
                        : (bool?)null;
                case ConditionKind.Not:
                    var inner = Children[0].Evaluate(assignment);
                    return inner.HasValue ? !inner.Value : (bool?)null;
                case ConditionKind.And:
                {
                    var unknown = false;
                    foreach (var child in Children)
                    {
                        var result = child.Evaluate(assignment);
                        if (result == false)
                        {
                            return false;
                        }

                        unknown |= !result.HasValue;
                    }

                    return unknown ? (bool?)null : true;
                }
                default:
                {
                    var unknown = false;
                    foreach (var child in Children)
                    {
                        var result = child.Evaluate(assignment);
                        if (result == true)
                        {
                            return true;
                        }

                        unknown |= !result.HasValue;
                    }

                    return unknown ? (bool?)null : false;
                }
            }
        }

        private static readonly Regex ConditionToken = new Regex(
            @"&&|\|\||!=|==|>=|<=|[()!<>]|[A-Za-z_][A-Za-z0-9_]*|\d+[A-Za-z0-9_.]*|\S");

        /// <summary>
        /// Parses an <c>#if</c> or <c>#elif</c> expression. <c>&amp;&amp;</c>,
        /// <c>||</c>, <c>!</c>, parentheses and <c>defined</c> keep
        /// their meaning. A literal 0 is false and any other digit
        /// literal is true. Anything else, such as a compare, becomes
        /// one free atom. Text the parser cannot consume becomes one
        /// free atom too.
        /// </summary>
        internal static ConditionNode Parse(string expression)
        {
            var tokens = ConditionToken.Matches(expression)
                .Cast<Match>().Select(match => match.Value).ToList();
            var position = 0;
            var result = ParseOr(tokens, ref position);
            return position == tokens.Count
                ? result
                : Atom("unparsed:" + expression);
        }

        private static string Peek(List<string> tokens, int position) =>
            position < tokens.Count ? tokens[position] : null;

        private static ConditionNode ParseOr(List<string> tokens, ref int position)
        {
            var parts = new List<ConditionNode> { ParseAnd(tokens, ref position) };
            while (Peek(tokens, position) == "||")
            {
                position++;
                parts.Add(ParseAnd(tokens, ref position));
            }

            return parts.Count == 1 ? parts[0] : Or(parts.ToArray());
        }

        private static ConditionNode ParseAnd(List<string> tokens, ref int position)
        {
            var parts = new List<ConditionNode> { ParseNot(tokens, ref position) };
            while (Peek(tokens, position) == "&&")
            {
                position++;
                parts.Add(ParseNot(tokens, ref position));
            }

            return parts.Count == 1 ? parts[0] : And(parts.ToArray());
        }

        private static ConditionNode ParseNot(List<string> tokens, ref int position)
        {
            if (Peek(tokens, position) == "!")
            {
                position++;
                return Not(ParseNot(tokens, ref position));
            }

            return ParsePrimary(tokens, ref position);
        }

        private static ConditionNode ParsePrimary(List<string> tokens, ref int position)
        {
            if (Peek(tokens, position) == "defined")
            {
                position++;
                if (Peek(tokens, position) == "(")
                {
                    position++;
                    var name = tokens[position++];
                    position++;
                    return Defined(name);
                }

                return Defined(tokens[position++]);
            }

            if (Peek(tokens, position) == "(")
            {
                var start = position;
                position++;
                var inner = ParseOr(tokens, ref position);
                if (Peek(tokens, position) == ")")
                {
                    position++;
                    var next = Peek(tokens, position);
                    if (next == null || next == "&&" || next == "||" ||
                        next == ")")
                    {
                        return inner;
                    }
                }

                position = start;
            }

            return ParseChunk(tokens, ref position);
        }

        private static ConditionNode ParseChunk(List<string> tokens, ref int position)
        {
            var depth = 0;
            var parts = new List<string>();
            while (position < tokens.Count)
            {
                var token = tokens[position];
                if (depth == 0 && (token == "&&" || token == "||" || token == ")"))
                {
                    break;
                }

                if (token == "(")
                {
                    depth++;
                }
                else if (token == ")")
                {
                    depth--;
                }

                parts.Add(token);
                position++;
            }

            var text = string.Join(" ", parts);
            if (Regex.IsMatch(text, @"^0+$"))
            {
                return Constant(false);
            }

            if (Regex.IsMatch(text, @"^[1-9][0-9]*$"))
            {
                return Constant(true);
            }

            return Atom(text);
        }
    }
}
