using System;
using System.Collections.Generic;
using Alrauna.Amuse.Editor.Core.Semantics;

namespace Alrauna.Amuse.Editor.Core.Merge
{
    internal enum LayoutBlocker
    {
        Protected, UnknownWriter, UnsupportedCoordinate, DifferentInput,
        SharedVertexCost, IncompatibleState, SharedResource, UnavailableEvidence
    }

    internal sealed class SurfaceUse
    {
        internal readonly int Renderer, Slot, Original, Normalized;
        internal readonly UvMapping Mapping;
        internal readonly IReadOnlyList<int> Vertices;
        internal readonly LayoutBlocker? Blocker;
        internal readonly MergeUseRefusal Refusal;
        internal readonly string Detail;
        internal bool Writable => Blocker == null && Refusal == MergeUseRefusal.None;

        internal SurfaceUse(int renderer, int slot, int original, int normalized, UvMapping mapping,
            int[] vertices, LayoutBlocker? blocker = null, MergeUseRefusal refusal = MergeUseRefusal.None,
            string detail = null)
        {
            if (renderer < 0 || slot < 0 || mapping.Channel != 0 || Array.Exists(vertices, v => v < 0))
                throw new ArgumentException("Invalid surface coordinates or indices.");
            Renderer = renderer;
            Slot = slot;
            Original = original;
            Normalized = normalized;
            Mapping = mapping;
            Vertices = Array.AsReadOnly((int[])vertices.Clone());
            Blocker = blocker;
            Refusal = refusal;
            Detail = detail;
        }
    }

    internal sealed class SurfaceLayout
    {
        internal sealed class Group
        {
            internal readonly int Renderer, Retained;
            internal readonly IReadOnlyList<int> Slots;
            internal readonly IReadOnlyList<UvMapping?> Mappings;
            internal Group(IReadOnlyList<SurfaceUse> uses, int start, int count, bool normalize)
            {
                Renderer = uses[start].Renderer;
                var slots = new int[count];
                var maps = new UvMapping?[count];
                Retained = normalize ? -1 : uses[start].Slot;
                for (int i = 0; i < count; i++)
                {
                    var use = uses[start + i];
                    slots[i] = use.Slot;
                    if (!normalize) continue;
                    if (!use.Mapping.IsIdentity) maps[i] = use.Mapping;
                    else if (Retained < 0) Retained = use.Slot;
                }
                Slots = Array.AsReadOnly(slots);
                Mappings = Array.AsReadOnly(maps);
            }
        }

        internal readonly struct Issue
        {
            internal readonly int Renderer, Slot, Peer;
            internal readonly LayoutBlocker Reason;
            internal readonly string Detail;
            internal readonly MergeUseRefusal Refusal;

            internal Issue(int renderer, int slot, int peer, LayoutBlocker reason, string detail,
                MergeUseRefusal refusal = MergeUseRefusal.None)
            {
                Renderer = renderer;
                Slot = slot;
                Peer = peer;
                Reason = reason;
                Detail = detail;
                Refusal = refusal;
            }
        }
        internal readonly IReadOnlyList<Group> Groups;
        internal readonly IReadOnlyList<Issue> Blockers;
        internal readonly int Removed, RemappedVertices, ChangedSlots;
        internal int ExtraVertices => 0;
        internal SurfaceLayout(List<Group> groups, List<Issue> blockers, int removed, int vertices, int changed)
        {
            Groups = groups.AsReadOnly();
            Blockers = blockers.AsReadOnly();
            Removed = removed;
            RemappedVertices = vertices;
            ChangedSlots = changed;
        }
    }
}
