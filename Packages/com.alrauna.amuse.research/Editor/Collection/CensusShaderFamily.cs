using System.Collections.Generic;
using Alrauna.Amuse.Editor.Semantics;
using Alrauna.Amuse.Editor.Semantics.LilToon;
using Alrauna.Amuse.Editor.Semantics.Poiyomi;
using Alrauna.Amuse.Editor.Semantics.Poiyomi.V100;
using UnityEngine;
using Census = Alrauna.Amuse.Research.Census;

namespace Alrauna.Amuse.Research.Collection
{
    /// <summary>
    /// Which AMUSE shader frontend attests a material, or none.
    /// <para>
    /// The two families the census measures are named here, directly, and the
    /// compiler checks them. Nothing is discovered: an earlier draft reflected a
    /// namespace for a method called <c>AnalyzeBaseMaterial</c>, which made the
    /// census's own vocabulary depend on AMUSE's folder and naming conventions,
    /// so a rename that changed nothing semantically could silently change what
    /// was measured. <c>CensusVocabularyTests</c> pins the frontend set instead.
    /// </para>
    /// <para>
    /// AMUSE's renderer analysis does not report which frontend attested
    /// the material. Repeat the identity check here rather than changing a
    /// production result just for the census. A verified material still
    /// belongs to its family when its alpha is unknown.
    /// </para>
    /// <para>
    /// Attestation hashes the whole normalized shader source, and avatars repeat
    /// material references across slots and renderers, so the memo removes real
    /// repeated work. It is scoped to one collection run and discarded with it;
    /// it holds material references and must not outlive the run.
    /// </para>
    /// </summary>
    internal sealed class CensusShaderFamily
    {
        private readonly Dictionary<Material, Census.ShaderFamilyAttestation>
            _memo = new Dictionary<Material, Census.ShaderFamilyAttestation>();

        internal Census.ShaderFamilyAttestation Of(Material material)
        {
            // Unity's overloaded equality reports a destroyed object as null.
            // Both frontends throw on a shaderless material, and the answer for
            // one is None either way.
            if (material == null || material.shader == null)
            {
                return Census.ShaderFamilyAttestation.None;
            }

            if (_memo.TryGetValue(material, out var cached))
            {
                return cached;
            }

            // A recognized Poiyomi name selects the trial, not its result.
            // A failed identity never falls through to lilToon.
            var family = Census.ShaderFamilyAttestation.None;
            if (PoiyomiSourceAttestation.TryClassifyShaderName(
                    material.shader.name, out _))
            {
                if (AttestsPoiyomi(material))
                {
                    family = Census.ShaderFamilyAttestation.Poiyomi;
                }
            }
            else if (LilToonMaterialSemantics
                     .AnalyzeBaseMaterial(material).IsSupportedMaterial)
            {
                family = Census.ShaderFamilyAttestation.LilToon;
            }

            _memo[material] = family;
            return family;
        }

        private static bool AttestsPoiyomi(Material material)
        {
            // The GUID chooses the request only. The 10.0 frontend has
            // no AnalyzeBaseMaterial; use its production alpha capture
            // and identity gate, including the measured source hash.
            if (Poiyomi100MaterialSemantics.UsesTenZeroRequests(material.shader))
            {
                var captured = UnityMaterialSemantics.CaptureAlphaMaterials(
                    new[] { material })[0];
                return UnityMaterialSemantics.IsPoiyomiTenZeroAlphaRecord(captured);
            }

            return PoiyomiMaterialSemantics.AnalyzeBaseMaterial(material)
                .IsSupportedMaterial;
        }
    }
}
