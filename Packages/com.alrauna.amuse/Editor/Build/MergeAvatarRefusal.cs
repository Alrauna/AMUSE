namespace Alrauna.Amuse.Editor.Build
{
    /// <summary>
    /// The avatar-scope refusals of the merge pass. Each one stops
    /// the whole merge of the avatar. <see cref="None"/> is not a
    /// refusal: it means no merge gate has refused. Spec section 6.11.
    /// </summary>
    internal enum MergeAvatarRefusal
    {
        None,

        /// <summary>Extra Memory left the range 0 to 500 MB.</summary>
        ExtraMemoryOutOfRange,
        SelectionOutOfRange,

        /// <summary>The build target is not the Windows desktop target.</summary>
        UnsupportedBuildTarget,

        /// <summary>The merge pass could not enumerate the committed animation graph.</summary>
        AnimationGraphUnavailable,
    }
}
