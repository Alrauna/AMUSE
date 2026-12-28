using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.Semantics.LilToon;
using Alrauna.Amuse.Editor.Semantics.Poiyomi;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Alrauna.Amuse.Editor.Host
{
    // A capability issued only for the prepared slots of this build. Never
    // classify a shader by the generated prefix or a material by its values.
    internal sealed class GeneratedPageBindings
    {
        private readonly Dictionary<(Renderer, int), Material> slots = new();
        private readonly Dictionary<Material, Page> pages = new();
        private readonly Dictionary<Renderer, (Mesh Mesh, Hash128 Content, int Count)> geometry = new();
        private readonly Dictionary<Texture, (uint Revision, Hash128 Hash, int Dirty)> images = new();
        private readonly Dictionary<Texture2D, NativePixels> tables = new();
        private readonly Action verifyInputs;

        internal GeneratedPageBindings(Action verifyInputs) => this.verifyInputs = verifyInputs;

        private sealed class Page
        {
            internal readonly Shader Shader, Source;
            internal readonly string Key, Name, SourceRow;
            internal readonly Hash128 SourceHash, ProgramHash;
            internal readonly IReadOnlyCollection<string> RenderState;

            internal Page(Material material, Material source, MergeShaderSource program)
            {
                Shader = material.shader;
                Source = source.shader;
                SourceRow = Source.name;
                SourceHash = Dependency(Source);
                ProgramHash = Dependency(Shader);
                Name = program.ShaderName;
                Key = MergeUseCapture.StockKey(material);
                if (LilToonNative.Admits(source)) RenderState = LilToonMergeModel.RenderStateProperties(SourceRow);
                else if (PoiyomiOutline.Admits(source) && source.GetFloat("_EnableOutlines") == 1)
                    RenderState = PoiyomiOutline.RenderState.Where(p => p != PoiyomiProperties.ShaderOptimizerEnabled).ToArray();
                else if (PoiyomiNative.Surface(source)) RenderState = PoiyomiStockMerge.RenderState
                    .Where(p => p != PoiyomiProperties.ShaderOptimizerEnabled).ToArray();
                else throw new InvalidOperationException("The generated page lost its source attestation.");
            }
        }

        private static Hash128 Dependency(Shader shader)
        {
            var path = AssetDatabase.GetAssetPath(shader);
            return string.IsNullOrEmpty(path) ? default : AssetDatabase.GetAssetDependencyHash(path);
        }

        internal void Register(Renderer renderer, int slot, Mesh mesh, Material material, Material source,
            MergeShaderSource program, NativePixels parameters = null)
        {
            slots.Add((renderer, slot), material);
            if (!geometry.ContainsKey(renderer)) geometry.Add(renderer, (mesh, MeshContent(mesh), renderer.sharedMaterials.Length));
            RegisterStaged(material, source, program, parameters);
        }

        internal void RegisterStaged(Material material, Material source, MergeShaderSource program, NativePixels parameters)
        {
            if (pages.ContainsKey(material)) return;
            pages.Add(material, new Page(material, source, program));
            if (parameters != null)
            {
                var table = material.GetTexture(ParameterProgram.Table) as Texture2D;
                if (!parameters.MatchesParameters(table)) throw Changed();
                if (!tables.ContainsKey(table)) tables.Add(table, parameters);
            }
            foreach (int property in material.GetTexturePropertyNameIDs())
            {
                var texture = material.GetTexture(property);
                if (texture != null && !images.ContainsKey(texture))
                    images.Add(texture, (texture.updateCount, texture.imageContentsHash, EditorUtility.GetDirtyCount(texture)));
            }
        }

        internal IReadOnlyCollection<string> StateOf(Renderer renderer, int slot) =>
            slots.TryGetValue((renderer, slot), out var material) ? pages[material].RenderState : null;

        internal void Validate()
        {
            verifyInputs();
            foreach (var pair in geometry)
            {
                var renderer = pair.Key;
                if (renderer == null || renderer.HasPropertyBlock() || pair.Value.Mesh == null ||
                    UnityRendererGeometryExtractor.SharedMeshOf(renderer) != pair.Value.Mesh ||
                    MeshContent(pair.Value.Mesh) != pair.Value.Content) throw Changed();
                var materials = renderer.sharedMaterials;
                if (materials.Length != pair.Value.Count) throw Changed();
                for (int i = 0; i < materials.Length; ++i)
                    if (slots.TryGetValue((renderer, i), out var expected) && materials[i] != expected) throw Changed();
            }
            foreach (var pair in pages)
            {
                var page = pair.Value;
                if (pair.Key == null || page.Shader == null || pair.Key.shader != page.Shader ||
                    page.Shader.name != page.Name || page.Source == null || page.Source.name != page.SourceRow ||
                    !page.Shader.isSupported || ShaderUtil.ShaderHasError(page.Shader) ||
                    Dependency(page.Source) != page.SourceHash || Dependency(page.Shader) != page.ProgramHash ||
                    MergeUseCapture.StockKey(pair.Key) != page.Key) throw Changed();
            }
            foreach (var table in tables)
                if (!table.Value.MatchesParameters(table.Key)) throw Changed();
            foreach (var pair in images)
                if (pair.Key == null || pair.Value.Revision != pair.Key.updateCount ||
                    pair.Value.Hash != pair.Key.imageContentsHash || pair.Value.Dirty != EditorUtility.GetDirtyCount(pair.Key))
                    throw Changed();
        }

        internal void ValidateCapture(IReadOnlyList<MergeUseOutcome> outcomes)
        {
            int found = 0;
            foreach (var slot in outcomes)
            {
                if (!slots.TryGetValue((slot.Renderer, slot.SlotIndex), out var material)) continue;
                var use = slot.Use;
                if (slot.Material != material || use == null || use.Swapped || use.AnimatedPropertyNames.Count != 0 ||
                    use.PropertyBlockSlots.Count != 0 || use.Blended || !use.ZWrite) throw Changed();
                found++;
            }
            if (found != slots.Count) throw Changed();
        }

        private static InvalidOperationException Changed() =>
            new InvalidOperationException("A generated merge page or its renderer changed after preparation.");

        internal static Hash128 MeshContent(Mesh mesh)
        {
            using var data = Mesh.AcquireReadOnlyMeshData(mesh);
            var view = data[0];
            var hash = new Hash128();
            for (int i = 0; i < view.vertexBufferCount; i++) hash.Append(view.GetVertexData<byte>(i));
            if (view.indexFormat == IndexFormat.UInt16) hash.Append(view.GetIndexData<ushort>());
            else hash.Append(view.GetIndexData<uint>());
            for (int i = 0; i < view.subMeshCount; i++)
            {
                var sub = view.GetSubMesh(i);
                hash.Append(ref sub);
            }
            return hash;
        }
    }
}
