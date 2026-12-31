using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Core;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.Host;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Build
{
    internal sealed partial class CompilerPortfolio
    {
        private readonly Dictionary<string,CompilerDetail[]> requests = new();
        private CompilerTargetCheck.Receipt Receipt => CompilerTargetCheck.For(Root);
        private bool Exploring(int type) => Receipt?.Measuring == true && (CompilerComparison.Explore & type) == type;
        private bool Authorized(CompilerRecipe recipe) => !recipe.Compromise || recipe.Operations.All(id =>
            !requests.TryGetValue(id,out var changes) || changes.All(row => Receipt?.Grants?.Allows(row.Request) == true));

        private CompilerDetail[] Review(int[] orders, Texture2D[] sources, string destination, int drop,
            StreamingImpact impact, long bytes, string operation = null, bool simpler = false)
        {
            var receipt = Receipt;
            if (receipt == null || string.IsNullOrEmpty(receipt.AvatarKey) || sources.Length == 0) return null;
            var rows = new List<CompilerDetail>();
            string useSet = string.Join(",",orders.Select(i => input.Uses[i].Renderer + ":" + input.Uses[i].Slot));
            foreach (var order in orders)
            {
                var slot = input.Slots[order];
                var path = AnimationUtility.CalculateTransformPath(slot.Renderer.transform,Root.transform);
                var profile = CompilerInventory.Consumer(slot.Renderer,UnityRendererGeometryExtractor.SharedMeshOf(slot.Renderer));
                var version = AssetDatabase.GetAssetDependencyHash(AssetDatabase.GetAssetPath(slot.Material.shader));
                if (!version.isValid) return null;
                string scope = CompilerDetail.Scope(receipt.AvatarKey, version + ":" + operation + ":" + profile + ":" + destination + ":" + slot.Material.shader.name +
                    ":" + path + ":" + slot.SlotIndex + ":" + useSet, sources);
                if (scope == null) return null;
                var request = new CompilerPermissions.Grant { Scope = scope, MaxDroppedMips = drop, SimplerFallback = simpler,
                    Impact = impact, Exposure = bytes };
                var t = sources[0];
                string dimensions = drop > 0 ? $"{t.width} × {t.height} to {t.width >> drop} × {t.height >> drop}" :
                    string.Join(", ",sources.Select(s => $"{s.width} × {s.height}"));
                rows.Add(new CompilerDetail(order,request,$"{path}, slot {slot.SlotIndex + 1}: {destination}. {dimensions}.",sources));
            }
            return rows.ToArray();
        }

        private void Details()
        {
            if (Receipt == null || !Exploring(1) && Receipt.Grants?.Entries.Any() != true) return;
            for (int i = 0; i < input.Slots.Count; i++)
            {
                int order = i;
                var slot = input.Slots[i];
                if (!input.Uses[i].Writable ||
                    !policies[i].Allows(Exclusion.Bake | Exclusion.Approximate) || !MergeUseCapture.StaticSurface(slot) ||
                    !(slot.Material.mainTexture is Texture2D source) || source.mipmapCount < 2 ||
                    slot.Material.GetTexturePropertyNameIDs().Any(id => id != Shader.PropertyToID("_MainTex") &&
                        slot.Material.GetTexture(id) == source && id != Shader.PropertyToID("_BaseMap") && id != Shader.PropertyToID("_BaseColorMap")) ||
                    (source.streamingMipmaps && !Exploring(2) && !Receipt.Grants.Entries.Any())) continue;
                var uses = new[] { i };
                for (int drop = 1; drop <= 2 && source.mipmapCount > drop; drop++)
                {
                    int level = drop;
                    int w = source.width >> drop, h = source.height >> drop;
                    if (w < 4 || h < 4) continue;
                    long bytes = UnityTextureFormats.Instance.TextureBytes(w,h,source.graphicsFormat,source.mipmapCount-drop);
                    long exposure = source.streamingMipmaps ? bytes : 0;
                    var rows = Review(uses,new[]{source},"Main color",level,source.streamingMipmaps ? StreamingImpact.Lost : StreamingImpact.Preserved,exposure);
                    if (rows == null) { blockers.Add("Texture review needs stable source assets."); continue; }
                    var id = Key("detail:" + level + ":" + rows[0].Request.Scope,uses);
                    var d = new long[(int)Metric.Count];
                    long credit = Released(uses,new[]{source},Shader.PropertyToID("_MainTex"),false);
                    d[(int)Metric.Textures] = bytes - credit;
                    d[(int)Metric.Resident] = bytes - (source.streamingMipmaps ? 0 : credit);
                    d[(int)Metric.Exposure] = exposure;
                    Add(id,"Reduced texture detail",uses,0,d,Writers(uses),stage =>
                    {
                        var reduced = CompilerDetail.Reduce(source,level);
                        if (!reduced) { stage.Refusal = "Cannot verify every opaque color mip."; return; }
                        stage.Own(reduced);
                        var material = stage.Own(new Material(slot.Material));
                        foreach (int prop in material.GetTexturePropertyNameIDs())
                            if (material.GetTexture(prop) == source) material.SetTexture(prop,reduced);
                        var slots = slot.Renderer.sharedMaterials;
                        slots[slot.SlotIndex] = material;
                        var mesh = UnityRendererGeometryExtractor.SharedMeshOf(slot.Renderer);
                        stage.Assign(slot.Renderer,mesh,slots);
                        Preview(rows[0],mesh,material,slot.SlotIndex);
                    },exposure > 0 ? 3 : 1,review:rows);
                }
            }
        }

        private void Preview(CompilerDetail row, Mesh output, Material material, int destination)
        {
            if (Receipt?.Measuring != true || !CompilerComparison.Running) return;
            var slot = input.Slots[row.Order];
            CompilerComparison.Preview(row,slot.Renderer,slot.SlotIndex,UnityRendererGeometryExtractor.SharedMeshOf(slot.Renderer),output,material,destination);
        }
    }
}
