using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Alrauna.Amuse.Editor.Analysis;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Presets;
using Alrauna.Amuse.Editor.Semantics;
using Alrauna.Amuse.Editor.Semantics.LilToon;
using Alrauna.Amuse.Runtime;
using Alrauna.Amuse.Tests.Editor.Shared;
using nadena.dev.ndmf;
using nadena.dev.ndmf.platform;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace Alrauna.Amuse.Tests.Editor.Build
{
    /// <summary>
    /// The merge measurement harness that sets the Extra Memory values
    /// of the Normal and Aggressive presets. Spec sections 6.10, 8.4
    /// and 10. Each fixture of <see cref="Matrix"/> is built four
    /// times: without AMUSE, with merging under the shipped Safe
    /// preset, with merging under the Safe preset with the largest
    /// Extra Memory budget of 500 MB, and that build again with every
    /// mip level of the atlas pages protected. One variable changes
    /// between Safe and the 500 MB build, the budget. The fixtures put
    /// equal materials next to each other, so the draw order setting
    /// cannot change a result.
    /// <para>
    /// Each build writes one row: material slots, estimated draw
    /// calls, 2D and array texture bytes, the AssetBundle size, the
    /// GPU-synced wall time per render of a normal and of a fill-bound
    /// view, the Recorder value of the sampled forward passes, the NDMF
    /// build time, the import and compile time of each generated
    /// shader, and the Extra Memory bytes the merge used. Every build
    /// asserts the slot count it measured, so a silent no-op cannot
    /// pass as a measurement. Every merge build records the largest
    /// channel difference of the normal view against the build
    /// without AMUSE, with the project's anisotropic filtering and
    /// with it off. The harness records the differences and leaves
    /// their judgment to the pixel tests of each route.
    /// </para>
    /// <para>
    /// GPU time is the wall time of 200 renders closed by a blocking
    /// GPU readback, after a warm-up that compiles every shader
    /// variant, as the median over 5 rounds. In a batch-mode Editor,
    /// <see cref="Recorder"/> collects no sample, so its column reads
    /// 0 there. The test still requires
    /// <see cref="SystemInfo.supportsGpuRecorder"/>.
    /// </para>
    /// <para>
    /// The test writes fixture sources and build output under
    /// <see cref="MergeMeasurementFixture.ScratchFolder"/> and deletes
    /// them at the end. It keeps the AssetBundles under
    /// <see cref="MergeMeasurementFixture.BundleFolder"/> as its
    /// documented output. It changes project state, so the opt-in
    /// variable gates it, and it runs only in a disposable project.
    /// </para>
    /// </summary>
    public sealed class MergeMeasurementTests
    {
        private const int WarmUpRenders = 20;

        private const int TimedRenders = 200;

        private const int TimedRounds = 5;

        private const int NormalViewSize = 512;

        private const float NormalOrthographicSize = 0.6f;

        private const int FillViewSize = 4096;

        private const float FillOrthographicSize = 0.5f;

        private const long BytesPerMegabyte = 1048576L;

        private static readonly ShaderTagId LightMode = new ShaderTagId("LightMode");

        /// <summary>
        /// The fixture matrix: renderer count, slots per renderer,
        /// distinct materials, and whether every material shares one
        /// main texture.
        /// </summary>
        private static readonly (int Renderers, int Slots, int Distinct, bool Shared)[] Matrix =
        {
            (1, 4, 2, true),
            (4, 8, 1, true),
            (1, 4, 4, false),
            (4, 8, 2, true),
            (4, 8, 8, true),
            (4, 8, 8, false),
            (8, 16, 16, false),
        };

        /// <summary>
        /// The builds of each fixture. The last one repeats the 500 MB
        /// build with every mip level of the atlas pages protected, so
        /// the table separates the atlas mip rule (README, Atlasing)
        /// from any other pixel difference.
        /// </summary>
        private enum Configuration
        {
            WithoutAmuse,
            Safe,
            Budget500,
            Budget500FullMipProtection,
        }

        private sealed class Row
        {
            internal string Fixture;
            internal Configuration Configuration;
            internal int Slots;
            internal int DrawCalls;
            internal long Texture2DBytes;
            internal long ArrayBytes;
            internal long BundleBytes;
            internal double NormalMilliseconds;
            internal double FillMilliseconds;
            internal long RecorderNanoseconds;
            internal double BuildMilliseconds;
            internal string ShaderTimes;
            internal long GroupAddedBytes;
            internal long StateAddedBytes;
            internal int PixelDifference;
            internal int IsotropicPixelDifference;
            internal int ProtectedMipLevels;
        }

        private Func<BuildTarget> _originalTarget;

        private Dictionary<string, bool?> _savedD4rkPrefs;

        /// <summary>
        /// Pins the Windows target, and clears the global d4rk
        /// EditorPrefs, so no d4rk state AMUSE cannot read disables
        /// stage 2.
        /// </summary>
        [SetUp]
        public void PinTargetAndClearD4rk()
        {
            _originalTarget = AmusePlatformFinishPlugin.ActiveBuildTargetForTests;
            AmusePlatformFinishPlugin.ActiveBuildTargetForTests =
                () => BuildTarget.StandaloneWindows64;
            _savedD4rkPrefs = D4rkTestFixture.SaveAndClearPrefs();
        }

        [TearDown]
        public void RestoreTargetAndD4rk()
        {
            AmusePlatformFinishPlugin.ActiveBuildTargetForTests = _originalTarget;
            D4rkTestFixture.RestorePrefs(_savedD4rkPrefs);
            _savedD4rkPrefs = null;
        }

        [Test]
        [Timeout(3600000)]
        public void MeasureMergeCostOnThePublicFixtures()
        {
            VendorOptInGate.Require(
                VendorOptInGate.MergeMeasurement,
                "The measurement writes fixture assets under " +
                MergeMeasurementFixture.ScratchFolder + ", builds" +
                " AssetBundles under " + MergeMeasurementFixture.BundleFolder +
                ", and lilToon's build processor may rewrite its project" +
                " settings. Run it only in a disposable project.");
            if (!SystemInfo.supportsGpuRecorder)
            {
                Assert.Ignore(
                    "The graphics device " + SystemInfo.graphicsDeviceType +
                    " does not support the GPU recorder.");
            }

            if (string.IsNullOrEmpty(AssetDatabase.GUIDToAssetPath(
                    LilToonSourceAttestation.SupportedShaderGuid)))
            {
                Assert.Ignore("Vendor package absent: jp.lilxyzw.liltoon.");
            }

            FixtureAvatarIdentity.RequireVrcDescriptorSupport();
            var safe = LoadSafePreset();
            if (Directory.Exists(MergeMeasurementFixture.BundleFolder))
            {
                Directory.Delete(MergeMeasurementFixture.BundleFolder, true);
            }

            var rows = new List<Row>();
            var preview = EditorSceneManager.NewPreviewScene();
            var view = new MeasurementView(preview);
            try
            {
                foreach (var fixture in Matrix)
                {
                    var prefab = MergeMeasurementFixture.Build(
                        fixture.Renderers, fixture.Slots, fixture.Distinct,
                        fixture.Shared);
                    (Color32[] Configured, Color32[] Isotropic) reference = (null, null);
                    foreach (Configuration configuration in
                             Enum.GetValues(typeof(Configuration)))
                    {
                        rows.Add(Measure(
                            prefab, fixture, configuration, safe, view,
                            ref reference));
                    }
                }
            }
            finally
            {
                view.Dispose();
                EditorSceneManager.ClosePreviewScene(preview);
                MergeMeasurementFixture.DeleteScratchFolder();
                var table = Table(rows);
                TestContext.WriteLine(table);
                Debug.Log(table);
            }

            Assert.That(rows, Has.Count.EqualTo(
                Matrix.Length * Enum.GetValues(typeof(Configuration)).Length));
        }

        private static OptimizerPreset LoadSafePreset()
        {
            Assert.That(
                PresetFileStore.TryLoadAll(
                    out var presets, out var failedFile, out var refusal),
                Is.True,
                "the shipped presets must load: " + failedFile + " " + refusal);
            var safe = presets.Single(preset => preset.Name == "Safe");
            Assert.That(safe.ExtraMemoryMegabytes, Is.EqualTo(0),
                "the Safe preset admits no Extra Memory");
            return safe;
        }

        private static Row Measure(
            GameObject prefab,
            (int Renderers, int Slots, int Distinct, bool Shared) fixture,
            Configuration configuration,
            OptimizerPreset safe,
            MeasurementView view,
            ref (Color32[] Configured, Color32[] Isotropic) reference)
        {
            var root = UnityEngine.Object.Instantiate(prefab);
            root.name = prefab.name + configuration;
            AmusePlatformFinishState state = null;
            try
            {
                var protectedMipLevels = Configure(root, configuration, safe);
                var ndmfFolder = MergeMeasurementFixture.ScratchFolder + "/Ndmf";
                if (!AssetDatabase.IsValidFolder(ndmfFolder))
                {
                    AssetDatabase.CreateFolder(
                        MergeMeasurementFixture.ScratchFolder, "Ndmf");
                }

                BuildContext context;
                var buildWatch = Stopwatch.StartNew();
                using (new OverrideTemporaryDirectoryScope(ndmfFolder))
                {
                    context = AvatarProcessor.ProcessAvatar(
                        root, AmbientPlatform.DefaultPlatform);
                }

                buildWatch.Stop();
                Assert.That(context.Successful, Is.True,
                    prefab.name + " " + configuration + ": the build must complete");
                if (configuration != Configuration.WithoutAmuse)
                {
                    state = context.GetState<AmusePlatformFinishState>();
                }

                var renderers = root.GetComponentsInChildren<Renderer>(true)
                    .Where(renderer => renderer.enabled &&
                                       renderer.gameObject.activeInHierarchy)
                    .ToArray();
                var row = new Row
                {
                    Fixture = prefab.name,
                    Configuration = configuration,
                    Slots = renderers.Sum(renderer => renderer.sharedMaterials.Length),
                    DrawCalls = renderers.Sum(renderer =>
                        renderer.sharedMaterials.Sum(EnabledDrawPasses)),
                    BuildMilliseconds = buildWatch.Elapsed.TotalMilliseconds,
                    GroupAddedBytes = state?.MergeGroups.Sum(group => group.AddedBytes) ?? 0,
                    StateAddedBytes = state?.MergeAddedBytes ?? 0,
                    ProtectedMipLevels = protectedMipLevels,
                };
                AssertMergeProduced(row, fixture, state);
                CountTextureBytes(renderers, row);
                AssertEveryReferenceIsSaved(renderers, row);
                row.BundleBytes = BuildBundle(root, row);

                SceneManager.MoveGameObjectToScene(root, view.Scene);
                var normal = view.Time(NormalViewSize, NormalOrthographicSize);
                var fill = view.Time(FillViewSize, FillOrthographicSize);
                row.NormalMilliseconds = normal.MedianMilliseconds;
                row.FillMilliseconds = fill.MedianMilliseconds;
                row.RecorderNanoseconds = normal.RecorderNanoseconds;
                var configured = view.Capture(
                    NormalViewSize, NormalOrthographicSize, QualitySettings.anisotropicFiltering);
                var isotropic = view.Capture(
                    NormalViewSize, NormalOrthographicSize, AnisotropicFiltering.Disable);
                if (configuration == Configuration.WithoutAmuse)
                {
                    reference = (configured, isotropic);
                }
                else
                {
                    row.PixelDifference = AtlasEndToEndTests.LargestChannelDifference(
                        reference.Configured, configured);
                    row.IsotropicPixelDifference = AtlasEndToEndTests.LargestChannelDifference(
                        reference.Isotropic, isotropic);
                }

                row.ShaderTimes = TimeGeneratedShaders(renderers, state);
                return row;
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// Removes AMUSE for the baseline. For the merge builds, applies
        /// the shipped Safe preset and turns merging on. The budget
        /// builds raise Extra Memory to the largest value, and the last
        /// one protects every mip level of the sources on atlas pages.
        /// Returns the protected mip level count of the build, or 0
        /// without AMUSE.
        /// </summary>
        private static int Configure(
            GameObject root,
            Configuration configuration,
            OptimizerPreset safe)
        {
            var component = root.GetComponent<AmuseAvatarOptimizer>();
            if (configuration == Configuration.WithoutAmuse)
            {
                UnityEngine.Object.DestroyImmediate(component);
                return 0;
            }

            var serialized = new SerializedObject(component);
            PresetApplier.Apply(safe, serialized);
            serialized.Update();
            serialized.FindProperty("_materialMergingEnabled").boolValue = true;
            if (configuration != Configuration.Safe)
            {
                serialized.FindProperty("_extraMemoryMegabytes").intValue =
                    AmuseAvatarOptimizer.MaximumExtraMemoryMegabytes;
            }

            if (configuration == Configuration.Budget500FullMipProtection)
            {
                serialized.FindProperty("_protectedMipLevelCount").intValue =
                    MergeMeasurementFixture.TextureMipCount;
            }

            serialized.ApplyModifiedPropertiesWithoutUndo();
            return component.ProtectedMipLevelCount;
        }

        /// <summary>
        /// The slot count each configuration must produce. Safe admits
        /// no bytes, so it keeps only the zero-byte canonical groups of
        /// equal materials (spec section 6.3), and each renderer keeps
        /// one slot per distinct material. The 500 MB budget merges
        /// every slot of a renderer into one.
        /// </summary>
        private static void AssertMergeProduced(
            Row row,
            (int Renderers, int Slots, int Distinct, bool Shared) fixture,
            AmusePlatformFinishState state)
        {
            var label = row.Fixture + " " + row.Configuration + ": ";
            if (row.Configuration == Configuration.WithoutAmuse)
            {
                Assert.That(row.Slots, Is.EqualTo(fixture.Renderers * fixture.Slots),
                    label + "the baseline keeps every source slot");
                return;
            }

            Assert.That(state, Is.Not.Null, label + "AMUSE must run");
            Assert.That(state.HasMergeExecuted, Is.True, label + "the merge must run");
            Assert.That(state.MergeAvatarRefusal, Is.EqualTo(MergeAvatarRefusal.None),
                label + "the merge must not refuse the avatar");
            Assert.That(state.MergeGroups.Select(group => group.Mode).Distinct(),
                Is.All.EqualTo(MergeGroupMode.WithinRenderer),
                label + "without d4rk every group merges within its renderer");
            var refusals = string.Join("; ", state.MergeUseRefusals.Select(
                record => record.Refusal + " " + record.Detail));
            if (row.Configuration == Configuration.Safe)
            {
                Assert.That(row.Slots, Is.EqualTo(fixture.Renderers * fixture.Distinct),
                    label + "Safe merges the equal materials of each renderer. Refusals: " +
                    refusals);
                Assert.That(row.GroupAddedBytes, Is.LessThanOrEqualTo(0),
                    label + "Safe adds no bytes");
            }
            else
            {
                Assert.That(row.Slots, Is.EqualTo(fixture.Renderers),
                    label + "the budget merges every slot of a renderer. Refusals: " + refusals);
                Assert.That(row.GroupAddedBytes, Is.LessThanOrEqualTo(
                        AmuseAvatarOptimizer.MaximumExtraMemoryMegabytes * BytesPerMegabyte),
                    label + "the merge stays inside the budget");
            }
        }

        /// <summary>
        /// The enabled ForwardBase and ShadowCaster passes of the
        /// active subshader: the draws one slot costs under one
        /// directional light. Unity reports the LightMode tag in upper
        /// case, so the names compare without case.
        /// </summary>
        private static int EnabledDrawPasses(Material material)
        {
            var shader = material.shader;
            var count = 0;
            for (var pass = 0; pass < shader.passCount; pass++)
            {
                var mode = shader.FindPassTagValue(pass, LightMode).name;
                if ((string.Equals(mode, "ForwardBase", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(mode, "ShadowCaster", StringComparison.OrdinalIgnoreCase)) &&
                    material.GetShaderPassEnabled(mode))
                {
                    count++;
                }
            }

            return count;
        }

        /// <summary>
        /// The GPU bytes of every distinct texture the slots bind, from
        /// the size, format and mip count, as the atlas budget counts
        /// them.
        /// </summary>
        private static void CountTextureBytes(Renderer[] renderers, Row row)
        {
            var textures = new HashSet<Texture>();
            foreach (var material in renderers.SelectMany(r => r.sharedMaterials).Distinct())
            {
                foreach (var id in material.GetTexturePropertyNameIDs())
                {
                    var texture = material.GetTexture(id);
                    if (texture != null)
                    {
                        textures.Add(texture);
                    }
                }
            }

            foreach (var texture in textures)
            {
                switch (texture)
                {
                    case Texture2D plain:
                        row.Texture2DBytes += AtlasBudget.TextureBytes(
                            plain.width, plain.height, plain.graphicsFormat,
                            plain.mipmapCount);
                        break;
                    case Texture2DArray array:
                        row.ArrayBytes += AtlasBudget.TextureBytes(
                            array.width, array.height, array.graphicsFormat,
                            array.mipmapCount) * array.depth;
                        break;
                    default:
                        Assert.Fail(row.Fixture + " " + row.Configuration +
                                    ": unexpected texture type " + texture.GetType().Name);
                        break;
                }
            }
        }

        /// <summary>
        /// The bundle holds only what is saved, so every mesh, material,
        /// texture and shader the build left on a renderer must be a
        /// saved asset.
        /// </summary>
        private static void AssertEveryReferenceIsSaved(Renderer[] renderers, Row row)
        {
            foreach (var renderer in renderers)
            {
                var mesh = renderer is SkinnedMeshRenderer skinned
                    ? skinned.sharedMesh
                    : renderer.GetComponent<MeshFilter>().sharedMesh;
                Assert.That(EditorUtility.IsPersistent(mesh), Is.True,
                    row.Fixture + " " + row.Configuration + ": the mesh is saved");
                foreach (var material in renderer.sharedMaterials)
                {
                    Assert.That(EditorUtility.IsPersistent(material), Is.True,
                        row.Fixture + " " + row.Configuration + ": the material is saved");
                    Assert.That(EditorUtility.IsPersistent(material.shader), Is.True,
                        row.Fixture + " " + row.Configuration + ": the shader is saved");
                    foreach (var id in material.GetTexturePropertyNameIDs())
                    {
                        var texture = material.GetTexture(id);
                        Assert.That(texture == null || EditorUtility.IsPersistent(texture),
                            Is.True,
                            row.Fixture + " " + row.Configuration + ": the texture is saved");
                    }
                }
            }
        }

        /// <summary>
        /// Saves the built avatar as a prefab and builds it into one
        /// LZMA AssetBundle for Windows. Returns the bundle size.
        /// </summary>
        private static long BuildBundle(GameObject root, Row row)
        {
            var prefabPath = MergeMeasurementFixture.ScratchFolder + "/" + row.Fixture +
                             "/Built" + row.Configuration + ".prefab";
            PrefabUtility.SaveAsPrefabAsset(root, prefabPath, out var saved);
            Assert.That(saved, Is.True, row.Fixture + " " + row.Configuration +
                                        ": the built avatar saves as a prefab");
            var output = MergeMeasurementFixture.BundleFolder + "/" + row.Fixture +
                         "/" + row.Configuration;
            Directory.CreateDirectory(output);
            var bundleName = (row.Fixture + "_" + row.Configuration).ToLowerInvariant();
            var manifest = BuildPipeline.BuildAssetBundles(
                output,
                new[]
                {
                    new AssetBundleBuild
                    {
                        assetBundleName = bundleName,
                        assetNames = new[] { prefabPath },
                    },
                },
                BuildAssetBundleOptions.ForceRebuildAssetBundle,
                BuildTarget.StandaloneWindows64);
            Assert.That(manifest, Is.Not.Null,
                row.Fixture + " " + row.Configuration + ": the AssetBundle must build");
            return new FileInfo(Path.Combine(output, bundleName)).Length;
        }

        /// <summary>
        /// The import time and the compile time of every pass of each
        /// generated shader the build left on a slot. The build already
        /// compiled each shader once, so the compile may come from the
        /// shader cache. The build time holds the first import and
        /// compile.
        /// </summary>
        private static string TimeGeneratedShaders(
            Renderer[] renderers,
            AmusePlatformFinishState state)
        {
            var shaders = renderers.SelectMany(renderer => renderer.sharedMaterials)
                .Select(material => material.shader)
                .Where(shader => shader.name.StartsWith(
                    MergeShaderSource.ShaderNamePrefix, StringComparison.Ordinal))
                .Distinct()
                .ToList();
            var generatedGroups = state?.MergeGroups.Count(
                group => group.Stage == MergeStage.Generated) ?? 0;
            Assert.That(shaders.Count > 0, Is.EqualTo(generatedGroups > 0),
                "a slot draws with a generated shader exactly when a generated group exists");
            var times = new List<string>();
            foreach (var shader in shaders)
            {
                var path = AssetDatabase.GetAssetPath(shader);
                Assert.That(path, Is.Not.Empty, "the generated shader is imported");
                var importWatch = Stopwatch.StartNew();
                AssetDatabase.ImportAsset(
                    path,
                    ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
                importWatch.Stop();
                var imported = AssetDatabase.LoadAssetAtPath<Shader>(path);
                var material = new Material(imported) { hideFlags = HideFlags.HideAndDontSave };
                var compileWatch = Stopwatch.StartNew();
                try
                {
                    for (var pass = 0; pass < imported.passCount; pass++)
                    {
                        ShaderUtil.CompilePass(material, pass, true);
                    }
                }
                finally
                {
                    compileWatch.Stop();
                    UnityEngine.Object.DestroyImmediate(material);
                }

                times.Add(Milliseconds(importWatch.Elapsed.TotalMilliseconds) + "+" +
                          Milliseconds(compileWatch.Elapsed.TotalMilliseconds));
            }

            return times.Count == 0 ? "-" : string.Join(" ", times);
        }

        /// <summary>Destroys every live object the build state says AMUSE owns.</summary>
        private static void DestroyGenerated(AmusePlatformFinishState state)
        {
            if (state == null)
            {
                return;
            }

            foreach (var owned in state.AmuseOwnedObjects)
            {
                if (owned != null && !EditorUtility.IsPersistent(owned))
                {
                    UnityEngine.Object.DestroyImmediate(owned);
                }
            }
        }

        private static string Table(List<Row> rows)
        {
            var text = new StringBuilder();
            text.AppendLine("AMUSE merge measurement. Unity " + Application.unityVersion +
                            ", " + SystemInfo.graphicsDeviceType + ", " +
                            SystemInfo.graphicsDeviceName + ", quality " +
                            QualitySettings.names[QualitySettings.GetQualityLevel()] +
                            ", shadows " + QualitySettings.shadows + ".");
            text.AppendLine("GPU: GPU-synced wall time (CPU submit + GPU), ms per render: the median" +
                            " over " + TimedRounds + " rounds of the mean of " + TimedRenders +
                            " renders, after " + WarmUpRenders + " warm-up renders. Normal view " +
                            NormalViewSize + "px, fill-bound view " + FillViewSize +
                            "px. Recorder: Recorder.gpuElapsedNanoseconds of the CustomSampler" +
                            " around the forward passes, read after the normal view. Pixel diff:" +
                            " largest channel difference of the normal view against without AMUSE," +
                            " with the configured anisotropic filtering " +
                            QualitySettings.anisotropicFiltering + " / with it off. Protected mips:" +
                            " the atlas Protected Mip Levels of the build, 0 without AMUSE. An" +
                            " atlas page copies only the protected levels exactly (README," +
                            " Atlasing), and the merge atlas route inherits that rule.");
            text.AppendLine("| Fixture | Config | Protected mips | Slots | Draws | 2D bytes | Array bytes |" +
                            " Bundle bytes | GPU normal ms (change) | GPU fill ms (change) | Recorder ns |" +
                            " Build ms (change) | Shader import+compile ms | Extra Memory used (groups) |" +
                            " Added bytes (state) | Pixel diff |");
            text.AppendLine("|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|");
            foreach (var row in rows)
            {
                var baseline = rows.FirstOrDefault(candidate =>
                    candidate.Fixture == row.Fixture &&
                    candidate.Configuration == Configuration.WithoutAmuse);
                text.Append("| ").Append(row.Fixture)
                    .Append(" | ").Append(row.Configuration)
                    .Append(" | ").Append(row.ProtectedMipLevels)
                    .Append(" | ").Append(row.Slots)
                    .Append(" | ").Append(row.DrawCalls)
                    .Append(" | ").Append(row.Texture2DBytes)
                    .Append(" | ").Append(row.ArrayBytes)
                    .Append(" | ").Append(row.BundleBytes)
                    .Append(" | ").Append(WithChange(row.NormalMilliseconds, baseline?.NormalMilliseconds))
                    .Append(" | ").Append(WithChange(row.FillMilliseconds, baseline?.FillMilliseconds))
                    .Append(" | ").Append(row.RecorderNanoseconds)
                    .Append(" | ").Append(WithChange(row.BuildMilliseconds, baseline?.BuildMilliseconds))
                    .Append(" | ").Append(row.ShaderTimes)
                    .Append(" | ").Append(row.GroupAddedBytes)
                    .Append(" | ").Append(row.StateAddedBytes)
                    .Append(" | ").Append(row.PixelDifference).Append(" / ")
                    .Append(row.IsotropicPixelDifference)
                    .AppendLine(" |");
            }

            return text.ToString();
        }

        private static string WithChange(double value, double? baseline)
        {
            var text = Milliseconds(value);
            if (baseline == null || baseline.Value <= 0d)
            {
                return text;
            }

            var change = (value - baseline.Value) / baseline.Value * 100d;
            return text + " (" + change.ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture) + "%)";
        }

        private static string Milliseconds(double value)
        {
            return value.ToString("0.000", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// A fixed orthographic camera and one shadow-casting directional
        /// light in a preview scene, so the open scene neither shows in
        /// the render nor changes. The camera frames the unit square of
        /// the fixture.
        /// </summary>
        private sealed class MeasurementView : IDisposable
        {
            private readonly GameObject _cameraObject;
            private readonly GameObject _lightObject;
            private readonly Camera _camera;
            private readonly CustomSampler _sampler;
            private readonly CommandBuffer _begin;
            private readonly CommandBuffer _end;

            internal MeasurementView(Scene scene)
            {
                Scene = scene;
                _lightObject = new GameObject("AMUSE measurement light");
                SceneManager.MoveGameObjectToScene(_lightObject, scene);
                var light = _lightObject.AddComponent<Light>();
                light.type = LightType.Directional;
                light.shadows = LightShadows.Soft;
                light.intensity = 1f;
                _lightObject.transform.rotation = Quaternion.Euler(30f, 20f, 0f);

                _cameraObject = new GameObject("AMUSE measurement camera");
                SceneManager.MoveGameObjectToScene(_cameraObject, scene);
                _camera = _cameraObject.AddComponent<Camera>();
                _camera.enabled = false;
                _camera.scene = scene;
                _camera.orthographic = true;
                _camera.transform.position = new Vector3(0.5f, 0.5f, -5f);
                _camera.nearClipPlane = 0.1f;
                _camera.farClipPlane = 10f;
                _camera.clearFlags = CameraClearFlags.SolidColor;
                _camera.backgroundColor = new Color(0f, 0f, 0f, 0f);
                _camera.allowMSAA = false;
                _camera.allowHDR = false;
                _camera.renderingPath = RenderingPath.Forward;

                _sampler = CustomSampler.Create("AMUSE merge measurement", true);
                _begin = new CommandBuffer { name = "AMUSE measurement begin" };
                _begin.BeginSample(_sampler);
                _end = new CommandBuffer { name = "AMUSE measurement end" };
                _end.EndSample(_sampler);
                _camera.AddCommandBuffer(CameraEvent.BeforeForwardOpaque, _begin);
                _camera.AddCommandBuffer(CameraEvent.AfterForwardAlpha, _end);
            }

            internal Scene Scene { get; }

            /// <summary>
            /// Times the renders of one view: a warm-up that compiles every
            /// variant, then <see cref="TimedRounds"/> rounds of
            /// <see cref="TimedRenders"/> renders, each closed by a
            /// blocking GPU readback. Returns the median of the round
            /// means, so one disturbed round cannot move the value.
            /// </summary>
            internal (double MedianMilliseconds, long RecorderNanoseconds) Time(
                int size,
                float orthographicSize)
            {
                var target = Target(size, orthographicSize);
                try
                {
                    var recorder = _sampler.GetRecorder();
                    recorder.enabled = true;
                    for (var render = 0; render < WarmUpRenders; render++)
                    {
                        _camera.Render();
                    }

                    WaitForGpu(target, 1);
                    var means = new double[TimedRounds];
                    for (var round = 0; round < TimedRounds; round++)
                    {
                        var watch = Stopwatch.StartNew();
                        for (var render = 0; render < TimedRenders; render++)
                        {
                            _camera.Render();
                        }

                        WaitForGpu(target, 1);
                        watch.Stop();
                        means[round] = watch.Elapsed.TotalMilliseconds / TimedRenders;
                    }

                    Array.Sort(means);
                    return (means[TimedRounds / 2], recorder.gpuElapsedNanoseconds);
                }
                finally
                {
                    Release(target);
                }
            }

            /// <summary>
            /// One render of the view under the given anisotropic
            /// filtering mode, read back. The project mode is restored.
            /// </summary>
            internal Color32[] Capture(
                int size,
                float orthographicSize,
                AnisotropicFiltering filtering)
            {
                var saved = QualitySettings.anisotropicFiltering;
                var target = Target(size, orthographicSize);
                try
                {
                    QualitySettings.anisotropicFiltering = filtering;
                    _camera.Render();
                    return WaitForGpu(target, size);
                }
                finally
                {
                    QualitySettings.anisotropicFiltering = saved;
                    Release(target);
                }
            }

            private RenderTexture Target(int size, float orthographicSize)
            {
                var target = new RenderTexture(size, size, 24, RenderTextureFormat.ARGB32)
                {
                    antiAliasing = 1,
                };
                _camera.orthographicSize = orthographicSize;
                _camera.targetTexture = target;
                return target;
            }

            private void Release(RenderTexture target)
            {
                _camera.targetTexture = null;
                target.Release();
                UnityEngine.Object.DestroyImmediate(target);
            }

            public void Dispose()
            {
                _camera.RemoveAllCommandBuffers();
                _begin.Release();
                _end.Release();
                UnityEngine.Object.DestroyImmediate(_cameraObject);
                UnityEngine.Object.DestroyImmediate(_lightObject);
            }

            /// <summary>
            /// Blocks until the GPU finished every queued render, through
            /// a readback of the lower left square of the target with
            /// side <paramref name="side"/>, and returns its pixels.
            /// </summary>
            private static Color32[] WaitForGpu(RenderTexture target, int side)
            {
                var request = AsyncGPUReadback.Request(
                    target, 0, 0, side, 0, side, 0, 1, TextureFormat.RGBA32);
                request.WaitForCompletion();
                Assert.That(request.hasError, Is.False, "the GPU readback must complete");
                return request.GetData<Color32>().ToArray();
            }
        }
    }
}
