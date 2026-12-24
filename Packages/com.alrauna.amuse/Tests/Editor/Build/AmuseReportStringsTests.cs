using System;
using System.Collections.Generic;
using System.Linq;
using nadena.dev.ndmf;
using NUnit.Framework;
using UnityEngine;
using Alrauna.Amuse.Editor.Core.Analysis;
using Alrauna.Amuse.Editor.Core.Evidence;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Core.Semantics;

namespace Alrauna.Amuse.Tests.Editor.Build
{
    /// <summary>
    /// Every refusal cause a report can name must have a plain English
    /// title and description in the string table. A cause without strings
    /// would surface as raw enum jargon to the user, so the completeness
    /// check enumerates the full vocabulary.
    /// </summary>
    public sealed class AmuseReportStringsTests
    {
        [Test]
        public void EveryRendererRefusalCauseHasPlainEnglishStrings()
        {
            foreach (RendererAnalysisRefusal cause in
                Enum.GetValues(typeof(RendererAnalysisRefusal)))
            {
                if (cause == RendererAnalysisRefusal.None)
                {
                    continue;
                }

                var key = AmuseReportStrings.RendererKey(cause);
                Assert.That(
                    AmuseReportStrings.Has(key), Is.True,
                    "missing title for " + cause);
                Assert.That(
                    AmuseReportStrings.Has(key + ":description"), Is.True,
                    "missing description for " + cause);
                Assert.That(
                    AmuseReportStrings.Has(key + ":hint"), Is.True,
                    "missing hint for " + cause);
            }
        }

        [Test]
        public void EveryAtlasUseRefusalCauseHasPlainEnglishStrings()
        {
            foreach (AtlasUseRefusal cause in
                Enum.GetValues(typeof(AtlasUseRefusal)))
            {
                if (cause == AtlasUseRefusal.None)
                {
                    continue;
                }

                var key = AmuseReportStrings.AtlasKey(cause);
                Assert.That(
                    AmuseReportStrings.Has(key), Is.True,
                    "missing title for " + cause);
                Assert.That(
                    AmuseReportStrings.Has(key + ":description"), Is.True,
                    "missing description for " + cause);
                Assert.That(
                    AmuseReportStrings.Has(key + ":hint"), Is.True,
                    "missing hint for " + cause);
                Assert.That(
                    AmuseReportStrings.Get(key + ":short"), Is.Not.Empty,
                    "missing short cause phrase for " + cause);
            }
        }

        [Test]
        public void AtlasRefusalThrowsOnNone()
        {
            Assert.That(
                () => AmuseReports.AtlasRefusal(
                    null, AtlasUseRefusal.None),
                Throws.InvalidOperationException,
                "None is not a refusal, so the report helper must" +
                " reject it");
        }

        [Test]
        public void EveryMergeAvatarRefusalCauseHasPlainEnglishStrings()
        {
            foreach (MergeAvatarRefusal cause in
                Enum.GetValues(typeof(MergeAvatarRefusal)))
            {
                if (cause == MergeAvatarRefusal.None)
                {
                    continue;
                }

                var key = AmuseReportStrings.MergeKey(cause);
                Assert.That(
                    AmuseReportStrings.Has(key), Is.True,
                    "missing title for " + cause);
                Assert.That(
                    AmuseReportStrings.Has(key + ":description"), Is.True,
                    "missing description for " + cause);
                Assert.That(
                    AmuseReportStrings.Has(key + ":hint"), Is.True,
                    "missing hint for " + cause);
            }
        }

        [Test]
        public void MergeRefusalThrowsOnNone()
        {
            Assert.That(
                () => AmuseReports.MergeRefusal(
                    null, MergeAvatarRefusal.None),
                Throws.InvalidOperationException,
                "None is not a refusal, so the report helper must" +
                " reject it");
        }

        /// <summary>
        /// Catches a new merge use refusal without its cause phrase,
        /// which would print an empty cause in the summary and in the
        /// refused use line.
        /// </summary>
        [Test]
        public void EveryMergeUseRefusalCauseHasAShortCausePhrase()
        {
            foreach (MergeUseRefusal cause in
                Enum.GetValues(typeof(MergeUseRefusal)))
            {
                if (cause == MergeUseRefusal.None)
                {
                    continue;
                }

                Assert.That(
                    AmuseReportStrings.Get(
                        AmuseReportStrings.MergeUseKey(cause) + ":short"),
                    Is.Not.Empty,
                    "missing short cause phrase for " + cause);
            }
        }

        /// <summary>
        /// Catches a summary that drops the merged count, the slot
        /// count, or the count of merged slots whose saving needs d4rk,
        /// or that leaves a placeholder unfilled.
        /// </summary>
        [Test]
        public void TheSummaryLineNamesMergedUsesAndUsesThatDependOnD4rk()
        {
            var message = OnlyMessage(() => AmuseReports.MergeSummaryLine(
                null,
                7,
                5,
                new List<MergeGroupRecord>(),
                0,
                3,
                new[]
                {
                    new MergeUseRefusalRecord(
                        null, 2, null, MergeUseRefusal.MaterialValuesDiffer, ""),
                }));

            Assert.That(message, Does.Contain(
                "AMUSE merged 5 out of 7 material slots."));
            Assert.That(message, Does.Contain(
                "AMUSE built 0 merge groups. The groups add 0.0 MB" +
                " (0 bytes) of memory."));
            Assert.That(message, Does.Contain(
                "Slots participating in cross-renderer groups: 3."));
            Assert.That(message, Does.Contain("Direct slot reduction: 0. Additional slots conditional on d4rk: 0."));
            Assert.That(message, Does.Contain(
                "- 1: " + AmuseReportStrings.Get(
                    AmuseReportStrings.MergeUseKey(
                        MergeUseRefusal.MaterialValuesDiffer) + ":short")));
            Assert.That(message, Does.Not.Contain("{"));
        }

        /// <summary>
        /// Catches a refused use line that drops the detail or puts
        /// text after it, so the reader no longer finds the exact value
        /// at the end.
        /// </summary>
        [Test]
        public void AUseLineEndsWithTheExactValueThatStoppedIt()
        {
            const string detail = "The property '_Color' is (1, 0, 0, 1).";
            var message = OnlyMessage(() => AmuseReports.MergeUseLine(
                new MergeUseRefusalRecord(
                    null, 4, null,
                    MergeUseRefusal.MaterialValuesDiffer, detail)));

            Assert.That(message, Does.Contain(
                "AMUSE did not merge material slot 4"));
            Assert.That(message, Does.EndWith(
                "The cause: " + AmuseReportStrings.Get(
                    AmuseReportStrings.MergeUseKey(
                        MergeUseRefusal.MaterialValuesDiffer) + ":short") +
                ". The slot keeps its material. " + detail));
        }

        /// <summary>
        /// Catches a budget refusal that states only one unit, or
        /// swaps the value and the limit.
        /// </summary>
        [Test]
        public void ABudgetRefusalStatesValueAndLimitInMegabytesAndBytes()
        {
            var message = OnlyMessage(() => AmuseReports.MergeUseLine(
                new MergeUseRefusalRecord(
                    null, 0, null, MergeUseRefusal.ExtraMemoryBudget,
                    AmuseReports.MergeBudgetRefusalDetail(9_437_184, 8_388_608))));

            Assert.That(message, Does.Contain(
                "With this merge the merged slots would add 9.0 MB" +
                " (9437184 bytes). Extra Memory allows 8.0 MB" +
                " (8388608 bytes)."));
        }

        /// <summary>
        /// Catches a shared path refusal that prints an empty or raw
        /// cause, so the owner cannot tell why both renderers kept
        /// their slots.
        /// </summary>
        [Test]
        public void ASharedPathLineNamesTheOtherRendererAsTheCause()
        {
            const string detail = "Another renderer of the avatar has the path 'body'.";
            var message = OnlyMessage(() => AmuseReports.MergeUseLine(
                new MergeUseRefusalRecord(
                    null, 1, null, MergeUseRefusal.RendererPathShared, detail)));

            Assert.That(message, Does.EndWith(
                "The cause: another renderer of the avatar has the same" +
                " path. The slot keeps its material. " + detail));
        }

        /// <summary>
        /// Catches a group hint that promises unchanged pixels under
        /// Allow Draw Order Change, and a footprint line that hides the
        /// texture arrays an avatar uses. The changed texts stay simple
        /// English.
        /// </summary>
        [Test]
        public void TheGroupHintAndTheFootprintLineNameWhatTheyCover()
        {
            var hint = AmuseReportStrings.Get("amuse.merge.Group:hint");
            var footprint = AmuseReportStrings.Get("amuse.footprint.Summary:description");

            Assert.That(hint, Does.Not.Contain("renders as it did before"));
            Assert.That(hint, Does.Contain("With Allow Draw Order Change on"));
            Assert.That(hint, Does.Contain("equal depth can then look different"));
            Assert.That(footprint, Does.Contain("2D textures and texture arrays"));
            foreach (var text in new[]
                     {
                         hint,
                         footprint,
                         AmuseReportStrings.Get("amuse.footprint.Summary:hint"),
                         AmuseReportStrings.Get(
                             AmuseReportStrings.MergeUseKey(
                                 MergeUseRefusal.RendererPathShared) + ":short"),
                     })
            {
                Assert.That(text, Does.Not.Contain(";"));
                Assert.That(text, Does.Not.Contain("n't"));
            }
        }

        private static string OnlyMessage(Action report)
        {
            var entries = ErrorReport.CaptureErrors(report);
            Assert.That(entries, Has.Count.EqualTo(1));
            return entries[0].TheError.ToMessage();
        }

        [Test]
        public void EveryAlphaUnknownKindHasPlainEnglishSentence()
        {
            var reasons = new[]
            {
                AlphaUnknownReason.UnsupportedShader("lilToon"),
                AlphaUnknownReason.UnattestedShader("lilToon"),
                AlphaUnknownReason.UnsupportedFeature(
                    "Dissolve", "_DissolveParams"),
                AlphaUnknownReason.UnsupportedMultiState(
                    "the clipping canceller is enabled"),
                AlphaUnknownReason.FeatureRetention("Distance fade", "_DistanceFade"),
                AlphaUnknownReason.RowNotAdmittedForAlpha(
                    ".poiyomi/Poiyomi Toon"),
            };

            Assert.That(
                reasons.Select(reason => reason.Kind),
                Is.EquivalentTo(
                    Enum.GetValues(typeof(AlphaUnknownKind))
                        .Cast<AlphaUnknownKind>()),
                "every kind needs one row in this list");

            foreach (var reason in reasons)
            {
                Assert.That(
                    AmuseReports.FeatureSentence(reason),
                    Is.Not.Empty,
                    "missing sentence for " + reason.Kind);
            }

            // The Multi cause sentence comes from the string table, so a
            // table regression surfaces here and not only in a report.
            Assert.That(
                AmuseReportStrings.Has(
                    "amuse.slotAnalysis.UnsupportedMultiState"),
                Is.True,
                "missing the Multi cause sentence");
        }

        [Test]
        public void RowNotAdmittedForAlphaSentenceNamesTheShaderAndTheVersion()
        {
            Assert.That(
                AmuseReports.FeatureSentence(
                    AlphaUnknownReason.RowNotAdmittedForAlpha(
                        ".poiyomi/Poiyomi Toon")),
                Is.EqualTo(
                    "The shader '.poiyomi/Poiyomi Toon' is Poiyomi Toon " +
                    "10.0. AMUSE cannot separate alpha for this version " +
                    "yet."));
        }

        [Test]
        public void MappingRefusalDescriptionFormatsBothSlotCounts()
        {
            var description = string.Format(
                AmuseReportStrings.Get(
                    "amuse.renderer.UnprovenMaterialSlotMapping:description"),
                "3 material slots",
                "1 material slot");

            // Falsifier: an implementation that rewords the sentences
            // without placeholders renders the old text, states no
            // count, and leaves the reader unable to tell which side
            // is wrong.
            Assert.That(
                description, Does.Contain("mesh supports 3 material slots"));
            Assert.That(
                description, Does.Contain("renderer has 1 material slot"));
        }

        [Test]
        public void AtlasHintsMatchWhatThePassCanDo()
        {
            // The placement hint must offer the smaller region road,
            // not only a larger page size.
            Assert.That(
                AmuseReportStrings.Get(
                    "amuse.atlas.PlacementTooLarge:hint"),
                Does.Contain("UV area"),
                "the placement hint must name the used UV area");

            // The acquisition failure logs nothing, so the hint must
            // not send the reader to the console.
            var acquisition = AmuseReportStrings.Get(
                "amuse.atlas.SourceAcquisitionFailed:hint");
            Assert.That(
                acquisition, Does.Not.Contain("console"),
                "the acquisition hint must not name the console");
            Assert.That(
                acquisition, Does.Contain("copy"),
                "the acquisition hint must say AMUSE could not read a" +
                " copy of the texture");

            // A mesh with no submesh reuses the missing mesh entry,
            // so its hint must cover both shapes.
            Assert.That(
                AmuseReportStrings.Get("amuse.atlas.MissingMesh:hint"),
                Does.Contain("part"),
                "the missing mesh hint must cover a mesh with no" +
                " parts");
        }

        [Test]
        public void ForcedOpaqueEntryExistsWithThreeParts()
        {
            var key = "amuse.slotSeparation.ForcedOpaque";
            Assert.That(
                AmuseReportStrings.Has(key), Is.True,
                "missing title for the forced-opaque entry");
            Assert.That(
                AmuseReportStrings.Has(key + ":description"), Is.True,
                "missing description for the forced-opaque entry");
            Assert.That(
                AmuseReportStrings.Has(key + ":hint"), Is.True,
                "missing hint for the forced-opaque entry");

            var description = AmuseReportStrings.Get(key + ":description");
            Assert.That(
                description, Does.Contain("no opacity proof"),
                "the description must state the missing opacity proof");
            Assert.That(
                description,
                Does.Contain("Minimum Opaque Coverage to Preserve"),
                "the description must name the exact setting");
        }

        [Test]
        public void FoldedPremultiplyEntriesNameTheSettingNotExactColors()
        {
            var key = "amuse.slotSeparation.PremultiplyNormalizationFolded";
            Assert.That(
                AmuseReportStrings.Has(key), Is.True,
                "missing title for the folded premultiply entry");
            Assert.That(
                AmuseReportStrings.Has(key + ":description"), Is.True,
                "missing description for the folded premultiply entry");
            Assert.That(
                AmuseReportStrings.Has(key + ":hint"), Is.True,
                "missing hint for the folded premultiply entry");

            var description = AmuseReportStrings.Get(key + ":description");
            Assert.That(
                description,
                Does.Contain("Minimum Opaque Coverage to Preserve"),
                "the folded entry must name the preserve setting");
            Assert.That(
                description,
                Does.Not.Contain(
                    "The opaque material reproduces those colors exactly."),
                "a folded slot moved unproven triangles, so the entry " +
                "must not claim exact colors");
            Assert.That(
                description, Does.Contain("may differ"),
                "the folded entry must state the honest color premise");
        }

        [Test]
        public void CutoutForcedOpaqueEntryExistsWithThreeParts()
        {
            var key = "amuse.slotSeparation.ForcedOpaqueCutout";
            Assert.That(
                AmuseReportStrings.Has(key), Is.True,
                "missing title for the cutout forced-opaque entry");
            Assert.That(
                AmuseReportStrings.Has(key + ":description"), Is.True,
                "missing description for the cutout forced-opaque entry");
            Assert.That(
                AmuseReportStrings.Has(key + ":hint"), Is.True,
                "missing hint for the cutout forced-opaque entry");

            var description = AmuseReportStrings.Get(key + ":description");
            Assert.That(
                description, Does.Contain("no opacity proof"),
                "the description must state the missing opacity proof");
            Assert.That(
                description,
                Does.Contain("Minimum Opaque Coverage to Preserve"),
                "the description must name the exact setting");
            Assert.That(
                description, Does.Contain("Cutout submenu"),
                "the cutout variant must reference the Cutout submenu");
            Assert.That(
                AmuseReportStrings.Get(key + ":hint"),
                Does.Contain("Cutout submenu"),
                "the cutout hint must point at the Cutout submenu");
        }

        [Test]
        public void CutoutFoldedPremultiplyEntryExistsWithThreeParts()
        {
            var key =
                "amuse.slotSeparation." +
                "PremultiplyNormalizationFoldedCutout";
            Assert.That(
                AmuseReportStrings.Has(key), Is.True,
                "missing title for the cutout folded premultiply entry");
            Assert.That(
                AmuseReportStrings.Has(key + ":description"), Is.True,
                "missing description for the cutout folded premultiply " +
                "entry");
            Assert.That(
                AmuseReportStrings.Has(key + ":hint"), Is.True,
                "missing hint for the cutout folded premultiply entry");

            var description = AmuseReportStrings.Get(key + ":description");
            Assert.That(
                description,
                Does.Contain("Minimum Opaque Coverage to Preserve"),
                "the cutout folded entry must name the preserve setting");
            Assert.That(
                description, Does.Contain("Cutout submenu"),
                "the cutout variant must reference the Cutout submenu");
            Assert.That(
                description,
                Does.Not.Contain(
                    "The opaque material reproduces those colors exactly."),
                "a folded slot moved unproven triangles, so the entry " +
                "must not claim exact colors");
            Assert.That(
                description, Does.Contain("may differ"),
                "the cutout folded entry must state the honest color " +
                "premise");
            Assert.That(
                AmuseReportStrings.Get(key + ":hint"),
                Does.Contain("Cutout submenu"),
                "the cutout folded hint must point at the Cutout submenu");
        }

        [Test]
        public void DisclosureDescriptionsDescribeTheMovedSetAsOpaqueTriangles()
        {
            var descriptions = new[]
            {
                AmuseReportStrings.Get(
                    "amuse.slotSeparation.DepthTestDivergence:description"),
                AmuseReportStrings.Get(
                    "amuse.slotSeparation.PremultiplyNormalization" +
                    ":description"),
            };

            foreach (var description in descriptions)
            {
                Assert.That(
                    description,
                    Does.Contain(
                        "moved the opaque triangles of material slot"),
                    "the disclosure must describe the moved set as opaque " +
                    "triangles: " + description);
                Assert.That(
                    description, Does.Not.Contain("proven-opaque"),
                    "a disclosure of a moved set must not claim a proof " +
                    "the fold does not carry: " + description);
            }
        }

        [Test]
        public void RefusalEntryKeepsTheProvenOpaquePremise()
        {
            // The refusal moves nothing, so its premise stays genuine.
            var description = AmuseReportStrings.Get(
                "amuse.slotSeparation.OpaqueCoverageBelowMinimum" +
                ":description");
            Assert.That(
                description, Does.Contain("proven-opaque share"),
                "a refused slot moves nothing, so the entry keeps the " +
                "proven premise");
        }

        [Test]
        public void LockedMaterialPropertyBlockEntryExistsWithThreeParts()
        {
            var key = AmuseReportStrings.SlotSeparationKey(
                AlphaSeparationSlotRefusal.LockedMaterialPropertyBlock);
            Assert.That(
                AmuseReportStrings.Has(key), Is.True,
                "missing title for the locked property block entry");
            Assert.That(
                AmuseReportStrings.Has(key + ":description"), Is.True,
                "missing description for the locked property block " +
                "entry");
            Assert.That(
                AmuseReportStrings.Has(key + ":hint"), Is.True,
                "missing hint for the locked property block entry");

            var description = AmuseReportStrings.Get(key + ":description");
            Assert.That(
                description, Does.Contain("property block"),
                "the description must name the property block");
            Assert.That(
                description, Does.Contain("keeps its original locked " +
                    "material"),
                "the description must state what the slot keeps");
            Assert.That(
                AmuseReportStrings.Get(key + ":hint"),
                Does.Contain("property block").And.Contain(
                    "run the build again"),
                "the hint must name the fix and the next step");
        }

        [Test]
        public void LockedMaterialAnimationMismatchEntryExistsWithThreeParts()
        {
            var key = AmuseReportStrings.SlotSeparationKey(
                AlphaSeparationSlotRefusal
                    .LockedMaterialAnimationMismatch);
            Assert.That(
                AmuseReportStrings.Has(key), Is.True,
                "missing title for the animation mismatch entry");
            Assert.That(
                AmuseReportStrings.Has(key + ":description"), Is.True,
                "missing description for the animation mismatch entry");
            Assert.That(
                AmuseReportStrings.Has(key + ":hint"), Is.True,
                "missing hint for the animation mismatch entry");

            var description = AmuseReportStrings.Get(key + ":description");
            Assert.That(
                description, Does.Contain("animation"),
                "the description must name the animation");
            Assert.That(
                description, Does.Contain("bakes or reads under another " +
                    "name"),
                "the description must state why the locked material " +
                "ignores the curve");
            Assert.That(
                AmuseReportStrings.Get(key + ":hint"),
                Does.Contain("animation curves").And.Contain(
                    "run the build again"),
                "the hint must name the fix and the next step");
        }

        [Test]
        public void EveryHostRefusalCauseHasPlainEnglishStrings()
        {
            foreach (HostLifecycleRefusal cause in
                Enum.GetValues(typeof(HostLifecycleRefusal)))
            {
                if (cause == HostLifecycleRefusal.None)
                {
                    continue;
                }

                var key = AmuseReportStrings.HostKey(cause);
                Assert.That(
                    AmuseReportStrings.Has(key), Is.True,
                    "missing title for " + cause);
                Assert.That(
                    AmuseReportStrings.Has(key + ":description"), Is.True,
                    "missing description for " + cause);
            }
        }

        [Test]
        public void EveryAvatarAnimationRefusalCauseHasPlainEnglishStrings()
        {
            foreach (AvatarAnimationRefusal cause in
                Enum.GetValues(typeof(AvatarAnimationRefusal)))
            {
                if (cause == AvatarAnimationRefusal.None)
                {
                    continue;
                }

                var key = AmuseReportStrings.AvatarKey(cause);
                Assert.That(
                    AmuseReportStrings.Has(key), Is.True,
                    "missing title for " + cause);
                Assert.That(
                    AmuseReportStrings.Has(key + ":description"), Is.True,
                    "missing description for " + cause);
                Assert.That(
                    AmuseReportStrings.Has(key + ":hint"), Is.True,
                    "missing hint for " + cause);
            }
        }

        [Test]
        public void EveryTextureCaptureRefusalReasonHasPlainEnglishStrings()
        {
            foreach (TextureCaptureRefusalReason reason in Enum.GetValues(
                         typeof(TextureCaptureRefusalReason)))
            {
                if (reason == TextureCaptureRefusalReason.None)
                {
                    continue;
                }

                var key = AmuseReportStrings.TextureCaptureKey(reason);
                Assert.That(
                    AmuseReportStrings.Has(key), Is.True,
                    "missing title for " + reason);
                Assert.That(
                    AmuseReportStrings.Has(key + ":description"), Is.True,
                    "missing description for " + reason);
                Assert.That(
                    AmuseReportStrings.Has(key + ":hint"), Is.True,
                    "missing hint for " + reason);
            }
        }

        [Test]
        public void EverySlotResolutionFailureHasPlainEnglishStrings()
        {
            foreach (AlphaResolutionFailure failure in Enum.GetValues(
                         typeof(AlphaResolutionFailure)))
            {
                // SemanticsUnknown promotes to a slot refusal at
                // ResolveSlot and never reaches this key family.
                if (failure == AlphaResolutionFailure.None ||
                    failure == AlphaResolutionFailure.SemanticsUnknown)
                {
                    continue;
                }

                var key = AmuseReportStrings.SlotResolutionKey(failure);
                Assert.That(
                    AmuseReportStrings.Has(key), Is.True,
                    "missing title for " + failure);
                Assert.That(
                    AmuseReportStrings.Has(key + ":description"), Is.True,
                    "missing description for " + failure);
                Assert.That(
                    AmuseReportStrings.Has(key + ":hint"), Is.True,
                    "missing hint for " + failure);
                Assert.That(
                    AmuseReports.ResolutionFailureSentence(failure),
                    Is.Not.Empty,
                    "missing failure sentence for " + failure);
            }
        }

        [Test]
        public void SlotResolutionBuildersThrowOnNoneAndSemanticsUnknown()
        {
            // None never names a fact. SemanticsUnknown promotes to a
            // slot refusal at ResolveSlot and never reaches this path.
            Assert.Throws<InvalidOperationException>(
                () => AmuseReportStrings.SlotResolutionKey(
                    AlphaResolutionFailure.None));
            Assert.Throws<InvalidOperationException>(
                () => AmuseReportStrings.SlotResolutionKey(
                    AlphaResolutionFailure.SemanticsUnknown));
            Assert.Throws<InvalidOperationException>(
                () => AmuseReports.ResolutionFailureSentence(
                    AlphaResolutionFailure.None));
            Assert.Throws<InvalidOperationException>(
                () => AmuseReports.ResolutionFailureSentence(
                    AlphaResolutionFailure.SemanticsUnknown));
        }

        [Test]
        public void ConsentAndSummaryStringsExist()
        {
            Assert.That(
                AmuseReportStrings.Has("amuse.consent.Declined"), Is.True);
            Assert.That(
                AmuseReportStrings.Has("amuse.consent.Declined:description"),
                Is.True);
            Assert.That(
                AmuseReportStrings.Has("amuse.consent.Subject"), Is.True);
            Assert.That(
                AmuseReportStrings.Has("amuse.summary.Title"), Is.True);
            Assert.That(
                AmuseReportStrings.Has("amuse.summary.Title:description"),
                Is.True);
            Assert.That(
                AmuseReportStrings.Has(
                    "amuse.summary.SeparatorSwitchOff:description"),
                Is.True);
            Assert.That(
                AmuseReportStrings.Has("amuse.slotAnalysis.CaptureRefused"),
                Is.True);
        }

        [Test]
        public void RefusalNamingFixKeysExist()
        {
            // The per-cause loops cover the keys the key builders
            // produce. These literal checks pin the exact keys the
            // report naming fixes changed, so a table edit or a key
            // builder change cannot drop one silently.
            var keys = new[]
            {
                "amuse.slotSeparation.OpaqueConversionRefused:description",
                "amuse.renderer.LockedPoiyomiOriginalShaderUnattested",
                "amuse.renderer.LockedPoiyomiOriginalShaderUnattested:description",
                "amuse.renderer.MaterialDependencyClosureFailed",
                "amuse.renderer.MaterialDependencyClosureFailed:description",
                "amuse.texture.UnsupportedFormat:description",
                "amuse.texture.UnsupportedFormat:hint",
            };
            foreach (var key in keys)
            {
                Assert.That(AmuseReportStrings.Has(key), Is.True, key);
            }
        }

        // An unhandled closure failure value throws. This matches
        // the FeatureSentence discipline: no silent empty sentence.
        [Test]
        public void UnhandledClosureFailureThrows()
        {
            Assert.Throws<InvalidOperationException>(
                () => AmuseReports.ClosureFailureSentence(
                    (MaterialDependencyClosureFailure)999));
        }

        [Test]
        public void UnavailableCaptureHint_NamesTheUpstreamReplacement()
        {
            var hint = AmuseReportStrings.Get(
                "amuse.texture.UnavailableCapture:hint");

            Assert.That(hint, Does.Contain(
                "replaced the material texture with an in-memory copy"));
            Assert.That(hint, Does.Contain("Trace and Optimize"));
            Assert.That(hint, Does.Contain("LAC Texture Compressor"),
                "the hint names both known producers of in-memory copies");
        }

        [Test]
        public void UnavailableCaptureHint_NamesTheCharacterizedAtlasRule()
        {
            var hint = AmuseReportStrings.Get(
                "amuse.texture.UnavailableCapture:hint");

            Assert.That(hint, Does.Contain(
                "characterized version of Avatar Optimizer"),
                "the hint separates admitted atlases from the refusals " +
                "that remain");
            Assert.That(hint, Does.Contain("generated route"));
        }

        [Test]
        public void UnavailableCaptureHint_DropsTheFalseImportAdvice()
        {
            var hint = AmuseReportStrings.Get(
                "amuse.texture.UnavailableCapture:hint");

            // Falsifier: the old advice sent readers hunting for an
            // import problem that does not exist for a texture an
            // upstream build step created.
            Assert.That(hint, Does.Not.Contain(
                "Check that the texture is a real imported asset"));
        }

        [Test]
        public void RestoreMismatchStringsDescribeAVerifiedOriginalThatFailedToAlign()
        {
            var description = AmuseReportStrings.Get(
                "amuse.slotSeparation.TransientUnlockRestoreMismatch" +
                ":description");
            var reasonIndex =
                description.IndexOf("{1}", StringComparison.Ordinal);

            Assert.That(reasonIndex, Is.GreaterThan(0),
                "the description formats the aligner reason sentence");

            var beforeReason = description.Substring(0, reasonIndex);
            Assert.That(
                beforeReason,
                Does.Contain(
                    "The material is locked and its original shader is " +
                    "verified."),
                "the description states the verified original before " +
                "the reason");

            Assert.That(
                beforeReason,
                Does.Contain(
                    "The locked shader text did not match what AMUSE " +
                    "can reconstruct."),
                "the description names the reconstruction miss before " +
                "the reason");

            var hint = AmuseReportStrings.Get(
                "amuse.slotSeparation.TransientUnlockRestoreMismatch:hint");

            Assert.That(
                hint,
                Does.EndWith(
                    "The original shader is verified, so the miss is " +
                    "in the locked shader text."),
                "the hint points the reader at the locked shader text");
        }
    }

    public sealed class AmuseBuildStatusStoreTests
    {
        [Test]
        public void RecordedStatusIsReadableWithoutAKey()
        {
            try
            {
                AmuseBuildStatusStore.Record("analyzed 3 renderers");
                Assert.That(
                    AmuseBuildStatusStore.TryGet(out var summary),
                    Is.True);
                Assert.That(summary, Is.EqualTo("analyzed 3 renderers"));
            }
            finally
            {
                AmuseBuildStatusStore.Forget();
            }
        }

        [Test]
        public void EmptySlotHasNoStatus()
        {
            AmuseBuildStatusStore.Forget();
            Assert.That(
                AmuseBuildStatusStore.TryGet(out _), Is.False);
        }
    }
}