using System;
using System.Globalization;
using System.Linq;
using System.Text;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.Semantics.LilToon;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Host
{
    internal sealed partial class NativePlan
    {
        // Do not retain the plan (in particular its pixel buffers) for the inspector.
        internal (Renderer Renderer, int Slot, Material Material)[] ChangedSlots()
        {
            if (keys.Count == 0) return Array.Empty<(Renderer, int, Material)>();
            var result = new (Renderer, int, Material)[keys.Count];
            int next = 0;
            foreach (var group in groups)
            foreach (int index in group.Indices)
            {
                var use = sources[index];
                result[next++] = (use.Renderer, use.SlotIndex, use.Material);
            }
            return result;
        }

        private static string Slot(MergeUseOutcome use) => use.Renderer.name + " slot " + use.SlotIndex;

        private static bool CreatesMaterial(Candidate group) => group.Action != NativeAction.None ||
            group.Cost > 0 || group.Scalar != null || group.Inputs != null;

        private string Describe(Candidate group, long added)
        {
            var first = group.Indices[0];
            var material = Source(group.Reuse != null ? group.ReuseIndex : first);
            var report = new StringBuilder();
            var streamingLoss = group.Bakes != null && group.Bakes.Any(b => b.Streaming);
            if (group.Error > 0 || streamingLoss || group.Bakes != null && group.Bakes.Any(b => b.Transform != NativeTransform.Fold) ||
                group.Action == NativeAction.Parameter ||
                group.Action == NativeAction.Fold || group.Action == NativeAction.Backlight || group.Action == NativeAction.Layer)
                report.Append("Review: ");
            foreach (var part in group.Indices.GroupBy(i => sources[i].Renderer))
                report.Append(part.Key.name).Append(part.Count() == 1 ? " slot " : " slots ")
                    .AppendJoin(", ", part.Select(i => sources[i].SlotIndex)).Append(". ");
            if (group.Indices.Count > 1) report.Append(group.Indices.Count).Append(" slots share one stock material. ");
            var materialName = string.IsNullOrEmpty(material.name) ? material.shader.name : material.name;
            report.Append(CreatesMaterial(group) ? "Create " + materialName + " (AMUSE). " : "Reuse " + materialName + ". ");
            if (group.Action != NativeAction.None) report.Append(DescribeAction(group));
            if (!string.IsNullOrEmpty(group.Ignored)) report.Append("Inactive inputs: ").Append(group.Ignored).Append(".");
            if (group.Scalar != null) Range(group.Scalar, i => Source(group.Indices[i]).GetFloat(group.Scalar), group.Value);
            if (group.Inputs != null)
            {
                var response = group.Response;
                report.Append(" Normalize");
                if (response.IsTint)
                {
                    report.Append(' ').Append(response.Property).Append(response.Tint.maxColorComponent > 1 ? " (HDR): " : " (display): ");
                    report.AppendJoin(", ", group.Inputs.Select(input => input.Tint).Distinct().Select(ColorText));
                    report.Append(" becomes ").Append(ColorText(response.Tint)).Append('.');
                }
                else Range(response.Property, i => group.Inputs[i].Value, response.Value);
                if (response.Metric == NativeMetric.Roughness)
                    Range("Effective roughness", i => LilToonNative.Roughness(group.Inputs[i].Value), LilToonNative.Roughness(response.Value));
                if (response.Metric == NativeMetric.Normal)
                    report.AppendFormat(CultureInfo.InvariantCulture, " Maximum decoded angle: {0:G5} degrees.",
                        group.Inputs.Max(input => input.AngleTo(response)));
                if (response.RemovesMask && group.Inputs.Any(input => input.HasMap))
                    report.Append(" Replace uniform ").Append(NativeResponse.Mask).Append(" with its effective strength.");
            }
            if (group.Bakes != null)
            {
                report.Append(" Fold ").Append(group.Multiplier).Append(" into ").Append(group.Map).Append(". ")
                    .AppendJoin(", ", group.Bakes.Select(b => b.Origin).Distinct()).Append(" input. ")
                    .AppendJoin(", ", group.Bakes.Select(b => b.Transform).Distinct()).Append('.');
                if (!group.Mask)
                {
                    report.Append(" Tint: ").AppendJoin(", ", group.Indices.Select(i => Source(i).GetColor(group.Multiplier))
                        .Distinct().Select(ColorText)).Append(" becomes white RGB. Alpha stays unchanged.");
                }
                if (streamingLoss) report.Append(" Streaming loss allowed. The output does not stream.");
            }
            if (group.Action == NativeAction.Parameter || group.Bakes != null && group.Mask)
                Range(group.Multiplier, i => Source(group.Indices[i]).GetFloat(group.Multiplier),
                    group.Action == NativeAction.Parameter ? group.Value : 1);
            if (group.Pixels != null)
            {
                var image = group.Pixels.Layout.Image;
                report.Append(group.Reuse != null ? " Reuse " + group.Reuse.name :
                    (added == 0 ? " Share AMUSE " : " Generate AMUSE ") + group.Map);
                report.Append(": ").Append(image.Width).Append('x').Append(image.Height).Append(' ').Append(image.Format)
                    .Append(", mip levels: ").Append(image.Mips).Append(". Adds ").Append(added).Append(" bytes including mips.");
            }
            if (group.Error > 0) report.Append(" Maximum cumulative budget used: ")
                .Append(group.Error.ToString("P2", CultureInfo.InvariantCulture)).Append('.');
            report.Append(practicalStudy ? " Practical fallback study only." : " Strict fallback preserved.");
            return report.ToString();

            void Range(string label, Func<int, double> value, double output)
            {
                double low = value(0), high = low;
                for (int i = 1; i < group.Indices.Count; i++)
                {
                    var v = value(i);
                    low = Math.Min(low, v);
                    high = Math.Max(high, v);
                }
                report.AppendFormat(CultureInfo.InvariantCulture,
                    " {0}: {1:G9} to {2:G9} becomes {3:G9}. Maximum change: {4:G9}.",
                    label, low, high, output, Math.Max(Math.Abs(low - output), Math.Abs(high - output)));
            }
        }

        private static string ColorText(Color color) => color.ToString("R", CultureInfo.InvariantCulture);
    }
}
