using System;
using System.Collections.Generic;
using Alrauna.Amuse.Editor.ShaderSupport;
using UnityEngine;
using static Alrauna.Amuse.Editor.ShaderSupport.AtlasRouteTable;
using static Alrauna.Amuse.Editor.ShaderSupport.AtlasRouteValues;

namespace Alrauna.Amuse.Editor.Semantics.LilToon
{
    internal static class LilToonAtlasTables
    {
        // Only the reviewed 2.4.1 source admits companion pages.
        internal static AtlasRouteTable ForVersion(string packageVersion)
        {
            return string.Equals(
                    packageVersion,
                    LilToonSourceAttestation.PackageVersion,
                    StringComparison.Ordinal)
                ? ReviewedMainColor
                : MainColor;
        }

        private static readonly string[] LilToonFeatureSwitches =
        {
            "_ShiftBackfaceUV",
            "_UseParallax",
            "_UseMain2ndTex",
            "_UseMain3rdTex",
            "_UseGlitter",
            "_UseAudioLink",
        };

        private static readonly string[] LilToonUdimDiscardRowFlags =
            UdimDiscardRowFlagNames();

        private static readonly string[] LilToonIdMaskFlags =
            IdMaskFlagNames();

        /// <summary>
        /// The lilToon main color route. The ten admitted lilToon rows
        /// share it. Member: <c>_MainTex</c> on UV0. A fresh material
        /// assigns no other texture, so the neutral list is empty.
        /// lilToon gates its features with uniform switches and declares
        /// no local feature keyword in these rows, so the allowed list
        /// is empty too.
        /// </summary>
        internal static readonly AtlasRouteTable MainColor =
            new AtlasRouteTable(
                "_MainTex",
                Array.Empty<string>(),
                Array.Empty<string>(),
                LilToonConditionProperties(),
                new (string, Vector4)[]
                {
                    ("_MainTex_ST", new Vector4(1f, 1f, 0f, 0f)),
                    ("_MainTex_ScrollRotate", new Vector4(0f, 0f, 0f, 0f)),
                },
                UnheldLilToonMainColorRequiredValue);

        /// <summary>
        /// The lilToon feature switches of the reviewed route. The Main2nd
        /// layer is a companion route there, so its switch is not on
        /// this list.
        /// </summary>
        private static readonly string[] LilToonReviewedFeatureSwitches =
        {
            "_ShiftBackfaceUV",
            "_UseParallax",
            "_UseMain3rdTex",
            "_UseGlitter",
            "_UseAudioLink",
        };

        /// <summary>
        /// The Main2nd values that must be 0 when the layer samples
        /// UV0. Each one turns, mirrors, copies, or decals the layer
        /// coordinate.
        /// </summary>
        private static readonly string[] LilToonMain2ndZeroScalars =
        {
            "_Main2ndTexAngle",
            "_Main2ndTexIsDecal",
            "_Main2ndTexIsLeftOnly",
            "_Main2ndTexIsRightOnly",
            "_Main2ndTexShouldCopy",
            "_Main2ndTexShouldFlipMirror",
            "_Main2ndTexShouldFlipCopy",
            "_Main2ndTexIsMSDF",
        };

        /// <summary>
        /// The lilToon main color route with companion pages. It
        /// follows the 2026-11-22 source review of lilToon 2.4.1, so
        /// only rows attested at that version use it. Member copies:
        /// <c>_BaseMap</c> and <c>_BaseColorMap</c>, which no shader
        /// code samples. Neutral: the two matcap textures, which sample
        /// view-space coordinates and never UV0. The companion routes
        /// list every texture the review found on the main UV0
        /// coordinate. The live value model holds the reviewed
        /// families of dead values and the declared uniforms.
        /// An outline pass reads every <c>sampler_MainTex</c> texture
        /// with the sampler of <c>_OutlineTex</c>.
        /// </summary>
        internal static readonly AtlasRouteTable ReviewedMainColor =
            new AtlasRouteTable(
                "_MainTex",
                new[] { "_MatCapTex", "_MatCap2ndTex" },
                Array.Empty<string>(),
                LilToonReviewedConditionProperties(),
                new (string, Vector4)[]
                {
                    ("_MainTex_ST", new Vector4(1f, 1f, 0f, 0f)),
                    ("_MainTex_ScrollRotate", new Vector4(0f, 0f, 0f, 0f)),
                },
                UnheldLilToonReviewedRequiredValue,
                new[] { "_BaseMap", "_BaseColorMap" },
                LilToonCompanionRoutes(),
                name => name.IndexOf("Outline", StringComparison.Ordinal) >= 0,
                LilToonLiveValues.Model);

        /// <summary>
        /// The lilToon row demands every feature switch at zero. The
        /// dissolve mode must round to zero on every platform, so it
        /// must lie strictly between minus one half and one half. An
        /// exact half refuses, because the rounding of a half differs
        /// between platforms. The UV tile discard flags must be zero
        /// unless its UV selector is not zero, because the shader picks
        /// UV0 with an exact compare. The ID mask flags must be zero
        /// unless its source selector is at least one. The shader reads
        /// that selector as an unsigned integer, and a value between
        /// zero and one can convert to zero, which reads UV0. A rule
        /// that passes with a read of another mesh channel records that
        /// read.
        /// </summary>
        private static string UnheldLilToonMainColorRequiredValue(
            Material material, AtlasMeshChannelReads meshChannelReads)
        {
            return FirstNonZero(material, LilToonFeatureSwitches) ??
                   UnheldLilToonSharedRequiredValue(material, meshChannelReads);
        }

        private static string UnheldLilToonReviewedRequiredValue(
            Material material, AtlasMeshChannelReads meshChannelReads)
        {
            return FirstNonZero(material, LilToonReviewedFeatureSwitches) ??
                   UnheldLilToonSharedRequiredValue(material, meshChannelReads) ??
                   UnheldLilToonMain2ndRequiredValue(material, meshChannelReads);
        }

        private static string UnheldLilToonSharedRequiredValue(
            Material material, AtlasMeshChannelReads meshChannelReads)
        {
            var dissolveMode = material.GetVector("_DissolveParams").x;
            if (!(dissolveMode > -0.5f && dissolveMode < 0.5f))
            {
                return "The property '_DissolveParams.x' is " +
                       Number(dissolveMode) + ". The route needs a value" +
                       " greater than -0.5 and less than 0.5.";
            }

            // A NaN selector counts as UV0, so the check fails closed.
            var udimSelector = material.GetFloat("_UDIMDiscardUV");
            var udimMayReadUv0 =
                udimSelector == 0f || float.IsNaN(udimSelector);
            if (udimMayReadUv0)
            {
                var udimFlag =
                    FirstSetFlag(material, LilToonUdimDiscardRowFlags);
                if (udimFlag != null)
                {
                    return "The property '" + udimFlag + "' is " +
                           Number(material.GetFloat(udimFlag)) +
                           " while '_UDIMDiscardUV' selects UV0. The" +
                           " route needs 0.";
                }
            }
            else if (FirstSetFlag(material, LilToonUdimDiscardRowFlags) != null)
            {
                // The shader picks UV1 to UV3 with an exact compare. Any
                // other value reads no mesh channel.
                meshChannelReads.Record("_UDIMDiscardUV", udimSelector);
            }

            var idMaskFrom = material.GetFloat("_IDMaskFrom");
            if (idMaskFrom >= 1f)
            {
                // The shader truncates the selector to an integer. 1 to 7
                // read UV1 to UV7, and 8 or more reads the vertex ID.
                if (idMaskFrom < 8f &&
                    FirstSetFlag(material, LilToonIdMaskFlags) != null)
                {
                    meshChannelReads.RecordChannel(
                        "_IDMaskFrom", idMaskFrom, (int)idMaskFrom);
                }

                return null;
            }

            var idMaskFlag = FirstSetFlag(material, LilToonIdMaskFlags);
            return idMaskFlag == null
                ? null
                : "The property '" + idMaskFlag + "' is " +
                  Number(material.GetFloat(idMaskFlag)) +
                  " while '_IDMaskFrom' is " + Number(idMaskFrom) +
                  ". The route needs 0, or '_IDMaskFrom' at 1 or more.";
        }

        /// <summary>
        /// The Main2nd layer rule of the reviewed route. It applies only
        /// when the layer is on. Dissolve reads UV0 as data on every UV
        /// mode, so it must be off. On UV0 the layer coordinate must be
        /// plain UV0 times the layer transform: no angle, no decal
        /// flag, one animation frame that never moves, and the neutral
        /// decal sub parameters. A NaN fails each compare.
        /// </summary>
        private static string UnheldLilToonMain2ndRequiredValue(
            Material material, AtlasMeshChannelReads meshChannelReads)
        {
            if (material.GetFloat("_UseMain2ndTex") == 0f)
            {
                return null;
            }

            var dissolve = material.GetVector("_Main2ndDissolveParams").x;
            if (dissolve != 0f)
            {
                return "The property '_Main2ndDissolveParams.x' is " +
                       Number(dissolve) + ". The route needs 0.";
            }

            // The layer reads its coordinate even with no texture: the
            // decal mask and the mirror and copy flags run on it.
            var uvMode = material.GetFloat("_Main2ndTex_UVMode");
            if (IsOtherUvMode(uvMode))
            {
                meshChannelReads.Record("_Main2ndTex_UVMode", uvMode);
                return null;
            }

            var zero = FirstNonZero(material, LilToonMain2ndZeroScalars);
            if (zero != null)
            {
                return zero;
            }

            var animation = material.GetVector("_Main2ndTexDecalAnimation");
            if (!(animation.x == 1f && animation.y == 1f &&
                  animation.z == 1f &&
                  (animation.w > 0f || animation.w < 0f)))
            {
                return "The property '_Main2ndTexDecalAnimation' is " +
                       Vector(animation) + ". The route needs 1 on x, y," +
                       " and z, and a w that is not 0.";
            }

            var subParam = material.GetVector("_Main2ndTexDecalSubParam");
            if (!(subParam.x == 1f && subParam.y == 1f && subParam.z == 0f))
            {
                return "The property '_Main2ndTexDecalSubParam' is " +
                       Vector(subParam) + ". The route needs 1 on x and" +
                       " y, and 0 on z.";
            }

            return null;
        }

        /// <summary>
        /// lilToon UV modes 1 to 4 read UV1, UV2, UV3, or a rim
        /// coordinate. Mode 0 and every other value read UV0. The
        /// compare is exact, so a NaN mode counts as UV0.
        /// </summary>
        private static bool IsOtherUvMode(float mode)
        {
            return mode == 1f || mode == 2f || mode == 3f || mode == 4f;
        }

        private static AtlasRouteUse Uv0(Material material, bool outlineRow) =>
            AtlasRouteUse.Uv0;

        private static Func<Material, bool, AtlasRouteUse> ModeUv0(string uvModeProperty)
        {
            return (material, outlineRow) =>
                IsOtherUvMode(material.GetFloat(uvModeProperty))
                    ? AtlasRouteUse.OtherCoordinates
                    : AtlasRouteUse.Uv0;
        }

        private static AtlasRouteUse OutlineUv0(
            Material material, bool outlineRow)
        {
            return outlineRow ? AtlasRouteUse.Uv0 : AtlasRouteUse.Inert;
        }

        /// <summary>
        /// The shadow border mask reads its level with
        /// <c>max(ddxMain, _ShadowBorderMaskLOD)</c>. A page keeps the
        /// derivative but not a constant floor, so the floor must be 0.
        /// </summary>
        private static string UnheldShadowBorderMaskValue(Material material)
        {
            var lod = material.GetFloat("_ShadowBorderMaskLOD");
            return lod == 0f
                ? null
                : "The property '_ShadowBorderMaskLOD' is " + Number(lod) +
                  ". The route needs 0.";
        }

        /// <summary>
        /// The lilToon 2.4.1 companion routes in review order. Every
        /// gate compares with not equal to 0, so a NaN switch counts as
        /// on and the route fails closed.
        /// </summary>
        private static AtlasCompanionRoute[] LilToonCompanionRoutes()
        {
            return new[]
            {
                new AtlasCompanionRoute(
                    "_AlphaMask",
                    AtlasCompanionSampler.Member,
                    new[] { ("_AlphaMask_ST", IdentityScaleOffset) },
                    Array.Empty<string>(), Uv0,
                    switches: new[] { "_AlphaMaskMode" }),
                new AtlasCompanionRoute(
                    "_BumpMap",
                    AtlasCompanionSampler.Member,
                    new[] { ("_BumpMap_ST", IdentityScaleOffset) },
                    Array.Empty<string>(), Uv0,
                    switches: new[] { "_UseBumpMap" }),
                new AtlasCompanionRoute(
                    "_ShadowBorderMask",
                    AtlasCompanionSampler.InlineTrilinearRepeat,
                    Array.Empty<(string, Vector4)>(),
                    new[] { "_ShadowBorderMaskLOD" }, Uv0,
                    UnheldShadowBorderMaskValue,
                    switches: new[] { "_UseShadow" }),
                new AtlasCompanionRoute(
                    "_MatCapBlendMask",
                    AtlasCompanionSampler.Member,
                    new[] { ("_MatCapBlendMask_ST", IdentityScaleOffset) },
                    Array.Empty<string>(), Uv0,
                    switches: new[] { "_UseMatCap" }),
                new AtlasCompanionRoute(
                    "_RimColorTex",
                    AtlasCompanionSampler.Member,
                    new[] { ("_RimColorTex_ST", IdentityScaleOffset) },
                    Array.Empty<string>(), Uv0,
                    switches: new[] { "_UseRim" }),
                new AtlasCompanionRoute(
                    "_RimShadeMask",
                    AtlasCompanionSampler.Member,
                    Array.Empty<(string, Vector4)>(),
                    Array.Empty<string>(), Uv0,
                    switches: new[] { "_UseRimShade" }),
                new AtlasCompanionRoute(
                    "_EmissionMap",
                    AtlasCompanionSampler.Own,
                    new[]
                    {
                        ("_EmissionMap_ST", IdentityScaleOffset),
                        ("_EmissionMap_ScrollRotate", ZeroVector),
                    },
                    new[] { "_EmissionMap_UVMode" },
                    ModeUv0("_EmissionMap_UVMode"),
                    coordinateSelector: "_EmissionMap_UVMode",
                    switches: new[] { "_UseEmission" }),
                new AtlasCompanionRoute(
                    "_ReflectionColorTex",
                    AtlasCompanionSampler.Member,
                    new[] { ("_ReflectionColorTex_ST", IdentityScaleOffset) },
                    Array.Empty<string>(), Uv0,
                    switches: new[] { "_UseReflection" }),
                new AtlasCompanionRoute(
                    "_MainColorAdjustMask",
                    AtlasCompanionSampler.Member,
                    Array.Empty<(string, Vector4)>(),
                    Array.Empty<string>(), Uv0),
                new AtlasCompanionRoute(
                    "_Main2ndBlendMask",
                    AtlasCompanionSampler.Member,
                    Array.Empty<(string, Vector4)>(),
                    Array.Empty<string>(), Uv0,
                    switches: new[] { "_UseMain2ndTex" }),
                new AtlasCompanionRoute(
                    "_OutlineTex",
                    AtlasCompanionSampler.Own,
                    new[]
                    {
                        ("_OutlineTex_ST", IdentityScaleOffset),
                        ("_OutlineTex_ScrollRotate", ZeroVector),
                    },
                    Array.Empty<string>(),
                    OutlineUv0),
                new AtlasCompanionRoute(
                    "_OutlineWidthMask",
                    AtlasCompanionSampler.InlineTrilinearRepeat,
                    Array.Empty<(string, Vector4)>(),
                    Array.Empty<string>(),
                    OutlineUv0),
                new AtlasCompanionRoute(
                    "_Main2ndTex",
                    AtlasCompanionSampler.Own,
                    new[]
                    {
                        ("_Main2ndTex_ST", IdentityScaleOffset),
                        ("_Main2ndTex_ScrollRotate", ZeroVector),
                    },
                    new[] { "_Main2ndTex_UVMode" },
                    ModeUv0("_Main2ndTex_UVMode"),
                    coordinateSelector: "_Main2ndTex_UVMode",
                    switches: new[] { "_UseMain2ndTex" }),
            };
        }

        private static string[] UdimDiscardRowFlagNames()
        {
            var names = new string[16];
            for (var row = 0; row < 4; row++)
            {
                for (var column = 0; column < 4; column++)
                {
                    names[row * 4 + column] =
                        "_UDIMDiscardRow" + row + "_" + column;
                }
            }

            return names;
        }

        private static string[] IdMaskFlagNames()
        {
            var names = new string[16];
            for (var index = 0; index < 8; index++)
            {
                names[index * 2] = "_IDMask" + (index + 1);
                names[index * 2 + 1] = "_IDMaskPrior" + (index + 1);
            }

            return names;
        }

        /// <summary>
        /// Every lilToon condition property: the feature switches, the
        /// dissolve parameters, both selectors with their flags, and
        /// the two transform properties.
        /// </summary>
        private static string[] LilToonConditionProperties()
        {
            var names = new List<string>(LilToonFeatureSwitches)
            {
                "_DissolveParams",
                "_UDIMDiscardUV",
                "_IDMaskFrom",
                "_MainTex_ST",
                "_MainTex_ScrollRotate",
            };
            names.AddRange(LilToonUdimDiscardRowFlags);
            names.AddRange(LilToonIdMaskFlags);
            return names.ToArray();
        }

        /// <summary>
        /// The condition properties of the reviewed lilToon route: the
        /// lilToon conditions, plus every Main2nd value the layer rule
        /// reads.
        /// </summary>
        private static string[] LilToonReviewedConditionProperties()
        {
            var names = new List<string>(LilToonConditionProperties())
            {
                "_Main2ndTex_UVMode",
                "_Main2ndTexDecalAnimation",
                "_Main2ndTexDecalSubParam",
                "_Main2ndDissolveParams",
            };
            names.AddRange(LilToonMain2ndZeroScalars);
            return names.ToArray();
        }
    }
}
