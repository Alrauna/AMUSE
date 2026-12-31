using System;
using System.Collections.Generic;
using static Alrauna.Amuse.Editor.Core.Merge.CompilerCost;

namespace Alrauna.Amuse.Editor.Core.Merge
{
    internal sealed class CompilerRecipe
    {
        internal readonly string Id;
        internal readonly CompilerDelta Delta;
        internal readonly int Slots, Changed;
        internal readonly bool Compromise, Specialized;
        internal readonly StackEffect Effect;
        internal readonly IReadOnlyList<string> Operations;
        internal CompilerRecipe(string id, CompilerDelta delta, int slots, int changed = 0, bool compromise = false,
            string[] operations = null, StackEffect effect = StackEffect.Independent, bool specialized = false)
        {
            Id = id;
            Delta = delta;
            Slots = slots;
            Changed = changed;
            Compromise = compromise;
            Effect = effect;
            Specialized = specialized;
            Operations = operations == null ? Array.Empty<string>() : Array.AsReadOnly(operations);
        }
    }

    internal readonly struct CompilerPolicy
    {
        internal const string Invalid = "Choose valid priorities and nonnegative limits.";
        private static readonly string[] Orders = { "CGM", "CMG", "GCM", "GMC", "MCG", "MGC" };
        private readonly CompilerCost limits;
        private readonly int priority, order;
        internal readonly int Goal;
        internal CompilerPolicy(int goal, int priority = 0, int order = 0, long[] allowances = null)
        {
            Goal = goal;
            this.priority = priority;
            this.order = order;
            limits = allowances == null ? default : new CompilerCost(allowances);
        }
        internal bool Valid
        {
            get
            {
                if (priority < 0 || priority > 4 || order < 0 || order >= Orders.Length) return false;
                for (Metric m = 0; m < Metric.Count; m++) if (limits[m] < 0) return false;
                return true;
            }
        }
        internal CompilerPolicy WithPriority(int p) => new CompilerPolicy(Goal, p, order, limits.Copy());
        internal long Limit(Metric m) => limits[m];
        internal (string Reason, long Violations) Assess(CompilerDelta delta, bool approved)
        {
            string first = null;
            long issues = 0;
            for (Metric m = 0; m < Metric.Peak; m++)
            {
                if ((delta.Known & Bit(m)) == 0)
                    first ??= m == Metric.Exposure ? "Streaming cost unknown." : $"Cannot compare {m}.";
                else if (m == Metric.Exposure && delta[m] > 0 && !approved)
                    first ??= "Review the streaming change.";
                else if (delta[m] > limits[m])
                    first ??= m switch
                    {
                        Metric.Mesh => "Mesh memory increases.",
                        Metric.Textures or Metric.Resident => "Texture memory increases.",
                        _ => $"{m} exceeds the allowed increase."
                    };
                else continue;
                issues |= Bit(m);
            }
            return (first, issues);
        }

        internal int Compare(CompilerRecipe a, CompilerRecipe b)
        {
            int cmp = Goal > 0 ? Math.Max(0, a.Slots - Goal).CompareTo(Math.Max(0, b.Slots - Goal)) : 0;
            if (cmp == 0 && priority == 0)
            {
                var x = Balance(a.Delta);
                var y = Balance(b.Delta);
                cmp = y.wins.CompareTo(x.wins);
                if (cmp == 0) cmp = x.losses.CompareTo(y.losses);
            }
            foreach (char group in Orders[priority switch { 2 => 2, 3 => 5, 4 => order, _ => 0 }])
            {
                if (cmp != 0) return cmp;
                var (start, end) = Range(group);
                for (var m = start; m < end && cmp == 0; m++)
                {
                    if (m == Metric.Textures)
                        cmp = checked(a.Delta[m] + a.Delta[Metric.Mesh]).CompareTo(checked(b.Delta[m] + b.Delta[Metric.Mesh]));
                    if (cmp == 0) cmp = a.Delta[m].CompareTo(b.Delta[m]);
                }
            }
            if (cmp == 0 && Goal == 0) cmp = a.Slots.CompareTo(b.Slots);
            if (cmp == 0) cmp = a.Compromise.CompareTo(b.Compromise);
            if (cmp == 0) cmp = (b.Id == "unchanged").CompareTo(a.Id == "unchanged");
            if (cmp == 0) cmp = a.Changed.CompareTo(b.Changed);
            return cmp == 0 ? string.CompareOrdinal(a.Id, b.Id) : cmp;
        }

        private static (Metric start, Metric end) Range(char group) => group switch
        {
            'C' => (Metric.Submissions, Metric.Reads),
            'G' => (Metric.Reads, Metric.Exposure),
            _ => (Metric.Exposure, Metric.Peak)
        };

        private static (int wins, int losses) Balance(CompilerDelta delta)
        {
            int wins = 0, losses = 0;
            foreach (var group in "CGM")
            {
                var (start, end) = Range(group);
                bool win = false, loss = false;
                for (var m = start; m < end; m++)
                {
                    win |= delta[m] < 0;
                    loss |= delta[m] > 0;
                }
                if (loss) losses++;
                else if (win) wins++;
            }
            return (wins, losses);
        }
    }
}
