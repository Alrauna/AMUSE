using System;
using System.Linq;
using Alrauna.Amuse.Runtime;
using Alrauna.Amuse.Editor.Core.Merge;
using nadena.dev.ndmf;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using VRC.SDK3.Avatars.Components;
using VRC.SDKBase.Editor.BuildPipeline;
using Object = UnityEngine.Object;

namespace Alrauna.Amuse.Editor.Build
{
    [InitializeOnLoad]
    internal static class CompilerComparison
    {
        private static AmuseAvatarCompiler owner, reviewed;
        private static CompilerComparisonResult working, complete;
        private static GameObject copy;
        private static CompilerTargetCheck.Receipt late;
        private static bool stopping;
        internal static string RequestedId { get; private set; }
        private static string[] remaining;
        private static CompilerTargetCheck.Replay[] plans;
        internal static CompilerTargetCheck.Replay Replay(string id) => id == null ? null :
            (working != null ? plans?.FirstOrDefault(p => p.Id == id) : complete?.Options.FirstOrDefault(a => a.Layout == id)?.Replay);
        private static int completed;
        private static string avatarKey;
        internal static string ActiveKey => avatarKey;
        internal static int Explore { get; private set; }
        private static readonly System.Collections.Generic.Dictionary<string, CompilerPreview> previews = new();
        internal static CompilerPreview View(CompilerDetail change) => previews.TryGetValue(change.PreviewKey,out var view) ? view : null;
        internal static void ReleasePreviews()
        {
            foreach (var view in previews.Values) view.Dispose();
            previews.Clear();
        }
        internal static void Preview(CompilerDetail change, Renderer renderer, int slot, Mesh before, Mesh after,
            Material material, int destination)
        {
            if (previews.ContainsKey(change.PreviewKey)) return;
            var view = new CompilerPreview { Fallback = change.Request.SimplerFallback };
            previews.Add(change.PreviewKey,view);
            view.Capture(renderer,slot,before,after,material,destination);
        }
        internal static void Approve(AmuseAvatarCompiler compiler, CompilerArm arm)
        {
            var result = Current(compiler);
            if (result == null || !result.Options.Contains(arm) || arm.Changes == null || arm.Status != ArmStatus.Measured)
                throw new InvalidOperationException("Compare the current avatar before approving a change.");
            var changes = arm.Changes.Where(row => (!row.Request.SimplerFallback || row.AcceptFallback) && (row.Request.MaxDroppedMips == 0 || row.AcceptDetail) &&
                (row.Request.Impact == StreamingImpact.Preserved || row.AcceptStreaming)).ToArray();
            if (changes.Length == 0 || changes.Any(c => View(c)?.Visible != true ||
                c.Request.MaxDroppedMips > 0 && (!View(c).Original || !View(c).Reduced)))
                throw new InvalidOperationException("Check each visible preview before approving a change.");
            var grants = new CompilerPermissions(avatarKey);
            if (grants.Revision != result.PermissionRevision) throw new InvalidOperationException("Texture permissions changed.");
            grants.Update(changes.Select(c => c.Request));
            if (changes.Length != arm.Changes.Length || changes.Any(c => c.Request.SimplerFallback))
            {
                complete = null;
                reviewed = null;
                ReleasePreviews();
                Status = "Selected inputs approved. Compare again for the changed set.";
            }
            else
            {
                foreach (var option in result.Options)
                    if (option.Changes != null) option.Approved = option.Changes.All(c => grants.Allows(c.Request));
                result.PermissionRevision = grants.Revision;
                result.Choose(SurfaceLayoutBuild.PolicyOf(compiler));
                SaveResult(result,true);
                Status = result.Verdict;
            }
            Changed?.Invoke();
        }
        internal static string Status { get; private set; }
        private static CompilerBenchmark benchmark;
        private static int built;
        internal static bool Benchmarking => benchmark != null;
        internal static void StartBenchmark(AmuseAvatarCompiler compiler, CompilerArm option)
        {
            if (EditorUtility.DisplayDialog("Benchmark this layout",
                "Rebuild two temporary copies locally and render paired views? Tools may update generated assets. Nothing is uploaded.",
                "Benchmark", "Cancel")) BeginBenchmark(compiler,option);
        }
        internal static void BeginBenchmark(AmuseAvatarCompiler compiler, CompilerArm option, bool small = false)
        {
            if (Running) throw new InvalidOperationException("A comparison is already running.");
            Check(compiler);
            var review = Current(compiler);
            if (review == null || !review.Options.Contains(option) || option.Status != ArmStatus.Measured ||
                option.Layout == "unchanged" || !option.Stats.HasSlots || !review.Control.Stats.HasSlots)
                throw new InvalidOperationException("Compare a distinct layout first.");
            CompilerTargetCheck.Revoke();
            owner = compiler;
            stopping = false;
            built = 0;
            Explore = option.RequiresApproval ? 7 : 0;
            if (option.RequiresBenchmark)
            {
                option.Timing = RenderCheck.NotRun;
                review.Choose(SurfaceLayoutBuild.PolicyOf(compiler));
            }
            benchmark = small ? new CompilerBenchmark(option,64,128,2,2) : new CompilerBenchmark(option);
            Status = "Rebuilding the original stack";
            EditorApplication.update += Step;
            Changed?.Invoke();
        }
        private static void BenchmarkStep()
        {
            try
            {
                if (built < 2)
                {
                    if (Current(owner) == null) throw new InvalidOperationException("Comparison inputs changed.");
                    bool control = built == 0;
                    var expected = control ? complete.Control : benchmark.Option;
                    var retained = benchmark.Builds[built];
                    var actual = Process(owner,control,control ? null : expected.Layout,complete.Fingerprint,
                        VRCBuildPipelineCallbacks.OnPreprocessAvatar,retained);
                    if (actual.Status != ArmStatus.Measured || actual.Layout != expected.Layout ||
                        actual.Stats.Slots != expected.Stats.Slots || Current(owner) == null)
                        throw new InvalidOperationException("Benchmark output changed. Compare again.");
                    var difference = expected.Output.FirstDifference(actual.Output);
                    if (difference != null) throw new InvalidOperationException($"Benchmark output changed: {difference}. Compare again.");
                    retained.Root.SetActive(false);
                    built++;
                    Status = built == 1 ? "Rebuilding the selected layout" : "Preparing paired views";
                }
                else if (benchmark.Advance(out string message)) Status = message;
                else
                {
                    if (Current(owner) == null) throw new InvalidOperationException("Comparison inputs changed.");
                    benchmark.Option.Benchmark = benchmark.Summary;
                    benchmark.Option.Slower = benchmark.Slower;
                    benchmark.Option.Timing = benchmark.Partial ? RenderCheck.Partial :
                        benchmark.Slower ? RenderCheck.Slower : RenderCheck.NoSlowdown;
                    complete.Choose(SurfaceLayoutBuild.PolicyOf(owner));
                    SaveResult(complete,true);
                    Finish("Benchmark complete. " + complete.Verdict);
                    return;
                }
                if (stopping) { Finish("Benchmark canceled."); return; }
                Changed?.Invoke();
            }
            catch (Exception error)
            {
                Finish("Benchmark stopped. " + error.Message);
                Debug.LogException(error);
            }
        }
        internal static bool Running => working != null || Benchmarking;
        internal static event Action Changed;
        internal static bool Measuring(GameObject root) => ReferenceEquals(copy, root);
        internal static void Record(GameObject root, CompilerTargetCheck.Receipt receipt)
        {
            if (Measuring(root)) late = receipt;
        }
        internal static string FailureFor(string key) =>
            key == avatarKey && !Running && complete == null ? Status : null;

        internal static CompilerComparisonResult Current(AmuseAvatarCompiler compiler)
        {
            if (!compiler || compiler != reviewed || complete == null) return null;
            if (PlayModeBuildStore.ComputeAvatarKey(compiler.transform) == avatarKey &&
                complete.PermissionRevision == new CompilerPermissions(avatarKey).Revision &&
                complete.Fingerprint == CompilerInputs.Signature(compiler.gameObject)) return complete;
            ReleasePreviews();
            CompilerTargetCheck.Revoke();
            reviewed = null;
            complete = null;
            Status = "Inputs changed. Compare again.";
            return null;
        }

        static CompilerComparison()
        {
            AssemblyReloadEvents.beforeAssemblyReload += ReleasePreviews;
            AssemblyReloadEvents.beforeAssemblyReload += Cancel;
            EditorApplication.playModeStateChanged += _ => Cancel();
        }

        internal static void Start(AmuseAvatarCompiler compiler, int explore = 0)
        {
            if (Running) throw new InvalidOperationException("A comparison is already running.");
            Check(compiler);
            if (!EditorUtility.DisplayDialog("Find layouts", "Compare the original stack and up to eight layouts on temporary copies? Other tools may update caches and generated files. Nothing will be uploaded.", "Compare", "Cancel")) return;
            Begin(compiler, explore);
        }
        private static string Check(AmuseAvatarCompiler c)
        {
            if (Running && c != owner || BuildPipeline.isBuildingPlayer || CompilerTargetCheck.Building ||
                EditorApplication.isCompiling || EditorApplication.isPlayingOrWillChangePlaymode ||
                EditorUserBuildSettings.activeBuildTarget != BuildTarget.StandaloneWindows64)
                throw new InvalidOperationException("Wait for an idle Windows PC Editor.");
            if (!c || !c.isActiveAndEnabled || c.transform.parent || !c.GetComponent<VRCAvatarDescriptor>() ||
                c.GetComponent<AmuseAvatarOptimizer>() || c.GetComponentsInChildren<AmuseAvatarCompiler>(true).Length != 1)
                throw new InvalidOperationException("Use one enabled compiler on an active avatar root with a descriptor.");
            if (!SurfaceLayoutBuild.PolicyOf(c).Valid) throw new InvalidOperationException(CompilerPolicy.Invalid);
            if (c._useSlotTarget && c._maximumSlots < 1) throw new InvalidOperationException("Enter a slot limit of at least 1.");
            var key = PlayModeBuildStore.ComputeAvatarKey(c.transform);
            if (string.IsNullOrEmpty(key)) throw new InvalidOperationException("Save the avatar scene before comparing.");
            return key;
        }
        internal static void Begin(AmuseAvatarCompiler compiler, int explore = 0)
        {
            if (Running) throw new InvalidOperationException("A comparison is already running.");
            avatarKey = Check(compiler);
            ReleasePreviews();
            Explore = explore;
            owner = compiler;
            reviewed = null;
            complete = null;
            CompilerTargetCheck.Revoke();
            stopping = false;
            completed = 0;
            remaining = Array.Empty<string>();
            working = new CompilerComparisonResult
            {
                PermissionRevision = new CompilerPermissions(avatarKey).Revision,
                Timestamp = DateTime.UtcNow.ToString("u"), Fingerprint = CompilerInputs.Signature(owner.gameObject),
                Versions = CompilerInputs.Versions, Goal = owner._useSlotTarget ? owner._maximumSlots : 0
            };
            Status = "Comparing the original stack";
            EditorApplication.update += Step;
            Changed?.Invoke();
        }
        internal static void Cancel()
        {
            if (!Running) return;
            stopping = true;
            if (copy) { Status = "Stopping after this build"; Changed?.Invoke(); }
            else Finish(Benchmarking ? "Benchmark canceled." : "Comparison canceled. Previous results are stale.");
        }
        private static void Finish(string status)
        {
            EditorApplication.update -= Step;
            var session = benchmark;
            benchmark = null;
            Status = status;
            if (complete == null) ReleasePreviews();
            Explore = 0;
            owner = null;
            working = null;
            plans = null;
            session?.Dispose();
            Changed?.Invoke();
        }
        private static void SaveResult(CompilerComparisonResult result, bool replace)
        {
            try
            {
                CompilerHistory.Save(avatarKey,result,replace);
                result.HistorySaveFailed = false;
            }
            catch (Exception error) when (error is System.IO.IOException or System.IO.InvalidDataException or UnauthorizedAccessException)
            { result.HistorySaveFailed = true; }
        }

        private static void VerifySource()
        {
            if (Check(owner) != avatarKey || new CompilerPermissions(avatarKey).Revision != working.PermissionRevision ||
                CompilerInputs.Signature(owner.gameObject) != working.Fingerprint)
                throw new InvalidOperationException("Inputs changed. Compare again.");
        }
        internal static void Step()
        {
            if (!Running || copy) return;
            if (Benchmarking) { BenchmarkStep(); return; }
            try
            {
                VerifySource();
                bool control = working.Control == null;
                var request = completed == 0 ? null : remaining[completed - 1];
                var arm = Process(owner, control, request, working.Fingerprint, VRCBuildPipelineCallbacks.OnPreprocessAvatar);
                if (stopping) { Finish("Comparison canceled. Previous results are stale."); return; }
                VerifySource();
                if (control)
                {
                    working.Control = arm;
                    Status = "Discovering and comparing layouts";
                    Changed?.Invoke();
                    return;
                }
                if (completed == 0) working.Options = new CompilerArm[remaining.Length + 1];
                working.Options[completed++] = arm;
                if (completed < working.Options.Length)
                {
                    Status = $"Comparing layout {completed + 1} of {working.Options.Length}";
                    Changed?.Invoke();
                    return;
                }
                working.Choose(SurfaceLayoutBuild.PolicyOf(owner));
                // A history write cannot invalidate a measurement on the current input.
                reviewed = owner;
                complete = working;
                SaveResult(complete,false);
                Finish(complete.Verdict);
            }
            catch (Exception error)
            {
                reviewed = null;
                complete = null;
                Finish(Status + " failed. " + error.Message + " Previous results are stale.");
                Debug.LogException(error);
            }
        }

        internal static CompilerArm Process(AmuseAvatarCompiler source, bool control, string requestedId,
            string fingerprint, Func<GameObject, bool> preprocess, CompilerBuildCopy retained = null)
        {
            if (copy) throw new InvalidOperationException("Nested comparison.");
            var previous = SceneManager.GetActiveScene();
            var selection = Selection.objects;
            var lease = retained ?? new CompilerBuildCopy();
            late = null;
            bool ranDao = false;
            void Observe(string text, string stack, LogType kind)
            {
                if (text.StartsWith("d4rkAvatarOptimizer optimizing avatar ", StringComparison.Ordinal)) ranDao = true;
            }
            try
            {
                lease.Open(retained != null);
                copy = lease.Root = Object.Instantiate(source.gameObject);
                copy.name = source.name;
                RestoreRestValues(source.gameObject, copy);
                if (copy.scene != lease.Scene || CompilerInputs.Signature(copy) != fingerprint)
                    throw new InvalidOperationException("Temporary copy inputs differ from the source.");
                var compiler = copy.GetComponent<AmuseAvatarCompiler>();
                if (control) Object.DestroyImmediate(compiler);
                RequestedId = requestedId;
                var tools = copy.GetComponentsInChildren<MonoBehaviour>(false);
                var aao = tools.FirstOrDefault(t => t && t.GetType().FullName == "Anatawa12.AvatarOptimizer.TraceAndOptimize");
                var dao = tools.FirstOrDefault(t => t && t.GetType().Name == "d4rkAvatarOptimizer");
                using var daoSettings = dao ? new SerializedObject(dao) : null;
                bool expected = dao ? daoSettings.FindProperty("settings.ApplyOnUpload")?.boolValue == true :
                    EditorPrefs.GetBool(Host.D4rkSettingsCapture.DoOptimizeWithDefaultSettingsWhenNoComponentKey);
                bool trace = aao && aao.enabled;
                using var scope = new OverrideTemporaryDirectoryScope(lease.Folder);
                Application.logMessageReceived += Observe;
                var watch = System.Diagnostics.Stopwatch.StartNew();
                bool accepted = preprocess(copy);
                watch.Stop();
                if (!accepted || !copy) throw new InvalidOperationException("SDK preprocessing failed.");
                if (expected && !ranDao || trace && aao) throw new InvalidOperationException("Expected optimizer did not run.");
                if (!control && late == null) throw new InvalidOperationException("Missing compiler or late SDK receipt.");
                if (!control && requestedId == null && working != null)
                {
                    plans = late.Plans;
                    remaining = late.Remaining ?? Array.Empty<string>();
                    working.Truncated = late.Truncated;
                }
                if (late?.Parts != null && !late.Skipped && !late.Parts.Matches(copy))
                {
                    late.Skipped = true;
                    late.Reason = "The returned SDK texture selection differs from the prepared layout.";
                }
                if (late?.Skipped == true) return new CompilerArm { Layout = late.Layout, Reason = late.Reason,
                    Label = late.Label, Status = ArmStatus.Skipped, Milliseconds = watch.ElapsedMilliseconds };
                var stats = CompilerSdkStats.Measure(copy);
                bool requiresBenchmark = false;
                if (!control)
                {
                    stats.CheckLateCount(late.Late);
                    if (late.Estimate != null) requiresBenchmark = stats.Inventory.Reconcile(late.Emitted,late.Estimate);
                }
                return new CompilerArm { Stats = stats, RequiresBenchmark = requiresBenchmark, Output = CompilerBuildCopy.Output(copy),
                    Discovery = late?.Discovery, Replay = late?.Plans?.FirstOrDefault(p => p.Id == late.Layout),
                    HasLocalCounts = late?.HasLocalCounts == true, LocalSlotsBefore = late?.LocalSlotsBefore ?? 0,
                    LocalSlotsAfter = late?.LocalSlotsAfter ?? 0, Changes = late?.Changes, RequiresApproval = late?.Changes != null,
                    Approved = late?.Changes != null && late.Changes.All(c => late.Grants.Allows(c.Request)), Estimate = late?.Estimate, Label = late?.Label, Layout = late?.Layout ?? "unchanged", Changed = late?.Changed ?? 0,
                    Reason = late?.Reason, Milliseconds = watch.ElapsedMilliseconds };
            }
            finally
            {
                Application.logMessageReceived -= Observe;
                if (!ReferenceEquals(copy, null)) CompilerTargetCheck.Clear(copy);
                copy = null;
                RequestedId = null;
                late = null;
                if (previous.IsValid() && previous.isLoaded) SceneManager.SetActiveScene(previous);
                try { if (retained == null) lease.Dispose(); }
                finally { Selection.objects = selection; }
            }
        }

        // Unity can initialize a constraint from the current pose on clone.
        // Restore only value fields on that copy, then compare the whole input.
        private static void RestoreRestValues(GameObject source, GameObject clone)
        {
            var original = source.GetComponentsInChildren<Component>(true);
            var copies = clone.GetComponentsInChildren<Component>(true);
            if (original.Length != copies.Length) throw new InvalidOperationException("Component inventory changed.");
            for (int i = 0; i < copies.Length; i++)
            {
                var c = copies[i];
                if (!(c is UnityEngine.Animations.IConstraint) && !(c is VRC.Dynamics.VRCConstraintBase)) continue;
                if (!original[i] || c.GetType() != original[i].GetType())
                    throw new InvalidOperationException("Constraint inventory changed.");
                using var from = new SerializedObject(original[i]);
                using var to = new SerializedObject(c);
                using var p = from.GetIterator();
                bool enter = true;
                while (p.Next(enter))
                {
                    enter = p.propertyType == SerializedPropertyType.Generic;
                    if (p.name.EndsWith("AtRest", StringComparison.OrdinalIgnoreCase) &&
                        (p.propertyType == SerializedPropertyType.Vector3 || p.propertyType == SerializedPropertyType.Quaternion))
                        to.CopyFromSerializedPropertyIfDifferent(p);
                }
                to.ApplyModifiedPropertiesWithoutUndo();
            }
        }
    }
}
