using System;
using System.Linq;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Presets;
using Alrauna.Amuse.Editor.Semantics.LilToon;
using Alrauna.Amuse.Runtime;
using nadena.dev.ndmf;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDKBase.Editor.BuildPipeline;
using Object = UnityEngine.Object;
using static Alrauna.Amuse.Tests.Editor.Build.MergeDaoIntegrationTests;

namespace Alrauna.Amuse.Tests.Editor.Build
{
    public sealed class CompilerTargetIntegrationTests : MergedConsumptionFixture
    {
        protected override string TempFolder => "Assets/AmuseTests_CompilerFabric";
        private enum Arm { Stack, Merge, NormalAtlas, Target }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void SavedAvatarComparesDisposableCopiesAndCancelDiscardsTheFirstArm(bool particles, bool corruptHistory)
        {
            RequireDaoIntegration();
            var scene = new Shared.TestTransientScope("Assets/AmuseTests_CompilerScene");
            var scope = new GatedObjects();
            string key = null;
            try
            {
                scene.EnsureTempFolder();
                AssetDatabase.CreateFolder("Assets", "AmuseTests_CompilerFabric");
                var root = scene.CreateSavedSceneRoot("Fabric");
                FixtureAvatarIdentity.AttachVrcDescriptor(root);
                var compiler = root.AddComponent<AmuseAvatarCompiler>();
                var material = NewHiddenFallbackLilToon(scope, "Equal", Color.white);
                var renderer = AddSkinnedHalf(scope, root, "Cloth", false, 2, material, material);
                renderer.probeAnchor = root.transform;
                renderer.sharedMesh.RecalculateNormals();
                renderer.localBounds = renderer.sharedMesh.bounds;
                AssetDatabase.CreateAsset(material, TempFolder + "/Fabric.mat");
                AssetDatabase.CreateAsset(renderer.sharedMesh, TempFolder + "/Fabric.asset");
                if (particles)
                {
                    var child = new GameObject("Effect");
                    child.transform.SetParent(root.transform, false);
                    child.AddComponent<ParticleSystem>();
                    var effect = new Material(Shader.Find("Unlit/Texture"));
                    AssetDatabase.CreateAsset(effect, TempFolder + "/Effect.mat");
                    child.GetComponent<ParticleSystemRenderer>().sharedMaterial = effect;
                }
                AttachAnimationFixture(root, "compare", clip => AssetDatabase.CreateAsset(clip, TempFolder + "/Fabric.anim"));
                AssetDatabase.SaveAssetIfDirty(root.GetComponent<Animator>().runtimeAnimatorController);
                scene.SaveOwnedScene();
                key = PlayModeBuildStore.ComputeAvatarKey(root.transform);
                CompilerComparison.Begin(compiler);
                CompilerComparison.Step();
                Assert.That(CompilerComparison.Running, Is.True, CompilerComparison.Status);
                CompilerComparison.Cancel();
                Assert.That(CompilerComparison.Current(compiler), Is.Null);
                Assert.That(CompilerHistory.Load(key), Is.Empty);
                var file = CompilerHistory.FileName(key);
                if (corruptHistory)
                {
                    System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file));
                    System.IO.File.WriteAllText(file, "{}");
                }
                CompilerComparison.Begin(compiler);
                for (int step = 0; step < 9 && CompilerComparison.Running; step++) CompilerComparison.Step();
                Assert.That(CompilerComparison.Running, Is.False);
                var result = CompilerComparison.Current(compiler);
                Assert.That(result, Is.Not.Null, CompilerComparison.Status);
                Assert.That(result.Options, Has.Length.EqualTo(1), "The stock and exact partition must share one SDK run.");
                if (particles)
                {
                    Assert.That(result.Control.Stats.Gaps.HasFlag(MeasurementGap.OtherRenderer), Is.True);
                    Assert.That(result.Options[0].Stats.Gaps.HasFlag(MeasurementGap.OtherRenderer), Is.True);
                    Assert.That(result.Selected, Is.SameAs(result.Options[0]), result.Options[0].Decision);
                    Assert.That(result.Control.Stats.Slots - result.Selected.Stats.Slots, Is.EqualTo(1));
                    if (corruptHistory)
                    {
                        Assert.That(result.HistorySaveFailed, Is.True);
                        Assert.That(System.IO.File.ReadAllText(file), Is.EqualTo("{}"));
                        AmuseAvatarCompilerEditorTests.CheckLiveDisplay(compiler, result);
                    }
                    else
                    {
                        var stored = CompilerHistory.Load(key).Single();
                        Assert.That(stored.Options[0].Stats.Gaps.HasFlag(MeasurementGap.OtherRenderer), Is.True);
                        Assert.That(stored.Options[0].Decision, Is.EqualTo(result.Options[0].Decision));
                        Assert.Throws<InvalidOperationException>(() => CompilerTargetCheck.UseOnce(compiler, stored));
                        CheckUnresolvedReviewKeepsOriginal(root, result);
                    }
                }
                else
                {
                    Assert.That(result.Control.Stats.Slots, Is.EqualTo(2));
                    Assert.That(result.Selected.Stats.Slots, Is.EqualTo(1));
                    Assert.That(result.Control.HasLocalCounts, Is.False);
                    Assert.That(result.Selected.HasLocalCounts, Is.True);
                    Assert.That(result.Selected.LocalSlotsBefore - result.Selected.LocalSlotsAfter, Is.EqualTo(1));
                    foreach (var expected in new[] { result.Control, result.Selected })
                    {
                        bool original = expected == result.Control;
                        var replay = CompilerComparison.Process(compiler,original,original ? null : expected.Layout,
                            result.Fingerprint,VRCBuildPipelineCallbacks.OnPreprocessAvatar);
                        if (!original)
                        {
                            Assert.That(expected.Discovery.Captures, Is.EqualTo(1));
                            Assert.That(replay.Discovery.Levels, Is.Zero);
                            Assert.That(replay.Discovery.Captures, Is.Zero);
                        }
                        Assert.That(replay.Layout, Is.EqualTo(expected.Layout));
                        Assert.That(expected.Output.FirstDifference(replay.Output), Is.Null, "Fresh SDK output section changed.");
                    }
                    var option = result.Selected;
                    var previous = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
                    int open = UnityEngine.SceneManagement.SceneManager.sceneCount;
                    CompilerComparison.BeginBenchmark(compiler,option,true);
                    CompilerComparison.Step();
                    CompilerComparison.Cancel();
                    Assert.That(CompilerComparison.Running, Is.False);
                    Assert.That(UnityEngine.SceneManagement.SceneManager.sceneCount, Is.EqualTo(open));
                    Assert.That(CompilerComparison.Current(compiler), Is.SameAs(result));
                    CompilerComparison.BeginBenchmark(compiler,option);
                    for (int block = 0; block < 180 && CompilerComparison.Running; block++) CompilerComparison.Step();
                    Assert.That(CompilerComparison.Running, Is.False);
                    Assert.That(option.Benchmark, Does.Contain("512px").And.Contain("4096px").And.Contain("53 degrees"), CompilerComparison.Status);
                    Assert.That(UnityEngine.SceneManagement.SceneManager.GetActiveScene(), Is.EqualTo(previous));
                    Assert.That(UnityEngine.SceneManagement.SceneManager.sceneCount, Is.EqualTo(open));
                    Assert.That(CompilerHistory.Load(key).Single().Options[0].Benchmark,Is.EqualTo(option.Benchmark));
                }
                Assert.That(renderer.sharedMaterials.Length, Is.EqualTo(2));
                Assert.That(root.scene.isDirty, Is.False);
                material.color = Color.red;
                Assert.That(CompilerComparison.Current(compiler), Is.Null);
                if (!corruptHistory) Assert.That(CompilerHistory.Load(key), Has.Count.EqualTo(1));
            }
            finally
            {
                CompilerComparison.Cancel();
                if (!string.IsNullOrEmpty(key)) System.IO.File.Delete(CompilerHistory.FileName(key));
                scene.TearDown();
                AssetDatabase.DeleteAsset(TempFolder);
                scope.Release();
            }
        }

        private void CheckUnresolvedReviewKeepsOriginal(GameObject source, CompilerComparisonResult result)
        {
            // Model a lost rating after an otherwise successful comparison, then replay the matching build.
            result.Options[0].Stats.Rank = null;
            result.Options[0].Stats.Gaps |= MeasurementGap.MissingRank;
            result.Choose();
            Assert.That(result.Selected, Is.SameAs(result.Control));
            var copy = Object.Instantiate(source);
            copy.name = source.name;
            try
            {
                using var output = new OverrideTemporaryDirectoryScope(TempFolder + "/Review");
                OptimizerMergeObservation.Reset();
                OptimizerMergeObservation.Enabled = true;
                typeof(CompilerTargetCheck).GetMethod("Start",
                    System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)
                    .Invoke(null, new object[] { null, source });
                Assert.That(VRCBuildPipelineCallbacks.OnPreprocessAvatar(copy), Is.True);
                var receipt = OptimizerMergeObservation.AfterAmuse.Receipt;
                Assert.That(receipt.Review, Is.SameAs(result));
                Assert.That(receipt.Bypass && receipt.Reached, Is.True);
                Assert.That(receipt.Changed, Is.Zero);
                Assert.That(CompilerSdkStats.Measure(copy).Slots, Is.EqualTo(result.Control.Stats.Slots));
            }
            finally
            {
                OptimizerMergeObservation.Reset();
                CompilerTargetCheck.Clear(copy);
                if (copy) Object.DestroyImmediate(copy);
            }
        }

        [TestCase(false, TestName = "AaoFabricRetainsPatternAndIndependentControl")]
        [TestCase(true, TestName = "D4rkWithModularAvatarRetainsPatternAndIndependentControl")]
        public void MeasureFabric(bool dao)
        {
            RequireDaoIntegration();
            Assert.That(EditorUserBuildSettings.activeBuildTarget, Is.EqualTo(BuildTarget.StandaloneWindows64));
            AssetDatabase.CreateFolder("Assets", "AmuseTests_CompilerFabric");
            var stack = Build(dao, Arm.Stack);
            var merge = Build(dao, Arm.Merge);
            var atlas = Build(dao, Arm.NormalAtlas);
            int ceiling = Math.Min(stack, Math.Min(merge, atlas)) - 1;
            Assert.That(ceiling, Is.Positive);
            Assert.That(Build(dao, Arm.Target, ceiling), Is.EqualTo(ceiling), "One less final SDK slot");
        }

        [Test]
        public void ProcessedFabricPreservesViewsAndAvoidsRepeatedRenderRegressions()
        {
            RequireDaoIntegration();
            AssetDatabase.CreateFolder("Assets", "AmuseTests_CompilerFabric");
            using var views = new CompilerFabricViews();
            int initial = Build(false, Arm.Stack, views: views);
            Assert.That(Build(false, Arm.Target, initial - 1, views), Is.EqualTo(initial - 1));
            views.Compare();
            views.Time(512);
            views.Time(4096);
        }

        private int Build(bool dao, Arm arm, int maximum = 0, CompilerFabricViews views = null)
        {
            var scope = new GatedObjects();
            var root = dao ? NewAvatar(scope, "Fabric") : FixtureAvatarIdentity.CreateOptedRoot("Fabric");
            var folder = TempFolder + "/" + arm;
            AssetDatabase.CreateFolder(TempFolder, arm.ToString());
            using var output = new OverrideTemporaryDirectoryScope(folder);
            bool ranDao = false;
            void Observe(string text, string trace, LogType type)
            {
                if (text.StartsWith("d4rkAvatarOptimizer optimizing avatar ", StringComparison.Ordinal)) ranDao = true;
            }
            try
            {
                var aao = dao ? null : root.AddComponent(Type.GetType(TraceAndOptimizeTypeName, true));
                var optimizer = root.GetComponent<AmuseAvatarOptimizer>();
                if (arm == Arm.Stack || arm == Arm.Target)
                {
                    Object.DestroyImmediate(optimizer);
                    if (arm == Arm.Target)
                    {
                        var settings = new SerializedObject(root.AddComponent<AmuseAvatarCompiler>());
                        settings.FindProperty("_useSlotTarget").boolValue = true;
                        settings.FindProperty("_maximumSlots").intValue = maximum;
                        settings.ApplyModifiedPropertiesWithoutUndo();
                    }
                }
                else
                {
                    var settings = new SerializedObject(optimizer);
                    if (arm == Arm.NormalAtlas)
                    {
                        Assert.That(PresetFileStore.TryLoadAll(out var presets, out _, out _), Is.True);
                        PresetApplier.Apply(presets.Single(p => p.Name == "Normal"), settings);
                        settings.FindProperty("_allowDrawOrderChange").boolValue = true;
                        settings.FindProperty("_atlasingEnabled").boolValue = true;
                    }
                    else
                    {
                        settings.FindProperty("_alphaSeparatorEnabled").boolValue = false;
                        settings.FindProperty("_extraMemoryMegabytes").intValue = 1;
                        settings.FindProperty("_allowDrawOrderChange").boolValue = false;
                    }
                    settings.FindProperty("_materialMergingEnabled").boolValue = true;
                    settings.ApplyModifiedPropertiesWithoutUndo();
                }

                var pivot = new GameObject("Pivot");
                pivot.transform.SetParent(root.transform, false);
                var pattern = new Texture2D(32, 32, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Repeat };
                for (int y = 0; y < 32; y++)
                for (int x = 0; x < 32; x++)
                    pattern.SetPixel(x, y, x < 7 ? Color.red : x + y < 34 ? Color.green : Color.blue);
                pattern.Apply();
                AssetDatabase.CreateAsset(pattern, TempFolder + "/" + arm + ".asset");
                var once = NewHiddenFallbackLilToon(scope, "Fabric 1", Color.white);
                once.mainTexture = pattern;
                var twice = scope.Track(new Material(once) { name = "Fabric 2" });
                twice.mainTextureScale = new Vector2(2, 1);
                Assert.That(LilToonNative.Admits(once) && LilToonNative.Admits(twice), Is.True);
                var fabric = AddSkinnedHalf(scope, pivot, "Cloth", false, 2, once, twice);
                var mesh = fabric.sharedMesh;
                mesh.Clear();
                mesh.vertices = new[] { Vector3.zero, Vector3.up, Vector3.right, Vector3.up,
                    new Vector3(1, 1, 0), Vector3.right };
                mesh.uv = mesh.vertices.Select(v => (Vector2)v).ToArray();
                mesh.subMeshCount = 2;
                mesh.SetTriangles(new[] { 0, 1, 2 }, 0);
                mesh.SetTriangles(new[] { 3, 4, 5 }, 1);
                mesh.RecalculateNormals();
                mesh.boneWeights = Enumerable.Repeat(new BoneWeight { weight0 = 1 }, 6).ToArray();
                mesh.bindposes = new[] { Matrix4x4.identity };
                fabric.localBounds = mesh.bounds;
                var accessory = AddSkinnedHalf(scope, root, "Trim", true, 1,
                    NewHiddenFallbackLilToon(scope, "Trim", Color.yellow));
                // A complete lighting setup avoids Thry's first-use anchor dialog.
                fabric.probeAnchor = root.transform;
                accessory.probeAnchor = root.transform;
                accessory.sharedMesh.RecalculateNormals();
                accessory.transform.localPosition = Vector3.right * 2;
                accessory.gameObject.SetActive(false);
                AttachAnimationFixture(root, arm.ToString(), clip =>
                {
                    clip.SetCurve("Pivot", typeof(Transform), "m_LocalPosition.x", AnimationCurve.Linear(0, 0, 1, 0.25f));
                    clip.SetCurve("Pivot", typeof(Transform), "localEulerAnglesRaw.z", AnimationCurve.Linear(0, 0, 1, 30));
                    clip.SetCurve("Trim", typeof(GameObject), "m_IsActive", new AnimationCurve(
                        new Keyframe(0, 0), new Keyframe(0.5f, 1), new Keyframe(1, 0)));
                });
                var before = AtlasEndToEndTests.RenderQuad(fabric);
                Assert.That(before.Any(c => c.r > c.b + 10) && before.Any(c => c.b > c.r + 10), Is.True);
                fabric.sharedMaterials = new[] { once, once };
                var wrong = AtlasEndToEndTests.RenderQuad(fabric);
                fabric.sharedMaterials = new[] { once, twice };
                Assert.That(AtlasEndToEndTests.LargestChannelDifference(before, wrong), Is.GreaterThan(16));
                var originalScale = twice.mainTextureScale;
                var sourceVertices = mesh.vertices;
                var sourceUv = mesh.uv;
                var sourcePattern = pattern.imageContentsHash;

                OptimizerMergeObservation.Reset();
                OptimizerMergeObservation.Enabled = true;
                Application.logMessageReceived += Observe;
                var clock = System.Diagnostics.Stopwatch.StartNew();
                Assert.That(VRCBuildPipelineCallbacks.OnPreprocessAvatar(root), Is.True);
                clock.Stop();
                Assert.That(OptimizerMergeObservation.AfterOptimizer, Is.Not.Null);
                Assert.That(OptimizerMergeObservation.AfterAmuse, Is.Not.Null);
                Assert.That(ranDao, Is.EqualTo(dao));
                if (!dao) Assert.That(aao == null, Is.True, "Trace and Optimize consumed its configuration");
                Assert.That(OptimizerMergeObservation.AfterOptimizer.RootHasAmuseComponent,
                    Is.EqualTo(arm == Arm.Merge || arm == Arm.NormalAtlas));
                var stats = CompilerSdkStats.Measure(root);
                Debug.Log($"Compiler fixture: {(dao ? "d4rk" : "AAO")} {arm}: SDK={stats.Slots} active={stats.ActiveSlots} materials={stats.Materials} rank={stats.Rank} mesh={stats.MeshBytes} textures={stats.TextureBytes} gaps={stats.Gaps} callbackMs={clock.ElapsedMilliseconds}");
                Assert.That(stats.HasSlots && stats.HasRank, Is.True, "SDK result unavailable");
                Assert.That(stats.Gaps, Is.EqualTo(MeasurementGap.None));
                var built = root.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                Assert.That(built.Length, Is.EqualTo(2));
                var cloth = built.Single(r => r.transform.IsChildOf(pivot.transform));
                Assert.That(accessory.sharedMaterials.Length, Is.EqualTo(1));
                Assert.That(accessory.enabled, Is.True);
                if (arm == Arm.Target)
                {
                    Assert.That(cloth.sharedMaterials.Length, Is.EqualTo(1));
                    Assert.That(cloth.sharedMaterial.passCount, Is.EqualTo(once.passCount));
                    Assert.That(cloth.sharedMesh.vertexCount, Is.EqualTo(sourceVertices.Length));
                    // AAO may save its own copy. AMUSE must reuse that exact input,
                    // not manufacture a second texture with the same pixels.
                    var prior = OptimizerMergeObservation.AfterOptimizer.Renderers.Single(r => r.MainImages.Count == 2);
                    var after = OptimizerMergeObservation.AfterAmuse;
                    Assert.That(after.Renderers.Single(r => r.RendererName == prior.RendererName).MainImages.Single(),
                        Is.SameAs(prior.MainImages[0]));
                    Assert.That(cloth.sharedMaterial.mainTexture.imageContentsHash, Is.EqualTo(sourcePattern));
                    Assert.That(after.Receipt.Late, Is.EqualTo(stats.Slots), "late guard and returned SDK dispatcher disagree");
                    Assert.That(mesh.vertices, Is.EqualTo(sourceVertices));
                    Assert.That(mesh.uv, Is.EqualTo(sourceUv));
                    Assert.That(twice.mainTextureScale, Is.EqualTo(originalScale));
                    Assert.That(pattern.imageContentsHash, Is.EqualTo(sourcePattern));
                }
                views?.Keep(cloth);
                Assert.That(AtlasEndToEndTests.LargestChannelDifference(before, AtlasEndToEndTests.RenderQuad(built[0])), Is.LessThanOrEqualTo(1));
                var motion = root.GetComponent<VRCAvatarDescriptor>().baseAnimationLayers
                    .Where(l => l.animatorController != null).SelectMany(l => l.animatorController.animationClips)
                    .First(c => AnimationUtility.GetCurveBindings(c).Any(b => b.path == "Pivot"));
                foreach (float time in new[] { 0f, 0.5f, 1f })
                {
                    motion.SampleAnimation(root, time);
                    Assert.That(pivot.transform.parent, Is.SameAs(root.transform));
                    Assert.That(cloth.enabled && cloth.gameObject.activeInHierarchy, Is.True);
                    Assert.That(accessory.enabled, Is.True);
                    Assert.That(pivot.transform.localPosition.x, Is.EqualTo(0.25f * time).Within(0.001f));
                    Assert.That(Quaternion.Angle(pivot.transform.localRotation, Quaternion.Euler(0, 0, 30 * time)), Is.LessThan(0.1f));
                    Assert.That(accessory.gameObject.activeSelf, Is.EqualTo(time == 0.5f));
                }
                return stats.Slots;
            }
            finally
            {
                Application.logMessageReceived -= Observe;
                OptimizerMergeObservation.Reset();
                Object.DestroyImmediate(root);
                scope.Release();
                if (dao) DeleteD4rkOutput();
            }
        }
        [Test]
        public void DetailNeedsAVisibleApprovedInputAndNeverEditsTheOriginal()
        {
            RequireDaoIntegration();
            var scene = new Shared.TestTransientScope("Assets/AmuseTests_Detail");
            var scope = new GatedObjects();
            string key = null;
            try
            {
                scene.EnsureTempFolder();
                var root = scene.CreateSavedSceneRoot("Detail");
                FixtureAvatarIdentity.AttachVrcDescriptor(root);
                var compiler = root.AddComponent<AmuseAvatarCompiler>();
                var material = NewHiddenFallbackLilToon(scope,"Color",Color.white);
                var texture = Shared.TestTextureImport.WritePng("Assets/AmuseTests_Detail/Color.png",512,512,
                    Enumerable.Range(0,512*512).Select(i => (i%512/16 + i/8192)%2 == 0 ? new Color32(220,10,10,255) : new Color32(10,10,230,255)).ToArray(),
                    t => { t.mipmapEnabled = t.isReadable = true; t.textureCompression = TextureImporterCompression.Uncompressed; });
                material.mainTexture = texture;
                var renderer = AddSkinnedHalf(scope,root,"Textile",false,1,material);
                renderer.probeAnchor = root.transform;
                renderer.sharedMesh.RecalculateNormals();
                // Set physical bounds before saving. The first camera render otherwise initializes them on the source.
                renderer.localBounds = renderer.sharedMesh.bounds;
                AssetDatabase.CreateAsset(material,"Assets/AmuseTests_Detail/Material.mat");
                AssetDatabase.CreateAsset(renderer.sharedMesh,"Assets/AmuseTests_Detail/Geometry.asset");
                scene.SaveOwnedScene();
                key = PlayModeBuildStore.ComputeAvatarKey(root.transform);
                CompilerComparison.Begin(compiler,1);
                for (int i = 0; i < 9 && CompilerComparison.Running; i++) CompilerComparison.Step();
                var result = CompilerComparison.Current(compiler);
                Assert.That(result, Is.Not.Null, CompilerComparison.Status);
                Assert.That(result.Selected, Is.SameAs(result.Control));
                var reduced = result.Options.FirstOrDefault(o => o.Changes?.Any(c => c.Request.MaxDroppedMips == 1) == true);
                Assert.That(reduced, Is.Not.Null,string.Join(" ",result.Options.Select(o => o.Reason)));
                var row = reduced.Changes.Single();
                Assert.That(CompilerComparison.View(row).Visible, Is.True);
                Assert.That(CompilerComparison.View(row).Reduced, Is.Not.Null);
                Assert.Throws<InvalidOperationException>(() => CompilerComparison.Approve(compiler,reduced));
                row.AcceptDetail = true;
                CompilerComparison.Approve(compiler,reduced);
                Assert.That(result.Selected, Is.SameAs(reduced),reduced.Decision);
                Assert.That(new CompilerPermissions(key).Allows(row.Request), Is.True);
                Assert.That(CompilerHistory.Load(key).Single().Selected.Layout, Is.EqualTo(reduced.Layout));
                Assert.That(result.Options.Single(o => o.Changes?.Any(c => c.Request.MaxDroppedMips == 2) == true).Approved,Is.False);
                AmuseAvatarCompilerEditorTests.CheckLiveDisplay(compiler,result);
                Assert.That(material.mainTexture, Is.SameAs(texture));
                Assert.That(texture.width, Is.EqualTo(512));
                Assert.That(root.scene.isDirty, Is.False);
                new CompilerPermissions(key).Update(Array.Empty<CompilerPermissions.Grant>(),"*");
                Assert.That(CompilerComparison.Current(compiler), Is.Null);
            }
            finally
            {
                CompilerComparison.Cancel();
                CompilerComparison.ReleasePreviews();
                if (!string.IsNullOrEmpty(key))
                {
                    System.IO.File.Delete(CompilerHistory.FileName(key));
                    System.IO.File.Delete(CompilerPermissions.FileName(key));
                }
                scene.TearDown();
                scope.Release();
            }
        }

        [TestCase(false,0)]
        [TestCase(true,0)]
        [TestCase(false,1)]
        [TestCase(false,2)]
        [TestCase(false,3)]
        [TestCase(false,4)]
        public void DifferentStreamedBaseNormalAndMaskKeepTheirOwnImagesInOneFinalSlot(bool visibleFallback,int stack)
        {
            RequireDaoIntegration();
            const string folder = "Assets/AmuseTests_PairedImages";
            var scene = new Shared.TestTransientScope(folder);
            var scope = new GatedObjects();
            string key = null;
            try
            {
                scene.EnsureTempFolder();
                var root = scene.CreateSavedSceneRoot("Surfaces");
                FixtureAvatarIdentity.AttachVrcDescriptor(root);
                var compiler = root.AddComponent<AmuseAvatarCompiler>();
                JsonUtility.FromJsonOverwrite("{\"_extraMeshKiB\":64,\"_extraShaderReads\":4,\"_extraSkinnedVertices\":4,\"_useSlotTarget\":true,\"_maximumSlots\":1}",compiler);
                var materials = new Material[2];
                var images = new Texture2D[2,3];
                var matcap = Shared.TestTextureImport.WritePng(folder + "/Reflection.png",128,128,
                    Enumerable.Range(0,128*128).Select(p => new Color32((byte)(2*(p%128)),(byte)(255-2*(p%128)),40,255)).ToArray(),
                    t => t.textureCompression = TextureImporterCompression.Uncompressed);
                string[] names = { "_MainTex","_BumpMap","_MatCapBlendMask" };
                for (int i = 0; i < 2; i++)
                {
                    var m = materials[i] = NewHiddenFallbackLilToon(scope,"Part" + i,Color.white);
                    if (visibleFallback) m.SetOverrideTag("VRCFallback","Standard");
                    m.SetFloat("_UseBumpMap",1);
                    m.SetFloat("_UseMatCap",1);
                    m.SetTexture("_MatCapTex",matcap);
                    m.SetFloat("_MatCapEnableLighting",0);
                    m.SetFloat("_MatCapBlendMode",0);
                    m.SetFloat("_UseShadow",1);
                    m.SetFloat("_ShadowMaskType",0);
                    for (int channel = 0; channel < 3; ++channel)
                    {
                        var pixels = Enumerable.Range(0,128 * 128).Select(p =>
                        {
                            byte v = (byte)(((p / 2048 + p % 128 / 16 + i) & 1) == 0 ? 24 : 212);
                            return channel == 0 ? new Color32(v,60,(byte)(255-v),255) : channel == 1 ?
                                new Color32(v,128,240,255) : new Color32(v,v,v,255);
                        }).ToArray();
                        var image = Shared.TestTextureImport.WritePng($"{folder}/Input{i}_{channel}.png",128,128,pixels,t =>
                        {
                            t.mipmapEnabled = true;
                            t.streamingMipmaps = true;
                            t.isReadable = true;
                            t.sRGBTexture = channel == 0;
                            t.textureCompression = TextureImporterCompression.Uncompressed;
                            if (channel == 1) t.textureType = TextureImporterType.NormalMap;
                        });
                        Assert.That(image.streamingMipmaps, Is.True);
                        m.SetTexture(names[channel],images[i,channel] = image);
                    }
                    AssetDatabase.CreateAsset(m,$"{folder}/Surface{i}.mat");
                }
                var skin = AddSkinnedHalf(scope,root,"Cloth",false,2,materials);
                skin.probeAnchor = root.transform;
                skin.sharedMesh.RecalculateNormals();
                skin.sharedMesh.RecalculateTangents();
                // Match imported mesh metadata. The SDK recomputes this on generated mesh serialization.
                skin.sharedMesh.RecalculateUVDistributionMetrics();
                skin.localBounds = skin.sharedMesh.bounds;
                AssetDatabase.CreateAsset(skin.sharedMesh,folder + "/Surface.asset");
                if (stack != 0)
                {
                    AssetDatabase.CreateFolder("Assets","AmuseTests_CompilerFabric");
                    AttachAnimationFixture(root,"pair",clip => AssetDatabase.CreateAsset(clip,folder + "/Pair.anim"));
                    AssetDatabase.SaveAssetIfDirty(root.GetComponent<Animator>().runtimeAnimatorController);
                    if ((stack & 1) != 0) root.AddComponent(Type.GetType(TraceAndOptimizeTypeName,true));
                    if (stack >= 2) Shared.D4rkTestFixture.AddStandard(root,settings =>
                    {
                        settings.FindProperty("DoAutoSettings").boolValue = false;
                        if (stack == 4) settings.FindProperty("settings.MergeDifferentPropertyMaterials").boolValue = true;
                    });
                }
                scene.SaveOwnedScene();
                key = PlayModeBuildStore.ComputeAvatarKey(root.transform);
                CompilerComparison.Begin(compiler,visibleFallback ? 4 : 0);
                for (int i = 0; i < 10 && CompilerComparison.Running; ++i) CompilerComparison.Step();
                var result = CompilerComparison.Current(compiler);
                Assert.That(result, Is.Not.Null,CompilerComparison.Status);
                if (stack == 4)
                {
                    Assert.That(result.Options.Any(a => a.Label == "Independent texture sets"),Is.False);
                    Assert.That(result.Selected,Is.SameAs(result.Control));
                    return;
                }
                Assert.That(result.Control.Stats.Slots, Is.EqualTo(2));
                var option = result.Options.FirstOrDefault(a => a.Stats?.Slots == 1 && a.Label == "Independent texture sets");
                Assert.That(option, Is.Not.Null,string.Join(" ",result.Options.Select(o => o.Label + ": " + o.Reason + " " + o.Decision)));
                Assert.That(option.Stats.StreamingBytes, Is.EqualTo(result.Control.Stats.StreamingBytes).And.Positive);
                Assert.That(result.Selected, Is.SameAs(result.Control),"Additional reads require a benchmark.");
                Assert.That(option.RequiresBenchmark, Is.True);
                Assert.That(option.RequiresApproval, Is.EqualTo(visibleFallback));
                if (visibleFallback)
                {
                    Assert.That(option.Changes.Length, Is.EqualTo(2));
                    Assert.That(option.Changes.All(r => r.Request.SimplerFallback && CompilerComparison.View(r).Visible), Is.True);
                    Assert.Throws<InvalidOperationException>(() => CompilerComparison.Approve(compiler,option));
                    foreach (var row in option.Changes) row.AcceptFallback = true;
                    CompilerComparison.Approve(compiler,option);
                    Assert.That(CompilerComparison.Current(compiler), Is.Null);
                    CompilerComparison.Begin(compiler);
                    for (int i = 0; i < 10 && CompilerComparison.Running; ++i) CompilerComparison.Step();
                    result = CompilerComparison.Current(compiler);
                    Assert.That(result,Is.Not.Null,CompilerComparison.Status);
                    option = result.Options.Single(a => a.Label == "Independent texture sets");
                    Assert.That(option.Approved,Is.True);
                    AmuseAvatarCompilerEditorTests.CheckLiveDisplay(compiler,result);
                }
                Assert.That(option.Decision,Does.Contain("Benchmark"),result.Control.Stats.Details + " / " + option.Stats.Details);
                using (var lease = new CompilerBuildCopy())
                using (var views = new CompilerFabricViews())
                {
                    var repeated = CompilerComparison.Process(compiler,false,option.Layout,result.Fingerprint,
                        VRCBuildPipelineCallbacks.OnPreprocessAvatar,lease);
                    Assert.That(option.Output.FirstDifference(repeated.Output),Is.Null);
                    var draw = lease.Root.GetComponentInChildren<SkinnedMeshRenderer>();
                    Assert.That(draw.sharedMaterials.Length, Is.EqualTo(1));
                    var output = draw.sharedMaterial;
                    Assert.That(output.GetTexturePropertyNameIDs().Select(k => output.GetTexture(k)).OfType<Texture2DArray>(),Is.Empty);
                    Assert.That(output.GetTag("VRCFallback",false),Is.EqualTo(visibleFallback ? "Standard" : "Hidden"));
                    foreach (var image in images) Assert.That(output.GetTexturePropertyNameIDs().Any(k => output.GetTexture(k) == image),Is.True);
                    views.Keep(skin);
                    views.Keep(draw);
                    if (stack == 0)
                    {
                        string path = folder + "/Reload.mat";
                        var serialized = new Material(output);
                        AssetDatabase.CreateAsset(serialized,path);
                        AssetDatabase.SaveAssetIfDirty(serialized);
                        Resources.UnloadAsset(serialized);
                        var loaded = AssetDatabase.LoadAssetAtPath<Material>(path);
                        Assert.That(loaded.shader,Is.EqualTo(output.shader));
                        foreach (var image in images)
                        {
                            Assert.That(image.streamingMipmaps,Is.True);
                            Assert.That(loaded.GetTexturePropertyNameIDs().Any(k => loaded.GetTexture(k) == image),Is.True);
                        }
                    }
                    views.CheckTextureSets();
                }
                CompilerComparison.BeginBenchmark(compiler,option,true);
                for (int block = 0; block < 160 && CompilerComparison.Running; ++block) CompilerComparison.Step();
                Assert.That(option.Timing,Is.EqualTo(RenderCheck.NoSlowdown).Or.EqualTo(RenderCheck.Slower),CompilerComparison.Status);
                Assert.That(result.Selected,Is.SameAs(option.Slower ? result.Control : option));
                if (visibleFallback)
                {
                    new CompilerPermissions(key).Update(Array.Empty<CompilerPermissions.Grant>(),option.Changes[0].Request.Scope);
                    Assert.That(CompilerComparison.Current(compiler), Is.Null);
                }
                Assert.That(skin.sharedMaterials, Is.EqualTo(materials));
                Assert.That(root.scene.isDirty,Is.False);
            }
            finally
            {
                CompilerComparison.Cancel();
                CompilerComparison.ReleasePreviews();
                if (!string.IsNullOrEmpty(key))
                {
                    System.IO.File.Delete(CompilerHistory.FileName(key));
                    System.IO.File.Delete(CompilerPermissions.FileName(key));
                }
                scene.TearDown();
                scope.Release();
            }
        }
        [TestCase(false,false)]
        [TestCase(false,true)]
        [TestCase(true,false)]
        public void DownstreamSharingIsCreditedOnlyWhenFinalSlotsFall(bool differentImages,bool sharedCorners)
        {
            RequireDaoIntegration();
            const string folder = "Assets/AmuseTests_SharedInputs";
            var scene = new Shared.TestTransientScope(folder);
            var scope = new GatedObjects();
            string key = null;
            try
            {
                scene.EnsureTempFolder();
                var root = scene.CreateSavedSceneRoot("Shared");
                FixtureAvatarIdentity.AttachVrcDescriptor(root);
                var compiler = root.AddComponent<AmuseAvatarCompiler>();
                JsonUtility.FromJsonOverwrite("{\"_extraMeshKiB\":64,\"_extraShaderReads\":2,\"_useSlotTarget\":true,\"_maximumSlots\":1}",compiler);
                Shared.D4rkTestFixture.AddStandard(root,so => so.FindProperty("DoAutoSettings").boolValue = false);
                AssetDatabase.CreateFolder("Assets","AmuseTests_CompilerFabric");
                AttachAnimationFixture(root,"sharing",clip => AssetDatabase.CreateAsset(clip,folder + "/Share.anim"));
                AssetDatabase.SaveAssetIfDirty(root.GetComponent<Animator>().runtimeAnimatorController);
                var source = new Material[2];
                for (int i = 0; i < 2; ++i)
                {
                    var m = NewHiddenFallbackLilToon(scope,"Input" + i,Color.white);
                    m.mainTexture = Shared.TestTextureImport.WritePng($"{folder}/Image{i}.png",32,32,
                        Enumerable.Range(0,1024).Select(p => (p % 32 < 16) == (i == 0) ? new Color32(240,24,32,255) : new Color32(32,24,240,255)).ToArray(),
                        t => { t.mipmapEnabled = true; t.textureCompression = TextureImporterCompression.Uncompressed; });
                    AssetDatabase.CreateAsset(m,$"{folder}/Input{i}.mat");
                    source[i] = m;
                    var part = AddSkinnedHalf(scope,root,"Part" + i,i != 0,differentImages ? 1 : 2,
                        differentImages ? new[] { m } : new[] { source[0],source[0] });
                    if (!differentImages && !sharedCorners)
                    {
                        // Shared corners would give AMUSE a real saving: d4rk splits them at slot boundaries.
                        var mesh = part.sharedMesh;
                        var order = mesh.GetTriangles(0).Concat(mesh.GetTriangles(1)).ToArray();
                        var vertices = mesh.vertices;
                        var uv = mesh.uv;
                        mesh.vertices = order.Select(v => vertices[v]).ToArray();
                        mesh.uv = order.Select(v => uv[v]).ToArray();
                        mesh.boneWeights = Enumerable.Repeat(new BoneWeight { weight0 = 1 },6).ToArray();
                        mesh.SetTriangles(new[] { 0,1,2 },0);
                        mesh.SetTriangles(new[] { 3,4,5 },1);
                    }
                    part.probeAnchor = root.transform;
                    part.sharedMesh.RecalculateNormals();
                    part.sharedMesh.RecalculateTangents();
                    part.localBounds = part.sharedMesh.bounds;
                    AssetDatabase.CreateAsset(part.sharedMesh,$"{folder}/Part{i}.asset");
                }
                scene.SaveOwnedScene();
                key = PlayModeBuildStore.ComputeAvatarKey(root.transform);
                CompilerComparison.Begin(compiler);
                for (int i = 0; i < 10 && CompilerComparison.Running; ++i) CompilerComparison.Step();
                var result = CompilerComparison.Current(compiler);
                Assert.That(result,Is.Not.Null,CompilerComparison.Status);
                string reasons = string.Join(" ",result.Options.Select(a => a.Label + ": " + a.Reason + " " + a.Decision));
                var option = result.Options.FirstOrDefault(a => a.Status == ArmStatus.Measured &&
                    (differentImages ? a.Label == "Independent texture sets" : a.LocalSlotsBefore > a.LocalSlotsAfter));
                Assert.That(option,Is.Not.Null,reasons);
                Assert.That(result.Selected,Is.SameAs(sharedCorners ? option : result.Control),reasons + " original=" + result.Control.Stats.Slots +
                    " final=" + option.Stats.Slots + " delta=" + string.Join(",",option.Change));
                Assert.That(option.Stats.Slots,Is.EqualTo(1));
                Assert.That(result.Control.Stats.Slots,Is.EqualTo(differentImages ? 2 : 1));
                if (sharedCorners)
                {
                    Assert.That(option.Stats.MeshBytes,Is.LessThan(result.Control.Stats.MeshBytes));
                    Assert.That(option.Stats.Slots,Is.EqualTo(result.Control.Stats.Slots));
                }
                if (differentImages)
                {
                    Assert.That(option.LocalSlotsBefore,Is.EqualTo(option.LocalSlotsAfter));
                    Assert.That(option.Decision,Does.Contain("Benchmark"));
                }
            }
            finally
            {
                CompilerComparison.Cancel();
                if (!string.IsNullOrEmpty(key)) System.IO.File.Delete(CompilerHistory.FileName(key));
                scene.TearDown();
                scope.Release();
            }
        }
    }
}
