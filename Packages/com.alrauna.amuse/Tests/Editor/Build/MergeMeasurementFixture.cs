using System;
using System.Linq;
using Alrauna.Amuse.Editor.Semantics.LilToon;
using Alrauna.Amuse.Runtime;
using Alrauna.Amuse.Tests.Editor.Shared;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Alrauna.Amuse.Tests.Editor.Build
{
    /// <summary>
    /// Creates one deterministic public fixture avatar for the merge
    /// measurement, under a scratch folder that git ignores, in the
    /// pattern of <see cref="AtlasUploadFixture"/>. Every asset is
    /// generated here: opaque lilToon 2.4.1 materials, generated
    /// meshes and generated textures. Nothing comes from any private
    /// avatar.
    /// <para>
    /// The avatar has <c>rendererCount</c> skinned renderers on one
    /// root bone. Renderer r covers the horizontal band r of the unit
    /// square, and slot s of a renderer covers the cell s of its band,
    /// so together the slots cover the whole unit square once. Each
    /// cell is a grid of 8 by 8 quads. Slot s binds material
    /// <c>s * distinctMaterials / slotsPerRenderer</c>, so the slots of
    /// one material sit next to each other in submesh order and a merge
    /// never needs a draw order change. Every renderer binds the same
    /// material assets.
    /// </para>
    /// <para>
    /// Each material hides its VRChat fallback, so its color may differ
    /// inside a generated group. Material m has its own color. With a
    /// shared main texture every material binds one texture. Otherwise
    /// material m binds its own texture of equal size, format and
    /// sampler state, which the merge may turn into array layers.
    /// </para>
    /// </summary>
    internal static class MergeMeasurementFixture
    {
        /// <summary>
        /// The scratch folder of the fixture sources and of the build
        /// output. The gitignore pattern
        /// <c>Assets/AmuseMergeMeasurement*</c> ignores it.
        /// </summary>
        internal const string ScratchFolder = "Assets/AmuseMergeMeasurement";

        /// <summary>
        /// The folder of the measured AssetBundles. It lies outside
        /// <c>Assets</c>, so Unity never imports a bundle, and the
        /// gitignore pattern <c>/[Bb]uild/</c> ignores it.
        /// </summary>
        internal const string BundleFolder = "Build/AmuseMergeMeasurement";

        internal const int TextureSize = 512;

        /// <summary>The mip levels of a 512 px texture with a full chain.</summary>
        internal const int TextureMipCount = 10;

        private const int CellQuads = 8;

        private const int CheckerTexels = 32;

        /// <summary>The folder-safe name of one fixture of the matrix.</summary>
        internal static string NameOf(
            int rendererCount,
            int slotsPerRenderer,
            int distinctMaterials,
            bool sharedMainTexture)
        {
            return "R" + rendererCount + "S" + slotsPerRenderer + "D" +
                   distinctMaterials +
                   (sharedMainTexture ? "Shared" : "Separate");
        }

        /// <summary>
        /// The material index of slot <paramref name="slot"/>. Equal
        /// materials sit next to each other in submesh order.
        /// </summary>
        internal static int MaterialIndexOf(
            int slot,
            int slotsPerRenderer,
            int distinctMaterials)
        {
            return slot * distinctMaterials / slotsPerRenderer;
        }

        /// <summary>
        /// Creates the fixture under its own folder below
        /// <see cref="ScratchFolder"/>, after deleting a prior fixture of
        /// the same name, and returns the saved source prefab. The
        /// prefab root carries the VRChat descriptor and an AMUSE
        /// component at its defaults. The caller configures each
        /// instance.
        /// </summary>
        internal static GameObject Build(
            int rendererCount,
            int slotsPerRenderer,
            int distinctMaterials,
            bool sharedMainTexture)
        {
            if (rendererCount < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(rendererCount));
            }

            if (slotsPerRenderer < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(slotsPerRenderer));
            }

            if (distinctMaterials < 1 || distinctMaterials > slotsPerRenderer)
            {
                throw new ArgumentOutOfRangeException(nameof(distinctMaterials));
            }

            var name = NameOf(
                rendererCount, slotsPerRenderer, distinctMaterials,
                sharedMainTexture);
            var folder = ResetFolder(name);
            var shader = LoadInstalledLilToonShader();
            var textures = Enumerable.Range(
                    0, sharedMainTexture ? 1 : distinctMaterials)
                .Select(index => WriteTexture(folder, index))
                .ToArray();
            var materials = new Material[distinctMaterials];
            for (var index = 0; index < distinctMaterials; index++)
            {
                materials[index] = NewMaterial(
                    shader,
                    textures[sharedMainTexture ? 0 : index],
                    index,
                    distinctMaterials);
                AssetDatabase.CreateAsset(
                    materials[index],
                    folder + "/Material" + index + ".mat");
            }

            var root = new GameObject(name);
            try
            {
                FixtureAvatarIdentity.AttachVrcDescriptor(root);
                root.AddComponent<AmuseAvatarOptimizer>();
                var hips = new GameObject("Hips").transform;
                hips.SetParent(root.transform, false);
                for (var renderer = 0; renderer < rendererCount; renderer++)
                {
                    var mesh = NewBandMesh(
                        renderer, rendererCount, slotsPerRenderer);
                    AssetDatabase.CreateAsset(
                        mesh, folder + "/Band" + renderer + ".asset");
                    var slots = Enumerable.Range(0, slotsPerRenderer)
                        .Select(slot => materials[MaterialIndexOf(
                            slot, slotsPerRenderer, distinctMaterials)])
                        .ToArray();
                    AddSkinnedRenderer(root, hips, renderer, mesh, slots);
                }

                var prefab = PrefabUtility.SaveAsPrefabAsset(
                    root, folder + "/" + name + ".prefab");
                AssetDatabase.SaveAssets();
                return prefab;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>Deletes the scratch folder with every fixture and build output.</summary>
        internal static void DeleteScratchFolder()
        {
            if (AssetDatabase.IsValidFolder(ScratchFolder))
            {
                AssetDatabase.DeleteAsset(ScratchFolder);
            }
        }

        private static string ResetFolder(string name)
        {
            if (!AssetDatabase.IsValidFolder(ScratchFolder))
            {
                AssetDatabase.CreateFolder(
                    "Assets", ScratchFolder.Substring("Assets/".Length));
            }

            var folder = ScratchFolder + "/" + name;
            if (AssetDatabase.IsValidFolder(folder))
            {
                AssetDatabase.DeleteAsset(folder);
            }

            AssetDatabase.CreateFolder(ScratchFolder, name);
            return folder;
        }

        /// <summary>
        /// Loads the installed lilToon 2.4.1 opaque shader by its pinned
        /// GUID, never by name.
        /// </summary>
        private static Shader LoadInstalledLilToonShader()
        {
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(
                AssetDatabase.GUIDToAssetPath(
                    LilToonSourceAttestation.SupportedShaderGuid));
            if (shader == null)
            {
                throw new InvalidOperationException(
                    "The installed lilToon shader did not load by its" +
                    " pinned GUID.");
            }

            return shader;
        }

        /// <summary>
        /// One opaque checker of 32 texel blocks in a light and a dark
        /// tone of a hue that depends on the index. The PNG has no
        /// alpha, so every texture imports as DXT1 with a full mip
        /// chain, and all textures share one size, format and sampler.
        /// </summary>
        private static Texture2D WriteTexture(string folder, int index)
        {
            var hue = (index * 0.618034f) % 1f;
            Color32 light = Color.HSVToRGB(hue, 0.35f, 0.95f);
            Color32 dark = Color.HSVToRGB(hue, 0.6f, 0.35f);
            var pixels = new Color32[TextureSize * TextureSize];
            for (var y = 0; y < TextureSize; y++)
            {
                for (var x = 0; x < TextureSize; x++)
                {
                    var cell = (x / CheckerTexels + y / CheckerTexels) % 2;
                    pixels[y * TextureSize + x] = cell == 0 ? light : dark;
                }
            }

            return TestTextureImport.WritePng(
                folder + "/Texture" + index + ".png",
                TextureSize,
                TextureSize,
                pixels,
                importer =>
                {
                    importer.maxTextureSize = TextureSize;
                    importer.mipmapEnabled = true;
                    importer.textureCompression =
                        TextureImporterCompression.Compressed;
                },
                alpha: false);
        }

        /// <summary>
        /// An opaque lilToon material with a hidden VRChat fallback and
        /// a color of its own.
        /// </summary>
        private static Material NewMaterial(
            Shader shader,
            Texture2D mainTexture,
            int index,
            int count)
        {
            var material = new Material(shader) { name = "Material" + index };
            var color = Color.HSVToRGB(index / (float)count, 0.5f, 0.9f);
            material.SetColor("_Color", color);
            material.SetTexture("_MainTex", mainTexture);
            material.SetOverrideTag("VRCFallback", "Hidden");
            return material;
        }

        /// <summary>
        /// The mesh of renderer <paramref name="band"/>: one submesh per
        /// slot, each a grid of 8 by 8 quads over one cell of the band,
        /// with its own vertices and UV0 over the whole texture.
        /// </summary>
        private static Mesh NewBandMesh(int band, int bandCount, int slotCount)
        {
            const int side = CellQuads + 1;
            var cellWidth = 1f / slotCount;
            var bandHeight = 1f / bandCount;
            var vertices = new Vector3[slotCount * side * side];
            var uvs = new Vector2[vertices.Length];
            for (var slot = 0; slot < slotCount; slot++)
            {
                for (var y = 0; y < side; y++)
                {
                    for (var x = 0; x < side; x++)
                    {
                        var u = x / (float)CellQuads;
                        var v = y / (float)CellQuads;
                        var index = slot * side * side + y * side + x;
                        vertices[index] = new Vector3(
                            (slot + u) * cellWidth,
                            (band + v) * bandHeight,
                            0f);
                        uvs[index] = new Vector2(u, v);
                    }
                }
            }

            var mesh = new Mesh
            {
                name = "Band" + band,
                indexFormat = IndexFormat.UInt32,
                vertices = vertices,
                uv = uvs,
            };
            mesh.subMeshCount = slotCount;
            for (var slot = 0; slot < slotCount; slot++)
            {
                var triangles = new int[CellQuads * CellQuads * 6];
                var next = 0;
                for (var y = 0; y < CellQuads; y++)
                {
                    for (var x = 0; x < CellQuads; x++)
                    {
                        var corner = slot * side * side + y * side + x;
                        triangles[next++] = corner;
                        triangles[next++] = corner + side;
                        triangles[next++] = corner + 1;
                        triangles[next++] = corner + side;
                        triangles[next++] = corner + side + 1;
                        triangles[next++] = corner + 1;
                    }
                }

                mesh.SetTriangles(triangles, slot);
            }

            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            mesh.boneWeights = Enumerable.Repeat(
                    new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                    vertices.Length)
                .ToArray();
            mesh.bindposes = new[] { Matrix4x4.identity };
            mesh.RecalculateBounds();
            return mesh;
        }

        private static void AddSkinnedRenderer(
            GameObject root,
            Transform hips,
            int band,
            Mesh mesh,
            Material[] slots)
        {
            var child = new GameObject("Band" + band);
            child.transform.SetParent(root.transform, false);
            var renderer = child.AddComponent<SkinnedMeshRenderer>();
            renderer.sharedMesh = mesh;
            renderer.bones = new[] { hips };
            renderer.rootBone = hips;
            renderer.localBounds = new Bounds(
                new Vector3(0.5f, 0.5f, 0f), new Vector3(1f, 1f, 0.1f));
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            renderer.sharedMaterials = slots;
        }
    }
}
