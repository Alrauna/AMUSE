using System.Reflection;
using Alrauna.Amuse.Editor;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Runtime;
using Alrauna.Amuse.Tests.Editor.Build;
using Alrauna.Amuse.Tests.Editor.Shared;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Alrauna.Amuse.Tests.Editor
{
    public sealed class AmuseAvatarCompilerEditorTests
    {
        private sealed class Host : EditorWindow
        {
            internal AmuseAvatarCompilerEditor Inspector;
            internal float Height;
            private void OnGUI()
            {
                if (!Inspector) return;
                Inspector.OnInspectorGUI();
                if (Event.current.type == EventType.Repaint) Height = GUILayoutUtility.GetLastRect().yMax;
            }
            internal void Paint()
            {
                var parent = typeof(EditorWindow).GetField("m_Parent", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(this);
                parent.GetType().GetMethod("RepaintImmediately", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).Invoke(parent, null);
            }
        }

        internal static void CheckLiveDisplay(AmuseAvatarCompiler compiler, CompilerComparisonResult comparison)
        {
            var window = EditorWindow.GetWindow<Host>(true, "Compiler Inspector", false);
            try
            {
                window.position = new Rect(100, 100, 290, 640);
                window.Inspector = (AmuseAvatarCompilerEditor)UnityEditor.Editor.CreateEditor(compiler);
                window.Inspector.Refresh();
                var flags = BindingFlags.Instance | BindingFlags.NonPublic;
                typeof(AmuseAvatarCompilerEditor).GetField("exploreDetail",flags).SetValue(window.Inspector,true);
                typeof(AmuseAvatarCompilerEditor).GetField("exploreStreaming",flags).SetValue(window.Inspector,true);
                var options = (bool[])typeof(AmuseAvatarCompilerEditor).GetField("expanded",flags).GetValue(window.Inspector);
                for (int i = 0; i < options.Length; i++) options[i] = true;
                window.Paint();
                Assert.That(window.Inspector.DisplayedComparison, Is.SameAs(comparison));
                Assert.That(window.Height, Is.Positive);
            }
            finally { Object.DestroyImmediate(window.Inspector); window.Close(); }
        }

        [Test]
        public void InspectorSeparatesMeasuredSlotSavingsFromTheSelectedLayout()
        {
            var result = new CompilerComparisonResult
            {
                Control = new CompilerArm { Stats = new CompilerSdkStats { Slots = 11, Rank = "Good" } },
                Options = new[] { new CompilerArm { Stats = new CompilerSdkStats { Slots = 0, TextureBytes = 1024,
                    Gaps = MeasurementGap.MissingRank | MeasurementGap.UnknownTextureSize } } }
            };
            result.Choose();
            string Describe() => AmuseAvatarCompilerEditor.DescribeArm(result.Options[0], result.Control);
            Assert.That(Describe(), Does.Contain("SDK slots: 0").And.Contain("-11 versus original")
                .And.Contain("SDK rank: Unknown").And.Contain("Known subtotal").And.Contain("Cannot rule out a worse rank"));
            Assert.That(AmuseAvatarCompilerEditor.DescribeResult(result), Does.Contain("Original stack")
                .And.Not.Contain("fewer").And.Contain("Runtime speed: Not measured"));
            result.Options[0].Stats.Slots = -1;
            result.Options[0].Stats.Gaps |= MeasurementGap.MissingSlotCount;
            result.Choose();
            Assert.That(Describe(), Does.Contain("SDK slots: Unknown").And.Not.Contain("versus original").And.Not.Contain("-1"));
        }

        [Test]
        public void NarrowInspectorPreservesGoalUndoAndDistinctSavedPlayIdentities()
        {
            var scope = new TestTransientScope("Assets/AmuseTests_CompilerInspector");
            var window = EditorWindow.GetWindow<Host>(true, "Compiler Inspector", false);
            string file = null;
            try
            {
                scope.EnsureTempFolder();
                var root = scope.CreateSavedSceneRoot("Fabric");
                var other = scope.CreateSavedSceneRoot("Fabric");
                var compiler = root.AddComponent<AmuseAvatarCompiler>();
                other.AddComponent<AmuseAvatarCompiler>();
                FixtureAvatarIdentity.AttachVrcDescriptor(root);
                var part = new GameObject("Trim");
                part.transform.SetParent(root.transform, false);
                var renderer = part.AddComponent<MeshRenderer>();
                scope.SaveOwnedScene();
                var key = PlayModeBuildStore.ComputeAvatarKey(root.transform);
                Assert.That(key, Is.Not.Empty);
                PlayModeBuildStore.CaptureSnapshotForEntry();
                var snapshot = PlayModeBuildStore.RecoverSnapshot();
                Assert.That(snapshot.KeyFor(root), Is.EqualTo(key));
                Assert.That(snapshot.KeyFor(other), Is.Not.EqualTo(key));
                window.position = new Rect(100, 100, 290, 640);
                window.Inspector = (AmuseAvatarCompilerEditor)UnityEditor.Editor.CreateEditor(compiler);
                window.Inspector.Refresh();
                window.Paint();
                float performanceHeight = window.Height;
                Assert.That(performanceHeight, Is.Positive);
                file = CompilerHistory.FileName(key);
                var settings = window.Inspector.serializedObject;
                settings.FindProperty("_useSlotTarget").boolValue = true;
                settings.FindProperty("_maximumSlots").intValue = 0;
                settings.ApplyModifiedProperties();
                window.Paint();
                Assert.That(window.Height, Is.GreaterThan(performanceHeight));
                Undo.IncrementCurrentGroup();
                window.Inspector.Protect(renderer);
                Assert.That(settings.FindProperty("_protectedInputs").GetArrayElementAtIndex(0).objectReferenceValue, Is.SameAs(renderer));
                Undo.FlushUndoRecordObjects();
                Undo.PerformUndo();
                settings.Update();
                Assert.That(settings.FindProperty("_protectedInputs").arraySize, Is.Zero);
                Assert.That(settings.FindProperty("_maximumSlots").intValue, Is.Zero);
                string prior = CompilerInputs.Signature(root);
                Undo.IncrementCurrentGroup();
                foreach (string field in AmuseAvatarCompilerEditor.Limits) settings.FindProperty(field).intValue = 1;
                settings.FindProperty("_priority").intValue = 4;
                settings.FindProperty("_customOrder").intValue = 3;
                settings.ApplyModifiedProperties();
                typeof(AmuseAvatarCompilerEditor).GetField("showLimits", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(window.Inspector, true);
                window.Paint();
                Assert.That(CompilerInputs.Signature(root), Is.Not.EqualTo(prior));
                Assert.That(SurfaceLayoutBuild.PolicyOf(compiler).Limit(Alrauna.Amuse.Editor.Core.Merge.Metric.Mesh), Is.EqualTo(1024));
                Undo.FlushUndoRecordObjects();
                Undo.PerformUndo();
                settings.Update();
                Assert.That(CompilerInputs.Signature(root), Is.EqualTo(prior));
                var partial = new CompilerArm { Layout = "shown", Stats = new CompilerSdkStats { Slots = -1,
                    Gaps = MeasurementGap.MissingRank | MeasurementGap.MissingSlotCount | MeasurementGap.UnknownTextureSize } };
                var result = new CompilerComparisonResult { Timestamp = "Previous", Fingerprint = "old",
                    Control = partial, Options = new[] { partial } };
                result.Choose();
                CompilerHistory.Save(key, result);
                window.Inspector.Refresh();
                window.Paint();
                Assert.That(window.Height, Is.GreaterThan(performanceHeight));
                Assert.That(CompilerComparison.Running, Is.False);
            }
            finally
            {
                Object.DestroyImmediate(window.Inspector);
                window.Close();
                if (file != null) System.IO.File.Delete(file);
                PlayModeBuildStore.IdleCheck();
                scope.TearDown();
            }
        }
    }
}
