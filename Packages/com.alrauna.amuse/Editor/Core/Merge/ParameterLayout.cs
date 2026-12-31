using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Core.Merge
{
    internal enum ParameterAddress { AtlasRegion, Uv0Z }
    internal enum ParameterEncoding { Unorm8, Half, Float }
    internal enum ParameterKind { Scalar, Color, Gain }
    internal enum ParameterRefusal
    {
        None, UnsupportedInput, IncompatibleFeature, Fallback, Address, Precision, ReadLimit,
        ParameterBudget, Storage, Program
    }

    [Flags]
    internal enum ParameterGain { None = 0, Backlight = 1, RimShade = 2 }

    internal readonly struct ParameterField
    {
        internal readonly string Name;
        internal readonly ParameterKind Kind;
        internal readonly float Min, Max;
        internal readonly bool Gamma, Hdr;
        internal readonly ParameterGain Feature;
        internal int Mask => Kind == ParameterKind.Color ? 7 : 1;

        internal ParameterField(string name, ParameterKind kind = ParameterKind.Scalar,
            float min = 0, float max = 1, bool gamma = false, bool hdr = false,
            ParameterGain feature = ParameterGain.None)
        {
            Name = name;
            Kind = kind;
            Min = min;
            Max = max;
            Gamma = gamma;
            Hdr = hdr;
            Feature = feature;
        }
    }

    internal readonly struct ParameterValue
    {
        internal readonly ParameterField Field;
        internal readonly Vector4 Value, Raw;
        internal ParameterValue(ParameterField field, Vector4 value, Vector4? raw = null)
        {
            Field = field;
            Value = value;
            Raw = raw ?? value;
        }
    }

    internal readonly struct ParameterLane
    {
        internal readonly ParameterField Field;
        internal readonly int Channel;
        internal readonly float Min, Max;
        internal ParameterLane(ParameterField field, int channel, float min, float max)
        {
            Field = field;
            Channel = channel;
            Min = min;
            Max = max;
        }
    }

    // A row belongs to a tuple, not a texture or material identity. Only the program
    // shape is specialized. Values and region geometry never enter shader text.
    internal sealed class ParameterLayout
    {
        internal IReadOnlyList<ParameterLane> Lanes { get; }
        internal IReadOnlyList<int> Rows { get; }
        internal IReadOnlyDictionary<int, int> RowByOrder { get; }
        internal IReadOnlyList<int> RegionRows { get; }
        internal IReadOnlyList<byte> Payload { get; }
        internal IReadOnlyList<string> Fallback { get; }
        internal ParameterAddress Address { get; }
        internal ParameterEncoding Encoding { get; }
        internal int Quality { get; }
        internal int Width => (Lanes.Count + 3) / 4;
        internal int Height { get; }
        internal double Error { get; }
        internal double ColorError { get; }
        internal double Limit { get; }
        internal double ColorLimit { get; }
        internal string ProgramKey { get; }

        internal ParameterLayout(List<ParameterLane> lanes, int[] rows, byte[] bytes, ParameterEncoding encoding,
            int quality, double limit, double colorLimit, double error, double colorError)
        {
            Lanes = Array.AsReadOnly(lanes.ToArray());
            Rows = Array.AsReadOnly((int[])rows.Clone());
            Height = rows.Max() + 1;
            Payload = Array.AsReadOnly((byte[])bytes.Clone());
            Encoding = encoding;
            Quality = quality;
            Error = error;
            ColorError = colorError;
            Limit = limit;
            ColorLimit = colorLimit;
            Fallback = Array.Empty<string>();
            RegionRows = Array.Empty<int>();
            Address = ParameterAddress.Uv0Z;
            RowByOrder = Index(Enumerable.Range(0, rows.Length).ToArray());
            ProgramKey = encoding + ":" + string.Join(",", lanes.Select(l => l.Field.Name + "." + l.Channel + "/" + l.Field.Kind));
        }

        private IReadOnlyDictionary<int, int> Index(IReadOnlyList<int> orders)
        {
            if (orders.Count != Rows.Count) throw new ArgumentException(nameof(orders));
            var index = new Dictionary<int, int>(orders.Count);
            for (int i = 0; i < orders.Count; i++) index.Add(orders[i], Rows[i]);
            return new ReadOnlyDictionary<int, int>(index);
        }

        private ParameterLayout(ParameterLayout packed, ParameterAddress address, IReadOnlyList<int> orders,
            IReadOnlyList<int> regions, string specialization, IEnumerable<string> fallback)
        {
            Lanes = packed.Lanes;
            Rows = packed.Rows;
            Height = packed.Height;
            Payload = packed.Payload;
            Encoding = packed.Encoding;
            Quality = packed.Quality;
            Error = packed.Error;
            ColorError = packed.ColorError;
            Limit = packed.Limit;
            ColorLimit = packed.ColorLimit;
            Address = address;
            RowByOrder = Index(orders);
            RegionRows = Array.AsReadOnly(regions.ToArray());
            Fallback = fallback == null ? Array.Empty<string>() : Array.AsReadOnly(fallback.ToArray());
            if (regions.Any(r => r < 0 || r >= Height) || (address == ParameterAddress.AtlasRegion
                    ? regions.Count < 2 || regions.Count > 8 : regions.Count != 0))
                throw new ArgumentException(nameof(regions));
            ProgramKey = specialization + ":" + address + ":" + regions.Count + ":" + packed.ProgramKey;
        }

        internal ParameterLayout WithAddress(ParameterAddress address, IReadOnlyList<int> orders,
            IReadOnlyList<int> regionRows, string specialization = "", IEnumerable<string> fallback = null) =>
            new ParameterLayout(this, address, orders, regionRows, specialization, fallback);
    }
}
