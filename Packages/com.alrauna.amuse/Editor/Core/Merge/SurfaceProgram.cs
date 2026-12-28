using System;
using Alrauna.Amuse.Editor.Core.Atlas;

namespace Alrauna.Amuse.Editor.Core.Merge
{
    internal static class SurfaceProgram
    {
        internal const string Refusal = "The shader cannot preserve these texture inputs.";
        internal const string Region = "_AmuseRegionB", InverseA = "_AmuseInverseA", InverseB = "_AmuseInverseB";
        internal const string MaskB = "_AmuseShadowB", LightB = "_AmuseBacklightB";
        internal const string Vectors = "float4 _AmuseRegionB, _AmuseInverseA, _AmuseInverseB;";

        internal static string Properties(SurfaceChanges changes)
        {
            string result = Vector(Region) + Vector(InverseA) + Vector(InverseB);
            if ((changes & SurfaceChanges.ShadowInput) != 0) result += Texture(MaskB);
            if ((changes & SurfaceChanges.BacklightInput) != 0) result += Texture(LightB);
            return result;

            string Vector(string name) => "[HideInInspector] " + name + " (\"\", Vector) = (0,0,0,0)\n";
            string Texture(string name) => "[HideInInspector] " + name + " (\"\", 2D) = \"white\" {}\n";
        }

        // Keep both coordinates continuous for derivative instructions. Only
        // the sampled values are selected across the region boundary.
        internal static string Select(string uv, Func<string, string, string> sample)
        {
            string a = sample("A", "(" + uv + " * _AmuseInverseA.xy + _AmuseInverseA.zw)");
            string b = sample("B", "(" + uv + " * _AmuseInverseB.xy + _AmuseInverseB.zw)");
            return "lerp(" + a + ", " + b + ", (float)(all(" + uv + " >= _AmuseRegionB.xy) && all(" +
                uv + " <= _AmuseRegionB.zw)))";
        }

        internal static string Replace(string text, string token, string replacement, int count)
        {
            int index = 0;
            while ((index = text.IndexOf(token, index, StringComparison.Ordinal)) >= 0)
            {
                count--;
                index += token.Length;
            }
            if (count != 0) throw new InvalidOperationException("A reviewed shader anchor changed: " + token);
            return text.Replace(token, replacement);
        }
    }
}
