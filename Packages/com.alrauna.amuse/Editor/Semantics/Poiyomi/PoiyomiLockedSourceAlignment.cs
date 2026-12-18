using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine.Rendering;

namespace Alrauna.Amuse.Editor.Semantics.Poiyomi
{
    /// <summary>
    /// The outcome of one alignment attempt. A refusal carries one fixed
    /// detail sentence and the 1-based line of the original file (A3.1).
    /// </summary>
    internal readonly struct LockedSourceAlignmentResult
    {
        internal LockedSourceAlignmentResult(
            bool succeeded,
            AlignedLockedSource source,
            string refusalDetail,
            int originalLine)
        {
            Succeeded = succeeded;
            Source = source;
            RefusalDetail = refusalDetail;
            OriginalLine = originalLine;
        }

        internal bool Succeeded { get; }

        internal AlignedLockedSource Source { get; }

        internal string RefusalDetail { get; }

        internal int OriginalLine { get; }
    }

    /// <summary>
    /// Emulates the closed list of vendor lock edits on the attested
    /// original and matches the result against the generated text (A3).
    /// The type is pure. It takes strings and plain records and never
    /// touches a Unity object. Blocks stay empty until block hypotheses
    /// land (A3.7). The walk runs forward over one line range and can be
    /// re-entered for a sub range, which is the shape block hypotheses
    /// need.
    /// </summary>
    internal static class PoiyomiLockedSourceAlignment
    {
        // One fixed detail sentence per rule (A3.9). No sentence names a
        // property value or a path.
        private const string LineMismatchDetail =
            "A generated line does not match the expected line.";

        private const string UnconsumedLineDetail =
            "The generated text holds a line that no original edit produces.";

        private const string TwoLiteralsDetail =
            "One property shows two different baked literals.";

        private const string MixedUsesDetail =
            "One property mixes live and baked uses.";

        private const string SuffixAmbiguousDetail =
            "The rename suffix of the generated names is ambiguous.";

        private const string InlinedMarkerDetail =
            "The generated text holds an inlined marker.";

        private const string IncludeDetail =
            "The original text includes a file outside the Unity include set.";

        private const string OutsideSetDetail =
            "The original text holds a construct outside the accepted set.";

        private const string MissingPassDetail =
            "The original text holds no pass.";

        private const string EnumWithoutBakeDetail =
            "A render state enum text names a property that is not baked.";

        private const string EraDisagreementDetail =
            "Aligning eras disagree on the aligned facts.";

        private const string BlockAlignmentDetail =
            "Neither outcome of a block matches the generated text.";

        private const string BlockTieDetail =
            "A block outcome stays undecided.";

        private const string BlockUnclosedDetail =
            "A block in the original text never closes.";

        private const string OptimizerMissingDetail =
            "A program block misses the optimizer define.";

        // The fixed malformed Properties sentence (LA3). The alignment
        // refusal and the Gamma invariant share it.
        private const string MalformedPropertiesDetail =
            "The Properties text is not well formed.";

        private const string GenerationEraDetail =
            "The lock era never locked a shader of this generation.";

        // The base lookahead window after a block in surviving original
        // lines (A3.7). The window grows by itself on a tie.
        private const int LookaheadWindow = 8;

        // The closed set of Unity include files the aligner accepts
        // (A3.8). Any other include refuses.
        private static readonly string[] UnityIncludes =
        {
            "UnityCG.cginc",
            "HLSLSupport.cginc",
            "UnityShaderVariables.cginc",
            "UnityInstancing.cginc",
            "UnityGBuffer.cginc",
            "UnityGlobalIllumination.cginc",
            "UnityStandardConfig.cginc",
            "UnityStandardUtils.cginc",
            "UnityStandardCore.cginc",
            "AutoLight.cginc",
            "Lighting.cginc",
            "Core.cginc",
            "Core.hlsl",
            "Common.hlsl"
        };

        // The two pipeline include operands of the 10.0 source. Thry
        // 2.74.4 lists both in its default Unity include set, so the lock
        // keeps them as include lines and never reads or inlines them.
        // The 10.0 source names them only under its URP branch
        // (P10-LK-002, 2026-12-18 Poiyomi 10.0 lock review,
        // docs/decisions.md "Attestation"). The operand compares in full
        // and without case folding, as the vendor set does.
        private static readonly string[] TenZeroPipelineIncludes =
        {
            "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl",
            "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
        };

        // The lock eras that may align a source of each generation. The
        // 10.0 review measured the lock of Thry 2.74.4, which is the
        // Thry2743 era. No historical era was reviewed for 10.0, so none
        // aligns a 10.0 source (P10-LK-001).
        private static readonly PoiyomiLockEra[] NineThreeEras =
        {
            PoiyomiLockEra.Bundled9364,
            PoiyomiLockEra.Thry274To2742,
            PoiyomiLockEra.Thry2743
        };

        private static readonly PoiyomiLockEra[] TenZeroEras =
        {
            PoiyomiLockEra.Thry2743
        };

        // The installed optimizer never removes a guard whose keyword
        // sits in this exception set (LA2). The set mirrors the installed
        // exception table and must not grow by name likeness.
        private static readonly HashSet<string> InstalledGuardExceptions =
            new HashSet<string>(StringComparer.Ordinal)
        {
            "UNITY_SINGLE_PASS_STEREO",
            "FORWARD_BASE_PASS",
            "FORWARD_ADD_PASS",
            "POINT",
            "SPOT"
        };

        private static readonly string[] CullEnumTexts = { "Off", "Front", "Back" };

        private static readonly (string Text, int Value)[] ColorMaskLetters =
        {
            ("R", 1),
            ("G", 2),
            ("B", 4),
            ("A", 8)
        };

        /// <summary>
        /// Lists the property names whose Properties line carries the
        /// Gamma attribute before the name. The installed editor also
        /// exposes a Gamma member on ShaderPropertyFlags, but flag
        /// existence alone does not prove complete metadata behavior.
        /// The original text scan stays the required source at align
        /// time (LA3). A malformed original lexical state throws the
        /// fixed invariant exception.
        /// </summary>
        internal static IReadOnlyCollection<string> GammaPropertyNames(string originalText)
        {
            if (originalText == null)
            {
                throw new ArgumentNullException(nameof(originalText));
            }

            var scan = ScanProperties(SplitLines(originalText));
            if (!scan.Valid)
            {
                throw new InvalidOperationException(MalformedPropertiesDetail);
            }

            var names = new List<string>();
            foreach (var declaration in scan.Declarations)
            {
                if (declaration.Gamma && !names.Contains(declaration.Name))
                {
                    names.Add(declaration.Name);
                }
            }

            return names;
        }

        /// <summary>
        /// Runs every era of A2.2 that may have locked a source of the
        /// given generation. The result succeeds only when at least one
        /// era aligns and every aligning era gives the same facts. When
        /// no era aligns, the refusal of the first canonical era comes
        /// back. The caller names the generation of the matched original
        /// row, so no 9.3 rule reaches a 10.0 source by inheritance.
        /// </summary>
        internal static LockedSourceAlignmentResult Align(
            string originalText,
            string generatedText,
            IReadOnlyList<LockedSourceProperty> properties,
            PoiyomiShaderGeneration generation)
        {
            var eras = generation == PoiyomiShaderGeneration.V100
                ? TenZeroEras
                : NineThreeEras;
            LockedSourceAlignmentResult? firstFailure = null;
            AlignedLockedSource first = null;
            foreach (var era in eras)
            {
                var result = AlignForEra(
                    originalText, generatedText, properties, era, generation);
                if (!result.Succeeded)
                {
                    if (firstFailure == null)
                    {
                        firstFailure = result;
                    }

                    continue;
                }

                if (first == null)
                {
                    first = result.Source;
                    continue;
                }

                if (!FactsEqual(first, result.Source))
                {
                    return new LockedSourceAlignmentResult(false, null, EraDisagreementDetail, 0);
                }
            }

            if (first == null)
            {
                return firstFailure.Value;
            }

            return new LockedSourceAlignmentResult(true, first, null, 0);
        }

        /// <summary>
        /// Aligns one pair under one vendor era (A2.2) for one source
        /// generation. A refusal exits through one fixed detail sentence
        /// and the 1-based original line that caused it. An era that
        /// never locked a source of the generation refuses at once.
        /// </summary>
        internal static LockedSourceAlignmentResult AlignForEra(
            string originalText,
            string generatedText,
            IReadOnlyList<LockedSourceProperty> properties,
            PoiyomiLockEra era,
            PoiyomiShaderGeneration generation)
        {
            if (originalText == null)
            {
                throw new ArgumentNullException(nameof(originalText));
            }

            if (generatedText == null)
            {
                throw new ArgumentNullException(nameof(generatedText));
            }

            if (properties == null)
            {
                throw new ArgumentNullException(nameof(properties));
            }

            if (Array.IndexOf(
                    generation == PoiyomiShaderGeneration.V100
                        ? TenZeroEras
                        : NineThreeEras,
                    era) < 0)
            {
                return new LockedSourceAlignmentResult(
                    false, null, GenerationEraDetail, 0);
            }

            try
            {
                var source = AlignEraOrRefuse(
                    originalText, generatedText, properties, era, generation);
                return new LockedSourceAlignmentResult(true, source, null, 0);
            }
            catch (RefusalException refusal)
            {
                return new LockedSourceAlignmentResult(false, null, refusal.Detail, refusal.OriginalLine);
            }
        }

        private static AlignedLockedSource AlignEraOrRefuse(
            string originalText,
            string generatedText,
            IReadOnlyList<LockedSourceProperty> properties,
            PoiyomiLockEra era,
            PoiyomiShaderGeneration generation)
        {
            var originalLines = SplitLines(originalText);
            var generatedLines = SplitLines(generatedText);
            // The shared scan runs before the structural prechecks: a
            // malformed input refuses with the malformed sentence, not
            // with a structural sentence (LA3).
            var originalScan = ScanProperties(originalLines);
            if (!originalScan.Valid)
            {
                throw new RefusalException(
                    MalformedPropertiesDetail,
                    RefusalLine(originalScan));
            }

            var generatedScan = ScanProperties(generatedLines);
            if (!generatedScan.Valid)
            {
                // A generated-side failure maps to the related original
                // Properties opening line, never to a generated position
                // (LA3).
                throw new RefusalException(
                    MalformedPropertiesDetail,
                    RefusalLine(originalScan));
            }

            var state = new WalkState(
                originalText,
                originalLines,
                generatedLines,
                properties,
                era,
                generation,
                new HashSet<int>(originalScan.WindowIndices),
                new HashSet<int>(generatedScan.WindowIndices));
            RunPreChecks(state);
            state.Suffix = FindSuffix(state);
            WalkLines(state);
            FinishWalk(state);
            return BuildSource(state);
        }

        /// <summary>
        /// The refusal line of one scan result: the Properties opening
        /// line where available, else the line of the failing open
        /// state.
        /// </summary>
        private static int RefusalLine(PropertiesScan scan)
        {
            return scan.OpeningLine > 0 ? scan.OpeningLine : scan.FailureLine;
        }

        private static List<LineRef> SplitLines(string text)
        {
            var lines = new List<LineRef>();
            var raw = text.Split(new[] { '\r', '\n' });
            for (var i = 0; i < raw.Length; i++)
            {
                // A3.2 drops empty entries and whitespace-only lines on
                // both sides. Trailing whitespace inside a line counts.
                if (string.IsNullOrWhiteSpace(raw[i]))
                {
                    continue;
                }

                lines.Add(new LineRef(raw[i], i + 1));
            }

            return lines;
        }

        private static void RunPreChecks(WalkState state)
        {
            // Constructs outside the closed list refuse (A3.8).
            var sawPass = false;
            for (var i = 0; i < state.OriginalLines.Count; i++)
            {
                var line = state.OriginalLines[i];
                var trimmed = line.Text.Trim();
                if (FirstToken(trimmed) == "Pass")
                {
                    sawPass = true;
                }

                if (trimmed.StartsWith("#include", StringComparison.Ordinal)
                    && !IsUnityInclude(trimmed, state.Generation))
                {
                    throw new RefusalException(IncludeDetail, line.Number);
                }

                if (trimmed.Contains("GrabPass")
                    || trimmed.StartsWith("#pragma geometry", StringComparison.Ordinal)
                    || trimmed.StartsWith("#pragma hull", StringComparison.Ordinal)
                    || trimmed.StartsWith("#pragma domain", StringComparison.Ordinal)
                    || trimmed.Contains("[maxtessfactor("))
                {
                    throw new RefusalException(OutsideSetDetail, line.Number);
                }
            }

            for (var i = 0; i < state.GeneratedLines.Count; i++)
            {
                if (state.GeneratedLines[i].Text.Contains("[Inlined]"))
                {
                    throw new RefusalException(InlinedMarkerDetail, 0);
                }
            }

            if (!sawPass)
            {
                throw new RefusalException(MissingPassDetail, 0);
            }
        }

        private static bool IsUnityInclude(
            string trimmedLine, PoiyomiShaderGeneration generation)
        {
            var name = IncludeOperand(trimmedLine);
            if (name == null)
            {
                return false;
            }

            foreach (var allowed in UnityIncludes)
            {
                if (string.Equals(name, allowed, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return generation == PoiyomiShaderGeneration.V100
                && Array.IndexOf(TenZeroPipelineIncludes, name) >= 0;
        }

        /// <summary>
        /// The quoted operand of one include line, or null when the line
        /// holds no closed quote pair.
        /// </summary>
        private static string IncludeOperand(string trimmedLine)
        {
            var open = trimmedLine.IndexOf('"');
            if (open < 0)
            {
                return null;
            }

            var close = trimmedLine.IndexOf('"', open + 1);
            return close < 0
                ? null
                : trimmedLine.Substring(open + 1, close - open - 1);
        }

        // --- A4.2: the suffix search ---------------------------------

        private static string FindSuffix(WalkState state)
        {
            var artifacts = CollectArtifacts(state);
            if (artifacts.Count == 0)
            {
                return null;
            }

            var intersection = SuffixCandidates(state, artifacts[0]);
            for (var i = 1; i < artifacts.Count && intersection.Count > 0; i++)
            {
                intersection.IntersectWith(SuffixCandidates(state, artifacts[i]));
            }

            if (intersection.Count != 1)
            {
                throw new RefusalException(SuffixAmbiguousDetail, 0);
            }

            string only = null;
            foreach (var value in intersection)
            {
                only = value;
            }

            return only;
        }

        private static List<string> CollectArtifacts(WalkState state)
        {
            var found = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);

            void Add(string candidate)
            {
                if (candidate.Length == 0
                    || state.Declared.ContainsKey(candidate)
                    || state.DerivedOf.ContainsKey(candidate))
                {
                    return;
                }

                // A name the original already holds as a whole token is no
                // rename artifact. A substring check would wrongly drop a
                // suffix form that only rides inside a longer name. A run
                // that starts with a digit is a baked literal print. It can
                // never carry a rename, because every renamed form starts
                // with a letter or an underscore (Y5 of the bundled locked
                // original admission design).
                if (ContainsToken(state.OriginalText, candidate) || char.IsDigit(candidate[0]))
                {
                    return;
                }

                if (seen.Add(candidate))
                {
                    found.Add(candidate);
                }
            }

            var propertiesLines = state.GeneratedPropertiesLineSet;
            var inProgram = false;
            for (var i = 0; i < state.GeneratedLines.Count; i++)
            {
                var text = state.GeneratedLines[i].Text;
                var trimmed = text.Trim();
                if (trimmed == "CGPROGRAM" || trimmed == "CGINCLUDE")
                {
                    inProgram = true;
                    continue;
                }

                if (trimmed == "ENDCG")
                {
                    inProgram = false;
                    continue;
                }

                if (inProgram)
                {
                    // The vendor inserts define lines, so they hold no
                    // rename artifacts (fact 8).
                    if (trimmed.StartsWith("#define ", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var tokens = new List<string>();
                    CollectIdentifiers(text, tokens);
                    foreach (var token in tokens)
                    {
                        Add(token);
                    }

                    continue;
                }

                if (propertiesLines.Contains(i))
                {
                    if (TryPropertiesName(text, out var name, out _))
                    {
                        Add(name);
                    }

                    continue;
                }

                foreach (var name in BracketNamesOf(text))
                {
                    Add(name);
                }
            }

            return found;
        }

        private static HashSet<string> SuffixCandidates(WalkState state, string artifact)
        {
            // A4.2 splits every artifact at a declared original name. Y6
            // of the bundled locked original admission design narrows the
            // split set. One artifact yields candidates only from the
            // earliest position where a declared original name ends and
            // an underscore follows. At that position the longest
            // qualifying name decides the split point, so nested names
            // give one split. Later positions give nothing. The
            // underscore kills a prefix extension such as a declared name
            // inside a longer token. A wrong suffix fails at the walk and
            // never gives a false positive.
            for (var start = 0; start < artifact.Length; start++)
            {
                string longest = null;
                foreach (var name in state.Declared.Keys)
                {
                    if (artifact.IndexOf(name, start, StringComparison.Ordinal) != start)
                    {
                        continue;
                    }

                    var end = start + name.Length;
                    if (end >= artifact.Length || artifact[end] != '_')
                    {
                        continue;
                    }

                    if (longest == null || name.Length > longest.Length)
                    {
                        longest = name;
                    }
                }

                if (longest != null)
                {
                    var set = new HashSet<string>(StringComparer.Ordinal);
                    AddTailStripped(set, artifact.Substring(start + longest.Length));
                    return set;
                }
            }

            return new HashSet<string>(StringComparer.Ordinal);
        }

        private static void AddTailStripped(HashSet<string> set, string rest)
        {
            // A4.2 splits a declared original name, the underscore
            // separator, and a remainder. A tail without the separator is
            // no form the vendor rename can produce.
            if (rest.Length == 0 || rest[0] != '_')
            {
                return;
            }

            set.Add(rest);
            // Fact 7 renames P_ST and P_TexelSize behind the suffix, so a
            // known tail may ride behind one candidate.
            if (rest.EndsWith("_ST", StringComparison.Ordinal) && rest.Length > 3)
            {
                var stripped = rest.Substring(0, rest.Length - 3);
                if (stripped[0] == '_')
                {
                    set.Add(stripped);
                }
            }

            if (rest.EndsWith("_TexelSize", StringComparison.Ordinal) && rest.Length > 10)
            {
                var stripped = rest.Substring(0, rest.Length - 10);
                if (stripped[0] == '_')
                {
                    set.Add(stripped);
                }
            }
        }

        // --- A3.3: the forward walk ----------------------------------

        private static void WalkLines(WalkState state)
        {
            WalkRange(state, 0, state.OriginalLines.Count);
            state.FlushDefineRun();
        }

        /// <summary>
        /// Counts one surviving line against the active lookahead window
        /// and reports when the window runs out (A3.7). The counter is
        /// negative when no window is active, so the walk runs unbounded.
        /// </summary>
        private static bool LookaheadWindowRanOut(WalkState state)
        {
            if (state.LookaheadRemaining < 0)
            {
                return false;
            }

            state.LookaheadRemaining--;
            return state.LookaheadRemaining == 0;
        }

        /// <summary>
        /// Walks one original line range forward over the generated lines
        /// and returns the consumed generated position. Block starts hand
        /// over to the two hypothesis resolution (A3.7). When a lookahead
        /// window is active in the walk state, the walk stops after the
        /// window runs out of surviving lines.
        /// </summary>
        private static int WalkRange(WalkState state, int origStart, int origEnd)
        {
            var origIndex = origStart;
            while (origIndex < origEnd)
            {
                var line = state.OriginalLines[origIndex];
                var trimmed = line.Text.Trim();
                if (trimmed.StartsWith("/*", StringComparison.Ordinal))
                {
                    // A line that starts with the block comment opener
                    // drops the block up to the line that ends with the
                    // closer (fact 2).
                    origIndex++;
                    while (origIndex < origEnd
                        && !state.OriginalLines[origIndex].Text.TrimEnd().EndsWith("*/", StringComparison.Ordinal))
                    {
                        origIndex++;
                    }

                    origIndex++;
                    state.OriginalIndex = origIndex;
                    continue;
                }

                if (TryBlockStart(trimmed, out var blockKind, out var blockText))
                {
                    ResolveBlock(state, origIndex, blockKind, blockText);
                    origIndex = state.OriginalIndex;
                    continue;
                }

                if (trimmed.StartsWith("//", StringComparison.Ordinal))
                {
                    // A comment line leaves nothing (fact 2).
                    origIndex++;
                    state.OriginalIndex = origIndex;
                    continue;
                }

                if (trimmed.StartsWith("#pragma shader_feature", StringComparison.Ordinal))
                {
                    // Every shader feature pragma line is deleted (fact 12).
                    origIndex++;
                    state.OriginalIndex = origIndex;
                    continue;
                }

                if (trimmed == "CGPROGRAM" || trimmed == "CGINCLUDE")
                {
                    ExpectGeneratedLine(state, line);
                    state.InProgram = true;
                    state.SurvivingLines.Add(line.Text);
                    state.LastConsumedOriginalNumber = line.Number;
                    state.GenIndex++;
                    state.OriginalIndex = origIndex + 1;
                    origIndex++;
                    if (trimmed == "CGPROGRAM")
                    {
                        state.FlushDefineRun();
                        state.OpenDefineRun = new List<string>();
                        ConsumeDefineRun(state);
                    }

                    if (LookaheadWindowRanOut(state))
                    {
                        return state.GenIndex;
                    }

                    continue;
                }

                if (trimmed == "ENDCG")
                {
                    ExpectGeneratedLine(state, line);
                    state.InProgram = false;
                    state.FlushDefineRun();
                    state.SurvivingLines.Add(line.Text);
                    state.LastConsumedOriginalNumber = line.Number;
                    state.GenIndex++;
                    state.OriginalIndex = origIndex + 1;
                    origIndex++;
                    if (LookaheadWindowRanOut(state))
                    {
                        return state.GenIndex;
                    }

                    continue;
                }

                WalkOrdinaryLine(state, origIndex);
                origIndex = state.OriginalIndex;
                if (LookaheadWindowRanOut(state))
                {
                    return state.GenIndex;
                }
            }

            state.OriginalIndex = origIndex;
            return state.GenIndex;
        }

        /// <summary>
        /// Walks one line that is no block marker and no dropped line. The
        /// program, Properties, and ShaderLab rules decide the expected
        /// generated text. A program line that turns whitespace only after
        /// the branch marker deletion drops and counts as no surviving
        /// line (A3.3).
        /// </summary>
        private static void WalkOrdinaryLine(WalkState state, int origIndex)
        {
            var line = state.OriginalLines[origIndex];
            if (state.InProgram)
            {
                // The branch markers are substrings that the vendor
                // deletes on program lines (fact 13).
                var edited = line.Text
                    .Replace("UNITY_BRANCH", string.Empty)
                    .Replace("[branch]", string.Empty);
                if (edited.Trim().Length == 0)
                {
                    state.OriginalIndex = origIndex + 1;
                    return;
                }

                if (state.Era == PoiyomiLockEra.Thry2743)
                {
                    // LA4 amends the edit order of A3.3 for the
                    // installed era: the vendor tokenizes and bakes
                    // before it deletes the markers, so the matcher
                    // takes the renamed line before the deletion. The
                    // historical eras keep the deleted order.
                    MatchInstalledProgramLine(
                        state,
                        RenameLineWithNames(state, line.Text, null),
                        line.Number);
                }
                else
                {
                    MatchProgramLine(state, edited, line.Number);
                }
            }
            else if (state.PropertiesLineSet.Contains(origIndex))
            {
                MatchPropertiesLine(state, line);
            }
            else
            {
                MatchShaderLabLine(state, line);
            }

            state.SurvivingLines.Add(line.Text);
            state.LastConsumedOriginalNumber = line.Number;
            state.GenIndex++;
            state.OriginalIndex = origIndex + 1;
        }

        /// <summary>
        /// Detects a block start line. An ifex marker is the comment form
        /// of fact 2. An ifdef or ifndef directive without an ampersand or
        /// a pipe is a block of fact 11. A directive with a join operator
        /// is no block and walks as a plain line (A3.7).
        /// </summary>
        private static bool TryBlockStart(string trimmed, out LockedBlockKind kind, out string conditionOrKeyword)
        {
            kind = LockedBlockKind.Ifex;
            conditionOrKeyword = null;
            if (IsIfexStart(trimmed))
            {
                kind = LockedBlockKind.Ifex;
                conditionOrKeyword = trimmed.Substring(6).TrimStart();
                return true;
            }

            var first = FirstToken(trimmed);
            if ((first == "#ifdef" || first == "#ifndef")
                && trimmed.IndexOf('&') < 0
                && trimmed.IndexOf('|') < 0)
            {
                kind = first == "#ifdef" ? LockedBlockKind.Ifdef : LockedBlockKind.Ifndef;
                conditionOrKeyword = trimmed.Substring(first.Length).Trim();
                return true;
            }

            return false;
        }

        private static bool IsIfexStart(string trimmed)
        {
            return trimmed.Length >= 6
                && trimmed.StartsWith("//ifex", StringComparison.Ordinal)
                && (trimmed.Length == 6 || trimmed[6] == ' ');
        }

        private static bool IsEndex(string trimmed)
        {
            return trimmed.Length >= 7
                && trimmed.StartsWith("//endex", StringComparison.Ordinal)
                && (trimmed.Length == 7 || trimmed[7] == ' ');
        }

        /// <summary>The line spans of one block in original line indices.</summary>
        private readonly struct BlockExtent
        {
            internal BlockExtent(int bodyStart, int bodyEnd, int elseIndex, int endIndex)
            {
                BodyStart = bodyStart;
                BodyEnd = bodyEnd;
                ElseIndex = elseIndex;
                EndIndex = endIndex;
            }

            internal int BodyStart { get; }

            /// <summary>Exclusive end of the body before an else line.</summary>
            internal int BodyEnd { get; }

            /// <summary>Index of the else line. Negative when none exists.</summary>
            internal int ElseIndex { get; }

            /// <summary>Index of the endif line of an ifdef block.</summary>
            internal int EndIndex { get; }
        }

        /// <summary>
        /// Tracks the in-comment state of one forward line scan. A line
        /// inside a block comment, the opener line, and the closer line
        /// are comment lines. The caller skips them before any directive
        /// match. This mirrors the block comment drop of the walk
        /// (fact 2) and carries the Y4 decision of the bundled locked
        /// original admission design.
        /// </summary>
        private struct BlockCommentTracker
        {
            private bool _inComment;

            internal bool ConsumedByComment(string trimmed)
            {
                if (_inComment)
                {
                    if (trimmed.EndsWith("*/", StringComparison.Ordinal))
                    {
                        _inComment = false;
                    }

                    return true;
                }

                if (trimmed.StartsWith("/*", StringComparison.Ordinal))
                {
                    if (!trimmed.EndsWith("*/", StringComparison.Ordinal))
                    {
                        _inComment = true;
                    }

                    return true;
                }

                return false;
            }
        }

        /// <summary>
        /// Finds the extent of one block. Nested directives deepen the
        /// count. An elif line is never special, so it stays part of the
        /// body before an else (fact 11). A block comment span drops
        /// first (Y4), so a commented directive shaped line never
        /// deepens the count.
        /// </summary>
        private static BlockExtent FindBlockExtent(WalkState state, int startIndex, LockedBlockKind kind)
        {
            // One tracker serves both branches. The ifex branch always
            // returns or throws, so the in-comment state never carries
            // over (Y4).
            var tracker = new BlockCommentTracker();
            if (kind == LockedBlockKind.Ifex)
            {
                var depth = 1;
                for (var i = startIndex + 1; i < state.OriginalLines.Count; i++)
                {
                    var trimmed = state.OriginalLines[i].Text.Trim();
                    if (tracker.ConsumedByComment(trimmed))
                    {
                        continue;
                    }

                    if (IsIfexStart(trimmed))
                    {
                        depth++;
                        continue;
                    }

                    if (IsEndex(trimmed))
                    {
                        depth--;
                        if (depth == 0)
                        {
                            return new BlockExtent(startIndex + 1, i, -1, i);
                        }
                    }
                }

                throw new RefusalException(BlockUnclosedDetail, state.OriginalLines[startIndex].Number, true);
            }

            var ifDepth = 1;
            var elseIndex = -1;
            for (var i = startIndex + 1; i < state.OriginalLines.Count; i++)
            {
                var trimmed = state.OriginalLines[i].Text.Trim();
                if (tracker.ConsumedByComment(trimmed))
                {
                    continue;
                }

                var first = FirstToken(trimmed);
                if (first == "#ifdef" || first == "#ifndef" || first == "#if")
                {
                    ifDepth++;
                    continue;
                }

                if (first == "#endif")
                {
                    ifDepth--;
                    if (ifDepth == 0)
                    {
                        return new BlockExtent(startIndex + 1, elseIndex < 0 ? i : elseIndex, elseIndex, i);
                    }

                    continue;
                }

                if (first == "#else" && ifDepth == 1 && elseIndex < 0)
                {
                    elseIndex = i;
                }
            }

            throw new RefusalException(BlockUnclosedDetail, state.OriginalLines[startIndex].Number, true);
        }

        /// <summary>
        /// One candidate of the block resolution with its walk position
        /// inside the lookahead growth (A3.7).
        /// </summary>
        private sealed class BlockCandidate
        {
            internal BlockCandidate(WalkState state)
            {
                State = state;
            }

            internal WalkState State { get; }

            internal bool Dead { get; set; }

            internal bool AtEnd { get; set; }
        }

        /// <summary>
        /// Builds the conservative ordinal map of potential shader
        /// feature harvests (LA2). Every original line is scanned in
        /// order, including lines inside comments and excluded blocks.
        /// The scan deliberately overestimates the harvest. The vendor
        /// pragma prefix is recognized first, the local prefix is
        /// removed before the non local one, and the remaining text is
        /// split on the space character with each token trimmed. The
        /// earliest line index per nonempty token is the only stored
        /// fact. The map is immutable after the build, so every trial
        /// clone shares it without a copy.
        /// </summary>
        private static Dictionary<string, int> BuildPotentialPragmaIndex(IReadOnlyList<LineRef> lines)
        {
            var index = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var i = 0; i < lines.Count; i++)
            {
                var trimmed = lines[i].Text.TrimStart();
                if (!trimmed.StartsWith("#pragma shader_feature", StringComparison.Ordinal))
                {
                    continue;
                }

                // The vendor replaces every prefix occurrence in the
                // line, the local one first, so a keyword glued to a
                // second prefix still emerges (LA2).
                var rest = trimmed
                    .Replace("#pragma shader_feature_local", string.Empty)
                    .Replace("#pragma shader_feature", string.Empty);
                rest = rest.TrimStart();
                foreach (var token in rest.Split(' '))
                {
                    var keyword = token.Trim();
                    if (keyword.Length == 0)
                    {
                        continue;
                    }

                    if (!index.ContainsKey(keyword))
                    {
                        index[keyword] = i;
                    }
                }
            }

            return index;
        }

        /// <summary>
        /// Proves include closure for the whole input (LA2). Every vendor
        /// recognized include line counts, including unreachable lines.
        /// The literal quoted operand is compared without case folding,
        /// and the proved non inlining set is exactly UnityCG.cginc and
        /// AutoLight.cginc. A 10.0 source adds its two pipeline includes,
        /// which the vendor default set keeps as include lines, so they
        /// harvest no pragma (P10-LK-002). An input without includes
        /// satisfies closure. Any other operand or a malformed include
        /// disables the guard retention proof for the whole input.
        /// </summary>
        private static bool HasProvedNonInliningIncludes(
            IReadOnlyList<LineRef> lines, PoiyomiShaderGeneration generation)
        {
            for (var i = 0; i < lines.Count; i++)
            {
                var trimmed = lines[i].Text.Trim();
                if (!trimmed.StartsWith("#include", StringComparison.Ordinal))
                {
                    continue;
                }

                var operand = IncludeOperand(trimmed);
                if (operand == null)
                {
                    return false;
                }

                if (operand != "UnityCG.cginc" && operand != "AutoLight.cginc"
                    && !(generation == PoiyomiShaderGeneration.V100
                        && Array.IndexOf(TenZeroPipelineIncludes, operand) >= 0))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Decides the guard retention proof for one recognized simple
        /// guard (LA2). Only the installed era carries the proof, and an
        /// unproved include disables it for the whole input even for an
        /// exempt keyword. An exempt keyword retains its frame.
        /// Otherwise the frame is retained when the prefix map holds no
        /// harvest of the keyword at an index strictly before the guard.
        /// </summary>
        private static bool MustRetainGuard(WalkState state, int originalIndex, string vendorKeyword)
        {
            if (state.Era != PoiyomiLockEra.Thry2743 || !state.GuardRetentionProved)
            {
                return false;
            }

            if (InstalledGuardExceptions.Contains(vendorKeyword))
            {
                return true;
            }

            return !state.PotentialPragmaIndex.TryGetValue(vendorKeyword, out var earliest)
                || earliest >= originalIndex;
        }

        /// <summary>
        /// Extracts the vendor keyword of a recognized simple guard. The
        /// text after the directive is trimmed, then the first space
        /// delimited token is taken. A tab joined comment stays part of
        /// the token text. An empty remainder yields null, so a bare
        /// directive keeps the ordinary treatment (LA2).
        /// </summary>
        private static string VendorGuardKeyword(string trimmedDirective, LockedBlockKind kind)
        {
            var rest = trimmedDirective.Substring(kind == LockedBlockKind.Ifdef ? 6 : 7).Trim();
            if (rest.Length == 0)
            {
                return null;
            }

            var space = rest.IndexOf(' ');
            return space < 0 ? rest : rest.Substring(0, space);
        }

        /// <summary>
        /// Walks one kept frame hypothesis from its start line to its end
        /// delimiter (A3.7). The speculative kept trial and the forced
        /// retained walk of LA2 share this traversal, so both use the
        /// same nesting rules. The growth boundary of the trial bounds
        /// every nested lookahead at this block. Proved retention owns
        /// the whole frame, so its body lookahead stops at the body end
        /// and only the else body judges to the frame end. The
        /// speculative traversal keeps the frame end as one boundary,
        /// which is its observed legacy contract.
        /// </summary>
        private static void WalkKeptFrame(
            WalkState trial,
            LockedBlockKind kind,
            BlockExtent extent,
            int startIndex,
            bool provedRetention)
        {
            trial.GrowthBoundary = provedRetention ? extent.BodyEnd : extent.EndIndex;
            if (kind != LockedBlockKind.Ifex)
            {
                WalkOrdinaryLine(trial, startIndex);
            }

            if (extent.BodyEnd > extent.BodyStart)
            {
                WalkRange(trial, extent.BodyStart, extent.BodyEnd);
            }

            if (kind != LockedBlockKind.Ifex)
            {
                // LA11 of docs/superpowers/specs/2026-10-28-locked-source-transform-conformance-design.md
                // makes the installed era own a frame delimiter by
                // stream order when a wrapper that opened inside the
                // frame is still open at that delimiter. Such a wrapper
                // can end after the else or close line, and its walk
                // then consumes that line. A second walk of the same
                // line would compare it with a later generated line.
                // The cursor never moves backward. A close that the
                // cursor passed without a generated line comparison
                // leaves the frame without a close, so the trial
                // refuses. A cursor that passed a delimiter through a
                // tie lookahead, with no crossing wrapper, keeps the
                // saved steps, because no approved rule widens that case.
                var installed = trial.Era == PoiyomiLockEra.Thry2743;
                if (extent.ElseIndex >= 0)
                {
                    if (provedRetention)
                    {
                        trial.GrowthBoundary = extent.EndIndex;
                    }

                    if (installed
                        && trial.OriginalIndex > extent.ElseIndex
                        && WrapperCrossesDelimiter(trial, startIndex, extent.ElseIndex))
                    {
                        if (trial.OriginalIndex < extent.EndIndex)
                        {
                            WalkRange(trial, trial.OriginalIndex, extent.EndIndex);
                        }
                    }
                    else
                    {
                        WalkOrdinaryLine(trial, extent.ElseIndex);
                        if (extent.EndIndex > extent.ElseIndex + 1)
                        {
                            WalkRange(trial, extent.ElseIndex + 1, extent.EndIndex);
                        }
                    }
                }

                if (installed
                    && trial.OriginalIndex > extent.EndIndex
                    && WrapperCrossesDelimiter(trial, startIndex, extent.EndIndex))
                {
                    if (trial.LastConsumedOriginalNumber < trial.OriginalLines[extent.EndIndex].Number)
                    {
                        throw new RefusalException(BlockAlignmentDetail, trial.OriginalLines[startIndex].Number);
                    }
                }
                else
                {
                    WalkOrdinaryLine(trial, extent.EndIndex);
                }
            }

            if (trial.OriginalIndex < extent.EndIndex + 1)
            {
                trial.OriginalIndex = extent.EndIndex + 1;
            }
        }

        /// <summary>
        /// Tells whether a wrapper that opened after the frame start is
        /// still open at the delimiter line (LA11). The scan counts
        /// wrapper markers alone, skips block comment spans like the
        /// extent finder, and runs only when the cursor already passed
        /// the delimiter.
        /// </summary>
        private static bool WrapperCrossesDelimiter(WalkState state, int frameStartIndex, int delimiterIndex)
        {
            var tracker = new BlockCommentTracker();
            var depth = 0;
            for (var i = frameStartIndex + 1; i < delimiterIndex; i++)
            {
                var trimmed = state.OriginalLines[i].Text.Trim();
                if (tracker.ConsumedByComment(trimmed))
                {
                    continue;
                }

                if (IsIfexStart(trimmed))
                {
                    depth++;
                }
                else if (IsEndex(trimmed) && depth > 0)
                {
                    depth--;
                }
            }

            return depth > 0;
        }

        /// <summary>
        /// Decides one block by two hypotheses (A3.7). The kept hypothesis
        /// walks the directive line, the body, and the endif line. The
        /// removed hypothesis skips the block and walks only the else body
        /// of an ifdef block. Each trial works on a clone, so the losing
        /// outcome commits nothing. When both align, a lookahead window of
        /// surviving lines decides. The window grows on a tie. A tie at
        /// the end of the file refuses.
        /// </summary>
        private static void ResolveBlock(WalkState state, int startIndex, LockedBlockKind kind, string conditionOrKeyword)
        {
            var startLine = state.OriginalLines[startIndex];
            var extent = FindBlockExtent(state, startIndex, kind);
            var enclosingLookahead = state.LookaheadRemaining;
            var inheritedBoundary = state.GrowthBoundary;

            // LA2 of docs/superpowers/specs/2026-10-28-locked-source-transform-conformance-design.md
            // proves a recognized simple guard of the installed era non
            // removable from the conservative prefix map or the installed
            // exception set. The forced walk then keeps the frame with no
            // removed trial and no tie lookahead, and a failure propagates
            // without a retry as removed. Both historical eras keep their
            // speculative resolver, and the installed era records carry
            // the extracted vendor keyword.
            string vendorKeyword = null;
            if (state.Era == PoiyomiLockEra.Thry2743
                && (kind == LockedBlockKind.Ifdef || kind == LockedBlockKind.Ifndef))
            {
                vendorKeyword = VendorGuardKeyword(startLine.Text.Trim(), kind);
            }

            var recordKeyword = vendorKeyword ?? conditionOrKeyword;

            // A trial must walk its whole body. The enclosing window count
            // returns after the adoption. The trials bound every nested
            // lookahead at this block, because the survival of the lines
            // past the block is the enclosing decision, not this one.
            state.LookaheadRemaining = -1;

            if (vendorKeyword != null && MustRetainGuard(state, startIndex, vendorKeyword))
            {
                // Proved retention has no rival trial, so the owned state
                // walks directly. The record position is captured before
                // the walk, because resolved nested blocks append their
                // records behind it. A failure propagates with the parent
                // window and boundary restored and never retries the
                // frame as removed.
                var retainedRecordStart = state.Blocks.Count;
                try
                {
                    WalkKeptFrame(state, kind, extent, startIndex, provedRetention: true);
                }
                finally
                {
                    state.LookaheadRemaining = enclosingLookahead;
                    state.GrowthBoundary = inheritedBoundary;
                }

                state.Blocks.Insert(
                    retainedRecordStart,
                    new LockedBlockRecord(kind, LockedBlockOutcome.Kept, recordKeyword, false, startLine.Number));

                return;
            }

            WalkState keptResult = null;
            try
            {
                var kept = state.Clone();
                WalkKeptFrame(kept, kind, extent, startIndex, provedRetention: false);
                keptResult = kept;
            }
            catch (RefusalException refusal)
            {
                // An undecided nested block kills no hypothesis. The
                // alignment refuses as a whole (A3.7).
                if (refusal.Undecided)
                {
                    throw;
                }
            }

            WalkState removedResult = null;
            try
            {
                var removed = state.Clone();
                removed.GrowthBoundary = extent.EndIndex;
                RecordSkippedBlocks(removed, extent.BodyStart, extent.ElseIndex < 0 ? extent.EndIndex : extent.ElseIndex);
                if (kind != LockedBlockKind.Ifex
                    && extent.ElseIndex >= 0
                    && extent.EndIndex > extent.ElseIndex + 1)
                {
                    WalkRange(removed, extent.ElseIndex + 1, extent.EndIndex);
                }

                removedResult = removed;
                removedResult.OriginalIndex = extent.EndIndex + 1;
            }
            catch (RefusalException refusal)
            {
                if (refusal.Undecided)
                {
                    throw;
                }
            }

            var candidates = new List<BlockCandidate>();
            if (keptResult != null)
            {
                candidates.Add(new BlockCandidate(keptResult));
            }

            if (removedResult != null)
            {
                candidates.Add(new BlockCandidate(removedResult));
            }

            if (candidates.Count == 0)
            {
                state.LookaheadRemaining = enclosingLookahead;
                throw new RefusalException(BlockAlignmentDetail, startLine.Number);
            }

            // Both outcomes consume nothing when the body holds no
            // surviving line. The block is then unobservable (A3.7).
            var bodySurviving = BodyHasSurvivingLine(state, extent.BodyStart, extent.BodyEnd);
            var winner = candidates[0].State;
            var decidedByLookahead = false;
            var zeroAndZero = false;
            var tie = candidates.Count == 2 && bodySurviving;
            // Y3 of the bundled locked original admission design. Both
            // trials consumed zero generated lines across the block, so
            // the generated text is identical under both outcomes. Only
            // an //ifex wrapper can hold this shape, because a kept ifdef
            // or ifndef trial always consumes its directive line. The
            // check sits before the lookahead, so no candidate walks
            // past the wrapper and no later tie throws through it (Y2
            // case e note).
            var bothZero = tie
                && keptResult.GenIndex == state.GenIndex
                && removedResult.GenIndex == state.GenIndex;
            if (bothZero)
            {
                // The text cannot pick an outcome, so Y3 adopts the
                // removed trial. The adopted trial already holds the
                // NotEvaluated records of the nested blocks.
                zeroAndZero = true;
                winner = removedResult;
            }
            else if (tie)
            {
                decidedByLookahead = true;
                while (true)
                {
                    foreach (var candidate in candidates)
                    {
                        if (candidate.Dead || candidate.AtEnd)
                        {
                            continue;
                        }

                        // The lookahead judges the lines after this block.
                        // Their survival follows from the enclosing block,
                        // so the walk stops at the inherited boundary.
                        candidate.State.GrowthBoundary = inheritedBoundary;
                        candidate.State.LookaheadRemaining = LookaheadWindow;
                        try
                        {
                            var growthEnd = candidate.State.GrowthBoundary < 0
                                ? candidate.State.OriginalLines.Count
                                : candidate.State.GrowthBoundary;
                            WalkRange(candidate.State, candidate.State.OriginalIndex, growthEnd);
                        }
                        catch (RefusalException refusal)
                        {
                            if (refusal.Undecided)
                            {
                                state.LookaheadRemaining = enclosingLookahead;
                                throw;
                            }

                            candidate.Dead = true;
                            continue;
                        }

                        if (candidate.State.LookaheadRemaining > 0)
                        {
                            // The walk ended before the window ran out, so
                            // the candidate reached the end of the walk
                            // range.
                            candidate.AtEnd = true;
                        }
                    }

                    candidates.RemoveAll(candidate => candidate.Dead);
                    if (candidates.Count == 0)
                    {
                        state.LookaheadRemaining = enclosingLookahead;
                        throw new RefusalException(BlockAlignmentDetail, startLine.Number);
                    }

                    if (candidates.Count == 1)
                    {
                        winner = candidates[0].State;
                        break;
                    }

                    var allAtEnd = true;
                    foreach (var candidate in candidates)
                    {
                        if (!candidate.AtEnd)
                        {
                            allAtEnd = false;
                            break;
                        }
                    }

                    if (allAtEnd)
                    {
                        // Y2 of the bundled locked original admission
                        // design classifies the tie at this point, where
                        // both candidates stayed alive to the boundary
                        // and the code refused as undecided before that
                        // design as of 2026-10-25. The consumed count of
                        // a trial is its generated index delta from the
                        // block start to the growth boundary. A
                        // both-nonzero tie keeps the refusal (Y4). A
                        // both-zero tie never reaches this point,
                        // because Y3 adopts it before the lookahead
                        // runs. Exactly one trial at zero runs the
                        // catch-up probe (Y2).
                        var keptConsumed = keptResult.GenIndex - state.GenIndex;
                        var removedConsumed = removedResult.GenIndex - state.GenIndex;
                        if ((keptConsumed == 0) != (removedConsumed == 0))
                        {
                            var zeroState = keptConsumed == 0 ? keptResult : removedResult;
                            var rivalState = keptConsumed == 0 ? removedResult : keptResult;
                            if (ProbeCatchUp(zeroState, rivalState.GenIndex)
                                == CatchUpProbeOutcome.Died)
                            {
                                // The zero trial died on a line it cannot
                                // match, so the generated text forces the
                                // rival outcome (Y2).
                                winner = rivalState;
                                break;
                            }
                        }

                        state.LookaheadRemaining = enclosingLookahead;
                        throw new RefusalException(BlockTieDetail, startLine.Number, true);
                    }
                }
            }

            LockedBlockOutcome outcome;
            if (candidates.Count == 2 && !bodySurviving)
            {
                outcome = LockedBlockOutcome.Unobservable;
            }
            else if (zeroAndZero)
            {
                // Y3 adopts the removed trial, so the record reads
                // Removed and carries the marker.
                outcome = LockedBlockOutcome.Removed;
            }
            else if (!decidedByLookahead)
            {
                outcome = keptResult != null ? LockedBlockOutcome.Kept : LockedBlockOutcome.Removed;
            }
            else
            {
                outcome = ReferenceEquals(winner, keptResult) ? LockedBlockOutcome.Kept : LockedBlockOutcome.Removed;
            }

            // The record holds the outcome with its condition or keyword
            // text and the 1 based original line of the block start. It
            // lands at the position of the block start, so the nested
            // records of the adopted winner follow it (A3.7, A4.4).
            var recordStart = state.Blocks.Count;
            winner.Blocks.Insert(recordStart, new LockedBlockRecord(kind, outcome, recordKeyword, zeroAndZero, startLine.Number));
            state.AdoptFrom(winner);
            state.LookaheadRemaining = enclosingLookahead;
            state.GrowthBoundary = inheritedBoundary;
            if (state.OriginalIndex < extent.EndIndex + 1)
            {
                state.OriginalIndex = extent.EndIndex + 1;
            }
        }

        /// <summary>
        /// Walks the zero trial of a tie forward until it dies, catches up
        /// with the rival trial, or reaches the end of the original file
        /// (Y2). The zero trial must reproduce the generated lines that
        /// the rival trial already consumed. The probe bypasses the
        /// lookahead window counter and the growth boundary, because Y2
        /// decides past both. The end of the original file is the only
        /// cap, and it is an evidence bound, never a budget (Y10). A
        /// nested undecided refusal propagates as undecided (Y2).
        /// </summary>
        private static CatchUpProbeOutcome ProbeCatchUp(WalkState zeroState, int rivalGeneratedIndex)
        {
            zeroState.GrowthBoundary = -1;
            zeroState.LookaheadRemaining = -1;
            var cap = zeroState.OriginalLines.Count;
            while (zeroState.GenIndex < rivalGeneratedIndex
                && zeroState.OriginalIndex < cap)
            {
                try
                {
                    WalkRange(zeroState, zeroState.OriginalIndex, zeroState.OriginalIndex + 1);
                }
                catch (RefusalException refusal)
                {
                    if (refusal.Undecided)
                    {
                        throw;
                    }

                    return CatchUpProbeOutcome.Died;
                }

                if (zeroState.GenIndex >= rivalGeneratedIndex)
                {
                    return CatchUpProbeOutcome.CaughtUp;
                }
            }

            return zeroState.GenIndex >= rivalGeneratedIndex
                ? CatchUpProbeOutcome.CaughtUp
                : CatchUpProbeOutcome.ReachedFileEnd;
        }

        /// <summary>
        /// Records every nested block start inside a skipped removed body.
        /// A block inside a removed block is never evaluated (fact 9), so
        /// the record only marks it NotEvaluated (A3.7).
        /// </summary>
        private static void RecordSkippedBlocks(WalkState state, int bodyStart, int bodyEnd)
        {
            var tracker = new BlockCommentTracker();
            for (var i = bodyStart; i < bodyEnd; i++)
            {
                var trimmed = state.OriginalLines[i].Text.Trim();
                if (tracker.ConsumedByComment(trimmed))
                {
                    continue;
                }

                if (TryBlockStart(trimmed, out var kind, out var text))
                {
                    // A skipped nested block is not the wrapper record,
                    // so it never carries the marker (Y3).
                    state.Blocks.Add(new LockedBlockRecord(
                        kind, LockedBlockOutcome.NotEvaluated, text, false, state.OriginalLines[i].Number));
                }
            }
        }

        /// <summary>
        /// Reports whether the block body holds at least one line that
        /// survives the deletion rules (A3.7). The rules mirror the drop
        /// paths of the walk.
        /// </summary>
        private static bool BodyHasSurvivingLine(WalkState state, int bodyStart, int bodyEnd)
        {
            var tracker = new BlockCommentTracker();
            for (var i = bodyStart; i < bodyEnd; i++)
            {
                var text = state.OriginalLines[i].Text;
                var trimmed = text.Trim();
                if (tracker.ConsumedByComment(trimmed))
                {
                    continue;
                }

                if (trimmed.StartsWith("//", StringComparison.Ordinal))
                {
                    continue;
                }

                if (trimmed.StartsWith("#pragma shader_feature", StringComparison.Ordinal))
                {
                    continue;
                }

                if (state.InProgram)
                {
                    var edited = text
                        .Replace("UNITY_BRANCH", string.Empty)
                        .Replace("[branch]", string.Empty);
                    if (edited.Trim().Length == 0)
                    {
                        continue;
                    }
                }

                return true;
            }

            return false;
        }

        private static void ExpectGeneratedLine(WalkState state, LineRef line)
        {
            if (state.GenIndex >= state.GeneratedLines.Count
                || state.GeneratedLines[state.GenIndex].Text != line.Text)
            {
                throw new RefusalException(LineMismatchDetail, line.Number);
            }
        }

        private static void ConsumeDefineRun(WalkState state)
        {
            while (state.GenIndex < state.GeneratedLines.Count
                && TryParseDefineLine(state.GeneratedLines[state.GenIndex].Text, out var name))
            {
                state.OpenDefineRun.Add(name);
                state.GenIndex++;
            }
        }

        private static bool TryParseDefineLine(string text, out string name)
        {
            name = null;
            const string prefix = " #define ";
            if (!text.StartsWith(prefix, StringComparison.Ordinal) || !text.EndsWith(" ", StringComparison.Ordinal))
            {
                return false;
            }

            var body = text.Substring(prefix.Length, text.Length - prefix.Length - 1);
            if (body.Length == 0 || !IsIdentifier(body))
            {
                return false;
            }

            name = body;
            return true;
        }

        private static void MatchPropertiesLine(WalkState state, LineRef line)
        {
            if (state.GenIndex >= state.GeneratedLines.Count)
            {
                throw new RefusalException(LineMismatchDetail, line.Number);
            }

            var edited = ApplyLockButtonDefault(line.Text);
            var gen = state.GeneratedLines[state.GenIndex].Text;
            var hasName = TryPropertiesName(line.Text, out var name, out var nameStart);
            if (hasName && state.Declared.ContainsKey(name))
            {
                var decided = state.RenamedDecided.TryGetValue(name, out var value) ? (bool?)value : null;
                if (decided == false)
                {
                    if (gen != edited)
                    {
                        throw new RefusalException(LineMismatchDetail, line.Number);
                    }

                    return;
                }

                if (decided == true)
                {
                    if (gen == RenameLineWithNames(state, edited, null))
                    {
                        return;
                    }

                    // The duplicate set keeps the plain line and inserts
                    // the renamed copy after it (fact 7, A3.6).
                    if (state.Suffix != null
                        && gen == edited
                        && KeepsPlainAndRenamedCopy(state.Generation, line.Text, name, nameStart)
                        && RenamedCopyFollows(state, edited, name))
                    {
                        state.GenIndex++;
                        return;
                    }

                    throw new RefusalException(LineMismatchDetail, line.Number);
                }

                if (gen == edited)
                {
                    // The duplicate set keeps the plain line and inserts
                    // the renamed copy right after it. Only a one line
                    // definition with a one word type gets the copy.
                    // Range types and multi line definitions keep only the
                    // renamed line (fact 7, A3.6).
                    if (state.Suffix != null
                        && KeepsPlainAndRenamedCopy(state.Generation, line.Text, name, nameStart)
                        && RenamedCopyFollows(state, edited, name))
                    {
                        state.GenIndex++;
                        state.DecideRenamed(name);
                        return;
                    }

                    state.DecideNotRenamed(name);
                    return;
                }

                if (gen == RenameLineWithNames(state, edited, new[] { name }))
                {
                    state.DecideRenamed(name);
                    return;
                }
            }
            else if (gen == edited)
            {
                return;
            }

            throw new RefusalException(LineMismatchDetail, line.Number);
        }

        /// <summary>
        /// Reports whether the next generated line is the exact renamed
        /// copy of the plain line (A3.6).
        /// </summary>
        private static bool RenamedCopyFollows(WalkState state, string editedLine, string name)
        {
            var next = state.GenIndex + 1;
            if (next >= state.GeneratedLines.Count)
            {
                return false;
            }

            return state.GeneratedLines[next].Text == RenameLineWithNames(state, editedLine, new[] { name });
        }

        /// <summary>
        /// Reports whether the Properties definition is one line with a
        /// one word type. Only such a definition keeps the plain line and
        /// the renamed copy. A Range type and a multi line definition keep
        /// only the renamed line (fact 7, A3.6). A 10.0 source reads the
        /// vendor definition pattern itself, because its display texts
        /// hold commas and parens inside the quotes (P10-LK-005).
        /// </summary>
        private static bool KeepsPlainAndRenamedCopy(
            PoiyomiShaderGeneration generation,
            string lineText,
            string name,
            int nameStart)
        {
            if (generation == PoiyomiShaderGeneration.V100)
            {
                return IsVendorOneLineDefinition(lineText, name);
            }

            var open = lineText.IndexOf('(', nameStart + name.Length);
            if (open < 0)
            {
                return false;
            }

            var depth = 0;
            var close = -1;
            for (var i = open; i < lineText.Length; i++)
            {
                if (lineText[i] == '(')
                {
                    depth++;
                    continue;
                }

                if (lineText[i] == ')')
                {
                    depth--;
                    if (depth == 0)
                    {
                        close = i;
                        break;
                    }
                }
            }

            if (close < 0)
            {
                // The display text closes on a later line, so the
                // definition spans lines.
                return false;
            }

            if (lineText.IndexOf('=', close + 1) < 0)
            {
                // The default value sits on a later line, so the
                // definition spans lines.
                return false;
            }

            var inner = lineText.Substring(open + 1, close - open - 1);
            var comma = inner.IndexOf(',');
            if (comma < 0)
            {
                return false;
            }

            var type = inner.Substring(comma + 1).TrimStart();
            var typeEnd = 0;
            while (typeEnd < type.Length && (char.IsLetterOrDigit(type[typeEnd]) || type[typeEnd] == '_'))
            {
                typeEnd++;
            }

            if (typeEnd == 0)
            {
                return false;
            }

            // One word means the type token takes the whole rest of the
            // display text. A Range form holds parentheses after it.
            return type.Substring(typeEnd).Trim().Length == 0;
        }

        /// <summary>
        /// The Thry 2.74.4 test for a duplicated definition line: the
        /// name, then a quoted display text without quotes, a comma, one
        /// word type, a close paren, and the equals sign. It is the
        /// pattern <c>(?&lt;!\w)NAME\s*\("[^"]+"\s*,\s*\w+\)\s*=</c> of
        /// the vendor lock, read by hand.
        /// </summary>
        private static bool IsVendorOneLineDefinition(string lineText, string name)
        {
            var start = 0;
            while (true)
            {
                var at = lineText.IndexOf(name, start, StringComparison.Ordinal);
                if (at < 0)
                {
                    return false;
                }

                start = at + 1;
                if (at > 0 && IsWordChar(lineText[at - 1]))
                {
                    continue;
                }

                var i = SkipSpaces(lineText, at + name.Length);
                if (i >= lineText.Length || lineText[i] != '(')
                {
                    continue;
                }

                i = SkipSpaces(lineText, i + 1);
                if (i >= lineText.Length || lineText[i] != '"')
                {
                    continue;
                }

                var close = lineText.IndexOf('"', i + 1);
                if (close <= i + 1)
                {
                    continue;
                }

                i = SkipSpaces(lineText, close + 1);
                if (i >= lineText.Length || lineText[i] != ',')
                {
                    continue;
                }

                i = SkipSpaces(lineText, i + 1);
                var typeStart = i;
                while (i < lineText.Length && IsWordChar(lineText[i]))
                {
                    i++;
                }

                if (i == typeStart || i >= lineText.Length || lineText[i] != ')')
                {
                    continue;
                }

                i = SkipSpaces(lineText, i + 1);
                if (i < lineText.Length && lineText[i] == '=')
                {
                    return true;
                }
            }
        }

        private static int SkipSpaces(string text, int index)
        {
            while (index < text.Length && char.IsWhiteSpace(text[index]))
            {
                index++;
            }

            return index;
        }

        private static void MatchShaderLabLine(WalkState state, LineRef line)
        {
            if (state.GenIndex >= state.GeneratedLines.Count)
            {
                throw new RefusalException(LineMismatchDetail, line.Number);
            }

            var text = line.Text;
            var trimmed = text.Trim();
            if (trimmed.StartsWith("Shader \"", StringComparison.Ordinal))
            {
                // The segment after the locked name prefix is a hole that
                // records nothing (A3.4). A sub-asset suffix rides in it.
                var segments = new List<Seg>
                {
                    Seg.Literal("Shader \"Hidden/Locked/" + ShaderNameOf(text) + "/"),
                    Seg.FreeHole(),
                    Seg.Literal("\"")
                };
                if (!MatchSegments(state, state.GeneratedLines[state.GenIndex].Text, segments, line.Number, out _))
                {
                    throw new RefusalException(LineMismatchDetail, line.Number);
                }

                return;
            }

            if (TryMatchGenericShaderLab(state, text))
            {
                return;
            }

            var first = FirstToken(trimmed);
            if ((first == "Cull" || first == "ColorMask") && TryMatchRenderStateEnum(state, text, first))
            {
                return;
            }

            throw new RefusalException(LineMismatchDetail, line.Number);
        }

        private static List<string> UndecidedDeclaredInLine(WalkState state, string text)
        {
            var result = new List<string>();
            foreach (var property in state.Declared.Keys)
            {
                if (state.RenamedDecided.ContainsKey(property))
                {
                    continue;
                }

                if (ContainsToken(text, property))
                {
                    result.Add(property);
                }
            }

            result.Sort((a, b) => b.Length.CompareTo(a.Length));
            return result;
        }

        private static bool ContainsToken(string text, string name)
        {
            var i = 0;
            while ((i = text.IndexOf(name, i, StringComparison.Ordinal)) >= 0)
            {
                var end = i + name.Length;
                var leftOk = i == 0 || !IsWordChar(text[i - 1]);
                var rightOk = end >= text.Length || !IsWordChar(text[end]);
                if (leftOk && rightOk)
                {
                    return true;
                }

                i = end;
            }

            return false;
        }

        private static bool TryMatchGenericShaderLab(WalkState state, string text)
        {
            var edited = ApplyLockButtonDefault(text);
            var gen = state.GeneratedLines[state.GenIndex].Text;
            if (gen == RenameLineWithNames(state, edited, null))
            {
                RecordBracketReads(state, text);
                return true;
            }

            foreach (var name in UndecidedDeclaredInLine(state, text))
            {
                if (gen != RenameLineWithNames(state, edited, new[] { name }))
                {
                    continue;
                }

                state.DecideRenamed(name);
                RecordBracketReads(state, text);
                return true;
            }

            return false;
        }

        private static void RecordBracketReads(WalkState state, string text)
        {
            foreach (var name in BracketNamesOf(text))
            {
                var key = state.DerivedOf.TryGetValue(name, out var texture) ? texture : name;
                if (!state.Declared.ContainsKey(key))
                {
                    continue;
                }

                if (!state.RenamedDecided.ContainsKey(key))
                {
                    // A bracket that survived plain proves the property
                    // kept its plain name.
                    state.RenamedDecided[key] = false;
                }

                state.BracketReads[name] = state.RenamedNames.TryGetValue(name, out var renamed) ? renamed : name;
            }
        }

        private static bool TryMatchRenderStateEnum(WalkState state, string text, string token)
        {
            var bracketStart = text.IndexOf('[');
            var bracketEnd = text.IndexOf(']', bracketStart + 1);
            if (bracketStart < 0 || bracketEnd < 0)
            {
                return false;
            }

            var name = text.Substring(bracketStart + 1, bracketEnd - bracketStart - 1);
            if (!state.Declared.ContainsKey(name) || state.DerivedOf.ContainsKey(name))
            {
                return false;
            }

            // Only a trailing bracket becomes enum text (fact 13).
            if (text.Substring(bracketEnd + 1).Trim().Length != 0)
            {
                return false;
            }

            var gen = state.GeneratedLines[state.GenIndex].Text;
            var prefix = text.Substring(0, bracketStart);
            if (token == "Cull")
            {
                foreach (var candidate in CullEnumTexts)
                {
                    if (MatchesAt(gen, prefix.Length, candidate) && gen.Length == prefix.Length + candidate.Length)
                    {
                        state.EnumValues[name] = Array.IndexOf(CullEnumTexts, candidate);
                        return true;
                    }
                }

                return false;
            }

            if (gen.Length < prefix.Length)
            {
                return false;
            }

            var suffix = gen.Substring(prefix.Length);
            var value = ParseColorMask(suffix);
            if (value == null || gen.Length != prefix.Length + suffix.Length)
            {
                return false;
            }

            state.EnumValues[name] = value.Value;
            return true;
        }

        private static int? ParseColorMask(string text)
        {
            // The vendor mask texts are letter sets or plain numbers.
            var value = 0;
            var seen = 0;
            for (var i = 0; i < text.Length; i++)
            {
                var matched = false;
                foreach (var letter in ColorMaskLetters)
                {
                    if (text[i] != letter.Text[0])
                    {
                        continue;
                    }

                    if ((seen & letter.Value) != 0)
                    {
                        return null;
                    }

                    seen |= letter.Value;
                    value += letter.Value;
                    matched = true;
                    break;
                }

                if (!matched)
                {
                    return null;
                }
            }

            if (value > 0)
            {
                return value;
            }

            if (int.TryParse(text, out var number) && number >= 0 && number <= 255)
            {
                return number;
            }

            return null;
        }

        private static void MatchProgramLine(WalkState state, string text, int originalNumber)
        {
            if (state.GenIndex >= state.GeneratedLines.Count)
            {
                // A generated text that ends before the emulation needs it
                // refuses. It never crashes the walk.
                throw new RefusalException(LineMismatchDetail, originalNumber);
            }

            var renamedText = RenameLineWithNames(state, text, null);
            var holes = new List<HoleSpan>();
            foreach (var name in state.UndecidedNames())
            {
                ScanOccurrences(renamedText, name, holes);
            }

            // A declaration keeps its identifier (fact 4). A storage
            // class before the type keyword leaves the line a
            // declaration line, so this read matches FindIntDeclared.
            var declarationLine = IsDeclarationLine(renamedText.Trim());
            for (var i = holes.Count - 1; i >= 0; i--)
            {
                if (declarationLine && FollowsDeclarationPosition(renamedText, holes[i].End))
                {
                    holes.RemoveAt(i);
                }
            }

            holes.Sort((a, b) => a.Start.CompareTo(b.Start));
            var segments = new List<Seg>();
            var cursor = 0;
            foreach (var hole in holes)
            {
                if (hole.Start < cursor)
                {
                    continue;
                }

                if (hole.Start > cursor)
                {
                    segments.Add(Seg.Literal(renamedText.Substring(cursor, hole.Start - cursor)));
                }

                segments.Add(Seg.Hole(hole.Name));
                cursor = hole.End;
            }

            segments.Add(Seg.Literal(renamedText.Substring(cursor)));
            if (!MatchSegments(state, state.GeneratedLines[state.GenIndex].Text, segments, originalNumber, out _))
            {
                throw new RefusalException(LineMismatchDetail, originalNumber);
            }
        }

        // --- LA4: the installed era occurrence rule -------------------

        // The vendor token split set of ReplaceShaderValues. The
        // installed era tokenizes the trimmed line with exactly these
        // characters and no empty entries.
        private static readonly char[] InstalledTokenSeparators =
        {
            ' ', '\t', '(', ')', '[', ']', '+', '-', '*', '/', '.', ',', ';', '=', '!'
        };

        // The vendor separator set around a property occurrence. A
        // missing neighbor reads as a space.
        private static readonly HashSet<char> InstalledSeparators = new HashSet<char>
        {
            ' ', '\t', '\r', '\n', ';', ',', '.', '(', ')', '[', ']', '{', '}',
            '>', '<', '=', '!', '&', '|', '^', '+', '-', '*', '/', '#'
        };

        // The vendor recognized declaration types. Only one of these
        // directly before the property token exempts a declaration
        // occurrence and records the print format.
        private static readonly HashSet<string> InstalledDeclarationTypes =
            new HashSet<string>
            {
                "int", "float", "float2", "float3", "float4",
                "half", "half2", "half3", "half4",
                "fixed", "fixed2", "fixed3", "fixed4"
            };

        // The shared empty read only view for the installed era walk
        // states. No caller of the installed era reads the historical
        // first declaration scan (LA4). Nothing mutates the set.
        private static readonly HashSet<string> EmptyDeclaredInts =
            new HashSet<string>(StringComparer.Ordinal);

        // The shared empty declaration format map for the historical
        // era walk states. Only the installed era reads and writes the
        // map (LA4), so the historical states share this instance and
        // no clone copies it. Nothing mutates the shared instance.
        private static readonly Dictionary<string, string> EmptyDeclarationTypes =
            new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>
        /// The touched facts of one installed era program line (LA4).
        /// The inference fills the per property uses, the literal texts
        /// with their full printed spans, the rename decision touches,
        /// and the ordered declaration format changes. Nothing here
        /// touches the walk state, so a failed replay leaks nothing.
        /// </summary>
        private sealed class ProgramLineProposal
        {
            internal readonly Dictionary<string, MatchKind> Uses =
                new Dictionary<string, MatchKind>(StringComparer.Ordinal);

            internal readonly Dictionary<string, string> Literals =
                new Dictionary<string, string>(StringComparer.Ordinal);

            internal readonly Dictionary<string, string> LiteralPrints =
                new Dictionary<string, string>(StringComparer.Ordinal);

            internal readonly List<string> RenamedTouches = new List<string>();

            internal readonly List<string> NotRenamedTouches = new List<string>();

            internal readonly List<KeyValuePair<string, string>> DeclarationTypes =
                new List<KeyValuePair<string, string>>();
        }

        /// <summary>
        /// Matches one installed era program line with the vendor
        /// occurrence rule (LA4). The line arrives renamed and before
        /// the hint deletion. The vendor token array is built once and
        /// shared by the inference and the replay. The inference
        /// proposes only the facts of this line, the replay rebuilds
        /// the vendor edits from those facts alone, and both must agree
        /// on the generated text before any fact or format state
        /// commits.
        /// </summary>
        private static void MatchInstalledProgramLine(
            WalkState state,
            string renamedPreHintLine,
            int originalNumber)
        {
            if (state.GenIndex >= state.GeneratedLines.Count)
            {
                // A generated text that ends before the emulation needs
                // it refuses. It never crashes the walk.
                throw new RefusalException(LineMismatchDetail, originalNumber);
            }

            var generated = state.GeneratedLines[state.GenIndex].Text;
            var tokens = renamedPreHintLine.TrimStart().Split(
                InstalledTokenSeparators, StringSplitOptions.RemoveEmptyEntries);
            var hasCandidate = false;
            foreach (var token in tokens)
            {
                if (state.Declared.ContainsKey(token) || state.DerivedOf.ContainsKey(token))
                {
                    hasCandidate = true;
                    break;
                }
            }

            if (!hasCandidate)
            {
                // No constant token takes part, so the vendor edits
                // nothing before the hint deletion (LA4).
                var untouched = renamedPreHintLine
                    .Replace("UNITY_BRANCH", string.Empty)
                    .Replace("[branch]", string.Empty);
                if (!string.Equals(untouched, generated, StringComparison.Ordinal))
                {
                    throw new RefusalException(LineMismatchDetail, originalNumber);
                }

                return;
            }

            var proposal = new ProgramLineProposal();
            var predicted = InferInstalledProgramLine(
                state, renamedPreHintLine, tokens, generated, proposal, originalNumber);
            predicted = predicted
                .Replace("UNITY_BRANCH", string.Empty)
                .Replace("[branch]", string.Empty);
            if (!string.Equals(predicted, generated, StringComparison.Ordinal)
                || !ReplayInstalledProgramLine(
                    renamedPreHintLine, generated, state, proposal, tokens))
            {
                throw new RefusalException(LineMismatchDetail, originalNumber);
            }

            CommitInstalledProposal(state, proposal, originalNumber);
        }

        /// <summary>
        /// True when the text from one position holds only whitespace
        /// up to a semicolon (LA4). The vendor trims the rest of the
        /// line and checks the semicolon, so any whitespace run counts
        /// and this check allocates nothing.
        /// </summary>
        private static bool RestIsSemicolon(string text, int start)
        {
            var i = start;
            while (i < text.Length && char.IsWhiteSpace(text[i]))
            {
                i++;
            }

            return i < text.Length && text[i] == ';';
        }

        /// <summary>
        /// True when one physical occurrence of a declared texture name
        /// is the declarator of its sampler declaration (LA4 sampler
        /// amendment). The vendor holds no constant for a texture name,
        /// so the declarator is no constant occurrence. The reviewed
        /// grammar reads forward from the line start: optional storage
        /// prefixes, then one sampler type word of the existing fact 4
        /// set, then the declared identifier at this occurrence, and
        /// the trimmed rest of the line starts with the semicolon. The
        /// decision never reads the token array, so a repeated token
        /// visit re-finds the same declarator and never turns a later
        /// read into a declarator.
        /// </summary>
        private static bool IsTextureSamplerDeclaration(
            WalkState state,
            string text,
            int occurrence,
            string name)
        {
            if (occurrence == 0 || !state.IsTexture(name))
            {
                return false;
            }

            if (!RestIsSemicolon(text, occurrence + name.Length))
            {
                return false;
            }

            var position = 0;
            while (position < text.Length
                && (text[position] == ' ' || text[position] == '\t'))
            {
                position++;
            }

            while (true)
            {
                var tokenStart = position;
                while (position < text.Length && IsWordChar(text[position]))
                {
                    position++;
                }

                if (position == tokenStart)
                {
                    // The line holds no further word, so no declarator
                    // grammar fits.
                    return false;
                }

                for (var i = 0; i < SamplerDeclarationKeywords.Length; i++)
                {
                    if (WindowEquals(text, tokenStart, position, SamplerDeclarationKeywords[i]))
                    {
                        while (position < text.Length
                            && (text[position] == ' ' || text[position] == '\t'))
                        {
                            position++;
                        }

                        // The declared identifier must begin at this
                        // occurrence, so a later read of the same name
                        // on the line stays a use.
                        return position == occurrence;
                    }
                }

                if (WindowEquals(text, tokenStart, position, "uniform")
                    || WindowEquals(text, tokenStart, position, "static")
                    || WindowEquals(text, tokenStart, position, "const"))
                {
                    while (position < text.Length
                        && (text[position] == ' ' || text[position] == '\t'))
                    {
                        position++;
                    }

                    continue;
                }

                return false;
            }
        }

        /// <summary>
        /// True when the text window holds exactly one keyword string.
        /// The compare reads the existing strings in place and never
        /// builds a new one.
        /// </summary>
        private static bool WindowEquals(string text, int start, int end, string keyword)
        {
            return end - start == keyword.Length && MatchesAt(text, start, keyword);
        }

        /// <summary>
        /// Maps every pre hint position to its position after the hint
        /// deletion, because the generated text is the deleted form
        /// while the occurrence work stays on the pre hint line (LA4).
        /// The vendor deletes both marker substrings left to right and
        /// keeps one boundary per deleted span. Bound: the scan reads
        /// the pre hint text once, so it does not compose a second
        /// marker that only the first deletion exposes. A following
        /// occurrence then maps past preserved marker text, and the
        /// exact sequential replay refuses such a line conservatively.
        /// </summary>
        private static List<int> BuildHintMap(string work)
        {
            // shortcut: The map does not compose a second hint exposed
            // by the first deletion. Use sequential position maps if an
            // attested source needs that form.
            var map = new List<int>(work.Length + 1);
            var consumed = 0;
            var produced = 0;
            while (consumed < work.Length)
            {
                if (consumed + 12 <= work.Length
                    && string.CompareOrdinal(work, consumed, "UNITY_BRANCH", 0, 12) == 0)
                {
                    for (var i = 0; i < 12; i++)
                    {
                        map.Add(produced);
                    }

                    consumed += 12;
                    continue;
                }

                if (consumed + 8 <= work.Length
                    && string.CompareOrdinal(work, consumed, "[branch]", 0, 8) == 0)
                {
                    for (var i = 0; i < 8; i++)
                    {
                        map.Add(produced);
                    }

                    consumed += 8;
                    continue;
                }

                map.Add(produced);
                produced++;
                consumed++;
            }

            map.Add(produced);
            return map;
        }

        /// <summary>
        /// Walks the vendor occurrence loop over one mutable copy of
        /// the renamed pre hint line and reads the proposed facts from
        /// the generated text (LA4). Every eligible occurrence must
        /// read as the identifier or as the literal of its property; a
        /// skipped or exempt occurrence must read as the identifier.
        /// Literal reads splice their printed text into the work line,
        /// so the predicted text compares exactly after the hint
        /// deletion. The position map follows the hint deletion, so a
        /// separated hint before an occurrence reads the right
        /// generated cursor. Rename touches apply to the whole line at
        /// the end, because the vendor renames before the occurrence
        /// pass.
        /// </summary>
        private static string InferInstalledProgramLine(
            WalkState state,
            string renamedPreHintLine,
            string[] tokens,
            string generated,
            ProgramLineProposal proposal,
            int originalNumber)
        {
            var work = renamedPreHintLine;
            var map = BuildHintMap(work);
            for (var t = 0; t < tokens.Length; t++)
            {
                var name = tokens[t];
                if (!state.Declared.ContainsKey(name) && !state.DerivedOf.ContainsKey(name))
                {
                    continue;
                }

                var declarationFound = false;
                var lastIndex = 0;
                int index;
                while ((index = work.IndexOf(name, lastIndex, StringComparison.Ordinal)) != -1)
                {
                    lastIndex = index + 1;
                    var left = index > 0 ? work[index - 1] : ' ';
                    var right = index + name.Length < work.Length
                        ? work[index + name.Length]
                        : ' ';
                    if (!InstalledSeparators.Contains(left)
                        || !InstalledSeparators.Contains(right))
                    {
                        continue;
                    }

                    // The recognized inline comment shape keeps its
                    // identifier spelling and records no use (LA4).
                    if (left == '*' && right == '*' && index >= 2 && work[index - 2] == '/')
                    {
                        RequireIdentifierAt(
                            state, map, generated, index, name, proposal, originalNumber);
                        continue;
                    }

                    // The sampler declarator of a declared texture is no
                    // constant occurrence (LA4 sampler amendment). The
                    // vendor holds no constant for the texture name, so
                    // the line keeps the identifier and records no use
                    // and no declaration format entry. The check reads
                    // the physical text, so a repeated token visit
                    // re-finds the declarator and a later read stays a
                    // use.
                    if (IsTextureSamplerDeclaration(state, work, index, name))
                    {
                        RequireIdentifierAt(
                            state, map, generated, index, name, proposal, originalNumber);
                        continue;
                    }

                    // At most the occurrence that a recognized type
                    // directly before the token and a following
                    // semicolon allow stays a declaration, once per
                    // token visit (LA4). A later visit of a repeated
                    // token replaces the exempt occurrence in vendor
                    // order, so the final text may hold the literal
                    // here. The inference falls back to the tentative
                    // literal and keeps the format observation, and
                    // the exact replay of the original token visits
                    // rejects any replacement that no revisit
                    // justifies.
                    if (!declarationFound
                        && t > 0
                        && InstalledDeclarationTypes.Contains(tokens[t - 1])
                        && RestIsSemicolon(work, index + name.Length))
                    {
                        proposal.DeclarationTypes.Add(new KeyValuePair<string, string>(
                            name, tokens[t - 1]));
                        declarationFound = true;
                        if (!TryIdentifierSpellingAt(
                                state, generated, map[index], name, proposal, out _))
                        {
                            MatchInstalledUseAt(
                                state,
                                work,
                                map,
                                generated,
                                index,
                                name,
                                proposal,
                                originalNumber,
                                out work);
                        }

                        continue;
                    }

                    MatchInstalledUseAt(
                        state,
                        work,
                        map,
                        generated,
                        index,
                        name,
                        proposal,
                        originalNumber,
                        out work);
                }
            }

            if (proposal.RenamedTouches.Count > 0)
            {
                work = RenameLineWithNames(state, work, proposal.RenamedTouches);
            }

            return work;
        }

        /// <summary>
        /// Verifies that the generated text holds the identifier
        /// spelling of the property at one skipped or exempt occurrence
        /// and records the rename decision touch without a use (LA4).
        /// </summary>
        private static void RequireIdentifierAt(
            WalkState state,
            List<int> map,
            string generated,
            int index,
            string name,
            ProgramLineProposal proposal,
            int originalNumber)
        {
            string spelling;
            if (!TryIdentifierSpellingAt(
                    state, generated, map[index], name, proposal, out spelling))
            {
                throw new RefusalException(LineMismatchDetail, originalNumber);
            }
        }

        /// <summary>
        /// Matches one eligible occurrence as the identifier or as the
        /// baked literal of its property and splices the read text into
        /// the work line (LA4). The proposal records the use; a second
        /// kind or a second literal for one property refuses with the
        /// named sentences. Nothing commits to the walk state here.
        /// </summary>
        private static void MatchInstalledUseAt(
            WalkState state,
            string work,
            List<int> map,
            string generated,
            int index,
            string name,
            ProgramLineProposal proposal,
            int originalNumber,
            out string result)
        {
            MatchKind known;
            proposal.Uses.TryGetValue(name, out known);

            string spelling;
            if (TryIdentifierSpellingAt(state, generated, map[index], name, proposal, out spelling))
            {
                if (known == MatchKind.Literal)
                {
                    // The vendor replaces every eligible occurrence of
                    // a baked property and keeps every occurrence of a
                    // live one, so one kind beside the other is no
                    // vendor output (LA4).
                    throw new RefusalException(MixedUsesDetail, originalNumber);
                }

                proposal.Uses[name] = MatchKind.Identifier;
                result = work;
                return;
            }


            var shape = LiteralShapeOf(state, name);
            if (state.Era == PoiyomiLockEra.Thry2743
                && (shape == LiteralShape.ScalarFloat || shape == LiteralShape.F0))
            {
                // LA4: the scalar print format follows the last
                // observed declaration, and a declaration earlier on
                // this line already counts for its later occurrences.
                shape = LayerLineDeclarations(shape, name, proposal);
            }

            var position = map[index];
            if (shape != LiteralShape.None
                && TryReadLiteral(state, generated, ref position, name, shape, out var literal))
            {
                if (known == MatchKind.Identifier)
                {
                    throw new RefusalException(MixedUsesDetail, originalNumber);
                }

                var start = map[index];
                // The full printed span is the replay splice text. The
                // recorded literal stays the round trip text of the
                // fact (LA4).
                var text = generated.Substring(start, position - start);
                if (known == MatchKind.Literal)
                {
                    if (proposal.Literals[name] != literal)
                    {
                        throw new RefusalException(TwoLiteralsDetail, originalNumber);
                    }

                    if (proposal.LiteralPrints[name] != text)
                    {
                        throw new RefusalException(LineMismatchDetail, originalNumber);
                    }
                }
                else
                {
                    proposal.Uses[name] = MatchKind.Literal;
                    proposal.Literals[name] = literal;
                    proposal.LiteralPrints[name] = text;
                    if (!state.DerivedOf.ContainsKey(name))
                    {
                        // A baked property never carries the rename.
                        AddTouch(proposal.NotRenamedTouches, name);
                    }
                }

                result = SpliceWork(work, index, name.Length, text, map, start);
                return;
            }
            else if (known == MatchKind.Literal)
            {
                // LA4 amendment: a later occurrence of the same baked
                // property can sit behind an unprocessed occurrence of
                // another property whose token the vendor visits later.
                // The generated position then names that other literal,
                // so the read cannot trust the map. The vendor replaces
                // every eligible occurrence of a baked property with the
                // one recorded print, so the fallback splices the
                // recorded print and the exact replay of this line
                // verifies the whole prediction. A wrong print refuses
                // there, so the fallback stays fail closed.
                result = SpliceWork(
                    work,
                    index,
                    name.Length,
                    proposal.LiteralPrints[name],
                    map,
                    index);
                return;
            }

            if (known == MatchKind.Identifier)
            {
                // LA4 amendment: a later occurrence of the same live
                // property can sit behind an unprocessed literal of a
                // property whose token the vendor visits later. The
                // position map then points inside shifted text, so the
                // identifier read and the literal read both fail. The
                // mixed use refusal stays first, because a genuine
                // literal read still names the conflict. The vendor
                // keeps every occurrence of a live property, so the
                // fallback keeps the spelling and the exact replay of
                // this line verifies the whole prediction. A wrong keep
                // refuses there, so the fallback stays fail closed.
                result = work;
                return;
            }

            throw new RefusalException(LineMismatchDetail, originalNumber);
        }

        /// <summary>
        /// Layers the tentative declarations of the same line over one
        /// base scalar shape (LA4). The base shape already read the
        /// committed declaration format state, so only the proposal
        /// entries layer here. The last observed declaration of the
        /// line wins, which keeps the vendor visit order of one line.
        /// </summary>
        private static LiteralShape LayerLineDeclarations(
            LiteralShape baseShape,
            string name,
            ProgramLineProposal proposal)
        {
            var declaredType = baseShape == LiteralShape.F0 ? "int" : null;
            for (var d = 0; d < proposal.DeclarationTypes.Count; d++)
            {
                if (proposal.DeclarationTypes[d].Key == name)
                {
                    declaredType = proposal.DeclarationTypes[d].Value;
                }
            }

            return declaredType == "int" ? LiteralShape.F0 : LiteralShape.ScalarFloat;
        }

        /// <summary>
        /// Tries the identifier spellings of one property occurrence
        /// under the live and renamed rules (LA4). The suffixed form
        /// decides the rename and the plain form decides against it.
        /// The derived texture name carries the rename of its texture
        /// before the tail.
        /// </summary>
        private static bool TryIdentifierSpellingAt(
            WalkState state,
            string generated,
            int position,
            string name,
            ProgramLineProposal proposal,
            out string spelling)
        {
            spelling = null;
            string texture;
            if (state.DerivedOf.TryGetValue(name, out texture))
            {
                if (state.Suffix != null && !IsRenameDecided(state, proposal, texture))
                {
                    var renamedDerived = texture + state.Suffix + name.Substring(texture.Length);
                    if (MatchesAt(generated, position, renamedDerived))
                    {
                        spelling = renamedDerived;
                        AddTouch(proposal.RenamedTouches, texture);
                        return true;
                    }
                }

                if (MatchesAt(generated, position, name))
                {
                    spelling = name;
                    AddTouch(proposal.NotRenamedTouches, texture);
                    return true;
                }

                return false;
            }

            if (state.Suffix != null && !IsRenameDecided(state, proposal, name))
            {
                var renamed = name + state.Suffix;
                if (MatchesAt(generated, position, renamed))
                {
                    spelling = renamed;
                    AddTouch(proposal.RenamedTouches, name);
                    return true;
                }
            }

            if (MatchesAt(generated, position, name))
            {
                spelling = name;
                AddTouch(proposal.NotRenamedTouches, name);
                return true;
            }

            return false;
        }

        /// <summary>
        /// True when the rename decision of the property already stands
        /// in the walk state or in the tentative touches of this line
        /// (LA4). An undecided property still tries both spellings.
        /// </summary>
        private static bool IsRenameDecided(
            WalkState state,
            ProgramLineProposal proposal,
            string property)
        {
            if (proposal.RenamedTouches.Contains(property)
                || proposal.NotRenamedTouches.Contains(property))
            {
                return true;
            }

            return state.RenamedDecided.ContainsKey(property);
        }

        private static void AddTouch(List<string> touches, string property)
        {
            if (!touches.Contains(property))
            {
                touches.Add(property);
            }
        }

        /// <summary>
        /// Replaces one work span with the printed text and rebuilds the
        /// work to generated position map behind the span (LA4). The
        /// map keeps one entry per work character plus the end
        /// boundary, so the carried boundary of the old span end stays
        /// the single boundary behind the inserted text.
        /// </summary>
        private static string SpliceWork(
            string work,
            int index,
            int length,
            string text,
            List<int> map,
            int generatedStart)
        {
            var builder = new StringBuilder(work.Length - length + text.Length);
            builder.Append(work, 0, index);
            builder.Append(text);
            builder.Append(work, index + length, work.Length - index - length);
            var shifted = new List<int>(map.Count + text.Length - length);
            for (var i = 0; i < index; i++)
            {
                shifted.Add(map[i]);
            }

            for (var i = 0; i < text.Length; i++)
            {
                shifted.Add(generatedStart + i);
            }

            for (var i = index + length; i < map.Count; i++)
            {
                shifted.Add(map[i] + text.Length - length);
            }

            map.Clear();
            map.AddRange(shifted);
            return builder.ToString();
        }

        /// <summary>
        /// Replays the vendor occurrence edits from the proposal facts
        /// alone on a fresh mutable copy of the renamed pre hint line
        /// and requires the exact generated text after the hint
        /// deletion (LA4). The replay shares the one vendor token array
        /// of the line. It reads no generated position for its
        /// decisions; a proposal that disagrees with the vendor loop,
        /// an unexplained declaration exemption, or a leftover
        /// declaration change fails here.
        /// </summary>
        private static bool ReplayInstalledProgramLine(
            string renamedPreHintLine,
            string generatedLine,
            WalkState state,
            ProgramLineProposal proposal,
            string[] tokens)
        {
            var work = proposal.RenamedTouches.Count == 0
                ? renamedPreHintLine
                : RenameLineWithNames(state, renamedPreHintLine, proposal.RenamedTouches);
            var declarationIndex = 0;
            for (var t = 0; t < tokens.Length; t++)
            {
                var name = tokens[t];
                if (!state.Declared.ContainsKey(name) && !state.DerivedOf.ContainsKey(name))
                {
                    continue;
                }

                var declarationFound = false;
                var lastIndex = 0;
                int index;
                while ((index = work.IndexOf(name, lastIndex, StringComparison.Ordinal)) != -1)
                {
                    lastIndex = index + 1;
                    var left = index > 0 ? work[index - 1] : ' ';
                    var right = index + name.Length < work.Length
                        ? work[index + name.Length]
                        : ' ';
                    if (!InstalledSeparators.Contains(left)
                        || !InstalledSeparators.Contains(right))
                    {
                        continue;
                    }

                    if (left == '*' && right == '*' && index >= 2 && work[index - 2] == '/')
                    {
                        continue;
                    }

                    // The same occurrence decision as the inference
                    // (LA4 sampler amendment). The declarator keeps its
                    // identifier, and the final exact compare verifies
                    // the untouched spelling before any fact commits.
                    if (IsTextureSamplerDeclaration(state, work, index, name))
                    {
                        continue;
                    }

                    if (!declarationFound
                        && t > 0
                        && InstalledDeclarationTypes.Contains(tokens[t - 1])
                        && RestIsSemicolon(work, index + name.Length))
                    {
                        if (declarationIndex >= proposal.DeclarationTypes.Count
                            || proposal.DeclarationTypes[declarationIndex].Key != name
                            || proposal.DeclarationTypes[declarationIndex].Value != tokens[t - 1])
                        {
                            return false;
                        }

                        declarationIndex++;
                        declarationFound = true;
                        continue;
                    }

                    MatchKind kind;
                    if (proposal.Uses.TryGetValue(name, out kind) && kind == MatchKind.Literal)
                    {
                        work = work.Substring(0, index)
                            + proposal.LiteralPrints[name]
                            + work.Substring(index + name.Length);
                    }
                }
            }

            if (declarationIndex != proposal.DeclarationTypes.Count)
            {
                return false;
            }

            work = work
                .Replace("UNITY_BRANCH", string.Empty)
                .Replace("[branch]", string.Empty);
            return string.Equals(work, generatedLine, StringComparison.Ordinal);
        }

        /// <summary>
        /// Commits the proposal after the exact replay succeeded (LA4).
        /// The rename touches land first, the uses go through the
        /// shared use recording with its conflict refusals, and the
        /// declaration format changes land last. The whole line walks
        /// on a trial clone, so the map adoption stays with the block
        /// decision.
        /// </summary>
        private static void CommitInstalledProposal(
            WalkState state,
            ProgramLineProposal proposal,
            int originalNumber)
        {
            foreach (var touch in proposal.NotRenamedTouches)
            {
                if (!state.RenamedDecided.ContainsKey(touch))
                {
                    state.RenamedDecided[touch] = false;
                }
            }

            foreach (var touch in proposal.RenamedTouches)
            {
                state.DecideRenamed(touch);
            }

            foreach (var use in proposal.Uses)
            {
                state.MarkUse(
                    use.Key,
                    use.Value,
                    use.Value == MatchKind.Literal ? proposal.Literals[use.Key] : null,
                    originalNumber);
            }

            foreach (var declaration in proposal.DeclarationTypes)
            {
                state.LastDeclarationTypes[declaration.Key] = declaration.Value;
            }
        }

        private static bool MatchSegments(
            WalkState state,
            string gen,
            List<Seg> segments,
            int originalNumber,
            out int endPosition)
        {
            var pos = 0;
            foreach (var segment in segments)
            {
                if (segment.IsFree)
                {
                    // The shader id hole takes any nonempty text up to the
                    // closing quote and records nothing (A3.4).
                    if (gen.Length <= pos + 1 || gen[gen.Length - 1] != '"')
                    {
                        endPosition = pos;
                        return false;
                    }

                    pos = gen.Length - 1;
                    continue;
                }

                if (!segment.IsHole)
                {
                    if (pos + segment.Text.Length > gen.Length
                        || string.CompareOrdinal(gen, pos, segment.Text, 0, segment.Text.Length) != 0)
                    {
                        endPosition = pos;
                        return false;
                    }

                    pos += segment.Text.Length;
                    continue;
                }

                if (!TryMatchHole(state, gen, ref pos, segment.HoleName, originalNumber))
                {
                    endPosition = pos;
                    return false;
                }
            }

            endPosition = pos;
            return pos == gen.Length;
        }

        private static bool TryMatchHole(WalkState state, string gen, ref int pos, string name, int originalNumber)
        {
            if (state.DerivedOf.TryGetValue(name, out var texture))
            {
                if (state.Suffix != null && !state.RenamedDecided.ContainsKey(texture))
                {
                    // The derived name rides behind the renamed texture
                    // name (fact 7).
                    var renamedDerived = texture + state.Suffix + name.Substring(texture.Length);
                    if (MatchesAt(gen, pos, renamedDerived))
                    {
                        pos += renamedDerived.Length;
                        state.DecideRenamed(texture);
                        state.MarkUse(name, MatchKind.Identifier, null, originalNumber);
                        return true;
                    }
                }

                if (MatchesAt(gen, pos, name))
                {
                    if (!state.RenamedDecided.ContainsKey(texture))
                    {
                        state.RenamedDecided[texture] = false;
                    }

                    pos += name.Length;
                    state.MarkUse(name, MatchKind.Identifier, null, originalNumber);
                    return true;
                }
            }
            else
            {
                if (state.Suffix != null && !state.RenamedDecided.ContainsKey(name))
                {
                    var renamed = name + state.Suffix;
                    if (MatchesAt(gen, pos, renamed))
                    {
                        pos += renamed.Length;
                        state.DecideRenamed(name);
                        state.MarkUse(name, MatchKind.Identifier, null, originalNumber);
                        return true;
                    }
                }

                if (MatchesAt(gen, pos, name))
                {
                    if (!state.RenamedDecided.ContainsKey(name))
                    {
                        state.RenamedDecided[name] = false;
                    }

                    pos += name.Length;
                    state.MarkUse(name, MatchKind.Identifier, null, originalNumber);
                    return true;
                }
            }

            var shape = LiteralShapeOf(state, name);
            if (shape != LiteralShape.None && TryReadLiteral(state, gen, ref pos, name, shape, out var literal))
            {
                state.MarkUse(name, MatchKind.Literal, literal, originalNumber);
                if (!state.DerivedOf.ContainsKey(name) && !state.RenamedDecided.ContainsKey(name))
                {
                    // A baked property never carries the rename.
                    state.RenamedDecided[name] = false;
                }

                return true;
            }

            return false;
        }

        private static LiteralShape LiteralShapeOf(WalkState state, string name)
        {
            if (state.DerivedOf.ContainsKey(name))
            {
                // Scale offset and texel size print as float4 (fact 5).
                return LiteralShape.Float4;
            }

            if (!state.Declared.TryGetValue(name, out var property))
            {
                return LiteralShape.None;
            }

            if (property.Type == ShaderPropertyType.Texture)
            {
                // A texture never bakes (fact 8 keeps it live or renamed).
                return LiteralShape.None;
            }

            if (state.Era == PoiyomiLockEra.Thry2743)
            {
                // LA4: the installed era prints from the walked
                // declaration format state, so the vector shapes win
                // first and a surviving int declaration sets the F0
                // form from the point the vendor observes it. A
                // declaration inside a removed region never reaches
                // this map.
                if (property.Type == ShaderPropertyType.Color
                    || property.Type == ShaderPropertyType.Vector)
                {
                    return LiteralShape.Float4;
                }

                string declaredType;
                if (state.LastDeclarationTypes.TryGetValue(name, out declaredType)
                    && declaredType == "int")
                {
                    return LiteralShape.F0;
                }

                return LiteralShape.ScalarFloat;
            }

            if (state.IntDeclared.Contains(name))
            {
                // A property whose first program declaration is int
                // prints with the F0 form (fact 5). The historical
                // eras keep the broad first declaration scan.
                return LiteralShape.F0;
            }

            if (property.Type == ShaderPropertyType.Color || property.Type == ShaderPropertyType.Vector)
            {
                return LiteralShape.Float4;
            }

            return LiteralShape.ScalarFloat;
        }

        private static bool TryReadLiteral(
            WalkState state,
            string gen,
            ref int pos,
            string name,
            LiteralShape shape,
            out string literal)
        {
            literal = null;
            var work = pos;
            // Developer mode inserts a comment before the literal (fact 5).
            var devPrefix = "/*" + name + "*/";
            if (MatchesAt(gen, work, " " + devPrefix))
            {
                work += devPrefix.Length + 1;
            }
            else if (MatchesAt(gen, work, devPrefix))
            {
                work += devPrefix.Length;
            }

            string read;
            switch (shape)
            {
                case LiteralShape.Float4:
                    if (!TryReadFloat4(gen, work, out read, out work))
                    {
                        return false;
                    }

                    break;
                case LiteralShape.F0:
                    if (!TryReadScalar(gen, work, false, false, out read, out work))
                    {
                        return false;
                    }

                    break;
                default:
                    if (!TryReadScalar(gen, work, true, state.Era != PoiyomiLockEra.Bundled9364, out read, out work))
                    {
                        return false;
                    }

                    break;
            }

            pos = work;
            literal = read;
            return true;
        }

        private static bool TryReadScalar(
            string text,
            int pos,
            bool requireDecimalPoint,
            bool allowParenWrap,
            out string literal,
            out int next)
        {
            literal = null;
            next = pos;
            if (allowParenWrap && pos < text.Length && text[pos] == '(')
            {
                // 2.74 wraps a negative float in parentheses (fact 5).
                var close = text.IndexOf(')', pos + 1);
                if (close < 0)
                {
                    return false;
                }

                if (!TryReadBareScalar(text, pos + 1, requireDecimalPoint, out var inner, out var innerNext)
                    || innerNext != close
                    || !inner.StartsWith("-", StringComparison.Ordinal))
                {
                    return false;
                }

                literal = inner;
                next = close + 1;
                return true;
            }

            if (!TryReadBareScalar(text, pos, requireDecimalPoint, out var bare, out next))
            {
                return false;
            }

            literal = bare;
            return true;
        }

        private static bool TryReadBareScalar(
            string text,
            int pos,
            bool requireDecimalPoint,
            out string literal,
            out int next)
        {
            literal = null;
            next = pos;
            var i = pos;
            if (i < text.Length && text[i] == '-')
            {
                i++;
            }

            var digitsStart = i;
            while (i < text.Length && char.IsDigit(text[i]))
            {
                i++;
            }

            if (i == digitsStart)
            {
                return false;
            }

            if (requireDecimalPoint)
            {
                // The float form prints one digit group, a point, and up
                // to twenty decimals (fact 5).
                if (i >= text.Length || text[i] != '.')
                {
                    return false;
                }

                i++;
                var fractionStart = i;
                while (i < text.Length && char.IsDigit(text[i]))
                {
                    i++;
                }

                var fraction = i - fractionStart;
                if (fraction < 1 || fraction > 20)
                {
                    return false;
                }
            }
            else if (i < text.Length && text[i] == '.')
            {
                // The F0 form prints no decimal point (fact 5).
                return false;
            }

            literal = text.Substring(pos, i - pos);
            next = i;
            return true;
        }

        private static bool TryReadFloat4(string text, int pos, out string literal, out int next)
        {
            literal = null;
            next = pos;
            const string head = "float4(";
            if (!MatchesAt(text, pos, head))
            {
                return false;
            }

            var i = pos + head.Length;
            for (var component = 0; component < 4; component++)
            {
                var digits = 0;
                if (i < text.Length && text[i] == '-')
                {
                    i++;
                }

                while (i < text.Length && char.IsDigit(text[i]))
                {
                    i++;
                    digits++;
                }

                if (i < text.Length && text[i] == '.')
                {
                    i++;
                    while (i < text.Length && char.IsDigit(text[i]))
                    {
                        i++;
                        digits++;
                    }
                }

                // Fact 5 prints every component with the parameterless
                // invariant format, so a small value carries an exponent
                // tail. Y5 of the bundled locked original admission design
                // reads that form.
                if (i < text.Length && (text[i] == 'e' || text[i] == 'E'))
                {
                    var exp = i + 1;
                    if (exp < text.Length && (text[exp] == '+' || text[exp] == '-'))
                    {
                        exp++;
                    }

                    var expDigits = 0;
                    while (exp < text.Length && char.IsDigit(text[exp]) && expDigits < 3)
                    {
                        exp++;
                        expDigits++;
                    }

                    if (expDigits > 0)
                    {
                        i = exp;
                    }
                }

                if (digits == 0)
                {
                    return false;
                }

                if (component < 3)
                {
                    if (i >= text.Length || text[i] != ',')
                    {
                        return false;
                    }

                    i++;
                }
            }

            if (i >= text.Length || text[i] != ')')
            {
                return false;
            }

            literal = text.Substring(pos, i + 1 - pos);
            next = i + 1;
            return true;
        }

        // --- A3.5: the rename emulation -------------------------------

        private static string RenameLineWithNames(WalkState state, string text, ICollection<string> additionalNames)
        {
            if (state.Suffix == null)
            {
                return text;
            }

            var pairs = new List<KeyValuePair<string, string>>();
            foreach (var property in state.RenamedDecided.Keys)
            {
                if (!state.RenamedDecided[property])
                {
                    continue;
                }

                pairs.Add(new KeyValuePair<string, string>(property, state.RenamedNames[property]));
                AppendDerivedPairs(state, property, pairs);
            }

            if (additionalNames != null)
            {
                foreach (var name in additionalNames)
                {
                    if (state.RenamedDecided.TryGetValue(name, out var decided) && decided)
                    {
                        continue;
                    }

                    pairs.Add(new KeyValuePair<string, string>(name, name + state.Suffix));
                    if (state.IsTexture(name))
                    {
                        pairs.Add(new KeyValuePair<string, string>(name + "_ST", name + state.Suffix + "_ST"));
                        pairs.Add(new KeyValuePair<string, string>(
                            name + "_TexelSize", name + state.Suffix + "_TexelSize"));
                    }
                }
            }

            if (pairs.Count == 0)
            {
                return text;
            }

            // The longest names go first, so a derived rename runs before
            // the bare name rule.
            pairs.Sort((a, b) => b.Key.Length.CompareTo(a.Key.Length));
            var result = text;
            foreach (var pair in pairs)
            {
                result = ReplaceName(result, pair.Key, pair.Value, state.Era);
            }

            return result;
        }

        private static void AppendDerivedPairs(
            WalkState state,
            string property,
            List<KeyValuePair<string, string>> pairs)
        {
            if (!state.IsTexture(property))
            {
                return;
            }

            pairs.Add(new KeyValuePair<string, string>(property + "_ST", state.RenamedNames[property + "_ST"]));
            pairs.Add(new KeyValuePair<string, string>(
                property + "_TexelSize", state.RenamedNames[property + "_TexelSize"]));
        }

        private static string ReplaceName(string text, string name, string renamed, PoiyomiLockEra era)
        {
            var builder = new StringBuilder(text.Length);
            var copied = 0;
            var i = 0;
            while ((i = text.IndexOf(name, i, StringComparison.Ordinal)) >= 0)
            {
                var end = i + name.Length;
                var rightOk = end >= text.Length || !IsWordChar(text[end]);
                var leftOk = true;
                if (era != PoiyomiLockEra.Bundled9364)
                {
                    // 2.74 keeps a left word boundary (fact 7). Only
                    // 2.74.3 also renames the sampler form samplerP.
                    leftOk = i == 0 || !IsWordChar(text[i - 1]);
                    if (!leftOk && era == PoiyomiLockEra.Thry2743 && i >= 7
                        && string.CompareOrdinal(text, i - 7, "sampler", 0, 7) == 0)
                    {
                        leftOk = i - 8 < 0 || !IsWordChar(text[i - 8]);
                    }
                }

                if (leftOk && rightOk)
                {
                    builder.Append(text, copied, i - copied);
                    builder.Append(renamed);
                    copied = end;
                }

                i = end;
            }

            builder.Append(text, copied, text.Length - copied);
            return builder.ToString();
        }

        // --- walk end and the record ----------------------------------

        private static void FinishWalk(WalkState state)
        {
            if (state.GenIndex != state.GeneratedLines.Count)
            {
                throw new RefusalException(UnconsumedLineDetail, state.LastConsumedOriginalNumber);
            }

            // Every program block must carry the optimizer define. A lock
            // made under another render pipeline bakes nothing and refuses
            // (A2.4).
            foreach (var run in state.DefineRuns)
            {
                if (!run.Contains("OPTIMIZER_ENABLED"))
                {
                    throw new RefusalException(OptimizerMissingDetail, 0);
                }
            }

            // The vendor writes enum text only for a baked property
            // (fact 13). A5.6 also accepts enum text for a property with
            // no surviving use, so only a present non literal use refuses.
            foreach (var key in state.EnumValues.Keys)
            {
                if (state.MatchKinds.TryGetValue(key, out var kind) && kind != MatchKind.Literal)
                {
                    throw new RefusalException(EnumWithoutBakeDetail, 0);
                }
            }
        }

        private static AlignedLockedSource BuildSource(WalkState state)
        {
            var states = new Dictionary<string, LockedPropertyState>();
            foreach (var property in state.Declared.Keys)
            {
                states[property] = state.StateOf(property);
            }

            foreach (var derived in state.DerivedOf.Keys)
            {
                states[derived] = state.StateOf(derived);
            }

            var defineRuns = new List<IReadOnlyList<string>>();
            foreach (var run in state.DefineRuns)
            {
                defineRuns.Add(new List<string>(run));
            }

            return new AlignedLockedSource(
                state.Era,
                state.Generation,
                state.Suffix,
                states,
                new Dictionary<string, string>(state.RenamedNames),
                new Dictionary<string, string>(state.Literals),
                new Dictionary<string, int>(state.EnumValues),
                new Dictionary<string, string>(state.BracketReads),
                defineRuns,
                new List<LockedBlockRecord>(state.Blocks),
                string.Join("\n", state.SurvivingLines));
        }

        private static bool FactsEqual(AlignedLockedSource left, AlignedLockedSource right)
        {
            // A2.2: every era that aligns must give the same facts. The
            // era field itself is not a fact.
            return string.Equals(left.Suffix, right.Suffix, StringComparison.Ordinal)
                && string.Equals(left.SurvivingText, right.SurvivingText, StringComparison.Ordinal)
                && SamePairs(left.States, right.States)
                && SamePairs(left.RenamedNames, right.RenamedNames)
                && SamePairs(left.BakedLiterals, right.BakedLiterals)
                && SamePairs(left.EnumValues, right.EnumValues)
                && SamePairs(left.BracketReads, right.BracketReads)
                && SameRuns(left.DefineRuns, right.DefineRuns)
                && SameBlocks(left.Blocks, right.Blocks);
        }

        private static bool SameBlocks(
            IReadOnlyList<LockedBlockRecord> left,
            IReadOnlyList<LockedBlockRecord> right)
        {
            if (left.Count != right.Count)
            {
                return false;
            }

            for (var i = 0; i < left.Count; i++)
            {
                // The zero-and-zero marker of a record picks the strict
                // mode of the reproduction (A6.2). Two eras that disagree
                // on the marker do not agree on the facts, so the pair
                // refuses (A2.2 of the 2026-10-24 locked source alignment
                // spec).
                if (left[i].Kind != right[i].Kind
                    || left[i].Outcome != right[i].Outcome
                    || left[i].OriginalLine != right[i].OriginalLine
                    || left[i].ZeroAndZero != right[i].ZeroAndZero
                    || !string.Equals(left[i].ConditionOrKeyword, right[i].ConditionOrKeyword, StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }

        private static bool SamePairs<T>(
            IReadOnlyDictionary<string, T> left,
            IReadOnlyDictionary<string, T> right)
        {
            if (left.Count != right.Count)
            {
                return false;
            }

            foreach (var pair in left)
            {
                if (!right.TryGetValue(pair.Key, out var value)
                    || !EqualityComparer<T>.Default.Equals(pair.Value, value))
                {
                    return false;
                }
            }

            return true;
        }

        private static bool SameRuns(IReadOnlyList<IReadOnlyList<string>> left, IReadOnlyList<IReadOnlyList<string>> right)
        {
            if (left.Count != right.Count)
            {
                return false;
            }

            for (var i = 0; i < left.Count; i++)
            {
                if (left[i].Count != right[i].Count)
                {
                    return false;
                }

                for (var j = 0; j < left[i].Count; j++)
                {
                    if (left[i][j] != right[i][j])
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        // --- shared text helpers --------------------------------------

        private static bool TryPropertiesName(string line, out string name, out int nameStart)
        {
            name = null;
            nameStart = -1;
            var trimmed = line.TrimStart();
            var pos = 0;
            while (pos < trimmed.Length && trimmed[pos] == '[')
            {
                var close = trimmed.IndexOf(']', pos + 1);
                if (close < 0)
                {
                    return false;
                }

                pos = close + 1;
                while (pos < trimmed.Length && trimmed[pos] == ' ')
                {
                    pos++;
                }
            }

            var start = pos;
            while (pos < trimmed.Length && (char.IsLetterOrDigit(trimmed[pos]) || trimmed[pos] == '_'))
            {
                pos++;
            }

            if (pos == start)
            {
                return false;
            }

            name = trimmed.Substring(start, pos - start);
            nameStart = line.Length - trimmed.Length + start;
            return true;
        }

        private sealed class PropertiesScan
        {
            internal PropertiesScan(
                bool valid,
                int openingLine,
                int failureLine,
                List<int> windowIndices,
                List<PropertiesDeclaration> declarations)
            {
                Valid = valid;
                OpeningLine = openingLine;
                FailureLine = failureLine;
                WindowIndices = windowIndices;
                Declarations = declarations;
            }

            internal bool Valid { get; }

            /// <summary>The 1-based Properties opening line, or 0.</summary>
            internal int OpeningLine { get; }

            /// <summary>The 1-based line of the failing open state.</summary>
            internal int FailureLine { get; }

            internal List<int> WindowIndices { get; }

            internal List<PropertiesDeclaration> Declarations { get; }
        }

        /// <summary>
        /// One lexed declaration location inside the Properties window.
        /// The name keeps the original spelling for rename matching
        /// (LA3). Gamma marks a code context Gamma attribute before the
        /// name on the same line.
        /// </summary>
        private readonly struct PropertiesDeclaration
        {
            internal PropertiesDeclaration(int index, string name, int nameStart, bool gamma)
            {
                Index = index;
                Name = name;
                NameStart = nameStart;
                Gamma = gamma;
            }

            internal int Index { get; }

            internal string Name { get; }

            internal int NameStart { get; }

            internal bool Gamma { get; }
        }

        /// <summary>
        /// Runs one lexer over every line and returns the shared
        /// Properties scan (LA3). The quoted-string state and the
        /// block-comment state carry across physical lines. The line
        /// comment state ends at each newline. A backslash escapes the
        /// next character on the same line. A terminal backslash does
        /// not escape the first character of the next line, and the
        /// string stays open across the newline. The keyword and the
        /// structural opening brace are recognized only outside strings
        /// and comments, on the same line or on separate lines. The
        /// window closes only on the structural brace that returns the
        /// depth to zero, and the scan never reopens a closed window.
        /// Gamma attributes are read only outside strings and comments
        /// on actual declaration lines. An open string, comment, or
        /// block at the end of the input is malformed.
        /// </summary>
        private static PropertiesScan ScanProperties(IReadOnlyList<LineRef> lines)
        {
            var window = new List<int>();
            var declarations = new List<PropertiesDeclaration>();
            var inBlockComment = false;
            var inString = false;
            // 0 before the keyword, 1 after the keyword, 2 inside the
            // block, 3 after the structural close.
            var phase = 0;
            var depth = 0;
            var openingLine = 0;
            var stringLine = 0;
            var commentLine = 0;
            for (var i = 0; i < lines.Count; i++)
            {
                var text = lines[i].Text;
                var startsInCode = !inString && !inBlockComment;
                if (phase == 0 && startsInCode && FirstToken(text) == "Properties")
                {
                    phase = 1;
                    openingLine = lines[i].Number;
                }

                var depthBefore = depth;
                string declarationName = null;
                var declarationStart = -1;
                var hasDeclaration = phase == 2 && startsInCode
                    && TryPropertiesName(text, out declarationName, out declarationStart);
                var gammaIndex = -1;
                var j = 0;
                while (j < text.Length)
                {
                    if (inBlockComment)
                    {
                        if (text[j] == '*' && j + 1 < text.Length && text[j + 1] == '/')
                        {
                            inBlockComment = false;
                            j += 2;
                            continue;
                        }

                        j++;
                        continue;
                    }

                    var current = text[j];
                    if (inString)
                    {
                        if (current == '\\')
                        {
                            // The escape reaches only the next character
                            // on the same line. A terminal backslash
                            // stays string data (LA3).
                            j += 2;
                            continue;
                        }

                        if (current == '"')
                        {
                            inString = false;
                        }

                        j++;
                        continue;
                    }

                    if (current == '"')
                    {
                        inString = true;
                        stringLine = lines[i].Number;
                        j++;
                        continue;
                    }

                    if (current == '/' && j + 1 < text.Length && text[j + 1] == '/')
                    {
                        // The line comment ends at the newline, so the
                        // rest of the line is data for no rule.
                        break;
                    }

                    if (current == '/' && j + 1 < text.Length && text[j + 1] == '*')
                    {
                        inBlockComment = true;
                        commentLine = lines[i].Number;
                        j += 2;
                        continue;
                    }

                    if (phase == 2 && gammaIndex < 0 && current == '['
                        && j + 7 <= text.Length
                        && string.CompareOrdinal(text, j, "[Gamma]", 0, 7) == 0)
                    {
                        gammaIndex = j;
                    }

                    if (current == '{')
                    {
                        if (phase == 1)
                        {
                            phase = 2;
                            depth = depthBefore + 1;
                        }
                        else if (phase == 2)
                        {
                            depth++;
                        }
                    }
                    else if (current == '}' && phase == 2)
                    {
                        depth--;
                        if (depth == 0)
                        {
                            phase = 3;
                        }
                    }

                    j++;
                }

                if (depthBefore > 0)
                {
                    window.Add(i);
                }

                if (hasDeclaration)
                {
                    // The attribute must sit before the name, so a
                    // display string that only mentions the token does
                    // not count.
                    declarations.Add(new PropertiesDeclaration(
                        i,
                        declarationName,
                        declarationStart,
                        gammaIndex >= 0 && gammaIndex < declarationStart));
                }

                if (phase == 3)
                {
                    break;
                }
            }

            var malformed = phase == 1 || phase == 2 || inString || inBlockComment;
            if (!malformed)
            {
                return new PropertiesScan(true, openingLine, 0, window, declarations);
            }

            int failureLine;
            if (phase == 1 || phase == 2)
            {
                failureLine = openingLine > 0
                    ? openingLine
                    : lines.Count > 0 ? lines[lines.Count - 1].Number : 0;
            }
            else if (inString)
            {
                failureLine = stringLine;
            }
            else
            {
                failureLine = commentLine;
            }

            return new PropertiesScan(false, openingLine, failureLine, window, declarations);
        }

        private static void CollectIdentifiers(string line, ICollection<string> into)
        {
            var i = 0;
            while (i < line.Length)
            {
                // Y5 of the bundled locked original admission design: a run
                // starts at any word character, so a collected form is the
                // full maximal run. A digit-led literal stays one form. The
                // artifact filter drops it, so it never refuses a pair.
                if (IsWordChar(line[i]))
                {
                    var start = i;
                    while (i < line.Length && (char.IsLetterOrDigit(line[i]) || line[i] == '_'))
                    {
                        i++;
                    }

                    into.Add(line.Substring(start, i - start));
                    continue;
                }

                i++;
            }
        }

        private static List<string> BracketNamesOf(string text)
        {
            var names = new List<string>();
            var i = 0;
            while ((i = text.IndexOf('[', i)) >= 0)
            {
                var j = i + 1;
                while (j < text.Length && (char.IsLetterOrDigit(text[j]) || text[j] == '_'))
                {
                    j++;
                }

                if (j > i + 1 && j < text.Length && text[j] == ']')
                {
                    names.Add(text.Substring(i + 1, j - i - 1));
                }

                i = j;
            }

            return names;
        }

        private static void ScanOccurrences(string text, string name, List<HoleSpan> into)
        {
            var i = 0;
            while ((i = text.IndexOf(name, i, StringComparison.Ordinal)) >= 0)
            {
                var end = i + name.Length;
                var leftOk = i == 0 || !IsWordChar(text[i - 1]);
                var rightOk = end >= text.Length || !IsWordChar(text[end]);
                if (leftOk && rightOk)
                {
                    into.Add(new HoleSpan(i, end, name));
                }

                i = end;
            }
        }

        /// <summary>
        /// True when the line starts with an optional run of storage
        /// class keywords followed by a type keyword. This matches the
        /// declaration read of FindIntDeclared (fact 4). Any other
        /// first token is no declaration.
        /// </summary>
        private static bool IsDeclarationLine(string trimmedText)
        {
            var position = 0;
            while (position < trimmedText.Length)
            {
                var start = position;
                while (start < trimmedText.Length
                    && char.IsWhiteSpace(trimmedText[start]))
                {
                    start++;
                }

                var end = start;
                while (end < trimmedText.Length
                    && !char.IsWhiteSpace(trimmedText[end]))
                {
                    end++;
                }

                if (end == start)
                {
                    break;
                }

                var token = trimmedText.Substring(start, end - start);
                if (TypeKeywords.Contains(token))
                {
                    return true;
                }

                if (token != "uniform" && token != "static" && token != "const")
                {
                    return false;
                }

                position = end;
            }

            return false;
        }

        private static bool FollowsDeclarationPosition(string text, int end)
        {
            var i = end;
            while (i < text.Length && text[i] == ' ')
            {
                i++;
            }

            if (i >= text.Length)
            {
                return false;
            }

            var c = text[i];
            return c == ';' || c == '=' || c == ',' || c == ')' || c == ':';
        }

        private static string ApplyLockButtonDefault(string text)
        {
            if (!text.Contains("[ThryShaderOptimizerLockButton]"))
            {
                return text;
            }

            var eq = text.LastIndexOf('=');
            if (eq < 0)
            {
                return text;
            }

            // The lock button default becomes 1 (fact 13).
            return text.Substring(0, eq + 1) + " 1";
        }

        private static string ShaderNameOf(string text)
        {
            var open = text.IndexOf('"');
            var close = text.LastIndexOf('"');
            return text.Substring(open + 1, close - open - 1);
        }

        private static bool MatchesAt(string text, int pos, string candidate)
        {
            if (pos + candidate.Length > text.Length)
            {
                return false;
            }

            return string.CompareOrdinal(text, pos, candidate, 0, candidate.Length) == 0;
        }

        private static bool IsWordChar(char c)
        {
            return char.IsLetterOrDigit(c) || c == '_';
        }

        private static bool IsIdentifier(string text)
        {
            if (text.Length == 0 || (!char.IsLetter(text[0]) && text[0] != '_'))
            {
                return false;
            }

            foreach (var c in text)
            {
                if (!char.IsLetterOrDigit(c) && c != '_')
                {
                    return false;
                }
            }

            return true;
        }

        private static string FirstToken(string text)
        {
            var start = 0;
            while (start < text.Length && char.IsWhiteSpace(text[start]))
            {
                start++;
            }

            var end = start;
            while (end < text.Length && !char.IsWhiteSpace(text[end]) && text[end] != '{' && text[end] != '"')
            {
                end++;
            }

            return text.Substring(start, end - start);
        }

        // The declaration type keywords of fact 4. The closed list keeps
        // declaration lines out of the bake holes.
        private static readonly HashSet<string> TypeKeywords = BuildTypeKeywords();

        // The sampler entries of that one type keyword set (LA4 sampler
        // amendment). The field follows TypeKeywords, so the shared set
        // is already built when this array fills. The predicate compares
        // the text against these strings with no per call allocation.
        private static readonly string[] SamplerDeclarationKeywords =
            BuildSamplerDeclarationKeywords();

        private static string[] BuildSamplerDeclarationKeywords()
        {
            var found = new List<string>();
            foreach (var keyword in TypeKeywords)
            {
                if (keyword.StartsWith("sampler", StringComparison.Ordinal))
                {
                    found.Add(keyword);
                }
            }

            return found.ToArray();
        }

        private static HashSet<string> BuildTypeKeywords()
        {
            var set = new HashSet<string>(StringComparer.Ordinal)
            {
                "float", "half", "fixed", "int", "uint", "bool",
                "sampler", "sampler1D", "sampler2D", "sampler3D", "samplerCUBE",
                "sampler2D_float", "sampler2D_half", "sampler2D_array",
                "sampler3D_float", "sampler3D_half", "sampler_state"
            };
            foreach (var baseType in new[] { "float", "half", "fixed" })
            {
                for (var rows = 1; rows <= 4; rows++)
                {
                    set.Add(baseType + rows);
                    for (var columns = 1; columns <= 4; columns++)
                    {
                        set.Add(baseType + rows + "x" + columns);
                    }
                }
            }

            return set;
        }

        private enum MatchKind
        {
            None,
            Identifier,
            Literal
        }

        private enum LiteralShape
        {
            None,
            ScalarFloat,
            F0,
            Float4
        }

        // The end states of the tie catch-up probe (Y2 of the bundled
        // locked original admission design).
        private enum CatchUpProbeOutcome
        {
            Died,
            CaughtUp,
            ReachedFileEnd
        }

        private readonly struct LineRef
        {
            internal LineRef(string text, int number)
            {
                Text = text;
                Number = number;
            }

            internal string Text { get; }

            internal int Number { get; }
        }

        private readonly struct HoleSpan
        {
            internal HoleSpan(int start, int end, string name)
            {
                Start = start;
                End = end;
                Name = name;
            }

            internal int Start { get; }

            internal int End { get; }

            internal string Name { get; }
        }

        private readonly struct Seg
        {
            private Seg(bool isHole, bool isFree, string text, string holeName)
            {
                IsHole = isHole;
                IsFree = isFree;
                Text = text;
                HoleName = holeName;
            }

            internal static Seg Literal(string text)
            {
                return new Seg(false, false, text, null);
            }

            internal static Seg Hole(string holeName)
            {
                return new Seg(true, false, null, holeName);
            }

            internal static Seg FreeHole()
            {
                return new Seg(false, true, null, null);
            }

            internal bool IsHole { get; }

            internal bool IsFree { get; }

            internal string Text { get; }

            internal string HoleName { get; }
        }

        private sealed class RefusalException : Exception
        {
            internal RefusalException(string detail, int originalLine)
                : this(detail, originalLine, false)
            {
            }

            internal RefusalException(string detail, int originalLine, bool undecided)
                : base(detail)
            {
                Detail = detail;
                OriginalLine = originalLine;
                Undecided = undecided;
            }

            internal string Detail { get; }

            internal int OriginalLine { get; }

            /// <summary>
            /// True when the refusal says the text cannot decide an
            /// outcome. A hypothesis trial never swallows it, because an
            /// undecided nested block must refuse the whole alignment
            /// (A3.7).
            /// </summary>
            internal bool Undecided { get; }
        }

        /// <summary>
        /// The mutable state of one era walk. The walk is a plain forward
        /// pass over the original line list, so a later change can run it
        /// over a line range for block hypotheses (A3.7).
        /// </summary>
        private sealed class WalkState
        {
            internal WalkState(
                string originalText,
                IReadOnlyList<LineRef> originalLines,
                IReadOnlyList<LineRef> generatedLines,
                IReadOnlyList<LockedSourceProperty> properties,
                PoiyomiLockEra era,
                PoiyomiShaderGeneration generation,
                HashSet<int> originalPropertiesLines,
                HashSet<int> generatedPropertiesLines)
            {
                OriginalText = originalText;
                OriginalLines = originalLines;
                GeneratedLines = generatedLines;
                Era = era;
                Generation = generation;
                Declared = new Dictionary<string, LockedSourceProperty>(StringComparer.Ordinal);
                TextureNames = new HashSet<string>(StringComparer.Ordinal);
                DerivedOf = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var property in properties)
                {
                    Declared[property.Name] = property;
                    if (property.Type == ShaderPropertyType.Texture)
                    {
                        TextureNames.Add(property.Name);
                        DerivedOf[property.Name + "_ST"] = property.Name;
                        DerivedOf[property.Name + "_TexelSize"] = property.Name;
                    }
                }

                // LA4: the broad first declaration scan serves the two
                // historical eras only. The installed era prints from
                // the walked declaration format state, so it shares one
                // empty set and never runs the scan. The format map
                // itself is an installed era container, so the
                // historical states share one empty instance.
                IntDeclared = era == PoiyomiLockEra.Thry2743
                    ? EmptyDeclaredInts
                    : FindIntDeclared(originalLines, Declared);
                declarationTypes = era == PoiyomiLockEra.Thry2743
                    ? new Dictionary<string, string>(StringComparer.Ordinal)
                    : EmptyDeclarationTypes;
                renamedDecided = new Dictionary<string, bool>(StringComparer.Ordinal);
                renamedNames = new Dictionary<string, string>(StringComparer.Ordinal);
                matchKinds = new Dictionary<string, MatchKind>(StringComparer.Ordinal);
                literals = new Dictionary<string, string>(StringComparer.Ordinal);
                enumValues = new Dictionary<string, int>(StringComparer.Ordinal);
                bracketReads = new Dictionary<string, string>(StringComparer.Ordinal);
                defineRuns = new List<List<string>>();
                survivingLines = new List<string>();
                blocks = new List<LockedBlockRecord>();
                PropertiesLineSet = originalPropertiesLines;
                GeneratedPropertiesLineSet = generatedPropertiesLines;
                if (era == PoiyomiLockEra.Thry2743)
                {
                    // LA2 builds the guard proof inputs once per installed
                    // era input. Closure comes first, because an unproved
                    // input never reads the map. The results are
                    // immutable, so every trial clone shares them without
                    // a copy. The historical eras run no scan and keep no
                    // map.
                    GuardRetentionProved = HasProvedNonInliningIncludes(
                        originalLines, generation);
                    if (GuardRetentionProved)
                    {
                        PotentialPragmaIndex = BuildPotentialPragmaIndex(originalLines);
                    }
                }

                LookaheadRemaining = -1;
                GrowthBoundary = -1;
            }

            internal string OriginalText { get; }

            internal IReadOnlyList<LineRef> OriginalLines { get; }

            internal IReadOnlyList<LineRef> GeneratedLines { get; }

            internal PoiyomiLockEra Era { get; }

            /// <summary>
            /// The generation of the matched original row. A 10.0 branch
            /// of the walk keys on it (2026-12-18 Poiyomi 10.0 lock
            /// review, docs/decisions.md "Attestation").
            /// </summary>
            internal PoiyomiShaderGeneration Generation { get; }

            internal string Suffix { get; set; }

            internal Dictionary<string, LockedSourceProperty> Declared { get; }

            internal HashSet<string> TextureNames { get; }

            internal Dictionary<string, string> DerivedOf { get; }

            internal HashSet<string> IntDeclared { get; }

            /// <summary>
            /// The last observed declaration type per property of the
            /// installed era walk (LA4). The vendor keeps one per
            /// constant and prints from it, so the map follows the
            /// surviving walked declarations and every block trial
            /// clone owns a copy. The historical eras never read it.
            /// </summary>
            internal Dictionary<string, string> LastDeclarationTypes
            {
                get { return declarationTypes; }
            }

            /// <summary>The indices of the Properties block lines.</summary>
            internal HashSet<int> PropertiesLineSet { get; }

            /// <summary>
            /// The indices of the generated Properties block lines. Both
            /// sets come from one shared scan per side (LA3).
            /// </summary>
            internal HashSet<int> GeneratedPropertiesLineSet { get; }

            /// <summary>
            /// The earliest original line index per potential shader
            /// feature keyword. Built once for an installed era input
            /// with proved include closure and shared by every clone.
            /// Null for the historical eras and for an unproved input,
            /// which never read it (LA2).
            /// </summary>
            internal Dictionary<string, int> PotentialPragmaIndex { get; }

            /// <summary>
            /// True when every include of the input is a proved non
            /// inlining operand. False disables the guard retention proof
            /// for the whole input, even for an exempt keyword (LA2).
            /// </summary>
            internal bool GuardRetentionProved { get; }

            private Dictionary<string, string> declarationTypes;

            private Dictionary<string, bool> renamedDecided;

            internal Dictionary<string, bool> RenamedDecided
            {
                get { return renamedDecided; }
            }

            private Dictionary<string, string> renamedNames;

            internal Dictionary<string, string> RenamedNames
            {
                get { return renamedNames; }
            }

            private Dictionary<string, MatchKind> matchKinds;

            internal Dictionary<string, MatchKind> MatchKinds
            {
                get { return matchKinds; }
            }

            private Dictionary<string, string> literals;

            internal Dictionary<string, string> Literals
            {
                get { return literals; }
            }

            private Dictionary<string, int> enumValues;

            internal Dictionary<string, int> EnumValues
            {
                get { return enumValues; }
            }

            private Dictionary<string, string> bracketReads;

            internal Dictionary<string, string> BracketReads
            {
                get { return bracketReads; }
            }

            private List<List<string>> defineRuns;

            internal List<List<string>> DefineRuns
            {
                get { return defineRuns; }
            }

            internal List<string> OpenDefineRun { get; set; }

            // The surviving line list is shared between hypothesis clones
            // until one of them adds a line. Copy on write keeps the clone
            // cost flat for the big shader texts (A3.7).
            private List<string> survivingLines;

            private bool survivingLinesShared;

            internal List<string> SurvivingLines
            {
                get
                {
                    if (survivingLinesShared)
                    {
                        survivingLines = new List<string>(survivingLines);
                        survivingLinesShared = false;
                    }

                    return survivingLines;
                }
            }

            // The block record list shares the same copy on write rule.
            private List<LockedBlockRecord> blocks;

            private bool blocksShared;

            internal List<LockedBlockRecord> Blocks
            {
                get
                {
                    if (blocksShared)
                    {
                        blocks = new List<LockedBlockRecord>(blocks);
                        blocksShared = false;
                    }

                    return blocks;
                }
            }

            /// <summary>The index of the next unwalked original line.</summary>
            internal int OriginalIndex { get; set; }

            /// <summary>
            /// Remaining surviving lines of the active lookahead window.
            /// Negative when no window is active (A3.7).
            /// </summary>
            internal int LookaheadRemaining { get; set; }

            /// <summary>
            /// The index that bounds a lookahead walk. A nested block never
            /// judges lines whose survival the enclosing block decides.
            /// Negative when no boundary exists (A3.7).
            /// </summary>
            internal int GrowthBoundary { get; set; }

            internal int GenIndex { get; set; }

            internal int LastConsumedOriginalNumber { get; set; }

            internal bool InProgram { get; set; }

            /// <summary>
            /// Copies the walk state for one block hypothesis trial. The
            /// line lists and the property tables are immutable after the
            /// start, so the clone shares them. The mutable containers get
            /// fresh copies (A3.7).
            /// </summary>
            internal WalkState Clone()
            {
                var copy = (WalkState)MemberwiseClone();
                // LA4: the shared empty map of the historical eras
                // needs no copy, because only the installed era path
                // writes the map. An installed trial clone takes its
                // own copy, so the block adoption keeps trial facts
                // separate.
                copy.declarationTypes = ReferenceEquals(declarationTypes, EmptyDeclarationTypes)
                    ? EmptyDeclarationTypes
                    : new Dictionary<string, string>(declarationTypes, StringComparer.Ordinal);
                copy.renamedDecided = new Dictionary<string, bool>(renamedDecided, StringComparer.Ordinal);
                copy.renamedNames = new Dictionary<string, string>(renamedNames, StringComparer.Ordinal);
                copy.matchKinds = new Dictionary<string, MatchKind>(matchKinds, StringComparer.Ordinal);
                copy.literals = new Dictionary<string, string>(literals, StringComparer.Ordinal);
                copy.enumValues = new Dictionary<string, int>(enumValues, StringComparer.Ordinal);
                copy.bracketReads = new Dictionary<string, string>(bracketReads, StringComparer.Ordinal);
                copy.defineRuns = new List<List<string>>(defineRuns);
                copy.OpenDefineRun = OpenDefineRun == null ? null : new List<string>(OpenDefineRun);
                copy.survivingLines = survivingLines;
                copy.survivingLinesShared = true;
                survivingLinesShared = true;
                copy.blocks = blocks;
                copy.blocksShared = true;
                blocksShared = true;
                return copy;
            }

            /// <summary>
            /// Takes every mutable field from the winning hypothesis trial
            /// (A3.7).
            /// </summary>
            internal void AdoptFrom(WalkState winner)
            {
                declarationTypes = winner.declarationTypes;
                renamedDecided = winner.renamedDecided;
                renamedNames = winner.renamedNames;
                matchKinds = winner.matchKinds;
                literals = winner.literals;
                enumValues = winner.enumValues;
                bracketReads = winner.bracketReads;
                defineRuns = winner.defineRuns;
                OpenDefineRun = winner.OpenDefineRun;
                survivingLines = winner.survivingLines;
                survivingLinesShared = winner.survivingLinesShared;
                blocks = winner.blocks;
                blocksShared = winner.blocksShared;
                OriginalIndex = winner.OriginalIndex;
                LookaheadRemaining = winner.LookaheadRemaining;
                GenIndex = winner.GenIndex;
                LastConsumedOriginalNumber = winner.LastConsumedOriginalNumber;
                InProgram = winner.InProgram;
            }

            internal bool IsTexture(string name)
            {
                return TextureNames.Contains(name);
            }

            internal void DecideNotRenamed(string property)
            {
                RenamedDecided[property] = false;
            }

            internal void DecideRenamed(string property)
            {
                RenamedDecided[property] = true;
                RenamedNames[property] = property + Suffix;
                if (IsTexture(property))
                {
                    // Fact 7 renames the derived texture names with the
                    // suffix before their tail.
                    RenamedNames[property + "_ST"] = property + Suffix + "_ST";
                    RenamedNames[property + "_TexelSize"] = property + Suffix + "_TexelSize";
                }
            }

            internal void MarkUse(string name, MatchKind kind, string literal, int originalNumber)
            {
                if (!MatchKinds.TryGetValue(name, out var existing))
                {
                    MatchKinds[name] = kind;
                    if (kind == MatchKind.Literal)
                    {
                        Literals[name] = literal;
                    }

                    return;
                }

                if (existing == kind)
                {
                    if (kind == MatchKind.Literal && Literals[name] != literal)
                    {
                        throw new RefusalException(TwoLiteralsDetail, originalNumber);
                    }

                    return;
                }

                throw new RefusalException(MixedUsesDetail, originalNumber);
            }

            internal LockedPropertyState StateOf(string name)
            {
                if (RenamedNames.ContainsKey(name))
                {
                    return LockedPropertyState.Renamed;
                }

                if (MatchKinds.TryGetValue(name, out var kind))
                {
                    if (kind == MatchKind.Literal)
                    {
                        return LockedPropertyState.Baked;
                    }

                    if (kind == MatchKind.Identifier)
                    {
                        return LockedPropertyState.Live;
                    }
                }

                return LockedPropertyState.Unused;
            }

            internal List<string> UndecidedNames()
            {
                // A property that decided against the rename still takes
                // identifier and literal holes. Only a decided renamed
                // property leaves the hole set, because the line rename
                // already rewrote its occurrences.
                var names = new List<string>();
                foreach (var property in Declared.Keys)
                {
                    if (!(RenamedDecided.TryGetValue(property, out var decided) && decided))
                    {
                        names.Add(property);
                    }
                }

                foreach (var derived in DerivedOf.Keys)
                {
                    var texture = DerivedOf[derived];
                    if (!(RenamedDecided.TryGetValue(texture, out var textureDecided) && textureDecided))
                    {
                        names.Add(derived);
                    }
                }

                names.Sort((a, b) => b.Length.CompareTo(a.Length));
                return names;
            }

            internal void FlushDefineRun()
            {
                if (OpenDefineRun == null)
                {
                    return;
                }

                DefineRuns.Add(OpenDefineRun);
                OpenDefineRun = null;
            }

            private static HashSet<string> FindIntDeclared(
                IReadOnlyList<LineRef> lines,
                Dictionary<string, LockedSourceProperty> declared)
            {
                var result = new HashSet<string>(StringComparer.Ordinal);
                var inProgram = false;
                foreach (var line in lines)
                {
                    var trimmed = line.Text.Trim();
                    if (trimmed == "CGPROGRAM" || trimmed == "CGINCLUDE")
                    {
                        inProgram = true;
                        continue;
                    }

                    if (trimmed == "ENDCG")
                    {
                        inProgram = false;
                        continue;
                    }

                    if (!inProgram)
                    {
                        continue;
                    }

                    var tokens = trimmed.Split(SpaceSeparators, System.StringSplitOptions.RemoveEmptyEntries);
                    var index = 0;
                    while (index < tokens.Length
                        && (tokens[index] == "uniform" || tokens[index] == "static" || tokens[index] == "const"))
                    {
                        index++;
                    }

                    if (index + 1 >= tokens.Length || tokens[index] != "int")
                    {
                        continue;
                    }

                    var second = tokens[index + 1].TrimEnd(';', ',', '=', '[', ']');
                    if (declared.ContainsKey(second))
                    {
                        result.Add(second);
                    }
                }

                return result;
            }

            private static readonly char[] SpaceSeparators = { ' ', '\t' };
        }
    }
}
