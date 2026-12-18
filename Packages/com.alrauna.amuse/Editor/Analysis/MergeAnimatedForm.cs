namespace Alrauna.Amuse.Editor.Analysis
{
    /// <summary>
    /// How a property of a merge group reaches the generated shader
    /// when animation can write it. Spec section 6.7 and the entry of
    /// 2026-12-16 in the "Merging" section of <c>docs/decisions.md</c>.
    /// </summary>
    internal enum MergeAnimatedForm
    {
        /// <summary>
        /// No curve writes the property on any renderer of the group.
        /// The planner assigns this form, and
        /// <see cref="MergeAnimatedPropertyRule.Decide"/> never returns
        /// it.
        /// </summary>
        Unanimated,

        /// <summary>The property stays one plain uniform that every ID reads.</summary>
        SharedUniform,

        /// <summary>
        /// The property becomes one uniform per ID, and every curve of
        /// the property is copied onto every per-ID name.
        /// </summary>
        PerIdRenamed,
    }
}
