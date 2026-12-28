using System;
using Alrauna.Amuse.Editor.Core.Evidence;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace Alrauna.Amuse.Editor.Core.Atlas
{
    [Flags]
    internal enum SurfaceChanges { None = 0, Tint = 1, ShadowInput = 2, BacklightInput = 4 }

    internal readonly struct SurfaceInput
    {
        internal readonly string Property;
        internal readonly int Id, Width, Height, Mips;
        internal readonly GraphicsFormat Format;
        internal readonly AtlasSamplerFacts Sampler;
        internal readonly Vector4 Transform;

        internal SurfaceInput(string property, int id, int width, int height, int mips, GraphicsFormat format,
            AtlasSamplerFacts sampler, Vector4 transform)
        {
            Property = property;
            Id = id;
            Width = width;
            Height = height;
            Mips = mips;
            Format = format;
            Sampler = sampler;
            Transform = transform;
        }
    }

    internal readonly struct SurfaceRecipe
    {
        internal const string Shadow = "_ShadowStrengthMask", Backlight = "_BacklightColorTex";
        internal const SurfaceChanges Routes = SurfaceChanges.ShadowInput | SurfaceChanges.BacklightInput;
        internal readonly SurfaceChanges Changes;
        internal readonly Color OriginalTint;
        internal readonly float RgbLimit;
        internal readonly int VariantId;
        internal readonly string OriginalKey;
        internal readonly SurfaceInput Mask, Light;
        internal readonly bool Poiyomi, ToneCorrection, Untagged;
        internal readonly string Features;
        internal bool Generated => (Changes & Routes) != 0;
        internal bool Tint => (Changes & SurfaceChanges.Tint) != 0;

        internal SurfaceRecipe(SurfaceChanges changes, Color tint, float limit, int variantId, string key,
            SurfaceInput mask, SurfaceInput light, bool poiyomi, bool toneCorrection, bool untagged, string features)
        {
            Changes = changes;
            OriginalTint = tint;
            RgbLimit = limit;
            VariantId = variantId;
            OriginalKey = key;
            Mask = mask;
            Light = light;
            Poiyomi = poiyomi;
            ToneCorrection = toneCorrection;
            Untagged = untagged;
            Features = features;
        }

        internal SurfaceRecipe WithVariant(int id) => new SurfaceRecipe(Changes, OriginalTint, RgbLimit,
            id, OriginalKey, Mask, Light, Poiyomi, ToneCorrection, Untagged, Features);

        internal static bool Routed(SurfaceChanges changes, string property) =>
            property == Shadow && (changes & SurfaceChanges.ShadowInput) != 0 ||
            property == Backlight && (changes & SurfaceChanges.BacklightInput) != 0;
    }
}
