using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Semantics.Poiyomi;
using Alrauna.Amuse.Editor.Semantics.Poiyomi.V100;
using Alrauna.Amuse.Editor.ShaderSupport;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using InstalledSource = Alrauna.Amuse.Tests.Editor.Semantics.Poiyomi.V100.TenZeroSource;
using FakeValues = Alrauna.Amuse.Tests.Editor.Semantics.Poiyomi
    .LockedSourceReproductionTests.FakeValues;

namespace Alrauna.Amuse.Tests.Editor.Semantics.Poiyomi.V100
{
    /// <summary>
    /// The 10.0 branches of the locked reproduction: the alignment, the
    /// lock conditions, and the plan of a locked Poiyomi 10.0 original.
    /// The row IDs name the ledger rows of the 2026-12-18 Poiyomi 10.0
    /// lock review (docs/decisions.md "Attestation"). The hand-built
    /// texts hold synthetic names. The tests that read vendor text read
    /// the installed 10.0 shaders at run time and commit none of it.
    /// The real lock round trip is the gated Poiyomi100RealLockTests.
    /// </summary>
    public sealed class Poiyomi100LockedReproductionTests
    {
        private const string IncludeDetail =
            "The original text includes a file outside the Unity include set.";

        private const string GenerationEraDetail =
            "The lock era never locked a shader of this generation.";

        private const string ConditionDetail =
            "A removed condition block does not hold on the material.";

        private const string ConditionUnsupportedDetail =
            "A removed condition block uses a condition outside the accepted forms.";

        private const string KeywordSetEmptyDetail =
            "A removed keyword block belongs to a keyword set that the material leaves empty.";

        private const string PipelineCoreInclude =
            "#include \"Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl\"";

        // --- The locked 10.0 shapes the lock review found (P10-LK-010 to 013) ---
        // The removed shadow block reads isAnimated under `||` joins. The
        // removed outline block holds an equality under `||`. Both shapes
        // stand for blocks that the real 10.0.29 lock removes from a
        // default material.
        private const string ShadowCondition =
            "_CastShadows!=0 || isAnimated(_CastShadows) || _Debug!=0";

        private const string OutlineCondition =
            "_Outline!=1 || _OutlineFeature==1";

        [Test]
        public void ALockedTenZeroMaterialReproducesItsOriginalValues()
        {
            var properties = new[]
            {
                Prop("_Base", ShaderPropertyType.Color),
                Prop("_CastShadows", ShaderPropertyType.Float, 1f),
                Prop("_Debug", ShaderPropertyType.Float),
                Prop("_Outline", ShaderPropertyType.Float),
                Prop("_OutlineFeature", ShaderPropertyType.Float),
            };
            var source = TenZeroSource(
                States(
                    ("_Base", LockedPropertyState.Renamed),
                    ("_CastShadows", LockedPropertyState.Unused),
                    ("_Debug", LockedPropertyState.Unused),
                    ("_Outline", LockedPropertyState.Unused),
                    ("_OutlineFeature", LockedPropertyState.Unused)),
                new Dictionary<string, string> { { "_Base", "_Base_Mat" } },
                RemovedIfex(ShadowCondition, 10),
                RemovedIfex(OutlineCondition, 20));
            var baseColor = new Color(0.25f, 0.5f, 0.75f, 1f);
            var locked = new FakeValues()
                .WithColor("_Base_Mat", baseColor)
                .WithFloat("_CastShadows", 1f)
                .WithFloat("_Debug", 0f)
                .WithFloat("_Outline", 0f)
                .WithFloat("_OutlineFeature", 0f);

            var result = LockedSourceReproduction.Build(source, properties, locked);

            Assert.That(result.Succeeded, Is.True, result.RefusalDetail);
            Assert.That(result.Plan.ColorWrites["_Base"], Is.EqualTo(baseColor),
                "the renamed animated value moves back to its plain name");
            Assert.That(result.Plan.FloatWrites["_CastShadows"], Is.EqualTo(1f));
            Assert.That(result.Plan.FloatWrites["_Outline"], Is.EqualTo(0f));
            Assert.That(result.Plan.FloatWrites["_OutlineFeature"], Is.EqualTo(0f),
                "an equality under || is not the value of the material");
            Assert.That(
                LockedSourceReproduction.CheckConsistency(
                    source, properties, locked.Apply(result.Plan, "_Base_Mat")),
                Is.Null);
        }

        // Review Focus 3: the lock renamed an animated property. The
        // proven rename repeats the declaration under the renamed name
        // and renames every use. The same program with the uses renamed
        // and no renamed declaration is no proven rename, so it refuses.
        [Test]
        public void ARenamedAnimatedPropertyWithoutAProvenRenameRefuses()
        {
            var properties = new[]
            {
                Prop("_Lock", ShaderPropertyType.Float),
                Prop("_Body", ShaderPropertyType.Float, 0.5f),
            };
            var program = new[]
            {
                "            " + PipelineCoreInclude,
                "            float _Body;",
                "            o.Albedo = _Body;",
            };
            var renamedProgram = new[]
            {
                "            " + PipelineCoreInclude,
                "            float _Body_Mat;",
                "            o.Albedo = _Body_Mat;",
            };
            var original = OriginalText(new[] { "        _Body (\"Body\", Float) = 0.5" }, program);
            var proven = GeneratedText(
                new[]
                {
                    "        _Body (\"Body\", Float) = 0.5",
                    "        _Body_Mat (\"Body\", Float) = 0.5",
                },
                renamedProgram);
            var unproven = GeneratedText(
                new[] { "        _Body (\"Body\", Float) = 0.5" }, renamedProgram);

            var aligned = PoiyomiLockedSourceAlignment.Align(
                original, proven, properties, PoiyomiShaderGeneration.V100);
            Assert.That(aligned.Succeeded, Is.True,
                "no-op guard: the proven rename aligns, " + aligned.RefusalDetail);
            Assert.That(aligned.Source.Generation, Is.EqualTo(PoiyomiShaderGeneration.V100));
            Assert.That(aligned.Source.States["_Body"], Is.EqualTo(LockedPropertyState.Renamed));
            Assert.That(aligned.Source.RenamedNames["_Body"], Is.EqualTo("_Body_Mat"));
            var plan = LockedSourceReproduction.Build(
                aligned.Source, properties, new FakeValues().WithFloat("_Body_Mat", 0.75f));
            Assert.That(plan.Succeeded, Is.True, plan.RefusalDetail);
            Assert.That(plan.Plan.FloatWrites["_Body"], Is.EqualTo(0.75f));

            var refused = PoiyomiLockedSourceAlignment.Align(
                original, unproven, properties, PoiyomiShaderGeneration.V100);
            Assert.That(refused.Succeeded, Is.False,
                "a rename that the lock emulation does not prove refuses");
            Assert.That(refused.Source, Is.Null);
        }

        // --- Falsifier 1: a 9.3 removed-block list applied to 10.0. A block that only 10.0 removes is recorded. ---
        // The condition is a real removed-block condition of the
        // installed 10.0 source that the bundled 9.3 source never
        // holds. A wrong implementation that keeps the 9.3 condition
        // forms cannot read it, so it refuses the plan or drops the
        // block check. The 10.0 rules record the block, build the plan,
        // and still refuse a clone on which the condition fails.
        [Test]
        public void ABlockThatOnlyTenZeroRemovesIsRecordedAndChecked()
        {
            var condition = FirstTenZeroOnlyCondition("isAnimated(");
            var operands = PoiyomiLockCondition.ComparisonOperands(
                condition, PoiyomiShaderGeneration.V100);
            Assert.That(operands, Is.Not.Empty, "fixture precondition: the condition compares");
            // The declared defaults hold the condition, so the plan
            // keeps them.
            var declarations = operands
                .Select(name => "        " + name + " (\"" + name + "\", Float) = 1")
                .ToArray();
            var properties = new[] { Prop("_Lock", ShaderPropertyType.Float) }
                .Concat(operands.Select(name => Prop(name, ShaderPropertyType.Float, 1f)))
                .ToArray();
            var original = OriginalText(declarations, new[]
            {
                "            //ifex " + condition,
                "            float4 _Dead;",
                "            //endex",
                "            float _Kept;",
            });
            var generated = GeneratedText(declarations, new[] { "            float _Kept;" });

            var aligned = PoiyomiLockedSourceAlignment.Align(
                original, generated, properties, PoiyomiShaderGeneration.V100);

            Assert.That(aligned.Succeeded, Is.True, aligned.RefusalDetail);
            var block = aligned.Source.Blocks.Single();
            Assert.That(block.Kind, Is.EqualTo(LockedBlockKind.Ifex));
            Assert.That(block.Outcome, Is.EqualTo(LockedBlockOutcome.Removed));
            Assert.That(block.ConditionOrKeyword, Is.EqualTo(condition));

            var holds = new FakeValues();
            foreach (var name in operands)
            {
                holds.WithFloat(name, 1f);
            }

            var plan = LockedSourceReproduction.Build(aligned.Source, properties, holds);
            Assert.That(plan.Succeeded, Is.True, plan.RefusalDetail);
            Assert.That(
                LockedSourceReproduction.CheckConsistency(
                    aligned.Source, properties, holds.Apply(plan.Plan)),
                Is.Null);

            var fails = new FakeValues();
            foreach (var name in operands)
            {
                fails.WithFloat(name, 0f);
            }

            Assert.That(
                LockedSourceReproduction.CheckConsistency(
                    aligned.Source, properties, fails),
                Is.EqualTo(ConditionDetail),
                "the clone must keep the 10.0-only removed block removed");
        }

        // --- Falsifier 2: isNotAnimated under || counted as removal evidence. ---
        // The removal proves the condition, not each branch of a `||`.
        // A wrong implementation that still answers isNotAnimated true
        // passes a clone whose compared value lost the removal.
        [Test]
        public void IsNotAnimatedUnderADisjunctionReadsTheRealTag()
        {
            var properties = new[]
            {
                Prop("_A", ShaderPropertyType.Float),
                Prop("_B", ShaderPropertyType.Float),
            };
            var source = TenZeroSource(
                States(("_A", LockedPropertyState.Live), ("_B", LockedPropertyState.Live)),
                null,
                RemovedIfex("_A!=0 || isNotAnimated(_B)", 10));
            var animated = new FakeValues()
                .WithFloat("_A", 0f)
                .WithFloat("_B", 0f)
                .WithNonZeroAnimatedTag("_B", true);
            var notAnimated = new FakeValues()
                .WithFloat("_A", 0f)
                .WithFloat("_B", 0f);

            Assert.That(
                LockedSourceReproduction.CheckConsistency(source, properties, notAnimated),
                Is.Null,
                "no-op guard: a property that is not animated holds the branch");
            Assert.That(
                LockedSourceReproduction.CheckConsistency(source, properties, animated),
                Is.EqualTo(ConditionDetail));
        }

        // --- Falsifier 8: an Animated tag that is not a whole number reads as not animated. ---
        // Thry 2.74.4 counts any tag other than "0" as animated
        // (ShaderOptimizer.cs:703-706). With the light volumes tag
        // "true" the first group of the real 10.0 condition is false
        // for the vendor, and the specular value 1 makes the second
        // false, so the vendor keeps the block. A wrong implementation
        // that reads only whole numbers takes "true" as not animated,
        // holds the first group, and accepts the clone. The test uses
        // the production reader on a material of the installed shader.
        [TestCase("true")]
        [TestCase("1.0")]
        [TestCase("00")]
        [TestCase("-0")]
        public void AnAnimatedTagThatIsNotAWholeNumberCountsAsAnimated(string tag)
        {
            const string volumes = "_LightingEnableLightVolumes";
            const string specular = "_LightingLightVolumesSpecular";
            var condition = InstalledConditions(InstalledSource.ReadVerified(false, out _))
                .First(text => text.Contains("isNotAnimated(" + specular + ")")
                    && text.Contains("isNotAnimated(" + volumes + ")") && text.Contains("||"));
            var properties = new[]
            {
                Prop(volumes, ShaderPropertyType.Float, 1f),
                Prop(specular, ShaderPropertyType.Float),
            };
            var source = TenZeroSource(
                States((volumes, LockedPropertyState.Live), (specular, LockedPropertyState.Live)),
                null,
                RemovedIfex(condition, 10));
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(
                AssetDatabase.GUIDToAssetPath(PoiyomiSourceAttestation.TenZeroMainShaderGuid));
            var material = new Material(shader);
            try
            {
                material.SetFloat(volumes, 0f);
                material.SetFloat(specular, 1f);
                material.SetOverrideTag(volumes + "Animated", "0");
                Assert.That(
                    LockedSourceReproduction.CheckConsistency(
                        source, properties, new UnityLockedMaterialValues(material)),
                    Is.Null,
                    "no-op guard: the tag \"0\" is not animated, so the first group holds");

                material.SetOverrideTag(volumes + "Animated", tag);
                Assert.That(
                    LockedSourceReproduction.CheckConsistency(
                        source, properties, new UnityLockedMaterialValues(material)),
                    Is.EqualTo(ConditionDetail),
                    "the vendor counts the tag " + tag + " as animated");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(material);
            }
        }

        // --- Falsifier 9: the 9.3 keyword-set list read for a 10.0 source (H12). ---
        // A removed ifdef block of a keyword set without a `_` entry
        // refuses when the material leaves the set empty (A6.1,
        // P10-LK-020). The 10.0.29 list (P10-AT-080) and the 9.3 list
        // hold the same five sets today, only in another order, and
        // the check reads membership only. So the case is a test seam:
        // it swaps one entry of the 10.0 list for a 10.0-only keyword
        // and restores it after. A wrong implementation that reads the
        // 9.3 list for every generation misses the 10.0-only entry and
        // accepts the pair.
        [Test, Parallelizable(ParallelScope.None)]
        public void ATenZeroSourceReadsTheTenZeroKeywordSetList()
        {
            const string tenZeroOnly = "_AMUSE_TEN_ZERO_ONLY_RIMSTYLE";
            // Reach through the read-only wrapper only for this falsifier.
            var reviewed = Poiyomi100KeywordSets.PlaceholderFreeKeywordSets
                .Single(set => set.Contains("_RIMSTYLE_POIYOMI"));
            var rim = (IList<string>)typeof(ReadOnlyCollection<string>)
                .GetProperty("Items", BindingFlags.Instance | BindingFlags.NonPublic)
                .GetValue(reviewed);
            var saved = rim[0];
            try
            {
                rim[0] = tenZeroOnly;
                Assert.That(
                    Poiyomi100AtlasTables.ReviewedMainColor
                        .PlaceholderFreeKeywordSets.Any(set => set.Contains(tenZeroOnly)),
                    Is.True,
                    "fixture precondition: the 10.0 table reads the swapped entry");
                Assert.That(
                    PoiyomiAtlasTables.ReviewedMainColor
                        .PlaceholderFreeKeywordSets.Any(set => set.Contains(tenZeroOnly)),
                    Is.False,
                    "fixture precondition: the 9.3 list never holds the entry");

                var properties = Array.Empty<LockedSourceProperty>();
                var source = TenZeroSource(
                    States(),
                    null,
                    new LockedBlockRecord(
                        LockedBlockKind.Ifdef, LockedBlockOutcome.Removed, tenZeroOnly, false, 10));
                var empty = new FakeValues().WithKeywords("_OTHER_ON");
                var held = new FakeValues().WithKeywords("_RIMSTYLE_UTS2");

                Assert.That(
                    LockedSourceReproduction.CheckConsistency(source, properties, held),
                    Is.Null,
                    "no-op guard: another keyword of the set is on");
                Assert.That(
                    LockedSourceReproduction.CheckConsistency(
                        NineThreeCopy(source), properties, empty),
                    Is.Null,
                    "no-op guard: a 9.3 source keeps the 9.3 list");
                Assert.That(
                    LockedSourceReproduction.CheckConsistency(source, properties, empty),
                    Is.EqualTo(KeywordSetEmptyDetail),
                    "a 10.0 source reads the 10.0 keyword-set list");
            }
            finally
            {
                rim[0] = saved;
            }
        }

        // --- Falsifier 3: an equality under || fixes the operand. ---
        // The outline block holds because the outline is off. A wrong
        // implementation that takes the equality as the fixed value
        // writes 1 into an unused operand the material holds at 0.
        [Test]
        public void AnEqualityUnderADisjunctionFixesNoValue()
        {
            var properties = new[]
            {
                Prop("_Outline", ShaderPropertyType.Float),
                Prop("_OutlineFeature", ShaderPropertyType.Float),
            };
            var source = TenZeroSource(
                States(
                    ("_Outline", LockedPropertyState.Unused),
                    ("_OutlineFeature", LockedPropertyState.Unused)),
                null,
                RemovedIfex(OutlineCondition, 10));
            var locked = new FakeValues()
                .WithFloat("_Outline", 0f)
                .WithFloat("_OutlineFeature", 0f);

            var conjunction = TenZeroSource(
                States(("_OutlineFeature", LockedPropertyState.Unused)),
                null,
                RemovedIfex("_OutlineFeature==1", 10));
            Assert.That(
                LockedSourceReproduction.Build(
                    conjunction,
                    new[] { Prop("_OutlineFeature", ShaderPropertyType.Float) },
                    new FakeValues().WithFloat("_OutlineFeature", 0f))
                    .Plan.FloatWrites["_OutlineFeature"],
                Is.EqualTo(1f),
                "no-op guard: an equality on a conjunction path still fixes the value");

            var result = LockedSourceReproduction.Build(source, properties, locked);

            Assert.That(result.Succeeded, Is.True, result.RefusalDetail);
            Assert.That(result.Plan.FloatWrites["_OutlineFeature"], Is.EqualTo(0f));
        }

        // --- Falsifier 4: a paren group read with the 9.3 forms. ---
        // The vendor parser reads a leaf wrapped in one paren group as
        // its inner text. The 9.3 forms answer Unsupported, so every
        // plan with such a removed block would refuse.
        [TestCase(0f, 0f, true)]
        [TestCase(2f, 3f, false)]
        [TestCase(2f, 1f, true)]
        public void AParenGroupReadsAsItsInnerCondition(
            float mode, float mask, bool holds)
        {
            const string grouped =
                "(_Mode<=1 && isNotAnimated(_Mode)) || (_Mask!=3 && isNotAnimated(_Mask))";
            var properties = new[]
            {
                Prop("_Mode", ShaderPropertyType.Float),
                Prop("_Mask", ShaderPropertyType.Float),
            };
            var source = TenZeroSource(
                States(("_Mode", LockedPropertyState.Live), ("_Mask", LockedPropertyState.Live)),
                null,
                RemovedIfex(grouped, 10));
            var values = new FakeValues().WithFloat("_Mode", mode).WithFloat("_Mask", mask);

            Assert.That(
                PoiyomiLockCondition.ComparisonOperands(grouped, PoiyomiShaderGeneration.V100),
                Is.EqualTo(new[] { "_Mode", "_Mask" }));
            Assert.That(
                LockedSourceReproduction.CheckConsistency(source, properties, values),
                Is.EqualTo(holds ? null : ConditionDetail));
            Assert.That(
                LockedSourceReproduction.CheckConsistency(
                    NineThreeCopy(source), properties, values),
                Is.EqualTo(ConditionUnsupportedDetail),
                "no-op guard: the 9.3 forms do not read the group");
        }

        // --- Falsifier 5: a historical lock era aligns a 10.0 source. ---
        // The review measured the Thry 2.74.4 lock only. A pair that the
        // bundled era aligns for 9.3 must not align for 10.0 under that
        // era, and the 10.0 run takes the installed era alone.
        [Test]
        public void AHistoricalLockEraNeverAlignsATenZeroSource()
        {
            var properties = new[] { Prop("_Lock", ShaderPropertyType.Float) };
            var original = OriginalText(Array.Empty<string>(), new[] { "            float _Kept;" });
            var generated = GeneratedText(Array.Empty<string>(), new[] { "            float _Kept;" });

            foreach (var era in new[] { PoiyomiLockEra.Bundled9364, PoiyomiLockEra.Thry274To2742 })
            {
                Assert.That(
                    PoiyomiLockedSourceAlignment.AlignForEra(
                        original, generated, properties, era, PoiyomiShaderGeneration.V93).Succeeded,
                    Is.True,
                    "no-op guard: the era aligns the pair for 9.3");
                var tenZero = PoiyomiLockedSourceAlignment.AlignForEra(
                    original, generated, properties, era, PoiyomiShaderGeneration.V100);
                Assert.That(tenZero.Succeeded, Is.False);
                Assert.That(tenZero.RefusalDetail, Is.EqualTo(GenerationEraDetail));
            }

            var aligned = PoiyomiLockedSourceAlignment.Align(
                original, generated, properties, PoiyomiShaderGeneration.V100);
            Assert.That(aligned.Succeeded, Is.True, aligned.RefusalDetail);
            Assert.That(aligned.Source.Era, Is.EqualTo(PoiyomiLockEra.Thry2743));
        }

        // --- Falsifier 6: the 10.0 pipeline include admitted for 9.3. ---
        [Test]
        public void ThePipelineIncludeAlignsOnlyForTenZero()
        {
            var properties = new[] { Prop("_Lock", ShaderPropertyType.Float) };
            var program = new[] { "            " + PipelineCoreInclude, "            float _Kept;" };
            var original = OriginalText(Array.Empty<string>(), program);
            var generated = GeneratedText(Array.Empty<string>(), program);

            var tenZero = PoiyomiLockedSourceAlignment.Align(
                original, generated, properties, PoiyomiShaderGeneration.V100);
            var nineThree = PoiyomiLockedSourceAlignment.Align(
                original, generated, properties, PoiyomiShaderGeneration.V93);

            Assert.That(tenZero.Succeeded, Is.True, tenZero.RefusalDetail);
            Assert.That(nineThree.Succeeded, Is.False);
            Assert.That(nineThree.RefusalDetail, Is.EqualTo(IncludeDetail));
        }

        // The lock review read every removed-block condition of both
        // installed 10.0 files (P10-LK-010 to 012). Each must read
        // under the 10.0 forms. The guard shows that the 9.3 forms
        // could not read them all.
        [Test]
        public void EveryConditionOfTheInstalledTenZeroSourceReads()
        {
            var conditions = InstalledConditions(InstalledSource.ReadVerified(false, out _))
                .Concat(InstalledConditions(InstalledSource.ReadVerified(true, out _)))
                .Distinct()
                .ToList();
            Assert.That(conditions.Count, Is.GreaterThan(100), "fixture precondition");

            var values = new EmptyValues();
            var unreadByNineThree = 0;
            foreach (var condition in conditions)
            {
                foreach (var mode in new[] { PoiyomiLockConditionMode.RemovalEvidence, PoiyomiLockConditionMode.Strict })
                {
                    Assert.That(
                        PoiyomiLockCondition.Evaluate(condition, values, mode, PoiyomiShaderGeneration.V100),
                        Is.Not.EqualTo(PoiyomiLockConditionOutcome.Unsupported),
                        condition);
                }

                if (PoiyomiLockCondition.Evaluate(
                        condition, values, PoiyomiLockConditionMode.Strict, PoiyomiShaderGeneration.V93)
                    == PoiyomiLockConditionOutcome.Unsupported)
                {
                    unreadByNineThree++;
                }
            }

            Assert.That(unreadByNineThree, Is.GreaterThan(0),
                "no-op guard: the 10.0 source holds forms the 9.3 rules cannot read");
        }

        // --- Falsifier 7: the 9.3 duplicate-line rule on a 10.0 display text. ---
        // Thry 2.74.4 keeps the plain line of _MainTex and adds the
        // renamed copy. A 10.0 display text holds commas inside the
        // quotes, so the 9.3 rule reads the wrong type, expects no plain
        // line, and refuses. The 10.0 rule reads the vendor pattern.
        [Test]
        public void ARenamedTextureWithACommaInItsDisplayTextAligns()
        {
            var properties = new[]
            {
                Prop("_Lock", ShaderPropertyType.Float),
                Prop("_MainTex", ShaderPropertyType.Texture),
            };
            const string plain =
                "        _MainTex (\"Texture--{reference_properties:[_MainTexPan, _MainTexUV]}\", 2D) = \"white\" { }";
            var renamedCopy = plain.Replace("_MainTex (", "_MainTex_Mat (");
            var original = OriginalText(
                new[] { plain },
                new[] { "            sampler2D _MainTex;", "            o.Albedo = tex2D(_MainTex, uv);" });
            var generated = GeneratedText(
                new[] { plain, renamedCopy },
                new[] { "            sampler2D _MainTex_Mat;", "            o.Albedo = tex2D(_MainTex_Mat, uv);" });

            var tenZero = PoiyomiLockedSourceAlignment.AlignForEra(
                original, generated, properties, PoiyomiLockEra.Thry2743, PoiyomiShaderGeneration.V100);
            var nineThree = PoiyomiLockedSourceAlignment.AlignForEra(
                original, generated, properties, PoiyomiLockEra.Thry2743, PoiyomiShaderGeneration.V93);

            Assert.That(tenZero.Succeeded, Is.True, tenZero.RefusalDetail);
            Assert.That(tenZero.Source.RenamedNames["_MainTex"], Is.EqualTo("_MainTex_Mat"));
            Assert.That(nineThree.Succeeded, Is.False,
                "no-op guard: the 9.3 rule misreads the display text");
        }

        // --- Falsifier 13: an outer BRDF removal proves the nested G2 disjunction. ---
        // The real fresh locks never reach these sites. Exercise every site as
        // a removal in its own right. Neither side alone is removal evidence.
        [TestCase(false)]
        [TestCase(true)]
        public void EveryLightVolumeDisjunctionRequiresAHoldingArmAfterRestore(bool twoPass)
        {
            const string volumes = "_LightingEnableLightVolumes";
            const string specular = "_LightingLightVolumesSpecular";
            var text = InstalledSource.ReadVerified(twoPass, out var path);
            var conditions = InstalledConditions(text)
                .Where(c => c.Contains(specular) && c.Contains("||")).ToArray();
            Assert.That(conditions.Length, Is.EqualTo(twoPass ? 20 : 10));
            var material = new Material(AssetDatabase.LoadAssetAtPath<Shader>(path));
            try
            {
                var fresh = material.GetFloat(specular);
                Assert.That(fresh, Is.Zero);
                var properties = new[]
                {
                    Prop(volumes, ShaderPropertyType.Float, 1f),
                    Prop(specular, ShaderPropertyType.Float, fresh),
                };
                var live = States((volumes, LockedPropertyState.Live), (specular, LockedPropertyState.Live));
                var unused = States((volumes, LockedPropertyState.Live), (specular, LockedPropertyState.Unused));
                foreach (var condition in conditions)
                {
                    Assert.That(condition, Does.Contain(volumes));
                    var removed = RemovedIfex(condition, 1);
                    var source = TenZeroSource(live, null, removed);
                    var strict = TenZeroSource(live, null, new LockedBlockRecord(
                        LockedBlockKind.Ifex, LockedBlockOutcome.Removed, condition, true, 1));
                    foreach (var (lv, spec, lvTag, specTag, holds) in new[]
                    {
                        (1f, 0f, "0", "0", true), (0f, 1f, "0", "0", true),
                        (1f, 1f, "0", "0", false), (1f, 0.5f, "0", "0", false),
                        (1f, 0f, "0", "1", false), (0f, 1f, "2", "0", false),
                        (0f, 0f, "true", "0", true), (0f, 0f, "0", "2", true),
                        (0f, 0f, "1", "true", false), (0f, 0f, "00", "2", false),
                    })
                    {
                        material.SetFloat(volumes, lv);
                        material.SetFloat(specular, spec);
                        material.SetOverrideTag(volumes + "Animated", lvTag);
                        material.SetOverrideTag(specular + "Animated", specTag);
                        var locked = new UnityLockedMaterialValues(material);
                        var result = LockedSourceReproduction.Build(source, properties, locked);
                        Assert.That(result.Succeeded, Is.True, result.RefusalDetail);
                        Assert.That(result.Plan.FloatWrites[volumes], Is.EqualTo(lv));
                        Assert.That(result.Plan.FloatWrites[specular], Is.EqualTo(spec));
                        var view = new LockedPlanView(locked, result.Plan);
                        var refusal = holds ? null : ConditionDetail;
                        Assert.That(LockedSourceReproduction.CheckConsistency(source, properties, view),
                            Is.EqualTo(refusal), "removal evidence");
                        Assert.That(LockedSourceReproduction.CheckConsistency(strict, properties, view),
                            Is.EqualTo(refusal), "strict check");
                    }

                    // The first arm holds, so the equality on the second arm
                    // does not fix it. An unused operand takes this patch's default.
                    var inactive = TenZeroSource(unused, null, removed);
                    var values = new FakeValues().WithFloat(volumes, 0f).WithFloat(specular, 1f - fresh);
                    var plan = LockedSourceReproduction.Build(inactive, properties, values);
                    Assert.That(plan.Succeeded, Is.True, plan.RefusalDetail);
                    Assert.That(plan.Plan.FloatWrites[specular], Is.EqualTo(fresh));
                    Assert.That(LockedSourceReproduction.CheckConsistency(inactive, properties,
                        values.Apply(plan.Plan)), Is.Null);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(material);
            }
        }

        // --- Falsifier 14: the stochastic set cannot lose its first guard. ---
        // Out-of-range mode 9 actually fails shader compilation on .32.
        // Exercise A6.1 separately with a removed guard in a compilable plan.
        [Test]
        public void ARemovedStochasticGuardRequiresAKeywordInTheRestoredSet()
        {
            var source = TenZeroSource(States(), null, new LockedBlockRecord(
                LockedBlockKind.Ifdef, LockedBlockOutcome.Removed, "_STOCHASTICMODE_DELIOT_HEITZ", false, 1));
            var properties = Array.Empty<LockedSourceProperty>();
            Assert.That(LockedSourceReproduction.CheckConsistency(source, properties,
                new FakeValues().WithKeywords("_STOCHASTICMODE_HEXTILE")), Is.Null);
            Assert.That(LockedSourceReproduction.CheckConsistency(source, properties,
                new FakeValues().WithKeywords("_RIMSTYLE_POIYOMI")), Is.EqualTo(KeywordSetEmptyDetail));
        }

        // --- Falsifier 12: only .29 can attest a 10.0 locked original. ---
        // 2026-12-19 Poiyomi 10.0.32 lock review, P10-LK-022 to 024.
        [Test]
        public void BothMeasuredReleasesAdmitLockedOriginals()
        {
            var tenZero = PoiyomiSourceAttestation.AdmittedSources()
                .Where(row => row.Generation == PoiyomiShaderGeneration.V100)
                .ToList();
            Assert.That(tenZero.Count, Is.EqualTo(4), "fixture precondition");
            foreach (var row in tenZero)
            {
                Assert.That(
                    LockedMaterialIdentity.AttestsLockedOriginal(row.ShaderName, EvidenceOf(row)),
                    Is.True,
                    row.ShaderName + " " + row.NormalizedSourceHash);
                Assert.That(
                    PoiyomiSourceAttestation.LockedSourceGeneration(
                        row.ShaderName, row.AssetGuid, row.NormalizedSourceHash),
                    Is.EqualTo(PoiyomiShaderGeneration.V100),
                    "a 10.0 original always takes the 10.0 rules");
            }
        }

        private static PoiyomiSourceEvidence EvidenceOf(PoiyomiAdmittedSource row)
        {
            return new PoiyomiSourceEvidence(
                row.ShaderName,
                isLocked: false,
                hasReadableSource: true,
                row.AssetGuid,
                row.NormalizedSourceHash,
                hasRequiredSchema: true);
        }

        private static string FirstTenZeroOnlyCondition(string marker)
        {
            var path = AssetDatabase.GUIDToAssetPath(PoiyomiSourceAttestation.CanonicalShaderGuid);
            Assert.That(path, Is.Not.Empty, "fixture precondition: the 9.3 shader resolves");
            var nineThree = new HashSet<string>(
                InstalledConditions(File.ReadAllText(path, Encoding.UTF8)));
            var condition = InstalledConditions(InstalledSource.ReadVerified(false, out _))
                .FirstOrDefault(text => text.Contains(marker) && !nineThree.Contains(text));
            Assert.That(condition, Is.Not.Null, "fixture precondition: a 10.0-only condition exists");
            return condition;
        }

        private static IEnumerable<string> InstalledConditions(string text)
        {
            foreach (var line in text.Split('\n'))
            {
                var trimmed = line.Trim();
                if (trimmed.StartsWith("//ifex ", StringComparison.Ordinal))
                {
                    yield return trimmed.Substring(6).TrimStart();
                }
            }
        }

        private sealed class EmptyValues : IPoiyomiLockConditionValues
        {
            public int RenderQueue => 2000;

            public bool IsTexture(string propertyName)
            {
                return false;
            }

            public bool TryGetNumber(string propertyName, out float value)
            {
                value = 0f;
                return false;
            }

            public bool HasThryAnimatedTag(string propertyName)
            {
                return false;
            }
        }

        private static string OriginalText(
            IEnumerable<string> propertyLines, IEnumerable<string> programLines)
        {
            return PairText(
                "Shader \"Custom/TenZero\"",
                "        [ThryShaderOptimizerLockButton] _Lock (\"Lock\", Float) = 0",
                propertyLines,
                null,
                programLines);
        }

        // The Thry 2.74.4 lock output of the pair: the locked name, the
        // lock button default 1, and the optimizer define after the
        // program start. Comment lines are gone.
        private static string GeneratedText(
            IEnumerable<string> propertyLines, IEnumerable<string> programLines)
        {
            return PairText(
                "Shader \"Hidden/Locked/Custom/TenZero/k1\"",
                "        [ThryShaderOptimizerLockButton] _Lock (\"Lock\", Float) = 1",
                propertyLines,
                " #define OPTIMIZER_ENABLED ",
                programLines);
        }

        private static string PairText(
            string shaderLine,
            string lockLine,
            IEnumerable<string> propertyLines,
            string defineLine,
            IEnumerable<string> programLines)
        {
            var lines = new List<string> { shaderLine, "{", "    Properties", "    {", lockLine };
            lines.AddRange(propertyLines);
            lines.AddRange(new[]
            {
                "    }",
                "    SubShader",
                "    {",
                "        Tags { \"RenderType\" = \"Opaque\" }",
                "        Pass",
                "        {",
                "            CGPROGRAM",
            });
            if (defineLine != null)
            {
                lines.Add(defineLine);
            }

            lines.Add("            #pragma vertex vert");
            lines.AddRange(programLines);
            lines.AddRange(new[] { "            ENDCG", "        }", "    }", "}" });
            return string.Join("\n", lines);
        }

        private static LockedSourceProperty Prop(
            string name, ShaderPropertyType type, float defaultFloat = 0f)
        {
            return new LockedSourceProperty(name, type, false, false, defaultFloat);
        }

        private static IReadOnlyDictionary<string, LockedPropertyState> States(
            params (string Name, LockedPropertyState State)[] entries)
        {
            return entries.ToDictionary(entry => entry.Name, entry => entry.State);
        }

        private static LockedBlockRecord RemovedIfex(string condition, int line)
        {
            return new LockedBlockRecord(
                LockedBlockKind.Ifex, LockedBlockOutcome.Removed, condition, false, line);
        }

        private static AlignedLockedSource TenZeroSource(
            IReadOnlyDictionary<string, LockedPropertyState> states,
            IReadOnlyDictionary<string, string> renamed,
            params LockedBlockRecord[] blocks)
        {
            return new AlignedLockedSource(
                PoiyomiLockEra.Thry2743,
                PoiyomiShaderGeneration.V100,
                renamed == null ? null : "_Mat",
                states,
                renamed ?? new Dictionary<string, string>(),
                new Dictionary<string, string>(),
                new Dictionary<string, int>(),
                new Dictionary<string, string>(),
                new IReadOnlyList<string>[] { new[] { "OPTIMIZER_ENABLED" } },
                blocks,
                "");
        }

        private static AlignedLockedSource NineThreeCopy(AlignedLockedSource source)
        {
            return new AlignedLockedSource(
                source.Era,
                PoiyomiShaderGeneration.V93,
                source.Suffix,
                source.States,
                source.RenamedNames,
                source.BakedLiterals,
                source.EnumValues,
                source.BracketReads,
                source.DefineRuns,
                source.Blocks,
                source.SurvivingText);
        }
    }
}
