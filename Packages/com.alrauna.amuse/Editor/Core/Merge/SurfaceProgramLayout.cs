using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Alrauna.Amuse.Editor.Core.Atlas;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Core.Merge
{
    // Geometry addresses a part, not a settings row. Different image tuples can read the same row.
    internal sealed class SurfaceProgramLayout
    {
        internal readonly SurfaceImageRole? ArrayRole;
        internal readonly ParameterLayout Table;
        internal readonly ParameterAddress Address;
        internal readonly int Quality;
        internal readonly IReadOnlyDictionary<int, int> PartByOrder;
        internal readonly IReadOnlyList<int> RegionParts, SettingsRows;
        internal readonly IReadOnlyList<Vector4> Inverses;
        internal readonly IReadOnlyList<SurfaceImageRole> Routes;
        internal readonly IReadOnlyDictionary<SurfaceImageRole, IReadOnlyList<int>> Samples;
        internal readonly IReadOnlyDictionary<SurfaceImageRole, IReadOnlyList<int>> SampleByPart;
        internal readonly string ProgramKey;
        internal readonly SurfaceAnimationPlan Animation;
        internal readonly IReadOnlyList<bool> Outlines;
        internal bool Outlined => Outlines.Count != 0;
        internal bool MixedOutline => Animation?.OutlineGate == true || Outlined && Outlines.Contains(false) && Outlines.Contains(true);
        internal int FirstOutlined => Enumerable.Range(0, Outlines.Count).FirstOrDefault(i => Outlines[i]);
        internal int Parts => Inverses.Count;
        internal bool SeparateRows => Table != null && SettingsRows.Count != 0;

        internal SurfaceProgramLayout(ParameterLayout table)
            : this(table, table.Address, table.Quality, string.Empty, table.RowByOrder.Keys.ToArray(), null,
                table.RegionRows, Array.Empty<Vector4>()) { }

        internal SurfaceProgramLayout(ParameterLayout table, ParameterAddress address, int quality, string features,
            IReadOnlyList<int> orders, SurfaceImages images, IReadOnlyList<int> regions, Vector4[] inverses, bool[] outlines = null,
            SurfaceAnimationPlan animation = null, int tuple = 0, SurfaceImageRole? arrayRole = null)
        {
            ArrayRole = arrayRole;
            Animation = animation;
            Table = table;
            Address = address;
            Quality = quality;
            Routes = Array.AsReadOnly(images?.Bindings.Where(b => b.Mode == SurfaceImageMode.Routed)
                .Select(b => b.Role).Distinct().OrderBy(r => r).ToArray() ?? Array.Empty<SurfaceImageRole>());
            Inverses = Array.AsReadOnly(inverses);
            var parts = new Dictionary<int, int>();
            Outlines = Array.AsReadOnly(outlines ?? Array.Empty<bool>());
            bool separate = table == null || Routes.Count != 0 || MixedOutline || animation != null;
            for (int k = 0; k < orders.Count; k++) parts.Add(orders[k], separate ? k : table.Rows[k]);
            PartByOrder = new ReadOnlyDictionary<int, int>(parts);
            RegionParts = separate ? Array.AsReadOnly(regions.ToArray()) : table.RegionRows;
            SettingsRows = separate && table != null ? Array.AsReadOnly(table.Rows.Skip(tuple * orders.Count).Take(orders.Count).ToArray()) : Array.Empty<int>();
            var samples = new Dictionary<SurfaceImageRole, IReadOnlyList<int>>();
            var assignments = new Dictionary<SurfaceImageRole, IReadOnlyList<int>>();
            foreach (var role in Routes)
            {
                var unique = new List<int>();
                var indices = new int[orders.Count];
                var inventory = images.Bindings.Where(b => b.Role == role).ToDictionary(b => b.Order);
                var keys = new Dictionary<(int, Vector4, Vector4, Evidence.AtlasSamplerFacts), int>();
                for (int i = 0; i < orders.Count; i++)
                {
                    var b = inventory[orders[i]];
                    var key = (b.SourceId, b.Transform, inverses[i], b.Sampler);
                    if (!keys.TryGetValue(key, out int index))
                    {
                        index = unique.Count;
                        unique.Add(i);
                        keys.Add(key, index);
                    }
                    indices[i] = index;
                }
                samples.Add(role, unique.AsReadOnly());
                assignments.Add(role, Array.AsReadOnly(indices));
            }
            Samples = new ReadOnlyDictionary<SurfaceImageRole, IReadOnlyList<int>>(samples);
            SampleByPart = new ReadOnlyDictionary<SurfaceImageRole, IReadOnlyList<int>>(assignments);
            ProgramKey = (arrayRole.HasValue ? "array:" + arrayRole + ":" : "") + (table?.ProgramKey ?? features) + ":" + address + ":" + RegionParts.Count + ":" +
                animation?.Shape + ":" + MixedOutline + ":" + (separate ? Parts : 0) + ":" + string.Join(",", Routes.Select(r => r + ":" + string.Join("-", Samples[r])));
        }
    }
}
