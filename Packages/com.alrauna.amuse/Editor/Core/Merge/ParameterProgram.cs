using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using Alrauna.Amuse.Editor.Core.Atlas;
using System.Linq;

namespace Alrauna.Amuse.Editor.Core.Merge
{
    internal static class ParameterProgram
    {
        internal const string Table = "_AmuseParameters", Min = "_AmuseParamMin", Max = "_AmuseParamMax",
            Rect = "_AmuseParamRect", Row = "_AmuseParamRow";

        internal static string Input(SurfaceImageRole role, int index) => "_AmuseInput" + (int)role + "_" + index;

        internal static string Properties(SurfaceProgramLayout program)
        {
            var layout = program.Table;
            var b = new StringBuilder();
            if (program.Animation != null)
            foreach (var driver in program.Animation.Drivers)
            {
                b.Append("[HideInInspector]");
                if (driver.Field.Gamma) b.Append("[Gamma]");
                if (driver.Field.Hdr) b.Append("[HDR]");
                b.Append(' ').Append(driver.Name).Append(" (\"\", ").Append(driver.ShaderType).Append(") = ")
                    .AppendLine(driver.Field.Kind == ParameterKind.Color ? "(0,0,0,1)" : "0");
            }
            if (layout != null) b.AppendLine("[HideInInspector][NoScaleOffset] _AmuseParameters (\"\", 2D) = \"black\" {}");
            if (layout?.Encoding == ParameterEncoding.Unorm8)
                for (int i = 0; i < layout.Width; i++) { Vector(Min + i); Vector(Max + i); }
            for (int i = 0; i < program.RegionParts.Count; i++)
            {
                Vector(Rect + i);
                Float(Row + i);
            }
            for (int i = 0; i < program.Parts; i++)
            {
                if (program.MixedOutline) Float("_AmuseOutline" + i);
                if (program.SeparateRows) Float("_AmuseSettingsRow" + i);
                if (program.Routes.Count == 0) continue;
                Vector("_AmuseInverse" + i);
                for (int column = 0; column * 4 < program.Routes.Count; column++) Vector($"_AmusePart{i}_{column}");
                foreach (var role in program.Routes)
                {
                    if (role == SurfaceImageRole.Main && i == 0) continue;
                    if (program.ArrayRole == role)
                    {
                        if (i == 0) b.AppendLine($"[HideInInspector] {Input(role, 0)} (\"\", 2DArray) = \"\" {{}}");
                    }
                    else if (i < program.Samples[role].Count)
                        b.AppendLine($"[HideInInspector] {Input(role, i)} (\"\", 2D) = \"white\" {{}}");
                }
            }
            return b.ToString();
            void Vector(string name) => b.Append("[HideInInspector] ").Append(name).Append(" (\"\", Vector) = (0,0,0,0)\n");
            void Float(string name) => b.Append("[HideInInspector] ").Append(name).Append(" (\"\", Float) = 0\n");
        }

        internal static string Declarations(SurfaceProgramLayout program, bool poi = false)
        {
            var layout = program.Table;
            var b = new StringBuilder("\nstatic int amusePart;\n");
            if (program.Animation != null)
                foreach (var driver in program.Animation.Drivers)
                    b.Append(driver.Field.Kind == ParameterKind.Color ? "float4 " : "float ").Append(driver.Name).AppendLine(";");
            for (int i = 0; i < program.RegionParts.Count; i++)
                b.AppendLine($"float4 {Rect}{i}; float {Row}{i};");
            for (int i = 0; i < program.Parts; i++)
            {
                if (program.MixedOutline) b.AppendLine($"float _AmuseOutline{i};");
                if (program.SeparateRows) b.AppendLine($"float _AmuseSettingsRow{i};");
                if (program.Routes.Count == 0) continue;
                b.AppendLine($"float4 _AmuseInverse{i};");
                for (int column = 0; column * 4 < program.Routes.Count; column++)
                    b.AppendLine($"float4 _AmusePart{i}_{column};");
                foreach (var role in program.Routes)
                {
                    if (role == SurfaceImageRole.Main && i == 0) continue;
                    if (i >= program.Samples[role].Count || program.ArrayRole == role && i != 0) continue;
                    string name = Input(role, i);
                    b.AppendLine($"{(program.ArrayRole == role ? "Texture2DArray" : "Texture2D")} {name}; float4 {name}_ST;");
                    if (!poi && role == SurfaceImageRole.Emission) b.AppendLine($"SamplerState sampler{name};");
                }
            }
            if (layout == null) return b.ToString();
            b.AppendLine("Texture2D<float4> _AmuseParameters;");
            for (int i = 0; i < layout.Width; i++)
            {
                b.AppendLine($"static float4 amuseValue{i};");
                if (layout.Encoding == ParameterEncoding.Unorm8) b.AppendLine($"float4 {Min}{i}, {Max}{i};");
            }
            return b.ToString();
        }

        internal static string SelectPart(SurfaceProgramLayout program, string uv, string row)
        {
            if (program.Address == ParameterAddress.Uv0Z) return $"\namusePart = (int){row} - 1;\n";
            var b = new StringBuilder("\namusePart = -1;\n");
            for (int i = 0; i < program.RegionParts.Count; i++)
                b.AppendLine($"if (all({uv} > {Rect}{i}.xy) && all({uv} < {Rect}{i}.zw)) amusePart = (int){Row}{i};");
            return b.ToString();
        }

        internal static string Load(SurfaceProgramLayout program, string uv, string row)
        {
            var b = new StringBuilder(SelectPart(program, uv, row));
            var layout = program.Table;
            if (layout == null) return b.ToString();
            b.AppendLine("int amuseIndex = amusePart;");
            if (program.SeparateRows)
                for (int i = 0; i < program.Parts; i++) b.AppendLine($"if (amusePart == {i}) amuseIndex = (int)_AmuseSettingsRow{i};");
            for (int i = 0; i < layout.Width; i++)
            {
                b.AppendLine($"amuseValue{i} = _AmuseParameters.Load(int3({i}, amuseIndex, 0));");
                if (layout.Encoding != ParameterEncoding.Unorm8) continue;
                string v = "amuseValue" + i, lo = Min + i, hi = Max + i;
                b.AppendLine($"{v} = {v} == 0 ? {lo} : ({v} == 1 ? {hi} : {lo} + ({hi} - {lo}) * {v});");
            }
            return b.ToString();
        }

        internal static string Sample(SurfaceProgramLayout program, SurfaceImageRole role, string uv, string sampler, bool mainGradients = false)
        {
            string SampleAt(int i)
            {
                string texture = Input(role, i), inv = "_AmuseInverse" + program.Samples[role][i];
                // Keep the original texture live: Unity resolves sampler_MainTex from this binding.
                if (role == SurfaceImageRole.Main && i == 0) texture = "_MainTex";
                if (role == SurfaceImageRole.Main) return mainGradients ?
                    $"LIL_SAMPLE_2D_POM({texture}, sampler_MainTex, fd.uvMain, fd.ddxMain, fd.ddyMain)" :
                    $"LIL_SAMPLE_2D({texture}, sampler_MainTex, fd.uvMain)";
                string st = texture + "_ST";
                return $"{texture}.Sample({sampler ?? "sampler" + texture}, (({uv}) * {inv}.xy + {inv}.zw) * {st}.xy + {st}.zw)";
            }
            // Evaluate every derivative at the original site before choosing the contributing part.
            int lane = 0;
            while (program.Routes[lane] != role) lane++;
            string property = "_" + (lane / 4) + "." + "xyzw"[lane % 4];
            string selected = "_AmusePart0" + property;
            for (int n = 1; n < program.Parts; n++) selected = $"(amusePart == {n} ? _AmusePart{n}{property} : {selected})";
            if (program.ArrayRole == role)
            {
                string image = Input(role,0);
                string xy = $"(({uv}) * _AmuseInverse0.xy + _AmuseInverse0.zw) * {image}_ST.xy + {image}_ST.zw";
                return $"{image}.Sample({sampler ?? "sampler" + image}, float3({xy}, {selected}))";
            }
            string value = SampleAt(0);
            for (int i = 1; i < program.Samples[role].Count; i++)
                value = $"lerp({value}, {SampleAt(i)}, (float)({selected} == {i}))";
            return value;
        }


        private static string Expression(SurfaceProgramLayout program, ParameterField field, bool poi)
        {
            var layout = program.Table;
            if (program.Animation?.Drivers.Any(d => d.Field.Name == field.Name) == true)
            {
                string Read(int i) => program.Animation.Driver(program.Animation.PartRenderers[i], field.Name).Name;
                string selected = Read(0);
                for (int i = 1; i < program.Parts; ++i) selected = $"(amusePart == {i} ? {Read(i)} : {selected})";
                if (field.Kind == ParameterKind.Color) return (poi ? "half4(" : "float4(") + selected + ".rgb, " + field.Name + ".a)";
                return poi && field.Name != "_BumpScale" && field.Name != "_Bump2ndScale" ? "half(" + selected + ")" : selected;
            }
            var parts = new[] { field.Name + ".r", field.Name + ".g", field.Name + ".b", field.Name + ".a" };
            for (int i = 0; i < layout.Lanes.Count; i++)
            {
                var lane = layout.Lanes[i];
                if (lane.Field.Name == field.Name) parts[lane.Channel] = "amuseValue" + i / 4 + "." + "xyzw"[i % 4];
            }
            if (field.Kind == ParameterKind.Color) return (poi ? "half4(" : "float4(") + string.Join(",", parts) + ")";
            return poi && field.Name != "_BumpScale" && field.Name != "_Bump2ndScale" ? "half(" + parts[0] + ")" : parts[0];
        }

        // Exact attested lines only. Never edit declarations, controls or alpha-only reads.
        internal static HashSet<int> Substitute(string[] lines, SurfaceProgramLayout program, bool poi,
            IReadOnlyDictionary<string, int[]> sites, bool lilRim = false)
        {
            var touched = new HashSet<int>();
            var fields = (program.Table?.Lanes.Select(l => l.Field) ?? Enumerable.Empty<ParameterField>())
                .Concat(program.Animation?.Drivers.Select(d => d.Field) ?? Enumerable.Empty<ParameterField>());
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var field in fields)
            {
                string name = field.Name;
                if (!seen.Add(name)) continue;
                string expression = Expression(program, field, poi);
                string key = poi && name == "_RimBlur" && lilRim ? "_RimBlurLil" : name;
                if (!sites.TryGetValue(key, out var reads)) throw new InvalidOperationException("Missing reviewed read: " + name);
                var token = new Regex(@"\b" + Regex.Escape(name) + @"\b(?!\.[aw]\b)");
                foreach (int line in reads)
                {
                    string text = lines[line - 1];
                    if (text.TrimStart().StartsWith("#", StringComparison.Ordinal) || text.Contains("/*") || text.Contains("\""))
                        throw new InvalidOperationException("Unsupported expression at " + line);
                    int comment = text.IndexOf("//", StringComparison.Ordinal);
                    var code = comment < 0 ? text : text.Substring(0, comment);
                    var tail = comment < 0 ? "" : text.Substring(comment);
                    if (field.Kind == ParameterKind.Gain)
                    {
                        string target = poi ? "poiLight.finalLightAdd" : "fd.col.rgb";
                        string op = field.Feature == ParameterGain.RimShade ? " = " : " += ";
                        var statement = code.Trim();
                        if (!statement.StartsWith(target + op, StringComparison.Ordinal) || !statement.EndsWith(";", StringComparison.Ordinal))
                            throw new InvalidOperationException("Feature contribution changed at " + line);
                        string rhs = statement.Substring(target.Length + op.Length).TrimEnd(';');
                        if (op == " += ") rhs = target + " + (" + rhs + ")";
                        code = $"{target} = {expression} == 0 ? {target} : ({rhs});";
                    }
                    else
                    {
                        if (token.Matches(code).Count != (!poi && line == 1692 && name == "_RimEnableLighting" ? 2 : 1)) throw new InvalidOperationException("Read changed: " + name + " at " + line);
                        code = token.Replace(code, expression);
                    }
                    lines[line - 1] = code + tail;
                    touched.Add(line);
                }
            }
            return touched;
        }
    }
}
