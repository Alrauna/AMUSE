using System;
using System.Collections.Generic;
using Alrauna.Amuse.Editor.Core;
using Alrauna.Amuse.Editor.Core.Atlas;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Runtime;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Build
{
    // Compiler builds supply explicit capabilities. Legacy callers keep their component settings.
    internal readonly struct SurfaceOptions
    {
        internal delegate RetainedSelection Picker(IReadOnlyList<SelectionCandidate> choices,
            IReadOnlyList<int> ids, SurfaceObservation observation);
        internal readonly AmuseAvatarOptimizer Legacy;
        internal readonly AmuseAvatarCompiler Compiler;
        internal readonly Picker Pick;
        internal readonly SurfaceImageRole? ArrayRole;
        internal readonly Texture2DArray ArrayTexture;
        internal readonly int Levels;
        internal readonly bool Pages, Joins, Animation;
        private readonly string device;
        internal SurfaceOptions(AmuseAvatarCompiler compiler, Picker pick, int levels = 1,
            bool pages = false, bool joins = false, bool animation = false, SurfaceImageRole? arrayRole = null, Texture2DArray array = null) : this()
        {
            ArrayRole = arrayRole;
            ArrayTexture = array;
            Compiler = compiler;
            Pick = pick;
            Levels = levels;
            Pages = pages;
            Joins = joins;
            Animation = animation;
            device = Device;
        }
        internal SurfaceOptions(AmuseAvatarOptimizer legacy) : this() { Legacy = legacy; }
        public static implicit operator SurfaceOptions(AmuseAvatarOptimizer settings) => new SurfaceOptions(settings);
        internal static SurfaceOptions For(GameObject root) => root.TryGetComponent<AmuseAvatarCompiler>(out var c) ?
            new SurfaceOptions(c, null, pages:true, joins:true, animation:true) : new SurfaceOptions(root.GetComponent<AmuseAvatarOptimizer>());
        internal bool Present => Compiler || Legacy;
        internal GameObject gameObject => Compiler ? Compiler.gameObject : Legacy.gameObject;
        private static string Device => SystemInfo.graphicsDeviceType + ":" + QualitySettings.activeColorSpace + ":" + AmusePlatformFinishPlugin.ActiveBuildTarget();
        internal string Inputs => Compiler ? Device + ":" + EditorJsonUtility.ToJson(Compiler) : MaterialSelection.Inputs(Legacy);
        internal bool Valid => Compiler ? Compiler.enabled && device == Device && SurfaceLayoutBuild.PolicyOf(Compiler).Valid : Legacy && MaterialSelection.Valid(Legacy);
        internal bool Consolidate => Compiler ? Valid : Legacy && MergePass.Consolidate(Legacy);
        internal bool AmuseDisabled => Compiler ? !Valid : !Legacy || Legacy.AmuseDisabled;
        internal int MaximumAtlasPageSize => Compiler ? Math.Min(8192, SystemInfo.maxTextureSize) : Legacy.MaximumAtlasPageSize;
        internal int ProtectedMipLevelCount => Compiler ? Levels : Legacy.ProtectedMipLevelCount;
        internal bool AtlasingEnabled => Compiler ? Pages : Legacy.AtlasingEnabled;
        internal bool PagesAllowed => Compiler ? Valid && EditorUserBuildSettings.activeBuildTarget == BuildTarget.StandaloneWindows64 :
            AtlasPass.AvatarGate(Legacy, AmusePlatformFinishPlugin.ActiveBuildTarget()) == AtlasUseRefusal.None;
        internal long Capacity => Compiler ? AtlasBudgetLimits.Provider().PeakTemporaryBytes : MergePass.SettingsOf(Legacy).ExtraMemoryBytes;
        internal SelectionBudget Budget(CommittedControllerGraphResult graph) => Compiler ?
            new SelectionBudget(Capacity,Capacity,false,thorough:true) : MaterialSelection.Budget(Legacy,graph,Capacity);
        internal bool _allowSimplerFallback => Compiler ? false : Legacy._allowSimplerFallback;
        internal bool _allowRecompression => Compiler ? false : Legacy._allowRecompression;
        internal bool _allowResampling => Compiler ? false : Legacy._allowResampling;
        internal bool _allowDownscaling => Compiler ? false : Legacy._allowDownscaling;
        internal bool _allowStreamingLoss => Compiler ? false : Legacy._allowStreamingLoss;
        internal bool _allowSimplerFallbackImages => Compiler ? false : Legacy._allowSimplerFallbackImages;
        internal bool BakeNativeTextures => Compiler ? false : Legacy.BakeNativeTextures;
        internal bool AllowDrawOrderChange => Compiler ? false : Legacy.AllowDrawOrderChange;
        internal bool _mergePoiyomiOutlines => Compiler ? false : Legacy._mergePoiyomiOutlines;
        internal bool _joinCompatibleRenderers => Compiler ? Joins : Legacy._joinCompatibleRenderers;
        internal bool _mergeAnimatedInputs => Compiler ? Animation : Legacy._mergeAnimatedInputs;
        internal bool _generateMergeShaders => Compiler ? true : Legacy._generateMergeShaders;
        internal bool _allowNativeShaderWork => Compiler ? true : Legacy._allowNativeShaderWork;
        internal bool _mapShaderSettings => Compiler ? true : Legacy._mapShaderSettings;
        internal bool _consolidateTextureInputs => Compiler ? true : Legacy._consolidateTextureInputs;
        internal int _baseFallbackRgbSteps => Compiler ? 0 : Legacy._baseFallbackRgbSteps;
        internal int _maskToleranceSteps => Compiler ? 0 : Legacy._maskToleranceSteps;
        internal int _displayToleranceSteps => Compiler ? 0 : Legacy._displayToleranceSteps;
        internal int _hdrIntensitySteps => Compiler ? 0 : Legacy._hdrIntensitySteps;
        internal int _hdrChromaSteps => Compiler ? 0 : Legacy._hdrChromaSteps;
        internal int _normalToleranceDegrees => Compiler ? 0 : Legacy._normalToleranceDegrees;
        internal int _searchEffort => Compiler ? 1 : Legacy._searchEffort;
        internal int NormalizationQuality => Compiler ? 1 : Legacy.NormalizationQuality;
        internal int _parameterMemoryMegabytes => Compiler ? checked((int)(Capacity / 1048576L)) : Legacy._parameterMemoryMegabytes;
        internal int ExtraMemoryMegabytes => Compiler ? checked((int)(Capacity / 1048576L)) : Legacy.ExtraMemoryMegabytes;
    }
}
