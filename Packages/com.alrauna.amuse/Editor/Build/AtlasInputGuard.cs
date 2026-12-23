using System;
using System.Collections.Generic;
using Alrauna.Amuse.Editor.Core.Atlas;
using Alrauna.Amuse.Editor.Host;
using nadena.dev.ndmf.animator;
using UnityEngine;
using UnityEngine.Rendering;

namespace Alrauna.Amuse.Editor.Build
{
    // Asset readback can run import callbacks. A slot identity check alone
    // misses in-place UV, texture, material and controller changes.
    internal sealed class AtlasInputGuard
    {
        private readonly Dictionary<Renderer, (Mesh Mesh, Hash128 Content)> geometry = new();
        private readonly Dictionary<Texture, (uint Revision, Hash128 Content)> images = new();

        internal AtlasInputGuard(AtlasAnalysisResult analysis)
        {
            for (int g = 0; g < analysis.Plans.Count; g++)
            {
                // Budget and selection losers can become winners after a withdrawal.
                var refusal = analysis.Verdicts[g].Refusal;
                if (refusal != AtlasUseRefusal.None && refusal != AtlasUseRefusal.AvatarBudget &&
                    refusal != AtlasUseRefusal.Selection) continue;
                foreach (int i in analysis.Plans[g].AdmittedUseIndices)
                {
                    var slot = analysis.AdmittedOutcomes[i];
                    if (!geometry.ContainsKey(slot.Renderer))
                    {
                        var mesh = UnityRendererGeometryExtractor.SharedMeshOf(slot.Renderer);
                        geometry.Add(slot.Renderer, (mesh, Content(mesh)));
                    }
                    Remember(slot.MemberTexture);
                    foreach (var companion in slot.Use.Companions) Remember(slot.Material.GetTexture(companion.Property));
                }
            }
        }

        private void Remember(Texture texture)
        {
            if (!images.ContainsKey(texture)) images.Add(texture, (texture.updateCount, texture.imageContentsHash));
        }

        private static Hash128 Content(Mesh mesh)
        {
            using var data = Mesh.AcquireReadOnlyMeshData(mesh);
            var view = data[0];
            var hash = new Hash128();
            for (int i = 0; i < view.vertexBufferCount; i++) hash.Append(view.GetVertexData<byte>(i));
            if (view.indexFormat == IndexFormat.UInt16) hash.Append(view.GetIndexData<ushort>());
            else hash.Append(view.GetIndexData<uint>());
            for (int i = 0; i < view.subMeshCount; i++)
            {
                var sub = view.GetSubMesh(i);
                hash.Append(ref sub);
            }
            return hash;
        }

        internal void Verify(GameObject root, CommittedControllerGraphResult graph, IPlatformAnimatorBindings bindings,
            int levels, AtlasAnalysisResult analysis, IEnumerable<int> selected)
        {
            const string changed = "Atlas inputs changed during preparation.";
            var fresh = AtlasUseCapture.Capture(root, graph, bindings, levels);
            var checkedRenderers = new HashSet<Renderer>();
            var exactLayout = new HashSet<int>();
            for (int g = 0; g < analysis.Plans.Count; g++)
                if (analysis.Verdicts[g].Refusal == AtlasUseRefusal.None && analysis.Plans[g].Pages.Count != 0 &&
                    analysis.Plans[g].Pages[0].ExactTail) exactLayout.UnionWith(analysis.Plans[g].AdmittedUseIndices);
            foreach (int i in selected)
            {
                var slot = analysis.AdmittedOutcomes[i];
                var use = slot.Use;
                var current = fresh[use.CaptureOrder];
                var live = current.Use;
                if (live == null || current.Cohort != slot.Cohort || live.SourceTextureInstanceId != use.SourceTextureInstanceId ||
                    live.SourceWidth != use.SourceWidth || live.SourceHeight != use.SourceHeight ||
                    live.SourceMipCount != use.SourceMipCount || live.UvRect != use.UvRect ||
                    exactLayout.Contains(i) && MaterialKeyWalker.UnmappedFallback(current) != null ||
                    !AtlasGroupKey.FromUse(use).Equals(AtlasGroupKey.FromUse(live)))
                    throw new InvalidOperationException(changed);
                Check(slot.MemberTexture);
                for (int j = 0; j < use.Companions.Count; j++)
                {
                    var route = use.Companions[j];
                    if (route.SourceTextureInstanceId != live.Companions[j].SourceTextureInstanceId ||
                        route.SourceMipCount != live.Companions[j].SourceMipCount)
                        throw new InvalidOperationException(changed);
                    Check(slot.Material.GetTexture(route.Property));
                }
                if (!checkedRenderers.Add(slot.Renderer)) continue;
                var original = geometry[slot.Renderer];
                var mesh = UnityRendererGeometryExtractor.SharedMeshOf(slot.Renderer);
                if (mesh != original.Mesh || mesh == null || Content(mesh) != original.Content)
                    throw new InvalidOperationException(changed);
            }

            void Check(Texture texture)
            {
                if (texture == null || !images.TryGetValue(texture, out var image) ||
                    texture.updateCount != image.Revision || texture.imageContentsHash != image.Content)
                    throw new InvalidOperationException(changed);
            }
        }
    }
}
