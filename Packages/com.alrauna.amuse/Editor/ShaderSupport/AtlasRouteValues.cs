using System.Globalization;
using UnityEngine;

namespace Alrauna.Amuse.Editor.ShaderSupport
{
    /// <summary>
    /// The value text and the neutral values that the atlas route tables
    /// share. A refusal detail prints a number with at most six decimals in
    /// the invariant culture.
    /// </summary>
    internal static class AtlasRouteValues
    {
        internal static readonly Vector4 IdentityScaleOffset =
            new Vector4(1f, 1f, 0f, 0f);

        internal static readonly Vector4 ZeroVector =
            new Vector4(0f, 0f, 0f, 0f);

        internal static string Number(float value)
        {
            return value.ToString("0.######", CultureInfo.InvariantCulture);
        }

        internal static string Vector(Vector4 value)
        {
            return "(" + Number(value.x) + ", " + Number(value.y) + ", " +
                   Number(value.z) + ", " + Number(value.w) + ")";
        }
    }
}
