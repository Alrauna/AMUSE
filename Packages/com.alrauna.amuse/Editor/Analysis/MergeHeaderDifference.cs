using System;
using System.Collections.Generic;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Host;

namespace Alrauna.Amuse.Editor.Analysis
{
    /// <summary>
    /// Reads the header difference that refuses a use of
    /// <see cref="MergeGroupPlanner"/> that joins no group.
    /// </summary>
    internal static class MergeHeaderDifference
    {
        /// <summary>
        /// The refusal of a use whose header differs from the header of
        /// <paramref name="other"/>: the first fact line that differs
        /// decides the cause, and the detail names the exact value.
        /// </summary>
        internal static (int, MergeUseRefusal, string) HeaderRefusal(
            int index,
            CapturedMergeUse use,
            CapturedMergeUse other)
        {
            var mine = HeaderLines(use.HeaderKey);
            var theirs = HeaderLines(other.HeaderKey);
            var slot = " Slot " + MergeGroupPlanner.Text(other.SlotIndex) + " differs.";
            foreach (var (name, value) in mine)
            {
                var otherValue = ValueOfLine(theirs, name);
                if (string.Equals(value, otherValue, StringComparison.Ordinal))
                {
                    continue;
                }

                switch (name)
                {
                    case "keywords":
                        return (index, MergeUseRefusal.KeywordsDiffer,
                            "The keyword '" + FirstTokenDifference(value, otherValue, ' ') +
                            "' is on in only one of the slots." + slot);
                    case "passes":
                        return (index, MergeUseRefusal.PassStateDiffers,
                            "The pass '" + TokenName(FirstTokenDifference(value, otherValue, ' ')) +
                            "' is on in only one of the slots." + slot);
                    case "state":
                        return (index, MergeUseRefusal.RenderStateDiffers,
                            "The render state property '" +
                            TokenName(FirstTokenDifference(value, otherValue, ' ')) +
                            "' differs." + slot);
                    case "queue":
                        return (index, MergeUseRefusal.RenderStateDiffers,
                            "The render queue " + value + " differs." + slot);
                    case "fallback":
                        return (index, MergeUseRefusal.RenderStateDiffers,
                            "The VRChat fallback tag '" + value + "' differs." + slot);
                    case "instancing":
                        return (index, MergeUseRefusal.RenderStateDiffers,
                            "GPU instancing differs." + slot);
                    case "row":
                        return (index, MergeUseRefusal.RenderStateDiffers,
                            "The shader '" + value + "' differs." + slot);
                }
            }

            return (index, MergeUseRefusal.RenderStateDiffers,
                "The render state differs." + slot);
        }

        /// <summary>The "name=value" lines of a header, in order.</summary>
        private static List<(string Name, string Value)> HeaderLines(string header)
        {
            var lines = new List<(string Name, string Value)>();
            foreach (var line in header.Split('\n'))
            {
                var equals = line.IndexOf('=');
                if (equals > 0)
                {
                    lines.Add((line.Substring(0, equals), line.Substring(equals + 1)));
                }
            }

            return lines;
        }

        private static string ValueOfLine(
            List<(string Name, string Value)> lines, string name)
        {
            foreach (var line in lines)
            {
                if (string.Equals(line.Name, name, StringComparison.Ordinal))
                {
                    return line.Value;
                }
            }

            return null;
        }

        /// <summary>The value of one fact line of a header, or null.</summary>
        internal static string HeaderValue(string header, string name)
        {
            return ValueOfLine(HeaderLines(header), name);
        }

        /// <summary>
        /// The first token of <paramref name="value"/> that the other
        /// value lacks, or else the first token the other value has
        /// alone.
        /// </summary>
        internal static string FirstTokenDifference(
            string value, string otherValue, char separator)
        {
            var mine = value.Split(new[] { separator }, StringSplitOptions.RemoveEmptyEntries);
            var theirs = (otherValue ?? string.Empty).Split(
                new[] { separator }, StringSplitOptions.RemoveEmptyEntries);
            var theirSet = new HashSet<string>(theirs, StringComparer.Ordinal);
            foreach (var token in mine)
            {
                if (!theirSet.Contains(token))
                {
                    return token;
                }
            }

            var mySet = new HashSet<string>(mine, StringComparer.Ordinal);
            foreach (var token in theirs)
            {
                if (!mySet.Contains(token))
                {
                    return token;
                }
            }

            return string.Empty;
        }

        /// <summary>The name part of a "name:value" token.</summary>
        private static string TokenName(string token)
        {
            var colon = token.IndexOf(':');
            return colon < 0 ? token : token.Substring(0, colon);
        }
    }
}
