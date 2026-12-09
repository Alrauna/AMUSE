using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Shared
{
    /// <summary>
    /// Writes a stand-in shader source, imports it with a forced
    /// synchronous import, and resolves it by asset path with a null
    /// assert. Sites that pin a .meta GUID by hand cannot use this: their
    /// import must observe the hand-written meta, so their staging stays
    /// at the call site.
    /// </summary>
    internal static class TestShaderWriter
    {
        internal static Shader WriteTestShader(string path, string shaderText)
        {
            File.WriteAllText(path, shaderText);
            AssetDatabase.ImportAsset(
                path, ImportAssetOptions.ForceSynchronousImport);
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
            Assert.That(shader, Is.Not.Null, path);
            return shader;
        }

        /// <summary>
        /// Writes and imports the shared stand-in shape: the named shader
        /// with one empty pass and, when <paramref name="properties"/> is
        /// not null, a properties block carrying that fragment verbatim
        /// between the block's braces. A null properties writes the
        /// blockless form.
        /// </summary>
        internal static Shader WriteStandInShader(
            string path,
            string shaderName,
            string properties)
        {
            return WriteTestShader(
                path, StandInShaderText(shaderName, properties));
        }

        /// <summary>
        /// Writes and imports many stand-in shaders of the shared shape in
        /// one import batch, and returns them in input order. Each single
        /// import runs one asset refresh, and a refresh can stall on a CI
        /// runner. One batch gives a test with many stand-ins one refresh
        /// window and not one window per shader. The canary of 2026-12-07
        /// timed out in a test with 34 single imports.
        /// </summary>
        internal static Shader[] WriteStandInShaders(
            IReadOnlyList<(string Path, string ShaderName, string Properties)>
                standIns)
        {
            foreach (var entry in standIns)
            {
                File.WriteAllText(
                    entry.Path,
                    StandInShaderText(entry.ShaderName, entry.Properties));
            }

            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (var entry in standIns)
                {
                    AssetDatabase.ImportAsset(
                        entry.Path, ImportAssetOptions.ForceSynchronousImport);
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }

            var shaders = new Shader[standIns.Count];
            for (var i = 0; i < standIns.Count; i++)
            {
                shaders[i] =
                    AssetDatabase.LoadAssetAtPath<Shader>(standIns[i].Path);
                Assert.That(shaders[i], Is.Not.Null, standIns[i].Path);
            }

            return shaders;
        }

        private static string StandInShaderText(
            string shaderName,
            string properties)
        {
            return "Shader \"" + shaderName + "\"\n" +
                   "{\n" +
                   (properties == null
                       ? ""
                       : "    Properties\n    {" + properties + "\n    }\n") +
                   "    SubShader { Pass {} }\n}\n";
        }

        /// <summary>
        /// Mints a material of the named imported fixture shader,
        /// asserting the shader resolves. The caller owns destruction.
        /// </summary>
        internal static Material CreateMaterial(string shaderName)
        {
            var shader = Shader.Find(shaderName);
            Assert.That(
                shader,
                Is.Not.Null,
                $"Test fixture shader '{shaderName}' must import.");
            return new Material(shader);
        }
    }
}
