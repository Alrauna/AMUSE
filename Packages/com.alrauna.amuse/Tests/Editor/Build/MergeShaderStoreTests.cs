using System;
using System.IO;
using System.Linq;
using Alrauna.Amuse.Editor.Analysis;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Semantics;
using Alrauna.Amuse.Editor.Semantics.LilToon;
using Alrauna.Amuse.Tests.Editor.Shared;
using nadena.dev.ndmf;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Rendering;
using UnityEngine;
using UnityEngine.TestTools;
using System.Collections.Generic;

namespace Alrauna.Amuse.Tests.Editor.Build
{
    /// <summary>
    /// The merge shader store: where a generated shader lands, how it
    /// is shared inside one build, and when it refuses. Spec section
    /// 6.5.
    /// </summary>
    public sealed class MergeShaderStoreTests
    {
        private const string TempFolder = "Assets/AmuseTests_MergeShaderStore";

        private readonly TestTransientScope _scope =
            new TestTransientScope(TempFolder);

        [SetUp]
        public void SetUp()
        {
            _scope.EnsureTempFolder();
        }

        [TearDown]
        public void TearDown()
        {
            _scope.TearDown();
        }

        /// <summary>
        /// Catches: a store that writes into lilToon's folder or the
        /// project root, outside NDMF's temporary asset root and its
        /// cleanup.
        /// </summary>
        [Test]
        public void APersistedContainerImportsTheTextsUnderItsFolder()
        {
            var context = NewContext(persisted: true);
            var source = Generated();

            var shader = MergeShaderStore.Persist(context, source);

            var parent = Path.GetDirectoryName(
                    AssetDatabase.GetAssetPath(context.AssetContainer))
                .Replace('\\', '/') + "/AMUSE";
            var path = AssetDatabase.GetAssetPath(shader);
            var folder = Path.GetDirectoryName(path).Replace('\\', '/');
            Assert.That(shader.name, Is.EqualTo(source.ShaderName));
            Assert.That(path, Does.EndWith(".shader"));
            Assert.That(Path.GetDirectoryName(folder).Replace('\\', '/'), Is.EqualTo(parent));
            foreach (var include in source.Includes)
            {
                Assert.That(
                    File.ReadAllText(folder + "/" + include.Key),
                    Is.EqualTo(include.Value),
                    include.Key);
            }
        }

        /// <summary>
        /// Catches: using the full shader digest as a folder name. The
        /// longest include then reaches 260 characters on a Windows upload.
        /// </summary>
        [Test]
        public void ALongProjectPathAndAvatarNameFitTheWindowsUploadPathLimit()
        {
            // Persist under a short test name. Substitute only the project,
            // upload root and avatar so the checkout length does not matter.
            var source = Generated();
            var shader = MergeShaderStore.Persist(NewContext(true, "A"), source);
            var folder = Path.GetDirectoryName(AssetDatabase.GetAssetPath(shader))
                .Replace('\\', '/');
            const string testRoot = TempFolder + "/A";
            Assert.That(folder, Does.StartWith(testRoot + "/"));
            var uploadFolder = new string('p', 60) +
                "/Packages/nadena.dev.ndmf/__Generated/" + new string('a', 32) +
                folder.Substring(testRoot.Length);
            var longest = source.Includes.Keys.OrderByDescending(name => name.Length).First();
            Assert.That((uploadFolder + "/" + longest).Length, Is.LessThan(260), longest);
        }

        /// <summary>
        /// Catches: choosing a folder that already holds files on disk
        /// but that Unity has not imported yet.
        /// </summary>
        [Test]
        public void AnOccupiedShaderFolderIsNeverReused()
        {
            var source = Generated();
            var first = MergeShaderStore.Persist(NewContext(true, "A"), source);
            var firstFolder = Path.GetDirectoryName(AssetDatabase.GetAssetPath(first));
            var context = NewContext(true, "B");
            var occupied = Path.GetDirectoryName(AssetDatabase.GetAssetPath(context.AssetContainer))
                .Replace('\\', '/') + "/AMUSE/" + Path.GetFileName(firstFolder);
            Directory.CreateDirectory(occupied);
            var include = occupied + "/" + source.Includes.Keys.First();
            const string previous = "// Another shader's include";
            File.WriteAllText(include, previous);

            var shader = MergeShaderStore.Persist(context, source);
            var differentLayout = Generated("_Cutoff");
            Assert.That(differentLayout.Digest, Is.Not.EqualTo(source.Digest),
                "fixture precondition: the second shader has a different source");
            var other = MergeShaderStore.Persist(context, differentLayout);

            Assert.That(shader.name, Is.EqualTo(source.ShaderName));
            Assert.That(other.name, Is.EqualTo(differentLayout.ShaderName));
            Assert.That(AssetDatabase.GetAssetPath(other),
                Is.Not.EqualTo(AssetDatabase.GetAssetPath(shader)));
            Assert.That(File.ReadAllText(include), Is.EqualTo(previous));
        }

        /// <summary>
        /// Catches: an in-memory shader whose generated includes or
        /// lilToon includes resolve only from a folder on disk, so it
        /// compiles with errors when NDMF has no asset container.
        /// </summary>
        [Test]
        public void AContainerWithoutAnAssetPathGivesAnInMemoryShaderThatCompiles()
        {
            var context = NewContext(persisted: false);
            Assert.That(
                AssetDatabase.GetAssetPath(context.AssetContainer),
                Is.Empty,
                "fixture precondition: the context has no saved container");

            var shader = _scope.Track(
                MergeShaderStore.Persist(context, Generated()));

            Assert.That(EditorUtility.IsPersistent(shader), Is.False);
            var material = _scope.Track(new Material(shader));
            for (var pass = 0; pass < shader.passCount; pass++)
            {
                ShaderUtil.CompilePass(material, pass, true);
            }

            Assert.That(ErrorsOf(shader), Is.Empty);
        }

        /// <summary>
        /// Catches: a store that writes and imports one shader per
        /// group, which multiplies upload compile time.
        /// </summary>
        [Test]
        public void TheSameDigestInOneBuildReturnsTheSameShader()
        {
            var context = NewContext(persisted: true);

            var first = MergeShaderStore.Persist(context, Generated());
            var second = MergeShaderStore.Persist(context, Generated());

            Assert.That(second, Is.SameAs(first));
        }

        /// <summary>
        /// Review Focus 4. Catches: a cache that lives longer than one
        /// build. The first build belongs to another avatar, so its
        /// shader still exists when the second build starts. A
        /// session-wide cache would hand out that shader, whose folder
        /// NDMF deletes on the other avatar's next build.
        /// </summary>
        [Test]
        public void ASecondBuildInTheSameSessionDoesNotReferenceTheFirstBuildsShader()
        {
            var source = Generated();
            var first = MergeShaderStore.Persist(
                NewContext(persisted: true, "AMUSE merge store first"),
                source);
            var firstPath = AssetDatabase.GetAssetPath(first);
            var secondContext = NewContext(
                persisted: true, "AMUSE merge store second");
            Assert.That(
                first != null && firstPath.Length > 0, Is.True,
                "fixture precondition: the first build's shader survives" +
                " the second build's start");

            var second = MergeShaderStore.Persist(secondContext, source);

            var secondPath = AssetDatabase.GetAssetPath(second);
            Assert.That(second.name, Is.EqualTo(source.ShaderName));
            Assert.That(
                secondPath,
                Does.StartWith(Path.GetDirectoryName(
                        AssetDatabase.GetAssetPath(
                            secondContext.AssetContainer))
                    .Replace('\\', '/') + "/"));
            Assert.That(secondPath, Is.Not.EqualTo(firstPath));
            Assert.That(first != null, Is.True, "the first shader is still alive");
            Assert.That(ReferenceEquals(second, first), Is.False);
        }

        /// <summary>
        /// Catches: a store that returns a broken shader. Unity would
        /// draw it in magenta, or the upload would fail late.
        /// </summary>
        [TestCase(true)]
        [TestCase(false)]
        public void AShaderWithCompileErrorsThrows(bool persisted)
        {
            var context = NewContext(persisted);
            var broken = new MergeShaderSource(
                MergeShaderSource.TemplateNameLine + "\n" +
                "{\n" +
                "    SubShader\n" +
                "    {\n" +
                "        Pass\n" +
                "        {\n" +
                "            HLSLPROGRAM\n" +
                "            #pragma vertex vert\n" +
                "            #pragma fragment frag\n" +
                "            #include \"amuse_probe.hlsl\"\n" +
                "            float4 vert(float4 p : POSITION) : SV_POSITION { return amuseUndeclared; }\n" +
                "            float4 frag() : SV_Target { return AmuseProbe(); }\n" +
                "            ENDHLSL\n" +
                "        }\n" +
                "    }\n" +
                "}\n",
                new Dictionary<string, string>
                {
                    ["amuse_probe.hlsl"] =
                        "float4 AmuseProbe() { return 1; }\n",
                },
                LilToonSourceAttestation.SupportedShaderName);
            var previousIgnore = LogAssert.ignoreFailingMessages;
            LogAssert.ignoreFailingMessages = true;
            try
            {
                Assert.Throws<InvalidOperationException>(() =>
                    MergeShaderStore.Persist(context, broken));
            }
            finally
            {
                LogAssert.ignoreFailingMessages = previousIgnore;
            }
        }

        /// <summary>
        /// --- Falsifier 1: an import inside an asset editing scope.
        /// NDMF's manual bake runs the whole build between
        /// <c>StartAssetEditing</c> and <c>StopAssetEditing</c>, where an
        /// import waits. The store still returns the imported shader. ---
        /// </summary>
        [Test]
        public void AnImportInsideAnAssetEditingScopeStillReturnsTheShader()
        {
            var context = NewContext(persisted: true);
            var source = Generated();
            Shader shader;
            AssetDatabase.StartAssetEditing();
            try
            {
                shader = MergeShaderStore.Persist(context, source);
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }

            Assert.That(shader != null, Is.True);
            Assert.That(EditorUtility.IsPersistent(shader), Is.True);
            Assert.That(shader.name, Is.EqualTo(source.ShaderName));
        }

        private BuildContext NewContext(
            bool persisted,
            string rootName = "AMUSE merge store")
        {
            var root = _scope.Track(new GameObject(rootName));
            return new BuildContext(root, persisted ? TempFolder : null);
        }

        private static MergeShaderSource Generated(params string[] perIdAnimated)
        {
            return LilToonMergeShaderGenerator.Generate(
                LilToonSourceAttestation.SupportedShaderName,
                new MergeTableLayout(
                    2,
                    new[]
                    {
                        new MergeTableEntry("_Color", MergeValueKind.Vector),
                    },
                    Array.Empty<string>(),
                    perIdAnimated,
                    Array.Empty<string>()));
        }

        private static string[] ErrorsOf(Shader shader)
        {
            return ShaderUtil.GetShaderMessages(shader)
                .Where(message =>
                    message.severity == ShaderCompilerMessageSeverity.Error)
                .Select(message => message.message)
                .ToArray();
        }
    }
}
