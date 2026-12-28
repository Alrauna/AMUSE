using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Alrauna.Amuse.Editor.Core.Merge;
using nadena.dev.ndmf;
using UnityEditor;
using UnityEditor.Rendering;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Build
{
    internal static class MergeShaderStore
    {
        private const string ShaderFileName = "AmuseMerged.shader";

        private static readonly Regex IncludeLine = new Regex(
            "^\\s*#include\\s+\"(?<name>[^\"/\\\\]+)\"\\s*$",
            RegexOptions.Compiled | RegexOptions.Multiline);

        private sealed class BuildShaders
        {
            internal readonly Dictionary<string, Shader> ByDigest =
                new Dictionary<string, Shader>(StringComparer.Ordinal);
        }

        internal static Shader Persist(
            BuildContext context,
            MergeShaderSource source)
        {
            if (source == null)
            {
                throw new ArgumentNullException(nameof(source));
            }

            var shaders = context?.GetState<BuildShaders>().ByDigest;
            if (shaders != null && shaders.TryGetValue(source.Digest, out var cached) &&
                cached != null)
            {
                VerifyFiles(cached, source);
                return cached;
            }

            var containerPath = context?.AssetContainer == null
                ? string.Empty
                : AssetDatabase.GetAssetPath(context.AssetContainer);
            var shader = string.IsNullOrEmpty(containerPath)
                ? CreateInMemory(source)
                : Import(containerPath, source, shaders.Count);
            try
            {
                VerifyFiles(shader, source);
                ThrowOnCompileErrors(shader, source);
            }
            catch
            {
                if (!EditorUtility.IsPersistent(shader))
                {
                    UnityEngine.Object.DestroyImmediate(shader);
                }

                throw;
            }

            if (shaders != null) shaders[source.Digest] = shader;
            return shader;
        }

        // An import callback may have changed a generated file without asking
        // the asset database to reimport it. Compare the actual saved texts.
        internal static void VerifyFiles(Shader shader, MergeShaderSource source)
        {
            string path = AssetDatabase.GetAssetPath(shader);
            if (string.IsNullOrEmpty(path)) return;
            var buffer = new char[4096];
            Check(path, source.ShaderText);
            var folder = Path.GetDirectoryName(path);
            foreach (var pair in source.Includes) Check(Path.Combine(folder, pair.Key), pair.Value);

            void Check(string file, string expected)
            {
                using var input = File.OpenText(file);
                int offset = 0, count;
                while ((count = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    if (offset + count > expected.Length || !expected.AsSpan(offset, count).SequenceEqual(buffer.AsSpan(0, count)))
                        throw new InvalidOperationException("A generated shader file changed after preparation.");
                    offset += count;
                }
                if (offset != expected.Length)
                    throw new InvalidOperationException("A generated shader file is incomplete.");
            }
        }

        private static Shader Import(
            string containerPath,
            MergeShaderSource source,
            int folderNumber)
        {
            var containerFolder = Path.GetDirectoryName(containerPath)
                .Replace('\\', '/');
            var amuseFolder = EnsureFolder(containerFolder + "/AMUSE");
            var folder = NewShaderFolder(amuseFolder, folderNumber);
            var shaderPath = folder + "/" + ShaderFileName;
            var written = new List<string>();
            foreach (var include in source.Includes)
            {
                var path = folder + "/" + include.Key;
                WriteNewFile(path, include.Value);
                written.Add(path);
            }

            WriteNewFile(shaderPath, source.ShaderText);
            written.Add(shaderPath);
            foreach (var path in written)
            {
                AssetDatabase.ImportAsset(
                    path, ImportAssetOptions.ForceSynchronousImport);
            }

            var shader = AssetDatabase.LoadAssetAtPath<Shader>(shaderPath);
            if (shader == null)
            {
                // NDMF's manual bake runs the build inside one
                // StartAssetEditing scope, where an import waits until
                // the scope ends. Ending that scope and starting it
                // again keeps the caller's count and runs the import.
                AssetDatabase.StopAssetEditing();
                AssetDatabase.StartAssetEditing();
                shader = AssetDatabase.LoadAssetAtPath<Shader>(shaderPath);
            }

            if (shader == null)
            {
                throw new InvalidOperationException(
                    "The generated merge shader '" + source.ShaderName +
                    "' did not import.");
            }

            return shader;
        }

        private static string NewShaderFolder(string parent, int number)
        {
            // A build-local number keeps Windows paths short without
            // risking a digest prefix collision. Skip occupied names even
            // when StartAssetEditing has delayed their import.
            while (true)
            {
                var path = parent + "/" + number.ToString("D8", System.Globalization.CultureInfo.InvariantCulture);
                if (!Directory.Exists(path) && !File.Exists(path) &&
                    !File.Exists(path + ".meta"))
                {
                    return EnsureFolder(path);
                }

                number++;
            }
        }

        private static void WriteNewFile(string path, string text)
        {
            // Never truncate a file if another writer claimed the path.
            using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
            using var writer = new StreamWriter(stream);
            writer.Write(text);
        }

        private static string EnsureFolder(string path)
        {
            if (!AssetDatabase.IsValidFolder(path))
            {
                Directory.CreateDirectory(path);
                AssetDatabase.ImportAsset(
                    path, ImportAssetOptions.ForceSynchronousImport);
            }

            return path;
        }

        private static Shader CreateInMemory(MergeShaderSource source)
        {
            var text = Inline(source.ShaderText, source, 0);
            var shader = ShaderUtil.CreateShaderAsset(text, false);
            if (shader == null)
            {
                throw new InvalidOperationException(
                    "The generated merge shader '" + source.ShaderName +
                    "' could not be created.");
            }

            return shader;
        }

        private static string Inline(
            string text,
            MergeShaderSource source,
            int depth)
        {
            if (depth > source.Includes.Count)
            {
                throw new InvalidOperationException(
                    "The generated includes of '" + source.ShaderName +
                    "' include each other in a cycle.");
            }

            return IncludeLine.Replace(text, match =>
            {
                var name = match.Groups["name"].Value;
                return source.Includes.TryGetValue(name, out var include)
                    ? Inline(include, source, depth + 1)
                    : match.Value;
            });
        }

        private static void ThrowOnCompileErrors(
            Shader shader,
            MergeShaderSource source)
        {
            var material = new Material(shader)
            {
                hideFlags = HideFlags.HideAndDontSave,
            };
            try
            {
                Validate(material, source);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(material);
            }

        }

        internal static void Validate(Material material, MergeShaderSource source)
        {
            var shader = material.shader;
            if (shader.name != source.ShaderName || shader.passCount == 0 || !shader.isSupported)
                throw new InvalidOperationException("The generated merge shader is unavailable or has compile errors.");
            for (var pass = 0; pass < shader.passCount; pass++) ShaderUtil.CompilePass(material, pass, true);
            var errors = new StringBuilder();
            foreach (var message in ShaderUtil.GetShaderMessages(shader))
            {
                if (message.severity == ShaderCompilerMessageSeverity.Error)
                {
                    errors.Append('\n').Append(message.message);
                }
            }

            if (errors.Length > 0)
            {
                throw new InvalidOperationException(
                    "The generated merge shader '" + source.ShaderName +
                    "' has compile errors:" + errors);
            }
        }
    }
}
