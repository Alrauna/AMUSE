using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Alrauna.Amuse.Editor.Semantics;
using Alrauna.Amuse.Editor.Semantics.LilToon;
using Alrauna.Amuse.Tests.Editor.Shared;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Semantics.LilToon
{
    /// <summary>
    /// The lilToon 2.4.1 merge model against the installed lilToon
    /// package. The render state oracle parses the installed row and
    /// pass shader sources on its own, so a wrong pinned list differs
    /// from the source and fails.
    /// </summary>
    public sealed class LilToonMergeModelTests
    {
        private const string PackageShaderFolder =
            "Packages/jp.lilxyzw.liltoon/Shader/";

        private const string Opaque = LilToonSourceAttestation.SupportedShaderName;

        /// <summary>The admitted rows with the GUID of each row shader.</summary>
        private static readonly (string Row, string Guid)[] AdmittedRowGuids =
        {
            (LilToonSourceAttestation.SupportedShaderName,
                LilToonSourceAttestation.SupportedShaderGuid),
            (LilToonSourceAttestation.OutlineShaderName,
                LilToonSourceAttestation.OutlineShaderGuid),
            (LilToonSourceAttestation.CutoutShaderName,
                LilToonSourceAttestation.CutoutShaderGuid),
            (LilToonSourceAttestation.OutlineCutoutShaderName,
                LilToonSourceAttestation.OutlineCutoutShaderGuid),
            (LilToonSourceAttestation.TransparentShaderName,
                LilToonSourceAttestation.TransparentShaderGuid),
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

        private static IEnumerable<string> AdmittedRows
        {
            get
            {
                foreach (var (row, _) in AdmittedRowGuids)
                {
                    yield return row;
                }
            }
        }

        private static IEnumerable<string> AdmittedRowGuidCases
        {
            get
            {
                foreach (var (_, guid) in AdmittedRowGuids)
                {
                    yield return guid;
                }
            }
        }

        private readonly TestTransientScope _scope = new TestTransientScope();

        [TearDown]
        public void TearDown()
        {
            _scope.TearDown();
        }

        // --- the independent source oracle --------------------------------

        private static readonly Regex UsePassLine = new Regex(
            "UsePass\\s+\"(?<shader>[^\"]+)/(?<pass>[^\"/]+)\"");

        private static readonly Regex ProgramBlock = new Regex(
            "(HLSLPROGRAM|HLSLINCLUDE|CGPROGRAM|CGINCLUDE).*?(ENDHLSL|ENDCG)",
            RegexOptions.Singleline);

        private static readonly Regex PassOpener = new Regex("\\bPass\\s*\\{");

        private static readonly Regex PassName = new Regex(
            "Name\\s+\"(?<name>[^\"]+)\"");

        private static readonly Regex BracketProperty = new Regex(
            "\\[(?<name>_\\w+)\\]");

        private static string ReadAsset(string path)
        {
            Assert.That(
                File.Exists(path), Is.True,
                "fixture precondition: the installed lilToon package " +
                "must hold " + path);
            return File.ReadAllText(path);
        }

        private static string PathOfGuid(string guid)
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            Assert.That(
                path, Is.Not.Empty,
                "fixture precondition: the pinned GUID must resolve");
            return path;
        }

        private static string GuidOfRow(string row)
        {
            foreach (var (name, guid) in AdmittedRowGuids)
            {
                if (name == row)
                {
                    return guid;
                }
            }

            throw new ArgumentException(row);
        }

        /// <summary>
        /// The ShaderLab text of the passes the row draws with: every
        /// pass the row shader names with <c>UsePass</c>, read from the
        /// pass shader file, and every inline pass of the row shader.
        /// The shader program blocks are removed, so only ShaderLab
        /// commands remain.
        /// </summary>
        private static IEnumerable<string> SourceOf(string row)
        {
            var rowSource = ReadAsset(PathOfGuid(GuidOfRow(row)));
            var passFiles = new Dictionary<string, Dictionary<string, string>>();
            foreach (Match use in UsePassLine.Matches(rowSource))
            {
                var passShader = use.Groups["shader"].Value;
                if (!passFiles.TryGetValue(passShader, out var passes))
                {
                    var shader = Shader.Find(passShader);
                    Assert.That(
                        shader, Is.Not.Null,
                        "fixture precondition: the pass shader " +
                        passShader + " must load");
                    passes = new Dictionary<string, string>();
                    foreach (var block in PassBlocksOf(
                        ReadAsset(AssetDatabase.GetAssetPath(shader))))
                    {
                        var name = PassName.Match(block);
                        Assert.That(name.Success, Is.True);
                        passes.Add(name.Groups["name"].Value, block);
                    }

                    passFiles.Add(passShader, passes);
                }

                var passName = use.Groups["pass"].Value;
                Assert.That(
                    passes.ContainsKey(passName), Is.True,
                    "fixture precondition: " + passShader +
                    " must declare " + passName);
                yield return passes[passName];
            }

            foreach (var inline in PassBlocksOf(
                UsePassLine.Replace(rowSource, string.Empty)))
            {
                yield return inline;
            }
        }

        private static IEnumerable<string> PassBlocksOf(string source)
        {
            var shaderLab = ProgramBlock.Replace(source, string.Empty);
            foreach (Match opener in PassOpener.Matches(shaderLab))
            {
                var depth = 1;
                var index = opener.Index + opener.Length;
                var start = index;
                while (depth > 0)
                {
                    if (shaderLab[index] == '{')
                    {
                        depth++;
                    }
                    else if (shaderLab[index] == '}')
                    {
                        depth--;
                    }

                    index++;
                }

                yield return shaderLab.Substring(start, index - start - 1);
            }
        }

        private static HashSet<string> BracketPropertiesParsedFrom(
            IEnumerable<string> passes)
        {
            var names = new HashSet<string>();
            foreach (var pass in passes)
            {
                foreach (Match match in BracketProperty.Matches(pass))
                {
                    names.Add(match.Groups["name"].Value);
                }
            }

            return names;
        }

        private static string ReadInclude(string fileName)
        {
            return ReadAsset(PackageShaderFolder + "Includes/" + fileName);
        }

        private Material NewMaterialOf(string shaderFile)
        {
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(
                PackageShaderFolder + shaderFile);
            Assert.That(
                shader, Is.Not.Null,
                "fixture precondition: the installed lilToon package must " +
                "hold " + shaderFile);
            return _scope.Track(new Material(shader));
        }

        private Material NewMaterialOfGuid(string guid)
        {
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(PathOfGuid(guid));
            Assert.That(shader, Is.Not.Null);
            return _scope.Track(new Material(shader));
        }

        // --- the render state list ----------------------------------------

        /// <summary>
        /// Catches a pinned list that misses a state group, such as the
        /// outline or the pre pass group, or that lists a property no
        /// pass of the row reads.
        /// </summary>
        [Test]
        public void TheRenderStateListOfEachAdmittedRowMatchesTheAttestedSource()
        {
            foreach (var row in AdmittedRows)
            {
                Assert.That(
                    LilToonMergeModel.RenderStateProperties(row),
                    Is.EquivalentTo(BracketPropertiesParsedFrom(SourceOf(row))),
                    row);
            }
        }

        // --- the ID channel -----------------------------------------------

        /// <summary>
        /// Catches a model that claims UV0.zw is free when the attested
        /// include tree reads four UV0 components.
        /// </summary>
        [Test]
        public void TheAttestedAppdataDeclaresUv0AsTwoComponents()
        {
            StringAssert.Contains(
                "float2 uv0          : TEXCOORD0;",
                ReadInclude("lil_common_appdata.hlsl"));
            Assert.That(LilToonMergeModel.ReadsUv0Zw, Is.False);
        }

        // --- row admission ------------------------------------------------

        /// <summary>
        /// Catches an admission gate that admits nothing, or that misses
        /// one of the ten exact rows.
        /// </summary>
        [TestCaseSource(nameof(AdmittedRowGuidCases))]
        public void AFreshMaterialOfAnExactRowIsAdmittedAsThatRow(string guid)
        {
            var material = NewMaterialOfGuid(guid);

            Assert.That(
                LilToonMergeModel.AdmitsRow(material, out var row), Is.True);
            Assert.That(row, Is.EqualTo(material.shader.name));
        }

        /// <summary>
        /// Catches a gate that admits every attested lilToon shader,
        /// because the Multi container attests for alpha separation.
        /// </summary>
        [Test]
        public void AMultiContainerMaterialIsNotAdmitted()
        {
            var material = NewMaterialOf("ltsmulti.shader");

            Assert.That(
                LilToonMergeModel.AdmitsRow(material, out var row), Is.False);
            Assert.That(row, Is.Null);
        }

        /// <summary>
        /// Catches a gate that admits any shader of the lilToon package
        /// by name prefix.
        /// </summary>
        [Test]
        public void AFurMaterialIsNotAdmitted()
        {
            var material = NewMaterialOf("lts_fur.shader");

            Assert.That(
                LilToonMergeModel.AdmitsRow(material, out var row), Is.False);
            Assert.That(row, Is.Null);
        }

        /// <summary>
        /// Catches a gate that trusts the shader name alone. A user shader
        /// named like the opaque row is not the attested row.
        /// </summary>
        [Test]
        public void AShaderThatOnlyBorrowsTheRowNameIsNotAdmitted()
        {
            var shader = _scope.Track(ShaderUtil.CreateShaderAsset(
                "Shader \"lilToon\" { Properties { _lilToonVersion " +
                "(\"v\", Float) = 45 } SubShader { Pass { } } }"));
            var material = _scope.Track(new Material(shader));

            Assert.That(
                LilToonMergeModel.AdmitsRow(material, out _), Is.False);
        }

        // --- classification -----------------------------------------------

        // --- Falsifier 1: a classifier that treats _Cull as a table value. _Cull classifies RenderState. ---
        [Test]
        public void CullClassifiesAsRenderState()
        {
            Assert.That(
                LilToonMergeModel.Classify(Opaque, "_Cull"),
                Is.EqualTo(MergePropertyClass.RenderState));
        }

        // --- Falsifier 3: a classifier that reads the render state of another row. The outline cull is render state on the outline row only. ---
        [Test]
        public void TheOutlineCullIsRenderStateOnTheOutlineRowOnly()
        {
            Assert.That(
                LilToonMergeModel.Classify(
                    LilToonSourceAttestation.OutlineShaderName, "_OutlineCull"),
                Is.EqualTo(MergePropertyClass.RenderState));
            Assert.That(
                LilToonMergeModel.Classify(Opaque, "_OutlineCull"),
                Is.EqualTo(MergePropertyClass.Table));
        }

        // --- Falsifier 4: a classifier that puts every declared property into the table. Textures classify as textures, and undeclared names are ignored. ---
        [Test]
        public void ColorsAreTableValuesTexturesAreTexturesAndUndeclaredNamesAreIgnored()
        {
            Assert.That(
                LilToonMergeModel.Classify(Opaque, "_Color"),
                Is.EqualTo(MergePropertyClass.Table));
            Assert.That(
                LilToonMergeModel.Classify(Opaque, "_MainTex"),
                Is.EqualTo(MergePropertyClass.Texture));
            Assert.That(
                LilToonMergeModel.Classify(Opaque, "_NotALilToonProperty"),
                Is.EqualTo(MergePropertyClass.Ignored));
        }

        /// <summary>
        /// Catches a model that answers for a row it does not model,
        /// such as lilToon Multi, instead of failing as a caller defect.
        /// </summary>
        [Test]
        public void AskingForARowWithoutAModelThrows()
        {
            Assert.Throws<ArgumentException>(
                () => LilToonMergeModel.RenderStateProperties("_lil/lilToonMulti"));
            Assert.Throws<ArgumentException>(
                () => LilToonMergeModel.Classify("_lil/lilToonMulti", "_Cull"));
        }
    }
}
