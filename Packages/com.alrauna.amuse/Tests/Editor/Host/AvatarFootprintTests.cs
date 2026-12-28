using System.Collections.Generic;
using Alrauna.Amuse.Editor.Host;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Host
{
    public sealed class AvatarFootprintTests
    {
        private readonly List<Object> _created = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            foreach (var created in _created)
            {
                if (created != null)
                {
                    Object.DestroyImmediate(created);
                }
            }

            _created.Clear();
        }

        /// <summary>
        /// --- Falsifier 1: a capture that counts a texture once per
        /// slot, skips empty slots, or reads only the base level. One
        /// 4 by 4 RGBA32 texture with its full mip chain is 64 + 16 + 4
        /// bytes, and three slots share it. ---
        /// </summary>
        [Test]
        public void CountsEverySlotAndEachTextureOnce()
        {
            var root = NewMeshRoot();

            var footprint = AvatarFootprint.Capture(root);

            Assert.That(footprint.MaterialSlotCount, Is.EqualTo(3));
            Assert.That(footprint.TextureBytes, Is.EqualTo(84));
        }

        /// <summary>
        /// --- Falsifier 2: a capture that reads every renderer type.
        /// A particle renderer with its own 8 by 8 texture must add no
        /// slot and no byte. ---
        /// </summary>
        [Test]
        public void IgnoresRenderersThatAmuseNeverChanges()
        {
            var root = NewMeshRoot();
            var particleTexture = Track(
                new Texture2D(8, 8, TextureFormat.RGBA32, true));
            var particleMaterial = Track(
                new Material(Shader.Find("Unlit/Texture")));
            particleMaterial.mainTexture = particleTexture;
            var particles = new GameObject("Particles");
            particles.transform.SetParent(root.transform, false);
            particles.AddComponent<ParticleSystem>();
            particles.GetComponent<ParticleSystemRenderer>()
                .sharedMaterial = particleMaterial;

            var footprint = AvatarFootprint.Capture(root);

            Assert.That(footprint.MaterialSlotCount, Is.EqualTo(3));
            Assert.That(footprint.TextureBytes, Is.EqualTo(84));
        }

        /// <summary>
        /// --- Falsifier 3: a capture that counts 2D textures only
        /// would miss existing texture arrays on an avatar. A 4 by 4
        /// RGBA32 array of 3 layers with its full mip chain is 3 times
        /// 84 bytes. ---
        /// </summary>
        [Test]
        public void CountsEveryLayerOfATextureArray()
        {
            var root = NewMeshRoot();
            var material = NewArrayMaterial();
            var holder = new GameObject("Array holder");
            holder.transform.SetParent(root.transform, false);
            holder.AddComponent<MeshRenderer>().sharedMaterial = material;

            var footprint = AvatarFootprint.Capture(root);

            Assert.That(footprint.MaterialSlotCount, Is.EqualTo(4));
            Assert.That(footprint.TextureBytes, Is.EqualTo(84 + 3 * 84));
        }

        [Test]
        public void AssignedMaterialsExcludeEmptySlotsRepeatedReferencesAndClipOnlyKeys()
        {
            var root = NewMeshRoot();
            var renderer = root.GetComponentInChildren<MeshRenderer>();
            var a = renderer.sharedMaterial;
            renderer.sharedMaterials = new[] { a, a, null };
            root.GetComponentInChildren<SkinnedMeshRenderer>().sharedMaterial = Track(new Material(a));
            var graph = new CommittedControllerGraphResult(AvatarAnimationRefusal.None,
                new[] { Layer(0, Curve("m_Materials.Array.data[0]", NewArrayMaterial())) });
            var result = AvatarFootprint.Capture(root, graph);
            Assert.That(result.MaterialSlotCount, Is.EqualTo(4));
            Assert.That(result.DistinctMaterialCount, Is.EqualTo(2));
        }

        [Test]
        public void CountsSwapMaterialsAndDirectTextureKeysOnlyBeyondAssignedStorage()
        {
            var root = NewMeshRoot();
            var assigned = root.GetComponentInChildren<MeshRenderer>().sharedMaterial;
            var swapped = NewArrayMaterial();
            var streaming = Track(new Texture2D(8, 8, TextureFormat.RGBA32, true));
            using (var serialized = new SerializedObject(streaming))
            {
                serialized.FindProperty("m_StreamingMipmaps").boolValue = true;
                serialized.ApplyModifiedPropertiesWithoutUndo();
            }
            Assert.That(streaming.streamingMipmaps, Is.True);

            var swaps = Curve("m_Materials.Array.data[0]", assigned, null, swapped);
            var direct = Curve("material._MainTex", assigned.mainTexture, streaming);
            var overlap = Curve("material._MainTex", streaming);
            var graph = new CommittedControllerGraphResult(
                AvatarAnimationRefusal.None,
                new[] { Layer(0, swaps, direct), Layer(1, swaps, overlap) });

            var footprint = AvatarFootprint.Capture(root, graph);

            Assert.That(footprint.MaterialSlotCount, Is.EqualTo(3));
            Assert.That(footprint.SwapCoverageKnown, Is.True);
            Assert.That(footprint.TextureBytes, Is.EqualTo(84 + 3 * 84 + 340));
            Assert.That(footprint.SwapOnlyBytes, Is.EqualTo(3 * 84 + 340));
            Assert.That(footprint.StreamingEligibleBytes, Is.EqualTo(340));
            Assert.That(footprint.UnknownTextureCount, Is.Zero);
        }

        [Test]
        public void UnmeasuredResourcesAreDistinctAcrossAssignedAndAnimatedReferences()
        {
            var root = NewMeshRoot();
            var target = Track(new RenderTexture(8, 8, 0));
            var material = Track(new Material(Shader.Find("Unlit/Texture")));
            material.mainTexture = target;
            root.GetComponentInChildren<MeshRenderer>().sharedMaterials =
                new[] { material, material };
            var graph = new CommittedControllerGraphResult(
                AvatarAnimationRefusal.None,
                new[] { Layer(0, Curve("material._MainTex", target)) });

            var footprint = AvatarFootprint.Capture(root, graph);

            Assert.That(footprint.UnknownTextureCount, Is.EqualTo(1));
            Assert.That(footprint.TextureBytes, Is.EqualTo(84));
            Assert.That(footprint.SwapOnlyBytes, Is.Zero);
        }

        [Test]
        public void RefusedGraphKeepsAssignedBytesWithoutClaimingCompleteCoverage()
        {
            var root = NewMeshRoot();
            var layers = System.Array.Empty<CommittedLayer>();
            var refused = new CommittedControllerGraphResult(
                AvatarAnimationRefusal.UnresolvedVirtualizedMotionContext, layers);
            var empty = new CommittedControllerGraphResult(AvatarAnimationRefusal.None, layers);

            var footprint = AvatarFootprint.Capture(root, refused);

            Assert.That(footprint.MaterialSlotCount, Is.EqualTo(3));
            Assert.That(footprint.TextureBytes, Is.EqualTo(84));
            Assert.That(footprint.SwapOnlyBytes, Is.Zero);
            Assert.That(footprint.UnknownTextureCount, Is.Zero);
            Assert.That(footprint.SwapCoverageKnown, Is.False);
            Assert.That(AvatarFootprint.Capture(root).SwapCoverageKnown, Is.False);
            Assert.That(AvatarFootprint.Capture(root, empty).SwapCoverageKnown, Is.True);
        }

        private static CommittedLayer Layer(int index, params AnimationClip[] clips)
        {
            return new CommittedLayer("Controller", index, AnimatorLayerBlendingMode.Override,
                clips, System.Array.Empty<StateMachineBehaviour>(), false);
        }

        [Test]
        public void RetainedSelectionCountsEachMeshIncludingIndicesFramesAndClipOnlyClones()
        {
            var root = NewMeshRoot();
            var source = Track(new Mesh { vertices = new[] { Vector3.zero, Vector3.up, Vector3.right } });
            source.triangles = new[] { 0, 1, 2 };
            var delta = new[] { Vector3.up, Vector3.zero, Vector3.forward };
            source.AddBlendShapeFrame("shape", 50, delta, null, null);
            source.AddBlendShapeFrame("shape", 100, delta, null, null);
            root.GetComponentInChildren<MeshRenderer>().gameObject.AddComponent<MeshFilter>().sharedMesh = source;
            root.GetComponentInChildren<SkinnedMeshRenderer>().sharedMesh = source;
            var other = Track(Object.Instantiate(source));
            var graph = new CommittedControllerGraphResult(AvatarAnimationRefusal.None,
                new[] { Layer(0, Curve("m_Mesh", source, other, other)) });
            Assert.That(AvatarFootprint.Capture(root, graph).MeshBytes,
                Is.EqualTo(2 * (3 * (12 + 2 * 36) + 3 * 2)));
        }

        private AnimationClip Curve(string property, params Object[] values)
        {
            var clip = Track(new AnimationClip());
            var keys = new ObjectReferenceKeyframe[values.Length];
            for (var i = 0; i < values.Length; i++)
            {
                keys[i] = new ObjectReferenceKeyframe { time = i, value = values[i] };
            }
            AnimationUtility.SetObjectReferenceCurve(clip,
                EditorCurveBinding.PPtrCurve("Mesh", typeof(MeshRenderer), property), keys);
            return clip;
        }

        private Material NewArrayMaterial()
        {
            var shader = Track(ShaderUtil.CreateShaderAsset(
                "Shader \"Hidden/AMUSE footprint array probe\" { Properties" +
                " { _Layers (\"Layers\", 2DArray) = \"\" {} } SubShader" +
                " { Pass { } } }"));
            var array = Track(new Texture2DArray(4, 4, 3, TextureFormat.RGBA32, true));
            var material = Track(new Material(shader));
            material.SetTexture("_Layers", array);
            return material;
        }

        private GameObject NewMeshRoot()
        {
            var texture = Track(
                new Texture2D(4, 4, TextureFormat.RGBA32, true));
            Assert.That(texture.mipmapCount, Is.EqualTo(3),
                "fixture precondition: a 4 by 4 texture has 3 mip levels");
            var material = Track(new Material(Shader.Find("Unlit/Texture")));
            material.mainTexture = texture;

            var root = Track(new GameObject("Footprint root"));
            var mesh = new GameObject("Mesh");
            mesh.transform.SetParent(root.transform, false);
            mesh.AddComponent<MeshRenderer>().sharedMaterials =
                new[] { material, null };
            var skinned = new GameObject("Skinned");
            skinned.transform.SetParent(root.transform, false);
            skinned.AddComponent<SkinnedMeshRenderer>().sharedMaterials =
                new[] { material };
            return root;
        }

        private T Track<T>(T created) where T : Object
        {
            _created.Add(created);
            return created;
        }
    }
}
