using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Runtime;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Alrauna.Amuse.Editor.DryRun
{
    // Only a deliberate inspection creates Unity objects. Keep the two small
    // stills, not a second avatar, writable assignments or the planner's images.
    internal sealed class MaterialAppearance : IDisposable
    {
        internal Texture2D Before { get; private set; }
        internal Texture2D After { get; private set; }
        internal string Refusal { get; private set; }
        private const string Changed = "This slot no longer has the selected transformation. Press Refresh.";

        internal static MaterialAppearance Capture(AmuseAvatarOptimizer settings, BuildTarget target,
            (Renderer Renderer, int Slot, Material Material) use, bool reverse = false)
        {
            var pictures = new MaterialAppearance();
            var owned = new HashSet<Object>();
            try
            {
                pictures.Refusal = pictures.Compare(settings, target, use, reverse, owned);
                return pictures;
            }
            catch
            {
                pictures.Dispose();
                throw;
            }
            finally
            {
                foreach (var item in owned) Object.DestroyImmediate(item);
            }
        }

        private string Compare(AmuseAvatarOptimizer settings, BuildTarget target,
            (Renderer Renderer, int Slot, Material Material) use, bool reverse, HashSet<Object> owned)
        {
            if (use.Renderer == null || use.Material == null || settings == null || settings.AmuseDisabled ||
                settings.transform.parent != null || EditorApplication.isPlayingOrWillChangePlaymode) return Changed;
            var mesh = UnityRendererGeometryExtractor.SharedMeshOf(use.Renderer);
            if (mesh == null || use.Slot < 0 || use.Slot >= mesh.subMeshCount)
                return "Appearance unavailable: no single source submesh for this slot.";
            var slots = use.Renderer.sharedMaterials;
            if (use.Slot >= slots.Length || slots[use.Slot] != use.Material) return Changed;
            var bindings = PreviewAnimatorBindings.Instance;
            if (SurfaceOffers.JoinEnabled(settings) || SurfaceOffers.AnimationEnabled(settings))
            {
                var joined = MergePreview.Compute(settings, target);
                if (joined.Groups.Any(g => g.Destination >= 0 && g.Uses.Contains(use)))
                {
                    var state = new AmusePlatformFinishState { AnimatorBindings = bindings };
                    try
                    {
                        AtlasPass.Prepare(settings.gameObject, state, settings, new List<Object>(), AtlasSourceImage.ReadResident, out _);
                        if (state.PreparedBatches == null || !state.PreparedBatches.TryInspection(use.Renderer, use.Slot,
                            out var staged, out var output)) return Changed;
                        return Render(staged, output, 0);
                    }
                    finally
                    {
                        foreach (var item in state.AmuseOwnedObjects) Object.DestroyImmediate(item);
                    }
                }
            }
            if (settings.AtlasingEnabled)
            {
                var atlas = AtlasPreview.Compute(settings, target, AtlasBudgetLimits.Provider());
                foreach (var set in atlas.PageSets)
                    if (set.Members.Any(m => m.Renderer == use.Renderer && m.SlotIndex == use.Slot && m.Material == use.Material))
                        return Prepared(set.GroupIndex);
            }


            var consent = MaterialSelection.Inputs(settings);
            var preview = MergePreview.Compute(settings, target, out var native);
            if (preview.MappedGroup(use, out var mapped)) return Prepared(mapped);
            var group = preview.Groups.FirstOrDefault(g => g.Uses.Contains(use));
            if (group == null && !preview.NativeSlots.Contains(use)) return Changed;
            var after = group == null ? use : group.Uses[group.CanonicalIndex];
            var material = after.Material;
            if (preview.NativeSlots.Contains(after))
            {
                var prepared = native.Prepare(settings.gameObject, bindings, owned,
                    () => settings != null && consent == MaterialSelection.Inputs(settings), after.Renderer, after.Slot);
                material = prepared[after.Renderer][after.Slot];
            }
            return Render(mesh, material);

            string Prepared(int selected)
            {
                var state = new AmusePlatformFinishState { AnimatorBindings = bindings };
                try
                {
                    var pages = AtlasPass.Prepare(settings.gameObject, state, settings, new List<Object>(),
                        AtlasSourceImage.ReadResident, out _, selected);
                    var output = pages?.Find(page => page.Renderer == use.Renderer && page.HasChange);
                    if (output == null || output.NewSlots[use.Slot] == use.Material)
                        return "Appearance unavailable: AMUSE could not verify the selected settings or resident textures. " +
                            "The preview never reimports textures.";
                    return Render(output.NewMesh, output.NewSlots[use.Slot]);
                }
                finally
                {
                    foreach (var item in state.AmuseOwnedObjects) Object.DestroyImmediate(item);
                }
            }

            string Render(Mesh resultMesh, Material resultMaterial, int destination = -1) =>
                RenderPair(use,mesh,resultMesh,resultMaterial,destination,reverse,1.05f);
        }

        internal static MaterialAppearance Pair(Renderer renderer, int slot, Mesh mesh, Mesh output, Material material,
            int destination, bool reverse, float scale, bool fallback = false)
        {
            var pair = new MaterialAppearance();
            try
            {
                var original = renderer.sharedMaterials[slot];
                if (!fallback) pair.Refusal = pair.RenderPair((renderer,slot,original),mesh,output,material,destination,reverse,scale);
                else
                {
                    var standard = Shader.Find("Standard");
                    if (!standard || original.GetTag("VRCFallback",false) != "Standard" || material.GetTag("VRCFallback",false) != "Standard")
                    { pair.Refusal = "No verified visible fallback preview."; return pair; }
                    Material left = null, right = null;
                    try
                    {
                        left = Simulate(original);
                        right = Simulate(material);
                        // Compare just this source part, not the whole merged draw.
                        pair.Refusal = pair.RenderPair((renderer,slot,left),mesh,mesh,right,slot,reverse,scale);
                    }
                    finally { if (left) Object.DestroyImmediate(left); if (right) Object.DestroyImmediate(right); }
                    Material Simulate(Material source)
                    {
                        var result = new Material(standard) { hideFlags = HideFlags.HideAndDontSave };
                        result.CopyPropertiesFromMaterial(source);
                        result.shaderKeywords = Array.Empty<string>();
                        if (result.GetTexture("_BumpMap")) result.EnableKeyword("_NORMALMAP");
                        result.SetFloat("_Mode",0);
                        result.SetInt("_SrcBlend",1); result.SetInt("_DstBlend",0); result.SetInt("_ZWrite",1);
                        return result;
                    }
                }
                return pair;
            }
            catch { pair.Dispose(); throw; }
        }

        private string RenderPair((Renderer Renderer,int Slot,Material Material) use, Mesh mesh, Mesh resultMesh,
            Material resultMaterial, int destination, bool reverse, float scale)
        {
            var bounds = mesh.GetSubMesh(use.Slot).bounds;
            if (bounds.size == Vector3.zero) bounds = mesh.bounds;
            var radius = bounds.extents.magnitude;
            if (!(radius > 0) || float.IsInfinity(radius)) return "Appearance unavailable: invalid submesh bounds.";
            var block = new MaterialPropertyBlock();
            use.Renderer.GetPropertyBlock(block, use.Slot);
            if (block.isEmpty) use.Renderer.GetPropertyBlock(block);
            var utility = new PreviewRenderUtility();
            var previous = RenderTexture.active;
            try
            {
                var camera = utility.camera;
                camera.orthographic = true;
                camera.orthographicSize = radius * scale;
                camera.nearClipPlane = radius * .1f;
                camera.farClipPlane = radius * 6;
                camera.transform.rotation = reverse ? Quaternion.Euler(0, 180, 0) : Quaternion.identity;
                camera.transform.position = bounds.center - camera.transform.forward * (radius * 3);
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(.18f, .18f, .18f, 1);
                utility.lights[0].intensity = 1.1f;
                utility.lights[0].transform.rotation = camera.transform.rotation * Quaternion.Euler(25, -35, 0);
                utility.lights[1].intensity = .5f;
                utility.lights[1].transform.rotation = camera.transform.rotation * Quaternion.Euler(-30, 130, 0);
                Before = Still(mesh, use.Material);
                After = Still(resultMesh, resultMaterial, destination);
                return null;
            }
            finally
            {
                try { utility.Cleanup(); }
                finally { RenderTexture.active = previous; }
            }

            Texture2D Still(Mesh drawMesh, Material drawMaterial, int index = -1)
            {
                utility.BeginStaticPreview(new Rect(0, 0, 256, 256));
                utility.DrawMesh(drawMesh, Matrix4x4.identity, drawMaterial, index < 0 ? use.Slot : index, block);
                utility.Render();
                var image = utility.EndStaticPreview();
                image.hideFlags = HideFlags.HideAndDontSave;
                return image;
            }
        }

        public void Dispose()
        {
            if (Before != null) Object.DestroyImmediate(Before);
            if (After != null) Object.DestroyImmediate(After);
            Before = After = null;
        }
    }
}
