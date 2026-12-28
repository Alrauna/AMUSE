using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Core.Merge
{
    internal enum RendererJoinRefusal
    {
        None, Policy, Visibility, Space, RendererState, Reference, Mesh, Skin, BlendShape, Animation, Downstream, Budget, NoSaving
    }

    internal sealed class RendererJoinFacts
    {
        internal readonly int Index, DownstreamIndex, RendererId, MeshId, Vertices, Stride, Frames, Bones, Weights;
        internal readonly long Indices, RemapVertices;
        internal readonly string Path, State;
        internal readonly Hash128 Content;
        internal readonly IReadOnlyList<int> Orders;
        internal readonly IReadOnlyList<string> Shapes;
        internal readonly RendererJoinRefusal Refusal;

        internal RendererJoinFacts(int index, int downstreamIndex, int renderer, int mesh, string path, int[] orders,
            RendererJoinRefusal refusal, string state = null, Hash128 content = default, int vertices = 0, int stride = 0,
            long indices = 0, long remapVertices = 0, int frames = 0, int bones = 0, int weights = 0, string[] shapes = null)
        {
            Index = index;
            DownstreamIndex = downstreamIndex;
            RendererId = renderer;
            MeshId = mesh;
            Path = path;
            Orders = Array.AsReadOnly(orders);
            Refusal = refusal;
            State = state;
            Content = content;
            Vertices = vertices;
            Stride = stride;
            Indices = indices;
            RemapVertices = remapVertices;
            Frames = frames;
            Bones = bones;
            Weights = weights;
            Shapes = Array.AsReadOnly(shapes ?? Array.Empty<string>());
        }

        internal bool Matches(RendererJoinFacts live) => live != null && live.Refusal == RendererJoinRefusal.None &&
            live.RendererId == RendererId && live.MeshId == MeshId && live.Index == Index && live.DownstreamIndex == DownstreamIndex && live.Path == Path &&
            State == live.State && Content == live.Content && Orders.SequenceEqual(live.Orders) && Shapes.SequenceEqual(live.Shapes);
    }
}
