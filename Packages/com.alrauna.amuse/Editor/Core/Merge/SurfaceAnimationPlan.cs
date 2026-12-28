using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Core.Merge
{
    internal enum SurfaceAnimationRefusal
    {
        None, UnknownWriter, MaskedLayer, DefaultMismatch, UnsupportedProperty, SpecialMotion, SlotClosure,
        StateMismatch, BindingCollision, ResourceLimit, SourceClip
    }

    internal enum SurfaceWriter { Uniform, PerSource, Static }

    internal sealed class SurfaceDriver
    {
        internal readonly ParameterField Field;
        internal readonly int Renderer, Index, Components;
        internal readonly Vector4 Default;
        internal readonly string ShaderType;
        internal string Name => "_AmuseDrive" + Index;
        internal SurfaceDriver(ParameterField field, int renderer, int index, Vector4 value, string type, int components)
        {
            Field = field;
            Renderer = renderer;
            Index = index;
            Default = value;
            ShaderType = type;
            Components = components;
        }
    }

    internal sealed class SurfaceAnimationPlan
    {
        internal readonly IReadOnlyList<SurfaceDriver> Drivers;
        internal readonly IReadOnlyList<string> Shared;
        internal readonly IReadOnlyList<int> PartRenderers;
        internal readonly IReadOnlyList<int> Orders;
        internal readonly int TupleCount;
        internal readonly bool OutlineGate;
        internal bool Independent => Drivers.Count != 0;
        internal readonly string Shape;

        internal SurfaceAnimationPlan(IEnumerable<SurfaceDriver> drivers, IEnumerable<string> shared, int[] renderers, int[] orders, int tuples, bool gate = false)
        {
            Drivers = Array.AsReadOnly(drivers.ToArray());
            Shared = Array.AsReadOnly(shared.ToArray());
            PartRenderers = Array.AsReadOnly(renderers);
            Orders = Array.AsReadOnly(orders);
            TupleCount = tuples;
            OutlineGate = gate;
            Shape = string.Join(";", Drivers.Select(d => d.Field.Name + ":" + d.ShaderType + ":" + d.Components + ":" +
                string.Join(",", Enumerable.Range(0, renderers.Length).Where(i => renderers[i] == d.Renderer))));
        }

        internal SurfaceDriver Driver(int renderer, string property) => Drivers.FirstOrDefault(d => d.Renderer == renderer && d.Field.Name == property);
        internal bool Driven(string property) => Shared.Contains(property) || Drivers.Any(d => d.Field.Name == property);
        internal SurfaceWriter Writer(int renderer, string property)
        {
            if (Shared.Contains(property)) return SurfaceWriter.Uniform;
            return Driver(renderer, property)?.Components > 0 ? SurfaceWriter.PerSource : SurfaceWriter.Static;
        }
        internal static bool Fits(int tuples, int parts, int controls) => tuples > 0 && tuples <= 32 && parts >= 2 && parts <= 32 && controls <= 32;
    }
}
