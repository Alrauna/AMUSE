using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Alrauna.Amuse.Editor.Core.Atlas;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.ShaderSupport;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Semantics.LilToon
{
    internal static class LilToonSurfaceShader
    {
        private const string Frag = "lil_common_frag.hlsl";
        private static readonly string[] Copies = { "lil_pass_forward.hlsl", "lil_pass_forward_normal.hlsl",
            "lil_pass_shadowcaster.hlsl", "lil_pass_meta.hlsl", Frag };
        private static readonly Regex IncludeLine = new Regex(
            "^(?<lead>\\s*)#include\\s+\"(?<path>[^\"]+)\"(?<tail>\\s*)$",
            RegexOptions.Compiled);

        private static readonly Regex StageDirective = new Regex(
            @"^#pragma\s+(?:geometry|hull|domain)\b",
            RegexOptions.Compiled);

        internal static bool TryGenerate(Material material, SurfaceChanges changes, out MergeShaderSource source,
            out string detail, ParameterLayout parameters = null) => TryGenerate(material, changes,
                parameters == null ? null : new SurfaceProgramLayout(parameters), out source, out detail);

        internal static bool TryGenerate(Material material, SurfaceChanges changes, SurfaceProgramLayout parameters,
            out MergeShaderSource source, out string detail)
        {
            detail = SurfaceProgram.Refusal;
            source = null;
            if (!LilToonNative.Admits(material, out var evidence) ||
                SurfaceRecipe.Routed(changes, SurfaceRecipe.Shadow) && !LilToonNative.SurfaceInput(material, evidence, SurfaceRecipe.Shadow) ||
                SurfaceRecipe.Routed(changes, SurfaceRecipe.Backlight) && !LilToonNative.SurfaceInput(material, evidence, SurfaceRecipe.Backlight))
                return false;
            var rowPath = AssetDatabase.GetAssetPath(material.shader);
            var passPath = AssetDatabase.GUIDToAssetPath(evidence.PassShaderGuid);
            if (Path.GetDirectoryName(rowPath) != Path.GetDirectoryName(passPath)) return false;
            var folder = Path.GetDirectoryName(rowPath).Replace('\\', '/');
            var license = Path.Combine(folder, "..", "LICENSE");
            if (!File.Exists(license) || !File.Exists(rowPath) || !File.Exists(passPath)) return false;
            var notice = File.ReadAllText(license);
            if (!notice.Contains("MIT License") || !notice.Contains("lilxyzw")) return false;
            notice = "// " + notice.Replace("\n", "\n// ") + "\n";
            var rowText = File.ReadAllText(rowPath);
            var passText = File.ReadAllText(passPath);
            var root = Path.GetDirectoryName(Application.dataPath);
            var absolute = Path.GetFullPath(folder);
            var inputs = new Dictionary<string, string>(StringComparer.Ordinal);
            var tree = LilToonIncludeTree.Enumerate(Path.Combine(absolute, "Includes"), path =>
            {
                var text = File.ReadAllText(path);
                inputs[Path.GetFullPath(path)] = text;
                return text;
            }, NormalizedSourceHash.Compute);
            if (LilToonSourceAttestation.ComputeIncludeTreeDigest(tree.Files) != evidence.IncludeTreeDigest ||
                !HasCanonicalDigest(rowText, absolute, root, tree, evidence.ShaderCanonicalDigest) ||
                !HasCanonicalDigest(passText, absolute, root, tree, evidence.PassCanonicalDigest) ||
                !new HashSet<string>(evidence.CompiledFeatures).SetEquals(LilToonSourceAttestation.ScanCompiledFeatures(passText)))
                return false;

            var includes = new Dictionary<string, string>(StringComparer.Ordinal);
            bool wide = parameters?.Address == ParameterAddress.Uv0Z;
            var copies = wide ? Copies.Concat(new[] { "lil_common_appdata.hlsl", "lil_common_vert.hlsl" }).ToArray() : Copies;
            foreach (string file in copies)
            {
                if (!inputs.TryGetValue(Path.GetFullPath(Path.Combine(absolute, "Includes", file)), out var text)) return false;
                var lines = Lines(text);
                for (int i = 0; i < lines.Length; ++i) lines[i] = Redirect(lines[i]);
                if (parameters != null && file == Frag)
                {
                    Images(lines, parameters);
                    ParameterProgram.Substitute(lines, parameters, false, LilToonParameters.Reads);
                }
                var copy = string.Join("\n", lines);
                if (parameters != null) copy = Map(copy, file, parameters);
                if (file == Frag && changes != 0) copy = Fragment(copy, changes);
                includes.Add("amuse_" + file, notice + copy);
            }
            var row = Lines(rowText);
            var pass = Lines(passText);
            var split = SingleLine(pass, l => l.Trim() == "SubShader", "SubShader", passPath);
            var blocks = PassBlocks(pass, split);
            var props = SingleLine(row, l => l.Trim() == "Properties", "Properties", rowPath);
            var sub = SingleLine(row, l => l.Trim() == "SubShader", "SubShader", rowPath);
            var inspector = SingleLine(row, l => l.Trim() == "CustomEditor \"lilToon.lilToonInspector\"", "inspector", rowPath);
            var output = new List<string> { MergeShaderSource.TemplateNameLine, notice };
            const string prefix = "UsePass \"Hidden/ltspass_opaque/";
            int expanded = 0;
            for (int i = 1; i < row.Length; i++)
            {
                var line = row[i].Trim();
                if (i == inspector) continue;
                if (i == sub) output.AddRange(IncludeBlock(pass, 0, split, passPath));
                if (line.StartsWith("UsePass ", StringComparison.Ordinal))
                {
                    if (!line.StartsWith(prefix, StringComparison.Ordinal) || !line.EndsWith("\"", StringComparison.Ordinal) ||
                        !blocks.TryGetValue(line.Substring(prefix.Length, line.Length - prefix.Length - 1), out var block))
                        throw MissingAnchor(line, passPath);
                    for (int j = block.Start; j <= block.End; ++j)
                    {
                        if (StageDirective.IsMatch(pass[j].Trim())) throw MissingAnchor("vertex and fragment only", passPath);
                        output.Add(Redirect(pass[j]));
                    }
                    ++expanded;
                    continue;
                }
                output.Add(row[i]);
                if (i == props + 1)
                {
                    if (changes != 0) output.Add(SurfaceProgram.Properties(changes));
                    if (parameters != null) output.Add(ParameterProgram.Properties(parameters));
                }
                // Keep the captured defines in the actual pass prologue, not a reference
                // to a mutable global feature setting or a regenerated pass shader.
                if (i == sub + 2) output.AddRange(IncludeBlock(pass, split, pass.Length, passPath));
            }
            if (expanded != 4) throw MissingAnchor("four opaque passes", rowPath);
            source = new MergeShaderSource(string.Join("\n", output), includes, material.shader.name);
            detail = null;
            return true;

            string Redirect(string line)
            {
                var match = IncludeLine.Match(line);
                if (!match.Success) return line;
                var path = match.Groups["path"].Value;
                var file = path.StartsWith("Includes/", StringComparison.Ordinal) ? path.Substring(9) : path;
                if (!file.StartsWith("lil_", StringComparison.Ordinal)) return line;
                var target = Array.IndexOf(copies, file) < 0 ? folder + "/Includes/" + file : "amuse_" + file;
                return match.Groups["lead"].Value + "#include \"" + target + "\"";
            }
        }

        private static void Images(string[] lines, SurfaceProgramLayout program)
        {
            foreach (var role in program.Routes)
            {
                switch (role)
                {
                    case SurfaceImageRole.Main:
                        // The opaque shadow caster has no color lookup. Forward and Meta own these two sites.
                        lines[311] = SurfaceProgram.Replace(lines[311],
                            "LIL_SAMPLE_2D_POM(_MainTex, sampler_MainTex, fd.uvMain, fd.ddxMain, fd.ddyMain)",
                            ParameterProgram.Sample(program,role,"fd.uvMain","sampler_MainTex",mainGradients:true),1);
                        Replace(349,"LIL_SAMPLE_2D(_MainTex, sampler_MainTex, fd.uvMain)","sampler_MainTex");
                        break;
                    case SurfaceImageRole.Normal:
                        Replace(569, "LIL_SAMPLE_2D_ST(_BumpMap, sampler_MainTex, fd.uvMain)", "sampler_MainTex");
                        break;
                    case SurfaceImageRole.MatCapBlend:
                        Replace(1557, "LIL_SAMPLE_2D_ST(_MatCapBlendMask, samp, fd.uvMain)", "samp");
                        break;
                    case SurfaceImageRole.Emission:
                        Replace(1831, "LIL_GET_EMITEX(_EmissionMap, _EmissionMapParaTex)", null);
                        Replace(1833, "LIL_SAMPLE_2D_ST(_EmissionMap, sampler_EmissionMap, _EmissionMapParaTex)", null);
                        break;
                    case SurfaceImageRole.EmissionBlend:
                        Replace(1839, "LIL_GET_EMIMASK(_EmissionBlendMask, fd.uv0)", "samp");
                        Replace(1841, "LIL_SAMPLE_2D_ST(_EmissionBlendMask, samp, fd.uvMain)", "samp");
                        break;
                    default: throw new InvalidOperationException("Unknown lilToon image site.");
                }
                void Replace(int site, string expression, string sampler) => lines[site - 1] = SurfaceProgram.Replace(
                    lines[site - 1], expression, ParameterProgram.Sample(program, role, program.Routes.Contains(SurfaceImageRole.Main) ? "fd.uvMain" : "fd.uv0", sampler), 1);
            }
        }

        private static string Map(string text, string file, SurfaceProgramLayout layout)
        {
            if (file == Frag) return ParameterProgram.Declarations(layout) + text;
            if (file == "lil_common_appdata.hlsl")
                return SurfaceProgram.Replace(text, "float2 uv0          : TEXCOORD0;", "float3 uv0          : TEXCOORD0;", 2);
            if (file == "lil_common_vert.hlsl")
            {
                text = SurfaceProgram.Replace(text, "input.uv0,", "input.uv0.xy,", 2);
                return SurfaceProgram.Replace(text, "input.uv0;", "input.uv0.xy;", 2);
            }
            if (file != "lil_pass_forward_normal.hlsl" && file != "lil_pass_meta.hlsl") return text;
            if (file == "lil_pass_meta.hlsl" && layout.Routes.Count == 0 && layout.Animation == null && (layout.Table == null ||
                !layout.Table.Lanes.Any(l => l.Field.Name == "_Color" || l.Field.Name.StartsWith("_Emission", StringComparison.Ordinal)))) return text;
            if (layout.Address == ParameterAddress.Uv0Z)
                text = "#define LIL_CUSTOM_V2F_MEMBER(id0,id1,id2,id3,id4,id5,id6,id7) nointerpolation uint amuseRow : TEXCOORD##id0;\n" +
                    "#define LIL_CUSTOM_VERT_COPY LIL_V2F_OUT_BASE.amuseRow = (uint)input.uv0.z;\n" + text;
            const string unpack = "OVERRIDE_UNPACK_V2F";
            return SurfaceProgram.Replace(text, unpack, unpack + ParameterProgram.Load(layout, "fd.uv0", "input.amuseRow"), 1);
        }

        private static string Fragment(string text, SurfaceChanges changes)
        {
            string declarations = SurfaceProgram.Vectors + "\n";
            if ((changes & SurfaceChanges.ShadowInput) != 0)
            {
                declarations += "TEXTURE2D(_AmuseShadowB);\n";
                const string read = "_ShadowStrengthMask, lil_sampler_linear_repeat, fd.uvMain";
                const string grad = ", max(fd.ddxMain, _ShadowStrengthMaskLOD), max(fd.ddyMain, _ShadowStrengthMaskLOD)";
                text = SurfaceProgram.Replace(text, "LIL_SAMPLE_2D(" + read + ")",
                    SurfaceProgram.Select("fd.uvMain", (side, uv) => "LIL_SAMPLE_2D(" + Mask(side) + ", lil_sampler_linear_repeat, " + uv + ")"), 1);
                text = SurfaceProgram.Replace(text, "LIL_SAMPLE_2D_GRAD(" + read + grad + ")",
                    SurfaceProgram.Select("fd.uvMain", (side, uv) => "LIL_SAMPLE_2D_GRAD(" + Mask(side) +
                        ", lil_sampler_linear_repeat, " + uv + ", max(fd.ddxMain * _AmuseInverse" + side +
                        ".xy, _ShadowStrengthMaskLOD), max(fd.ddyMain * _AmuseInverse" + side + ".xy, _ShadowStrengthMaskLOD))"), 2);
            }
            if ((changes & SurfaceChanges.BacklightInput) != 0)
            {
                declarations += "TEXTURE2D(_AmuseBacklightB); float4 _AmuseBacklightB_ST;\n";
                text = SurfaceProgram.Replace(text, "LIL_SAMPLE_2D_ST(_BacklightColorTex, samp, fd.uvMain)",
                    SurfaceProgram.Select("fd.uvMain", (side, uv) => "LIL_SAMPLE_2D_ST(" +
                        (side == "A" ? SurfaceRecipe.Backlight : SurfaceProgram.LightB) + ", samp, " + uv + ")"), 1);
            }
            return declarations + text;

            string Mask(string side) => side == "A" ? SurfaceRecipe.Shadow : SurfaceProgram.MaskB;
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

        private static string[] Lines(string text)
        {
            return NormalizedSourceHash.NormalizeText(text).Split('\n');
        }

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
