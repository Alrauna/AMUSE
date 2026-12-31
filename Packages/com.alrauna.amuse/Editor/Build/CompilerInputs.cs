using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Runtime;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Alrauna.Amuse.Editor.Build
{
    internal static class CompilerInputs
    {
        internal static string Versions => Application.unityVersion + " / " + string.Join(", ",
            UnityEditor.PackageManager.PackageInfo.GetAllRegisteredPackages()
                .Where(p => p.name == "nadena.dev.ndmf" || p.name == "com.anatawa12.avatar-optimizer" ||
                    p.name == "com.vrchat.avatars" || p.name == "nadena.dev.modular-avatar" ||
                    p.name == "com.vrcfury.vrcfury" || p.name == "d4rkpl4y3r.d4rkavataroptimizer" || p.name == "jp.lilxyzw.liltoon")
                .OrderBy(p => p.name, StringComparer.Ordinal).Select(p => p.name + " " + p.version));

        // Compare serialized settings by value. Internal references use preorder
        // and component ordinal, never names or per-copy instance IDs.
        internal static string Signature(GameObject root)
        {
            var hash = new Hash128();
            hash.Append(Versions);
            hash.Append((int)EditorUserBuildSettings.activeBuildTarget);
            hash.Append(EditorPrefs.GetBool(D4rkSettingsCapture.DoOptimizeWithDefaultSettingsWhenNoComponentKey) ? 1 : 0);
            var ordinals = new Dictionary<Object, int>();
            var components = root.GetComponentsInChildren<Component>(true);
            var assets = new HashSet<Object>();
            foreach (var component in components)
            {
                if (!component) throw new InvalidOperationException("Missing component. Cannot compare inputs.");
                if (component is Transform) ordinals.Add(component.gameObject, ordinals.Count);
                ordinals.Add(component, ordinals.Count);
            }
            foreach (var component in components)
            {
                if (component is Transform t)
                {
                    hash.Append(t == root.transform ? -1 : ordinals[t.parent]);
                    if (t != root.transform) hash.Append(t.name);
                    hash.Append(t.gameObject.activeSelf ? 1 : 0);
                    hash.Append(t.gameObject.layer);
                    hash.Append(t.gameObject.tag);
                }
                hash.Append(component.GetType().AssemblyQualifiedName);
                using var so = new SerializedObject(component);
                using var p = so.GetIterator();
                var visited = new HashSet<long>();
                bool descend = true;
                while (p.Next(descend))
                {
                    descend = false;
                    var propertyPath = p.propertyPath;
                    // Unity can reset the Inspector scale link on a clone without changing local scale.
                    if (component is Transform && propertyPath == "m_ConstrainProportionsScale") continue;
                    if (propertyPath is "m_CorrespondingSourceObject" or "m_PrefabInstance" or "m_PrefabAsset" or
                        "m_RootOrder" or "m_Father" or "m_Children" or "m_Script" or "m_LocalEulerAnglesHint") continue;
                    hash.Append(propertyPath);
                    switch (p.propertyType)
                    {
                        case SerializedPropertyType.Generic: descend = true; break;
                        case SerializedPropertyType.ManagedReference:
                            hash.Append(p.managedReferenceFullTypename);
                            descend = visited.Add(p.managedReferenceId);
                            break;
                        case SerializedPropertyType.ObjectReference:
                            var value = p.objectReferenceValue;
                            if (!value) hash.Append(p.objectReferenceInstanceIDValue);
                            else if (ordinals.TryGetValue(value, out int ordinal)) hash.Append("local:" + ordinal);
                            else
                            {
                                if (value is Component || value is GameObject)
                                    throw new InvalidOperationException("An external scene reference prevents an isolated comparison.");
                                hash.Append(GlobalObjectId.GetGlobalObjectIdSlow(value).ToString());
                                if (!EditorUtility.IsPersistent(value))
                                    throw new InvalidOperationException("Save referenced assets before comparing. Temporary assets cannot be isolated.");
                                assets.Add(value);
                            }
                            break;
                        default: hash.Append(p.contentHash.ToString()); break;
                    }
                }
            }
            var files = new HashSet<string>();
            foreach (var asset in EditorUtility.CollectDependencies(assets.ToArray()).OrderBy(a => a.GetInstanceID()))
            {
                if (!asset) continue;
                var path = AssetDatabase.GetAssetPath(asset);
                if (!string.IsNullOrEmpty(path) && files.Add(path)) hash.Append(AssetDatabase.GetAssetDependencyHash(path).ToString());
                if (asset is Mesh mesh && mesh.isReadable) hash.Append(GeneratedPageBindings.MeshContent(mesh).ToString());
                if (asset is Texture texture) hash.Append(texture.imageContentsHash.ToString());
                // Unity fills internal clip caches on first evaluation. Fingerprint
                // authored curves and events, not the serialized runtime cache.
                if (asset is AnimationClip clip)
                {
                    hash.Append(EditorJsonUtility.ToJson(AnimationUtility.GetAnimationClipSettings(clip)));
                    foreach (var e in AnimationUtility.GetAnimationEvents(clip)) hash.Append(EditorJsonUtility.ToJson(e));
                    foreach (var b in AnimationUtility.GetCurveBindings(clip).Concat(AnimationUtility.GetObjectReferenceCurveBindings(clip)))
                    {
                        hash.Append(b.path);
                        hash.Append(b.propertyName);
                        hash.Append(b.type.FullName);
                        if (b.isPPtrCurve)
                        {
                            foreach (var k in AnimationUtility.GetObjectReferenceCurve(clip, b))
                            {
                                hash.Append(k.time);
                                hash.Append(k.value ? GlobalObjectId.GetGlobalObjectIdSlow(k.value).ToString() : "null");
                            }
                        }
                        else
                        {
                            var curve = AnimationUtility.GetEditorCurve(clip, b);
                            hash.Append((int)curve.preWrapMode);
                            hash.Append((int)curve.postWrapMode);
                            hash.Append(curve.keys);
                        }
                    }
                }
                else if (asset is Material || asset is RuntimeAnimatorController || asset is ScriptableObject)
                    hash.Append(EditorJsonUtility.ToJson(asset));
            }
            return hash.ToString();
        }
    }
}
