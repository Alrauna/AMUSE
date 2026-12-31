using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Host;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Alrauna.Amuse.Editor.Build
{
    internal readonly struct CompilerOutputStamp
    {
        internal readonly Hash128 Hierarchy, Geometry, Materials, Textures, Animation;
        internal CompilerOutputStamp(Hash128 hierarchy, Hash128 geometry, Hash128 materials, Hash128 textures, Hash128 animation)
        {
            Hierarchy = hierarchy; Geometry = geometry; Materials = materials; Textures = textures; Animation = animation;
        }
        internal string FirstDifference(CompilerOutputStamp other) => Hierarchy != other.Hierarchy ? "hierarchy" :
            Geometry != other.Geometry ? "geometry" : Materials != other.Materials ? "materials" :
            Textures != other.Textures ? "textures" : Animation != other.Animation ? "animation" : null;
    }

    // Retain the build's generated assets only as long as the paired measurement needs them.
    internal sealed class CompilerBuildCopy : IDisposable
    {
        private const string Empty = "Packages/com.alrauna.amuse/Editor/Build/CompilerComparison.unity";
        internal readonly string Folder = "Assets/AMUSE-Comparison-" + Guid.NewGuid().ToString("N");
        internal Scene Scene { get; private set; }
        internal GameObject Root;
        private string sceneAsset;
        internal void Open(bool retain)
        {
            if (SceneManager.GetSceneByPath(Empty).IsValid()) throw new InvalidOperationException("Close the AMUSE comparison scene first.");
            if (retain)
            {
                var path = Folder + ".unity";
                if (!AssetDatabase.CopyAsset(Empty,path)) throw new InvalidOperationException("Cannot isolate the benchmark scene.");
                sceneAsset = path;
            }
            Scene = EditorSceneManager.OpenScene(sceneAsset ?? Empty,OpenSceneMode.Additive);
            if (Scene.rootCount != 0 || !SceneManager.SetActiveScene(Scene))
                throw new InvalidOperationException("Cannot isolate the comparison scene.");
        }
        public void Dispose()
        {
            try { if (Root) Object.DestroyImmediate(Root); }
            finally
            {
                if (Scene.IsValid() && Scene.isLoaded) EditorSceneManager.CloseScene(Scene,true);
                bool removed = sceneAsset == null || AssetDatabase.DeleteAsset(sceneAsset);
                sceneAsset = null;
                if (AssetDatabase.IsValidFolder(Folder) && !AssetDatabase.DeleteAsset(Folder) || !removed)
                    throw new InvalidOperationException("Cannot remove temporary comparison output.");
            }
        }

        // Canonical runtime content, not temporary asset paths or cross-build instance IDs.
        internal static CompilerOutputStamp Output(GameObject root)
        {
            var hierarchy = Hash128.Compute("hierarchy");
            var geometry = Hash128.Compute("geometry");
            var materials = Hash128.Compute("materials");
            var textures = Hash128.Compute("textures");
            var animation = Hash128.Compute("animation");
            var meshes = new Dictionary<Mesh,int>();
            var surfaces = new Dictionary<Material,int>();
            var images = new Dictionary<Texture,int>();
            var clips = new Dictionary<AnimationClip,int>();
            var transforms = new Dictionary<Transform,int>();
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                transforms.Add(t,transforms.Count);
                Text(ref hierarchy, AnimationUtility.CalculateTransformPath(t,root.transform));
                var matrix = t.localToWorldMatrix;
                hierarchy.Append(ref matrix);
                hierarchy.Append(t.gameObject.activeSelf ? 1 : 0);
            }
            foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                hierarchy.Append(transforms[renderer.transform]);
                Text(ref hierarchy,renderer.GetType().FullName);
                hierarchy.Append(renderer.enabled ? 1 : 0);
                hierarchy.Append(renderer.forceRenderingOff ? 1 : 0);
                hierarchy.Append((int)renderer.shadowCastingMode);
                hierarchy.Append(renderer.receiveShadows ? 1 : 0);
                MeshOf(UnityRendererGeometryExtractor.SharedMeshOf(renderer),ref geometry);
                if (renderer is SkinnedMeshRenderer skin)
                {
                    var bones = skin.bones;
                    geometry.Append(bones.Length);
                    Bone(skin.rootBone);
                    foreach (var bone in bones) Bone(bone);
                    if (skin.sharedMesh) for (int i = 0; i < skin.sharedMesh.blendShapeCount; i++) geometry.Append(skin.GetBlendShapeWeight(i));
                }
                var slots = renderer.sharedMaterials;
                materials.Append(slots.Length);
                foreach (var material in slots) MaterialOf(material,ref materials);
            }
            var graph = CommittedControllerGraph.Enumerate(root,PreviewAnimatorBindings.Instance);
            animation.Append((int)graph.Refusal);
            foreach (var layer in graph.Layers)
            {
                animation.Append(layer.NestedRoot ? transforms[layer.NestedRoot.transform] : -1);
                animation.Append(layer.LayerIndex);
                animation.Append((int)layer.BlendingMode);
                animation.Append(layer.Clips.Count);
                foreach (var clip in layer.Clips)
                {
                    if (!First(clip,clips,ref animation)) continue;
                    foreach (var b in Ordered(AnimationUtility.GetCurveBindings(clip)))
                    {
                        Binding(b);
                        Text(ref animation,SurfaceAnimationCapture.Bits(AnimationUtility.GetEditorCurve(clip,b)));
                    }
                    foreach (var b in Ordered(AnimationUtility.GetObjectReferenceCurveBindings(clip)))
                    {
                        Binding(b);
                        var keys = AnimationUtility.GetObjectReferenceCurve(clip,b);
                        animation.Append(keys.Length);
                        foreach (var key in keys)
                        {
                            animation.Append(key.time);
                            Text(ref animation,key.value ? key.value.GetType().FullName : null);
                            if (key.value is Material material) MaterialOf(material,ref animation);
                            else if (key.value is Mesh mesh) MeshOf(mesh,ref animation);
                            else if (key.value is Texture texture) TextureOf(texture,ref animation);
                            else if (key.value) Text(ref animation,EditorJsonUtility.ToJson(key.value));
                        }
                    }
                }
            }
            return new CompilerOutputStamp(hierarchy,geometry,materials,textures,animation);

            void Bone(Transform bone)
            {
                geometry.Append(!bone ? -1 : transforms.TryGetValue(bone,out var index) ? index : -2);
                if (bone && !transforms.ContainsKey(bone)) Text(ref geometry,AnimationUtility.CalculateTransformPath(bone,root.transform));
            }
            IEnumerable<EditorCurveBinding> Ordered(EditorCurveBinding[] bindings)
            {
                animation.Append(bindings.Length);
                return bindings.OrderBy(b => b.path,StringComparer.Ordinal).ThenBy(b => b.type.FullName,StringComparer.Ordinal)
                    .ThenBy(b => b.propertyName,StringComparer.Ordinal);
            }
            void Binding(EditorCurveBinding b)
            {
                Text(ref animation,b.path); Text(ref animation,b.type.FullName); Text(ref animation,b.propertyName);
            }
            void MeshOf(Mesh mesh,ref Hash128 owner)
            {
                if (!First(mesh,meshes,ref owner)) return;
                using var data = MeshUtility.AcquireReadOnlyMeshData(mesh);
                var view = data[0];
                var bounds = mesh.bounds;
                geometry.Append(ref bounds);
                geometry.Append(view.vertexCount); geometry.Append(view.vertexBufferCount);
                foreach (var a in mesh.GetVertexAttributes())
                {
                    geometry.Append((int)a.attribute); geometry.Append((int)a.format);
                    geometry.Append(a.dimension); geometry.Append(a.stream);
                }
                for (int i = 0; i < view.vertexBufferCount; i++)
                {
                    geometry.Append(mesh.GetVertexBufferStride(i));
                    geometry.Append(view.GetVertexData<byte>(i));
                }
                geometry.Append((int)mesh.indexFormat);
                geometry.Append(view.GetIndexData<byte>());
                geometry.Append(view.subMeshCount);
                for (int i = 0; i < view.subMeshCount; i++)
                {
                    var sub = view.GetSubMesh(i);
                    geometry.Append(sub.indexStart); geometry.Append(sub.indexCount); geometry.Append(sub.baseVertex);
                    geometry.Append(sub.firstVertex); geometry.Append(sub.vertexCount); geometry.Append((int)sub.topology);
                    bounds = sub.bounds; geometry.Append(ref bounds);
                }
                geometry.Append(mesh.bindposes);
                geometry.Append(mesh.GetBonesPerVertex());
                geometry.Append(mesh.GetAllBoneWeights());
                geometry.Append(mesh.blendShapeCount);
                if (mesh.blendShapeCount == 0) return;
                MeshStorage.Shapes(mesh,ref geometry,true);
            }
            void MaterialOf(Material material,ref Hash128 owner)
            {
                if (!First(material,surfaces,ref owner)) return;
                var shader = material.shader;
                Text(ref materials,shader ? shader.name : null);
                if (!shader) return;
                materials.Append(material.renderQueue); materials.Append(material.passCount);
                Text(ref materials,material.GetTag("VRCFallback",false));
                for (int i = 0; i < material.passCount; ++i)
                {
                    string tag = shader.FindPassTagValue(i,new ShaderTagId("LightMode")).name;
                    Text(ref materials,tag);
                    if (!string.IsNullOrEmpty(tag)) materials.Append(material.GetShaderPassEnabled(tag) ? 1 : 0);
                }
                var keywords = material.shaderKeywords;
                materials.Append(keywords.Length);
                foreach (var kw in keywords.OrderBy(s => s,StringComparer.Ordinal)) Text(ref materials,kw);
                materials.Append(shader.GetPropertyCount());
                for (int i = 0; i < shader.GetPropertyCount(); i++)
                {
                    var id = shader.GetPropertyNameId(i);
                    Text(ref materials,shader.GetPropertyName(i));
                    materials.Append((int)shader.GetPropertyType(i));
                    switch (shader.GetPropertyType(i))
                    {
                        case ShaderPropertyType.Texture:
                            TextureOf(material.GetTexture(id),ref materials);
                            var scale = material.GetTextureScale(id);
                            var offset = material.GetTextureOffset(id);
                            materials.Append(ref scale); materials.Append(ref offset); break;
                        case ShaderPropertyType.Color:
                        case ShaderPropertyType.Vector:
                            var v = material.GetVector(id); materials.Append(ref v); break;
                        case ShaderPropertyType.Int: materials.Append(material.GetInteger(id)); break;
                        default: materials.Append(material.GetFloat(id)); break;
                    }
                }
            }
            void TextureOf(Texture image,ref Hash128 owner)
            {
                if (!First(image,images,ref owner)) return;
                textures.Append((int)image.dimension);
                textures.Append(image.width); textures.Append(image.height); textures.Append((int)image.graphicsFormat);
                textures.Append((int)image.filterMode); textures.Append(image.anisoLevel); textures.Append(image.mipMapBias);
                textures.Append((int)image.wrapModeU); textures.Append((int)image.wrapModeV); textures.Append((int)image.wrapModeW);
                textures.Append(image.mipmapCount); textures.Append(image.imageContentsHash.ToString());
                if (image is Texture2D tex)
                {
                    textures.Append(tex.streamingMipmaps ? 1 : 0); textures.Append(tex.streamingMipmapsPriority);
                    if (tex.isReadable) textures.Append(tex.GetRawTextureData<byte>());
                }
            }
        }

        private static void Text(ref Hash128 hash,string value)
        {
            hash.Append(value?.Length ?? -1);
            if (!string.IsNullOrEmpty(value)) hash.Append(value);
        }

        private static bool First<T>(T obj,Dictionary<T,int> seen,ref Hash128 owner) where T : Object
        {
            if (!obj) { owner.Append(-1); return false; }
            bool first = seen.TryAdd(obj,seen.Count);
            owner.Append(seen[obj]);
            return first;
        }
    }
}
