using nadena.dev.ndmf;
using UnityEngine;

namespace Alrauna.Amuse.Runtime
{
    [AddComponentMenu("AMUSE/AMUSE Material Policy")]
    [DisallowMultipleComponent]
    public sealed class AmuseMaterialPolicy : MonoBehaviour, INDMFEditorOnly
    {
        internal enum LocalQuality { Inherit, Safe, Normal, Aggressive }

        [Header("This object and all children, after alpha separation")]
        [Tooltip("Keep every material slot, including inactive children. Does not disable alpha separation.")]
        [ToggleLeft]
        [SerializeField] internal bool _protect;
        [ToggleLeft]
        [SerializeField] internal bool _excludeLilToon;
        [ToggleLeft]
        [SerializeField] internal bool _excludePoiyomi;
        [ToggleLeft]
        [SerializeField] internal bool _excludeAtlasing;
        [ToggleLeft]
        [SerializeField] internal bool _excludeMerging;
        [ToggleLeft]
        [SerializeField] internal bool _excludeExactNormalization;
        [ToggleLeft]
        [SerializeField] internal bool _excludeBaking;
        [ToggleLeft]
        [SerializeField] internal bool _excludeApproximation;

        [Header("Local quality")]
        [SerializeField] internal LocalQuality _quality;
        [Tooltip("Allow a less strict quality here. This never enables a disabled operation or removes protection.")]
        [ToggleLeft]
        [SerializeField] internal bool _relaxQuality;

        [Header("Groups")]
        [Tooltip("Favor matching positive numbers when choosing between legal options. Zero means no preference.")]
        [SerializeField, Min(0)] internal int _preferredGroup;
        [Tooltip("Only combine with the same number. Zero is the default group. Conflicting restrictions keep the slot unchanged.")]
        [SerializeField, Min(0)] internal int _isolatedGroup;
    }

    [System.Serializable]
    internal sealed class MaterialGrouping
    {
        [SerializeField] internal Material[] _materials = System.Array.Empty<Material>();
        [SerializeField, Min(0)] internal int _preferredGroup;
        [SerializeField, Min(0)] internal int _isolatedGroup;
    }
}
