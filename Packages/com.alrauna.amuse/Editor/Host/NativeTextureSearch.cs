using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Host
{
    // The search and the pre-write check own different caches. Group shared
    // source reads before trying encodings; never store a rejected image.
    internal sealed class NativeTextureSearch
    {
        internal sealed class Result
        {
            internal NativePixels Pixels;
            internal readonly NativePixels.Settings Layout;
            internal readonly Dictionary<int, NativeTextureBake> Inputs = new Dictionary<int, NativeTextureBake>();
            internal Result(NativePixels pixels)
            {
                Pixels = pixels;
                Layout = pixels.Layout;
            }
        }

        private readonly NativeTextureOptions options;
        private readonly Dictionary<Texture2D, NativeTextureRefusal> failures = new Dictionary<Texture2D, NativeTextureRefusal>();
        private readonly NativeTransform[] alternatives;
        // Bound editor work separately from the retained-resource allowance.
        private long remainingTexels, remainingBytes;

        internal NativeTextureSearch(NativeTextureOptions options)
        {
            this.options = options;
            remainingTexels = options.Texels;
            remainingBytes = options.Bytes;
            alternatives = NativeTextureBake.Alternatives(options).ToArray();
        }

        private static long TexelCount(Texture2D texture)
        {
            long count = 0;
            int width = texture.width, height = texture.height, mips = texture.mipmapCount;
            for (int mip = 0; mip < mips; mip++)
                count += (long)Math.Max(1, width >> mip) * Math.Max(1, height >> mip);
            return count;
        }

        internal NativeTextureRefusal ReadMap(Texture2D texture, out NativeTextureSource source)
        {
            source = null;
            var reason = NativeTextureSource.Availability(texture, false);
            if (reason != NativeTextureRefusal.None) return reason;
            if (texture.format != TextureFormat.RGBA32) return NativeTextureRefusal.UnsupportedFormat;
            var count = TexelCount(texture);
            if (count > remainingTexels) return NativeTextureRefusal.CaptureLimit;
            remainingTexels -= count;
            return NativeTextureSource.Read(texture, false, out source);
        }

        internal bool ReserveMap(long bytes)
        {
            if (bytes > remainingBytes) return false;
            remainingBytes -= bytes;
            return true;
        }

        internal void ReleaseMap(long bytes) => remainingBytes += bytes;

        internal void Release(Result rejected)
        {
            remainingBytes += rejected.Pixels.Bytes;
            rejected.Pixels = null;
        }

        internal IEnumerable<Result> Group(List<int> bucket, Func<int, Material> source,
            (string Color, string Texture, bool Mask) route, Func<int, float> limit, long extra,
            Action<int, string, string> refuse)
        {
            var batches = new Dictionary<(Hash128, float), List<Result>>();
            // A whole bucket of nonmatching 4K inputs must not become a
            // bucket of 4K copies. Keep one provisional image per recipe.
            // Older singletons retain only their key and measured evidence.
            var pending = new Dictionary<NativeTransform, Result>();
            // Reserve a common prefix only for eligible inputs. Drop known
            // refusals before costing, regardless of their slot order.
            bool Valid(IGrouping<(Color Color, float Limit), int> inputs)
            {
                float alpha = inputs.Key.Color.a;
                if (!float.IsNaN(alpha) && !float.IsInfinity(alpha)) return true;
                foreach (int i in inputs) refuse(i, route.Texture, "invalid material alpha");
                return false;
            }
            var work = bucket.GroupBy(i => (Texture2D)source(i).GetTexture(route.Texture))
                .Select(uses => (Uses: uses, Inputs: uses.GroupBy(i => (Color: route.Mask ?
                    new Color(source(i).GetFloat(route.Color), 1, 1, 1) : source(i).GetColor(route.Color),
                    Limit: limit(i))).Where(Valid).ToArray()))
                .Where(item => item.Inputs.Length != 0).ToArray();
            NativePixels.Settings[] reusable = null;
            foreach (var item in work)
            {
                var texture = item.Uses.Key;
                if (failures.ContainsKey(texture)) continue;
                var unavailable = NativeTextureSource.Availability(texture, options.StreamingLoss);
                if (unavailable != NativeTextureRefusal.None) failures.Add(texture, unavailable);
            }

            long replay = 0;
            IEnumerable<(int Start, int End)> Rounds()
            {
                int start = 0;
                while (start < alternatives.Length)
                {
                    long pass = work.Sum(item => failures.ContainsKey(item.Uses.Key) ? 0 :
                        TexelCount(item.Uses.Key) * item.Inputs.Length);
                    if (pass == 0) break;
                    int rounds = (int)Math.Min(alternatives.Length - start, remainingTexels / pass);
                    if (rounds == 0 && start > 0) break;
                    // When even a full base pass cannot fit, smaller subsets
                    // can still be useful. The per-input charge remains hard.
                    int end = start + Math.Max(1, rounds);
                    replay = Math.Max(0, remainingTexels - pass * (end - start));
                    int before = failures.Count;
                    yield return (start, end);
                    start = end;
                    // A CPU/GPU disagreement may only become visible during
                    // acquisition. Spend its unused reservation on the next
                    // complete rounds, never retry an already measured recipe.
                    if (before == failures.Count) break;
                    reusable = null;
                }
                foreach (var item in work)
                {
                    bool failed = failures.TryGetValue(item.Uses.Key, out var refusal);
                    if (!failed && start == alternatives.Length) continue;
                    foreach (int index in item.Uses)
                        refuse(index, route.Texture, (failed ? refusal : NativeTextureRefusal.CaptureLimit).ToString());
                }
            }

            foreach (var (start, end) in Rounds())
            foreach (var (uses, batchesForTexture) in work)
            {
                var texture = uses.Key;
                NativeTextureSource image = null;
                if (failures.ContainsKey(texture)) continue;
                var reason = remainingTexels < TexelCount(texture) ? NativeTextureRefusal.CaptureLimit :
                    NativeTextureSource.Read(texture, options.StreamingLoss, out image);
                if (reason != NativeTextureRefusal.None)
                {
                    failures.Add(texture, reason);
                    continue;
                }
                foreach (var inputs in batchesForTexture)
                {
                    var color = inputs.Key.Color;
                    float alpha = color.a;
                    color.a = 1;
                    for (int round = start; round < end; round++)
                    {
                        var transform = alternatives[round];
                        long cost = image.Rgba.Length / 4;
                        if (cost > remainingTexels)
                        {
                            foreach (int i in inputs) refuse(i, route.Texture, NativeTextureRefusal.CaptureLimit.ToString());
                            break;
                        }
                        remainingTexels -= cost;
                        reason = NativeTextureBake.TryBuild(image, color, route.Mask, transform, inputs.Key.Limit,
                            out var proof, out var pixels);
                        if (reason != NativeTextureRefusal.None)
                        {
                            foreach (int i in inputs) refuse(i, route.Texture, transform + ": " + reason);
                            continue;
                        }
                        // A generated image outside the avatar allowance can
                        // only help if an unchanged peer could supply it. Do
                        // not let it crowd out an affordable encoding here.
                        if (pixels.Bytes > extra && !proof.Reuse)
                        {
                            reusable ??= work.Where(item => !failures.ContainsKey(item.Uses.Key) && !item.Uses.Key.streamingMipmaps &&
                                item.Inputs.Any(g => g.Key.Color.r == 1 && g.Key.Color.g == 1 && g.Key.Color.b == 1))
                                .Select(item => new NativePixels.Settings(item.Uses.Key)).ToArray();
                            if (!reusable.Any(layout => layout.Matches(pixels.Layout)))
                            {
                                foreach (int i in inputs) refuse(i, route.Texture,
                                    transform + " needs " + pixels.Bytes + " bytes. Check Extra Memory");
                                continue;
                            }
                        }
                        var key = (pixels.Fingerprint, alpha);
                        if (!batches.TryGetValue(key, out var matches)) batches.Add(key, matches = new List<Result>());
                        Result group = null;
                        foreach (var match in matches)
                        {
                            if (!match.Layout.Matches(pixels.Layout)) continue;
                            if (match.Pixels != null)
                            {
                                if (!match.Pixels.SameOutput(pixels)) continue;
                            }
                            else
                            {
                                // A hash hit alone is never permission to share.
                                var first = match.Inputs.First();
                                if (first.Key == inputs.First()) continue;
                                var prior = (Texture2D)source(first.Key).GetTexture(route.Texture);
                                var original = image;
                                var replayCost = TexelCount(prior);
                                if (replay < replayCost || remainingBytes < pixels.Bytes)
                                {
                                    refuse(first.Key, route.Texture, NativeTextureRefusal.CaptureLimit.ToString());
                                    continue;
                                }
                                replay -= replayCost;
                                remainingTexels -= replayCost;
                                if ((prior != texture && NativeTextureSource.Read(prior, options.StreamingLoss, out original) !=
                                     NativeTextureRefusal.None) || !first.Value.Reproduce(original, route.Mask, pixels)) continue;
                                remainingBytes -= pixels.Bytes;
                                match.Pixels = pixels;
                            }
                            group = match;
                            break;
                        }
                        if (group == null)
                        {
                            if (pending.TryGetValue(transform, out var previous) && previous.Inputs.Count == 1)
                            {
                                remainingBytes += previous.Pixels.Bytes;
                                previous.Pixels = null;
                                pending.Remove(transform);
                            }
                            if (pixels.Bytes > remainingBytes)
                            {
                                foreach (int i in inputs) refuse(i, route.Texture, NativeTextureRefusal.CaptureLimit.ToString());
                                continue;
                            }
                            remainingBytes -= pixels.Bytes;
                            matches.Add(group = new Result(pixels));
                            pending[transform] = group;
                        }
                        // Fold comes first. If another representation happens
                        // to match it, keep the original reference and charge.
                        foreach (int i in inputs) group.Inputs.TryAdd(i, proof);
                    }
                }
            }
            var admitted = new List<Result>();
            foreach (var group in batches.Values.SelectMany(x => x))
            {
                if (group.Inputs.Count > 1) admitted.Add(group);
                else if (group.Pixels != null) Release(group);
            }
            if (admitted.Count == 0)
                foreach (int i in bucket) refuse(i, route.Texture, "no compatible baked pixels, sampler or alpha");
            return admitted.OrderBy(g => g.Inputs.Values.Any(b => b.Reuse) ? 0 : g.Pixels.Bytes);
        }
    }

    internal sealed class NativeTextureValidation
    {
        internal delegate NativeTextureRefusal Acquire(Texture2D texture, bool allowLoss, out NativeTextureSource source);
        private readonly Acquire acquire;
        internal NativeTextureValidation(Acquire acquire) => this.acquire = acquire;

        private Texture2D last;
        private NativeTextureSource input, output;
        private readonly HashSet<(Texture2D Source, NativeTextureBake Proof, bool Mask)> measured =
            new HashSet<(Texture2D, NativeTextureBake, bool)>();

        internal void CheckOutput(Texture2D texture, NativePixels expected)
        {
            if (acquire(texture, false, out output) != NativeTextureRefusal.None ||
                !expected.Layout.Matches(output.Layout) || !(output.Blocks != null ? expected.SameOutput(output.Blocks) :
                    expected.Data.SequenceEqual(output.Rgba)))
                throw new InvalidOperationException("The prepared native texture changed before assignment.");
            measured.Clear();
            last = texture;
            input = output;
        }

        internal bool Matches(Texture2D texture, NativeTextureBake proof, bool mask)
        {
            var key = (texture, proof, mask);
            if (measured.Contains(key)) return true;
            if (texture != last)
            {
                if (acquire(texture, proof.Streaming, out input) != NativeTextureRefusal.None) return false;
                last = texture;
            }
            if (!proof.Revalidate(input, mask, output.Rgba)) return false;
            measured.Add(key);
            return true;
        }
    }
}
