using Alrauna.Amuse.Editor.Core.Atlas;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.Semantics.LilToon;
using Alrauna.Amuse.Editor.Semantics.Poiyomi;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Host
{
    internal static class SurfaceShader
    {
        internal static bool TryGenerate(Material material, SurfaceChanges changes, out MergeShaderSource source,
            out string detail, ParameterLayout parameters = null) => TryGenerate(material, changes,
                parameters == null ? null : new SurfaceProgramLayout(parameters), out source, out detail);

        internal static bool TryGenerate(Material material, SurfaceChanges changes, SurfaceProgramLayout parameters,
            out MergeShaderSource source, out string detail)
        {
            source = null;
            detail = SurfaceProgram.Refusal;
            var routes = changes & SurfaceRecipe.Routes;
            if (routes == 0 && parameters == null || (changes & ~(SurfaceRecipe.Routes | SurfaceChanges.Tint)) != 0) return false;
            if (LilToonNative.Admits(material))
                return LilToonSurfaceShader.TryGenerate(material, routes, parameters, out source, out detail);
            return PoiyomiSurfaceShader.TryGenerate(material, routes, parameters, out source, out detail);
        }
    }
}
