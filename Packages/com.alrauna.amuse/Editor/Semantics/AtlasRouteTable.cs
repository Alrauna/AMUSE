using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Alrauna.Amuse.Editor.Semantics.LilToon;
using Alrauna.Amuse.Editor.Semantics.Poiyomi;
using Alrauna.Amuse.Editor.Semantics.Poiyomi.V100;
using UnityEngine;
using static Alrauna.Amuse.Editor.Semantics.AtlasRouteValues;

namespace Alrauna.Amuse.Editor.Semantics
{
    /// <summary>
    /// One admitted shader row's atlas route: the member texture that
    /// moves into a page, the assigned textures no reachable code
    /// samples, the local feature keywords a use may hold, the
    /// condition properties no animation or property block may touch,
    /// and the required values a material must hold.
    /// <para>
    /// The keyword list is an allowed list, so it is complete by
    /// construction. A keyword that is not on the list refuses the use.
    /// A feature that a review missed therefore cannot pass. The source
    /// review of 2026-11-19 fixed the entries against the pinned shader
    /// digests, so a pinned row cannot gain an unlisted feature.
    /// </para>
    /// <para>
    /// <see cref="UnheldRequiredValue"/> covers the scalar required
    /// values only. The texture transform has its own capture step and
    /// its own refusal, because a moved texture with non-identity
    /// tiling needs a different hint than a wrong feature value. The
    /// transform properties are listed separately with the identity
    /// vector each must hold.
    /// </para>
    /// </summary>
    internal sealed class AtlasRouteTable
    {
        // Fields, not later lines: the two reviewed tables below
        // initialize before any static field that sits below them
        // would be set. Every array a table initializer reads sits
        // above the tables.
        private static readonly string[] PoiyomiKeyOnlyKeywords =
        {
            "PROP_MAINGRADATIONTEX",
            "POI_BLACKLIGHTMASKING",
            "GEOM_TYPE_MESH",
            "POI_VERTEX_GLITCHING",
            "POI_VERTEX_GLITCHING_TEXTURE",
            "POI_LTCGI",
            "VIGNETTE_MASKED",
            "_LIGHTINGMODE_REALISTIC",
            "_LIGHTINGMODE_WRAPPED",
            "_LIGHTINGMODE_FLAT",
            "_POI_DEPTH_RIMLIGHT",
            "POI_MIRROR",
            "POI_NORMALCORRECT",
            "POIBS_ENABLE",
            "POIBS_BLOOMFOG",
            "BSSBLOOMFOGTYPE_HEIGHT",
            "_STOCHASTICMODE_NONE",
        };

        private static readonly string[] PoiyomiKeyOnlyNeutralTextures =
        {
            "_MainGradationTex",
            "_ToonRamp",
            "_SkinLUT",
            "_ClothDFG",
            "_Matcap",
            "_Matcap2",
            "_Matcap3",
            "_Matcap4",
            "_CubeMap",
            "_ReflectionCubeTex",
            "_MochieReflCube",
            "_ClearCoatFallback",
            "_MetallicGlossMap",
            "_VideoGameboyRamp",
            "_DissolveEdgeGradient",
            "_TextGlyphs",
            "_VertexGlitchMap",
        };

        // The keyword sets of the two bundled 9.3 rows that a
        // material controls, that hold two or more keywords, and that
        // declare no '_' placeholder. Each set keeps its declaration
        // order. Unity 6000.0.67f1 draws the first keyword of such a
        // set when a material turns on none of its keywords (INV1,
        // 2026-12-18). The route reads that state as every keyword
        // off, so the capture refuses it. Both rows declare the same
        // sets, and a test re-derives them from the installed source.
        private static readonly string[][]
            PoiyomiReviewedPlaceholderFreeKeywordSets =
            {
                new[]
                {
                    "_STOCHASTICMODE_DELIOT_HEITZ",
                    "_STOCHASTICMODE_HEXTILE",
                    "_STOCHASTICMODE_NONE",
                },
                new[]
                {
                    "_RIMSTYLE_POIYOMI",
                    "_RIMSTYLE_UTS2",
                    "_RIMSTYLE_LILTOON",
                },
                new[]
                {
                    "_RIM2STYLE_POIYOMI",
                    "_RIM2STYLE_UTS2",
                    "_RIM2STYLE_LILTOON",
                },
                new[]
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
                },
                new[]
                {
                    "_STYLIZEDREFLECTIONMODE_UNITYCHAN",
                    "_STYLIZEDREFLECTIONMODE_LILTOON",
                },
            };

        // The reviewed companion routes, built once. The field sits
        // above the tables, because the reviewed table initializer
        // reads it. Its build touches only the group classes, so the
        // initialization order stays safe.
        private static readonly AtlasCompanionRoute[]
            PoiyomiReviewedRoutes = CollectPoiyomiCompanionRoutes();

        private static AtlasCompanionRoute[] CollectPoiyomiCompanionRoutes()
        {
            var routes = new List<AtlasCompanionRoute>();
            routes.AddRange(PoiyomiAlwaysOnRoutes.Routes());
            routes.AddRange(PoiyomiLightingRoutes.Routes());
            routes.AddRange(PoiyomiMatcapRimEmissionRoutes.Routes());
            routes.AddRange(PoiyomiColorEffectsRoutes.Routes());
            return routes.ToArray();
        }

        /// <summary>
        /// The Poiyomi 9.3 main color route. The four admitted rows of
        /// <see cref="Poiyomi.PoiyomiSourceAttestation"/> share it,
        /// because the release and bundled files declare the same route
        /// surface. Member: <c>_MainTex</c> on UV0. Neutral: the five
        /// vendor textures a fresh material assigns.
        /// </summary>
        internal static readonly AtlasRouteTable PoiyomiMainColor =
            new AtlasRouteTable(
                "_MainTex",
                new[]
                {
                    "_ToonRamp",
                    "_SkinLUT",
                    "_ClothDFG",
                    "_DistortionFlowTexture",
                    "_DistortionFlowTexture1",
                },
                new[]
                {
                    "BSSBLOOMFOGTYPE_HEIGHT",
                    "VIGNETTE_MASKED",
                    "_LIGHTINGMODE_FLAT",
                    "_RIMSTYLE_POIYOMI",
                    "_RIM2STYLE_POIYOMI",
                    "_STOCHASTICMODE_DELIOT_HEITZ",
                    "_STYLIZEDREFLECTIONMODE_UNITYCHAN",
                },
                new[]
                {
                    "_MainTexUV",
                    "_MainPixelMode",
                    "_MainTexStochastic",
                    "_AlphaSharpenedA2C",
                    "_AlphaToCoverage",
                    "_RenderingAOBlockerEnabled",
                    "_MainTex_ST",
                    "_MainTexPan",
                },
                new (string, Vector4)[]
                {
                    ("_MainTex_ST", new Vector4(1f, 1f, 0f, 0f)),
                    ("_MainTexPan", new Vector4(0f, 0f, 0f, 0f)),
                },
                (material, meshChannelReads) =>
                    UnheldPoiyomiMainColorRequiredValue(material));

        /// <summary>
        /// The reviewed Poiyomi 9.3 main color route. It follows the
        /// keyword review of 2026-11-23, so only the two bundled 9.3
        /// rows use it. It is a superset of
        /// <see cref="PoiyomiMainColor"/>: the same member, the same
        /// main transform, the same conditions and required values,
        /// plus the KeyOnly keywords and neutrals of the review, plus
        /// the companion routes and families of the four feature
        /// groups. The allowed list stays an allow list, so a keyword
        /// the review did not class refuses.
        /// </summary>
        internal static readonly AtlasRouteTable PoiyomiReviewedMainColor =
            new AtlasRouteTable(
                "_MainTex",
                PoiyomiReviewedNeutralProperties(),
                PoiyomiReviewedAllowedKeywords(),
                PoiyomiReviewedConditionProperties(),
                new (string, Vector4)[]
                {
                    ("_MainTex_ST", new Vector4(1f, 1f, 0f, 0f)),
                    ("_MainTexPan", new Vector4(0f, 0f, 0f, 0f)),
                },
                UnheldPoiyomiReviewedRequiredValue,
                null,
                PoiyomiReviewedRoutes,
                null,
                PoiyomiLiveValues.Model,
                PoiyomiReviewedPlaceholderFreeKeywordSets);

        /// <summary>
        /// The four reviewed 10.0 rows share this main color route
        /// (2026-12-19 Poiyomi 10.0.32 admission, P10-AT-300). No 9.3
        /// route entry carries over. The member, the
        /// keywords, the neutrals, the companions, the table rule and
        /// the keyword sets come from the 2026-12-18 Poiyomi 10.0 atlas
        /// review (<see cref="Poiyomi100AtlasRoutes"/>), and the live
        /// value model from the 10.0 live-value review.
        /// </summary>
        internal static readonly AtlasRouteTable Poiyomi100ReviewedMainColor =
            new AtlasRouteTable(
                "_MainTex",
                Poiyomi100AtlasRoutes.NeutralTextures,
                Poiyomi100AtlasRoutes.AllowedKeywords,
                Poiyomi100AtlasRoutes.ConditionProperties,
                new (string, Vector4)[]
                {
                    ("_MainTex_ST", new Vector4(1f, 1f, 0f, 0f)),
                    ("_MainTexPan", new Vector4(0f, 0f, 0f, 0f)),
                },
                Poiyomi100AtlasRoutes.UnheldRequiredValue,
                null,
                Poiyomi100AtlasRoutes.Routes(),
                null,
                Poiyomi100LiveValues.Model,
                Poiyomi100AtlasRoutes.PlaceholderFreeKeywordSets);

        /// <summary>
        /// The neutrals of the reviewed Poiyomi route: the old
        /// neutrals, the KeyOnly neutrals of the review, and the
        /// neutrals of the four groups. A texture that a group routes
        /// is never neutral, so a route always wins over the old
        /// neutral entry once the group fills.
        /// </summary>
        private static string[] PoiyomiReviewedNeutralProperties()
        {
            var routed = new HashSet<string>(StringComparer.Ordinal);
            foreach (var route in PoiyomiReviewedRoutes)
            {
                routed.Add(route.Property);
            }

            var names = new List<string>();
            AppendNew(names, PoiyomiMainColor.NeutralProperties, routed);
            AppendNew(names, PoiyomiKeyOnlyNeutralTextures, routed);
            AppendNew(names, PoiyomiAlwaysOnRoutes.NeutralTextures, routed);
            AppendNew(names, PoiyomiLightingRoutes.NeutralTextures, routed);
            AppendNew(
                names,
                PoiyomiMatcapRimEmissionRoutes.NeutralTextures,
                routed);
            AppendNew(
                names, PoiyomiColorEffectsRoutes.NeutralTextures, routed);
            return names.ToArray();
        }

        /// <summary>
        /// The allowed keywords of the reviewed Poiyomi route: the
        /// seven keywords of the old table, the KeyOnly keywords of
        /// the review, and the keywords of the four groups.
        /// </summary>
        private static string[] PoiyomiReviewedAllowedKeywords()
        {
            var names = new List<string>();
            AppendNew(names, PoiyomiMainColor.AllowedKeywords, null);
            AppendNew(names, PoiyomiKeyOnlyKeywords, null);
            AppendNew(names, PoiyomiAlwaysOnRoutes.AllowedKeywords, null);
            AppendNew(names, PoiyomiLightingRoutes.AllowedKeywords, null);
            AppendNew(
                names,
                PoiyomiMatcapRimEmissionRoutes.AllowedKeywords,
                null);
            AppendNew(
                names, PoiyomiColorEffectsRoutes.AllowedKeywords, null);
            return names.ToArray();
        }

        private static string[] PoiyomiReviewedConditionProperties()
        {
            var names = new List<string>(
                PoiyomiMainColor.ConditionProperties);
            AppendNew(
                names, PoiyomiAlwaysOnRoutes.ConditionProperties, null);
            AppendNew(
                names, PoiyomiLightingRoutes.ConditionProperties, null);
            AppendNew(
                names,
                PoiyomiMatcapRimEmissionRoutes.ConditionProperties,
                null);
            AppendNew(
                names, PoiyomiColorEffectsRoutes.ConditionProperties, null);
            return names.ToArray();
        }

        /// <summary>
        /// The first failing sentence of the main color rule and
        /// then the four group rules, in group order. The group rules
        /// record their reads of the mesh channels UV1 to UV3.
        /// </summary>
        private static string UnheldPoiyomiReviewedRequiredValue(
            Material material, AtlasMeshChannelReads meshChannelReads)
        {
            return UnheldPoiyomiMainColorRequiredValue(material) ??
                   PoiyomiAlwaysOnRoutes.UnheldRequiredValue(material) ??
                   PoiyomiLightingRoutes.UnheldRequiredValue(
                       material, meshChannelReads) ??
                   PoiyomiMatcapRimEmissionRoutes.UnheldRequiredValue(
                       material, meshChannelReads) ??
                   PoiyomiColorEffectsRoutes.UnheldRequiredValue(
                       material, meshChannelReads);
        }

        private static void AppendNew(
            List<string> names,
            IReadOnlyCollection<string> additions,
            HashSet<string> excluded)
        {
            foreach (var name in additions)
            {
                if (excluded != null && excluded.Contains(name))
                {
                    continue;
                }

                if (names.Contains(name))
                {
                    continue;
                }

                names.Add(name);
            }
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
        internal static readonly AtlasRouteTable LilToonMainColor =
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
        /// </summary>
        internal static readonly AtlasRouteTable LilToonReviewedMainColor =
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
        /// The reviewed live value model of the row. It is null on
        /// every table that no source review covers. The capture
        /// consults it when it builds the material key.
        /// </summary>
        internal AtlasLiveValueModel LiveValues { get; }

        internal string MemberProperty { get; }

        internal IReadOnlyCollection<string> NeutralProperties { get; }

        internal IReadOnlyCollection<string> AllowedKeywords { get; }

        /// <summary>
        /// The properties whose value is a route condition. No clip and
        /// no property block may target one. The list holds the scalar
        /// conditions and the two transform properties.
        /// </summary>
        internal IReadOnlyCollection<string> ConditionProperties { get; }

        /// <summary>
        /// The transform properties of the member texture with the exact
        /// identity vector each must hold. The capture reads each
        /// through <see cref="Material.GetVector"/> and compares with
        /// exact equality.
        /// </summary>
        internal IReadOnlyList<(string Property, Vector4 Identity)>
            TransformProperties { get; }

        /// <summary>
        /// Texture properties that no shader code samples. The page
        /// material sets each one the material declares to the main
        /// page, so it keeps naming the moved texture.
        /// </summary>
        internal IReadOnlyCollection<string> MemberCopyProperties { get; }

        /// <summary>
        /// The companion routes in review order. An assigned texture on
        /// any other property that is not the member, a member copy, or
        /// neutral refuses the use.
        /// </summary>
        internal IReadOnlyList<AtlasCompanionRoute> CompanionRoutes { get; }

        /// <summary>
        /// The keyword sets of the row that declare no <c>_</c>
        /// placeholder, each in declaration order. A use whose
        /// material turns on no keyword of one set refuses, because
        /// Unity then draws the first keyword of the set. The list is
        /// empty on every table that no source review covers.
        /// </summary>
        internal IReadOnlyList<IReadOnlyList<string>>
            PlaceholderFreeKeywordSets { get; }

        private readonly Func<Material, AtlasMeshChannelReads, string>
            unheldRequiredValue;

        private readonly Func<string, bool> hasOutlinePass;

        private AtlasRouteTable(
            string memberProperty,
            string[] neutralProperties,
            string[] allowedKeywords,
            string[] conditionProperties,
            (string, Vector4)[] transformProperties,
            Func<Material, AtlasMeshChannelReads, string> unheldRequiredValue,
            string[] memberCopyProperties = null,
            AtlasCompanionRoute[] companionRoutes = null,
            Func<string, bool> hasOutlinePass = null,
            AtlasLiveValueModel liveValues = null,
            string[][] placeholderFreeKeywordSets = null)
        {
            MemberProperty = memberProperty;
            NeutralProperties = Array.AsReadOnly(neutralProperties);
            AllowedKeywords = Array.AsReadOnly(allowedKeywords);
            ConditionProperties = Array.AsReadOnly(conditionProperties);
            TransformProperties = Array.AsReadOnly(transformProperties);
            this.unheldRequiredValue = unheldRequiredValue;
            MemberCopyProperties = Array.AsReadOnly(
                memberCopyProperties ?? Array.Empty<string>());
            CompanionRoutes = Array.AsReadOnly(
                companionRoutes ?? Array.Empty<AtlasCompanionRoute>());
            this.hasOutlinePass = hasOutlinePass ?? (_ => false);
            LiveValues = liveValues;
            var keywordSets = placeholderFreeKeywordSets ??
                              Array.Empty<string[]>();
            var readOnlySets = new IReadOnlyList<string>[keywordSets.Length];
            for (var index = 0; index < keywordSets.Length; index++)
            {
                readOnlySets[index] = Array.AsReadOnly(keywordSets[index]);
            }

            PlaceholderFreeKeywordSets = Array.AsReadOnly(readOnlySets);
        }

        /// <summary>
        /// Whether the shader row has an outline pass. A lilToon
        /// outline pass reads every <c>sampler_MainTex</c> texture with
        /// the sampler of <c>_OutlineTex</c>.
        /// </summary>
        internal bool HasOutlinePass(string shaderRowName)
        {
            return hasOutlinePass(shaderRowName);
        }

        /// <summary>
        /// The first scalar required value of the row that the material
        /// does not hold, as a sentence that names the property, its
        /// value, and the value the route needs. Null when the material
        /// holds every value. Every flag compare is exact, because
        /// these are authored flags and not measured values. So a NaN
        /// flag refuses. A rule that the material passes with a read of
        /// the mesh channel UV1, UV2, or UV3 records that read.
        /// </summary>
        internal string UnheldRequiredValue(
            Material material, AtlasMeshChannelReads meshChannelReads)
        {
            return unheldRequiredValue(material, meshChannelReads);
        }

        private static readonly string[] PoiyomiZeroScalars =
        {
            "_MainTexUV",
            "_MainPixelMode",
            "_MainTexStochastic",
        };

        private static string UnheldPoiyomiMainColorRequiredValue(
            Material material)
        {
            var zero = FirstNonZero(material, PoiyomiZeroScalars);
            if (zero != null)
            {
                return zero;
            }

            if (material.GetFloat("_AlphaSharpenedA2C") != 0f &&
                material.GetFloat("_AlphaToCoverage") != 0f)
            {
                return "The properties '_AlphaSharpenedA2C' and" +
                       " '_AlphaToCoverage' are both on. The route needs" +
                       " one of them at 0.";
            }

            return FirstNonZero(
                material, new[] { "_RenderingAOBlockerEnabled" });
        }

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

        /// <summary>
        /// The sentence for the first property that must be zero and is
        /// not, or null when every property is zero.
        /// </summary>
        private static string FirstNonZero(
            Material material, string[] properties)
        {
            var property = FirstSetFlag(material, properties);
            return property == null
                ? null
                : "The property '" + property + "' is " +
                  Number(material.GetFloat(property)) +
                  ". The route needs 0.";
        }

        private static string FirstSetFlag(Material material, string[] flags)
        {
            foreach (var flag in flags)
            {
                if (material.GetFloat(flag) != 0f)
                {
                    return flag;
                }
            }

            return null;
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
