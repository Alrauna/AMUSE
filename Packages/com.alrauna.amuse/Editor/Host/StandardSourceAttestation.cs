using System;
using System.IO;
using System.Security.Cryptography;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Alrauna.Amuse.Editor.Host
{
    // Installed Windows Editor resources. See the 2026-12-27 attestation decision.
    internal static class StandardSourceAttestation
    {
        private const string Resource = "Resources/unity_builtin_extra";
        private const string Guid = "0000000000000000f000000000000000";
        private static Shader verified;

        internal static void ClearMemo() => verified = null;

        private static string Digest(string version) => version switch
        {
            "6000.0.67f1" => "18fdbf22a5278957e3d7274fa34cdef28c134f6613191cb91fe5ba94526c5fe0",
            "2022.3.22f1" => "d05ba3df03c56287d720cefc0ddbd68d4942f2a20d41736e01e786571180644b",
            _ => null
        };

        internal static bool Matches(string version, string guid, long id, string digest) =>
            guid == Guid && id == 46 && digest != null && digest == Digest(version);

        internal static bool TryAttest(Shader shader)
        {
            if (Application.platform != RuntimePlatform.WindowsEditor || GraphicsSettings.currentRenderPipeline != null ||
                shader == null || shader.name != "Standard") return false;
            if (verified == shader) return true;
            if (Digest(Application.unityVersion) == null || AssetDatabase.GetAssetPath(shader) != Resource ||
                !AssetDatabase.TryGetGUIDAndLocalFileIdentifier(shader, out string guid, out long id) ||
                guid != Guid || id != 46) return false;
            var path = Path.Combine(EditorApplication.applicationContentsPath, Resource);
            try
            {
                using var stream = File.OpenRead(path);
                using var sha = SHA256.Create();
                var digest = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
                if (!Matches(Application.unityVersion, guid, id, digest)) return false;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            verified = shader;
            return true;
        }
    }
}
