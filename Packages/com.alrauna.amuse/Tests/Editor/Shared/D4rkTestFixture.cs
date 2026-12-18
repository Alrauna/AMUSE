using System;
using System.Collections.Generic;
using Alrauna.Amuse.Editor.Host;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Shared
{
    /// <summary>
    /// The installed d4rkAvatarOptimizer component and the global d4rk
    /// EditorPrefs the AMUSE capture reads, for tests that drive the
    /// capture through a pass. A test saves and clears the EditorPrefs
    /// before it runs and restores them after, so a machine setting
    /// never decides the result.
    /// </summary>
    internal static class D4rkTestFixture
    {
        private const string ComponentTypeName =
            "d4rkAvatarOptimizer, d4rkpl4y3r.d4rkavataroptimizer.Editor";

        private static readonly string[] BoolKeys =
        {
            D4rkSettingsCapture.DoOptimizeWithDefaultSettingsWhenNoComponentKey,
            D4rkSettingsCapture.DoOptimizeInPlayModeKey,
        };

        /// <summary>
        /// Adds the d4rk component with the settings of the Standard
        /// presence, then applies <paramref name="configure"/>. The test
        /// is ignored when d4rk is not installed.
        /// </summary>
        internal static Component AddStandard(
            GameObject target, Action<SerializedObject> configure = null)
        {
            var type = Type.GetType(ComponentTypeName);
            if (type == null)
            {
                Assert.Ignore("Vendor package absent: d4rkpl4y3r.d4rkavataroptimizer.");
            }

            var component = target.AddComponent(type);
            var settings = new SerializedObject(component);
            settings.FindProperty("settings.ApplyOnUpload").boolValue = true;
            settings.FindProperty("settings.WritePropertiesAsStaticValues").boolValue = false;
            settings.FindProperty("settings.MergeSkinnedMeshes").boolValue = true;
            settings.FindProperty("settings.MergeSkinnedMeshesWithShaderToggle").intValue = 0;
            settings.FindProperty("settings.MergeSkinnedMeshesWithNaNimation").intValue = 0;
            settings.FindProperty("settings.MergeStaticMeshesAsSkinned").boolValue = false;
            settings.FindProperty("settings.MergeDifferentPropertyMaterials").boolValue = false;
            configure?.Invoke(settings);
            settings.ApplyModifiedPropertiesWithoutUndo();
            return component;
        }

        /// <summary>
        /// Saves the d4rk EditorPrefs the capture reads, then deletes
        /// them, so each reads its d4rk default.
        /// </summary>
        internal static Dictionary<string, bool?> SaveAndClearPrefs()
        {
            var saved = new Dictionary<string, bool?>();
            foreach (var key in BoolKeys)
            {
                saved[key] = EditorPrefs.HasKey(key) ? EditorPrefs.GetBool(key) : (bool?)null;
                EditorPrefs.DeleteKey(key);
            }

            return saved;
        }

        /// <summary>Restores what <see cref="SaveAndClearPrefs"/> saved.</summary>
        internal static void RestorePrefs(Dictionary<string, bool?> saved)
        {
            if (saved == null)
            {
                return;
            }

            foreach (var pair in saved)
            {
                if (pair.Value.HasValue)
                {
                    EditorPrefs.SetBool(pair.Key, pair.Value.Value);
                }
                else
                {
                    EditorPrefs.DeleteKey(pair.Key);
                }
            }
        }
    }
}
