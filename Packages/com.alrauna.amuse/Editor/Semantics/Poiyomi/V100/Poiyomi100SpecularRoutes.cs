using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.ShaderSupport;
using UnityEngine;
using static Alrauna.Amuse.Editor.ShaderSupport.AtlasRouteValues;

namespace Alrauna.Amuse.Editor.Semantics.Poiyomi.V100
{
    /// <summary>
    /// The feature group Q2 (specular, PBR and reflections) of the
    /// reviewed Poiyomi 10.0 route (2026-12-18 Poiyomi 10.0 atlas
    /// review, groups Q2 and Q7, docs/decisions.md "Attestation";
    /// ledger rows P10-AT-200 to P10-AT-227).
    /// <see cref="Poiyomi100AtlasRoutes"/> joins it into the table.
    /// Line numbers name Poiyomi Toon.shader 10.0.29.
    /// </summary>
    internal static class Poiyomi100SpecularRoutes
    {
        private const string MochiePbr = "MOCHIE_PBR";
        private const string ClearCoat = "POI_CLEARCOAT";
        private const string Anisotropics = "POI_ANISOTROPICS";
        private const string Stylized = "POI_STYLIZED_StylizedSpecular";
        private const string EnviroRim = "POI_ENVIRORIM";
        private const string CubeMap = "_CUBEMAP";
        private const string UnityChanMode = "_STYLIZEDREFLECTIONMODE_UNITYCHAN";
        private const string LilToonMode = "_STYLIZEDREFLECTIONMODE_LILTOON";

        /// <summary>
        /// The keywords of the group. Each adds reads that the routes
        /// below cover. LTCGI passes UV1, but avatar mode defines
        /// LTCGI_ALWAYS_LTC_DIFFUSE. The only consumer returns 1
        /// (P10-AT-226, 2026-12-19 Poiyomi 10.0 mesh channels).
        /// </summary>
        internal static readonly string[] AllowedKeywords =
        {
            MochiePbr, // P10-AT-200
            ClearCoat, // P10-AT-201
            Anisotropics, // P10-AT-202
            Stylized, // P10-AT-203
            EnviroRim, // P10-AT-204
            CubeMap, // P10-AT-205
            "POI_SUBSURFACESCATTERING", // P10-AT-206
            "POI_BACKLIGHT", // P10-AT-207
            "POI_LTCGI", // P10-AT-208
        };

        /// <summary>
        /// The channels of the PBR RGB mask maps (P10-AT-213).
        /// </summary>
        private static readonly string[] RgbChannels =
        {
            "Red", "Green", "Blue", "Alpha",
        };

        /// <summary>
        /// The companion routes of the group (P10-AT-210 to
        /// P10-AT-225).
        /// </summary>
        internal static IEnumerable<AtlasCompanionRoute> Routes()
        {
            // P10-AT-210: :34117 and :34121.
            yield return MochieMetallicMapsRoute();

            // P10-AT-211: :34177, the standard pattern with the sampler
            // of _MainTex, under GGX_ANISOTROPICS inside the Mochie block.
            yield return Poiyomi100CompanionRoutes.InsideBlock(
                MochiePbr,
                PoiyomiCompanionRoutes.Standard(
                    "_AnisotropyMap",
                    AtlasCompanionSampler.Member,
                    new[] { "GGX_ANISOTROPICS" },
                    false));

            // P10-AT-213: :34281-34328, inside the RGB mask block of the
            // Mochie block, under the texture keyword.
            yield return Poiyomi100CompanionRoutes.InsideBlock(
                MochiePbr,
                Poiyomi100CompanionRoutes.InsideBlock(
                    "VIGNETTE",
                    PbrRgbMapRoute("_RGBASmoothnessMaps", "PROP_RGBASMOOTHNESSMAPS")));
            yield return Poiyomi100CompanionRoutes.InsideBlock(
                MochiePbr,
                Poiyomi100CompanionRoutes.InsideBlock(
                    "VIGNETTE",
                    PbrRgbMapRoute("_RGBAMetallicMaps", "PROP_RGBAMETALLICMAPS")));

            // P10-AT-214: :33916-33917 sample the fallback cube with the
            // inline linear clamp sampler at the reflection direction.
            yield return Poiyomi100CompanionRoutes.Bound(
                "_MochieReflCube", AtlasCompanionSampler.InlineClamp, MochiePbr);

            // P10-AT-215: :34662, the standard pattern with the sampler
            // of _MainTex and the stochastic flag.
            yield return PoiyomiCompanionRoutes.Standard(
                "_ClearCoatMaps",
                AtlasCompanionSampler.Member,
                new[] { ClearCoat },
                true);

            // P10-AT-216: the same fallback cube read as P10-AT-214.
            yield return Poiyomi100CompanionRoutes.Bound(
                "_ClearCoatFallback", AtlasCompanionSampler.InlineClamp, ClearCoat);

            // P10-AT-217: :30637, the standard pattern with the sampler
            // of _MainTex.
            yield return PoiyomiCompanionRoutes.Standard(
                "_AnisoColorMap",
                AtlasCompanionSampler.Member,
                new[] { Anisotropics },
                false);

            // P10-AT-218: :34991 and :34998, the standard pattern with the
            // sampler of _MainTex, in the Unity-chan mode of the block.
            foreach (var texture in new[] { "_HighColor_Tex", "_Set_HighColorMask" })
            {
                yield return Poiyomi100CompanionRoutes.InsideBlock(
                    Stylized,
                    PoiyomiCompanionRoutes.Standard(
                        texture,
                        AtlasCompanionSampler.Member,
                        new[] { UnityChanMode },
                        false));
            }

            // P10-AT-219: :35320, :35328 and :35337, the standard pattern
            // with the inline linear repeat sampler, in the lilToon mode
            // of the block.
            foreach (var texture in new[]
                     {
                         "_SmoothnessTex", "_MetallicGlossMap", "_ReflectionColorTex",
                     })
            {
                yield return Poiyomi100CompanionRoutes.InsideBlock(
                    Stylized,
                    PoiyomiCompanionRoutes.Standard(
                        texture,
                        AtlasCompanionSampler.InlineLinearRepeat,
                        new[] { LilToonMode },
                        false));
            }

            // P10-AT-220: :35220 samples the cube with the inline linear
            // repeat sampler at the reflected view direction.
            yield return Poiyomi100CompanionRoutes.InsideBlock(
                Stylized,
                Poiyomi100CompanionRoutes.Bound(
                    "_ReflectionCubeTex",
                    AtlasCompanionSampler.InlineLinearRepeat,
                    LilToonMode));

            // P10-AT-221: :34903.
            yield return EnviroRimMaskRoute();

            // P10-AT-222: :31444 samples the cube with the inline linear
            // clamp sampler at a direction.
            yield return Poiyomi100CompanionRoutes.Bound(
                "_CubeMap", AtlasCompanionSampler.InlineClamp, CubeMap);

            // P10-AT-223 to P10-AT-225: :31453, :33787 and :36690, the
            // standard pattern with the sampler of _MainTex.
            yield return PoiyomiCompanionRoutes.Standard(
                "_CubeMapMask",
                AtlasCompanionSampler.Member,
                new[] { CubeMap },
                false);
            yield return PoiyomiCompanionRoutes.Standard(
                "_SSSThicknessMap",
                AtlasCompanionSampler.Member,
                new[] { "POI_SUBSURFACESCATTERING" },
                false);
            yield return PoiyomiCompanionRoutes.Standard(
                "_BacklightColorTex",
                AtlasCompanionSampler.Member,
                new[] { "POI_BACKLIGHT" },
                false);
        }

        /// <summary>
        /// P10-AT-210: the Mochie metallic maps follow the standard
        /// pattern with the stochastic flag (:34117). With split mask
        /// sampling on, :34121 reads the same texture again through its
        /// own selector, the tiling and offset
        /// <c>_PBRMaskScaleTiling</c>, the pan
        /// <c>_MochieMetallicMasksPan.xy</c> and its own stochastic
        /// flag. The shader splits at 0.5; here a value other than
        /// exactly 0, NaN included, counts as on.
        /// </summary>
        private static AtlasCompanionRoute MochieMetallicMapsRoute()
        {
            return WithSecondReads(
                PoiyomiCompanionRoutes.Standard(
                    "_MochieMetallicMaps",
                    AtlasCompanionSampler.Member,
                    new[] { MochiePbr },
                    true),
                alwaysSamplePlain: true,
                new SecondRead(
                    new[] { "_PBRSplitMaskSample" },
                    "_MochieMetallicMasksUV",
                    new[] { "_PBRMaskScaleTiling" },
                    "_MochieMetallicMasksPan",
                    "_PBRSplitMaskStochastic"));
        }

        /// <summary>
        /// P10-AT-213: a PBR RGB mask map follows the standard pattern
        /// with the stochastic flag (:34281, :34311). Each channel whose
        /// split sampling, PBR switch and channel switch are all on reads
        /// the same texture again at its own selector, through
        /// <c>PoiUVMerge</c> of its split tiling and its channel
        /// transform, its own pan and its own stochastic flag
        /// (:34286-34298, :34316-34328). The shader tests each switch
        /// at 0.5; here a value other than exactly 0, NaN included,
        /// counts as on. The UV0 rule conservatively includes the plain
        /// read. A bound map needs no channel if all PBR switches are
        /// off (:34261), or no plain channel if every channel splits.
        /// </summary>
        private static AtlasCompanionRoute PbrRgbMapRoute(string texture, string keyword)
        {
            return WithSecondReads(
                PoiyomiCompanionRoutes.Standard(
                    texture,
                    AtlasCompanionSampler.Member,
                    new[] { keyword },
                    true),
                alwaysSamplePlain: false,
                RgbChannels
                    .Select(channel => new SecondRead(
                        new[]
                        {
                            "_RGBA" + channel + "PBRSplitMaskSample",
                            "_RGBAPBR" + channel + "Enabled",
                            "_RGBA" + channel + "Enable",
                        },
                        "_RGBA" + channel + "PBRUV",
                        new[]
                        {
                            "_RGBA" + channel + "PBRMaskScaleTiling",
                            "_RGBA" + channel + "ScaleOffset",
                        },
                        "_RGBA" + channel + "PBRMasksPan",
                        "_RGBA" + channel + "PBRSplitMaskStochastic"))
                    .ToArray());
        }

        /// <summary>
        /// P10-AT-221: the environment rim mask reads the selected mesh
        /// coordinate without a tiling and offset, plus its pan (:34903).
        /// A UV0 use needs selector 0 and the pan at 0.
        /// </summary>
        private static AtlasCompanionRoute EnviroRimMaskRoute()
        {
            const string selectorProperty = "_RimEnviroMaskUV";
            return new AtlasCompanionRoute(
                "_RimEnviroMask",
                AtlasCompanionSampler.Member,
                new[] { ("_RimEnviroMaskPan", ZeroVector) },
                new[] { selectorProperty, "_RimEnviroMaskPan" },
                PoiyomiCompanionRoutes.SelectorUse(selectorProperty, new[] { EnviroRim }),
                material => PoiyomiCompanionRoutes.UnheldSelector(material, selectorProperty),
                selectorProperty);
        }

        /// <summary>
        /// One more read of a routed texture at its own selector, which
        /// runs while every gate is not exactly 0. Its tilings must be
        /// the identity, its pan 0 on x and y (the shader pans by
        /// <c>.xy</c>) and its stochastic flag 0.
        /// </summary>
        private sealed class SecondRead
        {
            internal readonly string[] Gates;
            internal readonly string Selector;
            internal readonly string[] Tilings;
            internal readonly string Pan;
            internal readonly string Stochastic;

            internal SecondRead(
                string[] gates, string selector, string[] tilings, string pan, string stochastic)
            {
                Gates = gates;
                Selector = selector;
                Tilings = tilings;
                Pan = pan;
                Stochastic = stochastic;
            }

            internal bool Runs(Material material)
            {
                return Gates.All(gate => material.GetFloat(gate) != 0f);
            }

            internal IEnumerable<string> Properties =>
                Gates.Concat(new[] { Selector, Pan, Stochastic }).Concat(Tilings);
        }

        /// <summary>
        /// A standard route whose texture the shader also reads through
        /// second reads. One texture can either move into a page or stay
        /// bound, so every read that runs must agree: the texture stays
        /// bound only when every running read names another coordinate,
        /// and otherwise it moves, and every running read must then read
        /// plain UV0. A mixed use refuses on the selector that is not 0.
        /// </summary>
        private static AtlasCompanionRoute WithSecondReads(
            AtlasCompanionRoute standard, bool alwaysSamplePlain, params SecondRead[] reads)
        {
            var selectorProperty = standard.Property + "UV";
            var stochasticProperty = standard.Property + "Stochastic";
            Func<Material, bool, AtlasRouteUse> use = (material, outlineRow) =>
            {
                var plain = standard.UseOf(material, outlineRow);
                if (plain == AtlasRouteUse.Inert)
                {
                    return plain;
                }

                if (plain == AtlasRouteUse.Uv0)
                {
                    return AtlasRouteUse.Uv0;
                }

                foreach (var read in reads)
                {
                    if (read.Runs(material) &&
                        !PoiyomiCompanionRoutes.IsOtherCoordinate(
                            material.GetFloat(read.Selector)))
                    {
                        return AtlasRouteUse.Uv0;
                    }
                }

                return AtlasRouteUse.OtherCoordinates;
            };

            return new AtlasCompanionRoute(
                standard.Property,
                standard.Sampler,
                standard.TransformProperties.ToArray(),
                standard.ConditionProperties
                    .Concat(reads.SelectMany(read => read.Properties))
                    .Distinct()
                    .ToArray(),
                use,
                material =>
                {
                    var unheld = PoiyomiCompanionRoutes.UnheldSelector(
                                     material, selectorProperty) ??
                                 NeedsZeroStochastic(material, stochasticProperty);
                    if (unheld != null)
                    {
                        return unheld;
                    }

                    foreach (var read in reads)
                    {
                        if (!read.Runs(material))
                        {
                            continue;
                        }

                        unheld = UnheldSecondRead(material, read);
                        if (unheld != null)
                        {
                            return unheld;
                        }
                    }

                    return null;
                },
                standard.CoordinateSelector,
                customBoundReads: (material, channels) =>
                {
                    // P10-AT-210/213: Mochie always samples its plain map.
                    // RGB's outer gate and split test are independent:
                    // one enabled PBR channel and any unsplit flag suffice.
                    var enabled = alwaysSamplePlain;
                    var plain = alwaysSamplePlain;
                    if (!alwaysSamplePlain)
                    {
                        foreach (var read in reads)
                        {
                            enabled |= material.GetFloat(read.Gates[1]) != 0f;
                            plain |= material.GetFloat(read.Gates[0]) != 1f;
                        }

                        if (!enabled)
                        {
                            return;
                        }
                    }

                    if (plain)
                    {
                        standard.RecordBoundReads(material, channels);
                    }

                    foreach (var read in reads)
                    {
                        if (read.Runs(material))
                        {
                            channels.Record(read.Selector, material.GetFloat(read.Selector));
                        }
                    }
                });
        }

        private static string UnheldSecondRead(Material material, SecondRead read)
        {
            var reason = " while '" + read.Gates[0] + "' is on, because that read" +
                         " samples the same texture.";
            var selector = material.GetFloat(read.Selector);
            if (selector != 0f)
            {
                return "The property '" + read.Selector + "' is " + Number(selector) +
                       ". The route needs 0" + reason;
            }

            foreach (var tiling in read.Tilings)
            {
                var value = material.GetVector(tiling);
                if (!(value.x == 1f && value.y == 1f && value.z == 0f && value.w == 0f))
                {
                    return "The property '" + tiling + "' is " + Vector(value) +
                           ". The route needs (1, 1, 0, 0)" + reason;
                }
            }

            var pan = material.GetVector(read.Pan);
            if (!(pan.x == 0f && pan.y == 0f))
            {
                return "The property '" + read.Pan + "' is " + Vector(pan) +
                       ". The route needs 0 on x and y" + reason;
            }

            return NeedsZeroStochastic(material, read.Stochastic);
        }

        private static string NeedsZeroStochastic(Material material, string property)
        {
            var value = material.GetFloat(property);
            return value == 0f
                ? null
                : "The property '" + property + "' is " + Number(value) +
                  ". The route needs 0, because stochastic sampling moves" +
                  " the coordinate.";
        }
    }
}
