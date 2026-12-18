using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Analysis;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Semantics;
using Alrauna.Amuse.Editor.Semantics.LilToon;
using Alrauna.Amuse.Tests.Editor.Build;
using Alrauna.Amuse.Tests.Editor.Shared;
using nadena.dev.ndmf;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Semantics.LilToon
{
    /// <summary>
    /// The lilToon 2.4.1 merge shader generator against the installed
    /// lilToon package. Every render compares a generated material with
    /// the real installed row material that holds the values the ID
    /// should read, through <see cref="AtlasEndToEndTests.RenderQuad"/>
    /// with <c>LargestChannelDifference &lt;= 1</c>. Each fixture gives
    /// each ID values that render far more than 1 apart. Spec section
    /// 6.5.
    /// </summary>
    public sealed class LilToonMergeShaderGeneratorTests
    {
        private const string TempFolder =
            "Assets/AmuseTests_MergeShaderGenerator";

        private static readonly Color Red = new Color(0.8f, 0.1f, 0.1f, 1f);
        private static readonly Color Green = new Color(0.1f, 0.7f, 0.2f, 1f);

        /// <summary>The admitted rows with the GUID of each row shader.</summary>
        private static readonly (string Row, string Guid)[] AdmittedRowGuids =
        {
            (LilToonSourceAttestation.SupportedShaderName,
                LilToonSourceAttestation.SupportedShaderGuid),
            (LilToonSourceAttestation.CutoutShaderName,
                LilToonSourceAttestation.CutoutShaderGuid),
            (LilToonSourceAttestation.TransparentShaderName,
                LilToonSourceAttestation.TransparentShaderGuid),
            (LilToonSourceAttestation.OutlineShaderName,
                LilToonSourceAttestation.OutlineShaderGuid),
            (LilToonSourceAttestation.OutlineCutoutShaderName,
                LilToonSourceAttestation.OutlineCutoutShaderGuid),
            (LilToonSourceAttestation.OutlineTransparentShaderName,
                LilToonSourceAttestation.OutlineTransparentShaderGuid),
            (LilToonSourceAttestation.OnePassTransparentShaderName,
                LilToonSourceAttestation.OnePassTransparentShaderGuid),
            (LilToonSourceAttestation.TwoPassTransparentShaderName,
                LilToonSourceAttestation.TwoPassTransparentShaderGuid),
            (LilToonSourceAttestation.OnePassTransparentOutlineShaderName,
                LilToonSourceAttestation.OnePassTransparentOutlineShaderGuid),
            (LilToonSourceAttestation.TwoPassTransparentOutlineShaderName,
                LilToonSourceAttestation.TwoPassTransparentOutlineShaderGuid),
        };

        private static IEnumerable<string> AdmittedRows =>
            AdmittedRowGuids.Select(row => row.Row);

        private readonly TestTransientScope _scope =
            new TestTransientScope(TempFolder);

        private BuildContext _context;

        [SetUp]
        public void SetUp()
        {
            _scope.EnsureTempFolder();
        }

        [TearDown]
        public void TearDown()
        {
            _context = null;
            _scope.TearDown();
        }

        // --- determinism and compilation ---------------------------------

        /// <summary>
        /// Catches: a generator whose output depends on something other
        /// than its inputs, such as dictionary order or a time stamp,
        /// which would give one shader per build instead of one per row
        /// and layout.
        /// </summary>
        [Test]
        public void GeneratingTwiceFromTheSameInputsGivesIdenticalBytes()
        {
            var first = LilToonMergeShaderGenerator.Generate(
                LilToonSourceAttestation.SupportedShaderName, TwoIdLayout());
            var second = LilToonMergeShaderGenerator.Generate(
                LilToonSourceAttestation.SupportedShaderName, TwoIdLayout());

            Assert.That(second.Digest, Is.EqualTo(first.Digest));
            Assert.That(second.ShaderText, Is.EqualTo(first.ShaderText));
            Assert.That(second.Includes, Is.EqualTo(first.Includes));
            Assert.That(
                first.ShaderName,
                Is.EqualTo("Hidden/AMUSE/Merged/" + first.Digest + "/Toon"));
            StringAssert.StartsWith(
                "Shader \"" + first.ShaderName + "\"", first.ShaderText);
        }

        /// <summary>
        /// Catches: a digest that ignores the layout, so two groups with
        /// different table columns would share one shader.
        /// </summary>
        [Test]
        public void ADifferentLayoutGivesADifferentDigest()
        {
            var twoEntries = LilToonMergeShaderGenerator.Generate(
                LilToonSourceAttestation.SupportedShaderName, TwoIdLayout());
            var oneEntry = LilToonMergeShaderGenerator.Generate(
                LilToonSourceAttestation.SupportedShaderName,
                Layout(2, ColorEntry()));

            Assert.That(oneEntry.Digest, Is.Not.EqualTo(twoEntries.Digest));
        }

        /// <summary>
        /// --- Falsifier 6: a generated name that drops the words of
        /// the source name, such as <c>Hidden/AMUSE/Merged/</c> and a
        /// digest alone. lilToon shaders carry no <c>VRCFallback</c>
        /// tag, so VRChat derives the fallback of an untagged material
        /// from these words. A cutout or transparent slot would fall
        /// back opaque. ---
        /// </summary>
        [TestCaseSource(nameof(AdmittedRowCases))]
        public void TheGeneratedNameHoldsTheFallbackWordsOfTheSourceName(
            string row)
        {
            var generated = LilToonMergeShaderGenerator.Generate(
                row, TwoIdLayout());

            Assert.That(
                FallbackWordsIn(generated.ShaderName),
                Is.EqualTo(FallbackWordsIn(row)),
                "the fallback words of " + generated.ShaderName);
            Assert.That(
                generated.ShaderName, Does.Not.Contain("lilToon"),
                "lilToon's own build step scans shaders with this word");
            StringAssert.StartsWith(
                "Shader \"" + generated.ShaderName + "\"",
                generated.ShaderText);
        }

        /// <summary>
        /// The fallback words of <paramref name="shaderName"/>, without
        /// case, in the pinned list order.
        /// </summary>
        private static string[] FallbackWordsIn(string shaderName)
        {
            return MergeShaderSource.FallbackNameWords
                .Where(word => shaderName.IndexOf(
                    word, StringComparison.OrdinalIgnoreCase) >= 0)
                .ToArray();
        }

        /// <summary>
        /// Catches: a generator that breaks the HLSL of any admitted row
        /// or any of its passes, for example an include path that only
        /// resolves inside lilToon's own folder.
        /// </summary>
        [Test]
        public void EachAdmittedRowCompilesWithoutErrorsForALayoutOfTwoIds()
        {
            foreach (var row in AdmittedRows)
            {
                var shader = Persist(row, TwoIdLayout());

                Assert.That(
                    CompileErrors(shader), Is.Empty,
                    "compile errors of the generated shader for " + row);
            }
        }

        /// <summary>
        /// Catches: a generator that keeps lilToon's <c>UsePass</c>
        /// lines, or reads the features from lilToon's pass file at
        /// compile time. lilToon's build step rewrites that file during
        /// an avatar upload from the materials it scans, and it never
        /// scans an AMUSE shader, so a feature could vanish.
        /// </summary>
        [TestCaseSource(nameof(AdmittedRowCases))]
        public void EveryFeatureOfTheAttestedSettingIsDefinedInTheGeneratedShader(
            string row)
        {
            var sources = LilToonMergeShaderGenerator.ReadAttestedSources(row);
            var features =
                LilToonSourceAttestation.ScanCompiledFeatures(sources.PassText);
            Assert.That(features, Is.Not.Empty,
                "fixture precondition: the attested pass text has features");

            var generated = LilToonMergeShaderGenerator.Generate(
                row, TwoIdLayout());

            Assert.That(
                generated.ShaderText,
                Does.Not.Match("(?m)^\\s*UsePass\\s"),
                "a UsePass line of " + row);
            foreach (var feature in features)
            {
                StringAssert.Contains(
                    "#define " + feature + "\n", generated.ShaderText,
                    feature + " in the generated shader of " + row);
            }
        }

        // --- table reads --------------------------------------------------

        /// <summary>
        /// --- Falsifier 1: a generator that reads the table at a fixed
        /// index. Two IDs with red and green render red and green. ---
        /// </summary>
        [Test]
        public void AQuadWithIdOneRendersTheSecondTableEntry()
        {
            var row = LilToonSourceAttestation.SupportedShaderName;
            var layout = TwoIdLayout();
            var shader = Persist(row, layout);
            var red = NewSource(row, Red);
            var green = NewSource(row, Green);
            var expectedRed = RenderWith(red, 0f);
            var expectedGreen = RenderWith(green, 0f);
            Assert.That(
                AtlasEndToEndTests.LargestChannelDifference(
                    expectedRed, expectedGreen),
                Is.GreaterThan(20),
                "fixture precondition: the two IDs render far apart");

            var generated = NewGenerated(shader, red, layout, red, green);

            Assert.That(
                AtlasEndToEndTests.LargestChannelDifference(
                    expectedGreen, RenderWith(generated, 1f)),
                Is.LessThanOrEqualTo(1),
                "ID 1 renders the second table entry");
            Assert.That(
                AtlasEndToEndTests.LargestChannelDifference(
                    expectedRed, RenderWith(generated, 0f)),
                Is.LessThanOrEqualTo(1),
                "ID 0 renders the first table entry");
        }

        /// <summary>
        /// --- Falsifier 3: an ID that only the fragment stage sets. The
        /// vertex stage reads the table too, so an ID 1 quad whose
        /// entry says invisible is not drawn. ---
        /// </summary>
        [Test]
        public void TheVertexStageReadsTheTableEntryOfTheId()
        {
            var row = LilToonSourceAttestation.SupportedShaderName;
            var layout = TwoIdLayout();
            var shader = Persist(row, layout);
            var visible = NewSource(row, Red);
            var invisible = NewSource(row, Red);
            invisible.SetFloat("_Invisible", 1f);
            var expectedInvisible = RenderWith(invisible, 0f);
            Assert.That(
                AtlasEndToEndTests.LargestChannelDifference(
                    RenderWith(visible, 0f), expectedInvisible),
                Is.GreaterThan(20),
                "fixture precondition: the invisible ID renders far apart");

            var generated = NewGenerated(
                shader, visible, layout, visible, invisible);

            Assert.That(
                AtlasEndToEndTests.LargestChannelDifference(
                    expectedInvisible, RenderWith(generated, 1f)),
                Is.LessThanOrEqualTo(1));
        }

        /// <summary>
        /// --- Falsifier 2: table values stored where Unity does not
        /// serialize them. The generated material renders the same
        /// after it and its table texture are saved to an asset and
        /// loaded again. ---
        /// </summary>
        [Test]
        public void TheGeneratedMaterialRendersTheSameAfterASaveAndAReload()
        {
            var row = LilToonSourceAttestation.SupportedShaderName;
            var layout = TwoIdLayout();
            var shader = Persist(row, layout);
            var red = NewSource(row, Red);
            var green = NewSource(row, Green);
            var generated = NewGenerated(shader, red, layout, red, green);
            var before = RenderWith(generated, 1f);
            Assert.That(
                AtlasEndToEndTests.LargestChannelDifference(
                    before, RenderWith(red, 0f)),
                Is.GreaterThan(20),
                "fixture precondition: ID 1 renders far from ID 0");

            // The saved pair is a new table and a copy of the material, so
            // the folder deletion owns them and the scope never destroys
            // an asset.
            var table = TableOf(shader, layout, red, green);
            var saved = new Material(generated);
            saved.SetTexture("_AmuseMergeTable", table);
            // The positive control: a value Unity does not serialize.
            saved.SetVectorArray(
                "_AmuseUnserializedProbe", new[] { Vector4.one });
            Assert.That(
                saved.GetVectorArray("_AmuseUnserializedProbe"), Is.Not.Null,
                "fixture precondition: the control holds before the save");
            var tablePath = TempFolder + "/MergeTable.asset";
            var materialPath = TempFolder + "/MergedMaterial.mat";
            AssetDatabase.CreateAsset(table, tablePath);
            AssetDatabase.CreateAsset(saved, materialPath);
            AssetDatabase.SaveAssets();
            Resources.UnloadAsset(saved);
            Resources.UnloadAsset(table);

            var reloaded = AssetDatabase.LoadAssetAtPath<Material>(materialPath);

            Assert.That(
                reloaded.GetVectorArray("_AmuseUnserializedProbe"), Is.Null,
                "fixture precondition: the reload came from disk");
            Assert.That(
                reloaded.GetTexture("_AmuseMergeTable"),
                Is.EqualTo(AssetDatabase.LoadAssetAtPath<Texture2D>(tablePath)));
            Assert.That(
                AtlasEndToEndTests.LargestChannelDifference(
                    before, RenderWith(reloaded, 1f)),
                Is.LessThanOrEqualTo(1));
        }

        /// <summary>
        /// Catches: a pass, a row or a value kind the generator breaks:
        /// a column off by one, a missing gamma conversion, a vertex
        /// stage read before the ID is set, or a pass of the row that
        /// still reads lilToon's own declarations. The generated
        /// material's plain values are decoys that render far from the
        /// source, so only the table can give the source's render.
        /// </summary>
        [TestCaseSource(nameof(AdmittedRowCases))]
        public void ASingleIdMaterialRendersLikeItsSourceOnEveryAdmittedRow(
            string row)
        {
            var layout = Layout(1, RichEntries());
            var shader = Persist(row, layout);
            var source = NewSource(row, Red);
            var expected = RenderWith(source, 0f);
            var decoy = NewSource(row, Green);
            decoy.SetFloat("_Invisible", 1f);
            Assert.That(
                AtlasEndToEndTests.LargestChannelDifference(
                    expected, RenderWith(decoy, 0f)),
                Is.GreaterThan(20),
                "fixture precondition: the decoy values render far apart");

            var generated = NewGenerated(shader, source, layout, source);
            generated.SetColor("_Color", Green);
            generated.SetFloat("_Invisible", 1f);

            Assert.That(
                AtlasEndToEndTests.LargestChannelDifference(
                    expected, RenderWith(generated, 0f)),
                Is.LessThanOrEqualTo(1));
        }

        /// <summary>
        /// Catches: a texture array sampled at a fixed layer, or with a
        /// sampler other than the one lilToon names at the site.
        /// </summary>
        [Test]
        public void ATextureArrayLayerFollowsTheId()
        {
            var row = LilToonSourceAttestation.SupportedShaderName;
            var layout = new MergeTableLayout(
                2,
                new[] { ColorEntry() },
                new[] { "_MainTex" },
                Array.Empty<string>(),
                Array.Empty<string>());
            var shader = Persist(row, layout);
            var redTexture = NewTexture(Red);
            var greenTexture = NewTexture(Green);
            var first = NewSource(row, Color.white);
            first.SetTexture("_MainTex", redTexture);
            var second = NewSource(row, Color.white);
            second.SetTexture("_MainTex", greenTexture);
            var expectedSecond = RenderWith(second, 0f);
            Assert.That(
                AtlasEndToEndTests.LargestChannelDifference(
                    RenderWith(first, 0f), expectedSecond),
                Is.GreaterThan(20),
                "fixture precondition: the two layers render far apart");

            var generated = NewGenerated(shader, first, layout, first, second);
            var array = _scope.Track(new Texture2DArray(
                4, 4, 2, TextureFormat.RGBA32, false, false)
            {
                filterMode = redTexture.filterMode,
                wrapMode = redTexture.wrapMode,
            });
            array.SetPixels32(redTexture.GetPixels32(), 0);
            array.SetPixels32(greenTexture.GetPixels32(), 1);
            array.Apply(false, false);
            generated.SetTexture("_MainTex", array);

            Assert.That(
                AtlasEndToEndTests.LargestChannelDifference(
                    expectedSecond, RenderWith(generated, 1f)),
                Is.LessThanOrEqualTo(1));
        }

        /// <summary>
        /// Catches: a generator that turns a texture into an array even
        /// where lilToon passes it to a function that takes a plain 2D
        /// texture, which fails to compile or reads the wrong texture.
        /// </summary>
        [Test]
        public void ATextureLilToonPassesToAFunctionCannotBecomeAnArray()
        {
            Assert.That(
                LilToonMergeShaderGenerator.SupportsArrayTexture(
                    LilToonSourceAttestation.SupportedShaderName,
                    "_Main2ndTex"),
                Is.False);
            Assert.That(
                LilToonMergeShaderGenerator.SupportsArrayTexture(
                    LilToonSourceAttestation.SupportedShaderName,
                    "_MainTex"),
                Is.True);
            Assert.Throws<ArgumentException>(() =>
                LilToonMergeShaderGenerator.Generate(
                    LilToonSourceAttestation.SupportedShaderName,
                    new MergeTableLayout(
                        2,
                        new[] { ColorEntry() },
                        new[] { "_Main2ndTex" },
                        Array.Empty<string>(),
                        Array.Empty<string>())));
        }

        /// <summary>
        /// Catches: a generator that silently leaves a table property as
        /// a plain uniform when lilToon declares it outside the attested
        /// input base, so every ID would read one value.
        /// </summary>
        [Test]
        public void ATablePropertyTheInputBaseDoesNotDeclareIsRefused()
        {
            Assert.Throws<ArgumentException>(() =>
                LilToonMergeShaderGenerator.Generate(
                    LilToonSourceAttestation.SupportedShaderName,
                    Layout(2, new MergeTableEntry(
                        "_lilToonVersion", MergeValueKind.Float))));
        }

        // --- anchors and attestation -------------------------------------

        /// <summary>
        /// Catches: a transform that skips a text it cannot place and
        /// still emits a shader, which would compile without the ID path
        /// or without the table and render every ID alike.
        /// </summary>
        [TestCase("row", "Properties")]
        [TestCase("row", "SubShader")]
        [TestCase("pass", "#include \"Includes/lil_pipeline_brp.hlsl\"")]
        [TestCase("pass", "#include \"Includes/lil_common.hlsl\"")]
        [TestCase("pass", "HLSLINCLUDE")]
        [TestCase("lil_common_input_base.hlsl", "#define LIL_INPUT_BASE_INCLUDED")]
        [TestCase("lil_common_appdata.hlsl", "float2 uv0          : TEXCOORD0;")]
        [TestCase("lil_common_vert.hlsl", "LIL_V2F_TYPE vert(appdata input)")]
        [TestCase("lil_pass_shadowcaster.hlsl", "float4 frag(v2f input LIL_VFACE(facing)) : SV_Target")]
        [TestCase("lil_pass_forward.hlsl", "#include \"lil_pass_forward_normal.hlsl\"")]
        public void AMissingAnchorThrowsInsteadOfEmittingAPartialShader(
            string text,
            string anchor)
        {
            var sources = LilToonMergeShaderGenerator.ReadAttestedSources(
                LilToonSourceAttestation.SupportedShaderName);
            var broken = WithoutAnchor(sources, text, anchor);

            Assert.Throws<InvalidOperationException>(() =>
                LilToonMergeShaderGenerator.Transform(broken, TwoIdLayout()));
        }

        /// <summary>
        /// Catches: a generator that transforms whatever bytes it reads,
        /// so an edited lilToon include would ship inside a merged
        /// shader.
        /// </summary>
        [TestCase("pass")]
        [TestCase("row")]
        [TestCase("lil_common_frag.hlsl")]
        public void AnEditedSourceTextIsRefusedByTheAttestation(string text)
        {
            var sources = LilToonMergeShaderGenerator.ReadAttestedSources(
                LilToonSourceAttestation.SupportedShaderName);
            var edited = WithText(
                sources, text, TextOf(sources, text) + "\n// edited\n");

            Assert.Throws<InvalidOperationException>(() =>
                LilToonMergeShaderGenerator.Attest(edited));
        }

        // --- per-ID animated uniforms ---------------------------------------

        /// <summary>
        /// Catches: per-ID uniforms that break the HLSL of a row or a
        /// pass, for example a uniform declared where only a static may
        /// stand, or a Properties line whose type the row declares in
        /// another form, such as a range.
        /// </summary>
        [Test]
        public void EachAdmittedRowCompilesWithPerIdUniforms()
        {
            foreach (var row in AdmittedRows)
            {
                var shader = Persist(row, PerIdLayout(3));

                Assert.That(
                    CompileErrors(shader), Is.Empty,
                    "compile errors of the generated shader for " + row);
                Assert.That(
                    shader.FindPropertyIndex("_Cutoff_AmuseId2"), Is.GreaterThanOrEqualTo(0),
                    "every per-ID uniform is a property of " + row);
            }
        }

        /// <summary>
        /// --- Falsifier 4: per-ID uniforms read at a fixed ID, or the
        /// plain uniform read instead. ID 0 and ID 1 hold red and green
        /// per-ID colors, and the plain color is a blue decoy. ---
        /// </summary>
        [Test]
        public void EachIdRendersItsOwnPerIdUniform()
        {
            var row = LilToonSourceAttestation.SupportedShaderName;
            var layout = PerIdLayout(2);
            var shader = Persist(row, layout);
            var red = NewSource(row, Red);
            var green = NewSource(row, Green);
            var expectedRed = RenderWith(red, 0f);
            var expectedGreen = RenderWith(green, 0f);
            Assert.That(
                AtlasEndToEndTests.LargestChannelDifference(
                    expectedRed, expectedGreen),
                Is.GreaterThan(20),
                "fixture precondition: the two IDs render far apart");

            var generated = NewPerIdGenerated(shader, layout, red, green);

            Assert.That(
                AtlasEndToEndTests.LargestChannelDifference(
                    expectedGreen, RenderWith(generated, 1f)),
                Is.LessThanOrEqualTo(1),
                "ID 1 renders its own per-ID color");
            Assert.That(
                AtlasEndToEndTests.LargestChannelDifference(
                    expectedRed, RenderWith(generated, 0f)),
                Is.LessThanOrEqualTo(1),
                "ID 0 renders its own per-ID color");
        }

        /// <summary>
        /// --- Falsifier 5: per-ID values held where Unity does not
        /// serialize them, such as uniforms that the Properties block
        /// does not declare. The material renders the same after a save
        /// and a reload. ---
        /// </summary>
        [Test]
        public void PerIdUniformsRenderTheSameAfterASaveAndAReload()
        {
            var row = LilToonSourceAttestation.SupportedShaderName;
            var layout = PerIdLayout(2);
            var shader = Persist(row, layout);
            var red = NewSource(row, Red);
            var green = NewSource(row, Green);
            var generated = NewPerIdGenerated(shader, layout, red, green);
            var before = RenderWith(generated, 1f);
            Assert.That(
                AtlasEndToEndTests.LargestChannelDifference(
                    before, RenderWith(red, 0f)),
                Is.GreaterThan(20),
                "fixture precondition: ID 1 renders far from ID 0");

            // The saved copy belongs to the folder, so the scope never
            // destroys an asset.
            var saved = new Material(generated);
            var materialPath = TempFolder + "/PerIdMaterial.mat";
            AssetDatabase.CreateAsset(saved, materialPath);
            AssetDatabase.SaveAssets();
            Resources.UnloadAsset(saved);

            var reloaded = AssetDatabase.LoadAssetAtPath<Material>(materialPath);

            Assert.That(
                AtlasEndToEndTests.LargestChannelDifference(
                    before, RenderWith(reloaded, 1f)),
                Is.LessThanOrEqualTo(1));
        }

        /// <summary>
        /// Catches: a generator that emits a Properties line for a
        /// per-ID property that the row does not declare as a number.
        /// </summary>
        [Test]
        public void APerIdPropertyTheRowDoesNotDeclareAsANumberIsRefused()
        {
            Assert.Throws<ArgumentException>(() =>
                LilToonMergeShaderGenerator.Generate(
                    LilToonSourceAttestation.SupportedShaderName,
                    new MergeTableLayout(
                        2,
                        Array.Empty<MergeTableEntry>(),
                        Array.Empty<string>(),
                        new[] { "_MainTex" },
                        Array.Empty<string>())));
        }

        // --- fixtures -----------------------------------------------------

        private static IEnumerable<string> AdmittedRowCases() => AdmittedRows;

        private static MergeTableEntry ColorEntry()
        {
            return new MergeTableEntry("_Color", MergeValueKind.Vector);
        }

        private static MergeTableEntry[] RichEntries()
        {
            return new[]
            {
                ColorEntry(),
                new MergeTableEntry("_AsUnlit", MergeValueKind.Float),
                new MergeTableEntry("_Cutoff", MergeValueKind.Float),
                new MergeTableEntry("_Invisible", MergeValueKind.Float),
            };
        }

        private static MergeTableLayout TwoIdLayout()
        {
            return Layout(2, RichEntries());
        }

        /// <summary>
        /// The color and the cutoff as per-ID uniforms, a vector and a
        /// range, beside two table entries.
        /// </summary>
        private static MergeTableLayout PerIdLayout(int idCount)
        {
            return new MergeTableLayout(
                idCount,
                new[]
                {
                    new MergeTableEntry("_AsUnlit", MergeValueKind.Float),
                    new MergeTableEntry("_Invisible", MergeValueKind.Float),
                },
                Array.Empty<string>(),
                new[] { "_Color", "_Cutoff" },
                Array.Empty<string>());
        }

        /// <summary>
        /// The generated material of a per-ID layout: a copy of the
        /// first source with a blue decoy as its plain color, its table,
        /// and each ID's color and cutoff in the per-ID uniforms, set
        /// the way the merge write sets them.
        /// </summary>
        private Material NewPerIdGenerated(
            Shader shader,
            MergeTableLayout layout,
            params Material[] idSources)
        {
            var material = _scope.Track(new Material(idSources[0]) { shader = shader });
            material.renderQueue = idSources[0].renderQueue;
            material.SetColor("_Color", Color.blue);
            material.SetTexture(
                "_AmuseMergeTable",
                _scope.Track(TableOf(shader, layout, idSources)));
            MergeWrite.SetPerIdUniforms(
                material,
                layout,
                idSources
                    .Select(source => (IReadOnlyDictionary<string, MergeValue>)
                        layout.PerIdAnimated.ToDictionary(
                            property => property,
                            property => property == "_Color"
                                ? MergeValue.Vector(source.GetVector(property))
                                : MergeValue.Float(source.GetFloat(property))))
                    .ToList());
            return material;
        }

        private static MergeTableLayout Layout(
            int idCount,
            params MergeTableEntry[] entries)
        {
            return new MergeTableLayout(
                idCount,
                entries,
                Array.Empty<string>(),
                Array.Empty<string>(),
                Array.Empty<string>());
        }

        private Shader Persist(string row, MergeTableLayout layout)
        {
            if (_context == null)
            {
                var root = _scope.Track(new GameObject("AMUSE merge shader"));
                _context = new BuildContext(root, TempFolder);
            }

            return MergeShaderStore.Persist(
                _context, LilToonMergeShaderGenerator.Generate(row, layout));
        }

        private static IEnumerable<string> CompileErrors(Shader shader)
        {
            return ShaderUtil.GetShaderMessages(shader)
                .Where(message =>
                    message.severity == UnityEditor.Rendering
                        .ShaderCompilerMessageSeverity.Error)
                .Select(message => message.message);
        }

        /// <summary>
        /// A real installed row material, unlit so the table plumbing
        /// alone decides the color, with a white main texture tiled
        /// through the vertex stage.
        /// </summary>
        private Material NewSource(string row, Color color)
        {
            var guid = AdmittedRowGuids.Single(pair => pair.Row == row).Guid;
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(
                AssetDatabase.GUIDToAssetPath(guid));
            Assert.That(
                shader, Is.Not.Null,
                "fixture precondition: the installed row shader must load" +
                " by its pinned GUID");
            var material = _scope.Track(new Material(shader));
            material.SetColor("_Color", color);
            material.SetFloat("_AsUnlit", 1f);
            material.SetFloat("_Cutoff", 0.25f);
            material.SetFloat("_Invisible", 0f);
            material.SetTexture("_MainTex", NewTexture(Color.white));
            material.SetTextureScale("_MainTex", new Vector2(2f, 2f));
            return material;
        }

        private Texture2D NewTexture(Color color)
        {
            var texture = _scope.Track(new Texture2D(
                4, 4, TextureFormat.RGBA32, false, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = UnityEngine.TextureWrapMode.Repeat,
            });
            var pixels = new Color32[16];
            for (var index = 0; index < pixels.Length; index++)
            {
                // A checker in alpha keeps the cutout rows honest.
                pixels[index] = index % 2 == 0
                    ? (Color32)color
                    : (Color32)new Color(color.r, color.g, color.b, 0.5f);
            }

            texture.SetPixels32(pixels);
            texture.Apply(false, false);
            return texture;
        }

        /// <summary>
        /// The generated material: every property of the template, then
        /// the table built from each ID's source material. The material
        /// starts as a copy of the template with its array textures
        /// cleared, then takes the generated shader. A 2D texture copied
        /// into an array property makes every later array assignment
        /// log a dimension error (measured on 6000.0.67f1), and so does
        /// <c>CopyPropertiesFromMaterial</c> of a cleared template.
        /// </summary>
        private Material NewGenerated(
            Shader shader,
            Material template,
            MergeTableLayout layout,
            params Material[] idSources)
        {
            var cleared = _scope.Track(new Material(template));
            foreach (var property in layout.ArrayTextures)
            {
                cleared.SetTexture(property, null);
            }

            var material = _scope.Track(new Material(cleared) { shader = shader });
            material.renderQueue = template.renderQueue;
            material.SetTexture(
                "_AmuseMergeTable",
                _scope.Track(TableOf(shader, layout, idSources)));
            return material;
        }

        /// <summary>The table of the layout for each ID's source material.</summary>
        private static Texture2D TableOf(
            Shader shader,
            MergeTableLayout layout,
            params Material[] idSources)
        {
            var values = idSources
                .Select(source => (IReadOnlyDictionary<string, MergeValue>)
                    layout.Entries.ToDictionary(
                        entry => entry.Property,
                        entry => ValueOf(source, entry)))
                .ToList();
            return MergeTableTexture.Build(shader, layout, values);
        }

        private static MergeValue ValueOf(Material material, MergeTableEntry entry)
        {
            return entry.Kind == MergeValueKind.Vector
                ? MergeValue.Vector(material.GetVector(entry.Property))
                : MergeValue.Float(material.GetFloat(entry.Property));
        }

        /// <summary>
        /// Renders one quad with the material. UV0 carries the ID in z,
        /// as the merge writes it.
        /// </summary>
        private Color32[] RenderWith(Material material, float id)
        {
            var mesh = _scope.Track(new Mesh());
            mesh.vertices = new[]
            {
                Vector3.zero,
                Vector3.right,
                Vector3.up,
                Vector3.right + Vector3.up,
            };
            mesh.SetUVs(0, new List<Vector4>
            {
                new Vector4(0f, 0f, id, 0f),
                new Vector4(1f, 0f, id, 0f),
                new Vector4(0f, 1f, id, 0f),
                new Vector4(1f, 1f, id, 0f),
            });
            mesh.normals = Enumerable.Repeat(Vector3.back, 4).ToArray();
            mesh.tangents = Enumerable.Repeat(
                new Vector4(1f, 0f, 0f, 1f), 4).ToArray();
            mesh.SetTriangles(new[] { 0, 2, 1, 2, 3, 1 }, 0);
            var quad = new GameObject("AMUSE merge shader quad");
            try
            {
                quad.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = quad.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                return AtlasEndToEndTests.RenderQuad(renderer);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(quad);
            }
        }

        private static string TextOf(
            LilToonMergeShaderGenerator.Sources sources,
            string text)
        {
            switch (text)
            {
                case "row":
                    return sources.RowText;
                case "pass":
                    return sources.PassText;
                default:
                    return sources.IncludeTexts[text];
            }
        }

        private static LilToonMergeShaderGenerator.Sources WithoutAnchor(
            LilToonMergeShaderGenerator.Sources sources,
            string text,
            string anchor)
        {
            var original = TextOf(sources, text);
            Assert.That(
                original, Does.Contain(anchor),
                "fixture precondition: the attested text holds the anchor");
            return WithText(
                sources, text, original.Replace(anchor, "// anchor removed"));
        }

        private static LilToonMergeShaderGenerator.Sources WithText(
            LilToonMergeShaderGenerator.Sources sources,
            string text,
            string replacement)
        {
            var includes = sources.IncludeTexts.ToDictionary(
                pair => pair.Key, pair => pair.Value);
            var rowText = sources.RowText;
            var passText = sources.PassText;
            switch (text)
            {
                case "row":
                    rowText = replacement;
                    break;
                case "pass":
                    passText = replacement;
                    break;
                default:
                    includes[text] = replacement;
                    break;
            }

            return new LilToonMergeShaderGenerator.Sources(
                sources.ShaderRowName,
                rowText,
                passText,
                sources.ShaderFolder,
                sources.IncludeTree,
                includes);
        }
    }
}
