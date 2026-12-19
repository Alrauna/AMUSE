using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Alrauna.Amuse.Editor.Semantics;
using nadena.dev.ndmf;
using UnityEditor;
using UnityEditor.Rendering;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Build
{
    /// <summary>
    /// Turns a generated merge shader source into a shader for one
    /// build. Spec section 6.5.
    /// <para>
    /// When NDMF saves the build to an asset container, the texts go to
    /// <c>&lt;container folder&gt;/AMUSE/&lt;number&gt;/</c> and are
    /// imported there. That folder lies inside NDMF's temporary asset
    /// root, so NDMF's own cleanup removes it. The generated includes
    /// sit next to the shader and resolve by file name, and every
    /// lilToon include is named by its <c>Packages/</c> path, which
    /// Unity resolves from anywhere in the project. Without a saved
    /// container the shader is created in memory, with each generated
    /// include written into its place, because an in-memory shader has
    /// no folder to resolve a file name against.
    /// </para>
    /// <para>
    /// One build shares one shader per digest, so groups of one row
    /// with equal layouts share one shader and Unity compiles it once
    /// per upload. The cache lives in the build's own state, because
    /// NDMF deletes the previous build's folder when the next build of
    /// the avatar starts.
    /// </para>
    /// </summary>
    internal static class MergeShaderStore
    {
        private const string ShaderFileName = "AmuseMerged.shader";

        private static readonly Regex IncludeLine = new Regex(
            "^\\s*#include\\s+\"(?<name>[^\"/\\\\]+)\"\\s*$",
            RegexOptions.Compiled | RegexOptions.Multiline);

        /// <summary>The shaders of one build, by digest.</summary>
        private sealed class BuildShaders
        {
            internal readonly Dictionary<string, Shader> ByDigest =
                new Dictionary<string, Shader>(StringComparer.Ordinal);
        }

        /// <summary>
        /// The shader of <paramref name="source"/> for this build. It
        /// throws when the shader compiles with errors.
        /// </summary>
        internal static Shader Persist(
            BuildContext context,
            MergeShaderSource source)
        {
            if (context == null)
            {
                throw new ArgumentNullException(nameof(context));
            }

            if (source == null)
            {
                throw new ArgumentNullException(nameof(source));
            }

            var shaders = context.GetState<BuildShaders>().ByDigest;
            if (shaders.TryGetValue(source.Digest, out var cached) &&
                cached != null)
            {
                return cached;
            }

            var containerPath = context.AssetContainer == null
                ? string.Empty
                : AssetDatabase.GetAssetPath(context.AssetContainer);
            var shader = string.IsNullOrEmpty(containerPath)
                ? CreateInMemory(source)
                : Import(containerPath, source, shaders.Count);
            try
            {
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

            shaders[source.Digest] = shader;
            return shader;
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
                var path = parent + "/" + number.ToString("x8");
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

        /// <summary>
        /// Writes each generated include into the place that names it.
        /// The include guards of the texts keep a repeated include
        /// harmless, as they do for files.
        /// </summary>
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

        /// <summary>
        /// Compiles every pass of the shader for the current platform
        /// with its default keywords and throws on any error. An
        /// imported shader reports some errors at import already. An
        /// in-memory shader reports them only when a pass compiles.
        /// </summary>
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
                for (var pass = 0; pass < shader.passCount; pass++)
                {
                    ShaderUtil.CompilePass(material, pass, true);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(material);
            }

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
