using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Alrauna.Amuse.Editor.Analysis;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Semantics.LilToon
{
    /// <summary>
    /// Generates the merge shader of one admitted lilToon 2.4.1 row and
    /// one table layout. Spec section 6.5.
    /// <para>
    /// The output is the attested row shader with its <c>UsePass</c>
    /// lines replaced by the attested pass blocks they name, and these
    /// changes, each an anchored text transform of attested bytes that
    /// throws <see cref="InvalidOperationException"/> when its anchor
    /// is missing:
    /// </para>
    /// <list type="number">
    /// <item>A new shader name, and no lilToon inspector, because the
    /// lilToon inspector may move a material it shows to a lilToon
    /// shader.</item>
    /// <item>A generated input base, derived from the attested
    /// <c>lil_common_input_base.hlsl</c>, whose include guard is
    /// <c>LIL_INPUT_BASE_INCLUDED</c>, so lilToon skips its own base
    /// as it does for its optimized base. Each table property becomes
    /// a static variable of its declared type, loaded from
    /// <c>_AmuseMergeTable.Load(int3(column, amuseMaterialId, 0))</c>
    /// with the swizzle and cast of its declaration. The table texture
    /// is declared in the Properties block, so a saved material keeps
    /// it. Every pass includes the base right after the pipeline
    /// include, because the base declares some uniforms only under
    /// <c>LIL_BRP</c>, which that include defines. An
    /// <c>HLSLINCLUDE</c> block runs before it, so the base cannot sit
    /// there.</item>
    /// <item>A generated copy of <c>lil_common_appdata.hlsl</c> with
    /// <c>float4 uv0 : TEXCOORD0</c> in <c>appdata</c> and in
    /// <c>appdataCopy</c>.</item>
    /// <item>The ID: <c>static uint amuseMaterialId</c> is set from
    /// <c>uv0.z</c> as the first statement of the vertex function, and
    /// from a <c>nointerpolation uint</c> carried through
    /// <c>LIL_CUSTOM_V2F_MEMBER</c> and <c>LIL_CUSTOM_VERT_COPY</c> as
    /// the first statement of every fragment function. Each then loads
    /// the table. The pass files and the vertex file are generated
    /// copies, so each change sits in its place and every other line
    /// stays attested.</item>
    /// <item>The setting block of the attested pass: every
    /// <c>#define LIL_FEATURE_*</c> it enables is written into the
    /// generated shader, so lilToon's build step, which rewrites its own
    /// pass files from the materials it scans, cannot remove one.</item>
    /// <item>Each array texture is declared as a texture array, and the
    /// lilToon sampling macros call overloads that read layer
    /// <c>amuseMaterialId</c> of an array with the sampler lilToon
    /// names at the site. Only a texture that lilToon declares once and
    /// samples only through those macros, after <c>lil_common.hlsl</c>,
    /// can become an array.</item>
    /// <item>Each per-ID animated property <c>X</c> becomes a static
    /// variable that the load function sets from the uniform
    /// <c>X_AmuseId&lt;k&gt;</c> of ID <c>k</c>, selected by
    /// <c>amuseMaterialId</c>. Each per-ID uniform is declared next to
    /// the declaration of <c>X</c> in the input base and, hidden, in the
    /// Properties block with the type and default of <c>X</c>, so a
    /// saved material keeps its value and an animator binds it. Spec
    /// section 6.7.</item>
    /// </list>
    /// <para>
    /// Facts this generator depends on (read in the installed sources on
    /// 2026-12-16):
    /// </para>
    /// <list type="bullet">
    /// <item>lilToon's <c>lilToonBuildProcessor</c>
    /// (<c>IPreprocessBuildWithReport</c>, order 100, in
    /// <c>jp.lilxyzw.liltoon/Editor/lilToonEditorUtils.cs</c>) does not
    /// run during an avatar upload. The VRChat SDK uploads through
    /// <c>VRC.SDK3.Builder.VRCAvatarBuilder.ExportCurrentAvatarResource</c>
    /// in <c>com.vrchat.avatars/Runtime/VRCSDK/Plugins/VRCSDK3A-Editor.dll</c>:
    /// it calls <c>VRCBuildPipelineCallbacks.OnPreprocessAvatar</c>,
    /// <c>PrefabUtility.SaveAsPrefabAsset</c>, then
    /// <c>BuildPipeline.BuildAssetBundles</c>, never
    /// <c>BuildPipeline.BuildPlayer</c>. A probe that patched Unity's
    /// <c>BuildPipelineInterfaces.OnBuildPreProcess</c> on 6000.0.67f1
    /// saw no call during <c>BuildAssetBundles</c>, while
    /// <c>lilToonBuildProcessor</c> was registered.</item>
    /// <item>lilToon still rewrites its pass files during an upload:
    /// <c>lilToon.External.VRChatModule.OnPreprocessAvatar</c>
    /// (<c>IVRCSDKPreprocessAvatarCallback</c>, order 100, in
    /// <c>jp.lilxyzw.liltoon/External/Editor/VRChatModule.cs</c>) calls
    /// <c>lilToonSetting.SetShaderSettingBeforeBuild(materials, clips)</c>,
    /// which turns every feature off and back on only for the scanned
    /// lilToon materials. It runs after NDMF (order -11000), and its
    /// <c>CheckShaderIslilToon</c> skips a shader whose name lacks
    /// "lilToon", such as this one. So the generated shader carries its
    /// own copy of the setting and of every pass.</item>
    /// <item>Unity resolves a <c>Packages/jp.lilxyzw.liltoon/...</c>
    /// include path from an imported shader in any folder and from a
    /// shader made by <c>ShaderUtil.CreateShaderAsset</c>, and reports a
    /// missing include as a compile error in both (probed on
    /// 6000.0.67f1; <c>MergeShaderStoreTests</c> compiles both modes).
    /// A relative include such as <c>Includes/lil_common.hlsl</c>
    /// resolves only from lilToon's folder, so every lilToon include is
    /// rewritten to its <c>Packages/</c> path.</item>
    /// </list>
    /// </summary>
    internal static class LilToonMergeShaderGenerator
    {
        /// <summary>The prefix of every generated include file name.</summary>
        private const string GeneratedPrefix = "amuse_";

        private const string PipelineFile = "lil_pipeline_brp.hlsl";
        private const string CommonFile = "lil_common.hlsl";
        private const string InputBaseFile = "lil_common_input_base.hlsl";
        private const string AppdataFile = "lil_common_appdata.hlsl";
        private const string VertexFile = "lil_common_vert.hlsl";
        private const string ForwardFile = "lil_pass_forward.hlsl";
        private const string ForwardNormalFile = "lil_pass_forward_normal.hlsl";
        private const string ShadowCasterFile = "lil_pass_shadowcaster.hlsl";
        private const string MetaFile = "lil_pass_meta.hlsl";
        private const string TextureArraysFile = GeneratedPrefix + "texture_arrays.hlsl";
        private const string IncludeFolderName = "Includes";

        /// <summary>The texture property of the per-ID table.</summary>
        internal const string TableProperty = "_AmuseMergeTable";

        /// <summary>The suffix of a per-ID animated uniform, before the ID.</summary>
        private const string PerIdSuffix = "_AmuseId";

        private const string IdVariable = "amuseMaterialId";
        private const string IdMember = "amuseMaterialIdV2F";
        private const string LoadFunction = "amuseLoadTable";

        /// <summary>The lilToon files the generator copies and changes.</summary>
        private static readonly string[] CopiedFiles =
        {
            ForwardFile,
            ForwardNormalFile,
            ShadowCasterFile,
            MetaFile,
            AppdataFile,
            VertexFile,
        };

        /// <summary>The pass files a pass block may include.</summary>
        private static readonly string[] PassFiles =
        {
            ForwardFile,
            ShadowCasterFile,
            MetaFile,
        };

        /// <summary>
        /// Every include of a copied file that must land on another
        /// copy, so the changed appdata and vertex files are the ones
        /// each pass compiles.
        /// </summary>
        private static readonly (string File, string Include)[] RequiredCopyIncludes =
        {
            (ForwardFile, ForwardNormalFile),
            (ForwardNormalFile, AppdataFile),
            (ForwardNormalFile, VertexFile),
            (ShadowCasterFile, AppdataFile),
            (ShadowCasterFile, VertexFile),
            (MetaFile, AppdataFile),
            (MetaFile, VertexFile),
        };

        /// <summary>The files the fragment entry change applies to.</summary>
        private static readonly string[] FragmentFiles =
        {
            ForwardNormalFile,
            ShadowCasterFile,
            MetaFile,
        };

        /// <summary>
        /// The lilToon sampling macros an array texture may appear in,
        /// as the texture argument. Each one ends in a texture sample
        /// that the overloads below reproduce.
        /// </summary>
        private static readonly string[] ArraySamplingMacros =
        {
            "LIL_SAMPLE_2D",
            "LIL_SAMPLE_2D_ST",
            "LIL_SAMPLE_2D_LOD",
            "LIL_SAMPLE_2D_BIAS",
            "LIL_SAMPLE_2D_GRAD",
            "LIL_SAMPLE_2D_POM",
        };

        /// <summary>
        /// The pass block includes that start the include closure of
        /// <c>lil_common.hlsl</c>. A texture this closure reads after its
        /// declaration cannot become an array, because the array
        /// declaration follows the closure.
        /// </summary>
        private static readonly string[] CommonClosureRoots =
        {
            PipelineFile,
            CommonFile,
        };

        // The setting region rule of LilToonSourceAttestation (D1, D2):
        // the maximal run of valueless setting defines and skip_variants
        // lines right after HLSLINCLUDE.
        private static readonly Regex SettingDefine = new Regex(
            @"^#define\s+(?:LIL_FEATURE_\w+|LIL_OPTIMIZE_\w+|LIL_INPUT_OPTIMIZED)\s*$",
            RegexOptions.Compiled);

        private static readonly Regex SkipVariants = new Regex(
            @"^#pragma\s+skip_variants\s+\S",
            RegexOptions.Compiled);

        private static readonly Regex IncludeLine = new Regex(
            "^(?<lead>\\s*)#include\\s+\"(?<path>[^\"]+)\"(?<tail>\\s*)$",
            RegexOptions.Compiled);

        private static readonly Regex StageDirective = new Regex(
            @"^#pragma\s+(?:geometry|hull|domain)\b",
            RegexOptions.Compiled);

        private static readonly Regex FragmentSignature = new Regex(
            @"^\s*\S.*\bfrag\s*\(\s*v2f\s+input\b.*\)\s*:\s*SV_Target\s*$",
            RegexOptions.Compiled);

        /// <summary>
        /// A uniform declaration of the input base that a table entry can
        /// replace. <c>InputBase</c> matches the same shape per property.
        /// </summary>
        private static readonly Regex UniformDeclaration = new Regex(
            @"^\s*(?<type>float4|float|int|uint|lilBool)\s+(?<name>[A-Za-z_]\w*)\s*;\s*$",
            RegexOptions.Compiled);

        private static readonly Regex Identifier = new Regex(
            @"[A-Za-z_][A-Za-z0-9_]*",
            RegexOptions.Compiled);

        /// <summary>The pinned identity of one admitted row.</summary>
        private sealed class Row
        {
            internal Row(
                string rowGuid,
                string rowDigest,
                string passName,
                string passGuid,
                string passDigest)
            {
                RowGuid = rowGuid;
                RowDigest = rowDigest;
                PassName = passName;
                PassGuid = passGuid;
                PassDigest = passDigest;
            }

            internal string RowGuid { get; }
            internal string RowDigest { get; }
            internal string PassName { get; }
            internal string PassGuid { get; }
            internal string PassDigest { get; }
        }

        private static readonly IReadOnlyDictionary<string, Row> Rows =
            new Dictionary<string, Row>(StringComparer.Ordinal)
            {
                [LilToonSourceAttestation.SupportedShaderName] = Opaque(
                    LilToonSourceAttestation.SupportedShaderGuid,
                    LilToonSourceAttestation.ShaderCanonicalDigest),
                [LilToonSourceAttestation.OutlineShaderName] = Opaque(
                    LilToonSourceAttestation.OutlineShaderGuid,
                    LilToonSourceAttestation.OutlineShaderCanonicalDigest),
                [LilToonSourceAttestation.CutoutShaderName] = Cutout(
                    LilToonSourceAttestation.CutoutShaderGuid,
                    LilToonSourceAttestation.CutoutShaderCanonicalDigest),
                [LilToonSourceAttestation.OutlineCutoutShaderName] = Cutout(
                    LilToonSourceAttestation.OutlineCutoutShaderGuid,
                    LilToonSourceAttestation.OutlineCutoutShaderCanonicalDigest),
                [LilToonSourceAttestation.TransparentShaderName] = Transparent(
                    LilToonSourceAttestation.TransparentShaderGuid,
                    LilToonSourceAttestation.TransparentShaderCanonicalDigest),
                [LilToonSourceAttestation.OutlineTransparentShaderName] =
                    Transparent(
                        LilToonSourceAttestation.OutlineTransparentShaderGuid,
                        LilToonSourceAttestation
                            .OutlineTransparentShaderCanonicalDigest),
                [LilToonSourceAttestation.OnePassTransparentShaderName] =
                    Transparent(
                        LilToonSourceAttestation.OnePassTransparentShaderGuid,
                        LilToonSourceAttestation
                            .OnePassTransparentShaderCanonicalDigest),
                [LilToonSourceAttestation.TwoPassTransparentShaderName] =
                    Transparent(
                        LilToonSourceAttestation.TwoPassTransparentShaderGuid,
                        LilToonSourceAttestation
                            .TwoPassTransparentShaderCanonicalDigest),
                [LilToonSourceAttestation.OnePassTransparentOutlineShaderName] =
                    Transparent(
                        LilToonSourceAttestation
                            .OnePassTransparentOutlineShaderGuid,
                        LilToonSourceAttestation
                            .OnePassTransparentOutlineShaderCanonicalDigest),
                [LilToonSourceAttestation.TwoPassTransparentOutlineShaderName] =
                    Transparent(
                        LilToonSourceAttestation
                            .TwoPassTransparentOutlineShaderGuid,
                        LilToonSourceAttestation
                            .TwoPassTransparentOutlineShaderCanonicalDigest),
            };

        /// <summary>
        /// The texts the generator reads: the row shader, its pass
        /// shader and every file of the include folder by its path
        /// relative to that folder. Every text is LF normalized.
        /// </summary>
        internal sealed class Sources
        {
            internal Sources(
                string shaderRowName,
                string rowText,
                string passText,
                string shaderFolder,
                LilToonIncludeTree includeTree,
                IReadOnlyDictionary<string, string> includeTexts)
            {
                ShaderRowName = shaderRowName ??
                    throw new ArgumentNullException(nameof(shaderRowName));
                RowText = rowText ??
                    throw new ArgumentNullException(nameof(rowText));
                PassText = passText ??
                    throw new ArgumentNullException(nameof(passText));
                ShaderFolder = shaderFolder ??
                    throw new ArgumentNullException(nameof(shaderFolder));
                IncludeTree = includeTree ??
                    throw new ArgumentNullException(nameof(includeTree));
                IncludeTexts = includeTexts ??
                    throw new ArgumentNullException(nameof(includeTexts));
            }

            internal string ShaderRowName { get; }

            internal string RowText { get; }

            internal string PassText { get; }

            /// <summary>
            /// The project path of the folder of the row and pass
            /// shaders, such as <c>Packages/jp.lilxyzw.liltoon/Shader</c>.
            /// </summary>
            internal string ShaderFolder { get; }

            internal LilToonIncludeTree IncludeTree { get; }

            internal IReadOnlyDictionary<string, string> IncludeTexts { get; }
        }

        /// <summary>
        /// The merge shader of <paramref name="shaderRowName"/> for
        /// <paramref name="layout"/>. The same inputs give the same
        /// bytes.
        /// </summary>
        internal static MergeShaderSource Generate(
            string shaderRowName,
            MergeTableLayout layout)
        {
            return Transform(ReadAttestedSources(shaderRowName), layout);
        }

        /// <summary>
        /// Whether <paramref name="property"/> can become a texture array
        /// on the row: the row declares it as a 2D texture, lilToon
        /// declares it once, and lilToon reads it only as the texture of
        /// a sampling macro after <c>lil_common.hlsl</c>. A texture that
        /// lilToon passes to a function cannot, because that function
        /// takes a plain 2D texture.
        /// </summary>
        internal static bool SupportsArrayTexture(
            string shaderRowName,
            string property)
        {
            if (property == null)
            {
                throw new ArgumentNullException(nameof(property));
            }

            var sources = ReadAttestedSources(shaderRowName);
            return ArrayPropertyLine(Lines(sources.RowText), property) >= 0 &&
                   IsArraySampledOnly(sources, property);
        }

        /// <summary>
        /// The uniform facts of one admitted row, read from its attested
        /// sources. The planner routes a property that differs across
        /// the IDs of a group with them, so <see cref="Generate"/> never
        /// throws on a planned layout. Spec section 6.5.
        /// </summary>
        internal sealed class UniformFacts
        {
            private readonly Dictionary<string, List<string>> declaredTypes;
            private readonly HashSet<string> namedTokens;
            private readonly string[] rowLines;

            internal UniformFacts(
                Dictionary<string, List<string>> declaredTypes,
                HashSet<string> namedTokens,
                string[] rowLines)
            {
                this.declaredTypes = declaredTypes ??
                    throw new ArgumentNullException(nameof(declaredTypes));
                this.namedTokens = namedTokens ??
                    throw new ArgumentNullException(nameof(namedTokens));
                this.rowLines = rowLines ??
                    throw new ArgumentNullException(nameof(rowLines));
            }

            /// <summary>
            /// Whether the generated input base can read the entry from
            /// the table: the attested base declares it as a uniform, and
            /// every declaration takes a value of the entry's kind.
            /// </summary>
            internal bool HasTableRoute(MergeTableEntry entry)
            {
                if (!declaredTypes.TryGetValue(entry.Property, out var types))
                {
                    return false;
                }

                foreach (var type in types)
                {
                    if (!Fits(type, entry.Kind))
                    {
                        return false;
                    }
                }

                return true;
            }

            /// <summary>
            /// Whether the generated shader can hold the entry as one
            /// uniform per ID: it has a table route, and the row
            /// declares it once as a number in its Properties block, so
            /// each per-ID uniform can copy that declaration.
            /// </summary>
            internal bool HasPerIdRoute(MergeTableEntry entry)
            {
                return HasTableRoute(entry) &&
                       PerIdPropertyLine(rowLines, entry.Property) >= 0;
            }

            /// <summary>
            /// Whether any attested text names the property outside a
            /// Properties block: any file of the include folder, or the
            /// row or pass shader outside its Properties block. A
            /// property no text names has no render effect. A mention in
            /// a comment counts, so the answer errs toward named.
            /// </summary>
            internal bool IsNamed(string property)
            {
                if (property == null)
                {
                    throw new ArgumentNullException(nameof(property));
                }

                return namedTokens.Contains(property);
            }
        }

        /// <summary>
        /// The uniform facts of the attested sources of the row, or
        /// false with the source that does not match the pinned 2.4.1
        /// bytes. A mismatch is a fact of the installed environment, so
        /// the planner refuses on it instead of throwing.
        /// </summary>
        internal static bool TryUniformFactsOf(
            string shaderRowName,
            out UniformFacts facts,
            out string unattested)
        {
            facts = null;
            if (!TryReadInstalledSources(shaderRowName, out var sources, out unattested) ||
                !TryAttest(sources, out unattested))
            {
                return false;
            }

            var declaredTypes = new Dictionary<string, List<string>>(
                StringComparer.Ordinal);
            foreach (var line in Lines(IncludeText(sources, InputBaseFile)))
            {
                var match = UniformDeclaration.Match(line);
                if (!match.Success)
                {
                    continue;
                }

                var name = match.Groups["name"].Value;
                if (!declaredTypes.TryGetValue(name, out var types))
                {
                    types = new List<string>();
                    declaredTypes.Add(name, types);
                }

                types.Add(match.Groups["type"].Value);
            }

            var tokens = new HashSet<string>(StringComparer.Ordinal);
            foreach (var text in sources.IncludeTexts.Values)
            {
                AddTokens(text, tokens);
            }

            AddTokens(
                WithoutPropertiesBlock(sources.RowText, "the row shader"),
                tokens);
            AddTokens(
                WithoutPropertiesBlock(sources.PassText, "the pass shader"),
                tokens);
            facts = new UniformFacts(declaredTypes, tokens, Lines(sources.RowText));
            return true;
        }

        private static void AddTokens(string text, HashSet<string> tokens)
        {
            foreach (Match match in Identifier.Matches(text))
            {
                tokens.Add(match.Value);
            }
        }

        /// <summary>
        /// The shader text without the lines from <c>Properties</c> up to
        /// the first <c>SubShader</c>, where every property is declared.
        /// </summary>
        private static string WithoutPropertiesBlock(string text, string where)
        {
            var lines = Lines(text);
            var properties = SingleLine(
                lines, line => line.Trim() == "Properties", "Properties", where);
            var subShader = Array.FindIndex(
                lines, line => line.Trim() == "SubShader");
            if (subShader <= properties)
            {
                throw MissingAnchor("SubShader", where);
            }

            return string.Join(
                "\n",
                lines.Take(properties).Concat(lines.Skip(subShader)));
        }

        /// <summary>
        /// Whether a uniform of the declared HLSL type takes a captured
        /// value of the kind: a vector fills a <c>float4</c>, and a float
        /// or an int fills every scalar type.
        /// </summary>
        private static bool Fits(string type, MergeValueKind kind)
        {
            return type == "float4"
                ? kind == MergeValueKind.Vector
                : kind != MergeValueKind.Vector;
        }

        /// <summary>The installed sources of the row, after attestation.</summary>
        internal static Sources ReadAttestedSources(string shaderRowName)
        {
            if (!TryReadInstalledSources(shaderRowName, out var sources, out var missing))
            {
                throw new InvalidOperationException(
                    "The lilToon sources of '" + shaderRowName + "' cannot" +
                    " be read: " + missing + ".");
            }

            return Attest(sources);
        }

        /// <summary>
        /// Checks the texts against the pinned 2.4.1 identity: the
        /// include tree digest, the hash of every include text against
        /// that tree, and the canonical digests of the row and pass
        /// shaders. Throws when any differs.
        /// </summary>
        internal static Sources Attest(Sources sources)
        {
            if (!TryAttest(sources, out var what))
            {
                throw Unattested(sources, what);
            }

            return sources;
        }

        /// <summary>
        /// The check of <see cref="Attest"/> without the throw: false
        /// with the part that differs.
        /// </summary>
        private static bool TryAttest(Sources sources, out string what)
        {
            if (sources == null)
            {
                throw new ArgumentNullException(nameof(sources));
            }

            var row = RowOf(sources.ShaderRowName);
            var tree = sources.IncludeTree;
            if (tree.Files.Count == 0 ||
                !string.Equals(
                    LilToonSourceAttestation.ComputeIncludeTreeDigest(tree.Files),
                    LilToonSourceAttestation.IncludeTreeDigest,
                    StringComparison.Ordinal))
            {
                what = "the include folder";
                return false;
            }

            if (tree.Files.Count != sources.IncludeTexts.Count)
            {
                what = "the include file list";
                return false;
            }

            foreach (var (relativePath, hash) in tree.Files)
            {
                if (!sources.IncludeTexts.TryGetValue(
                        relativePath, out var text) ||
                    !string.Equals(
                        NormalizedSourceHash.Compute(text), hash,
                        StringComparison.Ordinal))
                {
                    what = relativePath;
                    return false;
                }
            }

            var projectRoot = ProjectRoot();
            var shaderDirectory = Path.GetFullPath(
                Path.Combine(projectRoot, sources.ShaderFolder));
            if (!HasCanonicalDigest(
                    sources.RowText, shaderDirectory, projectRoot, tree,
                    row.RowDigest))
            {
                what = "the row shader";
                return false;
            }

            if (!HasCanonicalDigest(
                    sources.PassText, shaderDirectory, projectRoot, tree,
                    row.PassDigest))
            {
                what = "the pass shader";
                return false;
            }

            what = null;
            return true;
        }

        /// <summary>
        /// The anchored transforms of the module summary, applied to
        /// <paramref name="sources"/>. It does not attest the texts.
        /// </summary>
        internal static MergeShaderSource Transform(
            Sources sources,
            MergeTableLayout layout)
        {
            if (sources == null)
            {
                throw new ArgumentNullException(nameof(sources));
            }

            if (layout == null)
            {
                throw new ArgumentNullException(nameof(layout));
            }

            var row = RowOf(sources.ShaderRowName);
            foreach (var property in layout.ArrayTextures)
            {
                if (!IsArraySampledOnly(sources, property))
                {
                    throw new ArgumentException(
                        "lilToon reads the texture '" + property + "' in a" +
                        " way a texture array cannot follow.",
                        nameof(layout));
                }
            }

            var includeFolder = sources.ShaderFolder + "/" + IncludeFolderName;
            var includes = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [GeneratedPrefix + InputBaseFile] =
                    InputBase(IncludeText(sources, InputBaseFile), layout),
            };
            foreach (var (name, text) in Copies(sources, includeFolder))
            {
                includes.Add(GeneratedPrefix + name, text);
            }

            if (layout.ArrayTextures.Count > 0)
            {
                includes.Add(TextureArraysFile, TextureArrays(layout));
            }

            var shaderText = ShaderText(
                sources, row, layout, includeFolder);
            return new MergeShaderSource(
                shaderText, includes, sources.ShaderRowName);
        }

        // --- reading and attestation -----------------------------------

        private static Row Opaque(string guid, string digest)
        {
            return new Row(
                guid,
                digest,
                LilToonSourceAttestation.PassShaderName,
                LilToonSourceAttestation.PassShaderGuid,
                LilToonSourceAttestation.PassCanonicalDigest);
        }

        private static Row Cutout(string guid, string digest)
        {
            return new Row(
                guid,
                digest,
                LilToonSourceAttestation.CutoutPassShaderName,
                LilToonSourceAttestation.CutoutPassShaderGuid,
                LilToonSourceAttestation.CutoutPassCanonicalDigest);
        }

        private static Row Transparent(string guid, string digest)
        {
            return new Row(
                guid,
                digest,
                LilToonSourceAttestation.TransparentPassShaderName,
                LilToonSourceAttestation.TransparentPassShaderGuid,
                LilToonSourceAttestation.TransparentPassCanonicalDigest);
        }

        private static Row RowOf(string shaderRowName)
        {
            if (shaderRowName == null)
            {
                throw new ArgumentNullException(nameof(shaderRowName));
            }

            if (!Rows.TryGetValue(shaderRowName, out var row))
            {
                throw new ArgumentException(
                    "The shader row '" + shaderRowName + "' has no lilToon" +
                    " merge shader.",
                    nameof(shaderRowName));
            }

            return row;
        }

        /// <summary>
        /// Replaces the installed source read in tests, so a test can
        /// hand the attestation a changed text without touching the
        /// installed package. Null in production.
        /// </summary>
        internal static Func<string, Sources> InstalledSourcesForTests = null;

        private static bool TryReadInstalledSources(
            string shaderRowName,
            out Sources sources,
            out string missing)
        {
            sources = null;
            missing = null;
            var row = RowOf(shaderRowName);
            if (InstalledSourcesForTests != null)
            {
                sources = InstalledSourcesForTests(shaderRowName);
                return true;
            }

            var rowPath = AssetDatabase.GUIDToAssetPath(row.RowGuid);
            var passPath = AssetDatabase.GUIDToAssetPath(row.PassGuid);
            if (string.IsNullOrEmpty(rowPath) || string.IsNullOrEmpty(passPath))
            {
                missing = "the row or pass shader is not installed";
                return false;
            }

            var shaderFolder = Path.GetDirectoryName(rowPath).Replace('\\', '/');
            if (!string.Equals(
                    Path.GetDirectoryName(passPath).Replace('\\', '/'),
                    shaderFolder,
                    StringComparison.Ordinal))
            {
                missing = "the row and pass shaders lie in different folders";
                return false;
            }

            var projectRoot = ProjectRoot();
            var read = new Dictionary<string, string>(StringComparer.Ordinal);
            var includeFolder = Path.GetFullPath(
                Path.Combine(projectRoot, shaderFolder, IncludeFolderName));
            var tree = LilToonIncludeTree.Enumerate(
                includeFolder,
                path =>
                {
                    var text = ReadText(path);
                    if (text != null)
                    {
                        read[Path.GetFullPath(path)] = text;
                    }

                    return text;
                },
                NormalizedSourceHash.Compute);
            var includeTexts = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var pair in read)
            {
                if (tree.TryGetRelativePath(pair.Key, out var relativePath))
                {
                    includeTexts[relativePath] = pair.Value;
                }
            }

            var rowText = ReadText(Path.GetFullPath(Path.Combine(projectRoot, rowPath)));
            var passText = ReadText(Path.GetFullPath(Path.Combine(projectRoot, passPath)));
            if (rowText == null || passText == null)
            {
                missing = "the row or pass shader is unreadable";
                return false;
            }

            sources = new Sources(
                shaderRowName,
                rowText,
                passText,
                shaderFolder,
                tree,
                includeTexts);
            return true;
        }

        private static string ProjectRoot()
        {
            return Directory.GetParent(Application.dataPath).FullName;
        }

        private static string ReadText(string fullPath)
        {
            try
            {
                return File.Exists(fullPath)
                    ? NormalizedSourceHash.NormalizeText(
                        File.ReadAllText(fullPath, Encoding.UTF8))
                    : null;
            }
            catch (IOException)
            {
                return null;
            }
            catch (UnauthorizedAccessException)
            {
                return null;
            }
        }

        private static bool HasCanonicalDigest(
            string text,
            string shaderDirectory,
            string projectRoot,
            LilToonIncludeTree tree,
            string digest)
        {
            var analysis = LilToonSourceAttestation.AnalyzeCanonicalization(
                text, shaderDirectory, projectRoot, tree);
            return string.Equals(
                NormalizedSourceHash.Compute(analysis.CanonicalSource),
                digest,
                StringComparison.Ordinal);
        }

        private static InvalidOperationException Unattested(
            Sources sources,
            string what)
        {
            return new InvalidOperationException(
                "The lilToon sources of '" + sources.ShaderRowName + "' do" +
                " not match the attested 2.4.1 bytes at " + what + ".");
        }

        // --- the shader text ---------------------------------------------

        private static string ShaderText(
            Sources sources,
            Row row,
            MergeTableLayout layout,
            string includeFolder)
        {
            var rowLines = Lines(sources.RowText);
            var passLines = Lines(sources.PassText);
            if (!string.Equals(
                    rowLines[0], "Shader \"" + sources.ShaderRowName + "\"",
                    StringComparison.Ordinal))
            {
                throw MissingAnchor("the row shader name", "the row shader");
            }

            var passSubShader = SingleLine(
                passLines, line => line.Trim() == "SubShader",
                "SubShader", "the pass shader");
            var shaderInclude = IncludeBlock(
                passLines, 0, passSubShader, "the pass shader scope");
            var subShaderInclude = IncludeBlock(
                passLines, passSubShader, passLines.Length,
                "the pass SubShader");
            var passBlocks = PassBlocks(passLines, passSubShader);

            var output = new List<string> { MergeShaderSource.TemplateNameLine };
            var properties = SingleLine(
                rowLines, line => line.Trim() == "Properties",
                "Properties", "the row shader");
            var subShader = SingleLine(
                rowLines, line => line.Trim() == "SubShader",
                "SubShader", "the row shader");
            if (properties + 1 >= rowLines.Length ||
                rowLines[properties + 1].Trim() != "{" ||
                subShader + 2 >= rowLines.Length ||
                rowLines[subShader + 1].Trim() != "{" ||
                !rowLines[subShader + 2].Trim().StartsWith(
                    "Tags", StringComparison.Ordinal))
            {
                throw MissingAnchor("the Properties and SubShader openings",
                    "the row shader");
            }

            var arrayLines = new Dictionary<int, string>();
            foreach (var property in layout.ArrayTextures)
            {
                var index = ArrayPropertyLine(rowLines, property);
                if (index < 0)
                {
                    throw new ArgumentException(
                        "The row '" + sources.ShaderRowName + "' does not" +
                        " declare '" + property + "' as a 2D texture.",
                        nameof(layout));
                }

                arrayLines.Add(index, ArrayPropertyText(rowLines[index], property));
            }

            var perIdProperties = new List<string>();
            foreach (var property in layout.PerIdAnimated)
            {
                var index = PerIdPropertyLine(rowLines, property);
                if (index < 0)
                {
                    throw new ArgumentException(
                        "The row '" + sources.ShaderRowName + "' does not" +
                        " declare '" + property + "' once as a number.",
                        nameof(layout));
                }

                var match = PerIdPropertyPattern(property).Match(rowLines[index]);
                for (var id = 0; id < layout.IdCount; id++)
                {
                    var name = PerIdName(property, id);
                    perIdProperties.Add(
                        "[HideInInspector] " + name + " (\"" + name + "\", " +
                        match.Groups["type"].Value + ") = " +
                        match.Groups["default"].Value);
                }
            }

            var customEditor = SingleLine(
                rowLines,
                line => line.Trim() == "CustomEditor \"lilToon.lilToonInspector\"",
                "CustomEditor", "the row shader");
            var usePassCount = 0;
            for (var index = 1; index < rowLines.Length; index++)
            {
                var line = rowLines[index];
                var trimmed = line.Trim();
                if (index == customEditor)
                {
                    continue;
                }

                if (arrayLines.TryGetValue(index, out var arrayLine))
                {
                    output.Add(arrayLine);
                    continue;
                }

                if (index == subShader)
                {
                    output.AddRange(shaderInclude);
                    output.Add(string.Empty);
                }

                if (trimmed.StartsWith("UsePass ", StringComparison.Ordinal))
                {
                    output.AddRange(PassBlock(
                        trimmed, row, passBlocks, passLines, includeFolder,
                        layout));
                    usePassCount++;
                    continue;
                }

                output.Add(line);
                if (index == properties + 1)
                {
                    output.Add(Indent(line) + "    [HideInInspector] " +
                               TableProperty +
                               " (\"AMUSE merge table\", 2D) = \"black\" {}");
                    foreach (var perIdProperty in perIdProperties)
                    {
                        output.Add(Indent(line) + "    " + perIdProperty);
                    }
                }

                if (index == subShader + 2)
                {
                    output.AddRange(SubShaderInclude(subShaderInclude));
                }
            }

            if (usePassCount == 0)
            {
                throw MissingAnchor("UsePass", "the row shader");
            }

            return string.Join("\n", output);
        }

        /// <summary>
        /// The lines of the first <c>HLSLINCLUDE</c> block in the range,
        /// from <c>HLSLINCLUDE</c> to <c>ENDHLSL</c>.
        /// </summary>
        private static List<string> IncludeBlock(
            string[] lines,
            int start,
            int end,
            string where)
        {
            for (var index = start; index < end; index++)
            {
                if (lines[index].Trim() != "HLSLINCLUDE")
                {
                    continue;
                }

                for (var close = index + 1; close < end; close++)
                {
                    if (lines[close].Trim() == "ENDHLSL")
                    {
                        return lines.Skip(index).Take(close - index + 1).ToList();
                    }
                }

                break;
            }

            throw MissingAnchor("HLSLINCLUDE", where);
        }

        /// <summary>
        /// The SubShader include block with the attested setting run
        /// written out, without the optimized input marker, whose input
        /// the generated base replaces, and with the ID declarations.
        /// </summary>
        private static List<string> SubShaderInclude(List<string> block)
        {
            var indent = Indent(block[0]) + "    ";
            var output = new List<string> { block[0] };
            output.Add(indent + "// The lilToon setting of the attested pass," +
                       " written here so lilToon's build step cannot change it.");
            var index = 1;
            var features = 0;
            for (; index < block.Count - 1; index++)
            {
                var trimmed = block[index].Trim();
                if (!SettingDefine.IsMatch(trimmed) && !SkipVariants.IsMatch(trimmed))
                {
                    break;
                }

                if (trimmed.StartsWith("#define LIL_FEATURE_", StringComparison.Ordinal))
                {
                    features++;
                }

                if (!string.Equals(
                        trimmed, "#define LIL_INPUT_OPTIMIZED",
                        StringComparison.Ordinal))
                {
                    output.Add(block[index]);
                }
            }

            if (features == 0)
            {
                throw MissingAnchor("the lilToon feature setting", "the pass shader");
            }

            for (; index < block.Count - 1; index++)
            {
                output.Add(block[index]);
            }

            output.Add(indent + "// AMUSE: the material ID of the vertex, from UV0.z.");
            output.Add(indent + "static uint " + IdVariable + ";");
            output.Add(indent + "#define LIL_CUSTOM_V2F_MEMBER(id0,id1,id2,id3,id4,id5,id6,id7) " +
                       "nointerpolation uint " + IdMember + " : TEXCOORD##id0;");
            output.Add(indent + "#define LIL_CUSTOM_VERT_COPY LIL_V2F_OUT_BASE." +
                       IdMember + " = " + IdVariable + ";");
            output.Add(block[block.Count - 1]);
            return output;
        }

        /// <summary>Each pass block of the pass shader by pass name.</summary>
        private static Dictionary<string, (int Start, int End)> PassBlocks(
            string[] lines,
            int subShader)
        {
            var blocks = new Dictionary<string, (int, int)>(StringComparer.Ordinal);
            for (var index = subShader + 1; index < lines.Length - 1; index++)
            {
                if (lines[index].Trim() != "Pass" || lines[index + 1].Trim() != "{")
                {
                    continue;
                }

                var end = BlockEnd(lines, index + 1);
                string name = null;
                for (var inner = index + 2; inner < end; inner++)
                {
                    var trimmed = lines[inner].Trim();
                    if (trimmed.StartsWith("Name \"", StringComparison.Ordinal) &&
                        trimmed.EndsWith("\"", StringComparison.Ordinal))
                    {
                        name = trimmed.Substring(6, trimmed.Length - 7);
                        break;
                    }
                }

                if (name == null || blocks.ContainsKey(name))
                {
                    throw MissingAnchor("a unique pass name", "the pass shader");
                }

                blocks.Add(name, (index, end));
                index = end;
            }

            return blocks;
        }

        /// <summary>
        /// The line of the brace that closes the block opened at
        /// <paramref name="open"/>. Braces inside HLSL code do not count.
        /// </summary>
        private static int BlockEnd(string[] lines, int open)
        {
            var depth = 0;
            var inProgram = false;
            for (var index = open; index < lines.Length; index++)
            {
                var trimmed = lines[index].Trim();
                if (inProgram)
                {
                    inProgram = trimmed != "ENDHLSL" && trimmed != "ENDCG";
                    continue;
                }

                if (trimmed == "HLSLPROGRAM" || trimmed == "CGPROGRAM" ||
                    trimmed == "HLSLINCLUDE" || trimmed == "CGINCLUDE")
                {
                    inProgram = true;
                    continue;
                }

                foreach (var character in trimmed)
                {
                    if (character == '{')
                    {
                        depth++;
                    }
                    else if (character == '}')
                    {
                        depth--;
                        if (depth == 0)
                        {
                            return index;
                        }
                    }
                }
            }

            throw MissingAnchor("the end of a pass block", "the pass shader");
        }

        /// <summary>
        /// The pass block a <c>UsePass</c> line names, with its includes
        /// on the generated base, the generated pass files and lilToon's
        /// <c>Packages/</c> paths.
        /// </summary>
        private static List<string> PassBlock(
            string usePass,
            Row row,
            Dictionary<string, (int Start, int End)> passBlocks,
            string[] passLines,
            string includeFolder,
            MergeTableLayout layout)
        {
            var prefix = "UsePass \"" + row.PassName + "/";
            if (!usePass.StartsWith(prefix, StringComparison.Ordinal) ||
                !usePass.EndsWith("\"", StringComparison.Ordinal) ||
                !passBlocks.TryGetValue(
                    usePass.Substring(prefix.Length,
                        usePass.Length - prefix.Length - 1),
                    out var block))
            {
                throw MissingAnchor(usePass, "the pass shader");
            }

            var output = new List<string>();
            var pipeline = 0;
            var common = 0;
            var pass = 0;
            for (var index = block.Start; index <= block.End; index++)
            {
                var line = passLines[index];
                var trimmed = line.Trim();
                if (StageDirective.IsMatch(trimmed))
                {
                    throw MissingAnchor(
                        "a pass with vertex and fragment stages only",
                        "the pass shader");
                }

                var include = IncludeLine.Match(line);
                if (!include.Success)
                {
                    output.Add(line);
                    continue;
                }

                var lead = include.Groups["lead"].Value;
                var path = include.Groups["path"].Value;
                if (!path.StartsWith(IncludeFolderName + "/", StringComparison.Ordinal))
                {
                    output.Add(line);
                    continue;
                }

                var file = path.Substring(IncludeFolderName.Length + 1);
                if (file == PipelineFile)
                {
                    pipeline++;
                    output.Add(lead + "#include \"" + includeFolder + "/" + file + "\"");
                    output.Add(lead + "#include \"" + GeneratedPrefix + InputBaseFile + "\"");
                }
                else if (file == CommonFile)
                {
                    common++;
                    output.Add(lead + "#include \"" + includeFolder + "/" + file + "\"");
                    if (layout.ArrayTextures.Count > 0)
                    {
                        output.Add(lead + "#include \"" + TextureArraysFile + "\"");
                    }
                }
                else if (Array.IndexOf(PassFiles, file) >= 0)
                {
                    pass++;
                    output.Add(lead + "#include \"" + GeneratedPrefix + file + "\"");
                }
                else
                {
                    output.Add(lead + "#include \"" + includeFolder + "/" + file + "\"");
                }
            }

            if (pipeline != 1 || common != 1 || pass != 1)
            {
                throw MissingAnchor(
                    "the pipeline, common and pass includes of " + usePass,
                    "the pass shader");
            }

            return output;
        }

        // --- the generated includes --------------------------------------

        private static string IncludeText(Sources sources, string file)
        {
            if (!sources.IncludeTexts.TryGetValue(file, out var text))
            {
                throw MissingAnchor(file, "the include folder");
            }

            return text;
        }

        /// <summary>
        /// The input base: the attested base with the table texture
        /// declared after its include guard, and each table property
        /// turned into a static variable that <c>amuseLoadTable</c>
        /// reads from the table. A <c>#define</c> to the table read
        /// cannot stand in for the uniform, because lilToon assigns to
        /// some uniforms: <c>LIL_FORCE_SCENE_LIGHT</c> in
        /// <c>lil_common_macro.hlsl</c> writes <c>_AsUnlit</c>,
        /// <c>_LightMinLimit</c>, <c>_LightMaxLimit</c> and
        /// <c>_MonochromeLighting</c>. A static keeps that write, as the
        /// uniform did, for the rest of the stage. Each load sits in a
        /// macro next to its declaration, so it exists exactly when the
        /// declaration's conditions hold.
        /// </summary>
        private static string InputBase(string text, MergeTableLayout layout)
        {
            var lines = Lines(text).ToList();
            var guard = SingleLine(
                lines.ToArray(),
                line => line.Trim() == "#define LIL_INPUT_BASE_INCLUDED",
                "#define LIL_INPUT_BASE_INCLUDED", InputBaseFile);
            if (guard == 0 ||
                lines[guard - 1].Trim() != "#ifndef LIL_INPUT_BASE_INCLUDED")
            {
                throw MissingAnchor("#ifndef LIL_INPUT_BASE_INCLUDED", InputBaseFile);
            }

            var end = lines.FindLastIndex(line => line.Trim().Length > 0);
            if (end <= guard || lines[end].Trim() != "#endif")
            {
                throw MissingAnchor("the closing #endif", InputBaseFile);
            }

            var loads = new List<string>
            {
                string.Empty,
                "// AMUSE: reads every table property of the ID. The entry of every",
                "// vertex and fragment function calls it right after it sets the ID.",
                "void " + LoadFunction + "()",
                "{",
            };
            for (var column = 0; column < layout.Entries.Count; column++)
            {
                var entry = layout.Entries[column];
                var declaration = new Regex(
                    "^(?<lead>\\s*)(?<type>float4|float|int|uint|lilBool)\\s+" +
                    Regex.Escape(entry.Property) + "\\s*;\\s*$");
                var found = 0;
                var loadMacro = "AMUSE_LOAD" + entry.Property;
                for (var index = 0; index < lines.Count; index++)
                {
                    var match = declaration.Match(lines[index]);
                    if (!match.Success)
                    {
                        continue;
                    }

                    found++;
                    var lead = match.Groups["lead"].Value;
                    var type = match.Groups["type"].Value;
                    lines[index] = lead + "static " + type + " " +
                                   entry.Property + ";";
                    lines.Insert(index + 1,
                        lead + "#define " + loadMacro + " " + entry.Property +
                        " = " + TableRead(type, entry, column) + ";");
                    index++;
                }

                if (found == 0)
                {
                    throw new ArgumentException(
                        "The attested lilToon input base declares no" +
                        " uniform '" + entry.Property + "'.",
                        nameof(layout));
                }

                loads.Add("#if defined(" + loadMacro + ")");
                loads.Add("    " + loadMacro);
                loads.Add("#endif");
            }

            foreach (var property in layout.PerIdAnimated)
            {
                var loadMacro = "AMUSE_LOAD" + property;
                if (PerIdDeclarations(lines, property, layout.IdCount, loadMacro) == 0)
                {
                    throw new ArgumentException(
                        "The attested lilToon input base declares no" +
                        " uniform '" + property + "'.",
                        nameof(layout));
                }

                loads.Add("#if defined(" + loadMacro + ")");
                loads.Add("    " + loadMacro);
                loads.Add("#endif");
            }

            loads.Add("}");
            loads.Add(string.Empty);
            end = lines.FindLastIndex(line => line.Trim().Length > 0);
            lines.InsertRange(end, loads);

            var added = new List<string>
            {
                string.Empty,
                "// AMUSE: the per-ID table. Column c holds table entry c, row k holds ID k.",
                "Texture2D<float4> " + TableProperty + ";",
            };
            foreach (var property in layout.ArrayTextures)
            {
                // lilToon's own declaration of an array texture lands on
                // an unused name. The array declaration follows
                // lil_common.hlsl in the texture array include.
                added.Add("#define " + property + " amuseShadowed" + property);
            }

            lines.InsertRange(guard + 1, added);
            return string.Join("\n", lines);
        }

        private static string TableRead(
            string type,
            MergeTableEntry entry,
            int column)
        {
            var load = TableProperty + ".Load(int3(" + column + ", " +
                       IdVariable + ", 0))";
            if (!Fits(type, entry.Kind))
            {
                throw KindMismatch(entry, type);
            }

            if (type == "float4")
            {
                return "(" + load + ")";
            }

            // Unity truncates a float value toward zero for an integer
            // uniform, as the cast does.
            switch (type)
            {
                case "float":
                    return "(" + load + ".x)";
                case "int":
                    return "((int)" + load + ".x)";
                default:
                    return "((uint)" + load + ".x)";
            }
        }

        private static ArgumentException KindMismatch(
            MergeTableEntry entry,
            string type)
        {
            return new ArgumentException(
                "The table entry '" + entry.Property + "' is a " +
                entry.Kind + " value, but lilToon declares a " + type + ".",
                "layout");
        }

        // --- per-ID animated uniforms ------------------------------------

        /// <summary>
        /// The name of the per-ID uniform of <paramref name="property"/>
        /// for one ID, for example <c>_Color_AmuseId1</c>. The merge
        /// write fills it, and the curve rewrite animates it.
        /// </summary>
        internal static string PerIdName(string property, int id)
        {
            if (string.IsNullOrEmpty(property))
            {
                throw new ArgumentException(
                    "A per-ID uniform needs a property name.", nameof(property));
            }

            if (id < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(id), id, "An ID is not negative.");
            }

            return property + PerIdSuffix +
                   id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Turns every input base declaration of the property into a
        /// static of its declared type, declares one uniform of that
        /// type per ID right after it, and defines
        /// <paramref name="loadMacro"/> next to it, which sets the
        /// static to the uniform of <c>amuseMaterialId</c>. Returns the
        /// number of declarations.
        /// </summary>
        private static int PerIdDeclarations(
            List<string> lines,
            string property,
            int idCount,
            string loadMacro)
        {
            var declaration = new Regex(
                "^(?<lead>\\s*)(?<type>float4|float|int|uint|lilBool)\\s+" +
                Regex.Escape(property) + "\\s*;\\s*$");
            var selected = PerIdName(property, 0);
            for (var id = 1; id < idCount; id++)
            {
                selected = "(" + IdVariable + " == " + id + "u ? " +
                           PerIdName(property, id) + " : " + selected + ")";
            }

            var found = 0;
            for (var index = 0; index < lines.Count; index++)
            {
                var match = declaration.Match(lines[index]);
                if (!match.Success)
                {
                    continue;
                }

                found++;
                var lead = match.Groups["lead"].Value;
                var type = match.Groups["type"].Value;
                lines[index] = lead + "static " + type + " " + property + ";";
                var added = new List<string>();
                for (var id = 0; id < idCount; id++)
                {
                    added.Add(lead + type + " " + PerIdName(property, id) + ";");
                }

                added.Add(lead + "#define " + loadMacro + " " + property + " = " +
                          selected + ";");
                lines.InsertRange(index + 1, added);
                index += added.Count;
            }

            return found;
        }

        /// <summary>
        /// The only line of the row that declares the property as a
        /// number (a float, a range, an int, a color or a vector), or
        /// -1 when no line or more than one line does.
        /// </summary>
        private static int PerIdPropertyLine(string[] rowLines, string property)
        {
            var declaration = PerIdPropertyPattern(property);
            var found = -1;
            for (var index = 0; index < rowLines.Length; index++)
            {
                if (!declaration.IsMatch(rowLines[index]))
                {
                    continue;
                }

                if (found >= 0)
                {
                    return -1;
                }

                found = index;
            }

            return found;
        }

        private static Regex PerIdPropertyPattern(string property)
        {
            return new Regex(
                "^(?<lead>.*?)(?<![\\w])" + Regex.Escape(property) +
                "\\s*\\(\\s*\"[^\"]*\"\\s*,\\s*" +
                "(?<type>Range\\s*\\([^)]*\\)|Float|Int|Integer|Color|Vector)" +
                "\\s*\\)\\s*=\\s*(?<default>\\S.*?)\\s*$");
        }

        /// <summary>
        /// The generated copies of the pass files, the appdata file and
        /// the vertex file, with their includes on the copies and on
        /// lilToon's <c>Packages/</c> paths.
        /// </summary>
        private static IEnumerable<(string Name, string Text)> Copies(
            Sources sources,
            string includeFolder)
        {
            var rewritten = new HashSet<(string, string)>();
            var copies = new List<(string, string)>();
            foreach (var file in CopiedFiles)
            {
                var lines = Lines(IncludeText(sources, file));
                for (var index = 0; index < lines.Length; index++)
                {
                    var include = IncludeLine.Match(lines[index]);
                    if (!include.Success)
                    {
                        continue;
                    }

                    var path = include.Groups["path"].Value;
                    if (path.StartsWith("Packages/", StringComparison.Ordinal) ||
                        path.StartsWith("Assets/", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var copied = Array.IndexOf(CopiedFiles, path) >= 0;
                    if (copied)
                    {
                        rewritten.Add((file, path));
                    }

                    var target = copied
                        ? GeneratedPrefix + path
                        : includeFolder + "/" + path;

                    lines[index] = include.Groups["lead"].Value +
                        "#include \"" + target + "\"" +
                        include.Groups["tail"].Value;
                }

                if (file == AppdataFile)
                {
                    WidenUv0(lines);
                }
                else if (file == VertexFile)
                {
                    lines = VertexEntry(lines);
                }
                else if (Array.IndexOf(FragmentFiles, file) >= 0)
                {
                    lines = FragmentEntries(lines, file);
                }

                copies.Add((file, string.Join("\n", lines)));
            }

            foreach (var required in RequiredCopyIncludes)
            {
                if (!rewritten.Contains(required))
                {
                    throw MissingAnchor(
                        "#include \"" + required.Include + "\"", required.File);
                }
            }

            return copies;
        }

        /// <summary>
        /// UV0 becomes four components in <c>struct appdata</c> and in
        /// <c>struct appdataCopy</c>, the copy lilToon converts to and
        /// from, so a conversion keeps UV0.zw.
        /// </summary>
        private static void WidenUv0(string[] lines)
        {
            foreach (var structName in new[] { "appdata", "appdataCopy" })
            {
                var structStart = SingleLine(
                    lines, line => line.Trim() == "struct " + structName,
                    "struct " + structName, AppdataFile);
                if (!WidenUv0Member(lines, structStart))
                {
                    throw MissingAnchor(
                        "float2 uv0 : TEXCOORD0; in struct " + structName,
                        AppdataFile);
                }
            }
        }

        private static bool WidenUv0Member(string[] lines, int structStart)
        {
            var uv0 = new Regex(@"^(?<lead>\s*)float2(?<rest>\s+uv0\s*:\s*TEXCOORD0;\s*)$");
            for (var index = structStart + 1; index < lines.Length; index++)
            {
                if (lines[index].Trim() == "};")
                {
                    return false;
                }

                var match = uv0.Match(lines[index]);
                if (match.Success)
                {
                    lines[index] = match.Groups["lead"].Value + "float4" +
                                   match.Groups["rest"].Value;
                    return true;
                }
            }

            return false;
        }

        private static string[] VertexEntry(string[] lines)
        {
            var signature = SingleLine(
                lines, line => line.Trim() == "LIL_V2F_TYPE vert(appdata input)",
                "LIL_V2F_TYPE vert(appdata input)", VertexFile);
            if (signature + 1 >= lines.Length || lines[signature + 1].Trim() != "{")
            {
                throw MissingAnchor("the vertex function body", VertexFile);
            }

            var output = lines.ToList();
            output.Insert(signature + 2,
                Indent(lines[signature + 1]) + "    " + IdVariable + " = (uint)input.uv0.z; " + LoadFunction + "();");
            return output.ToArray();
        }

        private static string[] FragmentEntries(string[] lines, string file)
        {
            var output = new List<string>();
            var found = 0;
            for (var index = 0; index < lines.Length; index++)
            {
                output.Add(lines[index]);
                if (!FragmentSignature.IsMatch(lines[index]))
                {
                    continue;
                }

                if (index + 1 >= lines.Length || lines[index + 1].Trim() != "{")
                {
                    throw MissingAnchor("the fragment function body", file);
                }

                index++;
                output.Add(lines[index]);
                output.Add(Indent(lines[index]) + "    " + IdVariable +
                           " = input." + IdMember + "; " + LoadFunction + "();");
                found++;
            }

            if (found == 0)
            {
                throw MissingAnchor("frag(v2f input ...) : SV_Target", file);
            }

            return output.ToArray();
        }

        // --- texture arrays ----------------------------------------------

        /// <summary>
        /// The line of the row's Properties block that declares the
        /// property as a 2D texture, or -1.
        /// </summary>
        private static int ArrayPropertyLine(string[] rowLines, string property)
        {
            var declaration = ArrayPropertyPattern(property);
            var found = -1;
            for (var index = 0; index < rowLines.Length; index++)
            {
                if (!declaration.IsMatch(rowLines[index]))
                {
                    continue;
                }

                if (found >= 0)
                {
                    return -1;
                }

                found = index;
            }

            return found;
        }

        private static Regex ArrayPropertyPattern(string property)
        {
            return new Regex(
                "^(?<lead>.*?)(?<![\\w])" + Regex.Escape(property) +
                "\\s*\\(\\s*\"(?<display>[^\"]*)\"\\s*,\\s*2D\\s*\\)\\s*=\\s*\"[^\"]*\"\\s*\\{\\s*\\}\\s*$");
        }

        private static string ArrayPropertyText(string line, string property)
        {
            var match = ArrayPropertyPattern(property).Match(line);
            return match.Groups["lead"].Value + property + " (\"" +
                   match.Groups["display"].Value + "\", 2DArray) = \"\" {}";
        }

        /// <summary>
        /// Whether lilToon declares the texture once in
        /// <c>lil_common_input.hlsl</c> and reads it nowhere else than as
        /// the texture of a sampling macro in a file outside the include
        /// closure of <c>lil_common.hlsl</c>.
        /// </summary>
        private static bool IsArraySampledOnly(Sources sources, string property)
        {
            var token = new Regex("(?<![\\w])" + Regex.Escape(property) + "(?![\\w])");
            var sampled = new Regex(
                "(?:" + string.Join("|", ArraySamplingMacros) + ")\\s*\\(\\s*$");
            var closure = CommonClosure(sources);
            var declarations = 0;
            foreach (var pair in sources.IncludeTexts)
            {
                foreach (Match match in token.Matches(pair.Value))
                {
                    var lineStart = pair.Value.LastIndexOf('\n', match.Index) + 1;
                    var lineEnd = pair.Value.IndexOf('\n', match.Index);
                    var line = pair.Value.Substring(
                        lineStart,
                        (lineEnd < 0 ? pair.Value.Length : lineEnd) - lineStart);
                    if (pair.Key == "lil_common_input.hlsl" &&
                        line.Trim() == "TEXTURE2D(" + property + ");")
                    {
                        declarations++;
                        continue;
                    }

                    var before = pair.Value.Substring(
                        lineStart, match.Index - lineStart);
                    var after = pair.Value.Substring(match.Index + match.Length);
                    if (closure.Contains(pair.Key) ||
                        !sampled.IsMatch(before) ||
                        !Regex.IsMatch(after, "^\\s*,"))
                    {
                        return false;
                    }
                }
            }

            return declarations == 1;
        }

        /// <summary>
        /// The include files that <c>lil_pipeline_brp.hlsl</c> and
        /// <c>lil_common.hlsl</c> reach through their includes, by path
        /// relative to the include folder.
        /// </summary>
        private static HashSet<string> CommonClosure(Sources sources)
        {
            var closure = new HashSet<string>(StringComparer.Ordinal);
            var pending = new Stack<string>(CommonClosureRoots);
            while (pending.Count > 0)
            {
                var file = pending.Pop();
                if (!closure.Add(file) ||
                    !sources.IncludeTexts.TryGetValue(file, out var text))
                {
                    continue;
                }

                var folder = file.Contains("/")
                    ? file.Substring(0, file.LastIndexOf('/') + 1)
                    : string.Empty;
                foreach (var line in Lines(text))
                {
                    var include = IncludeLine.Match(line);
                    if (include.Success)
                    {
                        pending.Push(folder + include.Groups["path"].Value);
                    }
                }
            }

            return closure;
        }

        /// <summary>
        /// The array declarations, after <c>lil_common.hlsl</c>, and the
        /// sampling macros on overloads that read layer
        /// <c>amuseMaterialId</c> of an array and sample a plain 2D
        /// texture exactly as lilToon's macro does.
        /// </summary>
        private static string TextureArrays(MergeTableLayout layout)
        {
            var lines = new List<string>
            {
                "#ifndef AMUSE_TEXTURE_ARRAYS_INCLUDED",
                "#define AMUSE_TEXTURE_ARRAYS_INCLUDED",
                "// AMUSE: textures with one layer per material ID.",
            };
            foreach (var property in layout.ArrayTextures)
            {
                lines.Add("#undef " + property);
                lines.Add("TEXTURE2D_ARRAY(" + property + ");");
            }

            lines.AddRange(new[]
            {
                "float4 amuseSample2D(Texture2D tex, SamplerState samp, float2 uv) { return tex.Sample(samp, uv); }",
                "float4 amuseSample2D(Texture2DArray tex, SamplerState samp, float2 uv) { return tex.Sample(samp, float3(uv, " + IdVariable + ")); }",
                "float4 amuseSample2DLod(Texture2D tex, SamplerState samp, float2 uv, float lod) { return tex.SampleLevel(samp, uv, lod); }",
                "float4 amuseSample2DLod(Texture2DArray tex, SamplerState samp, float2 uv, float lod) { return tex.SampleLevel(samp, float3(uv, " + IdVariable + "), lod); }",
                "float4 amuseSample2DBias(Texture2D tex, SamplerState samp, float2 uv, float bias) { return tex.SampleBias(samp, uv, bias); }",
                "float4 amuseSample2DBias(Texture2DArray tex, SamplerState samp, float2 uv, float bias) { return tex.SampleBias(samp, float3(uv, " + IdVariable + "), bias); }",
                "float4 amuseSample2DGrad(Texture2D tex, SamplerState samp, float2 uv, float2 dx, float2 dy) { return tex.SampleGrad(samp, uv, dx, dy); }",
                "float4 amuseSample2DGrad(Texture2DArray tex, SamplerState samp, float2 uv, float2 dx, float2 dy) { return tex.SampleGrad(samp, float3(uv, " + IdVariable + "), dx, dy); }",
                "#undef LIL_SAMPLE_2D",
                "#define LIL_SAMPLE_2D(tex,samp,uv) amuseSample2D(tex,samp,uv)",
                "#undef LIL_SAMPLE_2D_ST",
                "#define LIL_SAMPLE_2D_ST(tex,samp,uv) amuseSample2D(tex,samp,uv*tex##_ST.xy+tex##_ST.zw)",
                "#undef LIL_SAMPLE_2D_LOD",
                "#define LIL_SAMPLE_2D_LOD(tex,samp,uv,lod) amuseSample2DLod(tex,samp,uv,lod)",
                "#undef LIL_SAMPLE_2D_BIAS",
                "#define LIL_SAMPLE_2D_BIAS(tex,samp,uv,bias) amuseSample2DBias(tex,samp,uv,bias)",
                "#undef LIL_SAMPLE_2D_GRAD",
                "#define LIL_SAMPLE_2D_GRAD(tex,samp,uv,dx,dy) amuseSample2DGrad(tex,samp,uv,dx,dy)",
                "#endif",
            });
            return string.Join("\n", lines) + "\n";
        }

        // --- text helpers -------------------------------------------------

        private static string[] Lines(string text)
        {
            return NormalizedSourceHash.NormalizeText(text).Split('\n');
        }

        private static string Indent(string line)
        {
            return line.Substring(0, line.Length - line.TrimStart().Length);
        }

        /// <summary>The index of the one line that matches, or a throw.</summary>
        private static int SingleLine(
            string[] lines,
            Func<string, bool> predicate,
            string anchor,
            string where)
        {
            var found = -1;
            for (var index = 0; index < lines.Length; index++)
            {
                if (!predicate(lines[index]))
                {
                    continue;
                }

                if (found >= 0)
                {
                    throw MissingAnchor("a single " + anchor, where);
                }

                found = index;
            }

            if (found < 0)
            {
                throw MissingAnchor(anchor, where);
            }

            return found;
        }

        private static InvalidOperationException MissingAnchor(
            string anchor,
            string where)
        {
            return new InvalidOperationException(
                "The anchor '" + anchor + "' is missing in " + where +
                ", so no merge shader is generated.");
        }
    }
}
