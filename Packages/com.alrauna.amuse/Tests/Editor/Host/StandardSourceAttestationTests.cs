using System;
using System.IO;
using System.Security.Cryptography;
using Alrauna.Amuse.Editor.Host;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Alrauna.Amuse.Tests.Editor.Host
{
    public sealed class StandardSourceAttestationTests
    {
        [Test]
        public void OnlyTheInstalledPrimitiveShaderAndItsExactResourceQualify()
        {
            var primitive = GameObject.CreatePrimitive(PrimitiveType.Quad);
            try
            {
                var original = primitive.GetComponent<Renderer>().sharedMaterial;
                var shader = original.shader;
                Assert.That(StandardSourceAttestation.TryAttest(shader), Is.True);
                Assert.That(AssetDatabase.TryGetGUIDAndLocalFileIdentifier(original, out string resource, out long materialId), Is.True);
                Assert.That(materialId, Is.EqualTo(10303));
                Assert.That(AssetDatabase.TryGetGUIDAndLocalFileIdentifier(shader, out string guid, out long id), Is.True);
                Assert.That(guid, Is.EqualTo(resource));
                using var file = File.OpenRead(Path.Combine(EditorApplication.applicationContentsPath, AssetDatabase.GetAssetPath(shader)));
                using var sha = SHA256.Create();
                var digest = BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "").ToLowerInvariant();
                string version = Application.unityVersion;
                Assert.That(StandardSourceAttestation.Matches(version, guid, id, digest), Is.True);
                Assert.That(StandardSourceAttestation.Matches(version, guid, materialId, digest), Is.False);
                Assert.That(StandardSourceAttestation.Matches(version + "x", guid, id, digest), Is.False);
                Assert.That(StandardSourceAttestation.Matches(version, guid, id, new string('0', 64)), Is.False);
                Assert.That(StandardSourceAttestation.Matches(version, guid, id, null), Is.False);
                Assert.That(StandardSourceAttestation.TryAttest(null), Is.False);
            }
            finally { Object.DestroyImmediate(primitive); }
        }

        [Test]
        public void BorrowingTheBuiltinNameDoesNotGrantAMergeRow()
        {
            var namesake = ShaderUtil.CreateShaderAsset("Shader \"Standard\" { SubShader { Pass { } } }");
            try { Assert.That(StandardSourceAttestation.TryAttest(namesake), Is.False); }
            finally { Object.DestroyImmediate(namesake); }
        }
    }
}
