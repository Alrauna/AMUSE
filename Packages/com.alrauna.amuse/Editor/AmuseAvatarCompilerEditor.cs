using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Runtime;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Alrauna.Amuse.Editor
{
    [CustomEditor(typeof(AmuseAvatarCompiler))]
    internal sealed class AmuseAvatarCompilerEditor : UnityEditor.Editor
    {
        private AmuseAvatarCompiler Compiler => (AmuseAvatarCompiler)target;
        private string key, estimate, problem, action;
        private bool dirty, showLimits, exploreDetail, exploreStreaming, exploreFallback;
        private int viewIndex;
        private CompilerPermissions permissions;
        internal static readonly string[] Limits = { "_extraMeshKiB", "_extraTextureKiB", "_extraSubmissions", "_extraRenderers", "_extraSkinnedVertices", "_extraBindings", "_extraPassTriangles", "_extraPassVertices", "_extraShaderReads", "_extraStreamingKiB" };
        private BuildTarget platform;
        private int selected;
        private readonly bool[] expanded = new bool[8];
        private Renderer[] parts = Array.Empty<Renderer>();
        private CompilerComparisonResult current;
        private IReadOnlyList<CompilerComparisonResult> history = Array.Empty<CompilerComparisonResult>();

        private void OnEnable()
        {
            CompilerComparison.Changed += Invalidate;
            EditorApplication.projectChanged += Invalidate;
            EditorApplication.hierarchyChanged += Invalidate;
            Undo.undoRedoPerformed += Invalidate;
            AnimationUtility.onCurveWasModified += Curve;
            ObjectChangeEvents.changesPublished += Changed;
            EditorApplication.update += Tick;
            Invalidate();
        }
        private void OnDisable()
        {
            CompilerComparison.Changed -= Invalidate;
            if (!CompilerComparison.Running) CompilerComparison.ReleasePreviews();
            EditorApplication.projectChanged -= Invalidate;
            EditorApplication.hierarchyChanged -= Invalidate;
            Undo.undoRedoPerformed -= Invalidate;
            AnimationUtility.onCurveWasModified -= Curve;
            ObjectChangeEvents.changesPublished -= Changed;
            EditorApplication.update -= Tick;
        }
        private void Changed(ref ObjectChangeEventStream stream) => Invalidate();
        private void Curve(AnimationClip clip, EditorCurveBinding binding, AnimationUtility.CurveModifiedType type) => Invalidate();
        private void Invalidate() { dirty = true; current = null; Repaint(); }
        private void Tick()
        {
            if (!target || EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling ||
                CompilerComparison.Running || CompilerTargetCheck.Building) return;
            if (dirty || platform != EditorUserBuildSettings.activeBuildTarget) Refresh();
        }
        internal CompilerComparisonResult DisplayedComparison =>
            selected == 0 && current != null ? current : history.Count == 0 ? null : history[selected];

        internal void Refresh()
        {
            dirty = false;
            platform = EditorUserBuildSettings.activeBuildTarget;
            key = PlayModeBuildStore.ComputeAvatarKey(Compiler.transform);
            permissions = new CompilerPermissions(key);
            problem = null;
            current = null;
            history = Array.Empty<CompilerComparisonResult>();
            parts = Array.Empty<Renderer>();
            estimate = "Scene estimate unavailable";
            try
            {
                var input = SurfaceLayoutBuild.Capture(Compiler, PreviewAnimatorBindings.Instance);
                var plan = SurfaceLayoutPlanner.Choose(input.Uses, null, input.Uses.Count);
                estimate = $"Scene estimate: {input.Uses.Count} slots. {plan.Removed} possible direct reductions before other tools.";
                if (plan.Blockers.Count > 0)
                {
                    var b = plan.Blockers[0];
                    estimate += $"\n{input.Renderers[b.Renderer].name}, slot {b.Slot + 1}: " +
                        (string.IsNullOrEmpty(b.Detail) ? b.Refusal.ToString() : b.Detail);
                }
                parts = plan.Groups.Where(g => g.Slots.Count > 1).Select(g => input.Renderers[g.Renderer]).Distinct().ToArray();
            }
            catch (Exception error) { problem = "Estimate unavailable. " + error.Message; }
            if (!string.IsNullOrEmpty(key))
            {
                try { current = CompilerComparison.Current(Compiler); }
                catch (Exception error) { problem += "\nCannot verify current inputs. " + error.Message; }
                if (current == null) action = null;
                if (current?.HistorySaveFailed == true) problem += "\nCould not save comparison history.";
                try { history = CompilerHistory.Load(key); }
                catch (Exception error) when (error is System.IO.IOException or System.IO.InvalidDataException or UnauthorizedAccessException)
                {
                    problem += "\nPrevious comparisons are unavailable.";
                }
                if (current != null && (history.Count == 0 || current.HistorySaveFailed ||
                    history[0].Timestamp != current.Timestamp || history[0].Fingerprint != current.Fingerprint ||
                    history[0].SelectedIndex != current.SelectedIndex))
                    history = new[] { current }.Concat(history).ToArray();
            }
            if (selected >= history.Count) selected = 0;
            Repaint();
        }
        internal void Protect(Object part)
        {
            var inputs = serializedObject.FindProperty("_protectedInputs");
            for (int i = 0; i < inputs.arraySize; i++)
                if (inputs.GetArrayElementAtIndex(i).objectReferenceValue == part) return;
            int next = inputs.arraySize++;
            inputs.GetArrayElementAtIndex(next).objectReferenceValue = part;
            serializedObject.ApplyModifiedProperties();
            CompilerTargetCheck.Revoke();
            Invalidate();
        }
        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            var mode = serializedObject.FindProperty("_useSlotTarget");
            var max = serializedObject.FindProperty("_maximumSlots");
            EditorGUILayout.PropertyField(mode, new GUIContent("Material slot target"));
            if (mode.boolValue) EditorGUILayout.PropertyField(max, new GUIContent("Maximum slots"));
            var priority = serializedObject.FindProperty("_priority");
            EditorGUILayout.PropertyField(priority, new GUIContent("Priority"));
            if (priority.intValue == (int)AmuseAvatarCompiler.Priority.Custom)
                EditorGUILayout.PropertyField(serializedObject.FindProperty("_customOrder"), new GUIContent("Priority order"));
            showLimits = EditorGUILayout.Foldout(showLimits, "Allowed increases", true);
            if (showLimits)
            {
                EditorGUILayout.HelpBox("Zero allows no increase. Memory limits are in KiB. A streaming limit does not grant permission.", MessageType.Info);
                foreach (var property in Limits) EditorGUILayout.PropertyField(serializedObject.FindProperty(property));
            }
            bool invalid = mode.boolValue && max.intValue < 1;
            if (invalid) EditorGUILayout.HelpBox("Enter a slot limit of at least 1.", MessageType.Error);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_protectedInputs"), new GUIContent("Protected inputs"), true);
            if (serializedObject.ApplyModifiedProperties())
            {
                CompilerTargetCheck.Revoke();
                action = null;
                Invalidate();
            }
            if (Compiler.GetComponent<AmuseAvatarOptimizer>())
            {
                EditorGUILayout.HelpBox("Use either AMUSE Avatar Optimizer or AMUSE Avatar Compiler on this root, not both.", MessageType.Error);
                return;
            }
            if (!SurfaceLayoutBuild.PolicyOf(Compiler).Valid)
            {
                EditorGUILayout.HelpBox(CompilerPolicy.Invalid, MessageType.Error);
                invalid = true;
            }
            EditorGUILayout.HelpBox(estimate ?? "Calculating scene estimate", MessageType.Info);
            if (problem != null) EditorGUILayout.HelpBox(problem.Trim(), MessageType.Warning);
            foreach (var part in parts)
            {
                if (!part) continue;
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.ObjectField(part, typeof(Renderer), true);
                    if (GUILayout.Button("Protect", GUILayout.Width(70))) Protect(part);
                }
            }
            if (CompilerComparison.Running)
            {
                EditorGUILayout.LabelField(CompilerComparison.Status, EditorStyles.wordWrappedLabel);
                if (GUILayout.Button("Cancel")) CompilerComparison.Cancel();
                return;
            }
            if (string.IsNullOrEmpty(key)) EditorGUILayout.HelpBox("Save the avatar scene to compare layouts.", MessageType.Info);
            using (new EditorGUI.DisabledScope(dirty || invalid || !Compiler.enabled || string.IsNullOrEmpty(key) || EditorApplication.isPlayingOrWillChangePlaymode))
            {
                exploreDetail = EditorGUILayout.ToggleLeft("Explore lower texture detail",exploreDetail);
                exploreStreaming = EditorGUILayout.ToggleLeft("Explore streaming tradeoffs",exploreStreaming);
                exploreFallback = EditorGUILayout.ToggleLeft("Explore simpler fallback",exploreFallback);
                Permissions();
                if (GUILayout.Button("Find layouts"))
                {
                    selected = 0;
                    action = null;
                    try { CompilerComparison.Start(Compiler,(exploreDetail ? 1 : 0) | (exploreStreaming ? 2 : 0) | (exploreFallback ? 4 : 0)); }
                    catch (InvalidOperationException error) { action = error.Message; }
                }
                if (GUILayout.Button("Compare with AMUSE off")) PlayModeBuildStore.PlayWithoutCompiler(key);
            }
            if (action != null) EditorGUILayout.HelpBox(action, MessageType.Info);
            if (CompilerComparison.Status?.StartsWith("Benchmark stopped",StringComparison.Ordinal) == true)
                EditorGUILayout.HelpBox(CompilerComparison.Status,MessageType.Warning);
            var failure = CompilerComparison.FailureFor(key);
            if (failure != null) EditorGUILayout.HelpBox(failure, MessageType.Warning);
            if (history.Count == 0) return;
            selected = EditorGUILayout.Popup(selected, history.Select(h => h.Timestamp).ToArray());
            bool live = selected == 0 && current != null;
            var result = DisplayedComparison;
            if (!live) EditorGUILayout.HelpBox("Previous result. Stale for this build.", MessageType.Warning);
            EditorGUILayout.LabelField(result.Goal > 0 ? "Target: " + result.Goal : "Performance", EditorStyles.boldLabel);
            if (result.LegacyMetrics) EditorGUILayout.LabelField("Earlier cost model");
            Show("Original stack", result.Control, result.Control);
            for (int i = 0; i < result.Options.Length; i++)
            {
                var option = result.Options[i];
                string summary = option.Status == ArmStatus.Skipped ? "Skipped" :
                    option.Stats.HasSlots ? option.Stats.Slots + " slots" : "Unknown slots";
                string label = $"{i + 1}. {option.Label ?? "Layout"} — {summary}";
                expanded[i] = EditorGUILayout.Foldout(expanded[i], label, true);
                if (expanded[i] || option == result.Selected)
                    EditorGUILayout.LabelField(DescribeArm(option, result.Control), EditorStyles.wordWrappedLabel);
                else EditorGUILayout.LabelField(option.Decision, EditorStyles.wordWrappedLabel);
                if (live && expanded[i] && option.RequiresApproval) ReviewTextures(option);
                if (live && (expanded[i] || option == result.Selected) && option.Status == ArmStatus.Measured &&
                    option.Layout != "unchanged" && option.Stats.HasSlots && result.Control.Stats.HasSlots &&
                    GUILayout.Button("Benchmark this layout"))
                {
                    try { CompilerComparison.StartBenchmark(Compiler,option); }
                    catch (InvalidOperationException error) { action = error.Message; }
                }
            }
            if (result.Truncated) EditorGUILayout.HelpBox("Search limit reached. Other layouts may exist.", MessageType.Info);
            EditorGUILayout.HelpBox(DescribeResult(result), MessageType.Info);
            if (!live && current?.Selected.Stats.HasSlots == true && result.Selected.Stats.HasSlots)
                EditorGUILayout.LabelField($"Current comparison: {current.Selected.Stats.Slots - result.Selected.Stats.Slots:+0;-0;0} slots versus this result.", EditorStyles.wordWrappedLabel);
            if (live && result.Missed && GUILayout.Button("Use once"))
            {
                CompilerTargetCheck.UseOnce(Compiler, result);
                action = "Accepted this measured miss for one matching build. The saved goal has not changed.";
            }
        }

        private void ReviewTextures(CompilerArm option)
        {
            if (option.Changes == null) return;
            EditorGUILayout.LabelField("Review texture changes",EditorStyles.boldLabel);
            bool ready = false;
            foreach (var row in option.Changes)
            {
                var g = row.Request;
                if (g.SimplerFallback) EditorGUILayout.HelpBox("Local Standard fallback simulation. When custom shaders are blocked, both parts use the first texture set. Both parts stay visible.",MessageType.Warning);
                EditorGUILayout.LabelField(row.Description,EditorStyles.wordWrappedLabel);
                EditorGUILayout.LabelField($"Streaming: {g.Impact}. Worst additional demand: {EditorUtility.FormatBytes(g.Exposure)}.", EditorStyles.wordWrappedLabel);
                var view = CompilerComparison.View(row);
                if (view?.Visible != true || g.MaxDroppedMips > 0 && (!view.Original || !view.Reduced))
                {
                    EditorGUILayout.HelpBox("No verified preview. Compare again before approval.",MessageType.Warning);
                    continue;
                }
                viewIndex = EditorGUILayout.Popup("Before / after",viewIndex,new[] { "Near", "Near back", "Social", "Social back", "Distant", "Distant back" });
                var pair = view.Views[viewIndex];
                Draw(pair.Before,pair.After);
                if (g.MaxDroppedMips > 0)
                {
                    EditorGUILayout.LabelField("Actual pixels");
                    Draw(view.Original,view.Reduced);
                    row.AcceptDetail = EditorGUILayout.ToggleLeft("Allow up to " + g.MaxDroppedMips + " fewer mip levels",row.AcceptDetail);
                }
                if (g.Impact != StreamingImpact.Preserved)
                    row.AcceptStreaming = EditorGUILayout.ToggleLeft("Allow this streaming change",row.AcceptStreaming);
                if (g.SimplerFallback) row.AcceptFallback = EditorGUILayout.ToggleLeft("Allow this simpler visible fallback",row.AcceptFallback);
                ready |= (!g.SimplerFallback || row.AcceptFallback) && (g.MaxDroppedMips == 0 || row.AcceptDetail) && (g.Impact == StreamingImpact.Preserved || row.AcceptStreaming);
            }
            using (new EditorGUI.DisabledScope(!ready))
                if (GUILayout.Button("Approve selected changes"))
                {
                    CompilerComparison.Approve(Compiler,option);
                    GUIUtility.ExitGUI();
                }

            void Draw(Texture2D before, Texture2D after)
            {
                using var row = new EditorGUILayout.HorizontalScope();
                foreach (var image in new[] { before,after })
                {
                    float side = Mathf.Min(image.width, Mathf.Max(40,(EditorGUIUtility.currentViewWidth-54)*.5f));
                    GUI.DrawTexture(GUILayoutUtility.GetRect(side,side),image,ScaleMode.ScaleToFit,false);
                }
            }
        }

        private void Permissions()
        {
            if (permissions == null) return;
            if (permissions.Invalid)
            {
                EditorGUILayout.HelpBox("Texture approvals are unreadable. No changes are authorized by this file.",MessageType.Warning);
                return;
            }
            int number = 0;
            foreach (var grant in permissions.Entries)
            {
                number++;
                var row = current?.Options.SelectMany(a => a.Changes ?? Array.Empty<CompilerDetail>()).FirstOrDefault(r => r.Request.Scope == grant.Scope);
                EditorGUILayout.LabelField(row?.Description ?? $"Approval {number}: {(grant.SimplerFallback ? "Simpler visible fallback. " : "")} {grant.MaxDroppedMips} mip levels. Streaming: {grant.Impact}.",EditorStyles.wordWrappedLabel);
                if (GUILayout.Button("Revoke approval " + number)) Revoke(grant.Scope);
            }
            if (number > 0 && GUILayout.Button("Revoke all texture approvals")) Revoke("*");
            void Revoke(string scope)
            {
                permissions.Update(Array.Empty<CompilerPermissions.Grant>(),scope);
                CompilerComparison.ReleasePreviews();
                Invalidate();
                GUIUtility.ExitGUI();
            }
        }

        private static void Show(string label, CompilerArm arm, CompilerArm control)
        {
            EditorGUILayout.LabelField(label, EditorStyles.boldLabel);
            EditorGUILayout.LabelField(DescribeArm(arm, control), EditorStyles.wordWrappedLabel);
        }

        internal static string DescribeArm(CompilerArm arm, CompilerArm control)
        {
            if (arm.Status == ArmStatus.Skipped) return "Skipped. " + arm.Reason;
            var s = arm.Stats;
            string delta = arm != control && s.HasSlots && control.Stats.HasSlots
                ? $" ({s.Slots - control.Stats.Slots:+0;-0;0} versus original)" : "";
            var text = new System.Text.StringBuilder();
            text.AppendLine($"SDK slots: {(s.HasSlots ? s.Slots.ToString() : "Unknown")}{delta}. SDK rank: {(s.HasRank ? s.Rank : "Unknown")}.");
            if (arm.HasLocalCounts && s.HasSlots && control.Stats.HasSlots)
            {
                int saved = arm.LocalSlotsBefore - arm.LocalSlotsAfter;
                string local = saved > 0 ? $"AMUSE removed {saved} slot{(saved == 1 ? "" : "s")} before other tools." :
                    $"AMUSE slots before other tools: {arm.LocalSlotsBefore} to {arm.LocalSlotsAfter}.";
                text.AppendLine($"{local} Final slot change: {s.Slots - control.Stats.Slots:+0;-0;0}.");
            }
            text.AppendLine($"{s.ActiveSlots} active mesh slots. {s.Materials} mesh materials. {arm.Changed} affected slots.");
            text.AppendLine($"Retained textures: {Bytes(s.TextureBytes, s.PartialTextures)}. Estimated mesh payload: {Bytes(s.MeshBytes, (s.Known & CompilerCost.Bit(Metric.Mesh)) == 0)}.");
            if (s.DenseShapeBound > 0)
                text.AppendLine($"Sparse shape estimate: {Bytes(s.ShapeBytes, (s.Known & CompilerCost.Bit(Metric.Mesh)) == 0)}. Dense preparation bound: {EditorUtility.FormatBytes(s.DenseShapeBound)}.");
            if (s.Totals?.Length == (int)Metric.Count)
            {
                string Pair(Metric m) => $"{s.Totals[(int)m]} / {s.Totals[(int)m + 1]}";
                text.AppendLine($"Estimated active / all enabled: submissions {Pair(Metric.Submissions)}, renderers {Pair(Metric.Renderers)}, skinned vertices {Pair(Metric.Skinned)}. Bindings: {s.BindingCount}.");
                text.AppendLine($"Geometry triangles: {s.ActiveGeometryTriangles} / {s.GeometryTriangles}. Base color triangles: {Pair(Metric.Triangles)}. Vertex references: {Pair(Metric.Vertices)}.");
                text.AppendLine($"Conditional triangles if enabled: extra light {s.AdditiveTriangles}, shadow {s.ShadowTriangles}, depth {s.DepthTriangles}, other {s.OtherTriangles}.");
                text.AppendLine($"Estimated extra reads per path: {Pair(Metric.Reads)} across {Pair(Metric.ReadSlots)} slots.");
            }
            if (s.SavedTextureAssignments + s.MissingTextureReferences + s.EmptySavedTextures > 0)
                text.AppendLine($"Declared texture bindings: {s.DeclaredTextureBindings}. Saved only: {s.SavedTextureAssignments}. Empty saved properties: {s.EmptySavedTextures}. Missing references: {s.MissingTextureReferences}.");
            if (s.GapCount > 0) text.AppendLine($"{s.GapCount} measurement gaps. {s.Details}");
            if (s.StreamingBytes > 0) text.AppendLine($"Texture payload range: {EditorUtility.FormatBytes(s.TextureBytes - s.StreamingBytes)} to {EditorUtility.FormatBytes(s.TextureBytes)}. Not measured VRAM.");
            if (arm != control && control.Stats.HasSlots && s.HasSlots)
            {
                string Change(Metric field) => arm.Change?.Length != (int)Metric.Count || (arm.ChangeKnown & CompilerCost.Bit(field)) == 0 ?
                    "Unknown" : (field == Metric.Textures && arm.BoundedTextureChange ? "at most " : "") + $"{arm.Change[(int)field]:+0;-0;0} B";
                text.AppendLine($"Estimated change: textures {Change(Metric.Textures)}, meshes {Change(Metric.Mesh)}.");
                if (arm.Estimate?.Length == (int)Metric.Count && arm.Estimate[(int)Metric.Peak] > 0)
                    text.AppendLine($"Estimated preparation peak: {EditorUtility.FormatBytes(arm.Estimate[(int)Metric.Peak])}.");
            }
            if (arm.Discovery is { } search)
                text.AppendLine($"Search: {search.SearchMs} ms. {search.Captures} captures, {search.Projections} projections, {search.Levels} mip counts, {search.Layouts} layouts. Prepare: {search.PrepareMs} ms. Validate: {search.ValidationMs} ms.");
            text.Append($"Preprocessing: {arm.Milliseconds} ms.");
            Gap(MeasurementGap.ConstraintRefreshUnavailable, "The SDK could not refresh constraints.");
            Gap(MeasurementGap.MissingSlotCount, "The SDK did not report a slot count.");
            Gap(MeasurementGap.MissingRank, "The overall rank is unavailable.");
            Gap(MeasurementGap.OtherRenderer, "Mesh counts exclude other renderer types.");
            Gap(MeasurementGap.MissingMesh, "A renderer has no mesh.");
            Gap(MeasurementGap.EmptyMaterialSlot, "A material slot is empty.");
            Gap(MeasurementGap.MissingShader, "A material has no shader.");
            Gap(MeasurementGap.TextureBindingsChanged, "The texture binding list is incomplete or changed during measurement.");
            Gap(MeasurementGap.UnknownTextureSize, "Some texture sizes are unknown.");
            Gap(MeasurementGap.UnidentifiedTexture, "Some textures could not be matched across builds.");
            Gap(MeasurementGap.MissingLateCount, "The build check could not verify the returned slot count.");
            Gap(MeasurementGap.SlotCountChanged, "The count changed after the build check. The returned count is unverified.");
            if (!string.IsNullOrEmpty(arm.Reason)) text.AppendLine().Append(arm.Reason);
            if (!string.IsNullOrEmpty(arm.Decision)) text.AppendLine().Append(arm.Decision);
            if (!string.IsNullOrEmpty(arm.Benchmark)) text.AppendLine().Append(arm.Benchmark);
            return text.ToString();

            void Gap(MeasurementGap gap, string message)
            {
                if ((s.Gaps & gap) != 0) text.AppendLine().Append(message);
            }
            string Bytes(long value, bool partial) => !partial ? "Estimated " + EditorUtility.FormatBytes(value) :
                value == 0 ? "Unknown" : "Known subtotal " + EditorUtility.FormatBytes(value);
        }

        internal static string DescribeResult(CompilerComparisonResult result)
        {
            string choice = result.SelectedIndex < 0 ? "Original stack" : "Layout " + (result.SelectedIndex + 1);
            var hint = result.Options.Any(o => o.Status == ArmStatus.Measured && !string.IsNullOrEmpty(o.Layout) && o.Layout != "unchanged") ?
                " Open an option and use Benchmark this layout for a local render test." : "";
            return $"Selected: {choice}. {result.Verdict}\nRuntime speed: Not measured.{hint}\nCheck movement and visibility in Play Mode.";
        }
    }
}
