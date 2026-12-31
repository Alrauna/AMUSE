using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Core.Atlas;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.Host;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Build
{
    internal sealed class SurfacePage
    {
        private readonly Dictionary<(Shader, string, SurfaceChanges, string), MergeShaderSource> programs = new();

        internal bool TryProgram(AtlasAnalysisResult analysis, int group, out MergeShaderSource program)
        {
            program = null;
            if (analysis.ParameterOffers.TryGetValue(group, out var mapped))
            {
                var template = mapped.Animation == null ? analysis.Parameters.Slots[mapped.Template].Material :
                    mapped.Animation.Sources[mapped.Tuple][mapped.Program.FirstOutlined].Material;
                var shape = (template.shader, mapped.Captures[0].Features, mapped.Changes & SurfaceRecipe.Routes,
                    mapped.Program.ProgramKey);
                if (programs.TryGetValue(shape, out program)) return true;
                if (!SurfaceShader.TryGenerate(template, mapped.Changes, mapped.Program, out program, out _)) return false;
                programs.Add(shape, program);
                return true;
            }
            var recipes = analysis.Recipes[group];
            var page = analysis.Plans[group].Pages.Single();
            if (page.Placements.Count != 2 || !StrictInterior(page, analysis.Uses)) return false;
            foreach (var region in page.Placements)
            foreach (int index in region.UseIndices)
            {
                var slot = analysis.AdmittedOutcomes[index];
                var use = slot.Use;
                var recipe = recipes[use.CaptureOrder];
                if (program != null) continue;
                var key = (slot.Material.shader, recipe.Features, recipe.Changes & SurfaceRecipe.Routes, string.Empty);
                if (programs.TryGetValue(key, out program)) continue;
                if (!SurfaceShader.TryGenerate(slot.Material, recipe.Changes, out program, out _)) return false;
                programs.Add(key, program);
            }
            return true;
        }

        internal static bool StrictInterior(AtlasPagePlanEntry page, IReadOnlyList<CapturedAtlasUse> uses)
        {
            for (int i = 0; i < page.Placements.Count; i++)
            {
                var a = Bounds(page.Placements[i], page);
                for (int j = 0; j < i; j++)
                {
                    var b = Bounds(page.Placements[j], page);
                    if (a.x < b.z && a.z > b.x && a.y < b.w && a.w > b.y) return false;
                }
            }
            foreach (var region in page.Placements)
            foreach (int index in region.UseIndices)
            {
                var use = uses[index];
                var uv = use.UvRect;
                var rect = Bounds(region, page);
                // The remapper writes Float32. Each component is monotonic, so
                // strict containment of the rounded extrema proves containment
                // for every vertex and every point in every triangle of the slot.
                if (!((float)((uv.MinU * use.SourceWidth - region.SourceX + region.PageX) / page.Width) > rect.x &&
                      (float)((uv.MaxU * use.SourceWidth - region.SourceX + region.PageX) / page.Width) < rect.z &&
                      (float)((uv.MinV * use.SourceHeight - region.SourceY + region.PageY) / page.Height) > rect.y &&
                      (float)((uv.MaxV * use.SourceHeight - region.SourceY + region.PageY) / page.Height) < rect.w)) return false;
            }
            return true;
        }

        internal static Vector4 Bounds(AtlasPlacement region, AtlasPagePlanEntry page) => new Vector4(
            (float)region.PageX / page.Width, (float)region.PageY / page.Height,
            (float)(region.PageX + region.Width) / page.Width, (float)(region.PageY + region.Height) / page.Height);

        private static void BindState(Material material, Material original, Shader shader, MergeShaderSource program,
            bool poi, bool backlight)
        {
            var keywords = original.shaderKeywords;
            if (backlight && !original.IsKeywordEnabled("POI_BACKLIGHT")) keywords = keywords.Append("POI_BACKLIGHT").ToArray();
            var fallback = original.GetTag("VRCFallback", false, string.Empty);
            material.shader = shader;
            material.renderQueue = original.renderQueue;
            material.enableInstancing = original.enableInstancing;
            material.SetOverrideTag("VRCFallback", fallback);
            // Poiyomi shader_feature controls are frozen into this program. Keep
            // the remaining toggles (including dynamic branches) on the clone.
            var live = poi ? keywords.Except(program.FrozenKeywords).ToArray() : keywords;
            if (program.FrozenKeywords.Any(k => !keywords.Contains(k)) ||
                live.Any(k => original.shader.keywordSpace.FindKeyword(k).isValid && !shader.keywordSpace.FindKeyword(k).isValid))
                throw new InvalidOperationException("A generated shader lost an active feature.");
            material.shaderKeywords = live;
            if (!new HashSet<string>(material.shaderKeywords).SetEquals(live) ||
                material.passCount != original.passCount || material.GetTag("VRCFallback", false, string.Empty) != fallback)
                throw new InvalidOperationException("The generated page changed a source pass, fallback or keyword.");
            for (int i = 0; i < material.passCount; ++i)
            {
                var name = original.GetPassName(i);
                if (name != material.GetPassName(i)) throw new InvalidOperationException("Generated pass order changed.");
                var lightMode = new UnityEngine.Rendering.ShaderTagId("LightMode");
                var tag = original.shader.FindPassTagValue(i, lightMode).name;
                if (tag != shader.FindPassTagValue(i, lightMode).name)
                    throw new InvalidOperationException("Generated pass lighting changed.");
                if (string.IsNullOrEmpty(tag)) continue;
                material.SetShaderPassEnabled(tag, original.GetShaderPassEnabled(tag));
                if (material.GetShaderPassEnabled(tag) != original.GetShaderPassEnabled(tag))
                    throw new InvalidOperationException("A generated shader changed an enabled pass.");
            }
        }

        internal static void BindParameters(Material page, Material representative, Shader shader, MergeShaderSource program,
            ParameterOffer offer, Texture2D table)
        {
            var first = offer.Captures[0];
            BindState(page, representative, shader, program, first.Poiyomi, first.Projection.BacklightKeyword);
            if (offer.Program.Animation != null)
            foreach (var driver in offer.Program.Animation.Drivers)
            {
                if (!page.HasProperty(driver.Name)) throw new InvalidOperationException("An animation input is missing.");
                if (driver.Field.Kind == ParameterKind.Color) page.SetColor(driver.Name, driver.Default);
                else page.SetFloat(driver.Name, driver.Default.x);
            }
            foreach (var control in first.Values)
            {
                if (control.Field.Kind != ParameterKind.Gain) continue;
                var source = offer.Captures[offer.EnabledIndex(control.Field.Feature)];
                foreach (var v in source.Values)
                {
                    if (v.Field.Feature != control.Field.Feature) continue;
                    if (v.Field.Kind == ParameterKind.Color) page.SetColor(v.Field.Name, v.Raw);
                    else page.SetFloat(v.Field.Name, v.Raw.x);
                }
            }
            var layout = offer.Layout;
            for (int i = 0; i < offer.Rects.Count; i++)
            {
                page.SetVector(ParameterProgram.Rect + i, offer.Rects[i]);
                page.SetFloat(ParameterProgram.Row + i, offer.Program.RegionParts[i]);
            }
            if (layout == null) return;
            page.SetTexture(ParameterProgram.Table, table);
            if (layout.Encoding == ParameterEncoding.Unorm8)
                for (int i = 0; i < layout.Width; i++)
                {
                    var low = Vector4.zero;
                    var high = Vector4.zero;
                    for (int c = 0; c < 4 && i * 4 + c < layout.Lanes.Count; c++)
                    {
                        var lane = layout.Lanes[i * 4 + c];
                        low[c] = lane.Min;
                        high[c] = lane.Max;
                    }
                    page.SetVector(ParameterProgram.Min + i, low);
                    page.SetVector(ParameterProgram.Max + i, high);
                }
            if (!offer.Pixels.MatchesParameters(table)) throw new InvalidOperationException("The settings table changed.");
        }

        internal static void BindInputs(Material output, ParameterOffer offer, IReadOnlyList<MergeUseOutcome> slots, Texture2DArray array = null)
        {
            var program = offer.Program;
            if (program.MixedOutline) output.SetFloat("_EnableOutlines", 1);
            for (int i = 0; i < program.Parts; i++)
            {
                if (program.MixedOutline) output.SetFloat("_AmuseOutline" + i, program.Outlines[i] ? 1 : 0);
                if (program.SeparateRows) output.SetFloat("_AmuseSettingsRow" + i, program.SettingsRows[i]);
                if (program.Routes.Count == 0) continue;
                int order = offer.Orders[i];
                var source = slots[order].Material;
                output.SetVector("_AmuseInverse" + i, program.Inverses[i]);
                for (int column = 0; column * 4 < program.Routes.Count; ++column)
                {
                    Vector4 indices = default;
                    for (int c = 0; c < 4 && column * 4 + c < program.Routes.Count; ++c)
                        indices[c] = program.SampleByPart[program.Routes[column * 4 + c]][i];
                    output.SetVector($"_AmusePart{i}_{column}", indices);
                }
                foreach (var role in program.Routes)
                {
                    var b = offer.Images.Bindings.Single(binding => binding.Order == order && binding.Role == role);
                    var texture = source.GetTexture(b.Property);
                    if (texture == null || texture.GetInstanceID() != b.SourceId) throw new InvalidOperationException("A routed image changed.");
                    int index = program.SampleByPart[role][i];
                    if (program.Samples[role][index] != i) continue;
                    if (role == SurfaceImageRole.Main && index == 0) continue;
                    var name = ParameterProgram.Input(role, index);
                    if (program.ArrayRole == role)
                    {
                        if (index != 0) continue;
                        if (!array || array.depth != program.Samples[role].Count) throw new InvalidOperationException("Missing texture array.");
                        texture = array;
                        output.SetTexture(b.Property, null);
                    }
                    output.SetTexture(name, texture);
                    output.SetTextureScale(name, source.GetTextureScale(b.Property));
                    output.SetTextureOffset(name, source.GetTextureOffset(b.Property));
                }
            }
        }

        internal static void Bind(AtlasAnalysisResult analysis, int group, Material material, Shader shader,
            MergeShaderSource program)
        {
            var page = analysis.Plans[group].Pages.Single();
            var a = page.Placements[0];
            var b = page.Placements[1];
            if (a.UseIndices.Min() > b.UseIndices.Min()) (a, b) = (b, a);
            var first = analysis.AdmittedOutcomes[a.UseIndices[0]];
            var second = analysis.AdmittedOutcomes[b.UseIndices[0]];
            var recipe = analysis.Recipes[group][first.Use.CaptureOrder];
            var original = first.Material;
            if (!analysis.ParameterOffers.ContainsKey(group))
                BindState(material, original, shader, program, recipe.Poiyomi, false);
            material.SetVector(SurfaceProgram.Region, Bounds(b, page));
            material.SetVector(SurfaceProgram.InverseA, Inverse(a, first.Use));
            material.SetVector(SurfaceProgram.InverseB, Inverse(b, second.Use));
            BindInput(SurfaceRecipe.Shadow, SurfaceProgram.MaskB);
            BindInput(SurfaceRecipe.Backlight, SurfaceProgram.LightB);
            MergeShaderStore.Validate(material, program);

            Vector4 Inverse(AtlasPlacement placement, CapturedAtlasUse use) => new Vector4(
                (float)page.Width / use.SourceWidth, (float)page.Height / use.SourceHeight,
                (float)(placement.SourceX - placement.PageX) / use.SourceWidth,
                (float)(placement.SourceY - placement.PageY) / use.SourceHeight);

            void BindInput(string property, string other)
            {
                if (!SurfaceRecipe.Routed(recipe.Changes, property)) return;
                material.SetTexture(property, original.GetTexture(property));
                material.SetTextureScale(property, original.GetTextureScale(property));
                material.SetTextureOffset(property, original.GetTextureOffset(property));
                material.SetTexture(other, second.Material.GetTexture(property));
                material.SetTextureScale(other, second.Material.GetTextureScale(property));
                material.SetTextureOffset(other, second.Material.GetTextureOffset(property));
            }
        }
    }
}
