using System;
using System.Collections.Generic;

namespace Alrauna.Amuse.Editor.Semantics.Poiyomi
{
    internal static class PoiyomiKeywordSets
    {
        // The keyword sets of the two bundled 9.3 rows that a
        // material controls, that hold two or more keywords, and that
        // declare no '_' placeholder. Each set keeps its declaration
        // order. Unity 6000.0.67f1 draws the first keyword of such a
        // set when a material turns on none of its keywords (INV1,
        // 2026-12-18). The route reads that state as every keyword
        // off, so the capture refuses it. Both rows declare the same
        // sets, and a test re-derives them from the installed source.
        internal static readonly IReadOnlyList<IReadOnlyList<string>>
            PlaceholderFreeKeywordSets = Array.AsReadOnly(new IReadOnlyList<string>[]
            {
                Array.AsReadOnly(new[]
                {
                    "_STOCHASTICMODE_DELIOT_HEITZ",
                    "_STOCHASTICMODE_HEXTILE",
                    "_STOCHASTICMODE_NONE",
                }),
                Array.AsReadOnly(new[]
                {
                    "_RIMSTYLE_POIYOMI",
                    "_RIMSTYLE_UTS2",
                    "_RIMSTYLE_LILTOON",
                }),
                Array.AsReadOnly(new[]
                {
                    "_RIM2STYLE_POIYOMI",
                    "_RIM2STYLE_UTS2",
                    "_RIM2STYLE_LILTOON",
                }),
                Array.AsReadOnly(new[]
                {
                    "_LIGHTINGMODE_TEXTURERAMP",
                    "_LIGHTINGMODE_MULTILAYER_MATH",
                    "_LIGHTINGMODE_SHADEMAP",
                    "_LIGHTINGMODE_REALISTIC",
                    "_LIGHTINGMODE_WRAPPED",
                    "_LIGHTINGMODE_SKIN",
                    "_LIGHTINGMODE_FLAT",
                    "_LIGHTINGMODE_CLOTH",
                    "_LIGHTINGMODE_SDF",
                }),
                Array.AsReadOnly(new[]
                {
                    "_STYLIZEDREFLECTIONMODE_UNITYCHAN",
                    "_STYLIZEDREFLECTIONMODE_LILTOON",
                }),
            });
    }
}
