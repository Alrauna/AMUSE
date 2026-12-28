using System;
using System.Collections.Generic;
using System.Globalization;
using Alrauna.Amuse.Editor.Core.Analysis;
using Alrauna.Amuse.Editor.Core.Evidence;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.Core.Semantics;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Semantics;
using nadena.dev.ndmf;
using nadena.dev.ndmf.localization;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Build
{
    /// <summary>
    /// The AMUSE localizer and the typed report helpers. Every message is
    /// Information severity: a refusal is a normal AMUSE outcome, never a
    /// build failure. Each renderer report carries the renderer as its
    /// context object, so the NDMF console links straight to the object.
    /// </summary>
    internal static class AmuseReports
    {
        internal static readonly Localizer Localizer =
            new Localizer(
                "en-us",
                () => new List<(string, Func<string, string>)>
                {
                    ("en-us", AmuseReportStrings.Get),
                });

        /// <summary>
        /// One Information entry per refused material slot, so a build
        /// names the exact slot and the exact rule that stopped its proof.
        /// The report names the offending material by its project path
        /// when the capture recorded one, and the exact shader fact that
        /// stopped the alpha proof when the frontend recorded one.
        /// One refused slot is one entry: the caller passes the slot's
        /// texture capture refusals, so the entry carries their facts
        /// instead of a standalone texture entry repeating them.
        /// A <see cref="RendererAnalysisRefusal.None"/> is not a refusal,
        /// so it throws.
        /// </summary>
        internal static void SlotAnalysisRefusal(
            Renderer renderer,
            int slotIndex,
            RendererAnalysisRefusal cause,
            string rendererName = null,
            CapturedAlphaMaterial offender = null,
            AlphaUnknownReason unknownReason = null,
            IReadOnlyList<TextureCaptureRefusal> captureRefusals = null,
            string closureWaySentence = null)
        {
            if (cause == RendererAnalysisRefusal.None)
            {
                throw new InvalidOperationException(
                    "RendererAnalysisRefusal.None is not a refusal.");
            }

            var evidenceSentence = FeatureSentence(unknownReason);
            var captureSentence = CaptureSentence(captureRefusals);
            if (evidenceSentence.Length == 0)
            {
                evidenceSentence = captureSentence;
            }
            else if (captureSentence.Length > 0)
            {
                evidenceSentence = evidenceSentence + " " + captureSentence;
            }

            // A closure-failure slot carries its own way sentence, so the
            // entry names the unassigned slot, the out-of-range binding, or
            // the non-material swap instead of the bare refusal name.
            if (!string.IsNullOrEmpty(closureWaySentence))
            {
                evidenceSentence = evidenceSentence.Length == 0
                    ? closureWaySentence
                    : evidenceSentence + " " + closureWaySentence;
            }

            using (ErrorReport.WithContextObject(renderer))
            {
                ErrorReport.ReportError(
                    Localizer,
                    ErrorSeverity.Information,
                    AmuseReportStrings.SlotAnalysisKey(cause),
                    slotIndex,
                    cause.ToString(),
                    rendererName,
                    MaterialDescription(offender),
                    evidenceSentence);
            }
        }

        /// <summary>
        /// One sentence per texture capture refusal of this slot, so the
        /// slot entry names the property, the channel, and the reason the
        /// proof lost its texture data. Empty when the slot carries no
        /// capture refusal.
        /// </summary>
        private static string CaptureSentence(
            IReadOnlyList<TextureCaptureRefusal> captureRefusals)
        {
            if (captureRefusals == null || captureRefusals.Count == 0)
            {
                return "";
            }

            var sentences = new List<string>(captureRefusals.Count);
            foreach (var refusal in captureRefusals)
            {
                sentences.Add(string.Format(
                    AmuseReportStrings.Get(
                        "amuse.slotAnalysis.CaptureRefused"),
                    refusal.PropertyName,
                    refusal.Channel.ToString(),
                    refusal.Reason.ToString(),
                    refusal.HasSourceIdentity
                        ? "has a source identity"
                        : "has no source identity"));
            }

            return string.Join(" ", sentences);
        }

        /// <summary>
        /// The refused slot's material, named path-first: the project asset
        /// path when the capture recorded one, else the material name, else
        /// a plain word. A path names exactly one asset, so the author can
        /// find the material without searching by display name.
        /// </summary>
        private static string MaterialDescription(
            CapturedAlphaMaterial offender)
        {
            if (offender == null)
            {
                return "an unknown material";
            }

            if (!string.IsNullOrEmpty(offender.MaterialPath))
            {
                return "'" + offender.MaterialPath + "'";
            }

            if (!string.IsNullOrEmpty(offender.MaterialName))
            {
                return "'" + offender.MaterialName + "'";
            }

            return "an unnamed material";
        }

        /// <summary>
        /// One short sentence naming the exact shader fact that stopped the
        /// alpha proof, or an empty string when no reason was recorded. The
        /// slot-refusal report embeds it, so the reader sees the cause, not
        /// only the refused rule's name.
        /// </summary>
        internal static string FeatureSentence(AlphaUnknownReason reason)
        {
            if (reason == null)
            {
                return "";
            }

            switch (reason.Kind)
            {
                case AlphaUnknownKind.UnsupportedFeature:
                    var feature = reason.Feature != null
                        ? "the " + reason.Feature + " feature"
                        : "a shader feature";
                    var property = reason.Property != null
                        ? " (property " + reason.Property + ")"
                        : "";
                    return "AMUSE has no proven rule for " + feature +
                        property + ", so it cannot prove alpha.";
                case AlphaUnknownKind.FeatureRetention:
                    var retainedFeature = reason.Feature != null
                        ? "the " + reason.Feature + " feature"
                        : "a shader feature";
                    var retainedProperty = reason.Property != null
                        ? " (property " + reason.Property + ")"
                        : "";
                    return "AMUSE retains this material because " +
                        retainedFeature + " is active" + retainedProperty +
                        ". A moved triangle would lose its distance fade, " +
                        "so no triangle moves.";
                case AlphaUnknownKind.UnsupportedMultiState:
                    var multiState = reason.Feature != null
                        ? reason.Feature
                        : "an unnamed Multi state";
                    return string.Format(
                        AmuseReportStrings.Get(
                            "amuse.slotAnalysis.UnsupportedMultiState"),
                        multiState);
                case AlphaUnknownKind.UnsupportedShader:
                    return reason.ShaderName != null
                        ? "The shader '" + reason.ShaderName +
                          "' is not one AMUSE supports."
                        : "The shader is not one AMUSE supports.";
                case AlphaUnknownKind.UnattestedShader:
                    return reason.ShaderName != null
                        ? "The shader '" + reason.ShaderName +
                          "' names a supported family, but AMUSE cannot " +
                          "verify its source."
                        : "The material names a supported shader family, " +
                          "but AMUSE cannot verify its source.";
                case AlphaUnknownKind.RowNotAdmittedForAlpha:
                    return reason.ShaderName != null
                        ? "The shader '" + reason.ShaderName +
                          "' is Poiyomi Toon 10.0. AMUSE cannot separate " +
                          "alpha for this version yet."
                        : "The shader is Poiyomi Toon 10.0. AMUSE cannot " +
                          "separate alpha for this version yet.";
                default:
                    throw new InvalidOperationException(
                        "AlphaUnknownKind has an unhandled value. " +
                        "Every value needs its own report sentence.");
            }
        }

        /// <summary>
        /// Records one slot refusal in the finish state census.
        /// Emits the corresponding report entry.
        /// </summary>
        internal static void RecordRefusal(
            AmusePlatformFinishState finishState,
            Renderer renderer,
            int slotIndex,
            AlphaSeparationSlotRefusal cause,
            Material offendingMaterial = null,
            System.Collections.Generic.IReadOnlyDictionary<Material, Material>
                provenMapping = null,
            string detail = null)
        {
            finishState?.RecordSlotRefusal(cause);
            SlotSeparationRefusal(
                renderer,
                slotIndex,
                cause,
                offendingMaterial,
                provenMapping,
                detail);
        }

        /// <summary>
        /// One Information entry per slot whose prepared separation was
        /// dropped, with the slot index, the exact separation refusal, the
        /// renderer name, and — when the refusal names one — the offending
        /// material, plus the proven mapping's keys when provided, so a
        /// report distinguishes an admission gap from an identity mismatch.
        /// Optional detail replaces the cause text and names a copy by
        /// role only.
        /// A <see cref="AlphaSeparationSlotRefusal.None"/> is not a
        /// refusal, so it throws.
        /// </summary>
        internal static void SlotSeparationRefusal(
            Renderer renderer,
            int slotIndex,
            AlphaSeparationSlotRefusal cause,
            Material offendingMaterial = null,
            System.Collections.Generic.IReadOnlyDictionary<Material, Material>
                provenMapping = null,
            string detail = null)
        {
            if (cause == AlphaSeparationSlotRefusal.None)
            {
                throw new InvalidOperationException(
                    "AlphaSeparationSlotRefusal.None is not a refusal.");
            }

            // The separation refusals must stay readable after play mode
            // ends: the build-copy renderer is destroyed then, the
            // console's object link is dead, and the report text is the
            // only place that still names the renderer. NDMF renders a
            // null substitution as the literal "<missing>", so the name
            // falls back to the live renderer's own name, and a null
            // renderer keeps the honest placeholder.
            var rendererName = renderer != null ? renderer.gameObject.name : null;

            // The offending material arrives as the live build copy; the
            // report names the authoring asset when a producer registered
            // the copy's replacement. One resolve here covers every apply
            // and preparation call site that passes a live material.
            offendingMaterial = (Material)(
                RegisteredSourceIdentity.Resolve(offendingMaterial)
                ?? offendingMaterial);

            var names = new List<string>();
            if (provenMapping != null)
            {
                foreach (var key in provenMapping.Keys)
                {
                    // The mapping's keys are live build copies; the
                    // diagnostic names the authoring asset when a producer
                    // registered the copy's replacement, matching the
                    // offender naming above.
                    var namedKey =
                        RegisteredSourceIdentity.Resolve(key) ?? key;
                    names.Add(namedKey != null ? namedKey.name : "<null>");
                }
            }

            using (ErrorReport.WithContextObject(renderer))
            {
                ErrorReport.ReportError(
                    Localizer,
                    ErrorSeverity.Information,
                    AmuseReportStrings.SlotSeparationKey(cause),
                    slotIndex,
                    string.IsNullOrEmpty(detail)
                        ? cause.ToString()
                        : detail,
                    rendererName,
                    offendingMaterial,
                    names);
            }
        }

        /// <summary>
        /// One Information entry per prepared slot whose conversion
        /// admitted a depth-test divergence: the slot converted, and its
        /// moved triangles now draw under the normal depth rule. The
        /// report carries the fixed sentence that names the change. A
        /// slot without the divergence reports nothing here, exactly as
        /// before.
        /// </summary>
        internal static void SlotSeparationDivergence(
            Renderer renderer,
            int slotIndex,
            string rendererName = null)
        {
            using (ErrorReport.WithContextObject(renderer))
            {
                ErrorReport.ReportError(
                    Localizer,
                    ErrorSeverity.Information,
                    AmuseReportStrings.SlotSeparationDivergenceKey,
                    slotIndex,
                    rendererName);
            }
        }

        /// <summary>
        /// One Information entry per prepared slot whose conversion used
        /// the revised premultiply premise: the source scaled its color
        /// by alpha, and the moved triangles' alpha is exactly one, so
        /// the opaque material reproduces those colors exactly. A slot
        /// with a folded submesh selects the folded entries instead,
        /// which name the preserve setting and never claim exact
        /// colors, because the fold moved unproven triangles too. A
        /// fold whose cause was the Cutout submenu's own preserve value
        /// selects the folded cutout entries, which name that submenu.
        /// The cause rides the recorded membership, because two
        /// preserves can store equal values. A slot without a
        /// premultiply conversion reports nothing here, exactly as
        /// before.
        /// </summary>
        internal static void SlotSeparationPremultiplyNormalization(
            Renderer renderer,
            int slotIndex,
            string rendererName = null,
            bool slotHasFoldedSubmeshes = false,
            bool causedByCutoutPreset = false)
        {
            using (ErrorReport.WithContextObject(renderer))
            {
                string key;
                if (!slotHasFoldedSubmeshes)
                {
                    key = AmuseReportStrings
                        .SlotSeparationPremultiplyNormalizationKey;
                }
                else if (causedByCutoutPreset)
                {
                    key = AmuseReportStrings
                        .SlotSeparationPremultiplyNormalizationFoldedCutoutKey;
                }
                else
                {
                    key = AmuseReportStrings
                        .SlotSeparationPremultiplyNormalizationFoldedKey;
                }

                ErrorReport.ReportError(
                    Localizer,
                    ErrorSeverity.Information,
                    key,
                    slotIndex,
                    rendererName);
            }
        }

        /// <summary>
        /// One Information entry per folded surviving submesh whose
        /// triangles moved onto the opaque material without an opacity
        /// proof: the preserve fold moved a split whose unproven share
        /// sat below the preserve setting. A fold whose cause was the
        /// Cutout submenu's own preserve value selects the cutout
        /// entries, which name that submenu. The cause rides the
        /// recorded membership, because two preserves can store equal
        /// values. The report names the renderer, the slot, and the
        /// exact unproven triangle count, so the user can weigh the
        /// flatten against the setting. A submesh without a fold
        /// reports nothing here, exactly as before, and a refused slot
        /// never reaches its report.
        /// </summary>
        internal static void SlotSeparationForcedOpaque(
            Renderer renderer,
            int slotIndex,
            int unprovenTriangleCount,
            string rendererName = null,
            bool causedByCutoutPreset = false)
        {
            using (ErrorReport.WithContextObject(renderer))
            {
                ErrorReport.ReportError(
                    Localizer,
                    ErrorSeverity.Information,
                    causedByCutoutPreset
                        ? AmuseReportStrings
                            .SlotSeparationForcedOpaqueCutoutKey
                        : AmuseReportStrings.SlotSeparationForcedOpaqueKey,
                    slotIndex,
                    rendererName,
                    UnprovenTrianglesPhrase(unprovenTriangleCount));
            }
        }
        /// <summary>
        /// One Information entry per texture whose capture refused, with
        /// the slot index, the texture property, the sampled channel, the
        /// storage format, and the texture name: the entry states the lost
        /// evidence and never claims the slot's outcome.
        /// </summary>
        internal static void TextureCaptureRefusal(
            Renderer renderer,
            int slotIndex,
            TextureCaptureRefusal refusal)
        {
            // A None reason is not a refusal. This guard keeps the dead
            // key "amuse.texture.None" out of the console.
            if (refusal.Reason == TextureCaptureRefusalReason.None)
            {
                throw new InvalidOperationException(
                    "TextureCaptureRefusalReason.None is not a refusal.");
            }

            using (ErrorReport.WithContextObject(renderer))
            {
                ErrorReport.ReportError(
                    Localizer,
                    ErrorSeverity.Information,
                    AmuseReportStrings.TextureCaptureKey(refusal.Reason),
                    slotIndex,
                    refusal.PropertyName,
                    refusal.Channel.ToString(),
                    refusal.Reason.ToString(),
                    refusal.HasSourceIdentity
                        ? "has a source identity"
                        : "has no source identity",
                    refusal.FormatName,
                    refusal.TextureName);
            }
        }
        /// <summary>
        /// One Information entry per texture whose source has no alpha
        /// channel. The classification proved those triangles from the
        /// format theorem; this report only names the likely material
        /// misconfiguration, so the author can fix the shader type. It
        /// refuses nothing and changes no classification outcome.
        /// </summary>
        internal static void TextureAlphaMissing(
            Renderer renderer,
            int slotIndex,
            string propertyName)
        {
            using (ErrorReport.WithContextObject(renderer))
            {
                ErrorReport.ReportError(
                    Localizer,
                    ErrorSeverity.Information,
                    AmuseReportStrings.TextureAlphaMissingKey,
                    slotIndex,
                    propertyName);
            }
        }

        /// <summary>
        /// One Information entry per refused material resolution on a
        /// resolved slot. The slot stays resolved and nothing is refused
        /// at slot scope, so this entry is a diagnostic only: it names
        /// the lost proof reason and the offender material, and it
        /// changes no classification outcome and no census record.
        /// </summary>
        internal static void SlotResolutionRefused(
            Renderer renderer,
            int slotIndex,
            string rendererName,
            CapturedAlphaMaterial offenderMaterial,
            AlphaResolutionFailure failure)
        {
            using (ErrorReport.WithContextObject(renderer))
            {
                ErrorReport.ReportError(
                    Localizer,
                    ErrorSeverity.Information,
                    AmuseReportStrings.SlotResolutionKey(failure),
                    slotIndex,
                    rendererName,
                    MaterialDescription(offenderMaterial),
                    ResolutionFailureSentence(failure));
            }
        }

        /// <summary>
        /// One Information entry per refused renderer. The mapping refusal
        /// carries the two slot counts the refusal was computed from, so
        /// the reader can tell which side to change. The counts ride the
        /// refusal because the captured slot basis, not a live re-read,
        /// is the truth the decision used. Causes whose templates name no
        /// counts ignore the two arguments.
        /// </summary>
        internal static void RendererRefusal(
            Renderer renderer,
            RendererAnalysisRefusal cause,
            int meshSubMeshCount = -1,
            int materialSlotCount = -1,
            string detail = null)
        {
            // A None cause is not a refusal. This guard keeps the dead
            // key "amuse.renderer.None" out of the console.
            if (cause == RendererAnalysisRefusal.None)
            {
                throw new InvalidOperationException(
                    "RendererAnalysisRefusal.None is not a refusal.");
            }

            using (ErrorReport.WithContextObject(renderer))
            {
                ErrorReport.ReportError(
                    Localizer,
                    ErrorSeverity.Information,
                    AmuseReportStrings.RendererKey(cause),
                    SlotCountPhrase(meshSubMeshCount),
                    SlotCountPhrase(materialSlotCount),
                    renderer != null ? renderer.gameObject.name : null,
                    string.IsNullOrEmpty(detail) ? "" : detail);
            }
        }

        /// <summary>
        /// One plain sentence naming the way the material dependency
        /// closure failed. The renderer entry prints it so the reader
        /// can tell a read failure from an unassigned slot. An
        /// unhandled value throws, so every enum value needs its own
        /// sentence.
        /// </summary>
        internal static string ClosureFailureSentence(
            MaterialDependencyClosureFailure failure)
        {
            switch (failure)
            {
                case MaterialDependencyClosureFailure
                        .MissingCurrentMaterial:
                    return "The renderer has a material slot with no " +
                           "material assigned. ";
                case MaterialDependencyClosureFailure.SlotOutOfRange:
                    return "An animation binds a material slot the " +
                           "renderer does not have. ";
                case MaterialDependencyClosureFailure.InvalidSwapValue:
                    return "An animation swaps in something that is not " +
                           "a material. ";
                default:
                    throw new InvalidOperationException(
                        "MaterialDependencyClosureFailure has an unhandled value. " +
                        "Every value needs its own report sentence.");
            }
        }

        /// <summary>
        /// One plain sentence naming the way one material's alpha proof
        /// refused. The slot-resolution entry embeds it, so the reader
        /// sees the cause and not only the refused rule's name. An
        /// unhandled value throws, so every enum value needs its own
        /// sentence.
        /// </summary>
        internal static string ResolutionFailureSentence(
            AlphaResolutionFailure failure)
        {
            // SemanticsUnknown promotes to a slot refusal at ResolveSlot
            // and never reaches this path. None never names a fact.
            if (failure == AlphaResolutionFailure.None ||
                failure == AlphaResolutionFailure.SemanticsUnknown)
            {
                throw new InvalidOperationException(
                    "Slot resolution reporting has no sentence for " +
                    failure + ".");
            }

            switch (failure)
            {
                case AlphaResolutionFailure.UnsupportedMultiplier:
                    return "The alpha proof multiplies a sampled alpha " +
                           "by a value above one. ";
                case AlphaResolutionFailure.MissingTextureEvidence:
                    return "The alpha proof needs texture data the " +
                           "capture could not read. ";
                case AlphaResolutionFailure.UnsupportedUvMapping:
                    return "The alpha proof samples its texture with a " +
                           "UV mapping AMUSE cannot prove. ";
                default:
                    throw new InvalidOperationException(
                        "AlphaResolutionFailure has an unhandled value. " +
                        "Every value needs its own report sentence.");
            }
        }

        /// <summary>
        /// A slot count renders as a noun phrase, so the sentence stays
        /// grammatical for zero, one, and many, and an unreadable count
        /// never prints as a number.
        /// </summary>
        internal static string SlotCountPhrase(int count)
        {
            if (count < 0)
            {
                return "an unknown number of material slots";
            }

            return count == 1
                ? "1 material slot"
                : count + " material slots";
        }

        /// <summary>
        /// The unproven triangle count as a count phrase, so the forced
        /// report reads as plain English for every count. The caller-side
        /// pluralization follows <see cref="SlotCountPhrase"/>.
        /// </summary>
        private static string UnprovenTrianglesPhrase(int count)
        {
            return count == 1
                ? "1 unproven triangle"
                : count + " unproven triangles";
        }

        internal static void ConsentDeclined(
            IReadOnlyList<string> subjects)
        {
            ErrorReport.ReportError(
                Localizer,
                ErrorSeverity.Information,
                "amuse.consent.Declined");
            foreach (var subject in subjects)
            {
                ErrorReport.ReportError(
                    Localizer,
                    ErrorSeverity.Information,
                    "amuse.consent.Subject",
                    subject);
            }
        }

        /// <summary>
        /// One Information entry per host lifecycle refusal, with the
        /// avatar root as its clickable context. A
        /// <see cref="HostLifecycleRefusal.None"/> next to a denied
        /// mutation permission is an invariant break, not a refusal, so
        /// it throws.
        /// </summary>
        internal static void LifecycleRefusal(
            GameObject avatarRoot, HostLifecycleRefusal cause)
        {
            if (cause == HostLifecycleRefusal.None)
            {
                throw new InvalidOperationException(
                    "HostLifecycleRefusal.None is not a refusal.");
            }

            using (ErrorReport.WithContextObject(avatarRoot))
            {
                ErrorReport.ReportError(
                    Localizer,
                    ErrorSeverity.Information,
                    AmuseReportStrings.HostKey(cause));
            }
        }

        /// <summary>
        /// One Information entry per avatar-scope atlas refusal, with
        /// the avatar root as its clickable context. The entry states
        /// what stopped and what the avatar keeps, so a refusal is a
        /// normal outcome and never a build failure. A
        /// <see cref="AtlasUseRefusal.None"/> is not a refusal, so it
        /// throws.
        /// </summary>
        internal static void AtlasRefusal(
            GameObject avatarRoot, AtlasUseRefusal cause)
        {
            if (cause == AtlasUseRefusal.None)
            {
                throw new InvalidOperationException(
                    "AtlasUseRefusal.None is not a refusal.");
            }

            using (ErrorReport.WithContextObject(avatarRoot))
            {
                ErrorReport.ReportError(
                    Localizer,
                    ErrorSeverity.Information,
                    AmuseReportStrings.AtlasKey(cause));
            }
        }

        /// <summary>
        /// One Information entry per avatar-scope merge refusal, with
        /// the avatar root as its clickable context. The entry states
        /// what stopped and what the avatar keeps, so a refusal is a
        /// normal outcome and never a build failure. A
        /// <see cref="MergeAvatarRefusal.None"/> is not a refusal, so
        /// it throws.
        /// </summary>
        internal static void MergeRefusal(
            GameObject avatarRoot, MergeAvatarRefusal refusal)
        {
            if (refusal == MergeAvatarRefusal.None)
            {
                throw new InvalidOperationException(
                    "MergeAvatarRefusal.None is not a refusal.");
            }

            using (ErrorReport.WithContextObject(avatarRoot))
            {
                ErrorReport.ReportError(
                    Localizer,
                    ErrorSeverity.Information,
                    AmuseReportStrings.MergeKey(refusal));
            }
        }

        /// <summary>
        /// One Information entry per refused atlas use. The title names
        /// the slot, the renderer, and the material, because the build
        /// copy is gone after Play mode ends. The description ends with
        /// the detail that names the exact bad value. A budget cause
        /// states its value and limit. The renderer, the material, and
        /// the texture are clickable, in that order. A
        /// <see cref="AtlasUseRefusal.None"/> cannot reach here, because
        /// the record rejects it.
        /// </summary>
        internal static void AtlasUseLine(AtlasUseRefusalRecord record)
        {
            if (record == null)
            {
                throw new ArgumentNullException(nameof(record));
            }

            ReportWithContexts(
                AmuseReportStrings.AtlasKey(record.Cause),
                AtlasUseArguments(record),
                record.Texture,
                record.Material,
                record.Renderer);
        }

        /// <summary>
        /// The substitution arguments of one use refusal line. The
        /// console and the inspector view share them, so both show the
        /// same text.
        /// </summary>
        internal static string[] AtlasUseArguments(
            AtlasUseRefusalRecord record)
        {
            return new[]
            {
                record.Slot.ToString(CultureInfo.InvariantCulture),
                record.Renderer != null
                    ? record.Renderer.gameObject.name
                    : "a removed renderer",
                ByteSizePhrase(record.ValueBytes),
                ByteSizePhrase(record.LimitBytes),
                MaterialPhrase(record.Material),
                record.Detail.Length == 0 ? "" : " " + record.Detail,
            };
        }

        /// <summary>
        /// A byte count in megabytes with one decimal, followed by the
        /// exact byte count, so a reader sees both the size and the
        /// exact number.
        /// </summary>
        internal static string ByteSizePhrase(long bytes)
        {
            return (bytes / 1048576.0).ToString(
                       "0.0", CultureInfo.InvariantCulture) +
                   " MB (" + bytes.ToString(CultureInfo.InvariantCulture) +
                   " bytes)";
        }

        /// <summary>
        /// The detail of a refused group: the sum it would reach and the
        /// limit, each in MB and in bytes.
        /// </summary>
        internal static string MergeBudgetRefusalDetail(long valueBytes, long limitBytes)
        {
            return "With this merge the merged slots would add " +
                   ByteSizePhrase(valueBytes) +
                   ". Extra Memory allows " +
                   ByteSizePhrase(limitBytes) + ".";
        }

        internal static string MaterialPhrase(Material material)
        {
            if (material == null)
            {
                return "no material";
            }

            return string.IsNullOrEmpty(material.name)
                ? "an unnamed material"
                : "material '" + material.name + "'";
        }

        /// <summary>
        /// One Information entry per atlas page set. The entry states
        /// the merge-ready result, the allocation change with its
        /// cause, and that atlasing alone does not reduce draw calls
        /// (design sections 1, 10, and 11). It lists every page and
        /// every slot of the set. The avatar root, the member
        /// materials, and the member textures are clickable.
        /// </summary>
        internal static void AtlasPageSetLine(
            GameObject avatarRoot, AtlasPageSet pageSet)
        {
            var pageLines = new List<string>(pageSet.Pages.Count);
            if (pageSet.SurfaceSummary.Length != 0) pageLines.Add(pageSet.SurfaceSummary);
            for (var index = 0; index < pageSet.Pages.Count; index++)
            {
                pageLines.Add(AtlasPageLine(index, pageSet.Pages[index]));
            }

            var slotLines = new List<string>(pageSet.Members.Count);
            var textures = new List<UnityEngine.Object>();
            var materials = new List<UnityEngine.Object>();
            foreach (var member in pageSet.Members)
            {
                slotLines.Add(
                    "Slot " +
                    member.SlotIndex.ToString(CultureInfo.InvariantCulture) +
                    " of renderer '" +
                    (member.Renderer != null
                        ? member.Renderer.gameObject.name
                        : "a removed renderer") +
                    "': " + MaterialPhrase(member.Material) +
                    ", texture '" +
                    (member.Texture != null ? member.Texture.name : "") +
                    "' (" +
                    member.TextureWidth.ToString(CultureInfo.InvariantCulture) +
                    " x " +
                    member.TextureHeight.ToString(CultureInfo.InvariantCulture) +
                    "), page " +
                    member.PageIndex.ToString(CultureInfo.InvariantCulture) +
                    ".");
                AddDistinct(textures, member.Texture);
                AddDistinct(materials, member.Material);
            }

            var contexts = new List<UnityEngine.Object>(textures);
            contexts.AddRange(materials);
            contexts.Add(avatarRoot);
            ReportWithContexts(
                "amuse.atlas.PageSet",
                new object[]
                {
                    pageSet.GroupIndex,
                    pageSet.ShaderRowName,
                    CountPhrase(pageSet.PageCount, "page", "pages"),
                    SlotCountPhrase(pageSet.UseCount),
                    ByteSizePhrase(pageSet.PageBytes),
                    CountPhrase(
                        pageSet.SourceCount,
                        "source texture",
                        "source textures"),
                    ByteSizePhrase(pageSet.SourceBytes),
                    string.Join("\n", pageLines),
                    string.Join("\n", slotLines),
                },
                contexts.ToArray());
        }

        /// <summary>
        /// One page of a page set as one line of text. A companion
        /// page names its main page and its route property.
        /// </summary>
        internal static string AtlasPageLine(
            int pageIndex, AtlasPageSetPage page)
        {
            var label = page.RouteProperty == null
                ? "Page " + pageIndex.ToString(CultureInfo.InvariantCulture)
                : "Page " +
                  page.MainPageIndex.ToString(CultureInfo.InvariantCulture) +
                  " for '" + page.RouteProperty + "'";
            return label + ": " +
                   page.Width.ToString(CultureInfo.InvariantCulture) +
                   " x " +
                   page.Height.ToString(CultureInfo.InvariantCulture) +
                   ", " + page.Format + ", " +
                   page.MipCount.ToString(CultureInfo.InvariantCulture) +
                   " mip levels, " +
                   CountPhrase(page.RegionCount, "region", "regions") + ". " +
                   (page.Compact ? "UV islands" : "Rectangles") +
                   (page.ExactTail ? ", exact lower mips." : ", protected mip levels only. Review distant views.");
        }

        /// <summary>
        /// One Information entry per avatar that reached the atlas
        /// analysis. It counts the atlased slots out of every captured
        /// slot, states the page totals, and counts the slots that did
        /// not atlas per cause, the most frequent cause first.
        /// </summary>
        internal static void AtlasSummaryLine(
            GameObject avatarRoot,
            int slotCount,
            int atlasedSlotCount,
            IReadOnlyList<AtlasPageSet> pageSets,
            IReadOnlyList<AtlasUseRefusalRecord> refusals)
        {
            var pageCount = 0;
            long pageBytes = 0;
            long sourceBytes = 0;
            foreach (var pageSet in pageSets)
            {
                pageCount += pageSet.PageCount;
                pageBytes += pageSet.PageBytes;
                sourceBytes += pageSet.SourceBytes;
            }

            ReportWithContexts(
                "amuse.atlas.Summary",
                new object[]
                {
                    atlasedSlotCount.ToString(CultureInfo.InvariantCulture),
                    slotCount.ToString(CultureInfo.InvariantCulture),
                    CountPhrase(pageSets.Count, "page set", "page sets"),
                    CountPhrase(pageCount, "page", "pages"),
                    ByteSizePhrase(pageBytes),
                    ByteSizePhrase(sourceBytes),
                    CauseCountLines(refusals),
                },
                avatarRoot);
        }

        /// <summary>
        /// One Information entry per avatar that reached the merge
        /// analysis. It counts the merged slots out of every captured
        /// slot, the groups, the memory they add, and the merged slots
        /// whose saving needs d4rk. It counts the slots that did not
        /// merge per cause, the most frequent cause first. Spec
        /// section 6.11.
        /// </summary>
        internal static void MergeSummaryLine(
            GameObject avatarRoot,
            int slotCount,
            int mergedUseCount,
            IReadOnlyList<MergeGroupRecord> groups,
            long addedBytes,
            int d4rkDependentUseCount,
            IReadOnlyList<MergeUseRefusalRecord> refusals)
        {
            int direct = 0, conditional = 0;
            foreach (var group in groups)
            {
                direct += group.DirectSlotReduction;
                conditional += group.ConditionalSlotReduction;
            }
            ReportWithContexts(
                "amuse.merge.Summary",
                new object[]
                {
                    mergedUseCount.ToString(CultureInfo.InvariantCulture),
                    slotCount.ToString(CultureInfo.InvariantCulture),
                    CountPhrase(groups.Count, "merge group", "merge groups"),
                    ByteSizePhrase(addedBytes),
                    d4rkDependentUseCount.ToString(
                        CultureInfo.InvariantCulture),
                    MergeCauseCountLines(refusals),
                    direct,
                    conditional,
                },
                avatarRoot);
        }

        /// <summary>
        /// One report per stock group with clickable source materials.
        /// </summary>
        internal static void MergeGroupLine(
            GameObject avatarRoot, int groupIndex, MergeGroupRecord group)
        {
            if (group == null)
            {
                throw new ArgumentNullException(nameof(group));
            }

            var slotLines = new List<string>(group.Uses.Count);
            var materials = new List<UnityEngine.Object>();
            for (var id = 0; id < group.Uses.Count; id++)
            {
                var use = group.Uses[id];
                slotLines.Add(
                    "Slot " +
                    use.Slot.ToString(CultureInfo.InvariantCulture) +
                    " of renderer '" +
                    group.Labels[id] +
                    "': " + MaterialPhrase(use.Material) + ".");
                AddDistinct(materials, use.Material);
            }

            if (group.Destination >= 0)
                slotLines.Add("Output slot " + group.Destination + ". Renderers removed: " + group.RemovedRenderers + ".");
            var contexts = new List<UnityEngine.Object>(materials)
            {
                avatarRoot,
            };
            ReportWithContexts(
                "amuse.merge.Group",
                new object[]
                {
                    groupIndex.ToString(CultureInfo.InvariantCulture),
                    group.ShaderRowName,
                    SlotCountPhrase(group.Uses.Count),
                    AmuseReportStrings.Get(
                        "amuse.merge.Mode." + group.Mode) + (group.OrderReview == null ? "" : " " + group.OrderReview),
                    ByteSizePhrase(group.AddedBytes),
                    string.Join("\n", slotLines),
                    group.DirectSlotReduction,
                    group.ConditionalSlotReduction,
                },
                contexts.ToArray());
        }

        /// <summary>
        /// One Information entry per refused merge use. The title names
        /// the slot, the renderer and the material. The description
        /// names the cause and ends with the detail that names the
        /// exact value. The material and the renderer are clickable.
        /// </summary>
        internal static void MergeUseLine(MergeUseRefusalRecord record)
        {
            if (record == null)
            {
                throw new ArgumentNullException(nameof(record));
            }

            ReportWithContexts(
                "amuse.merge.UseRefused",
                new object[]
                {
                    record.SlotIndex.ToString(CultureInfo.InvariantCulture),
                    record.Renderer != null
                        ? record.Renderer.gameObject.name
                        : "a removed renderer",
                    MaterialPhrase(record.Material),
                    AmuseReportStrings.Get(
                        AmuseReportStrings.MergeUseKey(record.Refusal) +
                        ":short"),
                    record.Detail.Length == 0 ? "" : " " + record.Detail,
                },
                record.Material,
                record.Renderer);
        }

        private static string MergeCauseCountLines(
            IReadOnlyList<MergeUseRefusalRecord> refusals)
        {
            if (refusals.Count == 0)
            {
                return "";
            }

            var counts = new Dictionary<MergeUseRefusal, int>();
            foreach (var refusal in refusals)
            {
                counts.TryGetValue(refusal.Refusal, out var count);
                counts[refusal.Refusal] = count + 1;
            }

            var causes = new List<MergeUseRefusal>(counts.Keys);
            causes.Sort((left, right) =>
            {
                var byCount = counts[right].CompareTo(counts[left]);
                return byCount != 0
                    ? byCount
                    : ((int)left).CompareTo((int)right);
            });

            var lines = new List<string>(causes.Count);
            foreach (var cause in causes)
            {
                lines.Add(
                    "- " +
                    counts[cause].ToString(CultureInfo.InvariantCulture) +
                    ": " +
                    AmuseReportStrings.Get(
                        AmuseReportStrings.MergeUseKey(cause) + ":short"));
            }

            return "\n\nSlots that did not merge, by cause:\n" +
                   string.Join("\n", lines);
        }

        /// <summary>
        /// One Information entry per avatar whose material slots or
        /// texture bytes changed through AMUSE. The bytes cover 2D
        /// textures and texture arrays. It states both numbers before
        /// and after, so the owner can weigh a split slot, an atlas page
        /// or a texture array against the performance rank.
        /// </summary>
        internal static void FootprintLine(
            GameObject avatarRoot,
            AvatarFootprint before,
            AvatarFootprint after, long temporaryPeak, long addedBytes)
        {
            ReportWithContexts(
                "amuse.footprint.Summary",
                new object[]
                {
                    before.MaterialSlotCount.ToString(
                        CultureInfo.InvariantCulture),
                    after.MaterialSlotCount.ToString(
                        CultureInfo.InvariantCulture),
                    ByteSizePhrase(before.TextureBytes),
                    ByteSizePhrase(after.TextureBytes),
                    Pair(before.SwapCoverageKnown ? ByteSizePhrase(before.SwapOnlyBytes) : "unknown",
                        after.SwapCoverageKnown ? ByteSizePhrase(after.SwapOnlyBytes) : "unknown"),
                    Pair(ByteSizePhrase(before.StreamingEligibleBytes), ByteSizePhrase(after.StreamingEligibleBytes)),
                    Pair(before.UnknownTextureCount.ToString(CultureInfo.InvariantCulture),
                        after.UnknownTextureCount.ToString(CultureInfo.InvariantCulture)),
                    Pair(ByteSizePhrase(before.MeshBytes), ByteSizePhrase(after.MeshBytes)) +
                        ". Distinct assigned materials: " + Pair(before.DistinctMaterialCount.ToString(CultureInfo.InvariantCulture),
                            after.DistinctMaterialCount.ToString(CultureInfo.InvariantCulture)),
                    ByteSizePhrase(temporaryPeak),
                    ByteSizePhrase(addedBytes),
                },
                avatarRoot);

            // NDMF SimpleError substitutes only single-digit placeholders.
            static string Pair(string oldValue, string newValue) => oldValue + " before and " + newValue + " after";
        }

        private static string CauseCountLines(
            IReadOnlyList<AtlasUseRefusalRecord> refusals)
        {
            if (refusals.Count == 0)
            {
                return "";
            }

            var counts = new Dictionary<AtlasUseRefusal, int>();
            foreach (var refusal in refusals)
            {
                counts.TryGetValue(refusal.Cause, out var count);
                counts[refusal.Cause] = count + 1;
            }

            var causes = new List<AtlasUseRefusal>(counts.Keys);
            causes.Sort((left, right) =>
            {
                var byCount = counts[right].CompareTo(counts[left]);
                return byCount != 0
                    ? byCount
                    : ((int)left).CompareTo((int)right);
            });

            var lines = new List<string>(causes.Count);
            foreach (var cause in causes)
            {
                lines.Add(
                    "- " +
                    counts[cause].ToString(CultureInfo.InvariantCulture) +
                    ": " +
                    AmuseReportStrings.Get(
                        AmuseReportStrings.AtlasKey(cause) + ":short"));
            }

            return "\n\nSlots that did not atlas, by cause:\n" +
                   string.Join("\n", lines);
        }

        private static void AddDistinct(
            List<UnityEngine.Object> objects, UnityEngine.Object item)
        {
            if (item != null && !objects.Contains(item))
            {
                objects.Add(item);
            }
        }

        internal static void NativeLine(GameObject avatarRoot, string detail)
        {
            ReportWithContexts("amuse.native.Result", new object[] { detail }, avatarRoot);
        }

        /// <summary>
        /// Reports one entry with every context object clickable. NDMF
        /// shows the context pushed last first, so the caller passes
        /// the most important object last. A null context opens the
        /// no-op scope of NDMF and adds nothing.
        /// </summary>
        private static void ReportWithContexts(
            string key,
            object[] args,
            params UnityEngine.Object[] contexts)
        {
            var scopes = new List<IDisposable>(contexts.Length);
            try
            {
                foreach (var context in contexts)
                {
                    scopes.Add(ErrorReport.WithContextObject(context));
                }

                ErrorReport.ReportError(
                    Localizer,
                    ErrorSeverity.Information,
                    key,
                    args);
            }
            finally
            {
                for (var index = scopes.Count - 1; index >= 0; index--)
                {
                    scopes[index].Dispose();
                }
            }
        }

        private static string CountPhrase(
            int count, string singular, string plural)
        {
            return count == 1 ? "1 " + singular : count + " " + plural;
        }

        internal static void AvatarRefusal(
            GameObject avatarRoot, AvatarAnimationRefusal cause)
        {
            if (cause == AvatarAnimationRefusal.None)
            {
                throw new InvalidOperationException(
                    "AvatarAnimationRefusal.None is not a refusal.");
            }

            using (ErrorReport.WithContextObject(avatarRoot))
            {
                ErrorReport.ReportError(
                    Localizer,
                    ErrorSeverity.Information,
                    AmuseReportStrings.AvatarKey(cause));
            }
        }

        /// <summary>
        /// One Information entry when the active build target has no
        /// proof policy. The caller reports before analysis and keeps
        /// the conservative policy, so the entry names the target and
        /// the fact that the acceptance settings do nothing on it.
        /// </summary>
        internal static void UnsupportedSamplingTarget(
            GameObject avatarRoot, BuildTarget target)
        {
            using (ErrorReport.WithContextObject(avatarRoot))
            {
                ErrorReport.ReportError(
                    Localizer,
                    ErrorSeverity.Information,
                    "amuse.sampling.UnsupportedBuildTarget",
                    target.ToString());
            }
        }

        internal static void AvatarSummary(
            GameObject avatarRoot,
            int analyzedRenderers,
            int movedTriangles,
            int untouchedRenderers,
            AmuseBuildPath buildPath,
            bool alphaPolicyActive,
            bool anySeparatorSwitchOff,
            BuildTarget capturedTarget,
            AlphaSamplingPolicy capturedPolicy)
        {
            // The sampling disclosure names the captured target and the
            // selected policy category exactly once per analyzed build,
            // and it discloses even when zero triangles moved. It stays
            // separate from the tolerance sentence: the tolerance text
            // assumes moved triangles and describes the alpha
            // tolerances, never the sampling proof. The key builder
            // returns the base key; the disclosure reads the
            // description string, like every other summary sentence.
            var samplingSentence = string.Format(
                AmuseReportStrings.Get(
                    AmuseReportStrings.SamplingSummaryKey(capturedPolicy)
                    + ":description"),
                TargetGroupName(capturedTarget));
            var summary = string.Format(
                AmuseReportStrings.Get(
                    "amuse.summary.Title:description"),
                analyzedRenderers,
                movedTriangles,
                untouchedRenderers,
                samplingSentence);
            var policySentence = alphaPolicyActive
                ? " " + AmuseReportStrings.Get(
                    "amuse.summary.PolicyActive:description")
                : "";
            var separatorSentence = anySeparatorSwitchOff
                ? " " + AmuseReportStrings.Get(
                    "amuse.summary.SeparatorSwitchOff:description")
                : "";

            AmuseBuildStatusStore.Record(
                (buildPath == AmuseBuildPath.ApplyOnPlay
                    ? "Last play mode run: "
                    : "Last upload: ") + summary + policySentence +
                separatorSentence);

            using (ErrorReport.WithContextObject(avatarRoot))
            {
                var reportArguments = new List<object>
                {
                    analyzedRenderers,
                    movedTriangles,
                    untouchedRenderers,
                    samplingSentence,
                };
                if (alphaPolicyActive)
                {
                    // The tolerance disclosure keeps its own trailing
                    // argument, exactly as it previously followed the
                    // summary counts. The description format holds no
                    // slot for it, so the report itself stays inert and
                    // the status line above is where it surfaces.
                    reportArguments.Add(AmuseReportStrings.Get(
                        "amuse.summary.PolicyActive:description"));
                }
                if (anySeparatorSwitchOff)
                {
                    // The switch disclosure keeps its own trailing
                    // argument beside the tolerance disclosure. The
                    // description format holds no slot for it, so the
                    // report itself stays inert and the status line
                    // above is where it surfaces.
                    reportArguments.Add(AmuseReportStrings.Get(
                        "amuse.summary.SeparatorSwitchOff:description"));
                }

                ErrorReport.ReportError(
                    Localizer,
                    ErrorSeverity.Information,
                    "amuse.summary.Title",
                    reportArguments.ToArray());
            }
        }

        /// <summary>
        /// Reports how many slots this run kept fully on their original
        /// materials with nothing movable. The play record names each
        /// kept slot, but the record dies with the editor session. This
        /// entry is the part a later console comparison can still read,
        /// so a build pair that differs only in silently kept slots
        /// leaves a trace. Design decision of the 2026-11-01
        /// bimodality investigation.
        /// </summary>
        internal static void UntouchableCensus(
            GameObject avatarRoot,
            int slotCount,
            int triangleCount)
        {
            if (slotCount <= 0)
            {
                return;
            }

            using (ErrorReport.WithContextObject(avatarRoot))
            {
                ErrorReport.ReportError(
                    Localizer,
                    ErrorSeverity.Information,
                    "amuse.summary.UntouchableCensus",
                    slotCount,
                    triangleCount);
            }
        }

        /// <summary>
        /// The captured build target, named for the reader. Only the
        /// targets with a proof policy get their own name; a target
        /// without one keeps a plain name, because the selection refused
        /// it before the analysis ran.
        /// </summary>
        private static string TargetGroupName(BuildTarget target)
        {
            switch (target)
            {
                case BuildTarget.StandaloneWindows64:
                    return "the Windows target";
                case BuildTarget.Android:
                    return "the Android target";
                case BuildTarget.iOS:
                    return "the iOS target";
                default:
                    return "this build target";
            }
        }
    }

    /// <summary>
    /// Session-scoped last-build status for the component inspector.
    /// The slot is intentionally not keyed by avatar or build path:
    /// the processed build copy never survives to be inspected, so an
    /// object-identity key could never be read. The store describes
    /// the editor session's most recent AMUSE build, and the recorded
    /// text names the build path.
    /// </summary>
    internal static class AmuseBuildStatusStore
    {
        private static string Status;

        internal static void Record(string summary)
        {
            Status = summary;
        }

        internal static bool TryGet(out string summary)
        {
            summary = Status;
            return !string.IsNullOrEmpty(summary);
        }

        /// <summary>Clears the slot. Tests use this so one run cannot
        /// leak its status into the next.</summary>
        internal static void Forget()
        {
            Status = null;
        }
    }
}
