using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Core;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.Semantics.LilToon;
using Alrauna.Amuse.Editor.Semantics.Poiyomi;
using UnityEngine;
using UnityEngine.Rendering;

namespace Alrauna.Amuse.Editor.Host
{
    internal readonly struct NativeMapOptions
    {
        internal readonly bool Generate, AddedWork, Pack, Fold, Simplify, ApproximateRemoval;

        internal NativeMapOptions(bool generate, bool addedWork, bool pack, bool fold, bool simplify, bool approximateRemoval)
        {
            Generate = generate;
            AddedWork = addedWork;
            Pack = pack;
            Fold = fold;
            Simplify = simplify;
            ApproximateRemoval = approximateRemoval;
        }

        internal bool Allowed(MaterialPolicy policy) => (Generate || Pack) && policy.Allows(Exclusion.Bake) ||
            Fold && policy.Allows(Exclusion.Bake | Exclusion.Exact) || Simplify && policy.Allows(Exclusion.Exact);
    }

    internal sealed partial class NativePlan
    {
        private enum NativeAction { None, Parameter, Pack, Layer, Backlight, Fold }
        private const string Strength = "_ShadowStrength", SecondLayer = "_Main2ndTex", ThirdLayer = "_Main3rdTex";

        private void ProposeMaps(List<int> members, Dictionary<Material, int> references, bool multiple,
            NativeMapOptions options, SemanticLimits limits, SelectionBudget budget, NativeSamples samples,
            NativeTextureSearch textures, List<Candidate> proposals)
        {
            var first = members[0];
            var policy = Policies[first];
            bool lil = LilToonNative.Admits(Source(first));
            if (lil && options.Simplify && policy.Allows(Exclusion.Exact))
            {
                Offer(NativeAction.Layer, new HashSet<string> { SecondLayer }, new HashSet<string> { "_Color2nd" });
                Offer(NativeAction.Backlight, new HashSet<string>(), new HashSet<string> { "_BacklightColor" });
            }
            if (lil && options.Fold && policy.Allows(Exclusion.Bake | Exclusion.Exact))
                Offer(NativeAction.Fold, new HashSet<string> { SecondLayer, ThirdLayer }, new HashSet<string>());
            if (!multiple || !policy.Allows(Exclusion.Bake)) return;
            if (options.Pack && !lil)
                Offer(NativeAction.Pack, new HashSet<string> { NativeResponse.Mask, PoiyomiNative.SecondMask }, new HashSet<string>());
            if (options.Generate && lil)
            {
                if (!options.AddedWork) Refuse(first, "parameter map needs permission for added shader work");
                else if (policy.Quality == 0) Refuse(first, "Safe permits no additional parameter storage");
                else if (budget.Parameter == 0 || budget.Extra == 0) Refuse(first, "parameter map budget or Extra Memory exhausted");
                else Offer(NativeAction.Parameter, new HashSet<string>(), new HashSet<string> { Strength });
            }

            void Refuse(int index, string reason) => lines.Add("Kept native input on " + sources[index].Renderer.name +
                " slot " + sources[index].SlotIndex + ": " + reason + ".");

            void Offer(NativeAction action, HashSet<string> skipped, HashSet<string> dead)
            {
                if (skipped.Overlaps(MaterialKeyWalker.FallbackPropertyNames) || dead.Overlaps(MaterialKeyWalker.FallbackPropertyNames))
                    throw new InvalidOperationException("Native action overlaps the protected fallback surface.");
                var buckets = new Dictionary<(string Key, int Pixels), List<Candidate>>();
                foreach (var index in members)
                {
                    var slot = sources[index];
                    var m = slot.Material;
                    if (action == NativeAction.Layer && m.GetFloat("_UseMain2ndTex") == 0 ||
                        action == NativeAction.Backlight && m.GetFloat("_UseBacklight") == 0) continue;
                    var refusal = Inspect(action, slot, textures, samples, out var pixels, out var reuse, out var response);
                    if (refusal != null) { Refuse(index, refusal); continue; }
                    var key = new MaterialKeyWalker(skipped, dead, null, false, true).Walk(m);
                    double error = 0;
                    if (action == NativeAction.Backlight)
                    {
                        error = response.BacklightRemoval(limits, policy);
                        if (error > 0 && (!options.ApproximateRemoval || error > 1))
                        {
                            Refuse(index, "backlight needs approximate removal permission and sufficient Backlight RGB limit");
                            continue;
                        }
                        key += "|alpha:" + BitConverter.SingleToInt32Bits(response.Tint.a);
                    }
                    var identity = (key, action == NativeAction.Pack ? NativeMapMath.PackedKey(pixels.Data) :
                        pixels?.Fingerprint.GetHashCode() ?? 0);
                    if (!buckets.TryGetValue(identity, out var entries)) buckets.Add(identity, entries = new List<Candidate>());
                    var group = entries.Find(g => pixels == null || (action == NativeAction.Pack
                        ? pixels.Layout.Matches(g.Pixels.Layout) && NativeMapMath.MatchesPacked(pixels.Data, pixels.Data, g.Pixels.Data)
                        : pixels.SameOutput(g.Pixels)));
                    if (group == null)
                    {
                        if (pixels != null && !textures.ReserveMap(pixels.Bytes))
                        {
                            Refuse(index, "native output exceeds editor capture limit");
                            continue;
                        }
                        group = new Candidate { Action = action, Pixels = pixels,
                            Map = action == NativeAction.Fold ? SecondLayer : NativeResponse.Mask };
                        entries.Add(group);
                    }
                    if (group.Reuse == null && reuse != null)
                    {
                        // The reused chain may have different spare blue
                        // values. Validate that exact chain before writing.
                        group.Pixels = pixels;
                        group.Reuse = reuse;
                        group.ReuseIndex = index;
                    }
                    group.Error = Math.Max(group.Error, error);
                    group.Indices.Add(index);
                }
                foreach (var bucket in buckets.Values.SelectMany(entries => entries))
                foreach (var group in Alternatives(bucket))
                {
                    var materials = group.Indices.GroupBy(Source).ToArray();
                    if (materials.Any(g => references[g.Key] != g.Count()))
                    {
                        if (group.Pixels != null) textures.ReleaseMap(group.Pixels.Bytes);
                        Refuse(group.Indices[0], "another use retains the material");
                        continue;
                    }
                    group.MaterialSaving = materials.Length - 1;
                    var index = group.Indices[0];
                    if (action == NativeAction.Parameter)
                    {
                        if (materials.Length < 2) continue;
                        if (!OfferStrip(group) && group.Indices.Any(i => sources[i].Renderer != sources[index].Renderer))
                        {
                            // One strip can fail on overlapping UVs even when
                            // each renderer has a valid local representation.
                            foreach (var part in group.Indices.GroupBy(i => sources[i].Renderer))
                            {
                                var local = new Candidate { Action = action, Map = NativeResponse.Mask };
                                local.Indices.AddRange(part);
                                var inputs = local.Indices.GroupBy(Source).ToArray();
                                if (inputs.Length < 2 || inputs.Any(g => references[g.Key] != g.Count())) continue;
                                local.MaterialSaving = inputs.Length - 1;
                                OfferStrip(local);
                            }
                        }
                        continue;
                    }
                    if (action == NativeAction.Fold && group.Cost > budget.Extra)
                    {
                        Refuse(index, "folded layer chain exceeds Extra Memory with retained inputs");
                        textures.ReleaseMap(group.Pixels.Bytes);
                        continue;
                    }
                    if (action == NativeAction.Pack)
                    {
                        if (materials.Length < 2 || group.Indices.All(i => sources[i].Use.LiveValueKey == sources[index].Use.LiveValueKey))
                        {
                            Refuse(index, "no compatible packing group across all mask mips");
                            textures.ReleaseMap(group.Pixels.Bytes);
                            continue;
                        }
                        if (group.Cost > budget.Extra)
                        {
                            Refuse(index, "packed chain exceeds Extra Memory with retained inputs");
                            textures.ReleaseMap(group.Pixels.Bytes);
                            continue;
                        }
                    }
                    proposals.Add(group);
                }
            }

            bool OfferStrip(Candidate group)
            {
                var reason = Parameter(group.Indices, sources, out group.Pixels, out group.Value);
                if (reason == null && (group.Cost > budget.Parameter || group.Cost > budget.Extra))
                    reason = "parameter map budget or Extra Memory below " + group.Cost + " bytes";
                if (reason != null)
                {
                    Refuse(group.Indices[0], reason);
                    return false;
                }
                group.Multiplier = Strength;
                proposals.Add(group);
                return true;
            }

            // Any one authored nonzero strength times a binary sample is
            // exact. Competing strengths can each use the zero slots, never
            // simultaneously. Let the normal complete-stock selection decide.
            IEnumerable<Candidate> Alternatives(Candidate bucket)
            {
                if (bucket.Action != NativeAction.Parameter)
                {
                    yield return bucket;
                    yield break;
                }
                var strengths = bucket.Indices.GroupBy(i => Source(i).GetFloat(Strength)).ToArray();
                var zeros = strengths.FirstOrDefault(g => g.Key == 0);
                if (zeros == null || strengths.Length <= 2)
                {
                    yield return bucket;
                    yield break;
                }
                int remaining = budget.Thorough ? 16 : 4;
                foreach (var positive in strengths.Where(g => g.Key != 0).OrderByDescending(g => g.Count()))
                {
                    if (remaining-- == 0)
                    {
                        Refuse(positive.First(), "shadow parameter search limit");
                        yield break;
                    }
                    var pair = new Candidate { Action = NativeAction.Parameter, Map = NativeResponse.Mask };
                    pair.Indices.AddRange(zeros);
                    pair.Indices.AddRange(positive);
                    pair.Indices.Sort();
                    yield return pair;
                }
            }
        }

        private static string Inspect(NativeAction action, MergeUseOutcome slot, NativeTextureSearch search,
            NativeSamples samples, out NativePixels pixels, out Texture2D reuse, out NativeResponse response,
            NativePixels expected = null)
        {
            pixels = null;
            reuse = null;
            response = default;
            var m = slot.Material;
            bool Dynamic(string name) => Written(slot.Use, name);
            if (QualitySettings.activeColorSpace != ColorSpace.Linear) return "requires linear project color";
            switch (action)
            {
                case NativeAction.Parameter:
                    foreach (var input in slot.Use.AnimatedPropertyNames.Concat(slot.Use.PropertyBlockNames))
                        if (input == "_MainTex_ST" || input == "_MainTex_ScrollRotate" || input == "_UseParallax" ||
                            input == "_ShiftBackfaceUV" || input == "_MainTex" || input == "_ShadowStrengthMaskLOD")
                            return "dynamic UV0 input " + input;
                    return LilToonNative.ParameterRefusal(m, Dynamic) ??
                        NativeResponse.Capture(m, true, NativeMetric.Shadow, false, Dynamic, samples, out response);
                case NativeAction.Backlight:
                    foreach (var input in slot.Use.AnimatedPropertyNames.Concat(slot.Use.PropertyBlockNames))
                        if (input.StartsWith("_Backlight", StringComparison.Ordinal)) return "dynamic backlight input " + input;
                    var reason = NativeResponse.Capture(m, true, NativeMetric.Backlight, false, Dynamic, samples, out response);
                    if (reason != null) return reason;
                    return response.Tint.a >= 0 && response.Tint.a <= 1 ? null : "unsupported backlight alpha";
                case NativeAction.Fold:
                    foreach (var input in slot.Use.AnimatedPropertyNames.Concat(slot.Use.PropertyBlockNames))
                        if (LilToonNative.FoldControl(input) || input == "_UseParallax")
                            return "dynamic layer input " + input;
                    var denied = LilToonNative.FoldRefusal(m);
                    if (denied != null) return denied;
                    var mesh = UnityRendererGeometryExtractor.SharedMeshOf(slot.Renderer);
                    if (mesh == null || !mesh.HasVertexAttribute(VertexAttribute.TexCoord0) ||
                        mesh.GetVertexAttributeDimension(VertexAttribute.TexCoord0) < 2 ||
                        slot.Renderer is MeshRenderer renderer && renderer.additionalVertexStreams != null)
                        return "missing or unsupported UV0 stream for static layer fold";
                    var missing = Read(SecondLayer, out var lower);
                    if (missing != null) return missing;
                    missing = Read(ThirdLayer, out var upper);
                    if (missing != null) return missing;
                    if (lower.Layout.Sampler.Filter != FilterMode.Point || lower.Layout.Sampler.AnisoLevel != 0 ||
                        !lower.Layout.Matches(upper.Layout) || expected != null && !expected.Layout.Matches(lower.Layout))
                        return "layer fold requires matching point samplers and grids without anisotropy";
                    if (!NativeMapMath.FoldDisjoint(lower.Rgba, upper.Rgba, expected == null ? default : expected.Data,
                            out var composed))
                        return "layer alpha footprints overlap, are empty or changed in the mip chain";
                    if (expected == null) pixels = new NativePixels(lower.Layout, composed);
                    return null;
                case NativeAction.Layer:
                    foreach (var input in slot.Use.AnimatedPropertyNames.Concat(slot.Use.PropertyBlockNames))
                        if (LilToonNative.LayerControl(input)) return "dynamic layer input " + input;
                    var gate = LilToonNative.LayerRefusal(m);
                    if (gate != null) return gate;
                    var status = Read(SecondLayer, out var layer);
                    if (status != null) return status;
                    for (int i = 3; i < layer.Rgba.Length; i += 4)
                        if (layer.Rgba[i] != 0) return "second layer has live alpha in its mip chain";
                    return null;
                case NativeAction.Pack:
                    var refused = PoiyomiNative.PackingRefusal(m, Dynamic);
                    if (refused != null) return refused;
                    var failure = Read(NativeResponse.Mask, out var red);
                    if (failure != null) return failure;
                    failure = Read(PoiyomiNative.SecondMask, out var green);
                    if (failure != null) return failure;
                    if (red.Layout.Image.Srgb || !red.Layout.Matches(green.Layout)) return "incompatible mask grid, sampler or color space";
                    if (expected != null)
                        return expected.Layout.Matches(red.Layout) && NativeMapMath.MatchesPacked(red.Rgba, green.Rgba, expected.Data)
                            ? null : "packed mip chain no longer reproduces both mask inputs";
                    if (!NativeMapMath.TryPack(red.Rgba, green.Rgba, out var data, out bool reuseRed, out bool reuseGreen))
                        return "mask alpha differs across mips";
                    if (reuseRed || reuseGreen)
                    {
                        pixels = (reuseRed ? red : green).LinearRgbaPixels();
                        reuse = (Texture2D)m.GetTexture(reuseRed ? NativeResponse.Mask : PoiyomiNative.SecondMask);
                    }
                    else pixels = new NativePixels(red.Layout, data);
                    return null;
                default: throw new InvalidOperationException("Missing native action.");
            }

            string Read(string name, out NativeTextureSource source)
            {
                var texture = m.GetTexture(name) as Texture2D;
                var result = search == null ? NativeTextureSource.Read(texture, false, out source) : search.ReadMap(texture, out source);
                return result == NativeTextureRefusal.None ? null : name + ": " + result;
            }
        }

        private static string Parameter(List<int> indices, IReadOnlyList<MergeUseOutcome> slots,
            out NativePixels pixels, out float strength)
        {
            pixels = null;
            strength = 0;
            if (!SystemInfo.supportsAsyncGPUReadback || !SystemInfo.SupportsTextureFormat(TextureFormat.R8) ||
#if UNITY_6000_0_OR_NEWER
                !SystemInfo.IsFormatSupported(UnityEngine.Experimental.Rendering.GraphicsFormat.R8_UNorm,
                    UnityEngine.Experimental.Rendering.GraphicsFormatUsage.ReadPixels) ||
#else
                !SystemInfo.IsFormatSupported(UnityEngine.Experimental.Rendering.GraphicsFormat.R8_UNorm,
                    UnityEngine.Experimental.Rendering.FormatUsage.ReadPixels) ||
#endif
                (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D11 && SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D12))
                return "unreviewed R8 filtering or readback backend";
            Mesh mesh = null;
            Vector2[] uv = null;
            var points = new List<(Vector2, bool)>();
            var triangles = new List<int>();
            bool u = true, v = true, zero = false;
            foreach (int i in indices)
            {
                var slot = slots[i];
                var current = UnityRendererGeometryExtractor.SharedMeshOf(slot.Renderer);
                if (current == null || slot.Renderer is MeshRenderer mr && mr.additionalVertexStreams != null)
                    return "missing or unsupported UV0 stream";
                if (current != mesh)
                {
                    mesh = current;
                    if (!mesh.isReadable || !mesh.HasVertexAttribute(VertexAttribute.TexCoord0) ||
                        mesh.GetVertexAttributeDimension(VertexAttribute.TexCoord0) < 2 ||
                        mesh.GetVertexAttributeFormat(VertexAttribute.TexCoord0) != VertexAttributeFormat.Float32)
                        return "missing or unsupported UV0 stream";
                    uv = mesh.uv;
                }
                var value = slot.Material.GetFloat(Strength);
                if (value == 0) zero = true;
                else if (strength == 0) strength = value;
                else if (value != strength) return "parameter mask needs one nonzero shadow strength";
                mesh.GetTriangles(triangles, slot.Use.SubmeshIndex);
                if (triangles.Count == 0 || triangles.Count % 3 != 0) return "missing UV0 triangles";
                for (int j = 0; j < triangles.Count; j += 3)
                {
                    var a = uv[triangles[j]];
                    var b = uv[triangles[j + 1]];
                    var c = uv[triangles[j + 2]];
                    if (!Unit(a) || !Unit(b) || !Unit(c)) return "unbounded UV0";
                    u &= a.x == b.x && b.x == c.x;
                    v &= a.y == b.y && b.y == c.y;
                    if (!u && !v) return "UV0 lacks a flat sample axis per triangle";
                    points.Add((a, value != 0));
                }
            }
            if (strength == 0 || !zero) return "identical strengths need no parameter map";
            var strip = NativeMapMath.Strip(points, u, v, out var vertical);
            if (strip == null) return "overlapping or insufficiently separated UV0 footprints";
            pixels = new NativePixels(new NativePixels.Settings(vertical ? 1 : strip.Length, vertical ? strip.Length : 1), strip);
            return null;

            bool Unit(Vector2 p) => p.x >= 0 && p.x <= 1 && p.y >= 0 && p.y <= 1;
        }

        private static void RevalidateAction(Candidate group, IReadOnlyList<MergeUseOutcome> fresh, NativeSamples samples)
        {
            foreach (var index in group.Indices)
            {
                var refusal = Inspect(group.Action, fresh[index], null, samples, out _, out _, out _, group.Pixels);
                if (refusal != null) throw new InvalidOperationException("Native action input changed: " + refusal);
            }
            if (group.Action == NativeAction.Parameter &&
                (Parameter(group.Indices, fresh, out var live, out float strength) != null ||
                 strength != group.Value || !group.Pixels.SameOutput(live)))
                throw new InvalidOperationException("Native UV0 parameter proof changed before assignment.");
        }

        private static void DisableEffect(Material output, NativeAction action)
        {
            var toggle = action == NativeAction.Layer ? "_UseMain2ndTex" : "_UseBacklight";
            output.SetFloat(toggle, 0);
            if (action == NativeAction.Layer) output.SetTexture(SecondLayer, null);
            if (output.GetFloat(toggle) != 0 || action == NativeAction.Layer && output.GetTexture(SecondLayer) != null)
                throw new InvalidOperationException("The prepared static effect changed.");
        }

        private static string DescribeAction(Candidate group)
        {
            switch (group.Action)
            {
                case NativeAction.Fold:
                    return "Fold visible _Main3rdTex into _Main2ndTex before lighting. Disable _UseMain3rdTex.";
                case NativeAction.Parameter:
                    return "Generate UV0 shadow parameter map. One additional sample.";
                case NativeAction.Pack:
                    return "Pack _ShadowStrengthMask R and _Matcap2Mask G, retaining smoothness A at every mip.";
                case NativeAction.Layer:
                    return "Disable _UseMain2ndTex: transparent at every mip.";
                case NativeAction.Backlight:
                    return group.Error == 0 ? "Disable _UseBacklight: zero RGB." :
                        "Disable _UseBacklight: approximate removal within the Backlight RGB limit.";
                default: throw new InvalidOperationException("Missing native action report.");
            }
        }
    }
}
