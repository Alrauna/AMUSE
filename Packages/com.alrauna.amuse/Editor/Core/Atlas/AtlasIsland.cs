using System;
using System.Collections.Generic;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Core.Atlas
{
    // A single translation covers every triangle connected through a vertex.
    // Disconnected shells with touching bounds may be intentionally stacked or
    // share a split seam. Keep those on the rectangular route.
    internal sealed class AtlasIsland
    {
        internal readonly AtlasUvRect Bounds;
        internal readonly IReadOnlyList<int> Vertices;

        private AtlasIsland(AtlasUvRect bounds, List<int> vertices)
        {
            Bounds = bounds;
            Vertices = vertices.AsReadOnly();
        }

        internal static string Split(Vector2[] uv, int[] triangles, out List<AtlasIsland> islands, out bool disconnected)
        {
            islands = new List<AtlasIsland>();
            disconnected = false;
            if (triangles.Length == 0 || triangles.Length % 3 != 0) return "Missing island triangles.";
            var parent = new int[uv.Length];
            foreach (var v in triangles) parent[v] = v;
            int Root(int v)
            {
                while (parent[v] != v)
                {
                    parent[v] = parent[parent[v]];
                    v = parent[v];
                }
                return v;
            }
            bool degenerate = false;
            for (int i = 0; i < triangles.Length; i += 3)
            {
                int a = triangles[i], b = triangles[i + 1], c = triangles[i + 2];
                var ab = uv[b] - uv[a];
                var ac = uv[c] - uv[a];
                degenerate |= (double)ab.x * ac.y == (double)ab.y * ac.x;
                int root = Root(a);
                parent[Root(b)] = root;
                parent[Root(c)] = root;
            }
            var byRoot = new Dictionary<int, List<int>>();
            var components = new List<List<int>>();
            var seen = new HashSet<int>();
            foreach (int v in triangles)
            {
                if (!seen.Add(v)) continue;
                var root = Root(v);
                if (!byRoot.TryGetValue(root, out var vertices))
                {
                    disconnected |= components.Count != 0;
                    if (components.Count == 256) return "UV island search limit.";
                    byRoot.Add(root, vertices = new List<int>());
                    components.Add(vertices);
                }
                vertices.Add(v);
            }
            if (degenerate) return "Degenerate UV island.";
            foreach (var vertices in components)
            {
                var min = Vector2.one;
                var max = Vector2.zero;
                foreach (int v in vertices)
                {
                    min = Vector2.Min(min, uv[v]);
                    max = Vector2.Max(max, uv[v]);
                }
                foreach (var other in islands)
                {
                    var b = other.Bounds;
                    if (max.x >= b.MinU && min.x <= b.MaxU && max.y >= b.MinV && min.y <= b.MaxV)
                        return "Overlapping UV islands or an unproven split seam.";
                }
                islands.Add(new AtlasIsland(new AtlasUvRect(min.x, min.y, max.x, max.y), vertices));
            }
            return null;
        }

        // At every protected mip the transform is an integer translation
        // in texel space. Check the full support box, not a few UV samples.
        // Equal adjacent levels imply equal trilinear transitions for every
        // blend fraction; diagonal and oblique taps are subsets of the box.
        internal static bool Covers(AtlasUvRect bounds, AtlasPlacement placement, int width, int height, int levels)
        {
            var sampler = placement.Sampler;
            if (sampler.MipBias != 0 || !Mathf.IsPowerOfTwo(width) || !Mathf.IsPowerOfTwo(height)) return false;
            var taps = sampler.AnisoLevel == 0 ? 1 : AtlasPlacementPlanner.BorderedAnisoRatio;
            int scale = 1 << (levels - 1);
            int radius = (taps + 1) * scale;
            return ((placement.PageX | placement.PageY | placement.SourceX | placement.SourceY |
                     placement.Width | placement.Height | width | height) & (scale - 1)) == 0 &&
                   bounds.MinU * width >= placement.SourceX + radius &&
                   bounds.MinV * height >= placement.SourceY + radius &&
                   bounds.MaxU * width <= placement.SourceX + placement.Width - radius &&
                   bounds.MaxV * height <= placement.SourceY + placement.Height - radius;
        }
    }
}
