using System;
using System.IO;
using Alrauna.Amuse.Editor.Build;
using NUnit.Framework;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Build
{
    public sealed class CompilerPermissionsTests
    {
        [Test]
        public void OnlyTheApprovedScopeAndDegreeSurviveReload()
        {
            var avatar = Guid.NewGuid().ToString();
            string path = CompilerPermissions.FileName(avatar);
            try
            {
                var grant = new CompilerPermissions.Grant { Scope = Hash128.Compute("color").ToString(), MaxDroppedMips = 1,
                    Impact = StreamingImpact.Lost, Exposure = 1024 };
                var store = new CompilerPermissions(avatar);
                Assert.That(store.Allows(grant), Is.False);
                store.Update(new[]{grant});
                var saved = new CompilerPermissions(avatar);
                Assert.That(saved.Allows(grant), Is.True);
                Assert.That(new CompilerPermissions(avatar+"other").Allows(grant), Is.False);
                var changed = grant;
                changed.SimplerFallback = true;
                Assert.That(saved.Allows(changed), Is.False);
                changed = grant;
                changed.MaxDroppedMips = 2;
                Assert.That(saved.Allows(changed), Is.False);
                changed = grant;
                changed.Exposure++;
                Assert.That(saved.Allows(changed), Is.False);
                changed = grant;
                changed.Impact = StreamingImpact.Coupled;
                Assert.That(saved.Allows(changed), Is.False);
                changed = grant;
                changed.Scope = Hash128.Compute("sibling").ToString();
                Assert.That(saved.Allows(changed), Is.False);
                store.Update(Array.Empty<CompilerPermissions.Grant>(),grant.Scope);
                Assert.That(saved.Current, Is.False);
                Assert.That(new CompilerPermissions(avatar).Allows(grant), Is.False);
                File.WriteAllText(path,"{}");
                var invalid = new CompilerPermissions(avatar);
                Assert.That(invalid.Invalid, Is.True);
                Assert.Throws<InvalidOperationException>(() => invalid.Update(new[]{grant}));
                Assert.That(File.ReadAllText(path), Is.EqualTo("{}"));
            }
            finally { File.Delete(path); }
        }
    }
}
