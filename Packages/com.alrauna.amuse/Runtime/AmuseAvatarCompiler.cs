using System;
using nadena.dev.ndmf;
using UnityEngine;

namespace Alrauna.Amuse.Runtime
{
    [AddComponentMenu("AMUSE/AMUSE Avatar Compiler (Experimental)")]
    [DisallowMultipleComponent]
    public sealed class AmuseAvatarCompiler : MonoBehaviour, INDMFEditorOnly
    {
        internal enum Priority { Balanced, CPU, GPU, Memory, Custom }
        internal enum Order { CpuGpuMemory, CpuMemoryGpu, GpuCpuMemory, GpuMemoryCpu, MemoryCpuGpu, MemoryGpuCpu }
        [SerializeField] internal Priority _priority;
        [SerializeField] internal Order _customOrder;
        [SerializeField, Min(0)] internal int _extraMeshKiB;
        [SerializeField, Min(0)] internal int _extraTextureKiB;
        [SerializeField, Min(0)] internal int _extraSubmissions;
        [SerializeField, Min(0)] internal int _extraRenderers;
        [SerializeField, Min(0)] internal int _extraSkinnedVertices;
        [SerializeField, Min(0)] internal int _extraBindings;
        [SerializeField, Min(0)] internal int _extraPassTriangles;
        [SerializeField, Min(0)] internal int _extraPassVertices;
        [SerializeField, Min(0)] internal int _extraShaderReads;
        [SerializeField, Min(0)] internal int _extraStreamingKiB;

        [SerializeField] internal bool _useSlotTarget;
        [SerializeField] internal int _maximumSlots = 8;
        [SerializeField] internal UnityEngine.Object[] _protectedInputs = Array.Empty<UnityEngine.Object>();

        // Unity only displays the enabled checkbox for a behaviour with a lifecycle message.
        private void OnEnable() { }
    }
}
