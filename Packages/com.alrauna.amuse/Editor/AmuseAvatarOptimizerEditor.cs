using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Alrauna.Amuse.Editor.Core.Analysis;
using Alrauna.Amuse.Editor.Core.Evidence;
using Alrauna.Amuse.Runtime;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.DryRun;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Presets;

namespace Alrauna.Amuse.Editor
{
    /// <summary>
    /// Inspector for AmuseAvatarOptimizer. Shows placement guidance. The last
    /// build status arrives with the report channel slice.
    /// </summary>
    [CustomEditor(typeof(AmuseAvatarOptimizer))]
    public sealed class AmuseAvatarOptimizerEditor : UnityEditor.Editor
    {
        private bool _settingsOpen;
        private bool _alphaSeparatorOpen = true;

        /// <summary>
        /// The two submenu states live in the editor session, like
        /// the foldout states above. Both submenus start open. No
        /// serialized field stores them, so presets, Undo, and
        /// Reset stay untouched.
        /// </summary>
        private bool _transparentSettingsOpen = true;
        private bool _cutoutSettingsOpen = true;

        /// <summary>
        /// The Atlas Settings foldout state lives in the editor
        /// session, like the states above. It starts open.
        /// </summary>
        private bool _atlasSettingsOpen = true;

        /// <summary>
        /// The Merge Settings foldout state lives in the editor
        /// session, like the states above. It starts open.
        /// </summary>
        private bool _mergeSettingsOpen = true;
        private bool _materialProtectionOpen;

        /// <summary>
        /// The two foldout states live in the editor session, like
        /// the two states above. No serialized field stores them, so
        /// presets, Undo, and Reset stay untouched.
        /// </summary>
        private bool _materialTransformationsOpen;
        private bool _alphaSeparationTransformationsOpen = true;

        /// <summary>
        /// The Atlasing view states live in the editor session, like
        /// the states above. The view starts open, and its Not atlased
        /// list starts closed.
        /// </summary>
        private bool _atlasTransformationsOpen = true;
        private bool _atlasRefusalsOpen;

        /// <summary>
        /// The last atlas view result and the input key it was computed
        /// for. A changed key or Refresh computes again.
        /// </summary>
        private AtlasPreviewResult _atlasPreview;
        private string _materialPreviewKey;
        private MaterialAppearance _appearance;
        private (Renderer Renderer, int Slot, Material Material) _inspected;
        private string _inspectionSection;
        private bool _reverse;

        /// <summary>
        /// The Material Merging view states live in the editor session,
        /// like the Atlasing view states. The view starts open, and its
        /// Not merged list starts closed. A changed key or Refresh
        /// computes the merge view again.
        /// </summary>
        private bool _mergeTransformationsOpen = true;
        private bool _mergeRefusalsOpen;
        private bool _nativeRefusalsOpen;
        private MergePreviewResult _mergePreview;

        /// <summary>
        /// The current dry run instance. It owns its own renderer
        /// index, so replacing it restarts the pass sequence, and
        /// keeping it across passes lets one renderer compute per
        /// repaint until the run completes.
        /// </summary>
        private AlphaSeparationDryRun _dryRun;

        /// <summary>
        /// True when the dry run completed on or before the layout pass.
        /// It latches during Layout events to prevent layout mismatches.
        /// </summary>
        private bool _dryRunCompletedLatched;

        internal static Action<MaterialTransformationRow, Transform> OnTransformationRowDrawnForTest;
        internal static Action<string, MessageType> OnHelpBoxDrawnForTest;
        internal static Action<string, GUIStyle> OnRendererLabelDrawnForTest;
        internal static Action<UnityEngine.Object, Type, bool> OnRendererObjectFieldDrawnForTest;
        internal static Action<UnityEngine.Object, Type, bool> OnMaterialObjectFieldDrawnForTest;
        internal static Action<string> OnButtonDrawnForTest;
        internal static Func<string, bool> ButtonClickOverrideForTest;
        internal static Action<string> OnFoldoutHeaderDrawnForTest;
        internal static Action<bool> OnOutOfRangeToggleDrawnForTest;
        internal static Action<bool> OnCutoutSeparatorToggleDrawnForTest;
        internal static Action<bool> OnTransparentSeparatorToggleDrawnForTest;
        internal static Action<bool> OnAtlasingToggleDrawnForTest;
        internal static Action<bool> OnMergingToggleDrawnForTest;
        internal static Action<AtlasPageSet> OnAtlasPageSetDrawnForTest;
        internal static Action<AtlasUseRefusalRecord> OnAtlasRefusalDrawnForTest;

        private void OnEnable()
        {
            AssemblyReloadEvents.beforeAssemblyReload += OnBeforeAssemblyReload;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
            EditorApplication.update += OnEditorUpdate;
        }

        private void OnDisable()
        {
            AssemblyReloadEvents.beforeAssemblyReload -= OnBeforeAssemblyReload;
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            EditorApplication.update -= OnEditorUpdate;
            _dryRun?.Cancel(timeoutMs: 200);
            _dryRun = null;
            _atlasPreview = null;
            _mergePreview = null;
            CloseAppearance();
        }

        internal void OnBeforeAssemblyReload()
        {
            _dryRun?.Cancel(timeoutMs: 200);
            _dryRun = null;
            _atlasPreview = null;
            _mergePreview = null;
            CloseAppearance();
        }

        internal void OnPlayModeStateChanged(PlayModeStateChange stateChange)
        {
            if (stateChange == PlayModeStateChange.ExitingEditMode)
            {
                _dryRun?.Cancel(timeoutMs: 100);
                _dryRun = null;
                _atlasPreview = null;
                _mergePreview = null;
                CloseAppearance();
            }
        }

        /// <summary>
        /// Steps the dry run during editor updates.
        /// </summary>
        internal void OnEditorUpdate()
        {
            if (target == null)
            {
                return;
            }

            if (!_materialTransformationsOpen || !_alphaSeparationTransformationsOpen)
            {
                return;
            }

            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                return;
            }

            if (_dryRun != null && !_dryRun.Done)
            {
                _dryRun.Step(synchronous: false);
                if (_dryRun.Done)
                {
                    RequestHostRepaint();
                }
            }
            else if (_dryRun != null && _dryRun.Done && !_dryRunCompletedLatched)
            {
                RequestHostRepaint();
            }
        }

        /// <summary>
        /// The host repaint override for the verified harness. The
        /// production host is the inspector window, so null keeps the
        /// editor's own Repaint, and the harness aims the repaint at
        /// its utility window, which an inspector repaint never
        /// reaches.
        /// </summary>
        internal Action HostRepaintOverride { get; set; }

        private List<OptimizerPreset> _presets;
        private string _presetProblemFile;
        private PresetLoadRefusal _presetProblem;

        public override void OnInspectorGUI()
        {
            DrawHeader();
            DrawPresetRow();

            var component = (AmuseAvatarOptimizer)target;
            if (component.transform.parent == null)
            {
                EditorGUILayout.HelpBox(
                    "AMUSE will run when you upload this avatar and when " +
                    "you enter Play mode. " +
                    "It moves proven opaque parts of transparent materials onto opaque copies. " +
                    "A nearly opaque material can move in full when the " +
                    "Minimum Opaque Coverage to Preserve setting allows it. " +
                    "The Safe preset turns this off. " +
                    "With the experimental Atlasing switch on, AMUSE also moves " +
                    "supported main color textures onto shared pages. " +
                    "Every refusal gets a report line.",
                    MessageType.Info);
            }
            else
            {
                EditorGUILayout.HelpBox(
                    "This component must sit on the root object of the avatar. " +
                    "Move it to the top object. " +
                    "The optimizer does not run while the component sits on a child.",
                    MessageType.Error);
            }

            serializedObject.Update();
            var masterSwitch = serializedObject.FindProperty("_alphaSeparatorEnabled");
            EditorGUILayout.PropertyField(masterSwitch, MasterSwitchContent);
            serializedObject.ApplyModifiedProperties();
            if (masterSwitch.boolValue)
            {
                using (new EditorGUI.IndentLevelScope())
                {
                    EditorGUILayout.PropertyField(
                        serializedObject.FindProperty("_transparentSeparatorEnabled"),
                        new GUIContent("Transparent Separator",
                            "Turn this off to skip separation for slots whose " +
                            "material uses blended alpha. Suppressed slots are " +
                            "reported as skipped."));
                    OnTransparentSeparatorToggleDrawnForTest?.Invoke(
                        serializedObject.FindProperty("_transparentSeparatorEnabled")
                            .boolValue);
                    EditorGUILayout.PropertyField(
                        serializedObject.FindProperty("_cutoutSeparatorEnabled"),
                        new GUIContent("Cutout Separator",
                            "Turn this off to skip separation for slots whose " +
                            "material uses cutout alpha. Suppressed slots are " +
                            "reported as skipped."));
                    OnCutoutSeparatorToggleDrawnForTest?.Invoke(
                        serializedObject.FindProperty("_cutoutSeparatorEnabled")
                            .boolValue);
                    serializedObject.ApplyModifiedProperties();
                }
            }

            var atlasSwitch = serializedObject.FindProperty("_atlasingEnabled");
            EditorGUILayout.PropertyField(atlasSwitch, AtlasingSwitchContent);
            OnAtlasingToggleDrawnForTest?.Invoke(atlasSwitch.boolValue);
            serializedObject.ApplyModifiedProperties();

            var mergeSwitch = serializedObject.FindProperty(
                "_materialMergingEnabled");
            EditorGUILayout.PropertyField(mergeSwitch, MergingSwitchContent);
            OnMergingToggleDrawnForTest?.Invoke(mergeSwitch.boolValue);
            serializedObject.ApplyModifiedProperties();

            DrawMaterialProtection();
            DrawMaterialTransformations();

            if (DrawSettings())
            {
                DrawAlphaSeparatorSettings();
                DrawSelectionSettings();
                DrawAtlasSettings();
                DrawMergeSettings();
            }

            if (AmuseBuildStatusStore.TryGet(out var status))
            {
                EditorGUILayout.HelpBox(status, MessageType.None);
            }
        }

        private void DrawMaterialProtection()
        {
            _materialProtectionOpen = EditorGUILayout.Foldout(_materialProtectionOpen,
                "Material Protection", EditorStyles.foldoutHeader);
            if (!_materialProtectionOpen) return;
            using (new EditorGUI.IndentLevelScope())
            {
                EditorGUILayout.HelpBox("These rules apply after alpha separation. Add AMUSE Material Policy " +
                    "to an object to protect its whole branch or adjust its quality.", MessageType.Info);
                EditorGUILayout.PropertyField(serializedObject.FindProperty("_protectFacialBindings"),
                    new GUIContent("Protect Eyes and Face", "Use the avatar's eye, eyelid and viseme bindings."));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("_excludeLilToon"),
                    new GUIContent("Exclude lilToon"));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("_excludePoiyomi"));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("_protectedRenderers"), true);
                EditorGUILayout.PropertyField(serializedObject.FindProperty("_protectedMaterials"), true);
                EditorGUILayout.PropertyField(serializedObject.FindProperty("_protectedTextures"), true);
                EditorGUILayout.PropertyField(serializedObject.FindProperty("_materialGroups"), true);
                EditorGUILayout.HelpBox("Use matching positive Preferred Group numbers to favor a group. " +
                    "Isolated Groups can only combine with the same number. Zero is the default. " +
                    "Conflicting restrictions keep the slot unchanged.", MessageType.None);
                serializedObject.ApplyModifiedProperties();
            }
        }

        /// <summary>The dry run driver, exposed internally for verified tests.</summary>
        internal AlphaSeparationDryRun DryRun => _dryRun;

        /// <summary>
        /// The Show Material Transformations foldout with the nested
        /// Alpha Separator view. The view shows outcomes, not
        /// policy, so it sits outside the Advanced Settings reveal,
        /// like the Alpha Separator toggle, and no serialized field
        /// stores its state.
        /// </summary>
        private void DrawMaterialTransformations()
        {
            _materialTransformationsOpen = EditorGUILayout.Foldout(
                _materialTransformationsOpen,
                "Show Material Transformations",
                EditorStyles.foldoutHeader);
            OnFoldoutHeaderDrawnForTest?.Invoke("Show Material Transformations");
            using (new EditorGUI.IndentLevelScope())
            {
                if (!_materialTransformationsOpen)
                {
                    CloseAppearance();
                    return;
                }

                var optimizer = (AmuseAvatarOptimizer)target;
                var avatarRoot = optimizer?.transform;
                var avatarKey = avatarRoot != null
                    ? PlayModeBuildStore.ComputeAvatarKey(avatarRoot)
                    : null;

                if (GUILayout.Button("Refresh"))
                {
                    if (!string.IsNullOrEmpty(avatarKey))
                    {
                        PlayModeBuildStore.Clear(avatarKey);
                    }

                    _dryRun?.Cancel();
                    DryRunCache.Clear();
                    AmuseSessionCaches.Clear();
                    _dryRun = null;
                    _dryRunCompletedLatched = false;
                    _atlasPreview = null;
                    _mergePreview = null;
                    CloseAppearance();
                }

                if (Event.current.type == EventType.Layout && optimizer != null &&
                    (_atlasTransformationsOpen || _mergeTransformationsOpen || _appearance != null))
                {
                    var buildTarget = EditorUserBuildSettings.activeBuildTarget;
                    var key = _mergeTransformationsOpen ? MergePreview.InputKey(optimizer, buildTarget)
                        : AtlasPreview.InputKey(optimizer, buildTarget);
                    if (_materialPreviewKey != key)
                    {
                        CloseAppearance();
                        _atlasPreview = null;
                        _mergePreview = null;
                        _materialPreviewKey = key;
                    }
                    ApplyInspection(optimizer, buildTarget);
                }

                DrawAlphaSeparatorTransformations(
                    optimizer, avatarRoot, avatarKey);
                DrawAtlasTransformations(optimizer);
                DrawMergeTransformations(optimizer);
            }
        }

        /// <summary>
        /// The nested Alpha Separator view. Its early returns leave
        /// only this view, so the Atlasing view below always draws.
        /// </summary>
        private void DrawAlphaSeparatorTransformations(
            AmuseAvatarOptimizer optimizer,
            Transform avatarRoot,
            string avatarKey)
        {
            {
                _alphaSeparationTransformationsOpen = EditorGUILayout.Foldout(
                    _alphaSeparationTransformationsOpen,
                    "Alpha Separator",
                    EditorStyles.foldoutHeader);
                OnFoldoutHeaderDrawnForTest?.Invoke("Alpha Separator");
                if (!_alphaSeparationTransformationsOpen)
                {
                    return;
                }

                EditorGUILayout.LabelField(
                    RowText.DisclosureSentence(0),
                    EditorStyles.wordWrappedLabel);
                EditorGUILayout.LabelField(
                    RowText.DisclosureSentence(1),
                    EditorStyles.wordWrappedLabel);
                EditorGUILayout.LabelField(
                    RowText.DisclosureSentence(2),
                    EditorStyles.wordWrappedLabel);

                if (Event.current.type == EventType.Layout)
                {
                    _dryRunCompletedLatched = _dryRun != null && _dryRun.Done;
                }

                var fingerprint = optimizer != null
                    ? PlayModeBuildStore.ComputePolicyFingerprint(
                        optimizer, EditorUserBuildSettings.activeBuildTarget)
                    : null;
                var playRecord = (!string.IsNullOrEmpty(avatarKey) && !string.IsNullOrEmpty(fingerprint))
                    ? PlayModeBuildStore.TryLoad(avatarKey, fingerprint)
                    : null;

                if (playRecord != null)
                {
                    const string playSentence =
                        "This view shows accurate results from the Play mode build.";
                    EditorGUILayout.HelpBox(playSentence, MessageType.Info);
                    OnHelpBoxDrawnForTest?.Invoke(playSentence, MessageType.Info);

                    if (playRecord.avatarRows != null)
                    {
                        foreach (var serializedRow in playRecord.avatarRows)
                        {
                            DrawTransformationRow(
                                MaterialTransformationRow.FromSerialized(serializedRow),
                                avatarRoot);
                        }
                    }

                    if (playRecord.rendererRows != null)
                    {
                        foreach (var serializedRow in playRecord.rendererRows)
                        {
                            DrawTransformationRow(
                                MaterialTransformationRow.FromSerialized(serializedRow),
                                avatarRoot);
                        }
                    }

                    return;
                }

                // The already computed live key validates the retained
                // run before any row draws. Invalidation outranks the
                // ordinary cancelled branch, so a rejected run never
                // offers Compute. Refresh above discards the run
                // through the existing flow.
                if (_dryRun != null && !_dryRun.ValidatePolicy(fingerprint))
                {
                    const string settingsSentence =
                        "Settings changed. Select Refresh to compute new results.";
                    EditorGUILayout.HelpBox(settingsSentence, MessageType.Info);
                    OnHelpBoxDrawnForTest?.Invoke(
                        settingsSentence, MessageType.Info);
                    return;
                }

                if (_dryRun == null)
                {
                    _dryRun = new AlphaSeparationDryRun(
                        optimizer,
                        () => EditorUserBuildSettings.activeBuildTarget);
                    _dryRun.RepaintRequested = RequestHostRepaint;
                    _dryRun.Begin();
                    _dryRunCompletedLatched = false;
                    RequestHostRepaint();
                }

                if (_dryRun != null && _dryRun.IsCancelled)
                {
                    EditorGUILayout.HelpBox("AMUSE material transformation analysis was cancelled.", MessageType.Info);
                    OnHelpBoxDrawnForTest?.Invoke("AMUSE material transformation analysis was cancelled.", MessageType.Info);
                    OnButtonDrawnForTest?.Invoke("Compute");
                    if (GUILayout.Button("Compute", GUILayout.Width(80)) ||
                        (ButtonClickOverrideForTest != null && ButtonClickOverrideForTest("Compute")))
                    {
                        _dryRun = null;
                        _dryRunCompletedLatched = false;
                    }
                    return;
                }

                if (!_dryRunCompletedLatched)
                {
                    var text = _dryRun != null && _dryRun.TotalRendererCount > 0
                        ? $"AMUSE is computing material transformations: renderer {_dryRun.CurrentRendererIndex + 1} of {_dryRun.TotalRendererCount}."
                        : "AMUSE is computing material transformations.";
                    EditorGUILayout.HelpBox(text, MessageType.Info);
                    OnHelpBoxDrawnForTest?.Invoke(text, MessageType.Info);
                    OnButtonDrawnForTest?.Invoke("Cancel");
                    if (GUILayout.Button("Cancel", GUILayout.Width(60)) ||
                        (ButtonClickOverrideForTest != null && ButtonClickOverrideForTest("Cancel")))
                    {
                        _dryRun?.Cancel();
                        GUIUtility.ExitGUI();
                    }
                    return;
                }

                foreach (var row in _dryRun.AvatarRows)
                {
                    DrawTransformationRow(row, avatarRoot);
                }

                foreach (var row in _dryRun.RendererRows)
                {
                    DrawTransformationRow(row, avatarRoot);
                }
            }
        }

        /// <summary>
        /// The nested Atlasing view. It shows which slots atlas
        /// together and which slots do not, each with its cause. It
        /// computes on the layout pass when it opens, when an input
        /// changes, and after Refresh. It never calls the alpha view
        /// test hooks, so the alpha view counts stay exact.
        /// </summary>
        private void DrawAtlasTransformations(AmuseAvatarOptimizer optimizer)
        {
            _atlasTransformationsOpen = EditorGUILayout.Foldout(
                _atlasTransformationsOpen,
                "Atlasing",
                EditorStyles.foldoutHeader);
            OnFoldoutHeaderDrawnForTest?.Invoke("Atlasing");
            if (!_atlasTransformationsOpen || optimizer == null)
            {
                CloseAppearance("Atlas");
                return;
            }

            EditorGUILayout.LabelField(
                RowText.AtlasDisclosureSentence(),
                EditorStyles.wordWrappedLabel);

            if (Event.current.type == EventType.Layout)
            {
                var activeTarget = EditorUserBuildSettings.activeBuildTarget;
                if (_atlasPreview == null)
                {
                    try
                    {
                        _atlasPreview = AtlasPreview.Compute(
                            optimizer,
                            activeTarget,
                            AtlasBudgetLimits.Provider());
                    }
                    catch (Exception e)
                    {
                        // The same handling as the errored row of the
                        // alpha view: the console keeps the stack, and
                        // the view offers Refresh.
                        Debug.LogException(e);
                        _atlasPreview = AtlasPreviewResult.Error();
                    }
                }
            }

            var preview = _atlasPreview;
            if (preview == null)
            {
                return;
            }

            if (preview.Errored)
            {
                EditorGUILayout.HelpBox(
                    RowText.AtlasErroredSentence(), MessageType.Warning);
                return;
            }

            if (preview.BannerSentence != null)
            {
                EditorGUILayout.HelpBox(
                    preview.BannerSentence, MessageType.Info);
                return;
            }

            var pageCount = 0;
            long pageBytes = 0;
            foreach (var pageSet in preview.PageSets)
            {
                pageCount += pageSet.PageCount;
                pageBytes += pageSet.PageBytes;
            }

            EditorGUILayout.LabelField(
                RowText.AtlasSummarySentence(
                    preview.AtlasedSlotCount,
                    preview.SlotCount,
                    preview.PageSets.Count,
                    pageCount,
                    pageBytes),
                EditorStyles.wordWrappedLabel);
            if (preview.PageSets.Count > 0)
                EditorGUILayout.LabelField("Pages, settings and mesh copies: up to " + AmuseReports.ByteSizePhrase(preview.AddedBytes) +
                    ". Estimated temporary atlas peak: " + AmuseReports.ByteSizePhrase(preview.EditorPeak) +
                    ". Atlasing alone removes no slots.", EditorStyles.wordWrappedMiniLabel);

            foreach (var pageSet in preview.PageSets)
            {
                DrawAtlasPageSet(pageSet);
            }

            if (preview.Refusals.Count > 0)
            {
                _atlasRefusalsOpen = EditorGUILayout.Foldout(
                    _atlasRefusalsOpen,
                    RowText.AtlasNotAtlasedHeader(preview.Refusals.Count),
                    true,
                    EditorStyles.foldout);
                if (_atlasRefusalsOpen)
                {
                    foreach (var record in preview.Refusals)
                    {
                        DrawAtlasRefusal(record);
                    }
                }
            }

            if (preview.PageSets.Count == 0 && preview.Refusals.Count == 0)
            {
                EditorGUILayout.LabelField(RowText.NoRenderersSentence());
            }
        }

        /// <summary>
        /// The nested Material Merging view. It shows which slots merge
        /// together and which slots do not, each with its cause. It
        /// computes on the layout pass when it opens, when an input
        /// changes, and after Refresh, like the Atlasing view.
        /// </summary>
        private void DrawMergeTransformations(AmuseAvatarOptimizer optimizer)
        {
            _mergeTransformationsOpen = EditorGUILayout.Foldout(
                _mergeTransformationsOpen,
                "Material Merging",
                EditorStyles.foldoutHeader);
            OnFoldoutHeaderDrawnForTest?.Invoke("Material Merging");
            if (!_mergeTransformationsOpen || optimizer == null)
            {
                CloseAppearance("Native");
                CloseAppearance("Merge");
                return;
            }

            EditorGUILayout.LabelField(
                RowText.MergeDisclosureSentence(),
                EditorStyles.wordWrappedLabel);

            if (Event.current.type == EventType.Layout)
            {
                var activeTarget = EditorUserBuildSettings.activeBuildTarget;
                if (_mergePreview == null)
                {
                    try
                    {
                        _mergePreview = MergePreview.Compute(
                            optimizer, activeTarget);
                    }
                    catch (Exception e)
                    {
                        // The same handling as the Atlasing view: the
                        // console keeps the stack, and the view offers
                        // Refresh.
                        Debug.LogException(e);
                        _mergePreview = MergePreviewResult.Error();
                    }
                }
            }

            var preview = _mergePreview;
            if (preview == null)
            {
                return;
            }

            if (preview.Errored)
            {
                EditorGUILayout.HelpBox(
                    RowText.MergeErroredSentence(), MessageType.Warning);
                return;
            }

            if (preview.BannerSentence != null)
            {
                EditorGUILayout.HelpBox(
                    preview.BannerSentence, MessageType.Info);
                return;
            }

            EditorGUILayout.LabelField("Direct slot reduction: " + preview.DirectSlots +
                ". Additional slots conditional on d4rk: " + preview.ConditionalSlots + ".", EditorStyles.wordWrappedLabel);
            if (preview.ParameterLines.Count > 0)
            {
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    EditorGUILayout.LabelField("Shader settings", EditorStyles.boldLabel);
                    EditorGUILayout.LabelField("Settings textures: " + AmuseReports.ByteSizePhrase(preview.MappedParameterBytes),
                        EditorStyles.wordWrappedMiniLabel);
                    foreach (var line in preview.ParameterLines) EditorGUILayout.LabelField(line, EditorStyles.wordWrappedLabel);
                    foreach (var use in preview.ParameterSlots) DrawInspection("Merge", use);
                }
            }
            if (preview.NativeLines.Count > 0)
            {
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    EditorGUILayout.LabelField("Native transformations", EditorStyles.boldLabel);
                    EditorGUILayout.LabelField("Added texture storage: " + AmuseReports.ByteSizePhrase(preview.NativeBytes) +
                        ". Original textures may stay in memory.", EditorStyles.wordWrappedMiniLabel);
                    int end = preview.FirstChange + preview.ChangeCount;
                    for (int i = preview.FirstChange; i < end; i++)
                    {
                        var line = preview.NativeLines[i];
                        if (line.StartsWith("Review:", StringComparison.Ordinal)) EditorGUILayout.HelpBox(line, MessageType.Warning);
                        else EditorGUILayout.LabelField(line, EditorStyles.wordWrappedLabel);
                    }
                    foreach (var use in preview.NativeSlots) DrawInspection("Native", use);
                    var refusals = preview.NativeLines.Count - preview.ChangeCount;
                    if (refusals > 0)
                    {
                        _nativeRefusalsOpen = EditorGUILayout.Foldout(_nativeRefusalsOpen,
                            "Kept inputs and rejected alternatives (" + refusals + ")", true);
                        if (_nativeRefusalsOpen)
                            for (int i = 0; i < preview.NativeLines.Count; i++)
                                if (i < preview.FirstChange || i >= end)
                                    EditorGUILayout.LabelField(preview.NativeLines[i], EditorStyles.wordWrappedLabel);
                    }
                }
            }
            if (!optimizer.MaterialMergingEnabled)
            {
                EditorGUILayout.LabelField("Material Merging is off. No slots will be joined.", EditorStyles.wordWrappedLabel);
                return;
            }
            EditorGUILayout.LabelField(RowText.MergeSummarySentence(preview.MergedSlotCount, preview.SlotCount,
                preview.Groups.Count, preview.MeshBytes), EditorStyles.wordWrappedLabel);

            for (var index = 0; index < preview.Groups.Count; index++)
            {
                DrawMergeGroup(index, preview.Groups[index]);
            }

            if (preview.Refusals.Count > 0)
            {
                _mergeRefusalsOpen = EditorGUILayout.Foldout(
                    _mergeRefusalsOpen,
                    RowText.MergeNotMergedHeader(preview.Refusals.Count),
                    true,
                    EditorStyles.foldout);
                if (_mergeRefusalsOpen)
                {
                    foreach (var record in preview.Refusals)
                    {
                        DrawMergeRefusal(record);
                    }
                }
            }

            if (preview.SlotCount == 0)
            {
                EditorGUILayout.LabelField(RowText.NoRenderersSentence());
            }
        }

        private (string Section, (Renderer Renderer, int Slot, Material Material) Use, bool Reverse, bool Close)?
            _pendingInspection;

        private void ApplyInspection(AmuseAvatarOptimizer optimizer, BuildTarget buildTarget)
        {
            if (!_pendingInspection.HasValue) return;
            var request = _pendingInspection.Value;
            CloseAppearance();
            if (request.Close) return;
            _appearance = MaterialAppearance.Capture(optimizer, buildTarget, request.Use, request.Reverse);
            _inspectionSection = request.Section;
            _inspected = request.Use;
            _reverse = request.Reverse;
        }

        private void DrawInspection(string section, (Renderer Renderer, int Slot, Material Material) use)
        {
            if (use.Renderer == null || use.Material == null) return;
            var active = _appearance != null && _inspectionSection == section && _inspected.Equals(use);
            var label = (active ? "Close comparison" : "Before / After") + "  ·  " + use.Renderer.name + "  /  Slot " + use.Slot;
            OnButtonDrawnForTest?.Invoke(label);
            if (GUILayout.Button(label) || ButtonClickOverrideForTest?.Invoke(label) == true)
            {
                // A comparison adds layout controls. Never change the row
                // structure between Layout and its corresponding Repaint.
                _pendingInspection = (section, use, false, active);
                RequestHostRepaint();
            }
            if (!active) return;
            if (_appearance.Refusal != null)
            {
                EditorGUILayout.HelpBox(_appearance.Refusal, MessageType.Warning);
                return;
            }
            var space = GUILayoutUtility.GetAspectRect(2, GUILayout.MaxHeight(256 + EditorGUIUtility.singleLineHeight));
            if (Event.current.type == EventType.Repaint)
            {
                var width = Mathf.Floor((space.width - 4) * .5f);
                DrawStill(space.x, width, "Before", _appearance.Before);
                DrawStill(space.x + width + 4, width, "After", _appearance.After);
            }
            EditorGUILayout.LabelField("Default material on the source submesh, in local space. " +
                "This still does not show animation, skinning or the fallback shader.", EditorStyles.wordWrappedMiniLabel);
            if (GUILayout.Button(_reverse ? "View front" : "View back"))
            {
                _pendingInspection = (section, use, !_reverse, false);
                RequestHostRepaint();
            }

            void DrawStill(float x, float width, string caption, Texture2D image)
            {
                float line = EditorGUIUtility.singleLineHeight;
                GUI.Label(new Rect(x, space.y, width, line), caption, EditorStyles.boldLabel);
                GUI.DrawTexture(new Rect(x, space.y + line, width, space.height - line), image, ScaleMode.ScaleToFit);
            }
        }

        private void CloseAppearance(string section = null)
        {
            // A different comparison can be queued while these stills are visible.
            if (section == null || _pendingInspection?.Section == section) _pendingInspection = null;
            if (section != null && _inspectionSection != section) return;
            _inspectionSection = null;
            _appearance?.Dispose();
            _appearance = null;
            _inspected = default;
        }

        private static void MaterialWarning(string message)
        {
            EditorGUILayout.HelpBox(message, MessageType.Warning);
            OnHelpBoxDrawnForTest?.Invoke(message, MessageType.Warning);
        }

        /// <summary>
        /// One stock merge group with its mode, cost and slot rows.
        /// </summary>
        private void DrawMergeGroup(int index, MergeGroupRecord group)
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField(
                    "Group " + index + ": " + group.ShaderRowName,
                    EditorStyles.boldLabel);
                EditorGUILayout.LabelField(
                    RowText.MergeModeSentence(group.Mode),
                    EditorStyles.wordWrappedMiniLabel);
                if (group.OrderReview != null) EditorGUILayout.HelpBox(group.OrderReview, MessageType.Warning);
                EditorGUILayout.LabelField(
                    "Adds " + AmuseReports.ByteSizePhrase(group.AddedBytes));
                EditorGUILayout.LabelField("Direct slot reduction: " + group.DirectSlotReduction);
                if (group.Destination >= 0)
                    EditorGUILayout.LabelField("Output slot: " + group.Destination + ". Renderers removed: " + group.RemovedRenderers);
                if (group.D4rkDependent)
                {
                    EditorGUILayout.LabelField(
                        "Additional slots conditional on d4rk: " + group.ConditionalSlotReduction,
                        EditorStyles.wordWrappedMiniLabel);
                }

                for (var id = 0; id < group.Uses.Count; id++)
                {
                    var use = group.Uses[id];
                    DrawAtlasSlotFields(use.Renderer, use.Material, id > 0);
                    if (!_mergePreview.NativeSlots.Contains(use) && !_mergePreview.MappedGroup(use, out _)) DrawInspection("Merge", use);
                }
            }

            EditorGUILayout.Space(8);
        }

        /// <summary>
        /// One slot that did not merge: the renderer and material
        /// fields, then the slot, the cause and its detail.
        /// </summary>
        private static void DrawMergeRefusal(MergeUseRefusalRecord record)
        {
            DrawAtlasSlotFields(record.Renderer, record.Material, false);

            var cause = AmuseReportStrings.Get(
                AmuseReportStrings.MergeUseKey(record.Refusal) + ":short");
            var text = "Slot " +
                record.SlotIndex.ToString(CultureInfo.InvariantCulture) +
                ": " + cause + "." +
                (record.Detail.Length == 0 ? "" : " " + record.Detail);

            EditorGUI.indentLevel++;
            EditorGUILayout.LabelField(text, EditorStyles.wordWrappedLabel);
            EditorGUI.indentLevel--;
        }

        /// <summary>
        /// One page set as a box: the title, one line per page, the
        /// added memory, then the member rows beside a select button.
        /// </summary>
        private void DrawAtlasPageSet(AtlasPageSet pageSet)
        {
            OnAtlasPageSetDrawnForTest?.Invoke(pageSet);
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField(
                    "Page set " + pageSet.GroupIndex + ": " +
                    pageSet.ShaderRowName,
                    EditorStyles.boldLabel);
                if (pageSet.SurfaceSummary.Length != 0)
                    EditorGUILayout.LabelField(pageSet.SurfaceSummary, EditorStyles.wordWrappedMiniLabel);
                for (var index = 0; index < pageSet.Pages.Count; index++)
                {
                    EditorGUILayout.LabelField(
                        AmuseReports.AtlasPageLine(index, pageSet.Pages[index]),
                        EditorStyles.wordWrappedMiniLabel);
                }

                EditorGUILayout.LabelField(
                    "Adds " + AmuseReports.ByteSizePhrase(pageSet.PageBytes));

                var materials = new List<UnityEngine.Object>();
                foreach (var member in pageSet.Members)
                {
                    if (member.Material != null &&
                        !materials.Contains(member.Material))
                    {
                        materials.Add(member.Material);
                    }
                }

                using (new EditorGUILayout.HorizontalScope())
                {
                    using (new EditorGUILayout.VerticalScope())
                    {
                        for (var index = 0;
                            index < pageSet.Members.Count;
                            index++)
                        {
                            var member = pageSet.Members[index];
                            DrawAtlasSlotFields(
                                member.Renderer, member.Material, index > 0);
                            DrawInspection("Atlas", (member.Renderer, member.SlotIndex, member.Material));
                        }
                    }

                    if (GUILayout.Button(
                            new GUIContent(
                                "S",
                                "Selects the " + materials.Count +
                                " materials of this page set"),
                            GUILayout.Width(20)))
                    {
                        Selection.objects = materials.ToArray();
                    }
                }
            }

            EditorGUILayout.Space(8);
        }

        /// <summary>
        /// One slot that did not atlas: the renderer and material
        /// fields, then the cause with its detail. The tooltip holds
        /// the full console description and the hint.
        /// </summary>
        private static void DrawAtlasRefusal(AtlasUseRefusalRecord record)
        {
            OnAtlasRefusalDrawnForTest?.Invoke(record);
            DrawAtlasSlotFields(record.Renderer, record.Material, false);

            var key = AmuseReportStrings.AtlasKey(record.Cause);
            var cause = AmuseReportStrings.Get(key + ":short");
            var text = (cause.Length == 0
                    ? cause
                    : char.ToUpperInvariant(cause[0]) + cause.Substring(1)) +
                "." + (record.Detail.Length == 0 ? "" : " " + record.Detail);
            var tooltip = AmuseReportStrings.Format(
                    key + ":description",
                    AmuseReports.AtlasUseArguments(record)) +
                "\n\n" + AmuseReportStrings.Get(key + ":hint");

            EditorGUI.indentLevel++;
            EditorGUILayout.LabelField(
                new GUIContent(text, tooltip),
                EditorStyles.wordWrappedLabel);
            EditorGUI.indentLevel--;
        }

        /// <summary>
        /// The renderer field and the material field of one slot, laid
        /// out like a slot row of the alpha view. A later row of a page
        /// set starts with a small space, as the grouping view of
        /// d4rkAvatarOptimizer does.
        /// </summary>
        private static void DrawAtlasSlotFields(
            Renderer renderer,
            Material material,
            bool indentRow)
        {
            int indentOffset = EditorGUI.indentLevel * 15;
            float halfWidth = Mathf.Max(
                60f,
                (EditorGUIUtility.currentViewWidth - indentOffset - 30f) / 2f -
                    20f);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (indentRow)
                {
                    GUILayout.Space(15);
                }

                EditorGUILayout.ObjectField(
                    renderer, typeof(Renderer), true, GUILayout.Width(halfWidth));
                int originalIndent = EditorGUI.indentLevel;
                EditorGUI.indentLevel = 0;
                EditorGUILayout.ObjectField(material, typeof(Material), false);
                EditorGUI.indentLevel = originalIndent;
            }
        }

        /// <summary>
        /// One display row. A banner row, an errored row, and a
        /// refused renderer row draw as warnings. A slot row renders
        /// the renderer object field and material object field side by
        /// side on line one. When the renderer is null, a bold label
        /// renders the path instead. The second line shows the indented
        /// status sentence. Every other row draws as a plain line.
        /// </summary>
        private static void DrawTransformationRow(
            MaterialTransformationRow row,
            Transform avatarRoot)
        {
            OnTransformationRowDrawnForTest?.Invoke(row, avatarRoot);
            switch (row.Kind)
            {
                case MaterialTransformationRowKind.Banner:
                case MaterialTransformationRowKind.Errored:
                    EditorGUILayout.HelpBox(row.Sentence, MessageType.Warning);
                    return;
                case MaterialTransformationRowKind.Renderer:
                    EditorGUILayout.HelpBox(row.Sentence, MessageType.Warning);
                    return;
                case MaterialTransformationRowKind.Slot:
                    Renderer renderer = null;
                    if (avatarRoot != null)
                    {
                        renderer = string.IsNullOrEmpty(row.RendererPath)
                            ? avatarRoot.GetComponent<Renderer>()
                            : avatarRoot.Find(row.RendererPath)?.GetComponent<Renderer>();
                    }

                    Material material = null;
                    var materials = renderer != null ? renderer.sharedMaterials : null;
                    if (materials != null && row.SlotIndex >= 0 && row.SlotIndex < materials.Length)
                    {
                        material = materials[row.SlotIndex];
                    }

                    if (!string.IsNullOrEmpty(row.SourceMaterialPath))
                    {
                        var currentPath = material != null ? AssetDatabase.GetAssetPath(material) : null;
                        if (currentPath != row.SourceMaterialPath)
                        {
                            var loaded = AssetDatabase.LoadAssetAtPath<Material>(row.SourceMaterialPath);
                            if (loaded != null)
                            {
                                material = loaded;
                            }
                        }
                    }

                    int indentOffset = EditorGUI.indentLevel * 15;
                    float halfWidth = Mathf.Max(60f, (EditorGUIUtility.currentViewWidth - indentOffset) / 2f - 20f);
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (renderer != null)
                        {
                            EditorGUILayout.ObjectField(renderer, typeof(Renderer), true, GUILayout.Width(halfWidth));
                            OnRendererObjectFieldDrawnForTest?.Invoke(renderer, typeof(Renderer), true);
                        }
                        else
                        {
                            var pathLabel = row.RendererPath ?? string.Empty;
                            EditorGUILayout.LabelField(pathLabel, EditorStyles.boldLabel, GUILayout.Width(halfWidth));
                            OnRendererLabelDrawnForTest?.Invoke(pathLabel, EditorStyles.boldLabel);
                        }

                        int originalIndent = EditorGUI.indentLevel;
                        EditorGUI.indentLevel = 0;
                        EditorGUILayout.ObjectField(material, typeof(Material), false);
                        OnMaterialObjectFieldDrawnForTest?.Invoke(material, typeof(Material), false);
                        EditorGUI.indentLevel = originalIndent;
                    }

                    EditorGUI.indentLevel++;
                    EditorGUILayout.LabelField(row.Sentence);
                    EditorGUI.indentLevel--;
                    return;
                default:
                    EditorGUILayout.LabelField(row.Sentence);
                    return;
            }
        }

        /// <summary>
        /// The repaint the dry run asks for after an advancing pass.
        /// The production host is the inspector window, and the
        /// editor's own Repaint targets that window. The verified
        /// harness aims the repaint at its utility window instead,
        /// because an inspector repaint never reaches it.
        /// </summary>
        private void RequestHostRepaint()
        {
            (HostRepaintOverride ?? Repaint)();
        }


        /// <summary>
        /// The preset row. One button per shipped preset file, in the
        /// fixed order safe, normal, aggressive. A button presses only
        /// while the component matches that preset on all twenty-one
        /// fields, so the pressed state is always honest and never
        /// stored. A broken preset file turns the row off with a
        /// warning, because a row over a partial preset universe could
        /// claim a match it cannot prove.
        /// </summary>
        private void DrawPresetRow()
        {
            if (_presets == null)
            {
                PresetFileStore.TryLoadAll(
                    out _presets, out _presetProblemFile,
                    out _presetProblem);
            }
            if (_presetProblem != PresetLoadRefusal.None)
            {
                EditorGUILayout.HelpBox(
                    "The preset file " + _presetProblemFile + " is not " +
                    "valid: " + _presetProblem + ". The preset row " +
                    "stays off. Fix the file or reinstall the package.",
                    MessageType.Warning);
                return;
            }

            var component = (AmuseAvatarOptimizer)target;
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(
                    "Presets", EditorStyles.boldLabel, GUILayout.Width(50));
                foreach (var preset in _presets)
                {
                    var matched = preset.Matches(component);
                    var clicked = GUILayout.Toggle(
                        matched,
                        new GUIContent(preset.Name, preset.Description),
                        GUI.skin.button);
                    if (clicked && !matched)
                    {
                        serializedObject.Update();
                        PresetApplier.Apply(preset, serializedObject);
                    }
                }
            }
        }

        /// <summary>
        /// The Atlasing master row copy. It states what moves, what
        /// stays, and that atlasing alone does not reduce draw calls
        /// (atlasing design sections 1 and 11).
        /// </summary>
        private static readonly GUIContent AtlasingSwitchContent = new GUIContent(
            "Atlasing (Experimental)",
            "Moves the main color textures of supported materials " +
            "onto shared atlas pages and rewrites the mesh UVs. " +
            "It is experimental and off by default. " +
            "Materials that AMUSE cannot prove keep their textures " +
            "and get a report line. Turn on Material Merging to combine " +
            "matching slots. Texture memory can grow. Turn this on to " +
            "atlas this avatar. While it is off, nothing is analyzed, " +
            "moved, or reported for the feature.");

        /// <summary>
        /// The Material Merging master row copy. Merging design
        /// section 6.10.
        /// </summary>
        private static readonly GUIContent MergingSwitchContent = new GUIContent(
            "Material Merging (Experimental)",
            "Merges compatible slots, which can reduce draw calls. It is experimental and off " +
            "by default. Materials that AMUSE cannot prove stay as they " +
            "are and get a report line. Presets do not change this " +
            "switch. While it is off, nothing is analyzed, merged, or " +
            "reported for the feature.");

        private static readonly GUIContent ExtraMemoryContent = new GUIContent(
            "Extra Memory (MB)",
            "The combined allowance for atlas pages, native textures and extra mesh data. " +
            "Zero allows no growth. One MB is 1,048,576 bytes.");

        private static readonly string[] ObjectiveNames = { "Balanced", "Rendering", "Memory" };
        private static readonly string[] EffortNames = { "Fast", "Thorough" };

        private void DrawSelectionSettings()
        {
            using (new EditorGUI.IndentLevelScope(2))
            {
                var previousWidth = EditorGUIUtility.labelWidth;
                EditorGUIUtility.labelWidth = Mathf.Max(previousWidth, 180);
                EditorGUILayout.LabelField("Material Selection", EditorStyles.boldLabel);
                Choice("_selectionObjective", "Objective", ObjectiveNames);
                Choice("_searchEffort", "Search Effort", EffortNames);
                EditorGUILayout.PropertyField(serializedObject.FindProperty("_rankAware"),
                    new GUIContent("Favor Rank Thresholds", "Favor reachable Windows material and texture " +
                        "category thresholds. This cannot predict the overall VRChat rank."));
                Memory("_extraMemoryMegabytes", ExtraMemoryContent);
                Memory("_parameterMemoryMegabytes", new GUIContent("Parameter Maps (MB)",
                    "Part of Extra Memory, not in addition. Safe allows no growth. " +
                    "A budget alone does not authorize new maps."));
                EditorGUIUtility.labelWidth = previousWidth;
            }
            serializedObject.ApplyModifiedProperties();

            void Choice(string name, string label, string[] choices)
            {
                var property = serializedObject.FindProperty(name);
                WarnWhenOutOfBand(label, property.intValue, 0, choices.Length - 1);
                EditorGUI.BeginChangeCheck();
                var value = EditorGUILayout.Popup(label, property.intValue, choices);
                if (EditorGUI.EndChangeCheck()) property.intValue = value;
            }

            void Memory(string name, GUIContent label)
            {
                const int max = AmuseAvatarOptimizer.MaximumExtraMemoryMegabytes;
                var property = serializedObject.FindProperty(name);
                WarnWhenOutOfBand(label.text, property.intValue, 0, max);
                EditorGUI.BeginChangeCheck();
                var value = EditorGUILayout.DelayedIntField(label, Mathf.Clamp(property.intValue, 0, max));
                if (EditorGUI.EndChangeCheck()) property.intValue = Mathf.Clamp(value, 0, max);
            }
        }

        private static readonly GUIContent BakeNativeContent = new GUIContent(
            "Bake Native Textures",
            "Fold a binary backlight tint or shadow strength into an existing " +
            "texture input. AMUSE checks every mip level. Baking alone never disables streaming.");

        private static readonly string[] NativeQualityNames = { "Safe", "Normal", "Aggressive" };

        private static readonly GUIContent AllowDrawOrderChangeContent = new GUIContent(
            "Allow Draw Order Change",
            "Turn this on to allow a merge of opaque and cutout " +
            "materials that write depth and do not draw next to each " +
            "other in one renderer. Their draw order can then change. " +
            "Overlapping parts at equal depth can look different. " +
            "Materials that blend or write no depth never merge this " +
            "way. Off keeps such materials apart. The Safe preset " +
            "turns this off.");

        private static readonly GUIContent MaximumPageSizeContent = new GUIContent(
            "Maximum Page Size",
            "The largest width or height of one atlas page, in " +
            "texels. VRChat does not accept a texture larger than " +
            "8192. A region that does not fit an empty page of " +
            "this size keeps its own texture.");

        private static readonly GUIContent ProtectedMipLevelsContent = new GUIContent(
            "Protected Mip Levels",
            "How many of the largest mipmap levels each page copies " +
            "from the source without a change. More levels need " +
            "wider page borders, so the pages grow. The default of " +
            "1 protects the level that shows at normal distances. UV islands and competing " +
            "rectangles also require exact lower mips.");

        /// <summary>
        /// The Alpha Separator master row copy. The promise of a later
        /// switch became this feature, so the copy names the two
        /// sub-switches and their placement below, one indent down.
        /// </summary>
        private static readonly GUIContent MasterSwitchContent = new GUIContent(
            "Alpha Separator",
            "Turn this off to skip alpha separation on this " +
            "avatar. Nothing is analyzed, moved, or reported " +
            "for the feature. When this switch is on, the " +
            "Cutout Separator and Transparent Separator " +
            "switches draw below it, one indent level down.");

        private static readonly GUIContent MipCapRowContent = new GUIContent(
            "Smallest Tested Mipmap",
            "A mipmap is a smaller copy of a texture. Each " +
            "copy is half the size of the copy before it. " +
            "The GPU shows the small copies when the avatar " +
            "is far away or small on screen.\n\n" +
            "A transparent texture often fades at small " +
            "copies, because averaging mixes transparent " +
            "texels into solid ones. A texel is one pixel of " +
            "a texture. AMUSE checks the copies before it " +
            "moves a triangle onto an opaque material. One " +
            "faded texel in a checked copy stops the move. " +
            "Textures with transparency can fail at a small " +
            "copy for this reason.\n\n" +
            "This setting sets the smallest copy AMUSE " +
            "checks. AMUSE ignores every smaller copy. " +
            "Moving toward mip 0 can improve performance at " +
            "the cost of quality at a distance. Moving away " +
            "from mip 0 can improve quality at a distance at " +
            "the cost of performance. Mip 0 is the full " +
            "texture. A 2048 by 2048 texture renders at 128 " +
            "by 128 at mip 4. The default of Mip 4 fits most " +
            "viewing distances. Select All Mips to check " +
            "every copy. This is the safest choice.\n\n" +
            "Select a larger level when a part looks solid " +
            "at long distance where it should show through. " +
            "Select a smaller level when AMUSE moves too few " +
            "triangles.");

        private static readonly GUIContent MinTextureRowContent = new GUIContent(
            "Smallest Tested Texture",
            "This setting works like Smallest Tested " +
            "Mipmap, but as an absolute size in texels " +
            "instead of a mipmap number. A mipmap is a " +
            "smaller copy of a texture. AMUSE stops checking " +
            "a texture when a copy is smaller than this size " +
            "on either side. A texture smaller than this " +
            "size on either side is never checked, so its " +
            "triangles never move.\n\n" +
            "Select All Sizes to check every copy of every " +
            "texture. Select a smaller size to check more " +
            "copies when a part looks solid far away where " +
            "it should show through. Select a larger size to " +
            "check fewer copies when AMUSE moves too few " +
            "triangles. The default of 128 fits most " +
            "viewing distances.");

        private static readonly GUIContent MaterialCoverageRowContent =
            new GUIContent(
                "Minimum Opaque Coverage to Convert (Per Material)",
                "AMUSE moves proven opaque triangles of a mixed " +
                "material onto a separate opaque material. Each " +
                "split adds one draw call, and draw calls cost " +
                "CPU time. This setting sets the smallest share " +
                "of proven opaque triangles a mixed material " +
                "needs before AMUSE does the split. The share " +
                "counts every triangle of that material slot." +
                "\n\n" +
                "Use 0 to always split when at least one triangle " +
                "is proven opaque. Raise the value to skip splits " +
                "that move too little.");

        private static readonly GUIContent PreserveCoverageRowContent =
            new GUIContent(
                "Minimum Opaque Coverage to Preserve (Per Material)",
                "AMUSE splits a mixed material. The proven opaque " +
                "triangles move onto a separate opaque material. " +
                "Each split adds one draw call. Some materials " +
                "are almost fully opaque. A split for such a " +
                "material can cost more than it saves. A material " +
                "whose unproven share sits below this value skips " +
                "the split. It moves onto the opaque material in " +
                "full. No proof is needed for the move. Triangles " +
                "that would keep their transparency lose it. The " +
                "share counts the triangles of one submesh. A " +
                "material slot that binds several submeshes " +
                "flattens only when every one of its submeshes " +
                "sits below this value. This setting works " +
                "together with Minimum Opaque Coverage to Convert " +
                "(Per Material). The convert setting decides " +
                "whether a split is big enough to pay for. This " +
                "setting decides whether a material is opaque " +
                "enough to skip the split. The value 0 never " +
                "flattens a material. It is the Safe preset value.");

        private static readonly GUIContent TextureClampRowContent =
            new GUIContent(
                "Alpha Upper Clamp to Convert (Per Texture)",
                "Alpha is how strong transparency is. A value " +
                "of 100 is fully opaque. Some mixed transparent " +
                "and opaque materials hold texels that are " +
                "nearly opaque but not truly opaque. Alpha at " +
                "or above this value counts as opaque evidence. " +
                "Lowering this value admits more nearly opaque " +
                "texels. A texel is one pixel of a texture." +
                "\n\n" +
                "Admitted texels render fully opaque after a " +
                "move, so alpha gradients can show edges between " +
                "the split materials. The default of 100 is the " +
                "safest choice. Lower the value when a material " +
                "holds nearly opaque texels that keep its solid " +
                "parts on the transparent material.");

        private static readonly GUIContent PolygonCoverageRowContent =
            new GUIContent(
                "Minimum Opaque Coverage to Convert (Per Polygon)",
                "The minimum percentage of a polygon's texels " +
                "that must stay at or above the per-polygon " +
                "clamp before AMUSE moves the polygon onto an " +
                "opaque material. Texels below the clamp are " +
                "strays. This keeps a few stray texels from " +
                "keeping an intentional opaque face on the " +
                "transparent material, which wastes performance " +
                "on overdraw." +
                "\n\n" +
                "Lowering this value lets AMUSE ignore denser " +
                "strays. Ignored strays render fully opaque " +
                "after a move. The default of 100 is the safest " +
                "choice: no stray share is ever ignored.");

        private static readonly GUIContent PolygonClampRowContent =
            new GUIContent(
                "Alpha Upper Clamp to Convert (Per Polygon)",
                "Alpha below this value is a stray texel on the " +
                "polygon. AMUSE ignores strays only while the " +
                "coverage slider passes. Lowering this value " +
                "admits higher alpha values as strays, including " +
                "nearly opaque ones. A texel is one pixel of a " +
                "texture." +
                "\n\n" +
                "Ignored strays render fully opaque after a move, " +
                "so alpha gradients can lose their " +
                "transparency. The default of 100 admits nothing " +
                "and is the safest choice. Lower this value " +
                "together with the coverage slider when faint " +
                "strays keep an intentional opaque face on the " +
                "transparent material.");

        private static readonly GUIContent AcceptDesktopRowContent =
            new GUIContent(
                "Accept Desktop Anisotropy Differences",
                "Lets AMUSE prove opacity without anisotropic " +
                "footprints when the build target is Windows. " +
                "VRChat can filter textures anisotropically. " +
                "Proven parts can lose transparency near texture " +
                "edges or at oblique views. This setting does not " +
                "change texture filtering. The Safe, Normal, " +
                "and Aggressive presets turn this setting on.");

        private static readonly GUIContent AcceptMobileRowContent =
            new GUIContent(
                "Accept Mobile Anisotropy Differences",
                "Lets AMUSE prove opacity without anisotropic " +
                "footprints when the build target is Android or " +
                "iOS. AMUSE texture capture does not support " +
                "these targets. This setting alone enables no " +
                "conversion. The Safe, Normal, and Aggressive " +
                "presets turn this setting on.");

        private static readonly GUIContent ActiveSamplingProofRowContent =
            new GUIContent(
                "Active Sampling Proof",
                "The proof mode the current build target reads. " +
                "Changing the build target changes which " +
                "acceptance setting the build reads. It never " +
                "writes a value.");

        private static readonly GUIContent CutoutMipCapRowContent =
            new GUIContent(
                "Smallest Tested Mipmap",
                "A mipmap is a smaller copy of a texture. Each " +
                "copy is half the size of the copy before it. " +
                "The GPU shows the small copies when the avatar " +
                "is far away or small on screen. A cutout " +
                "texture uses a hard cutoff. A texel at or above " +
                "the cutoff is opaque. A texel below it is " +
                "discarded. The cutout proof checks the copies " +
                "before it moves a triangle onto an opaque " +
                "material. One unproven texel in a checked copy " +
                "stops the move. This setting sets the smallest " +
                "copy the cutout proof checks. AMUSE ignores " +
                "every smaller copy. Moving toward mip 0 can " +
                "improve performance at the cost of quality at a " +
                "distance. Moving away from mip 0 can improve " +
                "quality at a distance at the cost of " +
                "performance. Mip 0 is the full texture. A 2048 " +
                "by 2048 texture renders at 128 by 128 at mip 4. " +
                "The default of Mip 3 fits most viewing " +
                "distances. Select All Mips to check every copy. " +
                "This is the safest choice. Select a larger " +
                "level when a cutout part looks solid at long " +
                "distance where it should show through. Select a " +
                "smaller level when AMUSE moves too few cutout " +
                "triangles. This setting governs cutout sources " +
                "only. The Transparent submenu holds the " +
                "transparent setting.");

        private static readonly GUIContent CutoutMinTextureRowContent =
            new GUIContent(
                "Smallest Tested Texture",
                "This setting works like the cutout Smallest " +
                "Tested Mipmap, but as an absolute size in " +
                "texels instead of a mipmap number. A mipmap is " +
                "a smaller copy of a texture. The cutout proof " +
                "stops checking a texture when a copy is smaller " +
                "than this size on either side. A texture smaller " +
                "than this size on either side is never checked, " +
                "so its triangles never move. Select All Sizes to " +
                "check every copy of every texture. Select a " +
                "smaller size to check more copies when a cutout " +
                "part looks solid far away where it should show " +
                "through. Select a larger size to check fewer " +
                "copies when AMUSE moves too few cutout " +
                "triangles. The default of 128 fits most viewing " +
                "distances. This setting governs cutout sources " +
                "only. The Transparent submenu holds the " +
                "transparent setting.");

        private static readonly GUIContent CutoutMaterialCoverageRowContent =
            new GUIContent(
                "Minimum Opaque Coverage to Convert (Per Material)",
                "AMUSE moves proven opaque triangles of a mixed " +
                "cutout material onto a separate opaque material. " +
                "Each split adds one draw call, and draw calls " +
                "cost CPU time. This setting sets the smallest " +
                "share of proven opaque triangles a mixed cutout " +
                "material needs before AMUSE does the split. The " +
                "share counts every triangle of that material " +
                "slot. Use 0 to always split when at least one " +
                "triangle is proven opaque. Raise the value to " +
                "skip splits that move too little. This setting " +
                "governs cutout sources only. The Transparent " +
                "submenu holds the transparent setting.");

        private static readonly GUIContent CutoutPreserveCoverageRowContent =
            new GUIContent(
                "Minimum Opaque Coverage to Preserve (Per Material)",
                "AMUSE splits a mixed cutout material. The proven " +
                "opaque triangles move onto a separate opaque " +
                "material. Each split adds one draw call. Some " +
                "cutout materials are almost fully opaque. A " +
                "split for such a material can cost more than it " +
                "saves. A material whose unproven share sits " +
                "below this value skips the split. It moves onto " +
                "the opaque material in full. No proof is needed " +
                "for the move. Triangles that would keep their " +
                "transparency lose it. The share counts the " +
                "triangles of one submesh. A material slot that " +
                "binds several submeshes flattens only when every " +
                "one of its submeshes sits below this value. This " +
                "setting works together with the cutout Minimum " +
                "Opaque Coverage to Convert (Per Material). The " +
                "convert setting decides whether a split is big " +
                "enough to pay for. This setting decides whether " +
                "a material is opaque enough to skip the split. " +
                "The value 0 never flattens a material. It is the " +
                "Safe preset value. This setting governs cutout " +
                "sources only. The Transparent submenu holds the " +
                "transparent setting.");

        /// <summary>
        /// The Alpha Separator Settings row contents in draw order.
        /// One source of truth feeds both the draw calls and the
        /// shared label width, so a label change cannot drift away
        /// from its measurement. The Transparent submenu draws the
        /// first seven rows. The acceptance rows sit between the
        /// submenus and stay outside them. The Cutout submenu draws
        /// the last four rows.
        /// </summary>
        private static readonly GUIContent[] RowContents =
        {
            MipCapRowContent,
            MinTextureRowContent,
            MaterialCoverageRowContent,
            PreserveCoverageRowContent,
            TextureClampRowContent,
            PolygonCoverageRowContent,
            PolygonClampRowContent,
            AcceptDesktopRowContent,
            AcceptMobileRowContent,
            ActiveSamplingProofRowContent,
            CutoutMipCapRowContent,
            CutoutMinTextureRowContent,
            CutoutMaterialCoverageRowContent,
            CutoutPreserveCoverageRowContent,
        };

        /// <summary>
        /// The Atlas Settings foldout. It holds the two numeric atlas
        /// settings under the Advanced Settings reveal. A stored value
        /// outside its range draws the out-of-band warning, because
        /// the build refuses it. The control writes only when the
        /// user changes it.
        /// </summary>
        private void DrawAtlasSettings()
        {
            using (new EditorGUI.IndentLevelScope(2))
            {
                _atlasSettingsOpen = EditorGUILayout.Foldout(
                    _atlasSettingsOpen, "Atlas Settings",
                    EditorStyles.foldoutHeader);
                OnFoldoutHeaderDrawnForTest?.Invoke("Atlas Settings");
                if (!_atlasSettingsOpen)
                {
                    return;
                }

                using (new EditorGUI.IndentLevelScope())
                {
                    // The rows share the label width rule of the
                    // Alpha Separator Settings rows, so no label
                    // truncates while the row affords it.
                    var previousWidth = EditorGUIUtility.labelWidth;
                    var rowIndent = EditorGUI.IndentedRect(
                        new Rect(0f, 0f, 0f, 0f)).x;
                    EditorGUIUtility.labelWidth = AlphaSeparatorLabelWidth(
                        Mathf.Max(
                            EditorStyles.label.CalcSize(
                                MaximumPageSizeContent).x,
                            EditorStyles.label.CalcSize(
                                ProtectedMipLevelsContent).x),
                        rowIndent,
                        EditorGUIUtility.currentViewWidth - rowIndent);
                    var pageSize = serializedObject.FindProperty(
                        "_maximumAtlasPageSize");
                    WarnWhenOutOfBand(
                        MaximumPageSizeContent.text,
                        pageSize.intValue,
                        1,
                        AmuseAvatarOptimizer.MaximumAtlasPageSizeLimit);
                    EditorGUI.BeginChangeCheck();
                    var size = EditorGUILayout.DelayedIntField(
                        MaximumPageSizeContent, pageSize.intValue);
                    if (EditorGUI.EndChangeCheck())
                    {
                        pageSize.intValue = Mathf.Clamp(
                            size,
                            1,
                            AmuseAvatarOptimizer.MaximumAtlasPageSizeLimit);
                    }

                    var levels = serializedObject.FindProperty(
                        "_protectedMipLevelCount");
                    WarnWhenOutOfBand(
                        ProtectedMipLevelsContent.text,
                        levels.intValue,
                        1,
                        AmuseAvatarOptimizer.MaximumProtectedMipLevelCount);
                    EditorGUI.BeginChangeCheck();
                    var count = EditorGUILayout.IntSlider(
                        ProtectedMipLevelsContent,
                        Mathf.Clamp(
                            levels.intValue,
                            1,
                            AmuseAvatarOptimizer.MaximumProtectedMipLevelCount),
                        1,
                        AmuseAvatarOptimizer.MaximumProtectedMipLevelCount);
                    if (EditorGUI.EndChangeCheck())
                    {
                        levels.intValue = count;
                    }

                    EditorGUIUtility.labelWidth = previousWidth;
                }
            }

            serializedObject.ApplyModifiedProperties();
        }

        /// <summary>
        /// The Merge Settings foldout holds the stock transformation permissions.
        /// </summary>
        private void DrawMergeSettings()
        {
            using (new EditorGUI.IndentLevelScope(2))
            {
                _mergeSettingsOpen = EditorGUILayout.Foldout(
                    _mergeSettingsOpen, "Merge Settings",
                    EditorStyles.foldoutHeader);
                OnFoldoutHeaderDrawnForTest?.Invoke("Merge Settings");
                if (!_mergeSettingsOpen)
                {
                    return;
                }

                using (new EditorGUI.IndentLevelScope())
                {
                    var previousWidth = EditorGUIUtility.labelWidth;
                    var rowIndent = EditorGUI.IndentedRect(
                        new Rect(0f, 0f, 0f, 0f)).x;
                    EditorGUIUtility.labelWidth = AlphaSeparatorLabelWidth(
                        EditorStyles.label.CalcSize(AllowDrawOrderChangeContent).x,
                        rowIndent,
                        EditorGUIUtility.currentViewWidth - rowIndent);
                    EditorGUILayout.HelpBox("Native transformations are independent of Material Merging. " +
                        "Presets change quality, not these permissions or your limits.", MessageType.Info);
                    EditorGUILayout.PropertyField(serializedObject.FindProperty("_normalizeExact"),
                        new GUIContent("Normalize Exact", "Share inactive settings or replace a verified uniform shadow mask with its equivalent strength."));
                    EditorGUILayout.PropertyField(serializedObject.FindProperty("_packNativeChannels"),
                        new GUIContent("Pack Native Channels", "Share compatible Poiyomi shadow and second MatCap masks without resampling or losing mip streaming."));
                    EditorGUILayout.PropertyField(serializedObject.FindProperty("_generateParameterMaps"),
                        new GUIContent("Generate Parameter Maps", "Store lilToon shadow strengths in a native strip. This does not enable Map Shader Settings."));
                    EditorGUILayout.PropertyField(serializedObject.FindProperty("_allowNativeShaderWork"),
                        new GUIContent("Allow Added Shader Work", "Permit extra texture reads. This does not authorize a new texture or shader."));
                    var generate = serializedObject.FindProperty("_generateMergeShaders");
                    EditorGUILayout.PropertyField(generate, new GUIContent("Generate Merge Shaders",
                        "Generate a shader for different texture inputs or settings. Matching texture bindings do not need Atlasing. This can increase shader cost and build time."));
                    if (generate.boolValue && !serializedObject.FindProperty("_allowNativeShaderWork").boolValue)
                        MaterialWarning("Generate Merge Shaders needs Allow Added Shader Work.");
                    var map = serializedObject.FindProperty("_mapShaderSettings");
                    EditorGUILayout.PropertyField(map, new GUIContent("Map Shader Settings",
                        "Store different static settings in a small texture. AMUSE can use spare UV0 components on a mesh copy. Stored values may be rounded."));
                    var simpler = serializedObject.FindProperty("_allowSimplerFallback");
                    EditorGUILayout.PropertyField(simpler, new GUIContent("Allow Simpler Fallback",
                        "When the fallback shader cannot read the settings texture, let all parts share one set of fallback settings. This can change how the avatar looks with shaders blocked."));
                    if (simpler.boolValue && !map.boolValue)
                        MaterialWarning("Allow Simpler Fallback needs Map Shader Settings.");
                    if (map.boolValue && (!generate.boolValue || !serializedObject.FindProperty("_allowNativeShaderWork").boolValue))
                        MaterialWarning("Map Shader Settings needs Generate Merge Shaders and Allow Added Shader Work.");
                    if (map.boolValue && (serializedObject.FindProperty("_parameterMemoryMegabytes").intValue <= 0 ||
                        serializedObject.FindProperty("_extraMemoryMegabytes").intValue <= 0))
                        MaterialWarning("Map Shader Settings needs space in both Parameter Maps and Extra Memory.");
            var animated = serializedObject.FindProperty("_mergeAnimatedInputs");
            EditorGUILayout.PropertyField(animated, new GUIContent("Merge Animated Inputs",
                "Keep shared controls, independent settings and synchronized swaps. Independent controls need generated shader work."));
            if (animated.boolValue)
                MaterialWarning("Merge Animated Inputs can redirect material curves on the build copy. AMUSE keeps unsupported controls and swaps separate.");
            var join = serializedObject.FindProperty("_joinCompatibleRenderers");
            EditorGUILayout.PropertyField(join, new GUIContent("Join Compatible Renderers",
                "Combine compatible meshes only when this removes a draw. Needs Allow Draw Order Change and Extra Memory."));
            if (join.boolValue)
                MaterialWarning("Join Compatible Renderers changes the build copy. Parts that switch separately stay separate.");
            var outline = serializedObject.FindProperty("_mergePoiyomiOutlines");
            EditorGUILayout.PropertyField(outline, new GUIContent("Merge Poiyomi Outlines",
                "Keep the outline on the parts that use it. Mixed parts need Generate Merge Shaders and Allow Added Shader Work."));
            if (outline.boolValue)
            {
                MaterialWarning("Merging outline passes can change which edge shows where parts overlap.");
                if (!serializedObject.FindProperty("_allowDrawOrderChange").boolValue)
                    MaterialWarning("Merge Poiyomi Outlines needs Allow Draw Order Change.");
            }
            var images = serializedObject.FindProperty("_consolidateTextureInputs");
            EditorGUILayout.PropertyField(images, new GUIContent("Consolidate Texture Inputs",
                "Combine base, normal, emission and mask images. Conversion needs Bake Native Textures and the matching permissions. Limits apply to input samples, not screen pixels."));
            var simpleImages = serializedObject.FindProperty("_allowSimplerFallbackImages");
            EditorGUILayout.PropertyField(simpleImages, new GUIContent("Allow Simpler Fallback Images",
                "With shaders blocked, omit a routed normal or emission image. Keep the base image and alpha."));
            if (images.boolValue && !serializedObject.FindProperty("_atlasingEnabled").boolValue)
                MaterialWarning("Consolidate Texture Inputs needs Atlasing.");
            if (simpleImages.boolValue && (!images.boolValue || !generate.boolValue || !serializedObject.FindProperty("_allowNativeShaderWork").boolValue))
                MaterialWarning("Allow Simpler Fallback Images needs Consolidate Texture Inputs, Generate Merge Shaders and Allow Added Shader Work.");
                    if (serializedObject.FindProperty("_generateParameterMaps").boolValue)
                    {
                        if (!serializedObject.FindProperty("_allowNativeShaderWork").boolValue)
                            MaterialWarning("Parameter maps need Allow Added Shader Work for the extra sample.");
                        if (serializedObject.FindProperty("_parameterMemoryMegabytes").intValue == 0 ||
                            serializedObject.FindProperty("_extraMemoryMegabytes").intValue == 0)
                            MaterialWarning("Parameter maps need space in both Parameter Maps and Extra Memory.");
                    }
                    EditorGUILayout.PropertyField(serializedObject.FindProperty("_foldStaticLayers"),
                        new GUIContent("Fold Static Layers", "Combine non-overlapping point-sampled lilToon second and third layers at every mip. Keeps the base texture and lighting intact."));
                    EditorGUILayout.PropertyField(serializedObject.FindProperty("_simplifyStaticEffects"),
                        new GUIContent("Simplify Static Effects", "Disable transparent second layers or zero backlight on reviewed lilToon materials."));
                    using (new EditorGUI.IndentLevelScope())
                    using (new EditorGUI.DisabledScope(!serializedObject.FindProperty("_simplifyStaticEffects").boolValue))
                        EditorGUILayout.PropertyField(serializedObject.FindProperty("_allowApproximateRemoval"),
                            new GUIContent("Allow Approximate Removal", "Also remove weak backlight within Backlight RGB limits. Safe remains exact."));
                    EditorGUILayout.PropertyField(serializedObject.FindProperty("_bakeNativeTextures"),
                        BakeNativeContent);
                    using (new EditorGUI.IndentLevelScope())
                    using (new EditorGUI.DisabledScope(!serializedObject.FindProperty("_bakeNativeTextures").boolValue))
                    {
                        EditorGUILayout.PropertyField(serializedObject.FindProperty("_allowResampling"),
                            new GUIContent("Allow Resampling", "Filter linear texels to rebuild mip levels. This does not allow a smaller texture."));
                        EditorGUILayout.PropertyField(serializedObject.FindProperty("_allowDownscaling"),
                            new GUIContent("Allow Downscaling", "Try half resolution. Without resampling, AMUSE can only reuse existing mip levels."));
                        EditorGUILayout.PropertyField(serializedObject.FindProperty("_allowRecompression"),
                            new GUIContent("Allow Recompression", "Try desktop block compression and check the decoded result at every mip."));
                        EditorGUILayout.PropertyField(serializedObject.FindProperty("_allowStreamingLoss"),
                            new GUIContent("Allow Streaming Loss", "Allow a non-streaming bake of a fully available streaming input. This can increase memory use."));
                        if (serializedObject.FindProperty("_bakeNativeTextures").boolValue &&
                            serializedObject.FindProperty("_allowStreamingLoss").boolValue)
                            MaterialWarning("Review streaming loss: a baked texture may remain fully resident.");
                    }
                    var approximate = serializedObject.FindProperty("_approximateLighting");
                    EditorGUILayout.PropertyField(approximate, new GUIContent("Approximate Lighting",
                        "Allow changes to the monochrome lighting mix only. This is not a pixel error limit."));
                    var quality = serializedObject.FindProperty("_normalizationQuality");
                    WarnWhenOutOfBand("Quality", quality.intValue, 0, 2);
                    EditorGUI.BeginChangeCheck();
                    var selected = EditorGUILayout.Popup("Quality", quality.intValue, NativeQualityNames);
                    if (EditorGUI.EndChangeCheck()) quality.intValue = selected;
                    if (approximate.boolValue)
                    {
                        var steps = serializedObject.FindProperty("_lightingToleranceSteps");
                        WarnWhenOutOfBand("Lighting Limit", steps.intValue, 0, 255);
                        EditorGUILayout.PropertyField(steps, new GUIContent("Lighting Limit (1/255)",
                            "Safe allows no change. Normal uses half the limit. Aggressive uses the full limit."));
                    }
                    EditorGUILayout.LabelField("Native approximation limits", EditorStyles.boldLabel);
                    EditorGUILayout.HelpBox("Nonzero values opt in per input. Safe allows no change. Normal uses half, " +
                        "Aggressive the full limit. These are input differences, not final pixel limits.", MessageType.Info);
                    Limit("_maskToleranceSteps", "Shadow strength", "Limit changes in shadow strength and reviewed masks under Consolidate Texture Inputs.");
                    Limit("_roughnessToleranceSteps", "Roughness", "Squared perceptual roughness.");
                    Limit("_displayToleranceSteps", "Backlight RGB", "Perceptual OKLab distance.");
                    Limit("_baseFallbackRgbSteps", "Base and Fallback RGB",
                        "A nonzero value allows tint baking within this color limit. It can change fallback colors. This is not a final screen pixel limit.");
                    var tint = serializedObject.FindProperty("_baseFallbackRgbSteps").intValue > 0;
                    if (tint && !serializedObject.FindProperty("_bakeNativeTextures").boolValue)
                        MaterialWarning("Base and Fallback RGB needs Bake Native Textures.");
                    if ((generate.boolValue || map.boolValue || tint) && (quality.intValue < 1 || quality.intValue > 2 ||
                        !serializedObject.FindProperty("_materialMergingEnabled").boolValue ||
                        !serializedObject.FindProperty("_allowDrawOrderChange").boolValue))
                        MaterialWarning("Tint baking and generated shaders need Normal or Aggressive quality, Material Merging and Allow Draw Order Change.");
                    if ((tint || generate.boolValue && !map.boolValue) && !serializedObject.FindProperty("_atlasingEnabled").boolValue)
                        MaterialWarning("Tint baking and different texture bindings need Atlasing.");
                    Limit("_hdrIntensitySteps", "HDR intensity", "Relative change in the sum of linear RGB.");
                    Limit("_hdrChromaSteps", "HDR chromaticity", "Total variation of normalized linear RGB.");
                    Limit("_normalToleranceDegrees", "Normal angle", "Decoded tangent-space angle.", 180);

                    void Limit(string field, string label, string tip, int maximum = 255)
                    {
                        var value = serializedObject.FindProperty(field);
                        EditorGUILayout.PropertyField(value, new GUIContent(label +
                            (maximum == 255 ? " (1/255)" : " (degrees)"), tip));
                        if (value.intValue < 0 || value.intValue > maximum)
                            MaterialWarning(label + " must be between 0 and " + maximum +
                                ". No change is allowed for this input.");
                    }
                    EditorGUILayout.PropertyField(
                        serializedObject.FindProperty("_allowDrawOrderChange"),
                        AllowDrawOrderChangeContent);
                    EditorGUIUtility.labelWidth = previousWidth;
                }
            }

            serializedObject.ApplyModifiedProperties();
        }

        private static void WarnWhenOutOfBand(
            string controlName, int stored, int lowestLegal, int highestLegal)
        {
            if (!StoredValueIsOutOfBand(stored, lowestLegal, highestLegal))
            {
                return;
            }

            var warning = OutOfBandWarning(
                controlName,
                stored,
                Mathf.Clamp(stored, lowestLegal, highestLegal));
            EditorGUILayout.HelpBox(warning, MessageType.Warning);
            OnHelpBoxDrawnForTest?.Invoke(warning, MessageType.Warning);
        }

        /// <summary>
        /// The Alpha Separator Settings foldout. It holds the user's
        /// policy for the alpha separation feature: which texture
        /// levels the opacity proof consults, and how big a split must
        /// be before AMUSE pays a draw call for it. It stays hidden
        /// until the Advanced Settings reveal in Settings is on,
        /// because most users never change this policy. The body
        /// draws the two submenus first. The acceptance group
        /// follows.
        /// </summary>
        private void DrawAlphaSeparatorSettings()
        {
            using (new EditorGUI.IndentLevelScope())
            {
                using (new EditorGUI.IndentLevelScope())
                {
                    _alphaSeparatorOpen = EditorGUILayout.Foldout(
                        _alphaSeparatorOpen, "Alpha Separator Settings",
                        EditorStyles.foldoutHeader);
                    OnFoldoutHeaderDrawnForTest?.Invoke("Alpha Separator Settings");
                    if (!_alphaSeparatorOpen)
                    {
                        return;
                    }

                    var widest = RowContents.Max(
                        content => EditorStyles.label.CalcSize(content).x);
                    using (new EditorGUI.IndentLevelScope())
                    {
                        var previousWidth = EditorGUIUtility.labelWidth;
                        EditorGUI.indentLevel++;
                        var deepestRowIndent = EditorGUI.IndentedRect(new Rect(0f, 0f, 0f, 0f)).x;
                        var deepestRowWidth = EditorGUIUtility.currentViewWidth - deepestRowIndent;
                        EditorGUI.indentLevel--;
                        EditorGUIUtility.labelWidth = AlphaSeparatorLabelWidth(
                            widest, deepestRowIndent, deepestRowWidth);
                        DrawTransparentSubmenu();
                        DrawCutoutSubmenu();
                        DrawAcceptanceControls();
                        EditorGUIUtility.labelWidth = previousWidth;
                    }
                }
            }
            serializedObject.ApplyModifiedProperties();
        }

        /// <summary>
        /// The label width for one Alpha Separator Settings row. The widest
        /// label text plus the deepest row indent sets the text term, so the
        /// longest label never truncates while the row affords it. The row
        /// width minus the popup minimum caps that term, so the slider box
        /// and the dropdown keep their minimum on a narrow inspector, and a
        /// 1 pixel floor keeps the cap honored, because a non-positive label
        /// width resets Unity's override. (Row sizing design, 2026-10-18,
        /// decisions 1 and 5.)
        /// </summary>
        internal static float AlphaSeparatorLabelWidth(
            float widestLabelWidth, float deepestRowIndent, float deepestRowWidth)
        {
            var controlBudget = Mathf.Max(
                deepestRowWidth - AlphaPopupMinimum - 2f, 1f);
            // ponytail: the budget reads the row width from the view width and
            // leaves the few pixels of view inset unmodeled, so the popup floor
            // lands a few pixels under 72 at docked widths. Measure the level-4
            // row rect if that gap ever matters.
            return Mathf.Min(
                Mathf.Ceil(widestLabelWidth) + 2f + deepestRowIndent,
                controlBudget);
        }

        // ponytail: AlphaPopupMinimum is sized for "All Sizes" plus the arrow
        // at the default font. Measure the option strings at draw time when a
        // larger editor font clips it.
        internal const float AlphaPopupMinimum = 72f;

        /// <summary>
        /// The Transparent submenu. It holds the seven policy rows
        /// that moved under it. The rows draw through the existing
        /// methods with their existing arguments. The rows draw one
        /// indent level deeper than the submenu header. A closed
        /// submenu draws nothing.
        /// </summary>
        private void DrawTransparentSubmenu()
        {
            _transparentSettingsOpen = EditorGUILayout.Foldout(
                _transparentSettingsOpen, "Transparent",
                EditorStyles.foldoutHeader);
            OnFoldoutHeaderDrawnForTest?.Invoke("Transparent");
            if (!_transparentSettingsOpen)
            {
                return;
            }

            using (new EditorGUI.IndentLevelScope())
            {
                DrawMipCapPopup(
                    "_preserveTransparencyMaxMipLevel", MipCapRowContent);
                DrawMinTextureSizePopup(
                    "_preserveTransparencyMinTextureSize",
                    MinTextureRowContent);
                DrawCoverageSlider();
                PercentSlider("_minimumOpaqueCoverageToPreservePercent",
                    PreserveCoverageRowContent);
                DrawAlphaPolicyControls();
            }
        }

        /// <summary>
        /// The Cutout submenu. It holds the four cutout rows. The
        /// popups share the transparent draw helpers with the cutout
        /// property paths and contents. The coverage rows call
        /// PercentSlider directly. The rows draw one indent level
        /// deeper than the submenu header.
        /// </summary>
        private void DrawCutoutSubmenu()
        {
            _cutoutSettingsOpen = EditorGUILayout.Foldout(
                _cutoutSettingsOpen, "Cutout",
                EditorStyles.foldoutHeader);
            OnFoldoutHeaderDrawnForTest?.Invoke("Cutout");
            if (!_cutoutSettingsOpen)
            {
                return;
            }

            using (new EditorGUI.IndentLevelScope())
            {
                DrawMipCapPopup(
                    "_cutoutPreserveTransparencyMaxMipLevel",
                    CutoutMipCapRowContent);
                DrawMinTextureSizePopup(
                    "_cutoutPreserveTransparencyMinTextureSize",
                    CutoutMinTextureRowContent);
                PercentSlider("_cutoutMinimumOpaqueCoveragePercent",
                    CutoutMaterialCoverageRowContent);
                PercentSlider("_cutoutMinimumOpaqueCoverageToPreservePercent",
                    CutoutPreserveCoverageRowContent);
            }
        }

        /// <summary>
        /// The two persistent acceptance toggles and the proof mode
        /// the active build target reads. The toggles store through
        /// the serialized object, so Undo and Reset treat them like
        /// every other control. The proof row calls TrySelect on each
        /// repaint and persists nothing, so a target switch only
        /// changes which setting the build reads and never writes a
        /// value.
        /// </summary>
        private void DrawAcceptanceControls()
        {
            var desktop = serializedObject.FindProperty(
                "_acceptDesktopAnisotropyDifferences");
            var mobile = serializedObject.FindProperty(
                "_acceptMobileAnisotropyDifferences");
            EditorGUILayout.PropertyField(desktop, AcceptDesktopRowContent);
            EditorGUILayout.PropertyField(mobile, AcceptMobileRowContent);

            var target = EditorUserBuildSettings.activeBuildTarget;
            var selected = PlatformAlphaSamplingPolicy.TrySelect(
                target,
                desktop.boolValue,
                mobile.boolValue,
                out var policy);
            string proof;
            if (!selected)
            {
                proof = "Unsupported build target";
            }
            else
            {
                // A successful selection leaves exactly two groups:
                // the Windows target is Desktop, Android and iOS are
                // Mobile.
                var group = target == BuildTarget.StandaloneWindows64
                    ? "Desktop"
                    : "Mobile";
                proof = group + ": " + (policy ==
                    AlphaSamplingPolicy.AcceptedNonAnisotropic
                    ? "Accepted non-anisotropic proof"
                    : "Conservative anisotropic proof");
            }
            EditorGUILayout.LabelField(
                ActiveSamplingProofRowContent,
                new GUIContent(proof));

            if (!selected)
            {
                EditorGUILayout.HelpBox(
                    "AMUSE does not support sampling-policy " +
                    "selection for this build target.",
                    MessageType.Warning);
                return;
            }
            if (policy == AlphaSamplingPolicy.AcceptedNonAnisotropic)
            {
                EditorGUILayout.HelpBox(
                    "AMUSE proves opacity without anisotropic " +
                    "footprints. VRChat can use anisotropic " +
                    "filtering. Converted parts can lose " +
                    "transparency near texture edges or at oblique " +
                    "views. This does not change texture filtering.",
                    MessageType.Warning);
            }
            if (target == BuildTarget.Android || target == BuildTarget.iOS)
            {
                EditorGUILayout.HelpBox(
                    "This target selects the mobile acceptance " +
                    "setting. AMUSE texture capture does not " +
                    "support this target. This setting does not " +
                    "enable mobile conversion.",
                    MessageType.Warning);
            }
        }

        private void DrawMipCapPopup(string propertyPath, GUIContent content)
        {
            var property = serializedObject.FindProperty(propertyPath);

            // Index 0 is "All Mips" (stored -1); index i maps to level i-1.
            var options = new[]
            {
                "All Mips", "Mip 0", "Mip 1", "Mip 2", "Mip 3", "Mip 4",
                "Mip 5", "Mip 6", "Mip 7", "Mip 8", "Mip 9", "Mip 10",
            };
            var stored = property.intValue;
            if (StoredValueIsOutOfBand(stored, LowestMipCap, HighestMipCap))
            {
                EditorGUILayout.HelpBox(
                    OutOfBandWarning(content.text, stored,
                        Mathf.Clamp(stored, LowestMipCap, HighestMipCap)),
                    MessageType.Warning);
            }
            var index = stored < 0
                ? 0
                : Mathf.Min(stored + 1, options.Length - 1);
            EditorGUI.BeginChangeCheck();
            var selected = EditorGUILayout.Popup(
                content,
                index,
                options);
            if (EditorGUI.EndChangeCheck())
            {
                property.intValue = selected == 0 ? -1 : selected - 1;
            }
        }

        private void DrawMinTextureSizePopup(
            string propertyPath, GUIContent content)
        {
            var sizeProperty = serializedObject.FindProperty(propertyPath);

            // Index 0 is "All Sizes" (stored -1); index i maps to 2^i.
            var sizeOptions = new string[14];
            sizeOptions[0] = "All Sizes";
            for (var option = 1; option < sizeOptions.Length; option++)
            {
                sizeOptions[option] = Mathf.RoundToInt(
                    Mathf.Pow(2, option)).ToString();
            }

            var storedSize = sizeProperty.intValue;
            if (TextureSizeIsOutOfBand(storedSize))
            {
                EditorGUILayout.HelpBox(
                    OutOfBandWarning(content.text,
                        storedSize,
                        NearestLegalTextureSize(storedSize)),
                    MessageType.Warning);
            }
            var sizeIndex = 0;
            if (storedSize > 0)
            {
                sizeIndex = 1;
                while (sizeIndex < sizeOptions.Length - 1 &&
                       Mathf.RoundToInt(Mathf.Pow(2, sizeIndex)) <
                       storedSize)
                {
                    sizeIndex++;
                }
            }

            EditorGUI.BeginChangeCheck();
            var selectedSize = EditorGUILayout.Popup(
                content,
                sizeIndex,
                sizeOptions);
            if (EditorGUI.EndChangeCheck())
            {
                sizeProperty.intValue = selectedSize == 0
                    ? -1
                    : Mathf.RoundToInt(Mathf.Pow(2, selectedSize));
            }
        }

        private int PercentSlider(string propertyPath, GUIContent content)
        {
            var property = serializedObject.FindProperty(propertyPath);
            var stored = property.intValue;
            if (StoredValueIsOutOfBand(stored, LowestPercent, HighestPercent))
            {
                EditorGUILayout.HelpBox(
                    OutOfBandWarning(content.text, stored,
                        Mathf.Clamp(stored, LowestPercent, HighestPercent)),
                    MessageType.Warning);
            }
            var drawn = Mathf.Clamp(stored, LowestPercent, HighestPercent);
            EditorGUI.BeginChangeCheck();
            var selected = EditorGUILayout.IntSlider(
                content,
                drawn,
                LowestPercent, HighestPercent);
            if (EditorGUI.EndChangeCheck())
            {
                property.intValue = selected;
                return selected;
            }
            return drawn;
        }

        private void DrawCoverageSlider()
        {
            PercentSlider("_minimumOpaqueCoveragePercent",
                MaterialCoverageRowContent);
        }

        private void DrawAlphaPolicyControls()
        {
            // The clamp normalization is deliberate policy, not an
            // out-of-band rewrite. It runs only when the user moved a
            // slider on this repaint.
            EditorGUI.BeginChangeCheck();
            var minimumOpaqueAlpha = PercentSlider(
                "_minimumOpaqueAlphaPercent", TextureClampRowContent);
            PercentSlider("_polygonMinimumOpaqueCoveragePercent",
                PolygonCoverageRowContent);
            var polygonClamp = PercentSlider(
                "_polygonAlphaUpperClampPercent", PolygonClampRowContent);
            if (EditorGUI.EndChangeCheck())
            {
                var clampProperty = serializedObject.FindProperty(
                    "_polygonAlphaUpperClampPercent");
                clampProperty.intValue = NormalizePolygonClamp(
                    minimumOpaqueAlpha, polygonClamp);
            }
        }

        /// <summary>
        /// Normalizes the drawn per-polygon clamp. A drawn clamp of 100
        /// is the inert sentinel: the build maps it to the inert noise
        /// bound, so the inspector must keep the stored 100 instead of
        /// pushing it to opaque minus one. A stored opaque clamp at or
        /// below zero reads as the inert 100, mirroring the build's
        /// mapper, so the drawn clamp keeps its value. Otherwise the
        /// inspector clamp keeps the tolerated band strictly below the
        /// opaque percent.
        /// </summary>
        internal static int NormalizePolygonClamp(
            int opaquePercent, int drawnClamp)
        {
            if (drawnClamp >= 100)
            {
                return 100;
            }

            var opaque = opaquePercent <= 0 ? 100 : opaquePercent;
            return AlphaPolicyBounds.ClampNoise(opaque, drawnClamp);
        }

        private const int LowestMipCap = -1;
        private const int HighestMipCap = 10;
        private const int SmallestTextureSize = 2;
        private const int LargestTextureSize = 8192;
        private const int LowestPercent = 0;
        private const int HighestPercent = 100;

        /// <summary>
        /// True when a stored value sits outside the legal band of
        /// its control. The inspector never pulls a stored value back
        /// into the band by itself. It draws a warning instead and
        /// writes only when the user changes the control. The tests
        /// assert this predicate directly.
        /// </summary>
        internal static bool StoredValueIsOutOfBand(
            int stored, int lowestLegal, int highestLegal)
        {
            return stored < lowestLegal || stored > highestLegal;
        }

        /// <summary>
        /// True when a stored texture size is neither All Sizes (-1)
        /// nor a power of two between 2 and 8192. A texture size band
        /// is not one range, so this rule has its own method. The
        /// tests assert it directly.
        /// </summary>
        internal static bool TextureSizeIsOutOfBand(int stored)
        {
            if (stored == -1)
            {
                return false;
            }
            if (StoredValueIsOutOfBand(
                    stored, SmallestTextureSize, LargestTextureSize))
            {
                return true;
            }
            return (stored & (stored - 1)) != 0;
        }

        /// <summary>
        /// The nearest legal texture size for a stored value. Sizes
        /// round up to the next power of two, up to the 8192 cap. A
        /// stored value of zero or less reads as All Sizes.
        /// </summary>
        internal static int NearestLegalTextureSize(int stored)
        {
            if (stored <= 0)
            {
                return -1;
            }
            if (stored >= LargestTextureSize)
            {
                return LargestTextureSize;
            }
            var size = SmallestTextureSize;
            while (size < stored)
            {
                size *= 2;
            }
            return size;
        }

        /// <summary>
        /// One warning builder for every out-of-band control. The
        /// text names the stored value, states the nearest legal
        /// value, and states that AMUSE writes only when the user
        /// changes the control.
        /// </summary>
        internal static string OutOfBandWarning(
            string controlName, int stored, int nearestLegal)
        {
            return controlName + " holds " + stored + ". That " +
                "value is outside the legal choices. The nearest " +
                "legal value is " + nearestLegal + ". AMUSE writes " +
                "a new value only when you change this control.";
        }

        /// <summary>
        /// The Settings foldout. It holds the master switch, the reveal
        /// toggle for the advanced options, the two tolerance consents,
        /// and the reveal toggle for the alpha policy menu. Every
        /// switch a user must find lives here, so one menu answers
        /// "what does AMUSE do on this avatar". The two tolerance
        /// consents and the alpha policy menu stay hidden until
        /// Advanced Settings is on, because most users never change
        /// them. The reveal toggle stores on the component, so Reset
        /// and Undo treat it like every other control.
        /// </summary>
        private bool DrawSettings()
        {
            _settingsOpen = EditorGUILayout.Foldout(
                _settingsOpen, "Settings", EditorStyles.foldoutHeader);
            OnFoldoutHeaderDrawnForTest?.Invoke("Settings");
            if (!_settingsOpen)
            {
                return false;
            }

            var reveal = serializedObject.FindProperty(
                "_advancedSettingsRevealed");
            using (new EditorGUI.IndentLevelScope())
            {
                EditorGUILayout.PropertyField(
                    serializedObject.FindProperty("_amuseDisabled"),
                    new GUIContent("Disable AMUSE",
                        "Treats this component as absent: nothing runs on " +
                        "build, in Play mode, or anywhere else, and nothing " +
                        "is reported."));

                EditorGUILayout.PropertyField(
                    reveal,
                    new GUIContent("Advanced Settings",
                        "Shows the two tolerance consents and the Alpha " +
                        "Separator Settings menu below. Most users never " +
                        "need them."));

                if (reveal.boolValue)
                {
                    using (new EditorGUI.IndentLevelScope())
                    {
                        EditorGUILayout.PropertyField(
                            serializedObject.FindProperty(
                                "_ignoreOutOfRangeMaterialSlots"),
                            new GUIContent(
                                "Allow Out-of-Range Material Slots",
                                "Some animation files animate material slots that do not " +
                                "exist on this mesh. When this setting is on, AMUSE ignores " +
                                "these extra slot animations and optimizes the valid slots. " +
                                "Turn this setting off to refuse meshes with extra slot " +
                                "animations."));
                        OnOutOfRangeToggleDrawnForTest?.Invoke(
                            serializedObject.FindProperty(
                                "_ignoreOutOfRangeMaterialSlots")
                                .boolValue);

                        EditorGUILayout.PropertyField(
                            serializedObject.FindProperty("_allowDepthTestChange"),
                            new GUIContent(
                                "Allow Depth Test Change on Moved Triangles",
                                "Some materials set a special depth rule: draw a " +
                                "pixel only when it is strictly closer than " +
                                "everything already drawn. When AMUSE moves solid " +
                                "triangles of such a material onto an opaque copy, " +
                                "those triangles use the normal depth rule, which " +
                                "also draws pixels at the same distance. On rare " +
                                "layered parts, surfaces at exactly the same " +
                                "distance can swap their draw order or flicker." +
                                "\n\n" +
                                "By default, AMUSE accepts this stated change and " +
                                "moves the triangles. Turn this setting off to keep " +
                                "materials with a special depth rule on their " +
                                "original material."));
                    }
                }
            }

            serializedObject.ApplyModifiedProperties();
            return reveal.boolValue;
        }

        /// <summary>
        /// Centered product title with the package version to its right, in
        /// the style of the optimizers users already know, plus a one-click
        /// link to the issue tracker. The title is centered across the whole
        /// row, so its position never depends on the version width. The
        /// version is read from the installed package metadata, so a release
        /// never needs an inspector edit.
        /// </summary>
        private static void DrawHeader()
        {
            var row = EditorGUILayout.GetControlRect(GUILayout.Height(26));
            var centered = new GUIStyle(EditorStyles.boldLabel)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 18,
            };
            GUI.Label(row, "AMUSE", centered);

            var version = UnityEditor.PackageManager.PackageInfo.FindForAssembly(
                typeof(AmuseAvatarOptimizer).Assembly)?.version;
            if (!string.IsNullOrEmpty(version))
            {
                var right = new GUIStyle(EditorStyles.miniLabel)
                {
                    alignment = TextAnchor.MiddleRight,
                };
                GUI.Label(row, "v" + version, right);
            }

            var subtextStyle = new GUIStyle(EditorStyles.centeredGreyMiniLabel)
            {
                wordWrap = true,
            };
            // A proper product name, so the plain-English sentence
            // rules do not rewrite it.
            EditorGUILayout.LabelField(
                "Alrauna's Material Understanding and Simplification Engine",
                subtextStyle);

            if (GUILayout.Button("Report a bug"))
            {
                Application.OpenURL("https://github.com/Alrauna/AMUSE/issues");
            }

            EditorGUILayout.Space(4);
        }
    }
}