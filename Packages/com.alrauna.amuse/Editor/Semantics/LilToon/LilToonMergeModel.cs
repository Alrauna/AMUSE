using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Alrauna.Amuse.Editor.Host;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Alrauna.Amuse.Editor.Semantics.LilToon
{
    /// <summary>
    /// The merge model of the exact lilToon 2.4.1 rows: the opaque,
    /// cutout and transparent shaders, their outline wrappers, and the
    /// one pass and two pass transparent shaders with their outline
    /// wrappers. Every other lilToon shader has no merge model. Spec
    /// sections 6.4, 6.5 and 6.8.
    /// <para>
    /// The render state lists are pinned data. Each row lists every
    /// property that a ShaderLab state command of a pass it uses
    /// reads in brackets. The row shaders are thin wrappers, so the
    /// passes come from the pinned pass shaders the row names with
    /// <c>UsePass</c>. The state command groups are the main group of
    /// <c>FORWARD</c>, the forward add group of <c>FORWARD_ADD</c>,
    /// the outline groups of the outline passes, and the pre group of
    /// the <c>FORWARD_BACK</c> pass of the two pass rows.
    /// </para>
    /// </summary>
    internal static class LilToonMergeModel
    {
        /// <summary>
        /// The attested 2.4.1 include tree declares UV0 as two
        /// components in <c>lil_common_appdata.hlsl</c>, so no admitted
        /// row reads UV0.zw. Spec section 6.8.
        /// </summary>
        internal const bool ReadsUv0Zw = false;

        private static readonly string[] MainState =
        {
            "_Cull",
            "_ZClip",
            "_ZWrite",
            "_ZTest",
            "_ColorMask",
            "_OffsetFactor",
            "_OffsetUnits",
            "_BlendOp",
            "_BlendOpAlpha",
            "_SrcBlend",
            "_DstBlend",
            "_SrcBlendAlpha",
            "_DstBlendAlpha",
            "_AlphaToMask",
            "_StencilRef",
            "_StencilReadMask",
            "_StencilWriteMask",
            "_StencilComp",
            "_StencilPass",
            "_StencilFail",
            "_StencilZFail",
        };

        private static readonly string[] MainForwardAddState =
        {
            "_SrcBlendFA",
            "_DstBlendFA",
            "_BlendOpFA",
            "_BlendOpAlphaFA",
        };

        private static readonly string[] OutlineState =
        {
            "_OutlineCull",
            "_OutlineZClip",
            "_OutlineZWrite",
            "_OutlineZTest",
            "_OutlineColorMask",
            "_OutlineOffsetFactor",
            "_OutlineOffsetUnits",
            "_OutlineBlendOp",
            "_OutlineBlendOpAlpha",
            "_OutlineSrcBlend",
            "_OutlineDstBlend",
            "_OutlineSrcBlendAlpha",
            "_OutlineDstBlendAlpha",
            "_OutlineAlphaToMask",
            "_OutlineStencilRef",
            "_OutlineStencilReadMask",
            "_OutlineStencilWriteMask",
            "_OutlineStencilComp",
            "_OutlineStencilPass",
            "_OutlineStencilFail",
            "_OutlineStencilZFail",
        };

        private static readonly string[] OutlineForwardAddState =
        {
            "_OutlineSrcBlendFA",
            "_OutlineDstBlendFA",
            "_OutlineBlendOpFA",
            "_OutlineBlendOpAlphaFA",
        };

        private static readonly string[] PreState =
        {
            "_PreCull",
            "_PreZClip",
            "_PreZWrite",
            "_PreZTest",
            "_PreColorMask",
            "_PreOffsetFactor",
            "_PreOffsetUnits",
            "_PreBlendOp",
            "_PreBlendOpAlpha",
            "_PreSrcBlend",
            "_PreDstBlend",
            "_PreSrcBlendAlpha",
            "_PreDstBlendAlpha",
            "_PreAlphaToMask",
            "_PreStencilRef",
            "_PreStencilReadMask",
            "_PreStencilWriteMask",
            "_PreStencilComp",
            "_PreStencilPass",
            "_PreStencilFail",
            "_PreStencilZFail",
        };

        private sealed class Row
        {
            internal Row(string guid, params string[][] stateGroups)
            {
                Guid = guid;
                var state = new HashSet<string>(StringComparer.Ordinal);
                foreach (var group in stateGroups)
                {
                    state.UnionWith(group);
                }

                var sorted = new List<string>(state);
                sorted.Sort(StringComparer.Ordinal);
                RenderState = new ReadOnlyCollection<string>(sorted);
                stateSet = state;
                DrawsOneColorPass = stateGroups.Length == 1 &&
                    ReferenceEquals(stateGroups[0], MainState);
            }

            private readonly HashSet<string> stateSet;

            internal string Guid { get; }

            internal IReadOnlyCollection<string> RenderState { get; }

            /// <summary>
            /// Whether the row uses the main pass group alone. Each
            /// other group names one more pass that draws color: the
            /// forward add pass under a pixel light, an outline pass or
            /// the pre pass of a two pass row.
            /// </summary>
            internal bool DrawsOneColorPass { get; }

            internal bool IsRenderState(string property)
            {
                return stateSet.Contains(property);
            }
        }

        private static readonly IReadOnlyDictionary<string, Row> Rows =
            new Dictionary<string, Row>(StringComparer.Ordinal)
            {
                [LilToonSourceAttestation.SupportedShaderName] = new Row(
                    LilToonSourceAttestation.SupportedShaderGuid,
                    MainState,
                    MainForwardAddState),
                [LilToonSourceAttestation.OutlineShaderName] = new Row(
                    LilToonSourceAttestation.OutlineShaderGuid,
                    MainState,
                    MainForwardAddState,
                    OutlineState,
                    OutlineForwardAddState),
                [LilToonSourceAttestation.CutoutShaderName] = new Row(
                    LilToonSourceAttestation.CutoutShaderGuid,
                    MainState,
                    MainForwardAddState),
                [LilToonSourceAttestation.OutlineCutoutShaderName] = new Row(
                    LilToonSourceAttestation.OutlineCutoutShaderGuid,
                    MainState,
                    MainForwardAddState,
                    OutlineState,
                    OutlineForwardAddState),
                [LilToonSourceAttestation.TransparentShaderName] = new Row(
                    LilToonSourceAttestation.TransparentShaderGuid,
                    MainState,
                    MainForwardAddState),
                [LilToonSourceAttestation.OutlineTransparentShaderName] =
                    new Row(
                        LilToonSourceAttestation.OutlineTransparentShaderGuid,
                        MainState,
                        MainForwardAddState,
                        OutlineState,
                        OutlineForwardAddState),
                [LilToonSourceAttestation.OnePassTransparentShaderName] =
                    new Row(
                        LilToonSourceAttestation.OnePassTransparentShaderGuid,
                        MainState),
                [LilToonSourceAttestation
                    .OnePassTransparentOutlineShaderName] = new Row(
                    LilToonSourceAttestation
                        .OnePassTransparentOutlineShaderGuid,
                    MainState,
                    OutlineState),
                [LilToonSourceAttestation.TwoPassTransparentShaderName] =
                    new Row(
                        LilToonSourceAttestation.TwoPassTransparentShaderGuid,
                        PreState,
                        MainState,
                        MainForwardAddState),
                [LilToonSourceAttestation
                    .TwoPassTransparentOutlineShaderName] = new Row(
                    LilToonSourceAttestation
                        .TwoPassTransparentOutlineShaderGuid,
                    PreState,
                    MainState,
                    MainForwardAddState,
                    OutlineState,
                    OutlineForwardAddState),
            };

        /// <summary>
        /// The lilToon identity gather reads the shader name and the
        /// material shader-format stamp, as the atlas row gate does.
        /// </summary>
        private static readonly MaterialEvidenceRequest IdentityRequest =
            new MaterialEvidenceRequest(
                true,
                false,
                Array.Empty<string>(),
                new[] { LilToonSourceAttestation.ShaderFormatVersionProperty },
                Array.Empty<string>(),
                Array.Empty<string>(),
                Array.Empty<TexturePropertyEvidenceRequest>());

        private static readonly Dictionary<string, Shader> RowShaders =
            new Dictionary<string, Shader>(StringComparer.Ordinal);

        /// <summary>
        /// Whether the material uses an exact admitted 2.4.1 row. The
        /// shader must be the asset at the pinned GUID of a row of this
        /// model, the identity conjunction must hold for an exact
        /// admitted row, and the package version must be 2.4.1. A loose
        /// install carries no version, so it is not admitted. Version
        /// consent never extends a row. An in-memory shader that borrows
        /// a row name has no GUID, so it is not admitted. lilToon Multi,
        /// fur, gem, refraction, tessellation, overlay, fake shadow and
        /// lite shaders name no row, so they are not admitted.
        /// </summary>
        internal static bool AdmitsRow(
            Material material,
            out string shaderRowName)
        {
            if (material == null)
            {
                throw new ArgumentNullException(nameof(material));
            }

            shaderRowName = null;
            var shader = material.shader;
            if (shader == null ||
                !Rows.TryGetValue(shader.name, out var row) ||
                !AssetDatabase.TryGetGUIDAndLocalFileIdentifier(
                    shader, out var guid, out long _) ||
                !string.Equals(guid, row.Guid, StringComparison.Ordinal))
            {
                return false;
            }

            if (!LilToonSourceAttestation.TryGatherSourceEvidenceForShaderName(
                    shader, IdentityEvidenceOf(material),
                    out var evidence, out _) ||
                !LilToonSourceAttestation.TryVerifyExactRowIdentity(evidence) ||
                !evidence.HasPackage ||
                !string.Equals(
                    evidence.PackageVersion,
                    LilToonSourceAttestation.PackageVersion,
                    StringComparison.Ordinal))
            {
                return false;
            }

            shaderRowName = shader.name;
            return true;
        }

        /// <summary>
        /// The class of one property on an admitted row. A property a
        /// state command reads is render state. A declared texture is
        /// a texture. Any other declared property is a table value. A
        /// name the row does not declare is ignored.
        /// </summary>
        internal static MergePropertyClass Classify(
            string shaderRowName,
            string property)
        {
            if (property == null)
            {
                throw new ArgumentNullException(nameof(property));
            }

            var row = RowOf(shaderRowName);
            if (row.IsRenderState(property))
            {
                return MergePropertyClass.RenderState;
            }

            var shader = ShaderOf(shaderRowName, row);
            var index = shader.FindPropertyIndex(property);
            if (index < 0)
            {
                return MergePropertyClass.Ignored;
            }

            return shader.GetPropertyType(index) == ShaderPropertyType.Texture
                ? MergePropertyClass.Texture
                : MergePropertyClass.Table;
        }

        /// <summary>
        /// Every property a ShaderLab state command of the row reads,
        /// sorted ordinal. The collection is read-only.
        /// </summary>
        internal static IReadOnlyCollection<string> RenderStateProperties(
            string shaderRowName)
        {
            return RowOf(shaderRowName).RenderState;
        }

        /// <summary>
        /// Whether the row draws exactly one pass that writes color on
        /// every light path. Only the one pass transparent row does.
        /// Every other row adds a forward add pass, an outline pass or
        /// a pre pass. Unity draws every pass of one submesh before the
        /// next submesh, so a merge of such a row reorders the passes
        /// of its members.
        /// </summary>
        internal static bool DrawsOneColorPass(string shaderRowName)
        {
            return RowOf(shaderRowName).DrawsOneColorPass;
        }

        private static Row RowOf(string shaderRowName)
        {
            if (shaderRowName == null)
            {
                throw new ArgumentNullException(nameof(shaderRowName));
            }

            if (!Rows.TryGetValue(shaderRowName, out var row))
            {
                throw new ArgumentException(
                    "The shader row '" + shaderRowName +
                    "' has no lilToon merge model.",
                    nameof(shaderRowName));
            }

            return row;
        }

        /// <summary>
        /// The installed row shader, resolved by its pinned GUID. A
        /// missing shader is an invariant failure, because a caller
        /// classifies only an admitted row.
        /// </summary>
        private static Shader ShaderOf(string shaderRowName, Row row)
        {
            if (RowShaders.TryGetValue(shaderRowName, out var cached) &&
                cached != null)
            {
                return cached;
            }

            var shader = AssetDatabase.LoadAssetAtPath<Shader>(
                AssetDatabase.GUIDToAssetPath(row.Guid));
            if (shader == null)
            {
                throw new InvalidOperationException(
                    "The lilToon row '" + shaderRowName +
                    "' is not installed.");
            }

            RowShaders[shaderRowName] = shader;
            return shader;
        }

        private static CapturedMaterialEvidence IdentityEvidenceOf(
            Material material)
        {
            return UnityMaterialEvidenceCapture.Capture(new[]
            {
                new MaterialEvidenceCaptureInput(material, IdentityRequest),
            })[0];
        }
    }
}
