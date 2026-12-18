namespace Alrauna.Amuse.Editor.Build
{
    /// <summary>
    /// Why the shared-material mode for d4rk is off for this avatar.
    /// Each member disables the shared-material mode. The
    /// within-renderer mode still runs. Every member also disables
    /// stage 2, because a material ID in UV0.zw could break the merged
    /// look or one of d4rk's merges, so only canonical groups run.
    /// <see cref="None"/> means no limit applies. Spec sections 6.2
    /// and 6.8.
    /// </summary>
    internal enum D4rkSharingLimit
    {
        None,

        /// <summary>The avatar holds more than one d4rk component.</summary>
        MultipleComponents,

        /// <summary>The installed d4rk version is not the pinned version.</summary>
        VersionNotPinned,

        /// <summary>AMUSE could not read a d4rk setting that the prediction needs.</summary>
        SettingsUnknown,

        /// <summary>d4rk writes the channel that holds the material ID.</summary>
        UsesIdChannel,

        /// <summary>
        /// d4rk writes material properties as static values, so it
        /// rewrites every shader, the generated merge shaders too.
        /// </summary>
        RewritesShaders,
    }
}
