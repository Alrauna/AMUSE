using System;
using System.Collections.Generic;

namespace Alrauna.Amuse.Editor.Semantics.Poiyomi.V100
{
    internal static class Poiyomi100KeywordSets
    {
        /// <summary>
        /// The keyword sets of all four 10.0 rows that a material
        /// controls, that hold two or more keywords, and that declare
        /// no <c>_</c> placeholder, in declaration order (P10-AT-080).
        /// Unity draws the first keyword of such a set when a material
        /// turns on none of them (INV1, 2026-12-18), so the capture
        /// refuses that state. The order differs from the 9.3 rows. A
        /// test re-derives the list from the installed files.
        /// </summary>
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
                    "_STYLIZEDREFLECTIONMODE_UNITYCHAN",
                    "_STYLIZEDREFLECTIONMODE_LILTOON",
                }),
            });
    }
}
