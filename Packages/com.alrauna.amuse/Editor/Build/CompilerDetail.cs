using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Core;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.DryRun;
using Alrauna.Amuse.Editor.Host;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Alrauna.Amuse.Editor.Build
{
    internal sealed class CompilerDetail
    {
        internal readonly CompilerPermissions.Grant Request;
        internal readonly string Description;
        internal readonly int Order;
        internal readonly string PreviewKey;
        internal readonly Hash128[] Streamed;
        internal Hash128 ReviewedDemand;
        internal bool AcceptDetail, AcceptStreaming, AcceptFallback;
        internal CompilerDetail(int order, CompilerPermissions.Grant grant, string description, Texture2D[] sources)
        {
            Streamed = sources.Where(t => t.streamingMipmaps).Select(t => CompilerInventory.StreamId(t)).ToArray();
            Order = order;
            Request = grant;
            Description = description;
            PreviewKey = grant.Scope + ":" + grant.MaxDroppedMips + ":" + grant.Exposure;
        }

        internal static string Scope(string avatar, string role, IEnumerable<Texture2D> textures)
        {
            if (string.IsNullOrEmpty(avatar)) return null;
            var h = Hash128.Compute(avatar);
            h.Append(role.Length); h.Append(role);
            foreach (var image in textures)
            {
                if (!(MaterialPolicyInputs.Original(image) is Texture2D original) || !original ||
                    !AssetDatabase.TryGetGUIDAndLocalFileIdentifier(original,out string guid,out long id) || id == 0 ||
                    !Guid.TryParse(guid,out var parsed) || parsed == Guid.Empty) return null;
                var path = AssetDatabase.GetAssetPath(original);
                if (string.IsNullOrEmpty(path)) return null;
                var dependency = AssetDatabase.GetAssetDependencyHash(path);
                if (!dependency.isValid || EditorUtility.IsDirty(original)) return null;
                h.Append(guid); h.Append(ref id); h.Append(ref dependency);
                h.Append(image.imageContentsHash.ToString()); h.Append(image.width); h.Append(image.height);
                h.Append(image.ignoreMipmapLimit ? 1 : 0); h.Append(image.mipmapLimitGroup ?? string.Empty);
                h.Append(image.mipmapCount); h.Append(image.activeMipmapLimit); h.Append((int)image.graphicsFormat);
                h.Append((int)image.filterMode); h.Append(image.mipMapBias); h.Append(image.anisoLevel);
                h.Append((int)image.wrapModeU); h.Append((int)image.wrapModeV);
                h.Append(image.streamingMipmaps ? 1 : 0); h.Append(image.streamingMipmapsPriority);
            }
            return h.ToString();
        }

        internal static bool Acquire(Texture2D texture, int levels, out AtlasSourceImage image) =>
            !texture.streamingMipmaps && AtlasSourceImage.ReadResident(texture,levels,out image) ||
            AtlasPass.AcquireThroughStreamingEvidence(texture,levels,out image);

        internal static Texture2D Reduce(Texture2D source, int drop)
        {
            if (!source || drop is < 1 or > 2 || source.mipmapCount <= drop || source.activeMipmapLimit != 0 ||
                !Mathf.IsPowerOfTwo(source.width) || !Mathf.IsPowerOfTwo(source.height) ||
                (source.width >> drop) < 4 || (source.height >> drop) < 4 ||
                !Acquire(source,source.mipmapCount,out var image)) return null;
            Texture2D result = null;
            try
            {
                result = new Texture2D(source.width >> drop,source.height >> drop,source.format,source.mipmapCount-drop,!source.isDataSRGB)
                {
                    name = "AMUSE color mip suffix", filterMode = source.filterMode, anisoLevel = source.anisoLevel,
                    wrapModeU = source.wrapModeU, wrapModeV = source.wrapModeV, mipMapBias = source.mipMapBias
                };
                if (result.graphicsFormat != source.graphicsFormat || result.mipmapCount != source.mipmapCount - drop) return null;
                for (int level = 0; level < source.mipmapCount; level++)
                {
                    var decoded = new Texture2D(Math.Max(1,source.width >> level),Math.Max(1,source.height >> level),
                        source.format,false,!source.isDataSRGB);
                    try
                    {
                        decoded.LoadRawTextureData(image.RawLevels[level]);
                        if (decoded.GetPixels32().Any(c => c.a != 255)) return null;
                    }
                    finally { Object.DestroyImmediate(decoded); }
                    if (level >= drop) result.SetPixelData(image.RawLevels[level],level-drop,0);
                }
                result.Apply(false,false);
                for (int i = 0; i < result.mipmapCount; i++)
                    if (!result.GetPixelData<byte>(i).AsReadOnlySpan().SequenceEqual(image.RawLevels[i+drop]))
                        throw new InvalidOperationException("The reduced texture changed during upload.");
                var ready = result;
                result = null;
                return ready;
            }
            finally { if (result) Object.DestroyImmediate(result); }
        }
    }

    internal sealed class CompilerPreview : IDisposable
    {
        internal readonly List<MaterialAppearance> Views = new();
        internal Texture2D Original, Reduced;
        internal bool Fallback;
        internal bool Visible { get; private set; }
        internal void Capture(Renderer renderer, int slot, Mesh mesh, Mesh output, Material material, int destination)
        {
            foreach (var scale in new[] { .55f,1.05f,3f })
            foreach (var reverse in new[] { false,true })
            {
                var view = MaterialAppearance.Pair(renderer,slot,mesh,output,material,destination,reverse,scale,Fallback);
                Views.Add(view);
                if (view.Refusal != null) { Visible = false; return; }
                Visible |= Drawn(view.Before) && Drawn(view.After);
            }
            Original = Crop(renderer.sharedMaterials[slot].mainTexture as Texture2D);
            Reduced = Crop(material.mainTexture as Texture2D);
        }
        private static bool Drawn(Texture2D image)
        {
            var pixels = image.GetPixels32();
            return pixels.Length > 0 && pixels.Any(p => !p.Equals(pixels[0]));
        }
        private static Texture2D Crop(Texture2D source)
        {
            if (!source || !CompilerDetail.Acquire(source,1,out var image)) return null;
            int side = Math.Min(128,Math.Min(source.width,source.height));
            var result = new Texture2D(side,side,TextureFormat.RGBA32,false,!source.isDataSRGB) { hideFlags = HideFlags.HideAndDontSave };
            var pixels = new Color32[side*side];
            for (int y = 0; y < side; y++)
                Array.Copy(image.Level0, ((source.height-side)/2+y)*source.width+(source.width-side)/2,pixels,y*side,side);
            result.SetPixels32(pixels); result.Apply(false);
            return result;
        }
        public void Dispose()
        {
            foreach (var pair in Views) pair.Dispose();
            Views.Clear();
            if (Original) Object.DestroyImmediate(Original);
            if (Reduced) Object.DestroyImmediate(Reduced);
        }
    }
}
