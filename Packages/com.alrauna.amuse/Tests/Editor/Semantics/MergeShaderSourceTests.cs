using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Semantics;
using NUnit.Framework;

namespace Alrauna.Amuse.Tests.Editor.Semantics
{
    /// <summary>
    /// The name of a generated merge shader. VRChat derives the
    /// fallback of an untagged material from words in its shader name,
    /// so the part of the name that AMUSE adds must spell none of them.
    /// Spec section 6.5.
    /// </summary>
    public sealed class MergeShaderSourceTests
    {
        /// <summary>
        /// --- Falsifier 1: a digest in lowercase hex. The bytes FA DE
        /// spell "fade", so a group could fall back transparent by
        /// chance. Every pair of bytes, repeated over the hash, and
        /// many random hashes cover each spelling a byte encoding can
        /// form. ---
        /// </summary>
        [Test]
        public void ThePartOfTheNameThatAmuseAddsSpellsNoFallbackWordForAnyHash()
        {
            var hash = new byte[32];
            for (var first = 0; first < 256; first++)
            {
                for (var second = 0; second < 256; second++)
                {
                    for (var index = 0; index < hash.Length; index += 2)
                    {
                        hash[index] = (byte)first;
                        hash[index + 1] = (byte)second;
                    }

                    AssertNoFallbackWord(hash);
                }
            }

            var random = new Random(20261217);
            for (var sample = 0; sample < 20000; sample++)
            {
                random.NextBytes(hash);
                AssertNoFallbackWord(hash);
            }
        }

        /// <summary>
        /// Catches: a prefix or an encoding that changes the hash it
        /// names, so two different texts could share one shader.
        /// </summary>
        [Test]
        public void TwoHashesThatDifferInOneBitGiveTwoDigests()
        {
            var hash = new byte[32];
            var seen = new HashSet<string>(StringComparer.Ordinal)
            {
                MergeShaderSource.EncodeDigest(hash),
            };
            for (var bit = 0; bit < hash.Length * 8; bit++)
            {
                var flipped = (byte[])hash.Clone();
                flipped[bit / 8] ^= (byte)(1 << (bit % 8));
                Assert.That(
                    seen.Add(MergeShaderSource.EncodeDigest(flipped)),
                    Is.True,
                    "bit " + bit);
            }
        }

        private static void AssertNoFallbackWord(byte[] hash)
        {
            var added = MergeShaderSource.ShaderNamePrefix +
                        MergeShaderSource.EncodeDigest(hash) + "/";
            var words = MergeShaderSource.FallbackNameWords
                .Where(word => added.IndexOf(
                    word, StringComparison.OrdinalIgnoreCase) >= 0)
                .ToArray();
            if (words.Length > 0)
            {
                Assert.Fail(
                    "The added part '" + added + "' spells " +
                    string.Join(", ", words) + ".");
            }
        }
    }
}
