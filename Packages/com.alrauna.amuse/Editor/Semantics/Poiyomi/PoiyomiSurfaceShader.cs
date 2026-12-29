using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Alrauna.Amuse.Editor.Core.Atlas;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.ShaderSupport;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Semantics.Poiyomi
{
    internal static class PoiyomiSurfaceShader
    {
        private static readonly string[] Markers =
            { "shader_is_using_thry_editor", "_ShaderOptimizerEnabled", "_ForgotToLockMaterial" };

        internal static bool TryGenerate(Material material, SurfaceChanges changes, out MergeShaderSource source,
            out string detail, ParameterLayout parameters = null) => TryGenerate(material, changes,
                parameters == null ? null : new SurfaceProgramLayout(parameters), out source, out detail);

        internal static bool TryGenerate(Material material, SurfaceChanges changes, SurfaceProgramLayout parameters,
            out MergeShaderSource source, out string detail)
        {
            detail = SurfaceProgram.Refusal;
            source = null;
            if (!(parameters?.Outlined == true ? PoiyomiOutline.Admits(material) : PoiyomiNative.Surface(material)) || !PoiyomiSourceAttestation.TryAttestMaterial(material, out var row) ||
                SurfaceRecipe.Routed(changes, SurfaceRecipe.Shadow) && !PoiyomiNative.SurfaceInput(material, SurfaceRecipe.Shadow) ||
                SurfaceRecipe.Routed(changes, SurfaceRecipe.Backlight) && !PoiyomiNative.SurfaceInput(material, SurfaceRecipe.Backlight))
                return false;
            var path = AssetDatabase.GetAssetPath(material.shader);
            var package = UnityEditor.PackageManager.PackageInfo.FindForAssetPath(path);
            if (package == null) return false;
            var license = Path.Combine(package.resolvedPath, "LICENSE.txt");
            if (!File.Exists(license) || !File.Exists(path)) return false;
            var notice = File.ReadAllText(license);
            if (!notice.Contains("MIT License") || !notice.Contains("Poiyomi")) return false;
            var text = File.ReadAllText(path);
            if (PoiyomiSourceAttestation.ComputeNormalizedSourceHash(text) != row.NormalizedSourceHash) return false;
            var lines = NormalizedSourceHash.NormalizeText(text).Split('\n');
            if (lines[0] != "Shader \"" + material.shader.name + "\"" || lines[2].Trim() != "Properties" ||
                lines[3].Trim() != "{") throw new InvalidOperationException("The Poiyomi shader header changed.");
            lines[0] = MergeShaderSource.TemplateNameLine;
            lines[3] += "\n// " + notice.Replace("\n", "\n// ") + "\n";
            if (changes != 0) lines[3] += SurfaceProgram.Properties(changes);
            if (parameters != null) lines[3] += ParameterProgram.Properties(parameters);
            var active = new HashSet<string>(material.shaderKeywords, StringComparer.Ordinal);
            var frozen = new HashSet<string>(StringComparer.Ordinal);
            var removed = new HashSet<string>();
            int programs = 0, inspector = 0, pipeline = 0;
            for (int i = 4; i < lines.Length; i++)
            {
                var line = lines[i].Trim();
                if (line == "CGPROGRAM") ++programs;
                if (line == "#define POI_PIPE POI_BIRP") ++pipeline;
                if (line.StartsWith("#include ", StringComparison.Ordinal) && line != "#include \"UnityCG.cginc\"" &&
                    line != "#include \"AutoLight.cginc\"" && !line.StartsWith("#include \"Packages/com.unity.render-pipelines.universal/",
                        StringComparison.Ordinal)) return false;
                if (line == "CustomEditor \"Thry.ShaderEditor\"")
                {
                    inspector++;
                    lines[i] = string.Empty;
                }
                foreach (var marker in Markers)
                {
                    if (!line.Contains(marker)) continue;
                    if (programs != 0 || !line.Contains(marker + " (") || !removed.Add(marker))
                        throw new InvalidOperationException("An optimizer marker became a shader input.");
                    lines[i] = string.Empty;
                }
                if (!line.StartsWith("#pragma shader_feature", StringComparison.Ordinal)) continue;
                var tokens = line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                string enabled = null;
                for (int t = 2; t < tokens.Length; t++)
                {
                    if (!active.Contains(tokens[t])) continue;
                    if (enabled != null) return false;
                    enabled = tokens[t];
                    frozen.Add(enabled);
                }
                // A keyword set without a blank variant defaults to its first member.
                if (enabled == null && tokens.Length > 3 && !tokens.Contains("_") && !tokens.Contains("__")) enabled = tokens[2];
                lines[i] = enabled == null ? string.Empty : "#define " + enabled + " 1";
            }
            if (programs != 5 || inspector != 1 || pipeline != 1 || removed.Count != Markers.Length)
                throw new InvalidOperationException("The reviewed Poiyomi pass structure changed.");
            if (parameters != null) Map(lines, parameters, active.Contains("_RIMSTYLE_LILTOON"),
                row.NormalizedSourceHash == PoiyomiSourceAttestation.TenZero33MainNormalizedSourceHash);
            text = string.Join("\n", lines);
            bool declared = false;
            Route(SurfaceRecipe.Shadow, SurfaceProgram.MaskB);
            Route(SurfaceRecipe.Backlight, SurfaceProgram.LightB);
            source = new MergeShaderSource(text, new Dictionary<string, string>(), material.shader.name, frozen);
            detail = null;
            return true;

            void Route(string property, string other)
            {
                if (!SurfaceRecipe.Routed(changes, property)) return;
                string declaration = "Texture2D " + property + ";";
                text = SurfaceProgram.Replace(text, declaration, declaration + "\n" +
                    (declared ? "" : SurfaceProgram.Vectors + "\n") + "Texture2D " + other + "; float4 " + other + "_ST;", 3);
                declared = true;
                string Read(string texture, string uv) => "POI2D_SAMPLER_PAN(" + texture + ", _MainTex, poiUV(" + uv +
                    ", " + texture + "_ST), " + property + "Pan)";
                var coords = "poiMesh.uv[" + property + "UV]";
                text = SurfaceProgram.Replace(text, Read(property, coords), SurfaceProgram.Select(coords,
                    (side, uv) => Read(side == "A" ? property : other, uv)), 3);
            }
        }

        // The existing sites are one-based lines of the attested 10.0.32 Main shader.
        // All 194 targets have identical text in 10.0.33. Only their positions moved.
        private static class Patch33
        {
            internal static readonly IReadOnlyDictionary<string, int[]> Reads = PoiyomiParameters.Reads
                .ToDictionary(pair => pair.Key, pair => Array.ConvertAll(pair.Value, Line), StringComparer.Ordinal);

            internal static int Line(int site) => site + (site switch
            {
                8805 => 59,
                >= 11139 and <= 11162 => 64,
                >= 12347 and <= 16307 => 66,
                >= 24456 and <= 24479 => 88,
                25713 => 90,
                >= 28170 and <= 40685 => 94,
                >= 41330 and <= 41864 => 113,
                >= 47353 and <= 47376 => 118,
                48610 => 120,
                >= 51067 and <= 60777 => 124,
                >= 61408 and <= 61787 => 143,
                >= 67553 and <= 67576 => 165,
                >= 68785 and <= 68810 => 167,
                >= 71034 and <= 77052 => 171,
                77824 => 190,
                >= 79909 and <= 79932 => 195,
                >= 81151 and <= 84836 => 197,
                _ => throw new InvalidOperationException("Unreviewed Poiyomi 10.0.33 site: " + site),
            });
        }

        private static void Map(string[] lines, SurfaceProgramLayout layout, bool lilRim, bool patch33)
        {
            int Line(int site) => patch33 ? Patch33.Line(site) : site;
            var touched = new HashSet<int>();
            foreach (var role in layout.Routes)
            {
                switch (role)
                {
                    case SurfaceImageRole.Normal:
                        Replace(role, "POI2D_SAMPLER_PAN_STOCHASTIC(_BumpMap, _MainTex, poiUV(poiMesh.uv[_BumpMapUV].xy, _BumpMap_ST), _BumpMapPan, _BumpMapStochastic)", 13883, 28338, 51235, 71202, 82658);
                        break;
                    case SurfaceImageRole.MatcapMask:
                        Replace(role, "POI2D_SAMPLER_PAN(_MatcapMask, _MainTex, poiUV(poiMesh.uv[_MatcapMaskUV], _MatcapMask_ST), _MatcapMaskPan)", 33831, 55418, 74972);
                        break;
                    case SurfaceImageRole.Emission:
                        Replace(role, "POI2D_SAMPLER_PAN(_EmissionMap, _MainTex, poiUV(poiMesh.uv[_EmissionMapUV], _EmissionMap_ST), _EmissionMapPan)", 35327);
                        break;
                    case SurfaceImageRole.EmissionMask:
                        Replace(role, "UNITY_SAMPLE_TEX2D_SAMPLER(_EmissionMask, _MainTex, poiUV(poiMesh.uv[_EmissionMaskUV], _EmissionMask_ST) + POI_TIME.x * _EmissionMaskPan)", 35398);
                        break;
                    default: throw new InvalidOperationException("Unknown Poiyomi image site.");
                }
            }
            void Replace(SurfaceImageRole role, string expression, params int[] sites)
            {
                string read = ParameterProgram.Sample(layout, role, "poiMesh.uv[0].xy", "sampler_MainTex");
                foreach (int original in sites)
                {
                    int site = Line(original);
                    lines[site - 1] = SurfaceProgram.Replace(lines[site - 1], expression, read, 1);
                    touched.Add(site);
                }
            }
            if (layout.MixedOutline)
            {
                int init = Line(68785), clip = Line(71257);
                if (lines[init - 1].Trim() != "POI_INITIALIZE_VERTEX_OUTPUT_STEREO(o);" ||
                    lines[clip - 1].Trim() != "clip(_EnableOutlines - 0.01);")
                    throw new InvalidOperationException("The reviewed outline gate changed.");
                string enabled = "_AmuseOutline0";
                for (int part = 1; part < layout.Parts; part++)
                    enabled = $"(amusePart == {part} ? _AmuseOutline{part} : {enabled})";
                // A flat, primitive-wide bit rejects every vertex against the same clip plane before extrusion.
                lines[init - 1] += ParameterProgram.SelectPart(layout, "v.uv0.xy", "v.uv0.z") +
                    $"if ({enabled} < 0.5) {{ o.pos = float4(2,2,2,1); return o; }}\n";
                lines[clip - 1] += $"\nclip({enabled} - 0.5);";
                touched.Add(clip);
            }
            var reads = patch33 ? Patch33.Reads : PoiyomiParameters.Reads;
            touched.UnionWith(ParameterProgram.Substitute(lines, layout, true, reads, lilRim));
            int[] starts = { Line(8805), Line(16307), Line(41864), Line(61787), Line(77824) };
            int[] loads = { Line(15944), Line(40440), Line(60532), Line(76807), Line(84836) };
            int[] inputs = { Line(11139), Line(24456), Line(47353), Line(67553), Line(79909) };
            int[] outputs = { Line(11162), Line(24479), Line(47376), Line(67576), Line(79932) };
            int[] copies = { Line(12347), Line(25713), Line(48610), Line(68810), Line(81151) };
            if (layout.Address == ParameterAddress.Uv0Z && lines.Any(s => s.Contains("TEXCOORD15")))
                throw new InvalidOperationException("Settings interpolator is occupied.");
            for (int i = 0; i < starts.Length; i++)
            {
                int start = starts[i], end = i + 1 == starts.Length ? lines.Length : starts[i + 1];
                if (lines[start - 1].Trim() != "CGPROGRAM" || lines[loads[i] - 1].Trim() != "poiMesh.uv[0] = i.uv[0].xy;")
                    throw new InvalidOperationException("A fragment entry point changed.");
                if (layout.Address == ParameterAddress.Uv0Z)
                {
                    if (lines[outputs[i] - 1].Trim() != "struct VertexOut" || lines[outputs[i]].Trim() != "{" ||
                        lines[copies[i] - 1].Trim() != "o.uv[0] = float4(v.uv0.xy, v.uv1.xy);")
                        throw new InvalidOperationException("A vertex transfer changed.");
                    lines[inputs[i] - 1] = SurfaceProgram.Replace(lines[inputs[i] - 1], "float2 uv0 :", "float3 uv0 :", 1);
                    lines[outputs[i]] += "\nnointerpolation uint amuseRow : TEXCOORD15;";
                    lines[copies[i] - 1] += "\no.amuseRow = (uint)v.uv0.z;";
                }
                if (!touched.Any(n => n > start && n < end)) continue;
                lines[start - 1] += ParameterProgram.Declarations(layout, true);
                lines[loads[i] - 1] += ParameterProgram.Load(layout, "poiMesh.uv[0].xy", "i.amuseRow");
            }
        }
    }
}
