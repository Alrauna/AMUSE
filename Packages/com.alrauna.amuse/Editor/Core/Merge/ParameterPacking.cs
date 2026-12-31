using System;
using System.Collections.Generic;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Core.Merge
{
    internal static class ParameterPacking
    {
        internal static bool TryPack(IReadOnlyList<IReadOnlyList<ParameterValue>> inputs, int quality,
            bool allowRounding, out ParameterLayout layout, out ParameterRefusal refusal, bool exactFloatFallback = false)
        {
            layout = null;
            refusal = ParameterRefusal.UnsupportedInput;
            if (inputs.Count < 2 || quality != 1 && quality != 2) return false;
            var first = inputs[0];
            var lanes = new List<ParameterLane>();
            var indices = new List<int>();
            var fields = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int f = 0; f < first.Count; f++)
            {
                var field = first[f].Field;
                if (f > 0 && string.CompareOrdinal(first[f - 1].Field.Name, field.Name) >= 0) return false;
                fields.Add(field.Name, f);
                for (int c = 0; (field.Mask & (1 << c)) != 0; c++)
                {
                    float low = float.PositiveInfinity, high = float.NegativeInfinity;
                    foreach (var row in inputs)
                    {
                        if (row.Count != first.Count || row[f].Field.Name != field.Name || row[f].Field.Kind != field.Kind)
                            return false;
                        float v = row[f].Value[c];
                        if (!(v >= field.Min && v <= field.Max) || Bits(v) == int.MinValue ||
                            field.Kind == ParameterKind.Gain && v != 0 && v != 1 ||
                            field.Kind == ParameterKind.Color && Bits(row[f].Value.w) != Bits(first[f].Value.w)) return false;
                        low = Math.Min(low, v);
                        high = Math.Max(high, v);
                    }
                    if (low == high) continue;
                    lanes.Add(new ParameterLane(field, c, low, high));
                    indices.Add(f);
                }
            }
            if (lanes.Count == 0) return false;
            if (lanes.Count > (quality == 1 ? 32 : 64))
            {
                refusal = ParameterRefusal.ReadLimit;
                return false;
            }

            var rows = new int[inputs.Count];
            var unique = new List<IReadOnlyList<ParameterValue>>();
            for (int i = 0; i < rows.Length; i++)
            {
                int row = 0;
                while (row < unique.Count && !Same(inputs[i], unique[row])) row++;
                if (row == 32)
                {
                    refusal = ParameterRefusal.Address;
                    return false;
                }
                if (row == unique.Count) unique.Add(inputs[i]);
                rows[i] = row;
            }
            bool Same(IReadOnlyList<ParameterValue> a, IReadOnlyList<ParameterValue> b)
            {
                for (int i = 0; i < lanes.Count; i++)
                    if (Bits(a[indices[i]].Value[lanes[i].Channel]) != Bits(b[indices[i]].Value[lanes[i].Channel])) return false;
                return true;
            }

            double limit = !allowRounding ? 0 : quality == 1 ? 1d / 1024 : 1d / 255;
            double colorLimit = !allowRounding ? 0 : (quality == 1 ? 1d : 2d) / 255;
            layout = Encode(ParameterEncoding.Unorm8) ?? Encode(ParameterEncoding.Half) ??
                (exactFloatFallback && !allowRounding ? Encode(ParameterEncoding.Float) : null);
            refusal = layout == null ? ParameterRefusal.Precision : ParameterRefusal.None;
            return layout != null;

            ParameterLayout Encode(ParameterEncoding encoding)
            {
                bool half = encoding == ParameterEncoding.Half;
                bool full = encoding == ParameterEncoding.Float;
                int stride = ((lanes.Count + 3) / 4) * (full ? 16 : half ? 8 : 4);
                var bytes = new byte[stride * unique.Count];
                var decoded = new Vector4[first.Count];
                var bounds = new Vector4[first.Count];
                double worst = 0, worstColor = 0;
                for (int r = 0; r < unique.Count; r++)
                {
                    var row = unique[r];
                    for (int i = 0; i < row.Count; i++) decoded[i] = row[i].Value;
                    Array.Clear(bounds, 0, bounds.Length);
                    for (int i = 0; i < lanes.Count; i++)
                    {
                        var lane = lanes[i];
                        int f = indices[i];
                        float v = row[f].Value[lane.Channel];
                        int offset = r * stride + (half ? i * 2 : i);
                        float result;
                        double uncertainty = 0;
                        if (full)
                        {
                            BitConverter.TryWriteBytes(bytes.AsSpan(r * stride + i * 4,4),v);
                            result = v;
                        }
                        else if (half)
                        {
                            ushort bits = Mathf.FloatToHalf(v);
                            if ((bits & 0x7c00) == 0 && (bits & 1023) != 0) return null;
                            bytes[offset] = (byte)(bits & 255);
                            bytes[offset + 1] = (byte)(bits >> 8);
                            result = Mathf.HalfToFloat(bits);
                        }
                        else
                        {
                            double scale = 255d * ((double)v - lane.Min) / ((double)lane.Max - lane.Min);
                            byte code = checked((byte)Math.Round(scale, MidpointRounding.ToEven));
                            bytes[offset] = code;
                            result = Decode(lane, code);
                            // Interior values take a normalized load, subtract, multiply and add.
                            // Endpoints select the original float, bypassing all interpolation.
                            if (code != 0 && code != 255)
                                uncertainty = 4.0 / 8388608 * (Math.Abs(lane.Min) + Math.Abs(lane.Max - lane.Min));
                        }
                        if (!(result >= lane.Field.Min && result <= lane.Field.Max) ||
                            (result == 0) != (v == 0) || Math.Sign(result) != Math.Sign(v) ||
                            (result == lane.Field.Min) != (v == lane.Field.Min) ||
                            (result == lane.Field.Max) != (v == lane.Field.Max) ||
                            uncertainty > 0 && (Math.Abs(result) <= uncertainty || result - uncertainty <= lane.Field.Min ||
                                result + uncertainty >= lane.Field.Max) ||
                            (!allowRounding || lane.Field.Kind == ParameterKind.Gain) && Bits(v) != Bits(result)) return null;
                        var distance = (Math.Abs((double)v - result) + uncertainty) / Math.Max(1, Math.Abs(v));
                        if (distance > limit) return null;
                        worst = Math.Max(worst, distance);
                        decoded[f][lane.Channel] = result;
                        bounds[f][lane.Channel] = (float)uncertainty;
                    }
                    for (int f = 0; f < row.Count; f++)
                    {
                        var v = row[f];
                        if (v.Field.Kind != ParameterKind.Color || v.Value.Equals(decoded[f]) && bounds[f].Equals(Vector4.zero)) continue;
                        Color original = v.Value;
                        // Test every corner of the small decode uncertainty interval.
                        int corners = bounds[f].Equals(Vector4.zero) ? 1 : 8;
                        for (int mask = 0; mask < corners; mask++)
                        {
                            Color next = decoded[f];
                            for (int c = 0; c < 3; c++) next[c] += ((mask & 1 << c) == 0 ? -1 : 1) * bounds[f][c];
                            var error = new SemanticError();
                            if (v.Field.Hdr || original.maxColorComponent > 1)
                                error.Hdr(original, next, colorLimit, colorLimit);
                            else error.Display(original, next, colorLimit);
                            if (!error.Fits) return null;
                            worstColor = Math.Max(worstColor, error.Spent * colorLimit);
                        }
                    }
                    if (!Preserves(row, "_ShadowNormalStrength", "_Shadow2ndNormalStrength") ||
                        !Preserves(row, "_ShadowNormalStrength", "_Shadow3rdNormalStrength") ||
                        !Preserves(row, "_ShadowReceive", "_Shadow2ndReceive") ||
                        !Preserves(row, "_ShadowReceive", "_Shadow3rdReceive")) return null;
                    for (int k = 0; k < r; k++)
                        if (bytes.AsSpan(k * stride, stride).SequenceEqual(bytes.AsSpan(r * stride, stride))) return null;
                }
                return new ParameterLayout(lanes, rows, bytes, encoding, quality, limit, colorLimit, worst, worstColor);

                bool Preserves(IReadOnlyList<ParameterValue> row, string a, string b)
                {
                    if (!fields.TryGetValue(a, out int i) || !fields.TryGetValue(b, out int j)) return true;
                    float separation = Math.Abs(decoded[i].x - decoded[j].x);
                    float tolerance = bounds[i].x + bounds[j].x;
                    return row[i].Value.x == row[j].Value.x ? separation == 0 && tolerance == 0 : separation > tolerance;
                }
            }
        }

        internal static float Decode(ParameterLane lane, byte code) => code == 0 ? lane.Min : code == 255 ? lane.Max :
            lane.Min + (lane.Max - lane.Min) * (code / 255f);
        private static int Bits(float value) => BitConverter.SingleToInt32Bits(value);
    }
}
