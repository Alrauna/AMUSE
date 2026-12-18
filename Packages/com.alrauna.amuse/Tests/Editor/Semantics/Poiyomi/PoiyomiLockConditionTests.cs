using System.Collections.Generic;
using Alrauna.Amuse.Editor.Semantics.Poiyomi;
using NUnit.Framework;

namespace Alrauna.Amuse.Tests.Editor.Semantics.Poiyomi
{
    /// <summary>
    /// The lock condition evaluator ports the vendor condition grammar of
    /// spec fact 9 over the accepted forms of spec fact 10. A removed
    /// block must stay removed on the unlocked material, so isNotAnimated
    /// counts as true in removal evidence mode (A6.2). Strict mode reads
    /// the real Animated tag (Y3). Every fixture uses synthetic property
    /// names and holds no vendor text.
    /// </summary>
    public sealed class PoiyomiLockConditionTests
    {
        /// <summary>
        /// Plain property numbers that the tests control. The default queue
        /// of 2000 is the Unity opaque queue. No Unity object takes part.
        /// </summary>
        private sealed class SyntheticValues : IPoiyomiLockConditionValues
        {
            private readonly Dictionary<string, float> numbers =
                new Dictionary<string, float>();
            private readonly HashSet<string> textures = new HashSet<string>();
            private readonly HashSet<string> animatedTags =
                new HashSet<string>();

            internal SyntheticValues WithNumber(string name, float value)
            {
                numbers[name] = value;
                return this;
            }

            internal SyntheticValues WithTexture(string name)
            {
                textures.Add(name);
                return this;
            }

            internal SyntheticValues WithNonZeroAnimatedTag(string name)
            {
                animatedTags.Add(name);
                return this;
            }

            internal SyntheticValues WithQueue(int queue)
            {
                RenderQueue = queue;
                return this;
            }

            public int RenderQueue { get; private set; } = 2000;

            public bool TryGetNumber(string propertyName, out float value)
            {
                return numbers.TryGetValue(propertyName, out value);
            }

            public bool IsTexture(string propertyName)
            {
                return textures.Contains(propertyName);
            }

            public bool HasNonZeroAnimatedTag(string propertyName)
            {
                return animatedTags.Contains(propertyName);
            }

            public bool HasVendorAnimatedTag(string propertyName)
            {
                return animatedTags.Contains(propertyName);
            }
        }

        /// <summary>
        /// An equality that matches the stored value holds. The same text
        /// with a different value does not hold. Falsifies an evaluator
        /// that hardcodes one verdict per comparison.
        /// </summary>
        [Test]
        public void EqualityComparisonIsTrueWhenTheValueMatches()
        {
            var matching = Evaluate("_A==1", new SyntheticValues().WithNumber("_A", 1f));
            Assert.That(matching, Is.EqualTo(PoiyomiLockConditionOutcome.True),
                "The equality holds at the stored value.");

            var differing = Evaluate("_A==1", new SyntheticValues().WithNumber("_A", 0f));
            Assert.That(differing, Is.EqualTo(PoiyomiLockConditionOutcome.False),
                "The equality fails at another value.");
        }

        /// <summary>
        /// Inequality reads the stored value the same way. Falsifies an
        /// evaluator that flips the whole verdict instead of the comparison.
        /// </summary>
        [Test]
        public void InequalityComparisonUsesTheValue()
        {
            var outcome = Evaluate("_A!=1", new SyntheticValues().WithNumber("_A", 2f));
            Assert.That(outcome, Is.EqualTo(PoiyomiLockConditionOutcome.True),
                "Two and one differ, so the inequality holds.");
        }

        /// <summary>
        /// Spaces around the operators and the join are whitespace, not
        /// syntax. Both comparisons read their values. Falsifies a tokenizer
        /// that keeps the spaces inside an operand name.
        /// </summary>
        [Test]
        public void SpacesAroundOperatorsAreAccepted()
        {
            var values = new SyntheticValues()
                .WithNumber("_A", 0f)
                .WithNumber("_B", 0f);
            var outcome = Evaluate("_A == 0 && _B == 0", values);
            Assert.That(outcome, Is.EqualTo(PoiyomiLockConditionOutcome.True),
                "Both spaced comparisons hold at zero.");
        }

        /// <summary>
        /// isNotAnimated counts as true, because the vendor removal proves
        /// the clause held at lock time (A6.2). Falsifies an evaluator that
        /// needs real animation data to answer the clause.
        /// </summary>
        [Test]
        public void IsNotAnimatedCountsAsTrue()
        {
            var values = new SyntheticValues().WithNumber("_A", 0f);
            var outcome = Evaluate("_A==0 && isNotAnimated(_A)", values);
            Assert.That(outcome, Is.EqualTo(PoiyomiLockConditionOutcome.True),
                "Both the comparison and the isNotAnimated clause hold.");
        }

        /// <summary>
        /// Strict mode reads the real Animated tag of the operand (Y3).
        /// The comparison holds at zero and the tag is one, so the
        /// clause fails and the whole condition is False. Removal
        /// evidence mode answers True for the same text. Falsifies an
        /// evaluator that keeps the removal evidence answer in strict
        /// mode.
        /// </summary>
        [Test]
        public void StrictModeReadsTheRealAnimatedTag()
        {
            var values = new SyntheticValues()
                .WithNumber("P", 0f)
                .WithNonZeroAnimatedTag("P");
            Assert.That(values.HasNonZeroAnimatedTag("P"), Is.True,
                "The fixture reads the Animated tag as true.");

            var lenient = Evaluate(
                "P==0 && isNotAnimated(P)",
                values,
                PoiyomiLockConditionMode.RemovalEvidence);
            Assert.That(lenient, Is.EqualTo(PoiyomiLockConditionOutcome.True),
                "Removal evidence keeps the clause true.");

            var strict = Evaluate(
                "P==0 && isNotAnimated(P)",
                values,
                PoiyomiLockConditionMode.Strict);
            Assert.That(strict, Is.EqualTo(PoiyomiLockConditionOutcome.False),
                "The true tag makes the clause false in strict mode.");
        }

        /// <summary>
        /// Removal evidence mode keeps the rule as of 2026-10-25 (Y3).
        /// The clause answers True and never reads the tag, so the
        /// condition holds even at a true tag. This test passes on its
        /// first possible run. The record keeps it as characterization,
        /// not as RED.
        /// </summary>
        [Test]
        public void LenientModeKeepsTheRemovalEvidenceRule()
        {
            var values = new SyntheticValues()
                .WithNumber("P", 0f)
                .WithNonZeroAnimatedTag("P");

            var outcome = Evaluate(
                "P==0 && isNotAnimated(P)",
                values,
                PoiyomiLockConditionMode.RemovalEvidence);
            Assert.That(outcome, Is.EqualTo(PoiyomiLockConditionOutcome.True),
                "Removal evidence keeps the clause true without the tag.");
        }

        /// <summary>
        /// Strict mode reads the Animated tag of one bare identifier. An
        /// operand that is not one bare identifier sits outside the
        /// accepted forms, so strict mode answers Unsupported. Removal
        /// evidence mode never reads the operand and keeps the clause
        /// true (A6.2). Characterization. This test passed on its first
        /// run on 2026-10-27. It pins the existing answers.
        /// </summary>
        [Test]
        public void StrictModeRefusesAMalformedIsNotAnimatedOperand()
        {
            var lenient = Evaluate(
                "isNotAnimated(0)",
                new SyntheticValues(),
                PoiyomiLockConditionMode.RemovalEvidence);
            Assert.That(lenient, Is.EqualTo(PoiyomiLockConditionOutcome.True),
                "Removal evidence keeps the clause true without the tag.");

            var strict = Evaluate(
                "isNotAnimated(0)",
                new SyntheticValues(),
                PoiyomiLockConditionMode.Strict);
            Assert.That(strict, Is.EqualTo(PoiyomiLockConditionOutcome.Unsupported),
                "The operand is no bare identifier, so strict mode refuses it.");
        }

        /// <summary>
        /// RenderQueue reads the render queue of the values surface. The
        /// same text flips when the queue crosses 3000. Falsifies an
        /// evaluator that treats RenderQueue as an unknown property of 0.
        /// </summary>
        [Test]
        public void RenderQueueReadsTheQueue()
        {
            var below = Evaluate("RenderQueue>3000", new SyntheticValues().WithQueue(2000));
            Assert.That(below, Is.EqualTo(PoiyomiLockConditionOutcome.False),
                "The queue of 2000 is not past 3000.");

            var above = Evaluate("RenderQueue>3000", new SyntheticValues().WithQueue(3001));
            Assert.That(above, Is.EqualTo(PoiyomiLockConditionOutcome.True),
                "The queue of 3001 is past 3000.");
        }

        /// <summary>
        /// The constant form 0==0 holds with no values at all. Falsifies an
        /// evaluator that demands a declared property on either side.
        /// </summary>
        [Test]
        public void ConstantComparisonIsTrue()
        {
            var outcome = Evaluate("0==0", new SyntheticValues());
            Assert.That(outcome, Is.EqualTo(PoiyomiLockConditionOutcome.True),
                "Zero equals zero with no property involved.");
        }

        /// <summary>
        /// One admitted condition carries trailing text after the number.
        /// The number prefix parses and the rest is ignored, so the text
        /// means its plain comparison (fact 10). Falsifies an evaluator
        /// that feeds the whole tail into the number parse and refuses.
        /// </summary>
        [Test]
        public void TrailingTextAfterTheNumberReadsAsAMissingProperty()
        {
            var text = "_A==0// [Vector2] _B (\"x\", Vector) = (1,2,0,0)";
            var holding = Evaluate(text, new SyntheticValues().WithNumber("_A", 0f));
            Assert.That(holding, Is.EqualTo(PoiyomiLockConditionOutcome.True),
                "The comparison before the trailing text holds at zero.");

            var failing = Evaluate(text, new SyntheticValues().WithNumber("_A", 1f));
            Assert.That(failing, Is.EqualTo(PoiyomiLockConditionOutcome.False),
                "The comparison before the trailing text fails at one.");
        }

        /// <summary>
        /// The grammar splits at the first top level join and never applies
        /// precedence. The right side of the first join keeps the second
        /// join, so the text reads as A or (B and C). The vendor answers
        /// true here. A precedence-correct left grouping reads false, so
        /// this test catches that wrong implementation.
        /// </summary>
        [Test]
        public void FirstTopLevelOperatorSplitsWithoutPrecedence()
        {
            var values = new SyntheticValues()
                .WithNumber("_A", 1f)
                .WithNumber("_B", 0f)
                .WithNumber("_C", 0f);
            var outcome = Evaluate("_A==1 || _B==1 && _C==1", values);
            Assert.That(outcome, Is.EqualTo(PoiyomiLockConditionOutcome.True),
                "The first join groups the right side, so the or holds.");
        }

        /// <summary>
        /// A texture operand makes a numeric comparison false, because a
        /// texture has no number to compare (fact 9). Falsifies an
        /// evaluator that reads a texture as a missing property of 0 and
        /// answers true.
        /// </summary>
        [Test]
        public void TextureOperandComparesFalse()
        {
            var values = new SyntheticValues().WithTexture("_T");
            var outcome = Evaluate("_T==0", values);
            Assert.That(outcome, Is.EqualTo(PoiyomiLockConditionOutcome.False),
                "A texture operand never compares equal to a number.");
        }

        /// <summary>
        /// The vendor version operands sit outside the accepted forms, so
        /// the verdict is Unsupported and the caller refuses (A6.2).
        /// Falsifies an evaluator that reads the unknown version token as 0.
        /// </summary>
        [Test]
        public void VendorVersionOperandIsUnsupported()
        {
            var outcome = Evaluate("ThryEditor>1", new SyntheticValues());
            Assert.That(outcome, Is.EqualTo(PoiyomiLockConditionOutcome.Unsupported),
                "A vendor version operand is outside the accepted forms.");
        }

        /// <summary>
        /// A comparison wrapped in parentheses sits outside the fact 10
        /// forms. The paren must refuse, never turn an operand into the
        /// zero reading. Falsifies an evaluator that resolves the operand
        /// fragment next to the paren as 0 and answers the comparison.
        /// </summary>
        [Test]
        public void ParenthesizedComparisonIsUnsupported()
        {
            var values = new SyntheticValues().WithNumber("_A", 1f);
            var outcome = Evaluate("(_A==0)", values);
            Assert.That(outcome, Is.EqualTo(PoiyomiLockConditionOutcome.Unsupported),
                "A paren around the comparison is outside the accepted forms.");
        }

        /// <summary>
        /// A comparison of an isNotAnimated call sits outside the fact 10
        /// forms. The call clause must end at its close paren. Falsifies an
        /// evaluator that returns true at the close paren and never reads
        /// the comparison behind it.
        /// </summary>
        [Test]
        public void ComparisonAfterIsNotAnimatedIsUnsupported()
        {
            var outcome = Evaluate("isNotAnimated(_A)==0", new SyntheticValues());
            Assert.That(outcome, Is.EqualTo(PoiyomiLockConditionOutcome.Unsupported),
                "A comparison of a call is outside the accepted forms.");
        }

        /// <summary>
        /// A condition that still carries its marker prefix is outside the
        /// accepted forms. The marker text is not an operand. Falsifies an
        /// evaluator that resolves the marker fragment as 0 and answers
        /// the comparison at every value.
        /// </summary>
        [Test]
        public void MarkerPrefixInsideTheConditionIsUnsupported()
        {
            var holding = Evaluate("//ifex _A==0", new SyntheticValues().WithNumber("_A", 0f));
            Assert.That(holding, Is.EqualTo(PoiyomiLockConditionOutcome.Unsupported),
                "The marker prefix is outside the accepted forms.");

            var failing = Evaluate("//ifex _A==0", new SyntheticValues().WithNumber("_A", 1f));
            Assert.That(failing, Is.EqualTo(PoiyomiLockConditionOutcome.Unsupported),
                "The verdict stays Unsupported at every value.");
        }

        /// <summary>
        /// An operand that is not a declared property and not a number
        /// reads 0 (fact 9). The text compares that 0, so the verdict
        /// follows the comparison. Falsifies an evaluator that refuses an
        /// unknown identifier instead of reading it as 0.
        /// </summary>
        [Test]
        public void UnknownIdentifierReadsAsZero()
        {
            var outcome = Evaluate("_Missing==0", new SyntheticValues());
            Assert.That(outcome, Is.EqualTo(PoiyomiLockConditionOutcome.True),
                "The unknown operand reads 0 and equals the literal.");
        }

        /// <summary>
        /// The operand list serves the unused property check (A6.3). It
        /// names the operands of comparisons only. The property inside
        /// isNotAnimated is no comparison operand, so the list leaves it
        /// out. Falsifies a collector that walks function arguments too.
        /// </summary>
        [Test]
        public void ComparisonOperandsListsOnlyComparedProperties()
        {
            var operands = PoiyomiLockCondition.ComparisonOperands(
                "_A==0 && isNotAnimated(_B)", PoiyomiShaderGeneration.V93);
            Assert.That(operands, Is.EqualTo(new[] { "_A" }),
                "Only the compared property enters the list.");
        }

        private static PoiyomiLockConditionOutcome Evaluate(
            string conditionText,
            IPoiyomiLockConditionValues values,
            PoiyomiLockConditionMode mode = PoiyomiLockConditionMode.RemovalEvidence)
        {
            return PoiyomiLockCondition.Evaluate(
                conditionText, values, mode, PoiyomiShaderGeneration.V93);
        }
    }
}
