namespace Alrauna.Amuse.Editor.Build
{
    /// <summary>
    /// Why the shared-material mode for d4rk is off for this avatar.
    /// Each member disables the shared-material mode. The
    /// within-renderer mode still runs on the original shader.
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

        /// <summary>d4rk uses its own material ID channel.</summary>
        UsesIdChannel,

        /// <summary>
        /// d4rk rewrites shaders with static material properties.
        /// </summary>
        RewritesShaders,
    }
}
