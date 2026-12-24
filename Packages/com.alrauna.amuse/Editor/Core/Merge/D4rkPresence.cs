namespace Alrauna.Amuse.Editor.Core.Merge
{
    /// <summary>
    /// What the capture found about d4rk on the avatar. Only
    /// <see cref="PendingStandard"/> lets the shared-material mode run.
    /// Every other member names why it stays off. Spec section 6.2.
    /// </summary>
    internal enum D4rkPresence
    {
        /// <summary>No d4rk component merges meshes on this build path.</summary>
        Absent,

        /// <summary>One d4rk component of the pinned version merges skinned meshes with standard settings.</summary>
        PendingStandard,

        /// <summary>d4rk merges meshes with an option that writes the material ID channel.</summary>
        PendingWithIdChannelOptions,

        /// <summary>
        /// d4rk writes material properties as static values, so it
        /// parses and rewrites every material shader, the generated
        /// merge shaders included.
        /// </summary>
        PendingWithShaderRewrite,

        /// <summary>AMUSE could not read a d4rk setting that the prediction needs.</summary>
        PendingUnknownSettings,

        /// <summary>The installed d4rk version is not the pinned version.</summary>
        VersionNotPinned,

        /// <summary>The avatar holds more than one d4rk component.</summary>
        MultipleComponents,
    }
}
